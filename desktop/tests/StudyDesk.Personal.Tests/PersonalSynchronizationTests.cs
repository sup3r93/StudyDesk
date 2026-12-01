using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Personal.Tests;

/// <summary>Exercises opt-in migration, immutable offline intents and inert downloads on real private synthetic SQLite files.</summary>
public sealed class PersonalSynchronizationTests
{
    private static readonly PersonalBinding Binding = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
    private static readonly Guid Device = Guid.NewGuid();
    private static PersonalAccess Access(long cursor = 0) => new(Binding, Device, "owner-private", PersonalSyncWire.Capability, cursor, PersonalSyncWire.Limits);
    private static PersonalTaskDraft Draft(Guid id, string title = "Synthetic", PersonalTaskState state = PersonalTaskState.Open) => new(id, title, "Private synthetic notes", TaskPriority.High, new DateOnly(2028, 2, 29), state);

    /// <summary>An explicit migration preserves v1 facts and blocks all three legacy tables against cached writers.</summary>
    [Theory]
    [InlineData("UTF-8")]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public async Task MigrationPreservesRawHistoryAndFencesInitializedLegacyWriter(string encoding)
    {
        using PersonalFixture files = new();
        await files.SqlAsync("PRAGMA encoding='" + encoding + "'; CREATE TABLE encoding_marker(x); DROP TABLE encoding_marker;");
        using PersonalStudyStore old = files.Open();
        PersonalTask original = await old.SaveTaskAsync(Draft(Guid.NewGuid()), 0);
        PersonalTask completed = await old.SaveTaskAsync(Draft(original.Id, state: PersonalTaskState.Completed), original.Version);
        PersonalTask reopened = await old.SaveTaskAsync(Draft(original.Id), completed.Version);
        PersonalRevision[] before = (await old.GetRevisionsAsync(original.Id)).ToArray();
        TaskTransition[] actions = (await old.GetTaskHistoryAsync(original.Id)).ToArray();
        using PersonalStudyStore modern = files.Open();
        PersonalBindingPreview preview = await modern.GetBindingPreviewAsync(new("https://example.invalid", Access()));
        Assert.Equal(1L, await NumberAsync(files, "PRAGMA user_version;"));
        await modern.EnableSynchronizationAsync();
        Assert.Equal(2L, await NumberAsync(files, "PRAGMA user_version;"));
        Assert.Equal(reopened, await modern.GetTaskAsync(original.Id));
        Assert.Equal(before, (await modern.GetRevisionsAsync(original.Id)).ToArray());
        Assert.Equal(actions, (await modern.GetTaskHistoryAsync(original.Id)).ToArray());
        Assert.Equal(9L, await NumberAsync(files, "SELECT count(*) FROM sqlite_schema WHERE type='trigger';"));
        await Assert.ThrowsAsync<SqliteException>(() => old.SaveTaskAsync(Draft(original.Id, "Must not overwrite"), reopened.Version));
        Assert.Equal(before, (await modern.GetRevisionsAsync(original.Id)).ToArray());
        PersonalSyncSession session = await modern.ConfirmBindingAsync(preview, true);
        PersonalPushRequest request = await modern.FreezePendingAsync(session, Access());
        PersonalOperation seed = Assert.Single(request.Operations, op => op.Command == "seedRecord");
        Assert.All(request.Operations.Where(op => op.Command == "importLegacyRevision"), op => Assert.NotEqual(seed.RevisionId, op.RevisionId));
        Assert.Null(seed.Transition);
        using PersonalStudyStore reopenedStore = files.Open();
        Assert.Equal(reopened, await reopenedStore.GetTaskAsync(original.Id));
        Assert.Equal(session, (await reopenedStore.GetSyncViewAsync()).Session);
    }

    /// <summary>First upload needs exact consent and an unchanged reviewed baseline; failed checks leave association and queue intact.</summary>
    [Fact]
    public async Task BindingConsentAndStalePreviewNeverAssociateOrFreeze()
    {
        using PersonalFixture files = new();
        using PersonalStudyStore store = files.Open();
        PersonalTask original = await store.SaveTaskAsync(Draft(Guid.NewGuid()), 0);
        PersonalBindingPreview preview = await store.GetBindingPreviewAsync(new("https://example.invalid", Access()));
        await store.EnableSynchronizationAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ConfirmBindingAsync(preview, false));
        Assert.Null((await store.GetSyncViewAsync()).Session);
        await store.SaveTaskAsync(Draft(original.Id, "Changed after review"), original.Version);
        await Assert.ThrowsAsync<DBConcurrencyException>(() => store.ConfirmBindingAsync(preview, true));
        Assert.Equal(0L, await NumberAsync(files, "SELECT count(*) FROM personal_sync_operations;"));
    }

    /// <summary>An empty association is pending until a complete snapshot, even when the archive cursor is zero.</summary>
    [Fact]
    public async Task EmptyArchiveRequiresCompletePullProofAndCancelledWorkProducesNoOperation()
    {
        using PersonalFixture files = new();
        using PersonalStudyStore store = files.Open();
        PersonalSyncSession session = await BindAsync(store);
        Assert.Equal("pending", (await store.GetSyncViewAsync()).State);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.BeginSnapshotStageAsync(session, Access(), new CancellationToken(true)));
        Assert.Equal(0L, await NumberAsync(files, "SELECT count(*) FROM personal_sync_downloads;"));
        Guid stage = await store.BeginSnapshotStageAsync(session, Access());
        await store.AppendSnapshotChunkAsync(session, Access(), stage, new(Binding, 0, 0, null, []));
        Assert.Equal("pending", (await store.GetSyncViewAsync()).State);
        await store.CommitSnapshotStageAsync(session, Access(), stage);
        Assert.Equal("synchronized", (await store.GetSyncViewAsync()).State);
        Assert.Equal(1L, await NumberAsync(files, "SELECT count(*) FROM personal_sync_downloads WHERE complete=1;"));
    }

    /// <summary>Every action produces its own immutable event; lost replies replay the exact original bytes after later local edits.</summary>
    [Fact]
    public async Task FrozenRetryIsExactAndEarlierReceiptCannotAcknowledgeNewerHead()
    {
        using PersonalFixture files = new();
        using PersonalStudyStore store = files.Open();
        PersonalSyncSession session = await BindAsync(store);
        PersonalTask initial = await store.SaveTaskAsync(Draft(Guid.NewGuid()), 0);
        PersonalPushRequest frozen = await store.FreezePendingAsync(session, Access());
        PersonalOperation operation = Assert.Single(frozen.Operations);
        Assert.Equal("writeRecord", operation.Command);
        Assert.Equal(0, operation.Base!.ExpectedServerVersion);
        PersonalTask completed = await store.SaveTaskAsync(Draft(initial.Id, state: PersonalTaskState.Completed), initial.Version);
        PersonalTask reopened = await store.SaveTaskAsync(Draft(initial.Id), completed.Version);
        Assert.Equal(PersonalSyncWire.Serialize(frozen), PersonalSyncWire.Serialize(await store.FreezePendingAsync(session, Access())));
        await AcceptAsync(store, session, frozen, 1);
        Assert.Equal(reopened, await store.GetTaskAsync(initial.Id));
        PersonalSyncView view = await store.GetSyncViewAsync();
        Assert.Equal(2, view.PendingCount);
        PersonalPushRequest second = await store.FreezePendingAsync(session, Access(1));
        Assert.Equal(TaskTransitionKind.Completed, Assert.Single(second.Operations).Transition!.Kind);
        await AcceptAsync(store, session, second, 2);
        PersonalPushRequest third = await store.FreezePendingAsync(session, Access(2));
        Assert.Equal(TaskTransitionKind.Reopened, Assert.Single(third.Operations).Transition!.Kind);
        Assert.Equal(2, third.Operations[0].Base!.ExpectedServerVersion);
        Assert.Equal(3L, await NumberAsync(files, "SELECT count(*) FROM personal_revision_events;"));
    }

    /// <summary>A binding, device, generation or cursor mismatch cannot freeze or apply any data.</summary>
    [Theory]
    [InlineData("device")]
    [InlineData("archive")]
    [InlineData("generation")]
    [InlineData("server")]
    public async Task AuthorityMismatchLeavesLocalFactsAndQueueUnchanged(string changed)
    {
        using PersonalFixture files = new();
        using PersonalStudyStore store = files.Open();
        PersonalSyncSession session = await BindAsync(store);
        await store.SaveTaskAsync(Draft(Guid.NewGuid()), 0);
        PersonalAccess access = changed switch
        {
            "device" => Access() with { AuthenticatedDeviceId = Guid.NewGuid() },
            "archive" => Access() with { Binding = Binding with { OwnerArchiveId = Guid.NewGuid() } },
            "generation" => Access() with { Binding = Binding with { PersonalGeneration = Guid.NewGuid() } },
            "server" => Access() with { Binding = Binding with { ServerId = Guid.NewGuid() } },
            _ => throw new ArgumentOutOfRangeException(nameof(changed)),
        };
        await Assert.ThrowsAsync<InvalidDataException>(() => store.FreezePendingAsync(session, access));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.BeginSnapshotStageAsync(session, access));
        Assert.Equal(0L, await NumberAsync(files, "SELECT count(*) FROM personal_sync_operations;"));
        Assert.Single(await store.GetTasksAsync());
    }

    /// <summary>A complete staged snapshot validates before any visible change and imports original domain facts without editor-side clocks.</summary>
    [Fact]
    public async Task SnapshotIsInertUntilCompleteAndPreservesUnavailableTimezoneAndDecimalFacts()
    {
        using PersonalFixture files = new();
        using PersonalStudyStore store = files.Open();
        PersonalSyncSession session = await BindAsync(store);
        DateTimeOffset at = new(2020, 4, 1, 2, 3, 4, TimeSpan.Zero);
        DateTime local = new(2020, 4, 1, 12, 0, 0, DateTimeKind.Unspecified);
        TimeSpan offset = TimeSpan.FromHours(3);
        PersonalCalendarEvent calendar = new(Guid.NewGuid(), 1, 73, false, at, "Historical zone", "Exact", new TimedSchedule(local, local.AddHours(1), "Unavailable/Historical", offset, offset),
            new DateTimeOffset(local, offset).ToUniversalTime(), new DateTimeOffset(local.AddHours(1), offset).ToUniversalTime());
        PersonalExam exam = new(Guid.NewGuid(), 1, 42, false, at, "Exact credits", "Exact", 7.50m, ExamOutcome.Recognized, new DateOnly(2020, 3, 30), 27, false, true);
        PersonalRecord first = Record(PersonalItemKind.CalendarEvent, calendar, 1), second = Record(PersonalItemKind.Exam, exam, 1);
        Guid stage = await store.BeginSnapshotStageAsync(session, Access(1));
        await store.AppendSnapshotChunkAsync(session, Access(1), stage, new(Binding, 1, 0, 1, [new("head:" + calendar.Id.ToString("D"), first, null)]));
        Assert.Empty(await store.GetEventsAsync());
        await Assert.ThrowsAsync<InvalidDataException>(() => store.CommitSnapshotStageAsync(session, Access(1), stage));
        await store.AppendSnapshotChunkAsync(session, Access(1), stage, new(Binding, 1, 1, null, [new("head:" + exam.Id.ToString("D"), second, null)]));
        await store.CommitSnapshotStageAsync(session, Access(1), stage);
        PersonalCalendarEvent imported = Assert.Single(await store.GetEventsAsync());
        Assert.Equal(calendar with { Version = imported.Version }, imported);
        PersonalExam importedExam = Assert.Single(await store.GetExamsAsync());
        Assert.Equal(exam with { Version = importedExam.Version }, importedExam);
        Assert.Equal(0L, await NumberAsync(files, "SELECT count(*) FROM personal_sync_intents;"));
    }

    /// <summary>Duplicate entries and altered staged bytes roll back the entire application and retain the inert stage for investigation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidPersistedStageNeverPartiallyImports(bool tamper)
    {
        using PersonalFixture files = new();
        using PersonalStudyStore store = files.Open();
        PersonalSyncSession session = await BindAsync(store);
        PersonalTask item = new(Guid.NewGuid(), 1, 11, false, DateTimeOffset.UtcNow, "Remote", "", TaskPriority.None, null, PersonalTaskState.Open, null);
        PersonalRecord record = Record(PersonalItemKind.Task, item, 1);
        PersonalSnapshotEntry entry = new("head:" + item.Id.ToString("D"), record, null);
        Guid stage = await store.BeginSnapshotStageAsync(session, Access(1));
        await store.AppendSnapshotChunkAsync(session, Access(1), stage, new(Binding, 1, 0, null, tamper ? [entry] : [entry, entry]));
        if (tamper) { await files.SqlAsync("UPDATE personal_sync_download_chunks SET chunk_sha256='" + new string('0', 64) + "';"); }
        await Assert.ThrowsAsync<InvalidDataException>(() => store.CommitSnapshotStageAsync(session, Access(1), stage));
        Assert.Empty(await store.GetTasksAsync());
        Assert.Equal(0L, await NumberAsync(files, "SELECT count(*) FROM personal_revision_events;"));
        await store.AbortSnapshotStageAsync(session, stage);
        Assert.Equal(0L, await NumberAsync(files, "SELECT count(*) FROM personal_sync_downloads;"));
    }

    /// <summary>Recovery uses an exclusive event cursor and immutable original snapshots, including local successors not yet frozen.</summary>
    [Fact]
    public async Task RecoveryPagesPreserveUnfrozenSuccessorsAndRejectMutableCollections()
    {
        using PersonalFixture files = new();
        using PersonalStudyStore store = files.Open();
        await store.EnableSynchronizationAsync();
        PersonalTask first = await store.SaveTaskAsync(Draft(Guid.NewGuid()), 0);
        PersonalTask second = await store.SaveTaskAsync(Draft(first.Id, "Unfrozen newer"), first.Version);
        PersonalRecoveryPage one = await store.GetRecoveryRevisionsAsync(limit: 1);
        Assert.Single(one.Items);
        Assert.NotNull(one.NextBeforeRevisionId);
        PersonalRecoveryPage two = await store.GetRecoveryRevisionsAsync(one.NextBeforeRevisionId, 1);
        Assert.Single(two.Items);
        Assert.NotEqual(one.Items[0].RevisionId, two.Items[0].RevisionId);
        Assert.Null(two.NextBeforeRevisionId);
        Assert.Equal(new[] { first.Version, second.Version }, one.Items.Concat(two.Items).Select(item => item.SourceVersion).Order());
        Assert.Throws<NotSupportedException>(() => ((IList<PersonalRecoveryRevision>)one.Items).Clear());
        Assert.All(one.Items.Concat(two.Items), item => Assert.Equal("pending", item.State));
    }

    /// <summary>The receiving local CAS order cannot reverse accepted completion and reopening business events.</summary>
    [Fact]
    public async Task DownloadedAcceptedTransitionsUseServerCausalOrderAndKeepOriginalTimes()
    {
        using PersonalFixture files = new();
        using PersonalStudyStore store = files.Open();
        PersonalSyncSession session = await BindAsync(store);
        DateTimeOffset at = new(2028, 1, 2, 3, 4, 5, TimeSpan.Zero);
        Guid id = Guid.NewGuid(), replica = Guid.NewGuid();
        PersonalTask initial = new(id, 1, 91, false, at, "Task", "", TaskPriority.High, null, PersonalTaskState.Open, null);
        PersonalTask completed = initial with { Version = 92, UpdatedAtUtc = at.AddMinutes(1), State = PersonalTaskState.Completed, CompletedAtUtc = at.AddMinutes(1) };
        PersonalTask reopened = completed with { Version = 93, UpdatedAtUtc = at.AddMinutes(2), State = PersonalTaskState.Open, CompletedAtUtc = null };
        List<PersonalSnapshotEntry> entries = [];
        PersonalRecord? head = null;
        int serverVersion = 0;
        foreach (PersonalTask item in new[] { initial, completed, reopened })
        {
            serverVersion++;
            string raw = PersonalSnapshotCodec.Encode(item);
            string revision = PersonalEventIdentity.NativeRevision(Guid.NewGuid(), replica, id, PersonalItemKind.Task, item.Version, item.UpdatedAtUtc, raw);
            PersonalTransition? transition = item.Version == initial.Version ? null : new(PersonalEventIdentity.NativeTransition(Guid.NewGuid(), id, item.Version,
                item.State == PersonalTaskState.Completed ? TaskTransitionKind.Completed : TaskTransitionKind.Reopened, item.UpdatedAtUtc, revision),
                item.State == PersonalTaskState.Completed ? TaskTransitionKind.Completed : TaskTransitionKind.Reopened, item.UpdatedAtUtc);
            PersonalOperation operation = new(Guid.NewGuid(), replica, "writeRecord", PersonalItemKind.Task, id, revision, new(serverVersion - 1, null), raw, transition, "edit", null, null, "");
            operation = operation with { OperationDigest = PersonalSyncWire.OperationSha256(Binding, Device, operation) };
            head = new(id, PersonalItemKind.Task, serverVersion, revision, raw, PersonalSnapshotCodec.StateSha256(PersonalItemKind.Task, raw), item.UpdatedAtUtc, Device, replica);
            PersonalHistoryEntry history = new("accepted", Device, operation.OperationId, operation.OperationDigest, operation, head, null, item.UpdatedAtUtc);
            entries.Add(new("accepted:" + revision, null, history));
        }
        entries.Add(new("head:" + id.ToString("D"), head, null));
        await store.ApplySnapshotAsync(session, Access(3), [new(Binding, 3, 0, null, entries)]);
        IReadOnlyList<TaskTransition> actions = await store.GetTaskHistoryAsync(id);
        Assert.Equal(new[] { TaskTransitionKind.Completed, TaskTransitionKind.Reopened }, actions.Select(action => action.Kind));
        Assert.Equal(new[] { completed.UpdatedAtUtc, reopened.UpdatedAtUtc }, actions.Select(action => action.OccurredAtUtc));
        PersonalTask projected = (await store.GetTaskAsync(id))!;
        Assert.NotEqual(reopened.Version, projected.Version);
        Assert.Equal(reopened with { Version = projected.Version }, projected);
        await store.SaveTaskAsync(Draft(id, "Edit shown imported head"), projected.Version);
        PersonalOperation next = Assert.Single((await store.FreezePendingAsync(session, Access(3))).Operations);
        Assert.Equal(3L, next.Base!.ExpectedServerVersion);
        Assert.Null(next.Base.PredecessorOperationId);
    }

    /// <summary>Rejected successors can obtain their own server proof, while a whole-head choice uses exactly the displayed rejected proposal.</summary>
    [Fact]
    public async Task RejectedSuccessorAndExplicitDecisionPreserveAllBranchesAndGuardCurrentLocalCas()
    {
        using PersonalFixture files = new();
        using PersonalStudyStore store = files.Open();
        PersonalSyncSession session = await BindAsync(store);
        PersonalTask initial = await store.SaveTaskAsync(Draft(Guid.NewGuid(), "Rejected proposal A"), 0);
        PersonalPushRequest request = await store.FreezePendingAsync(session, Access());
        PersonalOperation rejected = Assert.Single(request.Operations);
        PersonalTask newer = await store.SaveTaskAsync(Draft(initial.Id, "Newer proposal B"), initial.Version);
        PersonalRecord remote = Record(PersonalItemKind.Task, initial with { Title = "Remote proposal", Version = 7 }, 1);
        PersonalReceipt refusal = new(Binding, Device, rejected.OperationId, rejected.OperationDigest, "conflict", "cas_conflict", 1, remote, null);
        await store.ApplyReceiptsAsync(session, Access(), request, new(Binding, Device, 1, [refusal]));
        PersonalPushRequest successor = await store.FreezePendingAsync(session, Access(1));
        PersonalOperation blocked = Assert.Single(successor.Operations);
        Assert.Equal(rejected.OperationId, blocked.Base!.PredecessorOperationId);
        Assert.Null(blocked.Base.ExpectedServerVersion);
        PersonalReceipt blockedReceipt = new(Binding, Device, blocked.OperationId, blocked.OperationDigest, "blocked", "predecessor_rejected", 1, remote, null);
        await store.ApplyReceiptsAsync(session, Access(1), successor, new(Binding, Device, 1, [blockedReceipt]));
        PersonalSyncIssue issue = Assert.Single(await store.GetSyncIssuesAsync(), candidate => candidate.OperationId == rejected.OperationId);
        Assert.Equal(rejected.SnapshotJson, issue.LocalOperation.SnapshotJson);
        Assert.Equal(remote, await store.GetResolutionRemoteRecordAsync(session, issue.IssueId));
        PersonalResolutionPreview stale = await store.GetResolutionPreviewAsync(session, Access(1), issue.IssueId, remote);
        PersonalTask latest = await store.SaveTaskAsync(Draft(initial.Id, "Still newer C"), newer.Version);
        await Assert.ThrowsAsync<DBConcurrencyException>(() => store.ResolveIssueAsync(session, Access(1), stale, "local"));
        PersonalResolutionPreview shown = await store.GetResolutionPreviewAsync(session, Access(1), issue.IssueId, remote);
        Guid decision = await store.ResolveIssueAsync(session, Access(1), shown, "local");
        PersonalTask selected = (await store.GetTaskAsync(initial.Id))!;
        Assert.Equal(initial.Title, selected.Title);
        Assert.Equal(initial.UpdatedAtUtc, selected.UpdatedAtUtc);
        Assert.True(selected.Version > latest.Version);
        PersonalPushRequest choices = await store.FreezePendingAsync(session, Access(1));
        PersonalOperation choice = Assert.Single(choices.Operations, operation => operation.Command == "resolveRecord");
        Assert.Equal(decision, choice.Resolution!.DecisionId);
        Assert.Equal("local", choice.Resolution.Choice);
        Assert.Equal(rejected.RevisionId, choice.Resolution.SourceRevisionId);
        Assert.Equal(PersonalSyncWire.SnapshotSha256(rejected.SnapshotJson), choice.Resolution.SourceSnapshotSha256);
        Assert.Equal(remote.RevisionId, choice.Resolution.ExpectedRemoteRevisionId);
        Assert.Null(choice.Transition);
        PersonalRecoveryPage recovery = await store.GetRecoveryRevisionsAsync();
        Assert.Contains(recovery.Items, item => PersonalSnapshotCodec.Decode(item.Kind, item.SnapshotJson) is PersonalTask { Title: "Newer proposal B" });
        Assert.Contains(recovery.Items, item => PersonalSnapshotCodec.Decode(item.Kind, item.SnapshotJson) is PersonalTask { Title: "Still newer C" });
    }
    /// <summary>A restarted caller can replay frozen bytes directly without an incidental view call initializing its in-memory layout flag.</summary>
    [Fact]
    public async Task RestartReopensThePersistedBindingBeforeReplayingFrozenOperations()
    {
        using PersonalFixture files = new();
        PersonalSyncSession session;
        byte[] expected;
        using (PersonalStudyStore first = files.Open())
        {
            session = await BindAsync(first);
            await first.SaveTaskAsync(Draft(Guid.NewGuid()), 0);
            expected = PersonalSyncWire.Serialize(await first.FreezePendingAsync(session, Access()));
        }
        using PersonalStudyStore restarted = files.Open();
        Assert.Equal(expected, PersonalSyncWire.Serialize(await restarted.FreezePendingAsync(session, Access())));
        Assert.Equal(session, (await restarted.GetSyncViewAsync()).Session);
    }
    private static PersonalRecord Record(PersonalItemKind kind, IPersonalItem item, long version)
    {
        string raw = PersonalSnapshotCodec.Encode(item);
        return new(item.Id, kind, version, Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), raw,
            PersonalSnapshotCodec.StateSha256(kind, raw), item.UpdatedAtUtc, Device, Guid.NewGuid());
    }
    private static async Task<PersonalSyncSession> BindAsync(PersonalStudyStore store)
    {
        PersonalBindingPreview preview = await store.GetBindingPreviewAsync(new("https://example.invalid", Access()));
        await store.EnableSynchronizationAsync();
        return await store.ConfirmBindingAsync(preview, true);
    }
    private static async Task AcceptAsync(PersonalStudyStore store, PersonalSyncSession session, PersonalPushRequest request, long cursor)
    {
        PersonalOperation operation = Assert.Single(request.Operations);
        IPersonalItem item = PersonalSnapshotCodec.Decode(operation.Kind, operation.SnapshotJson);
        PersonalRecord record = new(item.Id, operation.Kind, cursor, operation.RevisionId, operation.SnapshotJson,
            PersonalSnapshotCodec.StateSha256(operation.Kind, operation.SnapshotJson), item.UpdatedAtUtc, Device, operation.ReplicaId);
        PersonalReceipt receipt = new(Binding, Device, operation.OperationId, operation.OperationDigest, "accepted", "ok", cursor, record, cursor);
        await store.ApplyReceiptsAsync(session, Access(), request, new(Binding, Device, cursor, [receipt]));
    }
    private static async Task<long> NumberAsync(PersonalFixture files, string sql)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = files.DatabasePath, Pooling = false }.ToString());
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }
}
