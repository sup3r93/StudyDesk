using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Synchronization;

/// <summary>Transfers personal work through short store operations and HTTP, never a note save or a gate spanning the network.</summary>
internal sealed class PersonalSyncService(PersonalStudyStore store)
{
    private const int MaximumBatchesPerCycle = 1250;

    internal async Task<PersonalSyncView> SynchronizeAsync(PersonalDataServerClient client, PersonalSyncSession session,
        CancellationToken cancellationToken)
    {
        PersonalAccess access = await client.VerifyPersonalAccessAsync(cancellationToken).ConfigureAwait(false);
        RequireSession(session, client.Origin, access);
        for (int batch = 0; batch < MaximumBatchesPerCycle; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PersonalPushRequest request = await store.FreezePendingAsync(session, access, PersonalSyncWire.MaximumOperations, cancellationToken).ConfigureAwait(false);
            if (request.Operations.Count == 0) { break; }
            PersonalPushResponse response = await client.PushAsync(access, request, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await store.ApplyReceiptsAsync(session, access, request, response, cancellationToken).ConfigureAwait(false);
        }
        access = await client.VerifyPersonalAccessAsync(cancellationToken).ConfigureAwait(false);
        RequireSession(session, client.Origin, access);
        await DownloadIntoPrivateStageAsync(client, session, access, cancellationToken).ConfigureAwait(false);
        return await store.GetSyncViewAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Refreshes authorized shadows for an explicit comparison without freezing or uploading pending local edits.</summary>
    internal async Task<PersonalAccess> RefreshForReviewAsync(PersonalDataServerClient client, PersonalSyncSession session,
        CancellationToken cancellationToken)
    {
        PersonalAccess access = await client.VerifyPersonalAccessAsync(cancellationToken).ConfigureAwait(false);
        RequireSession(session, client.Origin, access);
        await DownloadIntoPrivateStageAsync(client, session, access, cancellationToken).ConfigureAwait(false);
        return access;
    }

    private async Task DownloadIntoPrivateStageAsync(PersonalDataServerClient client, PersonalSyncSession session,
        PersonalAccess access, CancellationToken cancellationToken)
    {
        RequireSession(session, client.Origin, access);
        Guid stageId = await store.BeginSnapshotStageAsync(session, access, cancellationToken).ConfigureAwait(false);
        bool committed = false;
        try
        {
            await client.DownloadSnapshotAsync(access,
                (chunk, token) => store.AppendSnapshotChunkAsync(session, access, stageId, chunk, token), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await store.CommitSnapshotStageAsync(session, access, stageId, cancellationToken).ConfigureAwait(false);
            committed = true;
        }
        finally
        {
            // Cleanup is awaited even after cancellation; an incomplete private stage never becomes a live snapshot.
            if (!committed) { await store.AbortSnapshotStageAsync(session, stageId, CancellationToken.None).ConfigureAwait(false); }
        }
    }

    internal static void RequireSession(PersonalSyncSession session, Uri origin, PersonalAccess access)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(access);
        if (session.Epoch <= 0 || !PersonalOriginPolicy.Matches(session.Origin, origin) || session.Binding != access.Binding || session.DeviceId != access.AuthenticatedDeviceId)
        { throw new PersonalCompatibilityException(true); }
    }
}
