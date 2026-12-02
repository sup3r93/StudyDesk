using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StudyDesk.Backup;
using StudyDesk.Desktop.Backup;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.Backup;

/// <summary>Exercises the nonvisual backup service against real stores and inert outputs without constructing native windows.</summary>
public sealed class BackupOperationServiceTests
{
    /// <summary>Real publication, verification and inert extraction preserve persisted work, exclude credentials and keep personal absent.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateVerifyAndExtractPreserveDataAndHonestDraftCoverage(bool includeDrafts)
    {
        using BackupServiceFixture fixture = new();
        await fixture.SeedAsync();
        IReadOnlyList<string> original = BackupServiceFixture.Rows(fixture.Workspace);
        byte[] workspaceBytes = File.ReadAllBytes(fixture.Workspace);
        const string draftJson = "{\"formatVersion\":1,\"drafts\":[{\"rawTitle\":\"  Synthetic draft Ω  \",\"rawNextReviewText\":\"31/02/2031\",\"opaque\":null}]}";
        BackupDraftCapture? drafts = includeDrafts ? BackupDraftCapture.FromJson(draftJson) : null;
        BackupResult created = await BackupOperationService.CreateAsync(fixture.Source, fixture.Archive, drafts);
        Assert.True(created.Published);
        Assert.False(created.Uncertain);
        Assert.Null(created.RetainedStagingDirectory);
        BackupCompleteness completeness = includeDrafts ? BackupCompleteness.CapturedDraftsIncluded : BackupCompleteness.PersistedDataOnly;
        Assert.Equal(completeness, created.Completeness);
        using (FileStream completed = new(fixture.Archive, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(completed.Length > 0);
        }
        VerifiedBackupArchive verified = await BackupOperationService.VerifyAsync(fixture.Archive);
        Assert.Equal(created.BackupId, verified.BackupId);
        Assert.Equal(completeness, verified.Completeness);
        Assert.False(verified.DatabaseCaptures.Single(database => database.Name == "personal").Present);
        Assert.Null(verified.SourceSync);
        Assert.DoesNotContain(verified.Files, file => file.Path.Contains("personal", StringComparison.OrdinalIgnoreCase));
        using (ZipArchive archive = ZipFile.OpenRead(fixture.Archive))
        {
            string[] expected = includeDrafts
                ? ["backup-manifest.json", "drafts/pending-drafts.json", "snapshots/workspace.snapshot.sqlite3"]
                : ["backup-manifest.json", "snapshots/workspace.snapshot.sqlite3"];
            Assert.Equal(expected, archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ToArray());
        }
        RecoveryExtractionResult extracted = await BackupOperationService.ExtractAsync(fixture.Archive, fixture.Extraction);
        Assert.True(extracted.Published);
        Assert.False(extracted.Uncertain);
        Assert.False(extracted.ActivationAvailable);
        Assert.Null(extracted.RetainedStagingDirectory);
        Assert.Equal(created.BackupId, extracted.BackupId);
        Assert.Equal(original, BackupServiceFixture.Rows(Path.Combine(fixture.Extraction, "snapshots", "workspace.snapshot.sqlite3")));
        Assert.Contains(original, row => row.StartsWith("outbox:", StringComparison.Ordinal));
        Assert.Contains(original, row => row.StartsWith("sent:", StringComparison.Ordinal));
        Assert.Contains(original, row => row.StartsWith("revision:", StringComparison.Ordinal));
        Assert.Equal(original, BackupServiceFixture.Rows(fixture.Workspace));
        Assert.Equal(workspaceBytes, File.ReadAllBytes(fixture.Workspace));
        Assert.False(File.Exists(Path.Combine(fixture.Source, "personal-study.sqlite3")));
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "workspace.sqlite3")));
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "personal-study.sqlite3")));
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "connection.json")));
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "device-token.bin")));
        string draftPath = Path.Combine(fixture.Extraction, "drafts", "pending-drafts.json");
        if (includeDrafts) { Assert.Equal(draftJson, File.ReadAllText(draftPath)); }
        else { Assert.False(File.Exists(draftPath)); }
        Assert.Empty(Directory.EnumerateDirectories(fixture.Output, ".studydesk-backup-*"));
        fixture.AssertSentinels();
    }

    /// <summary>Pre-cancellation wins over absent inputs before any engine I/O and leaves no output or staging behind.</summary>
    [Fact]
    public async Task PreCancelledOperationsDoNotReadMissingInputsOrCreateOutput()
    {
        using BackupServiceFixture fixture = new();
        string missingSource = Path.Combine(fixture.Owner, "missing-source");
        string missingArchive = Path.Combine(fixture.Owner, "missing-archive.studydesk-backup");
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BackupOperationService.CreateAsync(missingSource, fixture.Archive, null, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BackupOperationService.VerifyAsync(missingArchive, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BackupOperationService.ExtractAsync(missingArchive, fixture.Extraction, cancelled.Token));
        Assert.False(Directory.Exists(missingSource));
        Assert.False(File.Exists(missingArchive));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Output));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Source));
    }

    /// <summary>Real existing-output and output-in-source errors retain every source byte and expose only their stable policy keys.</summary>
    [Theory]
    [InlineData(false, "output_exists", "backup.outputExists")]
    [InlineData(true, "output_in_source", "backup.outputInSource")]
    public async Task RefusedCreationPreservesDataAndStableErrorCode(bool insideSource, string code, string key)
    {
        using BackupServiceFixture fixture = new();
        await fixture.SeedAsync();
        byte[] before = File.ReadAllBytes(fixture.Workspace);
        string destination = insideSource ? Path.Combine(fixture.Source, "refused.studydesk-backup") : fixture.Archive;
        if (!insideSource) { File.WriteAllText(destination, "Synthetic existing output sentinel."); }
        BackupException error = await Assert.ThrowsAsync<BackupException>(() => BackupOperationService.CreateAsync(fixture.Source, destination, null));
        Assert.Equal(code, error.Code);
        Assert.True(BackupFailurePolicy.IsExpected(error));
        Assert.Equal(key, BackupFailurePolicy.ErrorKey(error));
        Assert.Equal(before, File.ReadAllBytes(fixture.Workspace));
        if (insideSource) { Assert.False(File.Exists(destination)); }
        else { Assert.Equal("Synthetic existing output sentinel.", File.ReadAllText(destination)); }
        Assert.Empty(Directory.EnumerateDirectories(fixture.Output, ".studydesk-backup-*"));
        fixture.AssertSentinels();
    }

    /// <summary>Only the agreed engine code allowlist produces specific UI resource keys, regardless of technical exception text.</summary>
    [Theory]
    [InlineData("private_storage_required", "backup.privateStorageRequired")]
    [InlineData("output_exists", "backup.outputExists")]
    [InlineData("output_in_source", "backup.outputInSource")]
    [InlineData("backup_invalid", "backup.invalidArchive")]
    [InlineData("limit_exceeded", "backup.limitExceeded")]
    [InlineData("plan_stale", "backup.planStale")]
    [InlineData("source_link", "backup.sourceLink")]
    [InlineData("staging_retained", "backup.stagingRetained")]
    [InlineData("unknown-private-code", "backup.failed")]
    [InlineData("PRIVATE_STORAGE_REQUIRED", "backup.failed")]
    [InlineData("backup.outputExists", "backup.failed")]
    public void EngineErrorKeysUseAnExactAllowlistWithoutExceptionText(string code, string key)
    {
        BackupException error = new(code, "Synthetic private exception-content sentinel.", "Synthetic private staging sentinel.");
        Assert.True(BackupFailurePolicy.IsExpected(error));
        Assert.Equal(key, BackupFailurePolicy.ErrorKey(error));
    }

    /// <summary>Known operational exception types have fixed messages while programming failures are not silently handled as expected.</summary>
    [Theory]
    [InlineData(0, "backup.cancelled", true)]
    [InlineData(1, "backup.cancelled", true)]
    [InlineData(2, "backup.accessDenied", true)]
    [InlineData(3, "backup.ioFailed", true)]
    [InlineData(4, "backup.ioFailed", true)]
    [InlineData(5, "backup.failed", true)]
    [InlineData(6, "backup.failed", true)]
    [InlineData(7, "backup.failed", true)]
    [InlineData(8, "backup.failed", true)]
    [InlineData(9, "backup.failed", true)]
    [InlineData(10, "backup.failed", false)]
    [InlineData(11, "backup.failed", false)]
    [InlineData(12, "backup.ioFailed", true)]
    public void CommonFailureKeysRemainContentFreeAndDoNotInspectNestedExceptions(int kind, string key, bool expected)
    {
        Exception error = kind switch
        {
            0 => new OperationCanceledException("Synthetic private cancellation sentinel."),
            1 => new TaskCanceledException("Synthetic private cancellation sentinel."),
            2 => new UnauthorizedAccessException("Synthetic private path sentinel."),
            3 => new IOException("Synthetic private path sentinel."),
            4 => new InvalidDataException("Synthetic private archive sentinel."),
            5 => new ArgumentException("Synthetic private argument sentinel."),
            6 => new JsonException("Synthetic private JSON sentinel."),
            7 => new SqliteException("Synthetic private SQLite sentinel.", 1),
            8 => new SecurityException("Synthetic private security sentinel."),
            9 => new NotSupportedException("Synthetic private platform sentinel."),
            10 => new ArithmeticException("Synthetic private internal sentinel."),
            11 => new InvalidOperationException("Synthetic private programming sentinel."),
            12 => new IOException("Synthetic private outer sentinel.", new OperationCanceledException()),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        Assert.Equal(expected, BackupFailurePolicy.IsExpected(error));
        Assert.Equal(key, BackupFailurePolicy.ErrorKey(error));
    }

    /// <summary>Failure classification never reads virtual Message or formats an exception to obtain user-facing text.</summary>
    [Fact]
    public void UnknownFailureDoesNotReadOrFormatExceptionContent()
    {
        MessageForbiddenException error = new();
        Assert.False(BackupFailurePolicy.IsExpected(error));
        Assert.Equal("backup.failed", BackupFailurePolicy.ErrorKey(error));
    }

    private sealed class MessageForbiddenException : Exception
    {
        public override string Message => throw new InvalidOperationException("Exception messages are not UI resource keys.");
        public override string ToString() => throw new InvalidOperationException("Exception formatting is not a UI error policy.");
    }
}
