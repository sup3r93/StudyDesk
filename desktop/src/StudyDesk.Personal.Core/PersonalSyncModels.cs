using System.Collections.ObjectModel;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Personal.Core;

/// <summary>Pairs a deliberately configured HTTP origin with fresh authenticated personal owner access.</summary>
/// <param name="Origin">Canonical HTTP(S) origin verified by the native transport.</param>
/// <param name="Access">Fresh private owner authority without reusable credentials.</param>
public sealed record PersonalSyncAuthority(string Origin, PersonalAccess Access);

/// <summary>Identifies an active local binding epoch without making a device the owner archive identity.</summary>
/// <param name="Epoch">Local binding epoch.</param>
/// <param name="Origin">Exact configured origin.</param>
/// <param name="Binding">Server, owner archive and independent personal generation.</param>
/// <param name="DeviceId">Device whose credential owns frozen operations and receipts.</param>
public sealed record PersonalSyncSession(long Epoch, string Origin, PersonalBinding Binding, Guid DeviceId);

/// <summary>Retains the exact local baseline reviewed before explicit first upload; migration alone does not invalidate this baseline.</summary>
public sealed record PersonalBindingPreview
{
    internal PersonalBindingPreview(Guid planId, PersonalSyncAuthority authority, long epoch, string baselineSha256,
        int localItemCount, int localRevisionCount, int pendingIntentCount)
    {
        PlanId = planId; Authority = authority; Epoch = epoch; BaselineSha256 = baselineSha256;
        LocalItemCount = localItemCount; LocalRevisionCount = localRevisionCount; PendingIntentCount = pendingIntentCount;
    }
    /// <summary>Gets this explicit review's identity.</summary>
    public Guid PlanId { get; }
    /// <summary>Gets the origin and fresh owner access shown in review.</summary>
    public PersonalSyncAuthority Authority { get; }
    /// <summary>Gets the local epoch that must remain unchanged through confirmation.</summary>
    public long Epoch { get; }
    /// <summary>Gets the immutable logical-data baseline checked again before binding.</summary>
    public string BaselineSha256 { get; }
    /// <summary>Gets the number of local current records in the reviewed baseline.</summary>
    public int LocalItemCount { get; }
    /// <summary>Gets the number of preserved local recovery revisions.</summary>
    public int LocalRevisionCount { get; }
    /// <summary>Gets the number of local authored intents awaiting outcomes.</summary>
    public int PendingIntentCount { get; }
    /// <summary>Requires explicit consent before any existing local content can be uploaded.</summary>
    public bool RequiresUploadConsent => LocalItemCount > 0 || LocalRevisionCount > 0 || PendingIntentCount > 0;
}

/// <summary>Contains one coherent local personal view and honest synchronization state.</summary>
public sealed record PersonalSyncView
{
    internal PersonalSyncView(int databaseVersion, long bindingEpoch, PersonalSyncSession? session, long cursor,
        IReadOnlyList<PersonalTask> tasks, IReadOnlyList<PersonalCalendarEvent> events, IReadOnlyList<PersonalExam> exams,
        int pendingCount, int frozenCount, int issueCount, int pendingHistoryCount, string state)
    {
        DatabaseVersion = databaseVersion; BindingEpoch = bindingEpoch; Session = session; Cursor = cursor;
        Tasks = new ReadOnlyCollection<PersonalTask>(tasks.ToList());
        Events = new ReadOnlyCollection<PersonalCalendarEvent>(events.ToList());
        Exams = new ReadOnlyCollection<PersonalExam>(exams.ToList());
        PendingCount = pendingCount; FrozenCount = frozenCount; IssueCount = issueCount;
        PendingHistoryCount = pendingHistoryCount; State = state;
    }
    /// <summary>Gets the actual database layout, independent from snapshot format one.</summary>
    public int DatabaseVersion { get; }
    /// <summary>Gets the current local authority epoch, zero before association.</summary>
    public long BindingEpoch { get; }
    /// <summary>Gets the active association, or null for local-only or suspended data.</summary>
    public PersonalSyncSession? Session { get; }
    /// <summary>Gets the cursor of the last fully applied snapshot.</summary>
    public long Cursor { get; }
    /// <summary>Gets immutable current tasks from this same read snapshot, including reversible trash.</summary>
    public IReadOnlyList<PersonalTask> Tasks { get; }
    /// <summary>Gets immutable current calendar records from this read snapshot.</summary>
    public IReadOnlyList<PersonalCalendarEvent> Events { get; }
    /// <summary>Gets immutable current exam records from this read snapshot.</summary>
    public IReadOnlyList<PersonalExam> Exams { get; }
    /// <summary>Gets unresolved local intents, including newer work after an older acknowledgement.</summary>
    public int PendingCount { get; }
    /// <summary>Gets immutable frozen operations still awaiting a durable receipt.</summary>
    public int FrozenCount { get; }
    /// <summary>Gets unresolved record conflicts or rejected operations.</summary>
    public int IssueCount { get; }
    /// <summary>Gets provenance-only history still awaiting upload.</summary>
    public int PendingHistoryCount { get; }
    /// <summary>Gets local, pending, synchronized, conflict or suspended; an HTTP response alone is never success.</summary>
    public string State { get; }
}

/// <summary>Retains a rejected original operation and the authorized remote state without overwriting either branch.</summary>
/// <param name="IssueId">Stable local issue identity.</param>
/// <param name="ItemId">Personal record identity.</param>
/// <param name="OperationId">Rejected immutable operation.</param>
/// <param name="Kind">Immutable personal record kind.</param>
/// <param name="Outcome">Original rejected outcome.</param>
/// <param name="LocalOperation">Exact retained local proposal.</param>
/// <param name="RemoteRecord">Original authorized remote snapshot at rejection.</param>
/// <param name="DecisionPending">Whether an explicit decision is awaiting a receipt.</param>
public sealed record PersonalSyncIssue(Guid IssueId, Guid ItemId, Guid OperationId, PersonalItemKind Kind, string Outcome,
    PersonalOperation LocalOperation, PersonalRecord? RemoteRecord, bool DecisionPending);

/// <summary>Captures both displayed branches and the exact remote revision required by an explicit whole-head decision.</summary>
public sealed record PersonalResolutionPreview
{
    internal PersonalResolutionPreview(PersonalSyncSession session, PersonalSyncIssue issue, PersonalRecord remote,
        long localVersion, string localRevisionId)
    { Session = session; Issue = issue; RemoteRecord = remote; LocalVersion = localVersion; LocalRevisionId = localRevisionId; }
    /// <summary>Gets the exact binding and epoch displayed.</summary>
    public PersonalSyncSession Session { get; }
    /// <summary>Gets the immutable recovery proposal and original issue.</summary>
    public PersonalSyncIssue Issue { get; }
    /// <summary>Gets the fresh remote head displayed, including its exact revision ID.</summary>
    public PersonalRecord RemoteRecord { get; }
    /// <summary>Gets the local head CAS value displayed.</summary>
    public long LocalVersion { get; }
    /// <summary>Gets the local head event identity displayed.</summary>
    public string LocalRevisionId { get; }
}
