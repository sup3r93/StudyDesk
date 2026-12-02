namespace StudyDesk.Maintenance.Ui;

/// <summary>Persists only a supported language choice outside installation and workspace files.</summary>
internal static class MaintenanceLanguagePreference
{
    /// <summary>Defaults to Italian when no valid local preference is available.</summary>
    internal static string Load()
    {
        try
        {
            string path = PreferencePath();
            if (!File.Exists(path) || new FileInfo(path).Length > 16) { return "it"; }
            string language = File.ReadAllText(path).Trim();
            return language is "it" or "en" ? language : "it";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "it";
        }
    }

    /// <summary>Returns failure explicitly while keeping the selected in-memory language usable.</summary>
    internal static bool TrySave(string language)
    {
        if (language is not ("it" or "en")) { throw new ArgumentException("Unsupported maintenance language.", nameof(language)); }
        try
        {
            string path = PreferencePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, language);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Uses a dedicated user-data location without reading desktop settings or credentials.</summary>
    private static string PreferencePath()
    {
        string dataRoot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(dataRoot)) { throw new IOException("The local application-data folder is unavailable."); }
        return Path.Combine(dataRoot, "StudyDesk", "maintenance-ui", "language.txt");
    }
}
