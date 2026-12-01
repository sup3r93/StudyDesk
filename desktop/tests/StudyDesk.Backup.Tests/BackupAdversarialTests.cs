using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Xunit;

namespace StudyDesk.Backup.Tests;

/// <summary>Exercises hostile archives and real filesystem failures only within private owned temporary directories.</summary>
public sealed partial class BackupEngineTests
{
    /// <summary>Verifies committed WAL-only data is included without checkpointing or rewriting the original database/WAL.</summary>
    [Fact]
    public async Task WalOnlyCommittedDataIsCapturedWithoutSourceCheckpoint()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string path = Path.Combine(fixture.Source, "workspace.sqlite3");
        byte[] main;
        byte[] wal;
        byte[] shm;
        Guid id = Guid.NewGuid();
        using (SqliteConnection writer = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        {
            writer.Open();
            using SqliteCommand command = writer.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;";
            command.ExecuteNonQuery();
            command.CommandText = "INSERT INTO entities VALUES($id,'space',$payload,1,0);";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(new { id, title = "Committed only in WAL", version = 1, isTrashed = false, updatedAt = DateTimeOffset.UtcNow }));
            command.ExecuteNonQuery();
            main = SharedRead(path);
            wal = SharedRead(path + "-wal");
            shm = SharedRead(path + "-shm");
        }
        File.WriteAllBytes(path, main);
        File.WriteAllBytes(path + "-wal", wal);
        File.WriteAllBytes(path + "-shm", shm);
        Assert.True(wal.Length > 32);
        BackupResult result = await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        Assert.True(result.Published);
        Assert.False(result.Uncertain);
        Assert.Equal(main, File.ReadAllBytes(path));
        Assert.Equal(wal, File.ReadAllBytes(path + "-wal"));
        await RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction).ApplyAsync();
        Assert.Contains(BackupFixture.Rows(Path.Combine(fixture.Extraction, BackupLimits.Workspace)), row => row.Contains("Committed only in WAL", StringComparison.Ordinal));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies an active external writer fails closed rather than implying a coordinated quiescent capture.</summary>
    [Fact]
    public async Task ActiveExternalWriterPreventsQuiescentSourceAdmission()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        using SqliteConnection writer = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(fixture.Source, "workspace.sqlite3"), Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        writer.Open();
        Assert.ThrowsAny<IOException>(() => BackupPlan.Create(fixture.Source, fixture.Archive));
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies cancelled synchronous snapshots finish their native call, then remove only new staging and do not publish.</summary>
    [Fact]
    public async Task CancellationAfterNativeBackupHonorsTheBoundaryWithoutDeletingSource()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        BackupPlan plan = BackupPlan.Create(fixture.Source, fixture.Archive);
        using CancellationTokenSource cancellation = new();
        BackupTestHooks.Boundary = (name, _) => { if (name == "sqlite_after_backup") { cancellation.Cancel(); } };
        try { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => plan.ApplyAsync(cancellation.Token)); }
        finally { BackupTestHooks.Boundary = null; }
        Assert.False(File.Exists(fixture.Archive));
        Assert.Empty(Directory.EnumerateDirectories(fixture.Output, ".studydesk-backup-*"));
        Assert.NotEmpty(BackupFixture.Rows(Path.Combine(fixture.Source, "workspace.sqlite3")));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies no-overwrite publication preserves a target created in the final race interval.</summary>
    [Fact]
    public async Task OutputCollisionBeforeMoveIsNeverOverwritten()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        BackupPlan plan = BackupPlan.Create(fixture.Source, fixture.Archive);
        BackupTestHooks.Boundary = (name, _) => { if (name == "archive_before_move") { File.WriteAllText(fixture.Archive, "Collision sentinel."); } };
        try { await Assert.ThrowsAnyAsync<IOException>(() => plan.ApplyAsync()); }
        finally { BackupTestHooks.Boundary = null; }
        Assert.Equal("Collision sentinel.", File.ReadAllText(fixture.Archive));
        Assert.Empty(Directory.EnumerateDirectories(fixture.Output, ".studydesk-backup-*"));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies failed post-move privacy checks report uncertain publication and retain the output.</summary>
    [Fact]
    public async Task PostMoveAclMismatchIsUncertainAndOutputIsRetained()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        BackupTestHooks.Boundary = (name, path) =>
        {
            if (name != "archive_after_move") { return; }
            FileInfo file = new(path!);
            FileSecurity security = file.GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.ReadData, AccessControlType.Allow));
            file.SetAccessControl(security);
        };
        BackupResult result;
        try { result = await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync(); }
        finally { BackupTestHooks.Boundary = null; }
        Assert.True(result.Published);
        Assert.True(result.Uncertain);
        Assert.True(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies byte substitution after publication is never reported as a clean completed backup.</summary>
    [Fact]
    public async Task PostMoveByteMismatchIsUncertainAndOutputIsRetained()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        BackupTestHooks.Boundary = (name, path) => { if (name == "archive_after_move") { File.AppendAllText(path!, "Synthetic substitution."); } };
        BackupResult result;
        try { result = await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync(); }
        finally { BackupTestHooks.Boundary = null; }
        Assert.True(result.Published);
        Assert.True(result.Uncertain);
        Assert.True(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies even an existing empty extraction directory is never replaced.</summary>
    [Fact]
    public async Task ExistingExtractionDirectoryIsRejectedWithoutMutation()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        Directory.CreateDirectory(fixture.Extraction);
        Assert.Throws<BackupException>(() => RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Extraction));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies an extraction cancelled at its publication boundary leaves no target or unrelated deletion.</summary>
    [Fact]
    public async Task ExtractionCancellationBeforeMoveLeavesNoLiveOrPartialTarget()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        RecoveryExtractionPlan plan = RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction);
        using CancellationTokenSource cancellation = new();
        BackupTestHooks.Boundary = (name, _) => { if (name == "extraction_before_move") { cancellation.Cancel(); } };
        try { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => plan.ApplyAsync(cancellation.Token)); }
        finally { BackupTestHooks.Boundary = null; }
        Assert.False(Directory.Exists(fixture.Extraction));
        Assert.True(File.Exists(fixture.Archive));
        Assert.Empty(Directory.EnumerateDirectories(fixture.Output, ".studydesk-backup-*"));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies unknown recovery files fail instead of being silently omitted from a persisted-data backup.</summary>
    [Fact]
    public async Task UnexpectedRecoveryEntryFailsInsteadOfSkipping()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        File.WriteAllText(Path.Combine(fixture.Source, "recovery", "unexpected.json"), "{}");
        Assert.Throws<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive));
        Assert.False(File.Exists(fixture.Archive));
    }

    /// <summary>Verifies a real recovery oversize is refused using only a small bounded fixture allocation.</summary>
    [Fact]
    public async Task OversizedRecoveryEntryFailsWithoutTruncation()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string path = Path.Combine(fixture.Source, fixture.RecoveryRelative);
        File.WriteAllBytes(path, new byte[BackupLimits.Recovery + 1]);
        Assert.Throws<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive));
        Assert.Equal(BackupLimits.Recovery + 1, new FileInfo(path).Length);
        Assert.False(File.Exists(fixture.Archive));
    }

    /// <summary>Verifies source links cannot redirect snapshot reads to another file.</summary>
    [Fact]
    public async Task SourceSymbolicLinkIsRejectedAndExternalDataIsPreserved()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string path = Path.Combine(fixture.Source, fixture.RecoveryRelative);
        File.Delete(path);
        File.CreateSymbolicLink(path, Path.Combine(fixture.Owner, "outside-sentinel.txt"));
        Assert.Throws<InvalidDataException>(() => BackupPlan.Create(fixture.Source, fixture.Archive));
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies the bounded stream counter enforces real bytes with a small legitimate test limit.</summary>
    [Fact]
    public void ActualByteLimitIsEnforcedWithoutAllocatingGigabytes()
    {
        using MemoryStream input = new(new byte[32]);
        Assert.Throws<BackupException>(() => BackupContent.Copy(input, null, 8, CancellationToken.None));
    }

    /// <summary>Verifies corrupt source data fails on native snapshot/closed validation without changing that source.</summary>
    [Fact]
    public async Task CorruptWorkspaceIsNotReinitializedOrPublished()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string path = Path.Combine(fixture.Source, "workspace.sqlite3");
        byte[] corrupt = "Synthetic corrupt SQLite file that must never become an empty valid database."u8.ToArray();
        File.WriteAllBytes(path, corrupt);
        await Assert.ThrowsAsync<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync());
        Assert.Equal(corrupt, File.ReadAllBytes(path));
        Assert.False(File.Exists(fixture.Archive));
        Assert.Empty(Directory.EnumerateDirectories(fixture.Output, ".studydesk-backup-*"));
    }

    private static byte[] SharedRead(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
}
