using StudyDesk.Launcher;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Maintenance.Tests;

/// <summary>Checks real personal SQLite files and their exact durable records across isolated binary maintenance.</summary>
public sealed partial class MaintenanceEngineTests
{
    /// <summary>Verifies both binary rollback and committed-update recovery preserve real sibling personal data through uninstall.</summary>
    [Theory]
    [InlineData("update_published", false)]
    [InlineData("update_committed", true)]
    public async Task RealPersonalDataSurvivesUpdateRecoveryAndUninstall(string boundary, bool committed)
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        string dataDirectory = Path.Combine(files.Owner, "PersonalData");
        PersonalDataSnapshot expected = await SeedPersonalDataAsync(dataDirectory);
        Assert.Equal("SQLite format 3\0"u8.ToArray(), File.ReadAllBytes(Path.Combine(dataDirectory, PersonalStudyStore.DatabaseFileName))[..16]);
        await AssertPersonalDataAsync(dataDirectory, expected);
        Dictionary<string, byte[]> beforeUpdate = CapturePrivateFiles(dataDirectory);
        UpdatePlan update = UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        MaintenanceTestHooks.Boundary = value =>
        {
            if (value == boundary) { throw new IOException("Synthetic maintenance interruption with personal SQLite data outside the install root."); }
        };
        UpdateResult updated;
        try { updated = await update.ApplyAsync(); }
        finally { MaintenanceTestHooks.Boundary = null; }
        Assert.Equal(committed, updated.Committed);
        Assert.True(updated.RecoveryRequired);
        AssertPrivateFilesUnchanged(dataDirectory, beforeUpdate);
        await AssertPersonalDataAsync(dataDirectory, expected);

        Dictionary<string, byte[]> beforeRecovery = CapturePrivateFiles(dataDirectory);
        RecoveryResult recovered = await MaintenanceRecovery.RecoverAsync(files.Root);
        Assert.Equal(committed ? RecoveryOutcome.UpdateCompletedAfterCommit : RecoveryOutcome.UpdateRolledBackBeforeCommit, recovered.Outcome);
        Assert.False(recovered.HasPendingWork);
        Assert.Equal(committed ? "0.2.0" : "0.1.0", LaunchPlan.Create(files.Root).Version);
        AssertPrivateFilesUnchanged(dataDirectory, beforeRecovery);
        await AssertPersonalDataAsync(dataDirectory, expected);

        Dictionary<string, byte[]> beforeRemoval = CapturePrivateFiles(dataDirectory);
        UninstallPlan removal = UninstallPlan.Create(files.Root);
        UninstallResult removed = await removal.ApplyAsync();
        Assert.False(removed.RecoveryRequired);
        Assert.False(removed.CancellationRequested);
        Assert.Equal(removal.FilesToDelete.Count, removed.DeletedFiles);
        Assert.Contains("Uninstaller.exe", removed.RemainingFiles);
        Assert.Contains(InstallationLease.RelativeLockPath, removed.RemainingFiles);
        Assert.False(File.Exists(files.ManifestPath));
        AssertPrivateFilesUnchanged(dataDirectory, beforeRemoval);
        await AssertPersonalDataAsync(dataDirectory, expected);
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies an untracked real personal database inside the install root blocks update and remains explicitly preserved by uninstall.</summary>
    [Fact]
    public async Task UnknownRealPersonalDatabaseInsideRootIsPreservedAndBlocksUpdate()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        PersonalDataSnapshot expected = await SeedPersonalDataAsync(files.Root);
        string databasePath = Path.Combine(files.Root, PersonalStudyStore.DatabaseFileName);
        byte[] beforeRejectedUpdate = File.ReadAllBytes(databasePath);
        Exception? rejected = Record.Exception(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
        Assert.IsType<InvalidDataException>(rejected);
        Assert.Equal(beforeRejectedUpdate, File.ReadAllBytes(databasePath));
        await AssertPersonalDataAsync(files.Root, expected);

        byte[] beforeRemoval = File.ReadAllBytes(databasePath);
        UninstallPlan removal = UninstallPlan.Create(files.Root);
        Assert.Contains(PersonalStudyStore.DatabaseFileName, removal.PreservedUnknownFiles);
        Assert.DoesNotContain(removal.FilesToDelete, file => file.RelativePath == PersonalStudyStore.DatabaseFileName);
        UninstallResult removed = await removal.ApplyAsync();
        Assert.False(removed.RecoveryRequired);
        Assert.Contains(PersonalStudyStore.DatabaseFileName, removed.RemainingFiles);
        Assert.Equal(beforeRemoval, File.ReadAllBytes(databasePath));
        await AssertPersonalDataAsync(files.Root, expected);
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Commits distinct synthetic task transitions, stable calendar dates and edited exam/event revisions to a real SQLite store.</summary>
    private static async Task<PersonalDataSnapshot> SeedPersonalDataAsync(string directory)
    {
        SyntheticPersonalClock clock = new();
        using PersonalStudyStore store = new(directory, clock);
        PersonalTaskDraft task = new(Guid.NewGuid(), "Synthetic maintenance task", "Task revision one", TaskPriority.High,
            new DateOnly(2026, 10, 25), PersonalTaskState.Open);
        PersonalTask open = await store.SaveTaskAsync(task, 0);
        clock.Advance();
        PersonalTask completed = await store.SaveTaskAsync(task with { State = PersonalTaskState.Completed }, open.Version);
        clock.Advance();
        await store.SaveTaskAsync(task with { Notes = "Task reopened with original completion retained in history" }, completed.Version);
        clock.Advance();
        PersonalCalendarDraft calendar = new(Guid.NewGuid(), "Synthetic all-day event", "Calendar revision one",
            new AllDaySchedule(new(2026, 10, 25), new(2026, 10, 27)));
        PersonalCalendarEvent firstEvent = await store.SaveEventAsync(calendar, 0);
        clock.Advance();
        await store.SaveEventAsync(calendar with { Notes = "Calendar revision two" }, firstEvent.Version);
        clock.Advance();
        PersonalExamDraft exam = new(Guid.NewGuid(), "Synthetic maintenance exam", "Exam revision one", 6m, ExamOutcome.Passed,
            new DateOnly(2026, 7, 15), 27, false);
        PersonalExam firstExam = await store.SaveExamAsync(exam, 0);
        clock.Advance();
        await store.SaveExamAsync(exam with { Notes = "Exam revision two", Grade = 30, Honors = true }, firstExam.Version);
        PersonalDataSnapshot snapshot = await ReadPersonalSnapshotAsync(store);
        Assert.Equal(3, Assert.Single(snapshot.Tasks).Version);
        Assert.Equal(PersonalTaskState.Open, snapshot.Tasks[0].State);
        Assert.Null(snapshot.Tasks[0].CompletedAtUtc);
        Assert.Equal(new DateOnly(2026, 10, 25), snapshot.Tasks[0].DueDate);
        Assert.Collection(snapshot.History,
            transition => { Assert.Equal(TaskTransitionKind.Completed, transition.Kind); Assert.Equal(2, transition.Version); },
            transition => { Assert.Equal(TaskTransitionKind.Reopened, transition.Kind); Assert.Equal(3, transition.Version); });
        Assert.Equal(3, snapshot.TaskRevisions.Length);
        Assert.Equal(2, snapshot.EventRevisions.Length);
        Assert.Equal(2, snapshot.ExamRevisions.Length);
        Assert.Equal(new AllDaySchedule(new(2026, 10, 25), new(2026, 10, 27)), Assert.Single(snapshot.Events).Schedule);
        Assert.Null(snapshot.Events[0].StartUtc);
        Assert.Null(snapshot.Events[0].EndUtc);
        return snapshot;
    }

    /// <summary>Opens and disposes a fresh store for every phase and compares complete snapshots, payload JSON, timestamps and history.</summary>
    private static async Task AssertPersonalDataAsync(string directory, PersonalDataSnapshot expected)
    {
        using PersonalStudyStore reopened = new(directory);
        PersonalDataSnapshot actual = await ReadPersonalSnapshotAsync(reopened);
        Assert.Equal(expected.Tasks, actual.Tasks);
        Assert.Equal(expected.Events, actual.Events);
        Assert.Equal(expected.Exams, actual.Exams);
        Assert.Equal(expected.History, actual.History);
        Assert.Equal(expected.TaskRevisions, actual.TaskRevisions);
        Assert.Equal(expected.EventRevisions, actual.EventRevisions);
        Assert.Equal(expected.ExamRevisions, actual.ExamRevisions);
        Assert.Equal(expected.ExamSummary, actual.ExamSummary);
    }

    /// <summary>Captures each public durable read contract without making a new mutation or hiding trashed records.</summary>
    private static async Task<PersonalDataSnapshot> ReadPersonalSnapshotAsync(PersonalStudyStore store)
    {
        PersonalTask[] tasks = (await store.GetTasksAsync(includeTrashed: true)).ToArray();
        PersonalCalendarEvent[] events = (await store.GetEventsAsync(includeTrashed: true)).ToArray();
        PersonalExam[] exams = (await store.GetExamsAsync(includeTrashed: true)).ToArray();
        Guid taskId = Assert.Single(tasks).Id;
        Guid eventId = Assert.Single(events).Id;
        Guid examId = Assert.Single(exams).Id;
        return new PersonalDataSnapshot(tasks, events, exams,
            (await store.GetTaskHistoryAsync(taskId)).ToArray(),
            (await store.GetRevisionsAsync(taskId)).ToArray(),
            (await store.GetRevisionsAsync(eventId)).ToArray(),
            (await store.GetRevisionsAsync(examId)).ToArray(), await store.GetExamSummaryAsync());
    }

    /// <summary>Reads only an explicitly owned sibling data directory to detect even unrequested file-byte changes before reopening SQLite.</summary>
    private static Dictionary<string, byte[]> CapturePrivateFiles(string directory) => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
        .ToDictionary(path => Path.GetRelativePath(directory, path), File.ReadAllBytes, StringComparer.Ordinal);

    /// <summary>Checks the complete data file set and contents before a new store connection can perform SQLite housekeeping.</summary>
    private static void AssertPrivateFilesUnchanged(string directory, Dictionary<string, byte[]> before)
    {
        Dictionary<string, byte[]> after = CapturePrivateFiles(directory);
        Assert.Equal(before.Keys.Order(StringComparer.Ordinal), after.Keys.Order(StringComparer.Ordinal));
        foreach ((string relative, byte[] bytes) in before) { Assert.Equal(bytes, after[relative]); }
    }

    /// <summary>Retains exact immutable public values, including every recovery revision's original JSON payload.</summary>
    private sealed record PersonalDataSnapshot(PersonalTask[] Tasks, PersonalCalendarEvent[] Events, PersonalExam[] Exams,
        TaskTransition[] History, PersonalRevision[] TaskRevisions, PersonalRevision[] EventRevisions,
        PersonalRevision[] ExamRevisions, ExamSummary ExamSummary);

    /// <summary>Provides distinct deterministic UTC revision times without changing the machine clock.</summary>
    private sealed class SyntheticPersonalClock : TimeProvider
    {
        private DateTimeOffset instant = new(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        internal void Advance() => instant = instant.AddMinutes(1);
        public override DateTimeOffset GetUtcNow() => instant;
    }
}
