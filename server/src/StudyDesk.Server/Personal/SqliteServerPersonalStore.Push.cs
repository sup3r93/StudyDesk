using System.Text.Json;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Personal.Core;

namespace StudyDesk.Server.Personal;

public sealed partial class SqliteServerPersonalStore
{
    /// <summary>Atomically applies bounded immutable intents and their original receipts; callers must authenticate under the revocation gate.</summary>
    public async Task<PersonalPushResponse> PushAsync(Guid deviceId, PersonalPushRequest request, CancellationToken cancellationToken = default)
    {
        if (deviceId == Guid.Empty || request.ExpectedDeviceId != deviceId) { throw new PersonalProtocolException("device_mismatch"); }
        if (request.Operations.Count is < 1 or > PersonalSyncWire.MaximumOperations
            || request.Operations.Any(operation => operation is null) || PersonalSyncWire.Serialize(request).Length > PersonalSyncWire.MaximumMessageBytes)
        { throw new PersonalProtocolException("invalid_batch", 400); }
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        using SqliteTransaction transaction = connection.BeginTransaction();
        (PersonalBinding binding, long cursor) = await IdentityAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        RequireBinding(binding, request.Binding);
        HashSet<Guid> ids = [];
        // Check the entire digest/retry namespace before accepting even the first new operation.
        foreach (PersonalOperation operation in request.Operations)
        {
            if (!ids.Add(operation.OperationId) || operation.OperationId == Guid.Empty
                || !PersonalSyncWire.IsSha256(operation.OperationDigest)
                || operation.OperationDigest != PersonalSyncWire.OperationSha256(binding, deviceId, operation))
            { throw new PersonalProtocolException("operation_digest_mismatch"); }
            PersonalReceipt? prior = await ReceiptAsync(connection, transaction, binding, deviceId, operation.OperationId, cancellationToken).ConfigureAwait(false);
            if (prior is not null && prior.OperationDigest != operation.OperationDigest) { throw new PersonalProtocolException("operation_reused"); }
        }
        List<PersonalReceipt> receipts = [];
        foreach (PersonalOperation operation in request.Operations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PersonalReceipt? prior = await ReceiptAsync(connection, transaction, binding, deviceId, operation.OperationId, cancellationToken).ConfigureAwait(false);
            if (prior is not null) { receipts.Add(prior); continue; }
            PersonalRecord? head = await HeadAsync(connection, transaction, binding, operation.ItemId, cancellationToken).ConfigureAwait(false);
            string? refusal = ValidateOperation(operation);
            string? decisionRefusal = await ReserveDecisionAsync(connection, transaction, deviceId, operation, cancellationToken).ConfigureAwait(false);
            refusal = decisionRefusal ?? refusal;
            string outcome = "invalid";
            PersonalRecord? accepted = null;
            string category = "";
            if (refusal is null)
            {
                if (operation.Command == "importLegacyRevision")
                {
                    PersonalHistoryEntry? existing = await EntryAsync(connection, transaction, binding, "legacy:" + operation.RevisionId, cancellationToken).ConfigureAwait(false);
                    if (existing is null) { outcome = "accepted"; category = "legacy"; }
                    else if (SameLegacyFacts(existing.Operation, operation)) { outcome = "already_present"; refusal = "legacy_already_present"; }
                    else { refusal = "event_id_reused"; }
                }
                else if (operation.Command == "seedRecord")
                {
                    if (head is null) { outcome = "accepted"; category = "accepted"; }
                    else if (head.Kind == operation.Kind && head.StateSha256 == PersonalSnapshotCodec.StateSha256(operation.Kind, operation.SnapshotJson))
                    { outcome = "already_present"; accepted = head; }
                    else { outcome = "conflict"; refusal = "head_conflict"; category = "recovery"; }
                }
                else
                {
                    (long? expected, bool blocked) = await ResolveBaseAsync(connection, transaction, binding, deviceId, operation, cancellationToken).ConfigureAwait(false);
                    if (blocked) { outcome = "blocked"; refusal = "predecessor_not_accepted"; category = "recovery"; }
                    else if (head is null && expected == 0 && operation.Command == "writeRecord")
                    {
                        refusal = ValidateCreate(operation);
                        if (refusal is null) { outcome = "accepted"; category = "accepted"; }
                    }
                    else if (head is null || head.Kind != operation.Kind || head.ServerVersion != expected)
                    { outcome = "conflict"; refusal = "head_conflict"; category = "recovery"; }
                    else if (operation.Command == "resolveRecord")
                    {
                        refusal = await ValidateResolutionAsync(connection, transaction, binding, operation, head, cancellationToken).ConfigureAwait(false);
                        if (refusal == "remote_revision_changed") { outcome = "conflict"; category = "recovery"; }
                        else if (refusal is null) { outcome = "accepted"; category = "accepted"; }
                    }
                    else
                    {
                        refusal = ValidateWrite(operation, head);
                        if (refusal is null) { outcome = "accepted"; category = "accepted"; }
                    }
                }
            }
            DateTimeOffset recorded = DateTimeOffset.UtcNow;
            if (category.Length > 0)
            {
                string? idFailure = await ReserveEventsAsync(connection, transaction, operation, category, cancellationToken).ConfigureAwait(false);
                if (idFailure is not null) { outcome = "invalid"; refusal = idFailure; category = ""; }
            }
            long? commitCursor = null;
            if (category.Length > 0)
            {
                cursor = checked(cursor + 1); commitCursor = cursor;
                if (category == "accepted")
                {
                    accepted = new(operation.ItemId, operation.Kind, checked((head?.ServerVersion ?? 0) + 1), operation.RevisionId,
                        operation.SnapshotJson, PersonalSnapshotCodec.StateSha256(operation.Kind, operation.SnapshotJson), recorded, deviceId, operation.ReplicaId);
                    await ExecuteAsync(connection, transaction, "INSERT INTO personal_heads(item_id,kind,payload) VALUES($id,$kind,$payload) ON CONFLICT(item_id) DO UPDATE SET kind=excluded.kind,payload=excluded.payload;",
                        cancellationToken, ("$id", Key(operation.ItemId)), ("$kind", (int)operation.Kind), ("$payload", Json(accepted))).ConfigureAwait(false);
                    if (operation.Resolution is { } resolution)
                    {
                        await ExecuteAsync(connection, transaction, "INSERT INTO personal_decisions(decision_id,revision_id) VALUES($decision,$revision);", cancellationToken,
                        ("$decision", Key(resolution.DecisionId)), ("$revision", operation.RevisionId)).ConfigureAwait(false);
                    }
                }
                PersonalHistoryEntry entry = new(category, deviceId, operation.OperationId, operation.OperationDigest,
                    operation, accepted, category == "recovery" ? head : null, recorded);
                string entryKey = category + ":" + operation.RevisionId;
                await ExecuteAsync(connection, transaction, "INSERT INTO personal_entries(entry_key,item_id,category,cursor,payload) VALUES($key,$id,$category,$cursor,$payload);", cancellationToken,
                    ("$key", entryKey), ("$id", Key(operation.ItemId)), ("$category", category), ("$cursor", cursor), ("$payload", Json(entry))).ConfigureAwait(false);
            }
            PersonalReceipt receipt = new(binding, deviceId, operation.OperationId, operation.OperationDigest, outcome,
                refusal ?? "ok", operation.Command == "importLegacyRevision" ? null : accepted?.ServerVersion ?? head?.ServerVersion,
                accepted ?? (outcome is "conflict" or "blocked" ? head : null), commitCursor);
            await ExecuteAsync(connection, transaction, "INSERT INTO personal_receipts(device_id,operation_id,digest,payload) VALUES($device,$op,$digest,$payload);", cancellationToken,
                ("$device", Key(deviceId)), ("$op", Key(operation.OperationId)), ("$digest", operation.OperationDigest), ("$payload", Json(receipt))).ConfigureAwait(false);
            receipts.Add(receipt);
        }
        await ExecuteAsync(connection, transaction, "UPDATE personal_archive SET cursor=$cursor WHERE singleton=1;", cancellationToken, ("$cursor", cursor)).ConfigureAwait(false);
        PersonalPushResponse response = new(binding, deviceId, cursor, receipts);
        _ = PersonalSyncWire.Serialize(response); // Bound the complete response before committing any receipt or head.
        transaction.Commit();
        return response;
    }

    private static string? ValidateOperation(PersonalOperation operation)
    {
        try
        {
            if (operation.ReplicaId == Guid.Empty || operation.ItemId == Guid.Empty || !PersonalSyncWire.IsSha256(operation.RevisionId)
                || PersonalSyncWire.Serialize(operation).Length > PersonalSyncWire.MaximumOperationBytes) { return "invalid_operation"; }
            IPersonalItem snapshot = PersonalSnapshotCodec.Decode(operation.Kind, operation.SnapshotJson);
            if (snapshot.Id != operation.ItemId) { return "item_mismatch"; }
            if (operation.Transition is { } transition && (operation.Kind != PersonalItemKind.Task
                || !PersonalSyncWire.IsSha256(transition.TransitionId) || transition.TransitionId == operation.RevisionId
                || !Enum.IsDefined(transition.Kind) || transition.OccurredAtUtc.Offset != TimeSpan.Zero
                || transition.OccurredAtUtc == default || PersonalSyncWire.Serialize(transition).Length > 512)) { return "invalid_transition"; }
            return operation.Command switch
            {
                "seedRecord" when operation.Base is { ExpectedServerVersion: 0, PredecessorOperationId: null }
                    && operation.Transition is null && operation.WriteMode is null && operation.Legacy is null && operation.Resolution is null => null,
                "writeRecord" when ValidBase(operation.Base) && operation.WriteMode is "edit" or "trash"
                    && operation.Legacy is null && operation.Resolution is null => null,
                "importLegacyRevision" when operation.Base is null && operation.WriteMode is null && operation.Resolution is null
                    && operation.Legacy is { } legacy && legacy.SourceLocalVersion == snapshot.Version
                    && legacy.RecordedAtUtc.Offset == TimeSpan.Zero && legacy.RecordedAtUtc != default
                    && legacy.SourceSnapshotSha256 == PersonalSyncWire.SnapshotSha256(operation.SnapshotJson)
                    && operation.RevisionId == PersonalEventIdentity.LegacyRevision(operation.ItemId, operation.Kind,
                        legacy.SourceLocalVersion, legacy.RecordedAtUtc, operation.SnapshotJson)
                    && (operation.Transition is null || operation.Transition.TransitionId == PersonalEventIdentity.LegacyTransition(operation.ItemId,
                        legacy.SourceLocalVersion, operation.Transition.Kind, operation.Transition.OccurredAtUtc, operation.RevisionId)) => null,
                "resolveRecord" when operation.Base is { ExpectedServerVersion: > 0, PredecessorOperationId: null }
                    && operation.WriteMode is null && operation.Legacy is null && operation.Transition is null
                    && operation.Resolution is { DecisionId: var decision, SourceDeviceId: var device, SourceOperationId: var source, Choice: "local" or "server" } resolution
                    && decision != Guid.Empty && device != Guid.Empty && source != Guid.Empty
                    && PersonalSyncWire.IsSha256(resolution.ExpectedRemoteRevisionId) && PersonalSyncWire.IsSha256(resolution.SourceRevisionId)
                    && PersonalSyncWire.IsSha256(resolution.SourceSnapshotSha256) => null,
                _ => "invalid_operation",
            };
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or JsonException or OverflowException)
        { return "invalid_snapshot"; }
    }

    private static bool SameLegacyFacts(PersonalOperation left, PersonalOperation right) => left.Command == "importLegacyRevision"
        && left.Kind == right.Kind && left.ItemId == right.ItemId && left.RevisionId == right.RevisionId
        && left.SnapshotJson == right.SnapshotJson && left.Legacy == right.Legacy && left.Transition == right.Transition;

    private static bool ValidBase(PersonalOperationBase? value) => value is { ExpectedServerVersion: >= 0, PredecessorOperationId: null }
        || value is { ExpectedServerVersion: null, PredecessorOperationId: { } id } && id != Guid.Empty;

    private static async Task<(long? Version, bool Blocked)> ResolveBaseAsync(SqliteConnection connection, SqliteTransaction transaction,
        PersonalBinding binding, Guid deviceId, PersonalOperation operation, CancellationToken cancellationToken)
    {
        if (operation.Base?.PredecessorOperationId is not { } predecessor) { return (operation.Base?.ExpectedServerVersion, false); }
        PersonalReceipt? receipt = await ReceiptAsync(connection, transaction, binding, deviceId, predecessor, cancellationToken).ConfigureAwait(false);
        return receipt is { Outcome: "accepted" or "already_present", Record: { } record } && record.ItemId == operation.ItemId
            && record.Kind == operation.Kind ? (receipt.ResultServerVersion, false) : (null, true);
    }

    private static string? ValidateCreate(PersonalOperation operation)
    {
        if (operation.WriteMode != "edit") { return "invalid_trash"; }
        IPersonalItem item = PersonalSnapshotCodec.Decode(operation.Kind, operation.SnapshotJson);
        if (item is PersonalTask { State: PersonalTaskState.Completed } task)
        { return operation.Transition is { Kind: TaskTransitionKind.Completed } transition && transition.OccurredAtUtc == task.CompletedAtUtc ? null : "invalid_transition"; }
        return operation.Transition is null ? null : "invalid_transition";
    }
    private static string? ValidateWrite(PersonalOperation operation, PersonalRecord head)
    {
        IPersonalItem before = PersonalSnapshotCodec.Decode(head.Kind, head.SnapshotJson);
        IPersonalItem after = PersonalSnapshotCodec.Decode(operation.Kind, operation.SnapshotJson);
        if (operation.WriteMode == "trash")
        { return operation.Transition is null && EquivalentExcept(before, after, TrashFields) ? null : "invalid_trash"; }
        if (before.IsTrashed) { return "trashed_edit_forbidden"; }
        if (before.IsTrashed != after.IsTrashed) { return "invalid_trash"; }
        if (before is not PersonalTask oldTask || after is not PersonalTask newTask)
        { return operation.Transition is null ? null : "invalid_transition"; }
        if (oldTask.State == newTask.State)
        { return operation.Transition is null && oldTask.CompletedAtUtc == newTask.CompletedAtUtc ? null : "invalid_transition"; }
        return operation.Transition is { } transition && (newTask.State == PersonalTaskState.Completed
            ? transition.Kind == TaskTransitionKind.Completed && transition.OccurredAtUtc == newTask.CompletedAtUtc
            : transition.Kind == TaskTransitionKind.Reopened && transition.OccurredAtUtc == newTask.UpdatedAtUtc)
            ? null : "invalid_transition";
    }
    private static readonly string[] TrashFields = ["version", "isTrashed", "updatedAtUtc"];
    private static bool EquivalentExcept(IPersonalItem left, IPersonalItem right, string[] excluded)
    {
        using JsonDocument a = JsonDocument.Parse(PersonalSnapshotCodec.Encode(left));
        using JsonDocument b = JsonDocument.Parse(PersonalSnapshotCodec.Encode(right));
        return a.RootElement.EnumerateObject().Where(property => !excluded.Contains(property.Name, StringComparer.Ordinal))
            .All(property => b.RootElement.TryGetProperty(property.Name, out JsonElement value) && JsonElement.DeepEquals(property.Value, value));
    }

    private static async Task<string?> ValidateResolutionAsync(SqliteConnection connection, SqliteTransaction transaction,
        PersonalBinding binding, PersonalOperation operation, PersonalRecord head, CancellationToken cancellationToken)
    {
        PersonalResolution resolution = operation.Resolution!;
        if (head.RevisionId != resolution.ExpectedRemoteRevisionId) { return "remote_revision_changed"; }
        if (operation.RevisionId == head.RevisionId || operation.RevisionId == resolution.SourceRevisionId) { return "decision_reused"; }
        PersonalHistoryEntry? recovery = await EntryAsync(connection, transaction, binding,
            "recovery:" + resolution.SourceRevisionId, cancellationToken).ConfigureAwait(false);
        if (recovery is null || recovery.DeviceId != resolution.SourceDeviceId || recovery.OperationId != resolution.SourceOperationId
            || recovery.Operation.ItemId != operation.ItemId || recovery.Operation.Kind != operation.Kind
            || PersonalSyncWire.SnapshotSha256(recovery.Operation.SnapshotJson) != resolution.SourceSnapshotSha256)
        { return "resolution_source_invalid"; }
        string expected = resolution.Choice == "local"
            ? PersonalSnapshotCodec.StateSha256(operation.Kind, recovery.Operation.SnapshotJson) : head.StateSha256;
        return PersonalSnapshotCodec.StateSha256(operation.Kind, operation.SnapshotJson) == expected ? null : "resolution_snapshot_changed";
    }

    private static async Task<string?> ReserveDecisionAsync(SqliteConnection connection, SqliteTransaction transaction,
        Guid deviceId, PersonalOperation operation, CancellationToken cancellationToken)
    {
        if (operation.Command != "resolveRecord" || operation.Resolution is not { DecisionId: var decision } || decision == Guid.Empty) { return null; }
        long existing = await ScalarLongAsync(connection, transaction, """
            SELECT (SELECT count(*) FROM personal_decision_reservations WHERE decision_id=$id)
                 + (SELECT count(*) FROM personal_decisions WHERE decision_id=$id);
            """, cancellationToken, ("$id", Key(decision))).ConfigureAwait(false);
        if (existing > 0) { return "decision_reused"; }
        // Reserve the decision even for a refused intent; only an exact original receipt can replay it.
        // This statement shares the transaction with the final immutable receipt, so cancellation rolls both back.
        await ExecuteAsync(connection, transaction,
            "INSERT INTO personal_decision_reservations(decision_id,device_id,operation_id,digest) VALUES($id,$device,$operation,$digest);",
            cancellationToken, ("$id", Key(decision)), ("$device", Key(deviceId)), ("$operation", Key(operation.OperationId)),
            ("$digest", operation.OperationDigest)).ConfigureAwait(false);
        return null;
    }

    private static async Task<string?> ReserveEventsAsync(SqliteConnection connection, SqliteTransaction transaction,
        PersonalOperation operation, string category, CancellationToken cancellationToken)
    {
        string[] identifiers = operation.Transition is { } transition ? [operation.RevisionId, transition.TransitionId] : [operation.RevisionId];
        foreach (string id in identifiers)
        {
            if (await ScalarLongAsync(connection, transaction, "SELECT count(*) FROM personal_event_ids WHERE event_id=$id;", cancellationToken,
                ("$id", id)).ConfigureAwait(false) > 0) { return "event_id_reused"; }
        }
        foreach (string id in identifiers)
        {
            await ExecuteAsync(connection, transaction, "INSERT INTO personal_event_ids(event_id,category,fact_digest) VALUES($id,$category,$digest);", cancellationToken,
            ("$id", id), ("$category", category), ("$digest", operation.OperationDigest)).ConfigureAwait(false);
        }
        return null;
    }
}
