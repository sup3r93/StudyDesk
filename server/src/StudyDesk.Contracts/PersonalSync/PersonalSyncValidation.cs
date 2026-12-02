using StudyDesk.Personal.Core;

namespace StudyDesk.Contracts.PersonalSync;

/// <summary>Validates untrusted response facts without performing I/O or treating an entire snapshot as committed.</summary>
public static class PersonalSyncValidation
{
    /// <summary>Checks one accepted head and its canonical state proof.</summary>
    public static void ValidateRecord(PersonalRecord record)
    {
        Require(record is not null && record.ItemId != Guid.Empty && record.ServerVersion > 0
            && PersonalSyncWire.IsSha256(record.RevisionId) && record.OriginDeviceId != Guid.Empty && record.OriginReplicaId != Guid.Empty
            && IsUtc(record.RecordedAtUtc));
        IPersonalItem item = PersonalSnapshotCodec.Decode(record.Kind, record.SnapshotJson);
        Require(item.Id == record.ItemId && record.StateSha256 == PersonalSnapshotCodec.StateSha256(record.Kind, record.SnapshotJson));
    }

    /// <summary>Checks an immutable history entry and its full archive/device-bound operation digest.</summary>
    public static void ValidateHistory(PersonalBinding binding, PersonalHistoryEntry entry)
    {
        Require(entry is not null && entry.Operation is not null && entry.DeviceId != Guid.Empty && entry.OperationId != Guid.Empty
            && entry.Category is "accepted" or "legacy" or "recovery" && IsUtc(entry.RecordedAtUtc));
        PersonalOperation operation = entry.Operation;
        Require(entry.OperationId == operation.OperationId && entry.OperationDigest == operation.OperationDigest
            && operation.OperationDigest == PersonalSyncWire.OperationSha256(binding, entry.DeviceId, operation)
            && PersonalSyncWire.IsSha256(operation.RevisionId) && operation.ReplicaId != Guid.Empty);
        Require(PersonalSnapshotCodec.Decode(operation.Kind, operation.SnapshotJson).Id == operation.ItemId);
        if (entry.AcceptedRecord is { } accepted)
        {
            ValidateRecord(accepted);
            Require(entry.Category == "accepted" && accepted.ItemId == operation.ItemId && accepted.Kind == operation.Kind
                && accepted.RevisionId == operation.RevisionId && accepted.SnapshotJson == operation.SnapshotJson
                && accepted.OriginDeviceId == entry.DeviceId && accepted.OriginReplicaId == operation.ReplicaId);
        }
        else { Require(entry.Category != "accepted"); }
        if (entry.RemoteRecord is { } remote) { ValidateRecord(remote); Require(remote.ItemId == operation.ItemId); }
        if (operation.Transition is { } transition)
        { Require(operation.Kind == PersonalItemKind.Task && PersonalSyncWire.IsSha256(transition.TransitionId) && Enum.IsDefined(transition.Kind) && IsUtc(transition.OccurredAtUtc)); }
        if (entry.Category == "legacy") { Require(operation.Command == "importLegacyRevision" && operation.Legacy is not null); }
        if (operation.Command == "resolveRecord") { Require(operation.Transition is null && operation.Resolution is not null); }
    }

    /// <summary>Checks the tagged snapshot union and its stable entry key.</summary>
    public static void ValidateEntry(PersonalBinding binding, PersonalSnapshotEntry entry)
    {
        Require(entry is not null && (entry.Record is null) != (entry.History is null));
        if (entry.Record is { } record) { ValidateRecord(record); Require(entry.EntryKey == "head:" + record.ItemId.ToString("D")); }
        else { ValidateHistory(binding, entry.History!); Require(entry.EntryKey == entry.History!.Category + ":" + entry.History.Operation.RevisionId); }
    }

    /// <summary>Checks one receipt's shape; callers additionally correlate it with the submitted immutable operation.</summary>
    public static void ValidateReceipt(PersonalReceipt receipt)
    {
        Require(receipt is not null && receipt.Binding is { ServerId: var server, OwnerArchiveId: var archive, PersonalGeneration: var generation }
            && server != Guid.Empty && archive != Guid.Empty && generation != Guid.Empty && receipt.DeviceId != Guid.Empty && receipt.OperationId != Guid.Empty
            && PersonalSyncWire.IsSha256(receipt.OperationDigest) && receipt.Outcome is "accepted" or "already_present" or "conflict" or "invalid" or "blocked"
            && receipt.Code is { Length: > 0 and <= 64 } && receipt.ResultServerVersion is null or > 0 && receipt.CommitCursor is null or > 0);
        if (receipt.Record is { } record) { ValidateRecord(record); Require(receipt.ResultServerVersion == record.ServerVersion); }
        if (receipt.Outcome == "already_present")
        {
            Require(receipt.CommitCursor is null);
            if (receipt.Code == "legacy_already_present") { Require(receipt.Record is null && receipt.ResultServerVersion is null); }
            else { Require(receipt.Code == "ok" && receipt.Record is not null); }
        }
        if (receipt.Outcome == "accepted") { Require(receipt.CommitCursor is > 0); }
        if (receipt.Outcome == "invalid") { Require(receipt.Record is null && receipt.CommitCursor is null); }
    }

    private static bool IsUtc(DateTimeOffset value) => value != default && value.Offset == TimeSpan.Zero;
    private static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition)
    { if (!condition) { throw new InvalidDataException("The personal sync response has invalid or inconsistent facts."); } }
}
