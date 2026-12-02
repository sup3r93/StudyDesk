using System.Text;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Personal.Core;

public sealed partial class PersonalStudyStore
{
    /// <summary>Starts an inert persistent download; no head or personal record changes until the complete stage is committed.</summary>
    public Task<Guid> BeginSnapshotStageAsync(PersonalSyncSession session, PersonalAccess access, CancellationToken cancellationToken = default) =>
        SyncAccessAsync(true, async context =>
        {
            _ = await RequireSessionAsync(context, session, access, cancellationToken).ConfigureAwait(false);
            Guid id = Guid.NewGuid();
            await SyncExecuteAsync(context, """
                INSERT INTO personal_sync_downloads(download_id,epoch,origin,server_id,owner_archive_id,personal_generation,device_id,download_kind,cursor,next_offset,complete,byte_count)
                VALUES($id,$epoch,$origin,$server,$archive,$generation,$device,'snapshot',$cursor,0,0,0);
                """, cancellationToken, ("$id", id.ToString("D")), ("$epoch", session.Epoch), ("$origin", session.Origin), ("$server", session.Binding.ServerId.ToString("D")),
                ("$archive", session.Binding.OwnerArchiveId.ToString("D")), ("$generation", session.Binding.PersonalGeneration.ToString("D")), ("$device", session.DeviceId.ToString("D")), ("$cursor", access.Cursor)).ConfigureAwait(false);
            return id;
        }, cancellationToken);

    private sealed record DownloadState(long Cursor, long? NextOffset, bool Complete, long Bytes, long Chunks);
    private static async Task<DownloadState> RequireDownloadAsync(SyncContext context, PersonalSyncSession session, Guid id, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty) { throw SyncInvalid("A personal download identity is required."); }
        (string Name, object? Value)[] args = [("$id", id.ToString("D")), ("$epoch", session.Epoch), ("$origin", session.Origin),
            ("$server", session.Binding.ServerId.ToString("D")), ("$archive", session.Binding.OwnerArchiveId.ToString("D")),
            ("$generation", session.Binding.PersonalGeneration.ToString("D")), ("$device", session.DeviceId.ToString("D"))];
        long count = await SyncNumberAsync(context, """
            SELECT count(*) FROM personal_sync_downloads WHERE download_id=$id AND epoch=$epoch AND origin=$origin AND server_id=$server
            AND owner_archive_id=$archive AND personal_generation=$generation AND device_id=$device AND download_kind='snapshot';
            """, cancellationToken, args).ConfigureAwait(false);
        if (count != 1) { throw SyncInvalid("The personal download belongs to another association or is unavailable."); }
        using var command = SyncCommand(context, """
            SELECT CASE WHEN typeof(cursor)='integer' THEN cursor END,CASE WHEN next_offset IS NULL OR typeof(next_offset)='integer' THEN next_offset END,
                CASE WHEN typeof(complete)='integer' THEN complete END,CASE WHEN typeof(byte_count)='integer' THEN byte_count END,
                (SELECT count(*) FROM personal_sync_download_chunks WHERE download_id=$id),typeof(next_offset)
            FROM personal_sync_downloads WHERE download_id=$id;
            """, ("$id", id.ToString("D")));
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) || reader.IsDBNull(0) || reader.IsDBNull(2) || reader.IsDBNull(3)
            || reader.GetString(5) is not ("null" or "integer")) { throw SyncInvalid("The personal download metadata is invalid."); }
        long cursor = reader.GetInt64(0), complete = reader.GetInt64(2), bytes = reader.GetInt64(3), chunks = reader.GetInt64(4);
        long? next = reader.IsDBNull(1) ? null : reader.GetInt64(1);
        if (cursor < 0 || complete is < 0 or > 1 || bytes < 0 || bytes > PersonalSyncWire.Limits.MaximumStagedBytes || next < 0 || next > PersonalSyncWire.Limits.MaximumStagedEntries)
        { throw SyncInvalid("The personal download metadata exceeds its limits."); }
        return new(cursor, next, complete == 1, bytes, chunks);
    }

    /// <summary>Validates and stages one bounded page at the exact expected offset, without applying any of its records.</summary>
    public Task AppendSnapshotChunkAsync(PersonalSyncSession session, PersonalAccess access, Guid stageId, PersonalSnapshotChunk chunk, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        return SyncAccessAsync(true, async context =>
        {
            _ = await RequireSessionAsync(context, session, access, cancellationToken).ConfigureAwait(false);
            DownloadState stage = await RequireDownloadAsync(context, session, stageId, cancellationToken).ConfigureAwait(false);
            byte[] bytes = WireBytes(chunk);
            long consumed = checked(chunk.Offset + chunk.Entries.Count);
            if (stage.Complete || stage.NextOffset is null || chunk.Binding != session.Binding || chunk.Cursor != stage.Cursor || chunk.Cursor < access.Cursor
                || chunk.Offset != stage.NextOffset || chunk.Entries.Count > PersonalSyncWire.MaximumPageEntries || chunk.Offset < 0
                || consumed > PersonalSyncWire.Limits.MaximumStagedEntries || chunk.NextOffset is { } next && (next != consumed || next <= chunk.Offset)
                || checked(stage.Bytes + bytes.Length) > PersonalSyncWire.Limits.MaximumStagedBytes)
            { throw SyncInvalid("The personal snapshot page does not continue the exact bounded download."); }
            foreach (PersonalSnapshotEntry entry in chunk.Entries) { PersonalSyncValidation.ValidateEntry(session.Binding, entry); }
            string raw = Encoding.UTF8.GetString(bytes);
            await SyncExecuteAsync(context, """
                INSERT INTO personal_sync_download_chunks(download_id,ordinal,chunk_json,chunk_sha256) VALUES($id,$ordinal,$raw,$sha);
                UPDATE personal_sync_downloads SET next_offset=$next,byte_count=$bytes WHERE download_id=$id;
                """, cancellationToken, ("$id", stageId.ToString("D")), ("$ordinal", stage.Chunks), ("$raw", raw), ("$sha", PersonalSyncWire.SnapshotSha256(raw)),
                ("$next", chunk.NextOffset), ("$bytes", checked(stage.Bytes + bytes.Length))).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    /// <summary>Applies a fully validated snapshot in one transaction; dirty heads and every recovery branch remain preserved.</summary>
    public Task CommitSnapshotStageAsync(PersonalSyncSession session, PersonalAccess access, Guid stageId, CancellationToken cancellationToken = default) =>
        SyncAccessAsync(true, async context =>
        {
            BindingState binding = await RequireSessionAsync(context, session, access, cancellationToken).ConfigureAwait(false);
            DownloadState stage = await RequireDownloadAsync(context, session, stageId, cancellationToken).ConfigureAwait(false);
            if (stage.Complete || stage.NextOffset is not null || stage.Chunks == 0 || stage.Cursor < binding.Cursor || stage.Cursor != access.Cursor)
            { throw SyncInvalid("The personal download is incomplete, obsolete or already committed."); }
            HashSet<string> entries = new(StringComparer.Ordinal);
            long offset = 0, byteCount = 0;
            // First pass retains immutable facts and shadow only. Head application happens after all pages validate.
            for (long index = 0; index < stage.Chunks; index++)
            {
                PersonalSnapshotChunk chunk = await ReadStageChunkAsync(context, stageId, index, cancellationToken).ConfigureAwait(false);
                if (chunk.Binding != session.Binding || chunk.Cursor != stage.Cursor || chunk.Offset != offset || chunk.Entries.Count > PersonalSyncWire.MaximumPageEntries
                    || (index + 1 == stage.Chunks ? chunk.NextOffset is not null : chunk.NextOffset != checked(offset + chunk.Entries.Count)))
                { throw SyncInvalid("The persisted personal download is inconsistent."); }
                byteCount = checked(byteCount + WireBytes(chunk).Length);
                foreach (PersonalSnapshotEntry entry in chunk.Entries)
                {
                    PersonalSyncValidation.ValidateEntry(session.Binding, entry);
                    if (!entries.Add(entry.EntryKey) || entries.Count > PersonalSyncWire.Limits.MaximumStagedEntries) { throw SyncInvalid("The personal download contains duplicate or excessive entries."); }
                    if (entry.Record is { } record)
                    {
                        await AddEventAsync(context, record.RevisionId, record.Kind, record.SnapshotJson, "accepted", record.OriginReplicaId, record.OriginDeviceId, null, cancellationToken).ConfigureAwait(false);
                        await StoreShadowAsync(context, record, stage.Cursor, cancellationToken).ConfigureAwait(false);
                    }
                    else { await ImportHistoryAsync(context, entry.History!, cancellationToken).ConfigureAwait(false); }
                }
                offset = checked(offset + chunk.Entries.Count);
            }
            if (byteCount != stage.Bytes || byteCount > PersonalSyncWire.Limits.MaximumStagedBytes) { throw SyncInvalid("The persisted personal download byte count is inconsistent."); }
            for (long index = 0; index < stage.Chunks; index++)
            {
                PersonalSnapshotChunk chunk = await ReadStageChunkAsync(context, stageId, index, cancellationToken).ConfigureAwait(false);
                foreach (PersonalSnapshotEntry entry in chunk.Entries)
                {
                    if (entry.Record is { } record) { await ProjectHeadAsync(context, record, cancellationToken).ConfigureAwait(false); }
                }
            }
            // Provenance and accepted history receive separate local projection versions, never a new business timestamp.
            IReadOnlyList<string> revisions = await SyncKeysAsync(context, "personal_revision_events e JOIN personal_event_states s ON s.revision_id=e.revision_id", "e.revision_id",
                "WHERE s.state IN('legacy','accepted') AND EXISTS(SELECT 1 FROM personal_v2_items i WHERE i.id=e.item_id) AND NOT EXISTS(SELECT 1 FROM personal_v2_revisions r WHERE r.revision_id=e.revision_id) ORDER BY e.recorded_at,e.revision_id", 64, cancellationToken).ConfigureAwait(false);
            foreach (string revision in revisions) { await ProjectHistoricalEventAsync(context, revision, cancellationToken).ConfigureAwait(false); }
            await SyncExecuteAsync(context, """
                UPDATE personal_sync_binding SET cursor=$cursor WHERE singleton=1;
                UPDATE personal_sync_downloads SET complete=1 WHERE download_id=$id;
                DELETE FROM personal_sync_download_chunks WHERE download_id=$id;
                """, cancellationToken, ("$cursor", stage.Cursor), ("$id", stageId.ToString("D"))).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    private static async Task<PersonalSnapshotChunk> ReadStageChunkAsync(SyncContext context, Guid stage, long ordinal, CancellationToken cancellationToken)
    {
        (string Name, object? Value)[] args = [("$id", stage.ToString("D")), ("$ordinal", ordinal)];
        string raw = await SyncTextAsync(context, "personal_sync_download_chunks", "chunk_json", "download_id=$id AND ordinal=$ordinal", PersonalSyncWire.MaximumMessageBytes, cancellationToken, args).ConfigureAwait(false) ?? throw SyncInvalid("A personal download page is unavailable.");
        string digest = await SyncTextAsync(context, "personal_sync_download_chunks", "chunk_sha256", "download_id=$id AND ordinal=$ordinal", 64, cancellationToken, args).ConfigureAwait(false) ?? throw SyncInvalid("A personal download digest is unavailable.");
        if (digest != PersonalSyncWire.SnapshotSha256(raw)) { throw SyncInvalid("A personal download page digest changed."); }
        return ReadWire<PersonalSnapshotChunk>(raw);
    }

    /// <summary>Deletes only this session's explicitly named inert download; personal heads and recovery events are not touched.</summary>
    public Task AbortSnapshotStageAsync(PersonalSyncSession session, Guid stageId, CancellationToken cancellationToken = default) =>
        SyncAccessAsync(true, async context =>
        {
            _ = await RequireSessionAsync(context, session, null, cancellationToken).ConfigureAwait(false);
            _ = await RequireDownloadAsync(context, session, stageId, cancellationToken).ConfigureAwait(false);
            await SyncExecuteAsync(context, "DELETE FROM personal_sync_downloads WHERE download_id=$id;", cancellationToken, ("$id", stageId.ToString("D"))).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    /// <summary>Stages a caller-owned bounded sequence using the same persistent path as the streaming native transport.</summary>
    public async Task ApplySnapshotAsync(PersonalSyncSession session, PersonalAccess access, IReadOnlyList<PersonalSnapshotChunk> chunks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        Guid id = await BeginSnapshotStageAsync(session, access, cancellationToken).ConfigureAwait(false);
        foreach (PersonalSnapshotChunk chunk in chunks) { await AppendSnapshotChunkAsync(session, access, id, chunk, cancellationToken).ConfigureAwait(false); }
        await CommitSnapshotStageAsync(session, access, id, cancellationToken).ConfigureAwait(false);
    }
}
