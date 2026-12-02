using System.Text;
using StudyDesk.Maintenance;

namespace StudyDesk.Maintenance.Ui;

/// <summary>Renders complete, selectable review text without truncating paths, fingerprints or file hashes.</summary>
public static class MaintenancePreviewText
{
    /// <summary>Formats the exact plan for the preview and its final confirmation.</summary>
    public static string Format(MaintenancePreview preview, MaintenanceStrings strings)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(strings);
        StringBuilder text = new();
        text.AppendLine(strings.Format("destination", preview.Input.Root));
        text.AppendLine(strings.Format("installation", preview.InstallationId));
        text.AppendLine(strings.Format("plan", preview.PlanId));
        if (preview.Tool == MaintenanceTool.Updater)
        {
            text.AppendLine(strings.Format("source", preview.Input.BundlePath));
            text.AppendLine(strings.Format("publicKeySource", preview.Input.PublicKeyPath));
            text.AppendLine(strings.Format("versions", preview.CurrentVersion, preview.TargetVersion));
            text.AppendLine(strings.Format("fingerprintPreview", preview.KeyFingerprint));
        }
        text.AppendLine(strings.Format("filesSummary", preview.Files.Count, preview.TotalBytes));
        text.AppendLine();
        text.AppendLine(strings["files"]);
        if (preview.Files.Count == 0) { text.AppendLine(strings["emptyList"]); }
        foreach (MaintenanceFile file in preview.Files)
        {
            text.AppendLine(file.RelativePath);
            text.Append("  ").Append(strings.Format("bytes", file.Length)).Append(" | SHA-256: ").AppendLine(file.Sha256);
        }
        if (preview.Tool == MaintenanceTool.Uninstaller)
        {
            AppendList(text, strings["preserved"], preview.PreservedUnknownFiles, strings["emptyList"]);
            AppendList(text, strings["protected"], preview.ProtectedSelfFiles, strings["emptyList"]);
            text.AppendLine().AppendLine(strings["uninstallResidue"]).AppendLine(strings["personalData"]);
        }
        return text.ToString();
    }

    /// <summary>Keeps each retained path visible, including an explicit empty category.</summary>
    private static void AppendList(StringBuilder text, string title, IReadOnlyList<string> paths, string empty)
    {
        text.AppendLine().AppendLine(title);
        if (paths.Count == 0) { text.AppendLine(empty); }
        foreach (string path in paths) { text.AppendLine(path); }
    }
}
