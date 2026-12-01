using System.Collections.ObjectModel;
using System.Data;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Personal.Core;

/// <summary>Contains an original local or downloaded event without promoting provenance or recovery into accepted business history.</summary>
public sealed record PersonalRecoveryRevision(string RevisionId, Guid ItemId, PersonalItemKind Kind, long SourceVersion,
    DateTimeOffset RecordedAtUtc, Guid? OriginReplicaId, Guid? OriginDeviceId, Guid? OperationId, string State,
    string SnapshotJson, PersonalTransition? Transition);
/// <summary>Contains a bounded immutable page ordered by original immutable event identity.</summary>
public sealed record PersonalRecoveryPage
{
    internal PersonalRecoveryPage(IReadOnlyList<PersonalRecoveryRevision> items, string? nextBeforeRevisionId)
    { Items = new ReadOnlyCollection<PersonalRecoveryRevision>(items.ToList()); NextBeforeRevisionId = nextBeforeRevisionId; }
    /// <summary>Gets retained original snapshots with their provenance.</summary>
    public IReadOnlyList<PersonalRecoveryRevision> Items { get; }
    /// <summary>Gets an exclusive keyset cursor, or null at the end.</summary>
    public string? NextBeforeRevisionId { get; }
}

public sealed partial class PersonalStudyStore
{
    /// <summary>Reads retained pending, legacy and recovery events without changing their status or generating any operation.</summary>
    public Task<PersonalRecoveryPage> GetRecoveryRevisionsAsync(string? beforeRevisionId = null, int limit = 50, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 100);
        if (beforeRevisionId is not null && !PersonalSyncWire.IsSha256(beforeRevisionId)) { throw new ArgumentException("A canonical event cursor is required.", nameof(beforeRevisionId)); }
        return SyncAccessAsync(false, async context =>
        {
            IReadOnlyList<string> keys = await SyncKeysAsync(context, "personal_revision_events e JOIN personal_event_states s ON s.revision_id=e.revision_id", "e.revision_id",
                "WHERE s.state IN('pending','legacy','recovery') AND ($before IS NULL OR e.revision_id<$before) ORDER BY e.revision_id DESC LIMIT $limit", 64,
                cancellationToken, ("$before", beforeRevisionId), ("$limit", limit + 1)).ConfigureAwait(false);
            List<PersonalRecoveryRevision> items = [];
            foreach (string key in keys.Take(limit))
            {
                string raw = await EventRawAsync(context, key, cancellationToken).ConfigureAwait(false);
                long kindValue = await SyncNumberAsync(context, "SELECT kind FROM personal_revision_events WHERE revision_id=$revision;", cancellationToken, ("$revision", key)).ConfigureAwait(false);
                if (kindValue is < 1 or > 3) { throw SyncInvalid("A personal recovery kind is invalid."); }
                PersonalItemKind kind = (PersonalItemKind)kindValue;
                IPersonalItem item = PersonalSnapshotCodec.Decode(kind, raw);
                string? replica = await SyncTextAsync(context, "personal_revision_events", "source_replica_id", "revision_id=$revision", 36, cancellationToken, ("$revision", key)).ConfigureAwait(false);
                string? device = await SyncTextAsync(context, "personal_revision_events", "source_device_id", "revision_id=$revision", 36, cancellationToken, ("$revision", key)).ConfigureAwait(false);
                string? operation = await SyncTextAsync(context, "personal_event_states", "operation_id", "revision_id=$revision", 36, cancellationToken, ("$revision", key)).ConfigureAwait(false);
                string state = await SyncTextAsync(context, "personal_event_states", "state", "revision_id=$revision", 16, cancellationToken, ("$revision", key)).ConfigureAwait(false) ?? throw SyncInvalid("The personal recovery state is unavailable.");
                items.Add(new(key, item.Id, kind, item.Version, item.UpdatedAtUtc, replica is null ? null : ParseGuid(replica), device is null ? null : ParseGuid(device),
                    operation is null ? null : ParseGuid(operation), state, raw, await EventTransitionAsync(context, key, cancellationToken).ConfigureAwait(false)));
            }
            return new PersonalRecoveryPage(items, keys.Count > limit ? keys[limit - 1] : null);
        }, cancellationToken);
    }

    /// <summary>Reads immutable original rejected proposals; remote records here remain the original receipt snapshots.</summary>
    public Task<IReadOnlyList<PersonalSyncIssue>> GetSyncIssuesAsync(CancellationToken cancellationToken = default) =>
        SyncAccessAsync<IReadOnlyList<PersonalSyncIssue>>(false, async context =>
        {
            BindingState state = await ReadBindingStateAsync(context, cancellationToken).ConfigureAwait(false);
            if (state.Session is null) { return Array.AsReadOnly(Array.Empty<PersonalSyncIssue>()); }
            IReadOnlyList<string> keys = await SyncKeysAsync(context, "personal_sync_issues", "issue_id", "WHERE resolved_at IS NULL ORDER BY issue_id", 36, cancellationToken).ConfigureAwait(false);
            List<PersonalSyncIssue> issues = [];
            foreach (string key in keys) { issues.Add(await ReadIssueAsync(context, state.Session, ParseGuid(key), cancellationToken).ConfigureAwait(false)); }
            return new ReadOnlyCollection<PersonalSyncIssue>(issues);
        }, cancellationToken);

    private static async Task<PersonalSyncIssue> ReadIssueAsync(SyncContext context, PersonalSyncSession session, Guid issueId, CancellationToken cancellationToken)
    {
        (string Name, object? Value)[] args = [("$issue", issueId.ToString("D"))];
        string operationId = await SyncTextAsync(context, "personal_sync_issues", "operation_id", "issue_id=$issue AND resolved_at IS NULL", 36, cancellationToken, args).ConfigureAwait(false) ?? throw SyncInvalid("The unresolved personal issue is unavailable.");
        PersonalOperation operation = await ReadOperationAsync(context, ParseGuid(operationId), session, cancellationToken).ConfigureAwait(false);
        string outcome = await SyncTextAsync(context, "personal_sync_issues", "outcome", "issue_id=$issue", 16, cancellationToken, args).ConfigureAwait(false) ?? throw SyncInvalid("The personal issue outcome is unavailable.");
        string? remote = await SyncTextAsync(context, "personal_sync_issues", "original_remote_json", "issue_id=$issue", PersonalSyncWire.MaximumOperationBytes, cancellationToken, args).ConfigureAwait(false);
        string? decision = await SyncTextAsync(context, "personal_sync_issues", "resolved_by_decision_id", "issue_id=$issue", 36, cancellationToken, args).ConfigureAwait(false);
        PersonalRecord? record = remote is null ? null : ReadWire<PersonalRecord>(remote);
        if (record is not null) { PersonalSyncValidation.ValidateRecord(record); }
        if (outcome is not ("conflict" or "invalid" or "blocked")) { throw SyncInvalid("The personal issue outcome is invalid."); }
        return new(issueId, operation.ItemId, operation.OperationId, operation.Kind, outcome, operation, record, decision is not null);
    }

    /// <summary>Reads the latest authorized shadow separately from the immutable remote snapshot originally returned at rejection.</summary>
    public Task<PersonalRecord?> GetResolutionRemoteRecordAsync(PersonalSyncSession session, Guid issueId, CancellationToken cancellationToken = default) =>
        SyncAccessAsync(false, async context =>
        {
            _ = await RequireSessionAsync(context, session, null, cancellationToken).ConfigureAwait(false);
            PersonalSyncIssue issue = await ReadIssueAsync(context, session, issueId, cancellationToken).ConfigureAwait(false);
            return await ReadShadowAsync(context, issue.ItemId, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    /// <summary>Freezes the exact rejected proposal, displayed remote head and current local CAS before an explicit decision.</summary>
    public Task<PersonalResolutionPreview> GetResolutionPreviewAsync(PersonalSyncSession session, PersonalAccess access, Guid issueId, PersonalRecord remoteShown, CancellationToken cancellationToken = default) =>
        SyncAccessAsync(false, async context =>
        {
            _ = await RequireSessionAsync(context, session, access, cancellationToken).ConfigureAwait(false);
            PersonalSyncIssue issue = await ReadIssueAsync(context, session, issueId, cancellationToken).ConfigureAwait(false);
            PersonalRecord? latest = await ReadShadowAsync(context, issue.ItemId, cancellationToken).ConfigureAwait(false);
            if (issue.DecisionPending || latest != remoteShown || remoteShown.ItemId != issue.ItemId || remoteShown.Kind != issue.Kind)
            { throw new DBConcurrencyException("The displayed personal conflict changed before review."); }
            PersonalItemRead item = await MeasureItemAsync(context.Connection, context.Transaction, issue.ItemId, context.Encoding, SyncTables, cancellationToken).ConfigureAwait(false) ?? throw SyncInvalid("The local personal head is unavailable.");
            string revision = await SyncTextAsync(context, "personal_v2_items", "revision_id", "id=$id", 64, cancellationToken, ("$id", issue.ItemId.ToString("D"))).ConfigureAwait(false) ?? throw SyncInvalid("The local personal head event is unavailable.");
            return new PersonalResolutionPreview(session, issue, remoteShown, item.Version, revision);
        }, cancellationToken);

    /// <summary>Queues a new transition-free decision for exactly one reviewed rejected branch, retaining all successors and their actions.</summary>
    public Task<Guid> ResolveIssueAsync(PersonalSyncSession session, PersonalAccess access, PersonalResolutionPreview preview, string choice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (choice is not ("local" or "server")) { throw new ArgumentException("An explicit local or server choice is required.", nameof(choice)); }
        return SyncAccessAsync(true, async context =>
        {
            BindingState state = await RequireSessionAsync(context, session, access, cancellationToken).ConfigureAwait(false);
            PersonalSyncIssue issue = await ReadIssueAsync(context, session, preview.Issue.IssueId, cancellationToken).ConfigureAwait(false);
            PersonalItemRead? current = await MeasureItemAsync(context.Connection, context.Transaction, issue.ItemId, context.Encoding, SyncTables, cancellationToken).ConfigureAwait(false);
            string? currentRevision = await SyncTextAsync(context, "personal_v2_items", "revision_id", "id=$id", 64, cancellationToken, ("$id", issue.ItemId.ToString("D"))).ConfigureAwait(false);
            PersonalRecord? remote = await ReadShadowAsync(context, issue.ItemId, cancellationToken).ConfigureAwait(false);
            if (preview.Session != session || issue.DecisionPending || WireText(issue.LocalOperation) != WireText(preview.Issue.LocalOperation)
                || remote != preview.RemoteRecord || current?.Version != preview.LocalVersion || currentRevision != preview.LocalRevisionId)
            { throw new DBConcurrencyException("The reviewed personal branches changed; no decision was queued."); }
            string chosen = choice == "local" ? issue.LocalOperation.SnapshotJson : preview.RemoteRecord.SnapshotJson;
            IPersonalItem source = PersonalSnapshotCodec.Decode(issue.Kind, chosen);
            long version = await NextLocalVersionAsync(context.Connection, context.Transaction, issue.ItemId, current!.Version, cancellationToken).ConfigureAwait(false);
            IPersonalItem projected = WithLocalVersion(source, version);
            string raw = PersonalSnapshotCodec.Encode(projected);
            Guid nonce = Guid.NewGuid(), decision = Guid.NewGuid(), intent = Guid.NewGuid();
            string revision = PersonalEventIdentity.NativeRevision(nonce, state.ReplicaId, issue.ItemId, issue.Kind, version, source.UpdatedAtUtc, raw);
            await AddEventAsync(context, revision, issue.Kind, raw, "local", state.ReplicaId, session.DeviceId, nonce, cancellationToken).ConfigureAwait(false);
            await SyncExecuteAsync(context, """
                UPDATE personal_v2_items SET version=$version,payload=$raw,is_trashed=$trash,updated_at=$at,revision_id=$revision WHERE id=$id;
                INSERT INTO personal_sync_intents(intent_id,item_id,kind,revision_id,command,authored_epoch,base_server_version,expected_remote_revision_id,chosen_revision_id,decision_id,created_at)
                VALUES($intent,$id,$kind,$revision,'resolveRecord',$epoch,$base,$remote,$chosen,$decision,$at);
                UPDATE personal_sync_issues SET resolved_by_decision_id=$decision WHERE issue_id=$issue;
                """, cancellationToken, ("$version", version), ("$raw", raw), ("$trash", projected.IsTrashed ? 1 : 0), ("$at", UtcText(projected.UpdatedAtUtc)),
                ("$revision", revision), ("$id", issue.ItemId.ToString("D")), ("$intent", intent.ToString("D")), ("$kind", (int)issue.Kind), ("$epoch", session.Epoch),
                ("$base", preview.RemoteRecord.ServerVersion), ("$remote", preview.RemoteRecord.RevisionId),
                ("$chosen", choice == "local" ? issue.LocalOperation.RevisionId : preview.RemoteRecord.RevisionId), ("$decision", decision.ToString("D")), ("$issue", issue.IssueId.ToString("D"))).ConfigureAwait(false);
            await AddProjectedRevisionAsync(context, issue.Kind, projected, revision, cancellationToken).ConfigureAwait(false);
            return decision;
        }, cancellationToken);
    }
}
