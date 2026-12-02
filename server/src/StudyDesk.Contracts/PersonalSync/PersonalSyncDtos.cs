using StudyDesk.Personal.Core;

namespace StudyDesk.Contracts.PersonalSync;

/// <summary>Identifies the owner archive independently from the authenticated device and note workspace generation.</summary>
public sealed record PersonalBinding(Guid ServerId, Guid OwnerArchiveId, Guid PersonalGeneration);
/// <summary>Names exactly one acknowledged base, never an automatically selected latest shadow.</summary>
public sealed record PersonalOperationBase(long? ExpectedServerVersion, Guid? PredecessorOperationId);
/// <summary>Preserves a single immutable business event supplied by its originating editor.</summary>
public sealed record PersonalTransition(string TransitionId, TaskTransitionKind Kind, DateTimeOffset OccurredAtUtc);
/// <summary>Preserves original legacy provenance without asserting that it is accepted business history.</summary>
public sealed record PersonalLegacyOrigin(long SourceLocalVersion, DateTimeOffset RecordedAtUtc, string SourceSnapshotSha256);
/// <summary>Records an explicit decision against the exact remote revision shown, with no generated business transition.</summary>
public sealed record PersonalResolution(Guid DecisionId, string ExpectedRemoteRevisionId, Guid SourceDeviceId,
    Guid SourceOperationId, string SourceRevisionId, string SourceSnapshotSha256, string Choice);
/// <summary>Contains one immutable device-bound intent; commands are seedRecord, writeRecord, importLegacyRevision and resolveRecord.</summary>
public sealed record PersonalOperation(Guid OperationId, Guid ReplicaId, string Command, PersonalItemKind Kind,
    Guid ItemId, string RevisionId, PersonalOperationBase? Base, string SnapshotJson, PersonalTransition? Transition,
    string? WriteMode, PersonalLegacyOrigin? Legacy, PersonalResolution? Resolution, string OperationDigest);
/// <summary>Contains the accepted head without conflating its server version with the snapshot's local CAS version.</summary>
public sealed record PersonalRecord(Guid ItemId, PersonalItemKind Kind, long ServerVersion, string RevisionId,
    string SnapshotJson, string StateSha256, DateTimeOffset RecordedAtUtc, Guid OriginDeviceId, Guid OriginReplicaId);
/// <summary>Contains one immutable archived event, including rejected recovery and provenance-only legacy branches.</summary>
public sealed record PersonalHistoryEntry(string Category, Guid DeviceId, Guid OperationId, string OperationDigest,
    PersonalOperation Operation, PersonalRecord? AcceptedRecord, PersonalRecord? RemoteRecord, DateTimeOffset RecordedAtUtc);
/// <summary>Contains exactly one current head or immutable history entry; EntryKey is stable within an archive.</summary>
public sealed record PersonalSnapshotEntry(string EntryKey, PersonalRecord? Record, PersonalHistoryEntry? History);
/// <summary>Returns the original immutable result on every retry; accepted and already_present are positive outcomes.</summary>
public sealed record PersonalReceipt(PersonalBinding Binding, Guid DeviceId, Guid OperationId, string OperationDigest,
    string Outcome, string Code, long? ResultServerVersion, PersonalRecord? Record, long? CommitCursor);
/// <summary>Advertises the negotiated owner-only personal protocol limits.</summary>
public sealed record PersonalLimits(int MaximumOperations, int MaximumRequestBytes, int MaximumSnapshotBytes,
    int MaximumPageEntries, int MaximumResponseBytes, int MaximumStagedEntries, long MaximumStagedBytes);
/// <summary>Attests fresh owner access; generic workspace access is not a substitute for this response.</summary>
public sealed record PersonalAccess(PersonalBinding Binding, Guid AuthenticatedDeviceId, string Permission,
    string Capability, long Cursor, PersonalLimits Limits);
/// <summary>Contains a bounded batch, copied so caller-owned lists cannot change a frozen request.</summary>
public sealed record PersonalPushRequest
{
    /// <summary>Creates a batch bound to one exact archive and authenticated device.</summary>
    public PersonalPushRequest(PersonalBinding binding, Guid expectedDeviceId, IReadOnlyList<PersonalOperation> operations)
    { Binding = binding; ExpectedDeviceId = expectedDeviceId; Operations = Array.AsReadOnly(operations.ToArray()); }
    /// <summary>Gets the expected owner archive binding.</summary>
    public PersonalBinding Binding { get; }
    /// <summary>Gets the credential identity which froze these operations.</summary>
    public Guid ExpectedDeviceId { get; }
    /// <summary>Gets the immutable ordered intents.</summary>
    public IReadOnlyList<PersonalOperation> Operations { get; }
}
/// <summary>Contains bounded receipts; Cursor is not proof of a downloaded snapshot.</summary>
public sealed record PersonalPushResponse
{
    /// <summary>Creates an immutable response.</summary>
    public PersonalPushResponse(PersonalBinding binding, Guid authenticatedDeviceId, long cursor, IReadOnlyList<PersonalReceipt> receipts)
    { Binding = binding; AuthenticatedDeviceId = authenticatedDeviceId; Cursor = cursor; Receipts = Array.AsReadOnly(receipts.ToArray()); }
    /// <summary>Gets the exact archive identity.</summary>
    public PersonalBinding Binding { get; }
    /// <summary>Gets the fresh authenticated device identity.</summary>
    public Guid AuthenticatedDeviceId { get; }
    /// <summary>Gets the archive cursor after processing.</summary>
    public long Cursor { get; }
    /// <summary>Gets original immutable operation receipts.</summary>
    public IReadOnlyList<PersonalReceipt> Receipts { get; }
}
/// <summary>Contains one replaceable snapshot page from a single unchanged cursor.</summary>
public sealed record PersonalSnapshotChunk
{
    /// <summary>Creates an immutable snapshot page.</summary>
    public PersonalSnapshotChunk(PersonalBinding binding, long cursor, long offset, long? nextOffset, IReadOnlyList<PersonalSnapshotEntry> entries)
    { Binding = binding; Cursor = cursor; Offset = offset; NextOffset = nextOffset; Entries = Array.AsReadOnly(entries.ToArray()); }
    /// <summary>Gets the exact archive binding.</summary>
    public PersonalBinding Binding { get; }
    /// <summary>Gets the coherent cursor shared by every chunk.</summary>
    public long Cursor { get; }
    /// <summary>Gets the consumed-entry offset.</summary>
    public long Offset { get; }
    /// <summary>Gets the next offset, or null only on the terminal page.</summary>
    public long? NextOffset { get; }
    /// <summary>Gets the immutable bounded entries.</summary>
    public IReadOnlyList<PersonalSnapshotEntry> Entries { get; }
}
/// <summary>Contains one atomic archive change; an accepted revision keeps its optional transition in the same group.</summary>
public sealed record PersonalChange(long Cursor, PersonalSnapshotEntry Entry);
/// <summary>Contains a bounded immutable high-water change page.</summary>
public sealed record PersonalChanges
{
    /// <summary>Creates an immutable change page.</summary>
    public PersonalChanges(PersonalBinding binding, long throughCursor, long? nextAfterCursor, IReadOnlyList<PersonalChange> changes)
    { Binding = binding; ThroughCursor = throughCursor; NextAfterCursor = nextAfterCursor; Changes = Array.AsReadOnly(changes.ToArray()); }
    /// <summary>Gets the owner archive binding.</summary>
    public PersonalBinding Binding { get; }
    /// <summary>Gets the fixed high-water cursor for the complete download.</summary>
    public long ThroughCursor { get; }
    /// <summary>Gets the last consumed cursor for continuation, or null at completion.</summary>
    public long? NextAfterCursor { get; }
    /// <summary>Gets immutable atomic change groups.</summary>
    public IReadOnlyList<PersonalChange> Changes { get; }
}
/// <summary>Contains one bounded item history page, never the unbounded transitions of a task head.</summary>
public sealed record PersonalHistoryPage
{
    /// <summary>Creates an immutable history page.</summary>
    public PersonalHistoryPage(PersonalBinding binding, long throughCursor, long? nextBeforeCursor, IReadOnlyList<PersonalHistoryEntry> entries)
    { Binding = binding; ThroughCursor = throughCursor; NextBeforeCursor = nextBeforeCursor; Entries = Array.AsReadOnly(entries.ToArray()); }
    /// <summary>Gets the owner archive binding.</summary>
    public PersonalBinding Binding { get; }
    /// <summary>Gets the fixed high-water cursor.</summary>
    public long ThroughCursor { get; }
    /// <summary>Gets the exclusive next history cursor.</summary>
    public long? NextBeforeCursor { get; }
    /// <summary>Gets immutable accepted, legacy or recovery entries.</summary>
    public IReadOnlyList<PersonalHistoryEntry> Entries { get; }
}
