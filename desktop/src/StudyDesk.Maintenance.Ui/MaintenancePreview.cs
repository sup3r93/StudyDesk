using StudyDesk.Maintenance;

namespace StudyDesk.Maintenance.Ui;

/// <summary>Freezes the exact input, identities and file lists shown before an explicit user confirmation.</summary>
/// <param name="Tool">Maintenance operation being reviewed.</param>
/// <param name="Input">Normalized user-supplied public inputs.</param>
/// <param name="PlanId">Core-generated plan identity.</param>
/// <param name="InstallationId">Core-validated installation identity.</param>
/// <param name="CurrentVersion">Selected version before an update.</param>
/// <param name="TargetVersion">Proposed signed update version.</param>
/// <param name="KeyFingerprint">Verified SPKI SHA-256 fingerprint.</param>
/// <param name="Files">Program files selected by the authoritative Core plan.</param>
/// <param name="PreservedUnknownFiles">Unknown program-root files that will remain untouched.</param>
/// <param name="ProtectedSelfFiles">Running maintenance executables that cannot remove themselves.</param>
/// <param name="TotalBytes">Actual planned program-byte count.</param>
public sealed record MaintenancePreview(MaintenanceTool Tool, MaintenanceInput Input, string PlanId,
    string InstallationId, string CurrentVersion, string TargetVersion, string KeyFingerprint,
    IReadOnlyList<MaintenanceFile> Files, IReadOnlyList<string> PreservedUnknownFiles,
    IReadOnlyList<string> ProtectedSelfFiles, long TotalBytes);

/// <summary>Retains the authoritative Core plan behind the safe, read-only UI projection.</summary>
internal sealed record PreparedMaintenancePlan(MaintenancePreview Preview, UpdatePlan? Update, UninstallPlan? Uninstall)
{
    /// <summary>Performs validation and read-only planning exclusively through Maintenance.Core.</summary>
    internal static PreparedMaintenancePlan Create(MaintenanceTool tool, MaintenanceInput input, CancellationToken cancellationToken)
    {
        string installation = MaintenanceArguments.RequireAbsolutePath(input.Root);
        if (tool == MaintenanceTool.Updater)
        {
            MaintenanceInput normalized = new(installation, MaintenanceArguments.RequireAbsolutePath(input.BundlePath),
                MaintenanceArguments.RequireAbsolutePath(input.PublicKeyPath), MaintenanceArguments.NormalizeFingerprint(input.Fingerprint));
            UpdatePlan plan = UpdatePlan.Create(normalized.Root, normalized.BundlePath, normalized.PublicKeyPath, normalized.Fingerprint, cancellationToken);
            MaintenancePreview preview = new(tool, normalized, plan.PlanId.ToString(), plan.InstallationId.ToString(),
                plan.CurrentVersion, plan.TargetVersion, plan.KeyFingerprint, plan.Files.ToArray(), [], [], plan.TotalBytes);
            return new PreparedMaintenancePlan(preview, plan, null);
        }
        UninstallPlan removal = UninstallPlan.Create(installation, cancellationToken);
        MaintenancePreview uninstallPreview = new(tool, new MaintenanceInput(installation, string.Empty, string.Empty, string.Empty),
            removal.PlanId.ToString(), removal.InstallationId.ToString(), string.Empty, string.Empty, string.Empty,
            removal.FilesToDelete.ToArray(), removal.PreservedUnknownFiles.ToArray(), removal.ProtectedSelfFiles.ToArray(), removal.TotalBytes);
        return new PreparedMaintenancePlan(uninstallPreview, null, removal);
    }
}
