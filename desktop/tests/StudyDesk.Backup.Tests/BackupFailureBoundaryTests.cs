using Microsoft.Data.Sqlite;
using Xunit;

namespace StudyDesk.Backup.Tests;

/// <summary>Checks uncertainty and retained ownership evidence at the final publication and cleanup boundaries.</summary>
public sealed partial class BackupEngineTests
{
    /// <summary>Verifies unknown staging data is preserved and its location disclosed when cancellation prevents publication.</summary>
    [Fact]
    public async Task UnsafeCleanupBeforePublicationRetainsAndDisclosesPrivateStaging()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        BackupPlan plan = BackupPlan.Create(fixture.Source, fixture.Archive);
        using CancellationTokenSource cancellation = new();
        BackupTestHooks.Boundary = (name, path) =>
        {
            if (name != "archive_before_move") { return; }
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(path!)!, "unknown-retained.txt"), "Unknown private staging sentinel.");
            cancellation.Cancel();
        };
        BackupException error;
        try { error = await Assert.ThrowsAsync<BackupException>(() => plan.ApplyAsync(cancellation.Token)); }
        finally { BackupTestHooks.Boundary = null; }
        Assert.Equal("staging_retained", error.Code);
        Assert.NotNull(error.RetainedStagingDirectory);
        Assert.Equal("Unknown private staging sentinel.", File.ReadAllText(Path.Combine(error.RetainedStagingDirectory, "unknown-retained.txt")));
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies even a valid published archive cannot hide retained unknown staging or claim a clean result.</summary>
    [Fact]
    public async Task UnsafeCleanupAfterPublicationIsUncertainAndDisclosed()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        BackupTestHooks.Boundary = (name, path) =>
        {
            if (name == "archive_before_move") { File.WriteAllText(Path.Combine(Path.GetDirectoryName(path!)!, "unknown-retained.txt"), "Unknown staging sentinel after publication."); }
        };
        BackupResult result;
        try { result = await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync(); }
        finally { BackupTestHooks.Boundary = null; }
        Assert.True(result.Published);
        Assert.True(result.Uncertain);
        Assert.NotNull(result.RetainedStagingDirectory);
        Assert.Equal("Unknown staging sentinel after publication.", File.ReadAllText(Path.Combine(result.RetainedStagingDirectory, "unknown-retained.txt")));
        Assert.Equal(result.BackupId, BackupArchive.Verify(fixture.Archive).BackupId);
        fixture.AssertSentinel();
    }

    /// <summary>Verifies post-extraction changes are retained as uncertain data and never become an activated profile.</summary>
    [Fact]
    public async Task PostExtractionUnknownFileIsUncertainWithoutActivationOrDeletion()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        RecoveryExtractionPlan plan = RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction);
        BackupTestHooks.Boundary = (name, path) =>
        {
            if (name == "extraction_after_move") { File.WriteAllText(Path.Combine(path!, "unexpected.txt"), "Retained unknown extraction sentinel."); }
        };
        RecoveryExtractionResult result;
        try { result = await plan.ApplyAsync(); }
        finally { BackupTestHooks.Boundary = null; }
        Assert.True(result.Published);
        Assert.True(result.Uncertain);
        Assert.False(result.ActivationAvailable);
        Assert.Equal("Retained unknown extraction sentinel.", File.ReadAllText(Path.Combine(fixture.Extraction, "unexpected.txt")));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies unknown SQL constraints are rejected before integrity checking can evaluate executable schema expressions.</summary>
    [Fact]
    public async Task UnknownWorkspaceConstraintIsRejectedWithoutChangingSource()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string path = Path.Combine(fixture.Source, "workspace.sqlite3");
        BackupFixture.Execute(path, "PRAGMA writable_schema=ON; UPDATE sqlite_schema SET sql=replace(sql,'CHECK(local_version>0)','CHECK(local_version>0 AND length(zeroblob(128))>0)') WHERE name='entities'; PRAGMA writable_schema=OFF;");
        byte[] before = File.ReadAllBytes(path);
        BackupException error = await Assert.ThrowsAsync<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync());
        Assert.Equal("sqlite_invalid", error.Code);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies opaque future page metadata remains byte-identical inside the database rather than passing through current DTO serialization.</summary>
    [Fact]
    public async Task OpaqueFutureWorkspacePayloadsArePreservedExactly()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string path = Path.Combine(fixture.Source, "workspace.sqlite3");
        using (SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE entities SET payload=json_set(payload,'$.studyDataJson',$opaque) WHERE kind='page';";
            command.Parameters.AddWithValue("$opaque", "{\"formatVersion\":77,\"opaqueFuturePayload\":\"Synthetic data retained without conversion\"}");
            command.ExecuteNonQuery();
        }
        IReadOnlyList<string> before = BackupFixture.Rows(path);
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        await RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction).ApplyAsync();
        Assert.Equal(before, BackupFixture.Rows(Path.Combine(fixture.Extraction, BackupLimits.Workspace)));
        Assert.Contains(before, row => row.Contains("opaqueFuturePayload", StringComparison.Ordinal));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies a missing workspace cannot be silently initialized during a backup attempt.</summary>
    [Fact]
    public async Task MissingWorkspaceIsRejectedWithoutInitialization()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string workspace = Path.Combine(fixture.Source, "workspace.sqlite3");
        File.Delete(workspace);
        Assert.Throws<FileNotFoundException>(() => BackupPlan.Create(fixture.Source, fixture.Archive));
        Assert.False(File.Exists(workspace));
        Assert.False(File.Exists(fixture.Archive));
        Assert.NotEmpty(BackupFixture.Rows(Path.Combine(fixture.Source, "personal-study.sqlite3")));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies backup output cannot be hidden under its own source, even when that directory is otherwise private.</summary>
    [Fact]
    public async Task OutputInsideSourceIsRejected()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string archive = Path.Combine(fixture.Source, "inside.studybackup");
        BackupException error = Assert.Throws<BackupException>(() => BackupPlan.Create(fixture.Source, archive));
        Assert.Equal("output_in_source", error.Code);
        Assert.False(File.Exists(archive));
        fixture.AssertSentinel();
    }
    /// <summary>Verifies an archive selected through an alternate data stream is rejected as a path alias before verification staging.</summary>
    [Fact]
    public async Task SelectedArchiveAlternateDataStreamIsRejected()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        string stream = fixture.Archive + ":synthetic-archive";
        File.WriteAllBytes(stream, File.ReadAllBytes(fixture.Archive));
        Assert.Throws<InvalidDataException>(() => BackupArchive.Verify(stream));
        Assert.Empty(Directory.EnumerateDirectories(fixture.Output, ".studydesk-backup-*"));
        fixture.AssertSentinel();
    }    /// <summary>Verifies a dangling SQLite cache link is rejected before a read-only native connection could follow it.</summary>
    [Fact]
    public async Task DanglingSqliteSidecarLinkIsRejectedBeforeNativeOpen()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string link = Path.Combine(fixture.Source, "workspace.sqlite3-wal");
        if (File.Exists(link)) { File.Delete(link); }
        string target = Path.Combine(fixture.Owner, "must-not-be-created.wal");
        File.CreateSymbolicLink(link, target);
        BackupException error = Assert.Throws<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive));
        Assert.Equal("source_link", error.Code);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies a dangling output link counts as an existing path and cannot become an overwrite target.</summary>
    [Fact]
    public async Task DanglingOutputLinkIsNotTreatedAsAnAbsentDestination()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string target = Path.Combine(fixture.Owner, "must-not-be-created.zip");
        File.CreateSymbolicLink(fixture.Archive, target);
        BackupException error = Assert.Throws<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive));
        Assert.Equal("output_exists", error.Code);
        Assert.False(File.Exists(target));
        Assert.NotNull(new FileInfo(fixture.Archive).LinkTarget);
        fixture.AssertSentinel();
    }    /// <summary>Verifies SQL normalization cannot erase a keyword-like substring from an unknown quoted schema literal.</summary>
    [Fact]
    public async Task UnknownQuotedSchemaLiteralIsRejectedEvenWithoutRows()
    {
        using var fixture = new BackupFixture();
        using (StudyDesk.Desktop.Core.Storage.SqliteLocalWorkspaceStore store = new(fixture.Source)) { await store.InitializeAsync(); }
        string path = Path.Combine(fixture.Source, "workspace.sqlite3");
        BackupFixture.Execute(path, "PRAGMA writable_schema=ON; UPDATE sqlite_schema SET sql=replace(sql,'''space''','''spIFNOTEXISTSace''') WHERE name='entities'; PRAGMA writable_schema=OFF;");
        BackupException error = await Assert.ThrowsAsync<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync());
        Assert.Equal("sqlite_invalid", error.Code);
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }
}
