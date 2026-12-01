using System.Data;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Personal.Core;

public sealed partial class PersonalStudyStore
{
    private async Task<long> NextLocalVersionAsync(SqliteConnection connection, SqliteTransaction transaction, Guid id, long expectedVersion, CancellationToken cancellationToken)
    {
        if (databaseVersion != 2) { return checked(expectedVersion + 1); }
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(MAX(version),0) FROM personal_v2_revisions WHERE item_id=$id;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        long previous = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        return checked(Math.Max(previous, expectedVersion) + 1);
    }

    private static IPersonalItem WithLocalVersion(IPersonalItem item, long version) => item switch
    {
        PersonalTask task => task with { Version = version },
        PersonalCalendarEvent calendar => calendar with { Version = version },
        PersonalExam exam => exam with { Version = version },
        _ => throw SyncInvalid("The personal record kind is unsupported."),
    };

    private static async Task AddEventAsync(SyncContext context, string revision, PersonalItemKind kind, string raw, string provenance,
        Guid? replica, Guid? device, Guid? nonce, CancellationToken cancellationToken)
    {
        IPersonalItem item = PersonalSnapshotCodec.Decode(kind, raw);
        if (!PersonalSyncWire.IsSha256(revision)) { throw SyncInvalid("A personal revision identity is invalid."); }
        string? existing = await SyncTextAsync(context, "personal_revision_events", "snapshot_json", "revision_id=$revision", MaximumSnapshotBytes, cancellationToken, ("$revision", revision)).ConfigureAwait(false);
        if (existing is not null)
        {
            long storedKind = await SyncNumberAsync(context, "SELECT kind FROM personal_revision_events WHERE revision_id=$revision;", cancellationToken, ("$revision", revision)).ConfigureAwait(false);
            if (existing != raw || storedKind != (int)kind) { throw SyncInvalid("A personal revision identity has conflicting immutable facts."); }
            return;
        }
        await SyncExecuteAsync(context, """
            INSERT INTO personal_revision_events(revision_id,item_id,kind,source_version,snapshot_json,snapshot_sha256,recorded_at,source_replica_id,source_device_id,nonce,provenance)
            VALUES($revision,$id,$kind,$version,$raw,$sha,$at,$replica,$device,$nonce,$provenance);
            INSERT INTO personal_event_states(revision_id,state) VALUES($revision,$state);
            """, cancellationToken, ("$revision", revision), ("$id", item.Id.ToString("D")), ("$kind", (int)kind), ("$version", item.Version),
            ("$raw", raw), ("$sha", PersonalSyncWire.SnapshotSha256(raw)), ("$at", UtcText(item.UpdatedAtUtc)), ("$replica", replica?.ToString("D")),
            ("$device", device?.ToString("D")), ("$nonce", nonce?.ToString("D")), ("$provenance", provenance),
            ("$state", provenance == "local" ? "pending" : provenance)).ConfigureAwait(false);
    }

    private static async Task AddTransitionEventAsync(SyncContext context, string revision, PersonalTransition transition, Guid? nonce, CancellationToken cancellationToken)
    {
        string raw = await EventRawAsync(context, revision, cancellationToken).ConfigureAwait(false);
        PersonalTask task = (PersonalTask)PersonalSnapshotCodec.Decode(PersonalItemKind.Task, raw);
        if (!PersonalSyncWire.IsSha256(transition.TransitionId) || !Enum.IsDefined(transition.Kind) || transition.OccurredAtUtc.Offset != TimeSpan.Zero)
        { throw SyncInvalid("A personal transition is invalid."); }
        string? existing = await SyncTextAsync(context, "personal_transition_events", "transition_id", "revision_id=$revision", 64, cancellationToken, ("$revision", revision)).ConfigureAwait(false);
        if (existing is not null)
        {
            string? at = await SyncTextAsync(context, "personal_transition_events", "occurred_at", "revision_id=$revision", 64, cancellationToken, ("$revision", revision)).ConfigureAwait(false);
            long kind = await SyncNumberAsync(context, "SELECT transition_kind FROM personal_transition_events WHERE revision_id=$revision;", cancellationToken, ("$revision", revision)).ConfigureAwait(false);
            if (existing != transition.TransitionId || ReadUtc(at!) != transition.OccurredAtUtc || kind != (int)transition.Kind) { throw SyncInvalid("A personal transition has conflicting immutable facts."); }
            return;
        }
        await SyncExecuteAsync(context, """
            INSERT INTO personal_transition_events(transition_id,revision_id,task_id,source_version,transition_kind,occurred_at,nonce)
            VALUES($transition,$revision,$id,$version,$kind,$at,$nonce);
            """, cancellationToken, ("$transition", transition.TransitionId), ("$revision", revision), ("$id", task.Id.ToString("D")),
            ("$version", task.Version), ("$kind", (int)transition.Kind), ("$at", UtcText(transition.OccurredAtUtc)), ("$nonce", nonce?.ToString("D"))).ConfigureAwait(false);
    }

    private static async Task<string> EventRawAsync(SyncContext context, string revision, CancellationToken cancellationToken) =>
        await SyncTextAsync(context, "personal_revision_events", "snapshot_json", "revision_id=$revision", MaximumSnapshotBytes, cancellationToken, ("$revision", revision)).ConfigureAwait(false)
        ?? throw SyncInvalid("A personal immutable revision is unavailable.");

    private static async Task<PersonalTransition?> EventTransitionAsync(SyncContext context, string revision, CancellationToken cancellationToken)
    {
        string? id = await SyncTextAsync(context, "personal_transition_events", "transition_id", "revision_id=$revision", 64, cancellationToken, ("$revision", revision)).ConfigureAwait(false);
        if (id is null) { return null; }
        long kind = await SyncNumberAsync(context, "SELECT transition_kind FROM personal_transition_events WHERE revision_id=$revision;", cancellationToken, ("$revision", revision)).ConfigureAwait(false);
        string at = await SyncTextAsync(context, "personal_transition_events", "occurred_at", "revision_id=$revision", 64, cancellationToken, ("$revision", revision)).ConfigureAwait(false) ?? throw SyncInvalid("A personal transition timestamp is unavailable.");
        if (!PersonalSyncWire.IsSha256(id) || kind is < 0 or > 1) { throw SyncInvalid("A personal transition is invalid."); }
        return new(id, (TaskTransitionKind)kind, ReadUtc(at));
    }

    private static async Task WriteSyncRevisionAsync<T>(SqliteConnection connection, SqliteTransaction transaction, PersonalItemKind kind, T item,
        long expectedVersion, CancellationToken cancellationToken) where T : class, IPersonalItem
    {
        SyncContext context = new(connection, transaction, await ReadTextEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false));
        BindingState state = await ReadBindingStateAsync(context, cancellationToken).ConfigureAwait(false);
        string? previousHead = await SyncTextAsync(context, "personal_v2_items", "revision_id", "id=$id", 64, cancellationToken, ("$id", item.Id.ToString("D"))).ConfigureAwait(false);
        string raw = PersonalSnapshotCodec.Encode(item);
        Guid nonce = Guid.NewGuid();
        string revision = PersonalEventIdentity.NativeRevision(nonce, state.ReplicaId, item.Id, kind, item.Version, item.UpdatedAtUtc, raw);
        await AddEventAsync(context, revision, kind, raw, "local", state.ReplicaId, state.Session?.DeviceId, nonce, cancellationToken).ConfigureAwait(false);
        int changed = await SyncExecuteAsync(context, """
            INSERT INTO personal_v2_items(id,kind,version,is_trashed,payload,updated_at,revision_id)
            VALUES($id,$kind,$version,$trash,$raw,$at,$revision)
            ON CONFLICT(id) DO UPDATE SET version=$version,is_trashed=$trash,payload=$raw,updated_at=$at,revision_id=$revision
            WHERE personal_v2_items.version=$expected AND personal_v2_items.kind=$kind;
            """, cancellationToken, ("$id", item.Id.ToString("D")), ("$kind", (int)kind), ("$version", item.Version), ("$trash", item.IsTrashed ? 1 : 0),
            ("$raw", raw), ("$at", UtcText(item.UpdatedAtUtc)), ("$revision", revision), ("$expected", expectedVersion)).ConfigureAwait(false);
        if (changed != 1) { throw new DBConcurrencyException("The personal record changed before the transaction could commit."); }
        await AddProjectedRevisionAsync(context, kind, item, revision, cancellationToken).ConfigureAwait(false);
        await AddIntentCoreAsync(context, state, kind, item.Id, revision, "writeRecord", previousHead, cancellationToken).ConfigureAwait(false);
    }

    private static async Task AddProjectedRevisionAsync(SyncContext context, PersonalItemKind kind, IPersonalItem item, string revision, CancellationToken cancellationToken)
    {
        await SyncExecuteAsync(context, """
            INSERT INTO personal_v2_revisions(item_id,kind,version,payload,recorded_at,revision_id) VALUES($id,$kind,$version,$raw,$at,$revision);
            """, cancellationToken, ("$id", item.Id.ToString("D")), ("$kind", (int)kind), ("$version", item.Version),
            ("$raw", PersonalSnapshotCodec.Encode(item)), ("$at", UtcText(item.UpdatedAtUtc)), ("$revision", revision)).ConfigureAwait(false);
    }

    private static Task AddIntentAsync(SyncContext context, BindingState state, PersonalItemKind kind, Guid id, string revision, string command, CancellationToken cancellationToken) =>
        AddIntentCoreAsync(context, state, kind, id, revision, command, null, cancellationToken);

    private static async Task AddIntentCoreAsync(SyncContext context, BindingState state, PersonalItemKind kind, Guid id, string revision, string command,
        string? previousHead, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> predecessors = command == "importLegacyRevision" ? [] : await SyncKeysAsync(context, "personal_sync_intents", "intent_id",
            "WHERE item_id=$id AND command!='importLegacyRevision' ORDER BY sequence DESC LIMIT 1", 36, cancellationToken, ("$id", id.ToString("D"))).ConfigureAwait(false);
        string? predecessor = predecessors.Count == 0 ? null : predecessors[0];
        long? baseline = command == "importLegacyRevision" ? null : 0;
        if (command != "importLegacyRevision" && previousHead is not null)
        {
            long accepted = await SyncNumberAsync(context, "SELECT COALESCE((SELECT server_version FROM personal_event_states WHERE revision_id=$revision AND state='accepted'),0);",
                cancellationToken, ("$revision", previousHead)).ConfigureAwait(false);
            long outstanding = await SyncNumberAsync(context, """
                SELECT (SELECT count(*) FROM personal_sync_intents i WHERE i.item_id=$id AND i.command!='importLegacyRevision'
                    AND NOT EXISTS(SELECT 1 FROM personal_sync_operations o JOIN personal_sync_receipts r ON r.operation_id=o.operation_id
                        AND r.device_id=o.device_id AND r.owner_archive_id=o.owner_archive_id AND r.personal_generation=o.personal_generation WHERE o.intent_id=i.intent_id))
                    +(SELECT count(*) FROM personal_sync_issues WHERE item_id=$id AND resolved_at IS NULL);
                """, cancellationToken, ("$id", id.ToString("D"))).ConfigureAwait(false);
            // An imported head supplies the displayed base. Outstanding local branches retain their original predecessor chain.
            if (accepted > 0 && outstanding == 0) { predecessor = null; baseline = accepted; }
        }
        if (predecessor is not null) { baseline = null; }
        await SyncExecuteAsync(context, """
            INSERT INTO personal_sync_intents(intent_id,item_id,kind,revision_id,command,authored_epoch,base_server_version,predecessor_intent_id,created_at)
            VALUES($intent,$id,$kind,$revision,$command,$epoch,$base,$predecessor,$at);
            """, cancellationToken, ("$intent", Guid.NewGuid().ToString("D")), ("$id", id.ToString("D")), ("$kind", (int)kind), ("$revision", revision),
            ("$command", command), ("$epoch", state.Epoch), ("$base", baseline), ("$predecessor", predecessor), ("$at", UtcText(PersonalSnapshotCodec.Decode(kind, await EventRawAsync(context, revision, cancellationToken).ConfigureAwait(false)).UpdatedAtUtc))).ConfigureAwait(false);
    }
    private static async Task WriteSyncTransitionAsync(SqliteConnection connection, SqliteTransaction transaction, Guid id, long version, TaskTransitionKind kind,
        DateTimeOffset at, CancellationToken cancellationToken)
    {
        SyncContext context = new(connection, transaction, await ReadTextEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false));
        string revision = await SyncTextAsync(context, "personal_v2_revisions", "revision_id", "item_id=$id AND version=$version", 64, cancellationToken,
            ("$id", id.ToString("D")), ("$version", version)).ConfigureAwait(false) ?? throw SyncInvalid("The task revision is unavailable.");
        Guid nonce = Guid.NewGuid();
        string transitionId = PersonalEventIdentity.NativeTransition(nonce, id, version, kind, at, revision);
        await AddTransitionEventAsync(context, revision, new(transitionId, kind, at), nonce, cancellationToken).ConfigureAwait(false);
        await ProjectTransitionAsync(context, id, version, new(transitionId, kind, at), cancellationToken).ConfigureAwait(false);
    }

    private static Task<int> ProjectTransitionAsync(SyncContext context, Guid id, long version, PersonalTransition transition, CancellationToken cancellationToken) =>
        SyncExecuteAsync(context, """
            INSERT INTO personal_v2_task_transitions(task_id,version,transition_kind,occurred_at,transition_id) VALUES($id,$version,$kind,$at,$transition);
            """, cancellationToken, ("$id", id.ToString("D")), ("$version", version), ("$kind", (int)transition.Kind),
            ("$at", UtcText(transition.OccurredAtUtc)), ("$transition", transition.TransitionId));
}
