using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Personal.Core;
using StudyDesk.Server.Core.Storage;
using StudyDesk.Server.Personal;
using Xunit;

namespace StudyDesk.Sync.Integration.Tests;

/// <summary>Exercises two independent SQLite personal archives against the same trusted server store without any network listener.</summary>
public sealed class PersonalOwnerSynchronizationTests
{
    private static readonly string[] PositiveOutcomes = ["accepted", "already_present"];
    /// <summary>Combines distinct initial data without partitioning the owner archive by device token or losing decimal exam facts.</summary>
    [Fact]
    public async Task InitialDesktopAndLaptopDataShareOneOwnerArchive()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask task = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Desktop task", "Original private task", TaskPriority.High,
            new DateOnly(2026, 11, 29), PersonalTaskState.Open), 0);
        PersonalExam exam = await fixture.Laptop.SaveExamAsync(new(Guid.NewGuid(), "Laptop examination", "Exact decimal credits", 7.50m,
            ExamOutcome.Recognized, new DateOnly(2026, 11, 28), 27, false, true), 0);
        PersonalSyncSession desktop = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        PersonalSyncSession laptop = await BindAsync(fixture.Laptop, fixture.Server, fixture.LaptopDevice);
        Assert.NotEqual(desktop.DeviceId, laptop.DeviceId);
        Assert.Equal(desktop.Binding, laptop.Binding);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        PersonalTask replicatedTask = Assert.Single(await fixture.Laptop.GetTasksAsync());
        PersonalExam replicatedExam = Assert.Single(await fixture.Desktop.GetExamsAsync());
        Assert.Equal(State(PersonalItemKind.Task, task), State(PersonalItemKind.Task, replicatedTask));
        Assert.Equal(State(PersonalItemKind.Exam, exam), State(PersonalItemKind.Exam, replicatedExam));
        Assert.Equal(exam.UpdatedAtUtc, replicatedExam.UpdatedAtUtc);
        Assert.Equal(exam.Credits, replicatedExam.Credits);
        Assert.True(replicatedExam.IncludeInAverage);
        Assert.Equal(27, replicatedExam.Grade);
    }

    /// <summary>Keeps frozen bytes on a lost response and does not acknowledge a later local edit with an earlier receipt.</summary>
    [Fact]
    public async Task LostReplyReplaysOriginalReceiptAndPreservesNewerLocalEdit()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask original = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Original", "", TaskPriority.None, null, PersonalTaskState.Open), 0);
        PersonalSyncSession session = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        PersonalAccess access = await fixture.Server.AccessAsync(session.DeviceId);
        PersonalPushRequest frozen = await fixture.Desktop.FreezePendingAsync(session, access);
        Assert.NotEmpty(frozen.Operations);
        byte[] originalBytes = PersonalSyncWire.Serialize(frozen);
        PersonalPushResponse accepted = await fixture.Server.PushAsync(session.DeviceId, frozen);
        PersonalTask newer = await fixture.Desktop.SaveTaskAsync(new(original.Id, "Newer offline draft", "Still pending", TaskPriority.High, null,
            PersonalTaskState.Open), original.Version);
        PersonalPushRequest retry = await fixture.Desktop.FreezePendingAsync(session, await fixture.Server.AccessAsync(session.DeviceId));
        Assert.Equal(originalBytes, PersonalSyncWire.Serialize(retry));
        PersonalPushResponse replay = await fixture.Server.PushAsync(session.DeviceId, retry);
        Assert.Equal(PersonalSyncWire.Serialize(accepted.Receipts), PersonalSyncWire.Serialize(replay.Receipts));
        await fixture.Desktop.ApplyReceiptsAsync(session, access, frozen, replay);
        Assert.Equal(newer.Title, (await fixture.Desktop.GetTaskAsync(original.Id))!.Title);
        await SynchronizeAsync(fixture.Desktop, session, fixture.Server);
        PersonalRecord head = Assert.Single((await SnapshotAsync(fixture.Server, session.Binding)).SelectMany(chunk => chunk.Entries), entry => entry.Record is not null).Record!;
        Assert.Equal(State(PersonalItemKind.Task, newer), head.StateSha256);
    }

    /// <summary>Transfers two real offline task transitions independently, preserving the original occurrence times on the other computer.</summary>
    [Fact]
    public async Task OfflineCompletionAndReopeningAreNotCoalesced()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask initial = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Study chapter", "", TaskPriority.Medium, null,
            PersonalTaskState.Open), 0);
        PersonalSyncSession desktop = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        PersonalSyncSession laptop = await BindAsync(fixture.Laptop, fixture.Server, fixture.LaptopDevice);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        PersonalTask completed = await fixture.Desktop.SaveTaskAsync(new(initial.Id, initial.Title, initial.Notes, initial.Priority, initial.DueDate,
            PersonalTaskState.Completed), (await fixture.Desktop.GetTaskAsync(initial.Id))!.Version);
        PersonalTask reopened = await fixture.Desktop.SaveTaskAsync(new(initial.Id, initial.Title, initial.Notes, initial.Priority, initial.DueDate,
            PersonalTaskState.Open), completed.Version);
        TaskTransition[] actions = (await fixture.Desktop.GetTaskHistoryAsync(initial.Id)).ToArray();
        Assert.Equal(new[] { TaskTransitionKind.Completed, TaskTransitionKind.Reopened }, actions.Select(action => action.Kind));
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        PersonalTask downloaded = (await fixture.Laptop.GetTaskAsync(initial.Id))!;
        Assert.Equal(State(PersonalItemKind.Task, reopened), State(PersonalItemKind.Task, downloaded));
        PersonalHistoryPage history = await fixture.Server.HistoryAsync(desktop.Binding, initial.Id, "accepted", null, null);
        PersonalTransition[] accepted = history.Entries.Where(entry => entry.Operation.Transition is not null)
            .Reverse().Select(entry => entry.Operation.Transition!).ToArray();
        Assert.Equal(actions.Select(action => action.Kind), accepted.Select(action => action.Kind));
        Assert.Equal(actions.Select(action => action.OccurredAtUtc), accepted.Select(action => action.OccurredAtUtc));
        Assert.Equal(2, accepted.Select(action => action.TransitionId).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>Preserves date-only and explicit timed values while allocating a different receiving local CAS revision.</summary>
    [Fact]
    public async Task CalendarFactsRemainIdenticalAcrossBothComputers()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalCalendarEvent timed = await fixture.Desktop.SaveEventAsync(new(Guid.NewGuid(), "Exact timed event", "No clock conversion on import",
            new TimedSchedule(new DateTime(2026, 11, 29, 9, 15, 0, DateTimeKind.Unspecified),
                new DateTime(2026, 11, 29, 10, 45, 0, DateTimeKind.Unspecified), "UTC", TimeSpan.Zero, TimeSpan.Zero)), 0);
        PersonalCalendarEvent allDay = await fixture.Desktop.SaveEventAsync(new(Guid.NewGuid(), "All-day interval", "End exclusive",
            new AllDaySchedule(new DateOnly(2026, 11, 29), new DateOnly(2026, 12, 2))), 0);
        PersonalSyncSession desktop = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        PersonalSyncSession laptop = await BindAsync(fixture.Laptop, fixture.Server, fixture.LaptopDevice);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        foreach (PersonalCalendarEvent original in new[] { timed, allDay })
        {
            PersonalCalendarEvent downloaded = (await fixture.Laptop.GetEventAsync(original.Id))!;
            Assert.Equal(State(PersonalItemKind.CalendarEvent, original), State(PersonalItemKind.CalendarEvent, downloaded));
            Assert.Equal(original.Schedule, downloaded.Schedule);
            Assert.Equal(original.StartUtc, downloaded.StartUtc);
            Assert.Equal(original.EndUtc, downloaded.EndUtc);
            Assert.Equal(original.UpdatedAtUtc, downloaded.UpdatedAtUtc);
        }
    }

    /// <summary>Reviews read-only and migrates exact legacy JSON without normalizing its whitespace, source UTC or local CAS.</summary>
    [Fact]
    public async Task BindingReviewAndMigrationPreserveExactLegacySnapshots()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask original = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Raw legacy snapshot", "Preserve exact text", TaskPriority.Low, null, PersonalTaskState.Open), 0);
        string path = Path.Combine(fixture.DesktopDirectory, PersonalStudyStore.DatabaseFileName);
        string raw = " \n" + PersonalSnapshotCodec.Encode(original) + "\n ";
        using (SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE personal_items SET payload=$raw; UPDATE personal_revisions SET payload=$raw;";
            command.Parameters.AddWithValue("$raw", raw);
            command.ExecuteNonQuery();
        }
        byte[] before = File.ReadAllBytes(path);
        PersonalAccess access = await fixture.Server.AccessAsync(fixture.DesktopDevice);
        var preview = await fixture.Desktop.GetBindingPreviewAsync(new("https://sync.example.invalid", access));
        Assert.Equal(before, File.ReadAllBytes(path));
        await fixture.Desktop.EnableSynchronizationAsync();
        Assert.Equal(original, await fixture.Desktop.GetTaskAsync(original.Id));
        Assert.Equal(raw, Assert.Single(await fixture.Desktop.GetRevisionsAsync(original.Id)).PayloadJson);
        PersonalSyncSession session = await fixture.Desktop.ConfirmBindingAsync(preview, true);
        PersonalSyncView view = await fixture.Desktop.GetSyncViewAsync();
        Assert.Equal(session, view.Session);
        Assert.Equal("pending", view.State);
        Assert.True(view.PendingHistoryCount > 0);
    }

    /// <summary>Refuses upload authorization when the explicit existing-data consent was not supplied.</summary>
    [Fact]
    public async Task MissingUploadConsentLeavesAllDataLocal()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask original = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Private before consent", "", TaskPriority.None, null, PersonalTaskState.Open), 0);
        var preview = await fixture.Desktop.GetBindingPreviewAsync(new("https://sync.example.invalid", await fixture.Server.AccessAsync(fixture.DesktopDevice)));
        await fixture.Desktop.EnableSynchronizationAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Desktop.ConfirmBindingAsync(preview, false));
        PersonalSyncView view = await fixture.Desktop.GetSyncViewAsync();
        Assert.Null(view.Session);
        Assert.Equal(0, view.PendingCount);
        Assert.Equal(original, Assert.Single(view.Tasks));
    }

    /// <summary>Rejects a consent preview made before another local edit instead of uploading unseen newly authored data.</summary>
    [Fact]
    public async Task StaleBindingPreviewCannotAuthorizeLaterLocalWork()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask original = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Reviewed original", "", TaskPriority.None, null, PersonalTaskState.Open), 0);
        var preview = await fixture.Desktop.GetBindingPreviewAsync(new("https://sync.example.invalid", await fixture.Server.AccessAsync(fixture.DesktopDevice)));
        PersonalTask newer = await fixture.Desktop.SaveTaskAsync(new(original.Id, "Unreviewed later draft", "", TaskPriority.None, null, PersonalTaskState.Open), original.Version);
        await fixture.Desktop.EnableSynchronizationAsync();
        await Assert.ThrowsAsync<System.Data.DBConcurrencyException>(() => fixture.Desktop.ConfirmBindingAsync(preview, true));
        PersonalSyncView view = await fixture.Desktop.GetSyncViewAsync();
        Assert.Null(view.Session);
        Assert.Equal(0, view.PendingCount);
        Assert.Equal(newer, Assert.Single(view.Tasks));
    }

    /// <summary>Recognizes the migrated database on restart and keeps its persisted association and original snapshot format.</summary>
    [Fact]
    public async Task RestartRecognizesVersion2WithoutDowngrade()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalSyncSession session = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        await SynchronizeAsync(fixture.Desktop, session, fixture.Server);
        using PersonalStudyStore reopened = new(fixture.DesktopDirectory);
        await reopened.InitializeAsync();
        PersonalSyncView view = await reopened.GetSyncViewAsync();
        Assert.Equal(2, view.DatabaseVersion);
        Assert.Equal(session, view.Session);
        Assert.Equal("synchronized", view.State);
        Assert.Equal(1, PersonalSchema.CurrentVersion);
    }

    /// <summary>Refuses a migrated database with a removed legacy fence instead of rebuilding or downgrading its schema.</summary>
    [Fact]
    public async Task MissingLegacyFencePreventsVersion2Initialization()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        await fixture.Desktop.EnableSynchronizationAsync();
        string path = Path.Combine(fixture.DesktopDirectory, PersonalStudyStore.DatabaseFileName);
        using (SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "DROP TRIGGER personal_items_v2_block_update;";
            command.ExecuteNonQuery();
        }
        using PersonalStudyStore reopened = new(fixture.DesktopDirectory);
        await Assert.ThrowsAsync<InvalidDataException>(() => reopened.InitializeAsync());
        using SqliteConnection inspect = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        inspect.Open();
        using SqliteCommand version = inspect.CreateCommand();
        version.CommandText = "PRAGMA user_version;";
        Assert.Equal(2L, version.ExecuteScalar());
    }

    /// <summary>Seeds the original completed state before edits made while synchronization is enabled but not yet bound.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnboundLegacyEditsKeepTheirOriginalSeedAndActualTransitions(bool reopen)
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask original = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Legacy completed task", "", TaskPriority.Medium, null,
            PersonalTaskState.Completed), 0);
        await fixture.Desktop.EnableSynchronizationAsync();
        PersonalTask changed = await fixture.Desktop.SaveTaskAsync(new(original.Id, "Edited while still local", "Unbound offline work", original.Priority, original.DueDate,
            reopen ? PersonalTaskState.Open : PersonalTaskState.Completed), original.Version);
        PersonalSyncSession session = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        await SynchronizeAsync(fixture.Desktop, session, fixture.Server);
        PersonalHistoryPage accepted = await fixture.Server.HistoryAsync(session.Binding, original.Id, "accepted", null, null);
        PersonalHistoryEntry seed = Assert.Single(accepted.Entries, entry => entry.Operation.Command == "seedRecord");
        Assert.Null(seed.Operation.Transition);
        Assert.Equal(State(PersonalItemKind.Task, original), seed.AcceptedRecord!.StateSha256);
        PersonalTransition[] transitions = accepted.Entries.Where(entry => entry.Operation.Transition is not null).Select(entry => entry.Operation.Transition!).ToArray();
        Assert.Equal(reopen ? 1 : 0, transitions.Length);
        if (reopen) { Assert.Equal(TaskTransitionKind.Reopened, Assert.Single(transitions).Kind); }
        PersonalRecord head = Assert.Single((await SnapshotAsync(fixture.Server, session.Binding)).SelectMany(chunk => chunk.Entries), entry => entry.Record is not null).Record!;
        Assert.Equal(State(PersonalItemKind.Task, changed), head.StateSha256);
    }

    /// <summary>Authors a new edit against the imported remote head, while retaining exact predecessors only for continuing pending local work.</summary>
    [Fact]
    public async Task AlternatingDesktopLaptopDesktopEditsUseTheDisplayedRemoteBase()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask first = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "First desktop revision", "", TaskPriority.None, null, PersonalTaskState.Open), 0);
        PersonalSyncSession desktop = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        PersonalSyncSession laptop = await BindAsync(fixture.Laptop, fixture.Server, fixture.LaptopDevice);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        PersonalTask laptopHead = (await fixture.Laptop.GetTaskAsync(first.Id))!;
        await fixture.Laptop.SaveTaskAsync(new(first.Id, "Second laptop revision", "", TaskPriority.Low, null, PersonalTaskState.Open), laptopHead.Version);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        PersonalTask imported = (await fixture.Desktop.GetTaskAsync(first.Id))!;
        Assert.Equal("Second laptop revision", imported.Title);
        PersonalTask third = await fixture.Desktop.SaveTaskAsync(new(first.Id, "Third desktop revision", "", TaskPriority.High, null, PersonalTaskState.Open), imported.Version);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        Assert.Equal(State(PersonalItemKind.Task, third), State(PersonalItemKind.Task, (await fixture.Laptop.GetTaskAsync(first.Id))!));
        Assert.Equal(0, (await fixture.Desktop.GetSyncViewAsync()).IssueCount);
    }

    /// <summary>Resolves a whole rejected record explicitly while keeping rejected task actions separate from accepted business history.</summary>
    [Theory]
    [InlineData("local")]
    [InlineData("server")]
    public async Task WholeRecordDecisionPreservesBothBranchesWithoutInventingTaskActions(string choice)
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask initial = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Original task", "", TaskPriority.None, null, PersonalTaskState.Open), 0);
        PersonalSyncSession desktop = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        PersonalSyncSession laptop = await BindAsync(fixture.Laptop, fixture.Server, fixture.LaptopDevice);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        PersonalTask serverDraft = await fixture.Desktop.SaveTaskAsync(new(initial.Id, "Desktop completed", "Server branch", TaskPriority.High, null,
            PersonalTaskState.Completed), (await fixture.Desktop.GetTaskAsync(initial.Id))!.Version);
        PersonalTask localDraft = await fixture.Laptop.SaveTaskAsync(new(initial.Id, "Laptop completed", "Private rejected branch", TaskPriority.Low, null,
            PersonalTaskState.Completed), (await fixture.Laptop.GetTaskAsync(initial.Id))!.Version);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        PersonalPushResponse conflict = await PushAndPullAsync(fixture.Laptop, laptop, fixture.Server);
        Assert.Equal("conflict", Assert.Single(conflict.Receipts).Outcome);
        PersonalSyncIssue issue = Assert.Single(await fixture.Laptop.GetSyncIssuesAsync());
        PersonalRecord shown = (await fixture.Laptop.GetResolutionRemoteRecordAsync(laptop, issue.IssueId))!;
        PersonalAccess access = await fixture.Server.AccessAsync(laptop.DeviceId);
        PersonalResolutionPreview preview = await fixture.Laptop.GetResolutionPreviewAsync(laptop, access, issue.IssueId, shown);
        Guid decision = await fixture.Laptop.ResolveIssueAsync(laptop, access, preview, choice);
        Assert.NotEqual(Guid.Empty, decision);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        PersonalTask expected = choice == "local" ? localDraft : serverDraft;
        Assert.Equal(State(PersonalItemKind.Task, expected), State(PersonalItemKind.Task, (await fixture.Desktop.GetTaskAsync(initial.Id))!));
        PersonalHistoryPage accepted = await fixture.Server.HistoryAsync(laptop.Binding, initial.Id, "accepted", null, null);
        PersonalHistoryEntry resolution = Assert.Single(accepted.Entries, entry => entry.Operation.Command == "resolveRecord");
        Assert.Equal(decision, resolution.Operation.Resolution!.DecisionId);
        Assert.Null(resolution.Operation.Transition);
        PersonalTransition actual = Assert.Single(accepted.Entries.Where(entry => entry.Operation.Transition is not null).Select(entry => entry.Operation.Transition!));
        Assert.Equal(TaskTransitionKind.Completed, actual.Kind);
        Assert.Equal(serverDraft.CompletedAtUtc, actual.OccurredAtUtc);
        Assert.DoesNotContain(accepted.Entries, entry => entry.Operation.RevisionId == issue.LocalOperation.RevisionId);
        PersonalHistoryPage recovery = await fixture.Server.HistoryAsync(laptop.Binding, initial.Id, "recovery", null, null);
        Assert.Contains(recovery.Entries, entry => entry.Operation.RevisionId == issue.LocalOperation.RevisionId && entry.Operation.SnapshotJson == issue.LocalOperation.SnapshotJson);
        Assert.Empty(await fixture.Laptop.GetSyncIssuesAsync());
    }

    /// <summary>Retains a stale decision as recovery and never overwrites a server head changed after the displayed comparison.</summary>
    [Fact]
    public async Task ServerEditAfterComparisonProducesNewDecisionConflict()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask initial = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Initial", "", TaskPriority.None, null, PersonalTaskState.Open), 0);
        PersonalSyncSession desktop = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        PersonalSyncSession laptop = await BindAsync(fixture.Laptop, fixture.Server, fixture.LaptopDevice);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        await fixture.Desktop.SaveTaskAsync(new(initial.Id, "Server before comparison", "", TaskPriority.Low, null, PersonalTaskState.Open), (await fixture.Desktop.GetTaskAsync(initial.Id))!.Version);
        await fixture.Laptop.SaveTaskAsync(new(initial.Id, "Preserved local branch", "", TaskPriority.High, null, PersonalTaskState.Open), (await fixture.Laptop.GetTaskAsync(initial.Id))!.Version);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await PushAndPullAsync(fixture.Laptop, laptop, fixture.Server);
        PersonalSyncIssue issue = Assert.Single(await fixture.Laptop.GetSyncIssuesAsync());
        PersonalAccess access = await fixture.Server.AccessAsync(laptop.DeviceId);
        PersonalRecord shown = (await fixture.Laptop.GetResolutionRemoteRecordAsync(laptop, issue.IssueId))!;
        PersonalResolutionPreview preview = await fixture.Laptop.GetResolutionPreviewAsync(laptop, access, issue.IssueId, shown);
        await fixture.Laptop.ResolveIssueAsync(laptop, access, preview, "local");
        PersonalTask later = await fixture.Desktop.SaveTaskAsync(new(initial.Id, "New server revision after comparison", "", TaskPriority.Medium, null,
            PersonalTaskState.Open), (await fixture.Desktop.GetTaskAsync(initial.Id))!.Version);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        PersonalPushResponse stale = await PushAndPullAsync(fixture.Laptop, laptop, fixture.Server);
        Assert.Equal("conflict", Assert.Single(stale.Receipts).Outcome);
        PersonalRecord head = Assert.Single((await SnapshotAsync(fixture.Server, desktop.Binding)).SelectMany(chunk => chunk.Entries), entry => entry.Record is not null).Record!;
        Assert.Equal(State(PersonalItemKind.Task, later), head.StateSha256);
        Assert.NotEmpty(await fixture.Laptop.GetSyncIssuesAsync());
        PersonalRecoveryPage recovery = await fixture.Laptop.GetRecoveryRevisionsAsync();
        Assert.Contains(recovery.Items, entry => entry.RevisionId == issue.LocalOperation.RevisionId && entry.SnapshotJson == issue.LocalOperation.SnapshotJson);
    }

    /// <summary>Preserves a rejected completion and its blocked reopening as separate recoverable facts, resolving only the reviewed descendant head.</summary>
    [Fact]
    public async Task RejectedOfflineSuccessorCanBeReviewedWithoutPromotingItsTaskTransition()
    {
        using var fixture = await PersonalFiles.CreateAsync();
        PersonalTask initial = await fixture.Desktop.SaveTaskAsync(new(Guid.NewGuid(), "Original", "", TaskPriority.None, null, PersonalTaskState.Open), 0);
        PersonalSyncSession desktop = await BindAsync(fixture.Desktop, fixture.Server, fixture.DesktopDevice);
        PersonalSyncSession laptop = await BindAsync(fixture.Laptop, fixture.Server, fixture.LaptopDevice);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        await fixture.Desktop.SaveTaskAsync(new(initial.Id, "Desktop completed", "", TaskPriority.High, null, PersonalTaskState.Completed), (await fixture.Desktop.GetTaskAsync(initial.Id))!.Version);
        PersonalTask complete = await fixture.Laptop.SaveTaskAsync(new(initial.Id, "Laptop completed offline", "", TaskPriority.Low, null, PersonalTaskState.Completed), (await fixture.Laptop.GetTaskAsync(initial.Id))!.Version);
        PersonalTask reopen = await fixture.Laptop.SaveTaskAsync(new(initial.Id, "Laptop reopened offline", "", TaskPriority.Low, null, PersonalTaskState.Open), complete.Version);
        await SynchronizeAsync(fixture.Desktop, desktop, fixture.Server);
        Assert.Equal("conflict", Assert.Single((await PushAndPullAsync(fixture.Laptop, laptop, fixture.Server)).Receipts).Outcome);
        Assert.Equal("blocked", Assert.Single((await PushAndPullAsync(fixture.Laptop, laptop, fixture.Server)).Receipts).Outcome);
        PersonalSyncIssue blocked = Assert.Single(await fixture.Laptop.GetSyncIssuesAsync(), issue => issue.Outcome == "blocked");
        PersonalAccess access = await fixture.Server.AccessAsync(laptop.DeviceId);
        PersonalRecord shown = (await fixture.Laptop.GetResolutionRemoteRecordAsync(laptop, blocked.IssueId))!;
        PersonalResolutionPreview preview = await fixture.Laptop.GetResolutionPreviewAsync(laptop, access, blocked.IssueId, shown);
        await fixture.Laptop.ResolveIssueAsync(laptop, access, preview, "local");
        await SynchronizeAsync(fixture.Laptop, laptop, fixture.Server);
        PersonalRecord head = Assert.Single((await SnapshotAsync(fixture.Server, desktop.Binding)).SelectMany(chunk => chunk.Entries), entry => entry.Record is not null).Record!;
        Assert.Equal(State(PersonalItemKind.Task, reopen), head.StateSha256);
        PersonalHistoryPage accepted = await fixture.Server.HistoryAsync(laptop.Binding, initial.Id, "accepted", null, null);
        Assert.Single(accepted.Entries, entry => entry.Operation.Transition is not null);
        Assert.Null(Assert.Single(accepted.Entries, entry => entry.Operation.Command == "resolveRecord").Operation.Transition);
        PersonalHistoryPage recovery = await fixture.Server.HistoryAsync(laptop.Binding, initial.Id, "recovery", null, null);
        Assert.Contains(recovery.Entries, entry => entry.Operation.Transition?.Kind == TaskTransitionKind.Completed);
        Assert.Contains(recovery.Entries, entry => entry.Operation.Transition?.Kind == TaskTransitionKind.Reopened);
        Assert.Empty(await fixture.Laptop.GetSyncIssuesAsync());
    }

    /// <summary>Matches independent Python hashlib/struct vectors, including strict UTF-8 and UInt32 little-endian domain framing.</summary>
    [Fact]
    public void LegacyEventIdentitiesMatchIndependentGoldenVectors()
    {
        Guid item = Guid.Parse("11111111-1111-4111-8111-111111111111");
        DateTimeOffset instant = new DateTimeOffset(2026, 11, 29, 8, 9, 10, TimeSpan.Zero).AddTicks(1234567);
        string revision = PersonalEventIdentity.LegacyRevision(item, PersonalItemKind.Task, long.MaxValue, instant, "{\"fact\":\"caffè\"}");
        Assert.Equal("d8ee63c97a3797b07690f782b9d4f22f0bf35f6c0ce5a344531b9766936bfae6", revision);
        Assert.Equal("2f0fc7e1501174400d6b0a51c67acd9c4e72d6c8f7c17baa78002814bdbc384a",
            PersonalEventIdentity.LegacyTransition(item, long.MaxValue, TaskTransitionKind.Completed, instant, revision));
        Assert.NotEqual(revision, PersonalEventIdentity.LegacyRevision(item, PersonalItemKind.Task, long.MaxValue - 1, instant, "{\"fact\":\"caffè\"}"));
        Assert.NotEqual(revision, PersonalEventIdentity.LegacyRevision(item, PersonalItemKind.Task, long.MaxValue, instant, "{ \"fact\":\"caffè\"}"));
    }

    /// <summary>Requires a separately persisted nonce for each real local event and never derives uniqueness from wall-clock ordering.</summary>
    [Fact]
    public void NativeEventIdentitiesRemainStableButDistinctForDifferentNonces()
    {
        Guid item = Guid.NewGuid();
        Guid replica = Guid.NewGuid();
        Guid nonce = Guid.NewGuid();
        DateTimeOffset instant = new(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
        string revision = PersonalEventIdentity.NativeRevision(nonce, replica, item, PersonalItemKind.Task, 1, instant, "{}");
        Assert.Equal(revision, PersonalEventIdentity.NativeRevision(nonce, replica, item, PersonalItemKind.Task, 1, instant, "{}"));
        Assert.NotEqual(revision, PersonalEventIdentity.NativeRevision(Guid.NewGuid(), replica, item, PersonalItemKind.Task, 1, instant, "{}"));
        string transition = PersonalEventIdentity.NativeTransition(nonce, item, 1, TaskTransitionKind.Completed, instant, revision);
        Assert.Equal(transition, PersonalEventIdentity.NativeTransition(nonce, item, 1, TaskTransitionKind.Completed, instant, revision));
        Assert.NotEqual(transition, PersonalEventIdentity.NativeTransition(Guid.NewGuid(), item, 1, TaskTransitionKind.Completed, instant, revision));
    }

    /// <summary>Rejects non-UTC provenance, empty identities, invalid enums and malformed original text before hashing.</summary>
    [Fact]
    public void EventIdentityRejectsInvalidSourceFacts()
    {
        Guid item = Guid.NewGuid();
        DateTimeOffset utc = new(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
        Assert.Throws<ArgumentException>(() => PersonalEventIdentity.LegacyRevision(Guid.Empty, PersonalItemKind.Task, 1, utc, "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => PersonalEventIdentity.LegacyRevision(item, (PersonalItemKind)99, 1, utc, "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => PersonalEventIdentity.LegacyRevision(item, PersonalItemKind.Task, 0, utc, "{}"));
        Assert.Throws<ArgumentException>(() => PersonalEventIdentity.LegacyRevision(item, PersonalItemKind.Task, 1, utc.ToOffset(TimeSpan.FromHours(1)), "{}"));
        Assert.Throws<System.Text.EncoderFallbackException>(() => PersonalEventIdentity.LegacyRevision(item, PersonalItemKind.Task, 1, utc, "\uD800"));
        Assert.Throws<ArgumentException>(() => PersonalEventIdentity.LegacyTransition(item, 1, TaskTransitionKind.Completed, utc, new string('A', 64)));
    }

    private static string State(PersonalItemKind kind, IPersonalItem item) => PersonalSnapshotCodec.StateSha256(kind, PersonalSnapshotCodec.Encode(item));

    private static async Task<PersonalSyncSession> BindAsync(PersonalStudyStore store, SqliteServerPersonalStore server, Guid device)
    {
        PersonalAccess access = await server.AccessAsync(device);
        var preview = await store.GetBindingPreviewAsync(new PersonalSyncAuthority("https://sync.example.invalid", access));
        await store.EnableSynchronizationAsync();
        return await store.ConfirmBindingAsync(preview, includeExistingLocalData: true);
    }

    private static async Task<PersonalPushResponse> PushAndPullAsync(PersonalStudyStore store, PersonalSyncSession session, SqliteServerPersonalStore server)
    {
        PersonalAccess access = await server.AccessAsync(session.DeviceId);
        PersonalPushRequest request = await store.FreezePendingAsync(session, access);
        Assert.NotEmpty(request.Operations);
        PersonalPushResponse response = await server.PushAsync(session.DeviceId, request);
        await store.ApplyReceiptsAsync(session, access, request, response);
        await store.ApplySnapshotAsync(session, await server.AccessAsync(session.DeviceId), await SnapshotAsync(server, session.Binding));
        return response;
    }

    private static async Task SynchronizeAsync(PersonalStudyStore store, PersonalSyncSession session, SqliteServerPersonalStore server)
    {
        for (int pass = 0; pass < 64; pass++)
        {
            PersonalAccess access = await server.AccessAsync(session.DeviceId);
            PersonalPushRequest request = await store.FreezePendingAsync(session, access);
            if (request.Operations.Count > 0)
            {
                PersonalPushResponse response = await server.PushAsync(session.DeviceId, request);
                await store.ApplyReceiptsAsync(session, access, request, response);
                Assert.All(response.Receipts, receipt => Assert.Contains(receipt.Outcome, PositiveOutcomes));
            }
            await store.ApplySnapshotAsync(session, await server.AccessAsync(session.DeviceId), await SnapshotAsync(server, session.Binding));
            if (request.Operations.Count == 0) { return; }
        }
        throw new InvalidOperationException("The synthetic synchronization did not drain its bounded queue.");
    }

    private static async Task<IReadOnlyList<PersonalSnapshotChunk>> SnapshotAsync(SqliteServerPersonalStore server, PersonalBinding binding)
    {
        List<PersonalSnapshotChunk> chunks = [];
        long offset = 0;
        long? cursor = null;
        for (int page = 0; page < 64; page++)
        {
            PersonalSnapshotChunk chunk = await server.SnapshotAsync(binding, offset, cursor);
            chunks.Add(chunk);
            cursor = chunk.Cursor;
            if (chunk.NextOffset is not long next) { return chunks; }
            Assert.True(next > offset);
            offset = next;
        }
        throw new InvalidOperationException("The synthetic snapshot did not terminate within its fixture limit.");
    }

    private sealed class PersonalFiles : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "StudyDesk.Personal.Integration-" + Guid.NewGuid().ToString("D"));
        private PersonalFiles()
        {
            Directory.CreateDirectory(root);
            Desktop = new(Path.Combine(root, "desktop"));
            Laptop = new(Path.Combine(root, "laptop"));
            Server = new(Path.Combine(root, "server"));
        }
        internal string DesktopDirectory => Path.Combine(root, "desktop");
        internal PersonalStudyStore Desktop { get; }
        internal PersonalStudyStore Laptop { get; }
        internal SqliteServerPersonalStore Server { get; }
        internal Guid DesktopDevice { get; } = Guid.NewGuid();
        internal Guid LaptopDevice { get; } = Guid.NewGuid();
        internal static async Task<PersonalFiles> CreateAsync()
        {
            PersonalFiles files = new();
            try
            {
                using SqliteServerWorkspaceStore workspace = new(Path.Combine(files.root, "server"));
                Guid serverId = (await workspace.GetSnapshotChunkAsync(0, null)).ServerId;
                await files.Server.InitializeAsync(serverId);
                return files;
            }
            catch { files.Dispose(); throw; }
        }
        public void Dispose()
        {
            Desktop.Dispose();
            Laptop.Dispose();
            string parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            if (Path.GetDirectoryName(Path.GetFullPath(root)) != parent || !Path.GetFileName(root).StartsWith("StudyDesk.Personal.Integration-", StringComparison.Ordinal)
                || File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            { throw new InvalidOperationException("The synthetic personal fixture escaped its owner directory."); }
            Directory.Delete(root, recursive: true);
        }
    }
}
