using System.Globalization;

namespace StudyDesk.Maintenance.Ui;

/// <summary>Identifies the only two supported program-maintenance entry points.</summary>
public enum MaintenanceTool
{
    /// <summary>Verifies and applies one explicitly pinned offline update.</summary>
    Updater,
    /// <summary>Removes only previewed program files.</summary>
    Uninstaller,
}

/// <summary>Separates interactive maintenance from commands that must never create a window or apply changes.</summary>
public enum MaintenanceLaunchMode
{
    /// <summary>Shows the preview-and-confirm frontend.</summary>
    Interactive,
    /// <summary>Reports content-free runtime information without reading the installation.</summary>
    Diagnose,
    /// <summary>Validates and prints a read-only file plan.</summary>
    Plan,
}

/// <summary>Contains user-supplied paths and the independent public-key fingerprint; never contains private keys or credentials.</summary>
public sealed record MaintenanceInput(string Root, string BundlePath, string PublicKeyPath, string Fingerprint);

/// <summary>Holds a fully parsed command line; no maintenance-apply flag exists.</summary>
public sealed record MaintenanceArguments(MaintenanceLaunchMode Mode, MaintenanceInput Input)
{
    /// <summary>Rejects duplicate/unknown switches, relative paths and every attempt at unattended application.</summary>
    public static MaintenanceArguments Parse(MaintenanceTool tool, IReadOnlyList<string> arguments, string defaultRoot)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        MaintenanceLaunchMode mode = MaintenanceLaunchMode.Interactive;
        bool modeSpecified = false;
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        for (int index = 0; index < arguments.Count; index++)
        {
            string argument = arguments[index];
            if (argument is "--diagnose" or "--plan")
            {
                if (modeSpecified) { throw new ArgumentException("Specify exactly one maintenance launch mode."); }
                modeSpecified = true;
                mode = argument == "--diagnose" ? MaintenanceLaunchMode.Diagnose : MaintenanceLaunchMode.Plan;
            }
            else if (argument is "--root" or "--bundle" or "--key" or "--fingerprint")
            {
                if (++index >= arguments.Count || arguments[index].StartsWith("--", StringComparison.Ordinal)
                    || !values.TryAdd(argument, arguments[index])) { throw new ArgumentException("A maintenance option is missing or duplicated."); }
            }
            else { throw new ArgumentException("Unsupported maintenance command. Silent apply is not available."); }
        }
        if (tool == MaintenanceTool.Uninstaller && values.Keys.Any(key => key != "--root"))
        {
            throw new ArgumentException("The uninstaller accepts only an installation root.");
        }
        if (mode == MaintenanceLaunchMode.Diagnose && values.Keys.Any(key => key != "--root"))
        {
            throw new ArgumentException("Diagnostics do not read an update bundle or a key.");
        }
        string installation = RequireAbsolutePath(values.GetValueOrDefault("--root", defaultRoot));
        string bundle = values.GetValueOrDefault("--bundle", string.Empty);
        string keyPath = values.GetValueOrDefault("--key", string.Empty);
        string fingerprint = values.GetValueOrDefault("--fingerprint", string.Empty);
        if (bundle.Length > 0) { bundle = RequireAbsolutePath(bundle); }
        if (keyPath.Length > 0) { keyPath = RequireAbsolutePath(keyPath); }
        if (fingerprint.Length > 0) { fingerprint = NormalizeFingerprint(fingerprint); }
        if (mode == MaintenanceLaunchMode.Plan && tool == MaintenanceTool.Updater
            && (bundle.Length == 0 || keyPath.Length == 0 || fingerprint.Length == 0))
        {
            throw new ArgumentException("Update planning requires an absolute bundle, independent public key and SPKI SHA-256 fingerprint.");
        }
        return new MaintenanceArguments(mode, new MaintenanceInput(installation, bundle, keyPath, fingerprint));
    }

    /// <summary>Checks syntax only; authoritative path/file/link validation belongs exclusively to Maintenance.Core.</summary>
    public static string RequireAbsolutePath(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
        {
            throw new ArgumentException("Maintenance paths must be absolute.");
        }
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
    }

    /// <summary>Requires an explicit full SPKI SHA-256 pin instead of auto-trusting a key found in an archive.</summary>
    public static string NormalizeFingerprint(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length != 64 || !value.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("The independent SPKI SHA-256 fingerprint must contain exactly 64 hexadecimal characters.");
        }
        return value.ToUpper(CultureInfo.InvariantCulture);
    }
}
