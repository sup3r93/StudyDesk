using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Personal.Core;

public sealed partial class PersonalStudyStore
{
    private static async Task<string> ReadWriteModeAsync(SyncContext context, PersonalItemKind kind, IPersonalItem item, CancellationToken cancellationToken)
    {
        string? before = await SyncTextAsync(context, "personal_v2_revisions", "payload", "item_id=$id AND version=(SELECT MAX(version) FROM personal_v2_revisions WHERE item_id=$id AND version<$version)",
            MaximumSnapshotBytes, cancellationToken, ("$id", item.Id.ToString("D")), ("$version", item.Version)).ConfigureAwait(false);
        return before is not null && PersonalSnapshotCodec.Decode(kind, before).IsTrashed != item.IsTrashed ? "trash" : "edit";
    }

    private static async Task<PersonalRecord?> ReadShadowAsync(SyncContext context, Guid id, CancellationToken cancellationToken)
    {
        string? raw = await SyncTextAsync(context, "personal_server_shadow", "record_json", "item_id=$id", PersonalSyncWire.MaximumOperationBytes,
            cancellationToken, ("$id", id.ToString("D"))).ConfigureAwait(false);
        if (raw is null) { return null; }
        PersonalRecord record = ReadWire<PersonalRecord>(raw);
        PersonalSyncValidation.ValidateRecord(record);
        if (record.ItemId != id) { throw SyncInvalid("The personal shadow identity is inconsistent."); }
        return record;
    }

    private static async Task StoreShadowAsync(SyncContext context, PersonalRecord record, long cursor, CancellationToken cancellationToken)
    {
        PersonalSyncValidation.ValidateRecord(record);
        PersonalRecord? previous = await ReadShadowAsync(context, record.ItemId, cancellationToken).ConfigureAwait(false);
        if (previous is not null)
        {
            if (previous.ServerVersion > record.ServerVersion)
            {
                if (cursor != 0) { throw SyncInvalid("The personal server head regressed; local data was preserved."); }
                return;
            }
            if (previous.ServerVersion == record.ServerVersion && previous != record) { throw SyncInvalid("The personal server changed an immutable revision at the same version."); }
        }
        await SyncExecuteAsync(context, """
            INSERT INTO personal_server_shadow(item_id,kind,server_version,revision_id,record_json,state_sha256,change_cursor)
            VALUES($id,$kind,$version,$revision,$raw,$state,$cursor)
            ON CONFLICT(item_id) DO UPDATE SET kind=$kind,server_version=$version,revision_id=$revision,record_json=$raw,state_sha256=$state,
                change_cursor=MAX(personal_server_shadow.change_cursor,$cursor);
            """, cancellationToken, ("$id", record.ItemId.ToString("D")), ("$kind", (int)record.Kind), ("$version", record.ServerVersion),
            ("$revision", record.RevisionId), ("$raw", WireText(record)), ("$state", record.StateSha256), ("$cursor", cursor)).ConfigureAwait(false);
    }

    private static async Task ImportHistoryAsync(SyncContext context, PersonalHistoryEntry entry, CancellationToken cancellationToken)
    {
        PersonalOperation operation = entry.Operation;
        await AddEventAsync(context, operation.RevisionId, operation.Kind, operation.SnapshotJson, entry.Category,
            operation.ReplicaId, entry.DeviceId, null, cancellationToken).ConfigureAwait(false);
        if (operation.Transition is { } transition) { await AddTransitionEventAsync(context, operation.RevisionId, transition, null, cancellationToken).ConfigureAwait(false); }
        string? oldState = await SyncTextAsync(context, "personal_event_states", "state", "revision_id=$revision", 16, cancellationToken, ("$revision", operation.RevisionId)).ConfigureAwait(false);
        if (oldState == "accepted" && entry.Category != "accepted") { throw SyncInvalid("An accepted personal event cannot become recovery or legacy provenance."); }
        await SyncExecuteAsync(context, """
            UPDATE personal_event_states SET state=$state,server_version=$version,operation_id=$operation WHERE revision_id=$revision;
            """, cancellationToken, ("$state", entry.Category), ("$version", entry.AcceptedRecord?.ServerVersion),
            ("$operation", operation.OperationId.ToString("D")), ("$revision", operation.RevisionId)).ConfigureAwait(false);
    }

    private async Task ProjectHeadAsync(SyncContext context, PersonalRecord record, CancellationToken cancellationToken)
    {
        Guid id = record.ItemId;
        PersonalItemRead? current = await MeasureItemAsync(context.Connection, context.Transaction, id, context.Encoding, SyncTables, cancellationToken).ConfigureAwait(false);
        if (current is not null && current.Kind != record.Kind) { throw SyncInvalid("The remote personal identity belongs to another record kind."); }
        long dirty = await SyncNumberAsync(context, """
            SELECT (SELECT count(*) FROM personal_sync_intents i WHERE i.item_id=$id AND i.command!='importLegacyRevision'
                AND NOT EXISTS(SELECT 1 FROM personal_sync_operations o JOIN personal_sync_receipts r ON r.operation_id=o.operation_id
                    AND r.device_id=o.device_id AND r.owner_archive_id=o.owner_archive_id AND r.personal_generation=o.personal_generation WHERE o.intent_id=i.intent_id))
                +(SELECT count(*) FROM personal_sync_issues WHERE item_id=$id AND resolved_at IS NULL);
            """, cancellationToken, ("$id", id.ToString("D"))).ConfigureAwait(false);
        if (dirty != 0) { return; }
        string? currentRevision = await SyncTextAsync(context, "personal_v2_items", "revision_id", "id=$id", 64, cancellationToken, ("$id", id.ToString("D"))).ConfigureAwait(false);
        if (currentRevision == record.RevisionId) { return; }
        IPersonalItem source = PersonalSnapshotCodec.Decode(record.Kind, record.SnapshotJson);
        long existingVersion = await SyncNumberAsync(context, "SELECT COALESCE((SELECT version FROM personal_v2_revisions WHERE revision_id=$revision),0);", cancellationToken, ("$revision", record.RevisionId)).ConfigureAwait(false);
        long version = existingVersion > 0 ? existingVersion : await NextLocalVersionAsync(context.Connection, context.Transaction, id, current?.Version ?? 0, cancellationToken).ConfigureAwait(false);
        if (current is not null && version <= current.Version) { throw SyncInvalid("A personal head cannot regress its local compare-and-swap version."); }
        IPersonalItem projected = WithLocalVersion(source, version);
        await SyncExecuteAsync(context, """
            INSERT INTO personal_v2_items(id,kind,version,is_trashed,payload,updated_at,revision_id) VALUES($id,$kind,$version,$trash,$raw,$at,$revision)
            ON CONFLICT(id) DO UPDATE SET version=$version,is_trashed=$trash,payload=$raw,updated_at=$at,revision_id=$revision WHERE personal_v2_items.kind=$kind;
            """, cancellationToken, ("$id", id.ToString("D")), ("$kind", (int)record.Kind), ("$version", version), ("$trash", projected.IsTrashed ? 1 : 0),
            ("$raw", PersonalSnapshotCodec.Encode(projected)), ("$at", UtcText(projected.UpdatedAtUtc)), ("$revision", record.RevisionId)).ConfigureAwait(false);
        if (existingVersion == 0)
        {
            await AddProjectedRevisionAsync(context, record.Kind, projected, record.RevisionId, cancellationToken).ConfigureAwait(false);
            PersonalTransition? transition = await EventTransitionAsync(context, record.RevisionId, cancellationToken).ConfigureAwait(false);
            if (transition is not null) { await ProjectTransitionAsync(context, id, version, transition, cancellationToken).ConfigureAwait(false); }
        }
    }

    private async Task ProjectHistoricalEventAsync(SyncContext context, string revision, CancellationToken cancellationToken)
    {
        string raw = await EventRawAsync(context, revision, cancellationToken).ConfigureAwait(false);
        long kindValue = await SyncNumberAsync(context, "SELECT kind FROM personal_revision_events WHERE revision_id=$revision;", cancellationToken, ("$revision", revision)).ConfigureAwait(false);
        if (kindValue is < 1 or > 3) { throw SyncInvalid("A personal history kind is invalid."); }
        PersonalItemKind kind = (PersonalItemKind)kindValue;
        IPersonalItem source = PersonalSnapshotCodec.Decode(kind, raw);
        PersonalItemRead current = await MeasureItemAsync(context.Connection, context.Transaction, source.Id, context.Encoding, SyncTables, cancellationToken).ConfigureAwait(false)
            ?? throw SyncInvalid("The personal historical record has no current identity.");
        if (current.Kind != kind) { throw SyncInvalid("A personal historical identity changed kind."); }
        long version = await NextLocalVersionAsync(context.Connection, context.Transaction, source.Id, current.Version, cancellationToken).ConfigureAwait(false);
        await AddProjectedRevisionAsync(context, kind, WithLocalVersion(source, version), revision, cancellationToken).ConfigureAwait(false);
        PersonalTransition? transition = await EventTransitionAsync(context, revision, cancellationToken).ConfigureAwait(false);
        if (transition is not null) { await ProjectTransitionAsync(context, source.Id, version, transition, cancellationToken).ConfigureAwait(false); }
    }
}
