using StudyDesk.Backup;

namespace StudyDesk.Desktop.Backup;

/// <summary>Runs offline backup preparation and verification away from the native UI without activating extracted data.</summary>
internal static class BackupOperationService
{
    /// <summary>Prepares on a worker, then awaits the engine's real publication result and cancellation boundaries.</summary>
    internal static async Task<BackupResult> CreateAsync(string dataDirectory, string newArchive,
        BackupDraftCapture? drafts, CancellationToken cancellationToken = default)
    {
        BackupPlan plan = await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return BackupPlan.Create(dataDirectory, newArchive, drafts, cancellationToken);
        }, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return await plan.ApplyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Verifies the selected archive on a worker and checks cancellation before the first engine filesystem access.</summary>
    internal static Task<VerifiedBackupArchive> VerifyAsync(string archive, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return BackupArchive.Verify(archive, cancellationToken);
        }, cancellationToken);

    /// <summary>Prepares extraction on a worker, then awaits verified publication into a new inert directory only.</summary>
    internal static async Task<RecoveryExtractionResult> ExtractAsync(string archive, string newDirectory,
        CancellationToken cancellationToken = default)
    {
        RecoveryExtractionPlan plan = await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return RecoveryExtractionPlan.Create(archive, newDirectory, cancellationToken);
        }, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return await plan.ApplyAsync(cancellationToken).ConfigureAwait(false);
    }
}
