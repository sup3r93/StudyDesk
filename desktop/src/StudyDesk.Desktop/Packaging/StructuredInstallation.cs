using System.IO;

namespace StudyDesk.Desktop.Packaging;

/// <summary>Recognizes a structured app path using Windows filename semantics before any browser or archive initialization.</summary>
public static class StructuredInstallation
{
    /// <summary>Returns the fixed installation root, or null for an ordinary unpackaged development build.</summary>
    public static string? ResolveRoot(string applicationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationDirectory);
        if (!Path.IsPathFullyQualified(applicationDirectory))
        { throw new ArgumentException("The application directory must be absolute.", nameof(applicationDirectory)); }
        DirectoryInfo version = new(applicationDirectory);
        if (!string.Equals(version.Parent?.Name, "app", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(version.Parent?.Parent?.Name, "runtime", StringComparison.OrdinalIgnoreCase))
        { return null; }
        return version.Parent!.Parent!.Parent?.FullName
            ?? throw new InvalidDataException("The structured installation root is unavailable.");
    }
}
