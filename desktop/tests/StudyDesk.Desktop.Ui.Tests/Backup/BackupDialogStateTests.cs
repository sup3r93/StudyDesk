using StudyDesk.Desktop.Backup;
using StudyDesk.Desktop.Localization;
using Xunit;
using Engine = StudyDesk.Backup;

namespace StudyDesk.Desktop.Ui.Tests.Backup;

/// <summary>Checks only pure dialog state and path composition: no Window, dispatcher, native picker, browser or engine operation is constructed.</summary>
public sealed class BackupDialogStateTests
{
    /// <summary>A missing draft capture requires one explicit persisted-only approval per creation attempt.</summary>
    [Fact]
    public void PersistedOnlyCreationCannotBypassOrReuseItsConfirmation()
    {
        BackupDialogState state = new(captureAvailable: false);
        Assert.False(state.PrepareCreate()); Assert.True(state.AwaitingSavedOnlyConfirmation);
        Assert.Throws<InvalidOperationException>(() => state.Begin(BackupDialogOperation.Create));
        state.ApproveSavedOnly();
        state.Begin(BackupDialogOperation.Create, selectedOutput: @"C:\Private\Backup.zip");
        Assert.True(state.IsBusy);
        state.CompleteCreate(new Engine.BackupResult(true, false, Guid.NewGuid(), @"C:\Private\Backup.zip", Engine.BackupCompleteness.PersistedDataOnly));
        Assert.Equal(Engine.BackupCompleteness.PersistedDataOnly, state.Report!.Completeness);
        Assert.False(state.PrepareCreate()); Assert.Null(state.Report);
        state.DismissCreateApproval();
        Assert.False(state.AwaitingSavedOnlyConfirmation);
        Assert.Throws<InvalidOperationException>(() => state.Begin(BackupDialogOperation.Create));
    }

    /// <summary>A captured envelope permits creation, but displayed coverage always comes from the actual engine result.</summary>
    [Fact]
    public void CoverageIsReadFromTheCompletedOperation()
    {
        BackupDialogState state = new(captureAvailable: true);
        Assert.True(state.PrepareCreate()); Assert.False(state.AwaitingSavedOnlyConfirmation);
        state.Begin(BackupDialogOperation.Create);
        state.CompleteCreate(new Engine.BackupResult(true, false, Guid.NewGuid(), @"C:\Private\Backup.zip", Engine.BackupCompleteness.CapturedDraftsIncluded));
        Assert.Equal(Engine.BackupCompleteness.CapturedDraftsIncluded, state.Report!.Completeness);
        Assert.Equal("backup.resultCreated", state.Report.SummaryKey); Assert.False(state.Report.RequiresAttention);
    }

    /// <summary>Close and Cancel request cancellation without making the worker idle; a late request cannot rewrite actual publication as cancelled.</summary>
    [Fact]
    public void ClosingKeepsTheWorkerOwnedUntilTheActualResultArrives()
    {
        BackupDialogState state = new(captureAvailable: true);
        state.Begin(BackupDialogOperation.Create);
        Assert.False(state.RequestClose()); Assert.True(state.CancellationRequested); Assert.True(state.IsBusy);
        Assert.Throws<InvalidOperationException>(() => state.Begin(BackupDialogOperation.Verify));
        Assert.True(state.RequestCancel()); Assert.True(state.IsBusy);
        state.CompleteCreate(new Engine.BackupResult(true, false, Guid.NewGuid(), @"C:\Private\Published.zip", Engine.BackupCompleteness.PersistedDataOnly));
        Assert.False(state.IsBusy); Assert.True(state.RequestClose());
        Assert.Equal("backup.resultCreated", state.Report!.SummaryKey); Assert.False(state.Report.RequiresAttention);
        Assert.Equal(@"C:\Private\Published.zip", state.Report.OutputPath);
        Assert.True(state.CancellationRequested);
    }

    /// <summary>Published uncertain output and retained staging are always visible warnings for both publication operations.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UncertainPublicationNeverBecomesCleanSuccess(bool extraction)
    {
        BackupDialogState state = new(captureAvailable: true);
        string output = extraction ? @"C:\Private\NewRecovery" : @"C:\Private\Backup.zip";
        state.Begin(extraction ? BackupDialogOperation.Extract : BackupDialogOperation.Create, @"C:\Private\Input.zip", output);
        Guid id = Guid.NewGuid();
        if (extraction) { state.CompleteExtraction(new Engine.RecoveryExtractionResult(true, true, output, id, @"C:\Private\RetainedStage")); }
        else { state.CompleteCreate(new Engine.BackupResult(true, true, id, output, Engine.BackupCompleteness.PersistedDataOnly, @"C:\Private\RetainedStage")); }
        Assert.Equal("backup.resultUncertain", state.Report!.SummaryKey); Assert.True(state.Report.RequiresAttention);
        Assert.Equal(output, state.Report.OutputPath); Assert.Equal(@"C:\Private\RetainedStage", state.Report.RetainedStagingDirectory);
        Assert.Equal(id, state.Report.BackupId); Assert.False(state.IsBusy);
    }

    /// <summary>Even a contradictory clean flag cannot hide retained staging or report an unpublished operation as successful.</summary>
    [Fact]
    public void RetainedStagingAndUnpublishedResultsAreNotGreen()
    {
        BackupDialogState state = new(captureAvailable: true);
        state.Begin(BackupDialogOperation.Create);
        state.CompleteCreate(new Engine.BackupResult(true, false, Guid.NewGuid(), @"C:\Private\Backup.zip", Engine.BackupCompleteness.PersistedDataOnly, @"C:\Private\Stage"));
        Assert.Equal("backup.resultUncertain", state.Report!.SummaryKey); Assert.True(state.Report.RequiresAttention);
        state.Begin(BackupDialogOperation.Extract);
        state.CompleteExtraction(new Engine.RecoveryExtractionResult(false, false, @"C:\Private\NewRecovery", Guid.NewGuid()));
        Assert.Equal("backup.resultNotPublished", state.Report!.SummaryKey); Assert.True(state.Report.RequiresAttention);
    }

    /// <summary>Failures retain input/output/staging paths without publishing success, even after cancellation was requested.</summary>
    [Fact]
    public void CancellationAndFailurePreserveUsefulLocations()
    {
        BackupDialogState state = new(captureAvailable: true);
        state.Begin(BackupDialogOperation.Extract, @"C:\Private\Source.zip", @"C:\Private\Existing");
        state.RequestCancel(); state.Fail("backup.stagingRetained", @"C:\Private\Stage");
        Assert.Equal("backup.stagingRetained", state.Report!.SummaryKey);
        Assert.Equal(@"C:\Private\Source.zip", state.Report.InputPath); Assert.Equal(@"C:\Private\Existing", state.Report.OutputPath);
        Assert.Equal(@"C:\Private\Stage", state.Report.RetainedStagingDirectory); Assert.True(state.Report.RequiresAttention);
        state.Begin(BackupDialogOperation.Verify, @"C:\Private\Source.zip");
        state.RequestCancel(); state.Fail("backup.cancelled");
        Assert.Equal("backup.cancelled", state.Report!.SummaryKey); Assert.Null(state.Report.OutputPath);
    }

    /// <summary>Independent database windows are copied immutably, and extraction never borrows coverage or counts from a previous verification.</summary>
    [Fact]
    public void VerificationMetadataIsImmutableAndCannotLeakIntoExtraction()
    {
        BackupDialogState state = new(captureAvailable: true);
        state.Begin(BackupDialogOperation.Verify, @"C:\Private\Source.zip");
        DateTimeOffset at = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Engine.BackupDatabaseCapture[] captures = [new("workspace", true, "workspace-v1", at, at.AddSeconds(2)), new("personal", false, "personal-v1", null, null)];
        Engine.BackupFile[] files = [new("snapshots/workspace.snapshot.sqlite3", 1234, new string('a', 64))];
        state.CompleteVerification(Guid.NewGuid(), Engine.BackupCompleteness.CapturedDraftsIncluded, files, captures);
        captures[0] = captures[0] with { CaptureCompletedUtc = at.AddDays(1) };
        Assert.Equal(at.AddSeconds(2), state.Report!.DatabaseCaptures![0].CaptureCompletedUtc);
        Assert.Equal(1234, state.Report.TotalBytes); Assert.Equal(1, state.Report.FileCount);
        Assert.False(state.Report.DatabaseCaptures[1].Present);
        state.Begin(BackupDialogOperation.Extract, @"C:\Private\Other.zip", @"C:\Private\NewRecovery");
        Assert.Null(state.Report);
        state.CompleteExtraction(new Engine.RecoveryExtractionResult(true, false, @"C:\Private\NewRecovery", Guid.NewGuid()));
        Assert.Equal("backup.resultExtracted", state.Report!.SummaryKey);
        Assert.Null(state.Report.Completeness); Assert.Null(state.Report.DatabaseCaptures); Assert.Null(state.Report.FileCount);
        Assert.False(new Engine.RecoveryExtractionResult(true, false, @"C:\Private\NewRecovery", Guid.NewGuid()).ActivationAvailable);
    }

    /// <summary>Nested paths, device aliases, ambiguous endings and invalid Unicode cannot become the new extraction leaf.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("../Other")]
    [InlineData("nested\\child")]
    [InlineData("C:\\Elsewhere")]
    [InlineData("source:stream")]
    [InlineData("NUL")]
    [InlineData("COM1.txt")]
    [InlineData("LPT²")]
    [InlineData("Trailing.")]
    [InlineData("Trailing ")]
    public void InvalidExtractionNamesAreRejectedWithoutFilesystemAccess(string name)
    {
        Assert.Throws<ArgumentException>(() => BackupDialogState.NewExtractionDirectory(@"C:\Private", name));
    }

    /// <summary>Unicode leaf names remain exact, while overlong or malformed strings and non-ZIP outputs fail before any engine work.</summary>
    [Fact]
    public void NewPathsAreExactBoundedAndHaveTheRequestedFormat()
    {
        string leaf = new string('a', 79) + "🩺";
        Assert.Equal(@"C:\Private\" + leaf, BackupDialogState.NewExtractionDirectory(@"C:\Private\", leaf));
        Assert.Throws<ArgumentException>(() => BackupDialogState.NewExtractionDirectory(@"C:\Private", leaf + "x"));
        Assert.Throws<ArgumentException>(() => BackupDialogState.NewExtractionDirectory(@"C:\Private", "\uD800"));
        Assert.Throws<ArgumentException>(() => BackupDialogState.NewExtractionDirectory("relative", "NewFolder"));
        Assert.Equal(@"C:\Private\New.ZIP", BackupDialogState.NewArchivePath(@"C:\Private\New.ZIP"));
        Assert.Throws<ArgumentException>(() => BackupDialogState.NewArchivePath(@"C:\Private\New.txt"));
        Assert.Throws<ArgumentException>(() => BackupDialogState.NewArchivePath("relative.zip"));
    }

    /// <summary>Completed report states and cancellation notices have real resources in both languages without creating UI objects.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void StateMessagesAreLocalized(string language)
    {
        LocalizationService text = new(language);
        foreach (string key in new[] { "backup.resultCreated", "backup.resultVerified", "backup.resultExtracted", "backup.resultUncertain", "backup.resultNotPublished",
            "backup.cancelRequested", "backup.coveragePersisted", "backup.coverageCaptured", "backup.coverageUnknown", "backup.confirmSavedOnly", "backup.invalidArchiveOutput" })
        { Assert.False(text[key].StartsWith('[')); }
    }
}
