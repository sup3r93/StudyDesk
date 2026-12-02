using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Personal.Core;

public sealed partial class PersonalStudyStore
{
    /// <summary>Freezes eligible original intents, or replays the outstanding batch without adding newer edits.</summary>
    public Task<PersonalPushRequest> FreezePendingAsync(PersonalSyncSession session, PersonalAccess freshAccess, int limit = 8, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, PersonalSyncWire.MaximumOperations);
        return SyncAccessAsync(true, async context =>
        {
            BindingState state = await RequireSessionAsync(context, session, freshAccess, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<string> frozen = await SyncKeysAsync(context, "personal_sync_operations o JOIN personal_sync_intents i ON i.intent_id=o.intent_id", "o.operation_id",
                "WHERE o.epoch=$epoch AND NOT EXISTS(SELECT 1 FROM personal_sync_receipts r WHERE r.operation_id=o.operation_id AND r.device_id=o.device_id AND r.owner_archive_id=o.owner_archive_id AND r.personal_generation=o.personal_generation) ORDER BY i.sequence", 36,
                cancellationToken, ("$epoch", session.Epoch)).ConfigureAwait(false);
            List<PersonalOperation> operations = [];
            if (frozen.Count > 0)
            {
                if (frozen.Count > limit) { throw SyncInvalid("The outstanding immutable batch exceeds the requested operation count."); }
                foreach (string key in frozen) { operations.Add(await ReadOperationAsync(context, ParseGuid(key), session, cancellationToken).ConfigureAwait(false)); }
                return new PersonalPushRequest(session.Binding, session.DeviceId, operations);
            }
            IReadOnlyList<string> intents = await SyncKeysAsync(context, "personal_sync_intents i", "i.intent_id",
                "WHERE NOT EXISTS(SELECT 1 FROM personal_sync_operations o WHERE o.intent_id=i.intent_id) ORDER BY i.sequence", 36, cancellationToken).ConfigureAwait(false);
            foreach (string key in intents)
            {
                if (operations.Count == limit) { break; }
                PersonalOperation? operation = await FreezeIntentAsync(context, state, key, cancellationToken).ConfigureAwait(false);
                if (operation is null) { continue; }
                operations.Add(operation);
                if (WireBytes(new PersonalPushRequest(session.Binding, session.DeviceId, operations)).Length > PersonalSyncWire.MaximumMessageBytes)
                { throw SyncInvalid("The personal operation batch exceeds its byte limit."); }
            }
            return new PersonalPushRequest(session.Binding, session.DeviceId, operations);
        }, cancellationToken);
    }

    private static async Task<PersonalOperation?> FreezeIntentAsync(SyncContext context, BindingState state, string intent, CancellationToken cancellationToken)
    {
        PersonalSyncSession session = state.Session!;
        string predicate = "intent_id=$intent";
        (string Name, object? Value)[] args = [("$intent", intent)];
        string command = await SyncTextAsync(context, "personal_sync_intents", "command", predicate, 32, cancellationToken, args).ConfigureAwait(false) ?? throw SyncInvalid("A personal intent is unavailable.");
        string revision = await SyncTextAsync(context, "personal_sync_intents", "revision_id", predicate, 64, cancellationToken, args).ConfigureAwait(false) ?? throw SyncInvalid("A personal intent revision is unavailable.");
        long kindNumber = await SyncNumberAsync(context, "SELECT CASE WHEN typeof(kind)='integer' THEN kind END FROM personal_sync_intents WHERE intent_id=$intent;", cancellationToken, args).ConfigureAwait(false);
        if (kindNumber is < 1 or > 3) { throw SyncInvalid("A personal intent kind is invalid."); }
        PersonalItemKind kind = (PersonalItemKind)kindNumber;
        string raw = await EventRawAsync(context, revision, cancellationToken).ConfigureAwait(false);
        IPersonalItem item = PersonalSnapshotCodec.Decode(kind, raw);
        string id = await SyncTextAsync(context, "personal_sync_intents", "item_id", predicate, 36, cancellationToken, args).ConfigureAwait(false) ?? throw SyncInvalid("A personal intent identity is unavailable.");
        if (ParseGuid(id) != item.Id) { throw SyncInvalid("A personal intent identity is inconsistent."); }
        string? predecessor = await SyncTextAsync(context, "personal_sync_intents", "predecessor_intent_id", predicate, 36, cancellationToken, args).ConfigureAwait(false);
        PersonalOperationBase? operationBase = null;
        if (command != "importLegacyRevision")
        {
            if (predecessor is not null)
            {
                string? receiptText = await SyncTextAsync(context, "personal_sync_receipts", "receipt_json", "operation_id=$predecessor AND device_id=$device AND owner_archive_id=$archive AND personal_generation=$generation", PersonalSyncWire.MaximumOperationBytes,
                    cancellationToken, ("$predecessor", predecessor), ("$device", session.DeviceId.ToString("D")), ("$archive", session.Binding.OwnerArchiveId.ToString("D")), ("$generation", session.Binding.PersonalGeneration.ToString("D"))).ConfigureAwait(false);
                if (receiptText is null) { return null; }
                PersonalReceipt parent = ReadWire<PersonalReceipt>(receiptText);
                operationBase = parent.Outcome is "accepted" or "already_present"
                    ? new(parent.ResultServerVersion ?? throw SyncInvalid("An acknowledged predecessor has no head version."), null)
                    : new(null, ParseGuid(predecessor));
            }
            else
            {
                long baseline = await SyncNumberAsync(context, "SELECT CASE WHEN typeof(base_server_version)='integer' THEN base_server_version END FROM personal_sync_intents WHERE intent_id=$intent;", cancellationToken, args).ConfigureAwait(false);
                if (baseline < 0) { throw SyncInvalid("A personal intent base is invalid."); }
                operationBase = new(baseline, null);
            }
        }
        PersonalTransition? transition = command is "seedRecord" or "resolveRecord" ? null : await EventTransitionAsync(context, revision, cancellationToken).ConfigureAwait(false);
        PersonalLegacyOrigin? legacy = command == "importLegacyRevision" ? new(item.Version, item.UpdatedAtUtc, PersonalSyncWire.SnapshotSha256(raw)) : null;
        PersonalResolution? resolution = null;
        if (command == "resolveRecord")
        {
            Guid decision = ParseGuid(await SyncTextAsync(context, "personal_sync_intents", "decision_id", predicate, 36, cancellationToken, args).ConfigureAwait(false));
            string remoteRevision = await SyncTextAsync(context, "personal_sync_intents", "expected_remote_revision_id", predicate, 64, cancellationToken, args).ConfigureAwait(false) ?? throw SyncInvalid("The reviewed remote revision is unavailable.");
            string sourceRevision = await SyncTextAsync(context, "personal_sync_intents", "chosen_revision_id", predicate, 64, cancellationToken, args).ConfigureAwait(false) ?? throw SyncInvalid("The reviewed recovery revision is unavailable.");
            string sourceOperation = await SyncTextAsync(context, "personal_sync_issues", "operation_id", "resolved_by_decision_id=$decision", 36, cancellationToken, ("$decision", decision.ToString("D"))).ConfigureAwait(false) ?? throw SyncInvalid("The reviewed recovery operation is unavailable.");
            PersonalOperation source = await ReadOperationAsync(context, ParseGuid(sourceOperation), session, cancellationToken).ConfigureAwait(false);
            string choice = sourceRevision == source.RevisionId ? "local" : sourceRevision == remoteRevision ? "server" : throw SyncInvalid("The reviewed decision source is inconsistent.");
            // The chosen source identity remains the rejected proposal even when the displayed server head is chosen.
            resolution = new(decision, remoteRevision, session.DeviceId, source.OperationId, source.RevisionId, PersonalSyncWire.SnapshotSha256(source.SnapshotJson), choice);
        }
        Guid operationId = ParseGuid(intent);
        PersonalOperation operation = new(operationId, state.ReplicaId, command, kind, item.Id, revision, operationBase, raw, transition,
            command == "writeRecord" ? await ReadWriteModeAsync(context, kind, item, cancellationToken).ConfigureAwait(false) : null, legacy, resolution, "");
        operation = operation with { OperationDigest = PersonalSyncWire.OperationSha256(session.Binding, session.DeviceId, operation) };
        await SyncExecuteAsync(context, """
            INSERT INTO personal_sync_operations(operation_id,intent_id,epoch,origin,server_id,owner_archive_id,personal_generation,device_id,operation_json,operation_sha256)
            VALUES($op,$op,$epoch,$origin,$server,$archive,$generation,$device,$json,$sha);
            """, cancellationToken, ("$op", intent), ("$epoch", session.Epoch), ("$origin", session.Origin), ("$server", session.Binding.ServerId.ToString("D")),
            ("$archive", session.Binding.OwnerArchiveId.ToString("D")), ("$generation", session.Binding.PersonalGeneration.ToString("D")), ("$device", session.DeviceId.ToString("D")),
            ("$json", WireText(operation)), ("$sha", operation.OperationDigest)).ConfigureAwait(false);
        return operation;
    }

    private static async Task<PersonalOperation> ReadOperationAsync(SyncContext context, Guid id, PersonalSyncSession session, CancellationToken cancellationToken)
    {
        string raw = await SyncTextAsync(context, "personal_sync_operations", "operation_json", "operation_id=$op AND epoch=$epoch AND origin=$origin AND server_id=$server AND owner_archive_id=$archive AND personal_generation=$generation AND device_id=$device",
            PersonalSyncWire.MaximumOperationBytes, cancellationToken, ("$op", id.ToString("D")), ("$epoch", session.Epoch), ("$origin", session.Origin),
            ("$server", session.Binding.ServerId.ToString("D")), ("$archive", session.Binding.OwnerArchiveId.ToString("D")),
            ("$generation", session.Binding.PersonalGeneration.ToString("D")), ("$device", session.DeviceId.ToString("D"))).ConfigureAwait(false) ?? throw SyncInvalid("The immutable operation belongs to another association or is unavailable.");
        PersonalOperation operation = ReadWire<PersonalOperation>(raw);
        if (operation.OperationId != id || operation.OperationDigest != PersonalSyncWire.OperationSha256(session.Binding, session.DeviceId, operation)) { throw SyncInvalid("A frozen operation digest is inconsistent."); }
        return operation;
    }

    /// <summary>Correlates and commits immutable original receipts atomically; an older acknowledgement never replaces a newer local head.</summary>
    public Task ApplyReceiptsAsync(PersonalSyncSession session, PersonalAccess access, PersonalPushRequest request, PersonalPushResponse response, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(response);
        return SyncAccessAsync(true, async context =>
        {
            _ = await RequireSessionAsync(context, session, access, cancellationToken).ConfigureAwait(false);
            if (request.Binding != session.Binding || request.ExpectedDeviceId != session.DeviceId || response.Binding != session.Binding
                || response.AuthenticatedDeviceId != session.DeviceId || response.Cursor < access.Cursor || request.Operations.Count != response.Receipts.Count
                || request.Operations.Count > PersonalSyncWire.MaximumOperations || request.Operations.Select(op => op.OperationId).Distinct().Count() != request.Operations.Count)
            { throw SyncInvalid("The personal receipt batch does not match its original request."); }
            for (int index = 0; index < request.Operations.Count; index++)
            {
                PersonalOperation operation = request.Operations[index];
                PersonalOperation stored = await ReadOperationAsync(context, operation.OperationId, session, cancellationToken).ConfigureAwait(false);
                PersonalReceipt receipt = response.Receipts[index];
                PersonalSyncValidation.ValidateReceipt(receipt);
                if (WireText(stored) != WireText(operation) || receipt.Binding != session.Binding || receipt.DeviceId != session.DeviceId || receipt.OperationId != operation.OperationId
                    || receipt.OperationDigest != operation.OperationDigest || receipt.CommitCursor > response.Cursor || receipt.Record is { } rec && (rec.ItemId != operation.ItemId || rec.Kind != operation.Kind))
                { throw SyncInvalid("A personal receipt does not match its immutable operation."); }
                if (receipt.Outcome is "accepted" or "already_present")
                {
                    if (operation.Command == "importLegacyRevision")
                    {
                        if (receipt.Record is not null) { throw SyncInvalid("Legacy provenance cannot become a current head."); }
                    }
                    else if (receipt.Record is not { } head || head.StateSha256 != PersonalSnapshotCodec.StateSha256(operation.Kind, operation.SnapshotJson)
                        || receipt.Outcome == "accepted" && (head.RevisionId != operation.RevisionId || head.SnapshotJson != operation.SnapshotJson))
                    { throw SyncInvalid("The acknowledged personal head differs from the proposed record."); }
                }
                await StoreReceiptAsync(context, session, operation, receipt, cancellationToken).ConfigureAwait(false);
            }
            return true;
        }, cancellationToken);
    }

    private async Task StoreReceiptAsync(SyncContext context, PersonalSyncSession session, PersonalOperation operation, PersonalReceipt receipt, CancellationToken cancellationToken)
    {
        string predicate = "owner_archive_id=$archive AND personal_generation=$generation AND device_id=$device AND operation_id=$op";
        (string Name, object? Value)[] args = [("$archive", session.Binding.OwnerArchiveId.ToString("D")), ("$generation", session.Binding.PersonalGeneration.ToString("D")), ("$device", session.DeviceId.ToString("D")), ("$op", operation.OperationId.ToString("D"))];
        string? previous = await SyncTextAsync(context, "personal_sync_receipts", "receipt_json", predicate, PersonalSyncWire.MaximumOperationBytes, cancellationToken, args).ConfigureAwait(false);
        string raw = WireText(receipt);
        if (previous is not null)
        {
            if (previous != raw) { throw SyncInvalid("A personal operation receipt changed after it became immutable."); }
            return;
        }
        await SyncExecuteAsync(context, """
            INSERT INTO personal_sync_receipts(owner_archive_id,personal_generation,device_id,operation_id,operation_sha256,outcome,receipt_json,recorded_at)
            VALUES($archive,$generation,$device,$op,$sha,$outcome,$raw,$at);
            """, cancellationToken, args.Concat([("$sha", (object?)operation.OperationDigest), ("$outcome", receipt.Outcome), ("$raw", raw), ("$at", UtcText(clock.GetUtcNow().ToUniversalTime()))]).ToArray()).ConfigureAwait(false);
        bool positive = receipt.Outcome is "accepted" or "already_present";
        string state = operation.Command == "importLegacyRevision" ? "legacy" : positive && receipt.Record?.RevisionId == operation.RevisionId ? "accepted" : "recovery";
        await SyncExecuteAsync(context, "UPDATE personal_event_states SET state=$state,server_version=$version,operation_id=$op,change_cursor=$cursor WHERE revision_id=$revision;", cancellationToken,
            ("$state", state), ("$version", receipt.Record?.RevisionId == operation.RevisionId ? receipt.ResultServerVersion : null), ("$op", operation.OperationId.ToString("D")),
            ("$cursor", receipt.CommitCursor), ("$revision", operation.RevisionId)).ConfigureAwait(false);
        if (receipt.Record is { } record) { await StoreShadowAsync(context, record, receipt.CommitCursor ?? 0, cancellationToken).ConfigureAwait(false); }
        if (!positive)
        {
            await SyncExecuteAsync(context, """
                INSERT INTO personal_sync_issues(issue_id,operation_id,item_id,outcome,original_remote_json,original_remote_version,original_remote_revision_id)
                VALUES($issue,$op,$id,$outcome,$remote,$version,$revision);
                """, cancellationToken, ("$issue", Guid.NewGuid().ToString("D")), ("$op", operation.OperationId.ToString("D")), ("$id", operation.ItemId.ToString("D")),
                ("$outcome", receipt.Outcome), ("$remote", receipt.Record is null ? null : WireText(receipt.Record)), ("$version", receipt.Record?.ServerVersion), ("$revision", receipt.Record?.RevisionId)).ConfigureAwait(false);
        }
        if (operation.Resolution is { } resolution)
        {
            if (positive) { await ResolveAncestorIssuesAsync(context, session, operation, resolution, cancellationToken).ConfigureAwait(false); }
            await SyncExecuteAsync(context, positive
                ? "UPDATE personal_sync_issues SET resolved_at=$at WHERE resolved_by_decision_id=$decision;"
                : "UPDATE personal_sync_issues SET resolved_by_decision_id=NULL WHERE resolved_by_decision_id=$decision;", cancellationToken,
                ("$at", UtcText(clock.GetUtcNow().ToUniversalTime())), ("$decision", resolution.DecisionId.ToString("D"))).ConfigureAwait(false);
        }
    }
    private async Task ResolveAncestorIssuesAsync(SyncContext context, PersonalSyncSession session, PersonalOperation decisionOperation,
        PersonalResolution resolution, CancellationToken cancellationToken)
    {
        HashSet<Guid> visited = [];
        List<Guid> ancestors = [];
        Guid? next = resolution.SourceOperationId;
        while (next is { } id)
        {
            if (!visited.Add(id)) { throw SyncInvalid("The immutable personal predecessor chain contains a cycle."); }
            PersonalOperation ancestor = await ReadOperationAsync(context, id, session, cancellationToken).ConfigureAwait(false);
            if (ancestor.ItemId != decisionOperation.ItemId || ancestor.Kind != decisionOperation.Kind)
            { throw SyncInvalid("The immutable personal predecessor chain crosses another record."); }
            string receiptRaw = await SyncTextAsync(context, "personal_sync_receipts", "receipt_json",
                "operation_id=$op AND owner_archive_id=$archive AND personal_generation=$generation AND device_id=$device", PersonalSyncWire.MaximumOperationBytes,
                cancellationToken, ("$op", id.ToString("D")), ("$archive", session.Binding.OwnerArchiveId.ToString("D")),
                ("$generation", session.Binding.PersonalGeneration.ToString("D")), ("$device", session.DeviceId.ToString("D"))).ConfigureAwait(false)
                ?? throw SyncInvalid("A personal recovery predecessor has no original receipt.");
            PersonalReceipt receipt = ReadWire<PersonalReceipt>(receiptRaw);
            if (receipt.OperationDigest != ancestor.OperationDigest || receipt.Outcome is "accepted" or "already_present")
            { throw SyncInvalid("A personal recovery predecessor is not an original rejected operation."); }
            ancestors.Add(id);
            next = ancestor.Base?.PredecessorOperationId;
        }
        foreach (Guid ancestor in ancestors)
        {
            await SyncExecuteAsync(context, """
                UPDATE personal_sync_issues SET resolved_by_decision_id=$decision,resolved_at=$at
                WHERE operation_id=$op AND item_id=$id AND resolved_at IS NULL
                  AND (resolved_by_decision_id IS NULL OR resolved_by_decision_id=$decision);
                """, cancellationToken, ("$decision", resolution.DecisionId.ToString("D")), ("$at", UtcText(clock.GetUtcNow().ToUniversalTime())),
                ("$op", ancestor.ToString("D")), ("$id", decisionOperation.ItemId.ToString("D"))).ConfigureAwait(false);
        }
    }
}
