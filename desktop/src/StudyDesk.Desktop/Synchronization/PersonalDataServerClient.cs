using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Desktop.Synchronization;

/// <summary>Reports a private capability or binding stop without exposing remote content or changing local work.</summary>
internal sealed class PersonalCompatibilityException(bool associationChanged) : InvalidOperationException("The personal synchronization authority or capability is unavailable.")
{
    internal bool AssociationChanged { get; } = associationChanged;
}

internal sealed record PersonalSnapshotDownload(long Cursor, int EntryCount, long DecodedBytes);

/// <summary>Uses the owner-only personal protocol; no page queue, note save, renderer or account flow is involved.</summary>
internal sealed class PersonalDataServerClient : IDisposable
{
    private const long MaximumTransferBytes = 1024L * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly PersonalHttpTransport transport;
    private PersonalAccess? verifiedAccess;

    internal PersonalDataServerClient(Uri origin, string token, bool allowInsecureLoopback = false)
    {
        Origin = ServerEndpointPolicy.Validate(origin.AbsoluteUri, allowInsecureLoopback);
        transport = new PersonalHttpTransport(Origin, token, allowInsecureLoopback);
    }

    internal PersonalDataServerClient(Uri origin, string token, HttpMessageHandler handler, bool allowInsecureLoopback = false)
    {
        Origin = ServerEndpointPolicy.Validate(origin.AbsoluteUri, allowInsecureLoopback);
        transport = new PersonalHttpTransport(Origin, token, handler, allowInsecureLoopback);
    }

    internal Uri Origin { get; }
    internal string OriginKey => PersonalOriginPolicy.Canonical(Origin);

    /// <summary>Verifies fresh public server identity before fresh authenticated personal capability access; neither step freezes or initializes a store.</summary>
    internal async Task<PersonalAccess> VerifyPersonalAccessAsync(CancellationToken cancellationToken = default)
    {
        verifiedAccess = null;
        byte[] publicBytes = await transport.SendAsync(HttpMethod.Get, "v1/server", null, null, cancellationToken).ConfigureAwait(false);
        ServerInfoResponse info = PersonalSyncWire.Deserialize<ServerInfoResponse>(publicBytes);
        if (info.ProtocolVersion != 1 || info.ServerId == Guid.Empty)
        { throw new PersonalCompatibilityException(false); }
        byte[] bytes = await transport.SendAsync(HttpMethod.Get, "v1/personal/access", null, null, cancellationToken).ConfigureAwait(false);
        PersonalAccess access = PersonalSyncWire.Deserialize<PersonalAccess>(bytes);
        if (access.Binding is null || access.Binding.ServerId != info.ServerId || access.Binding.OwnerArchiveId == Guid.Empty
            || access.Binding.PersonalGeneration == Guid.Empty || access.AuthenticatedDeviceId == Guid.Empty
            || access.Permission != "owner-private" || access.Capability != PersonalSyncWire.Capability
            || access.Cursor < 0 || access.Limits != PersonalSyncWire.Limits)
        { throw new PersonalCompatibilityException(false); }
        verifiedAccess = access;
        return access;
    }

    /// <summary>Checks the complete submitted set before any caller may apply a receipt; original retry outcomes are retained.</summary>
    internal async Task<PersonalPushResponse> PushAsync(PersonalAccess access, PersonalPushRequest request, CancellationToken cancellationToken = default)
    {
        RequireAccess(access);
        ArgumentNullException.ThrowIfNull(request);
        if (request.Binding != access.Binding || request.ExpectedDeviceId != access.AuthenticatedDeviceId)
        { throw new PersonalCompatibilityException(true); }
        if (request.Operations.Any(item => item is null) || request.Operations.Count is < 1 or > PersonalSyncWire.MaximumOperations
            || request.Operations.Select(item => item.OperationId).Distinct().Count() != request.Operations.Count)
        { throw InvalidResponse(); }
        foreach (PersonalOperation operation in request.Operations)
        {
            if (operation is null) { throw InvalidResponse(); }
            // Bound the snapshot and every other string before the shared serializer/digest can allocate an operation envelope.
            _ = PersonalSnapshotCodec.Decode(operation.Kind, operation.SnapshotJson);
            if (operation.Command is not ("seedRecord" or "writeRecord" or "importLegacyRevision" or "resolveRecord")
                || !PersonalSyncWire.IsSha256(operation.RevisionId) || !PersonalSyncWire.IsSha256(operation.OperationDigest)
                || operation.WriteMode is not (null or "edit" or "trash")
                || (operation.Transition is { } transition && !PersonalSyncWire.IsSha256(transition.TransitionId))
                || (operation.Legacy is { } legacy && !PersonalSyncWire.IsSha256(legacy.SourceSnapshotSha256))
                || (operation.Resolution is { } resolution && (!PersonalSyncWire.IsSha256(resolution.ExpectedRemoteRevisionId)
                    || !PersonalSyncWire.IsSha256(resolution.SourceRevisionId) || !PersonalSyncWire.IsSha256(resolution.SourceSnapshotSha256)
                    || resolution.Choice is not ("local" or "server")))
                || PersonalSyncWire.OperationSha256(access.Binding, access.AuthenticatedDeviceId, operation) != operation.OperationDigest)
            { throw InvalidResponse(); }
            if (PersonalSyncWire.Serialize(operation).Length > PersonalSyncWire.MaximumOperationBytes) { throw InvalidResponse(); }
        }
        byte[] body = PersonalSyncWire.Serialize(request);
        PersonalPushResponse response = PersonalSyncWire.Deserialize<PersonalPushResponse>(
            await transport.SendAsync(HttpMethod.Post, "v1/personal/sync/push", body, null, cancellationToken).ConfigureAwait(false));
        RequireAccess(access);
        if (response.Binding != access.Binding || response.AuthenticatedDeviceId != access.AuthenticatedDeviceId || response.Cursor < 0
            || response.Receipts.Any(item => item is null) || response.Receipts.Count != request.Operations.Count
            || response.Receipts.Select(item => item.OperationId).Distinct().Count() != response.Receipts.Count)
        { throw InvalidResponse(); }
        Dictionary<Guid, PersonalOperation> submitted = request.Operations.ToDictionary(item => item.OperationId);
        foreach (PersonalReceipt receipt in response.Receipts)
        {
            PersonalSyncValidation.ValidateReceipt(receipt);
            if (!submitted.TryGetValue(receipt.OperationId, out PersonalOperation? operation)
                || receipt.Binding != access.Binding || receipt.DeviceId != access.AuthenticatedDeviceId
                || receipt.OperationDigest != operation.OperationDigest || receipt.CommitCursor > response.Cursor)
            { throw InvalidResponse(); }
            if (receipt.Outcome == "already_present" && (operation.Command == "importLegacyRevision"
                ? receipt.Code != "legacy_already_present" : operation.Command != "seedRecord" || receipt.Code != "ok"))
            { throw InvalidResponse(); }
            if (receipt.Outcome is "accepted" or "already_present" && operation.Command != "importLegacyRevision")
            {
                if (receipt.Record is not PersonalRecord accepted || accepted.ItemId != operation.ItemId || accepted.Kind != operation.Kind
                    || receipt.ResultServerVersion != accepted.ServerVersion
                    || accepted.StateSha256 != PersonalSnapshotCodec.StateSha256(operation.Kind, operation.SnapshotJson)
                    || (receipt.Outcome == "accepted" && accepted.SnapshotJson != operation.SnapshotJson))
                { throw InvalidResponse(); }
            }
        }
        return response;
    }

    /// <summary>Stages bounded validated pages only; the caller must atomically commit its private stage after this complete transfer succeeds.</summary>
    internal async Task<PersonalSnapshotDownload> DownloadSnapshotAsync(PersonalAccess access,
        Func<PersonalSnapshotChunk, CancellationToken, Task> appendToPrivateStage, CancellationToken cancellationToken = default)
    {
        RequireAccess(access);
        ArgumentNullException.ThrowIfNull(appendToPrivateStage);
        long offset = 0;
        long? cursor = null;
        long transferBytes = 0;
        long decodedBytes = 0;
        HashSet<string> keys = new(StringComparer.Ordinal);
        while (true)
        {
            RequireAccess(access);
            string path = "v1/personal/snapshot/chunks?offset=" + Number(offset) + (cursor.HasValue ? "&cursor=" + Number(cursor.Value) : "");
            byte[] bytes = await transport.SendAsync(HttpMethod.Get, path, null, Headers(access), cancellationToken).ConfigureAwait(false);
            transferBytes = checked(transferBytes + bytes.Length);
            if (transferBytes > MaximumTransferBytes) { throw InvalidResponse(); }
            PersonalSnapshotChunk chunk = PersonalSyncWire.Deserialize<PersonalSnapshotChunk>(bytes);
            RequireAccess(access);
            if (chunk.Binding != access.Binding || chunk.Cursor < 0 || chunk.Cursor < access.Cursor || chunk.Offset != offset
                || (cursor.HasValue && chunk.Cursor != cursor.Value) || chunk.Entries.Count > PersonalSyncWire.MaximumPageEntries)
            { throw InvalidResponse(); }
            cursor ??= chunk.Cursor;
            foreach (PersonalSnapshotEntry entry in chunk.Entries)
            {
                PersonalSyncValidation.ValidateEntry(access.Binding, entry);
                if (!keys.Add(entry.EntryKey) || keys.Count > access.Limits.MaximumStagedEntries) { throw InvalidResponse(); }
                decodedBytes = checked(decodedBytes + EntryPayloadBytes(entry));
                if (decodedBytes > access.Limits.MaximumStagedBytes) { throw InvalidResponse(); }
            }
            long next = checked(offset + chunk.Entries.Count);
            if (chunk.NextOffset.HasValue && (chunk.Entries.Count == 0 || chunk.NextOffset.Value != next)) { throw InvalidResponse(); }
            cancellationToken.ThrowIfCancellationRequested();
            await appendToPrivateStage(chunk, cancellationToken).ConfigureAwait(false);
            RequireAccess(access);
            if (chunk.NextOffset is null) { return new(chunk.Cursor, keys.Count, decodedBytes); }
            offset = next;
        }
    }

    internal async Task<PersonalChanges> GetChangesAsync(PersonalAccess access, long afterCursor, long? throughCursor,
        CancellationToken cancellationToken = default)
    {
        RequireAccess(access);
        if (afterCursor < 0 || throughCursor < afterCursor) { throw new ArgumentOutOfRangeException(nameof(afterCursor)); }
        string path = "v1/personal/changes?afterCursor=" + Number(afterCursor) + (throughCursor.HasValue ? "&throughCursor=" + Number(throughCursor.Value) : "");
        PersonalChanges result = PersonalSyncWire.Deserialize<PersonalChanges>(await transport.SendAsync(HttpMethod.Get, path, null, Headers(access), cancellationToken).ConfigureAwait(false));
        RequireAccess(access);
        if (result.Binding != access.Binding || result.ThroughCursor < afterCursor || (throughCursor.HasValue && result.ThroughCursor != throughCursor)
            || result.Changes.Count > PersonalSyncWire.MaximumPageEntries) { throw InvalidResponse(); }
        long previous = afterCursor;
        foreach (PersonalChange change in result.Changes)
        {
            if (change.Cursor <= previous || change.Cursor > result.ThroughCursor) { throw InvalidResponse(); }
            PersonalSyncValidation.ValidateEntry(access.Binding, change.Entry);
            previous = change.Cursor;
        }
        if (result.NextAfterCursor.HasValue && (result.Changes.Count == 0 || result.NextAfterCursor != previous)) { throw InvalidResponse(); }
        return result;
    }

    internal async Task<PersonalReceipt?> GetReceiptAsync(PersonalAccess access, Guid deviceId, Guid operationId,
        CancellationToken cancellationToken = default)
    {
        RequireAccess(access);
        if (deviceId == Guid.Empty || operationId == Guid.Empty) { throw new ArgumentException("A receipt identity is required."); }
        try
        {
            PersonalReceipt receipt = PersonalSyncWire.Deserialize<PersonalReceipt>(await transport.SendAsync(HttpMethod.Get,
                "v1/personal/receipts/" + deviceId.ToString("D") + "/" + operationId.ToString("D"), null, Headers(access), cancellationToken).ConfigureAwait(false));
            RequireAccess(access);
            PersonalSyncValidation.ValidateReceipt(receipt);
            if (receipt.Binding != access.Binding || receipt.DeviceId != deviceId || receipt.OperationId != operationId) { throw InvalidResponse(); }
            return receipt;
        }
        catch (PersonalTransportException error) when (error.Reason == PersonalTransportFailure.NotFound) { return null; }
    }

    internal async Task<PersonalHistoryPage> GetHistoryAsync(PersonalAccess access, Guid itemId, string category,
        long? throughCursor = null, long? beforeCursor = null, CancellationToken cancellationToken = default)
    {
        RequireAccess(access);
        if (itemId == Guid.Empty || category is not ("accepted" or "legacy" or "recovery") || throughCursor < 0 || beforeCursor <= 0)
        { throw new ArgumentException("The personal history query is invalid."); }
        string path = "v1/personal/items/" + itemId.ToString("D") + "/history?category=" + category
            + (throughCursor.HasValue ? "&throughCursor=" + Number(throughCursor.Value) : "")
            + (beforeCursor.HasValue ? "&beforeCursor=" + Number(beforeCursor.Value) : "");
        PersonalHistoryPage result = PersonalSyncWire.Deserialize<PersonalHistoryPage>(await transport.SendAsync(HttpMethod.Get, path, null, Headers(access), cancellationToken).ConfigureAwait(false));
        RequireAccess(access);
        if (result.Binding != access.Binding || result.ThroughCursor < 0 || (throughCursor.HasValue && result.ThroughCursor != throughCursor)
            || result.Entries.Count > PersonalSyncWire.MaximumPageEntries || result.NextBeforeCursor <= 0
            || (beforeCursor.HasValue && result.NextBeforeCursor >= beforeCursor)) { throw InvalidResponse(); }
        if (result.NextBeforeCursor.HasValue && result.Entries.Count == 0) { throw InvalidResponse(); }
        HashSet<string> identities = new(StringComparer.Ordinal);
        foreach (PersonalHistoryEntry entry in result.Entries)
        {
            PersonalSyncValidation.ValidateHistory(access.Binding, entry);
            if (entry.Category != category || entry.Operation.ItemId != itemId || !identities.Add(entry.Category + ":" + entry.Operation.RevisionId))
            { throw InvalidResponse(); }
        }
        return result;
    }

    private void RequireAccess(PersonalAccess access)
    {
        if (access is null || !ReferenceEquals(access, verifiedAccess)) { throw new PersonalCompatibilityException(true); }
    }

    private static Dictionary<string, string> Headers(PersonalAccess access) => new(StringComparer.Ordinal)
    {
        ["X-StudyDesk-Server-Id"] = access.Binding.ServerId.ToString("D"),
        ["X-StudyDesk-Owner-Archive-Id"] = access.Binding.OwnerArchiveId.ToString("D"),
        ["X-StudyDesk-Personal-Generation"] = access.Binding.PersonalGeneration.ToString("D"),
    };

    private static long EntryPayloadBytes(PersonalSnapshotEntry entry)
    {
        long bytes = entry.Record is null ? 0 : Utf8.GetByteCount(entry.Record.SnapshotJson);
        if (entry.History is PersonalHistoryEntry history)
        {
            bytes += Utf8.GetByteCount(history.Operation.SnapshotJson);
            if (history.AcceptedRecord is not null) { bytes += Utf8.GetByteCount(history.AcceptedRecord.SnapshotJson); }
            if (history.RemoteRecord is not null) { bytes += Utf8.GetByteCount(history.RemoteRecord.SnapshotJson); }
        }
        return bytes;
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static InvalidDataException InvalidResponse() => new("The personal synchronization response does not match its verified request.");
    public void Dispose() { verifiedAccess = null; transport.Dispose(); }
}
