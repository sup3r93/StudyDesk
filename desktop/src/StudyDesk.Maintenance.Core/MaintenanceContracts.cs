namespace StudyDesk.Maintenance;

/// <summary>Describes one previewed program file without reading workspace data.</summary>
/// <param name="RelativePath">Canonical path beneath the installation root.</param>
/// <param name="Length">Expected byte length.</param>
/// <param name="Sha256">Expected SHA-256 digest.</param>
public sealed record MaintenanceFile(string RelativePath, long Length, string Sha256);

/// <summary>Reports an update's actual commit state, including post-commit bookkeeping failures.</summary>
/// <param name="Committed">Whether the active manifest was switched to the new version.</param>
/// <param name="RecoveryRequired">Whether safe journal recovery is still required.</param>
/// <param name="PreviousVersion">Retained previous binary version.</param>
/// <param name="ActiveVersion">Version selected after the operation.</param>
/// <param name="FilesWritten">Number of staged app files.</param>
/// <param name="BytesWritten">Number of staged app bytes.</param>
public sealed record UpdateResult(bool Committed, bool RecoveryRequired, string PreviousVersion,
    string ActiveVersion, int FilesWritten, long BytesWritten);

/// <summary>Reports partial removal honestly while preserving the uninstaller, unknown files and private data.</summary>
/// <param name="DeletedFiles">Number of verified program files removed.</param>
/// <param name="RemainingFiles">Protected, changed, unknown or otherwise retained relative paths.</param>
/// <param name="RecoveryRequired">Whether an interrupted removal journal remains.</param>
/// <param name="CancellationRequested">Whether cancellation stopped further file removals.</param>
public sealed record UninstallResult(int DeletedFiles, IReadOnlyList<string> RemainingFiles,
    bool RecoveryRequired, bool CancellationRequested);

/// <summary>Identifies the conservative result of examining an interrupted program-file operation.</summary>
public enum RecoveryOutcome
{
    /// <summary>No pending operation required recovery.</summary>
    None,
    /// <summary>An update had not committed, and the original version remains selected.</summary>
    UpdateRolledBackBeforeCommit,
    /// <summary>The new manifest was already active, and post-commit bookkeeping was completed.</summary>
    UpdateCompletedAfterCommit,
    /// <summary>Removal was interrupted and requires an explicit reviewed continuation.</summary>
    UninstallPending,
    /// <summary>Unexpected state prevents automatic recovery.</summary>
    ManualInterventionRequired,
}

/// <summary>Reports recovery without treating binary rollback as a workspace-data rollback.</summary>
/// <param name="Outcome">Observed recovery outcome.</param>
/// <param name="HasPendingWork">Whether further maintenance is required.</param>
/// <param name="ActiveVersion">Selected binary version, when safely known.</param>
public sealed record RecoveryResult(RecoveryOutcome Outcome, bool HasPendingWork, string? ActiveVersion);

/// <summary>Provides a stable error code for localized maintenance frontends without exposing file contents.</summary>
public sealed class MaintenanceException : IOException
{
    /// <summary>Creates one coded validation or maintenance failure.</summary>
    public MaintenanceException(string code, string message) : base(message) => Code = code;

    /// <summary>Gets the nonlocalized machine-readable failure code.</summary>
    public string Code { get; }
}
