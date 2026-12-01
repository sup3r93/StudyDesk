using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;

namespace StudyDesk.Maintenance.Ui;

/// <summary>Loads dedicated bilingual maintenance text without reading desktop settings or user credentials.</summary>
public sealed class MaintenanceStrings
{
    private static readonly FrozenDictionary<string, string> English = Read("en");
    private static readonly FrozenDictionary<string, string> Italian = Read("it");

    /// <summary>Creates an Italian-first language choice unless an explicit supported value is supplied.</summary>
    public MaintenanceStrings(string? language = null) => SetLanguage(language ?? "it");

    /// <summary>Gets the selected local UI language.</summary>
    public string Language { get; private set; } = "en";
    /// <summary>Gets formatting rules without changing the process or another application's culture.</summary>
    public CultureInfo Culture => CultureInfo.GetCultureInfo(Language == "it" ? "it-IT" : "en-GB");
    /// <summary>Gets one embedded UI resource.</summary>
    public string this[string key] => (Language == "it" ? Italian : English).TryGetValue(key, out string? text) ? text : throw new ArgumentException("Unknown maintenance UI resource.", nameof(key));
    /// <summary>Exposes resources for headless bilingual completeness checks.</summary>
    public IReadOnlyDictionary<string, string> Translations => Language == "it" ? Italian : English;
    /// <summary>Changes only maintenance UI language.</summary>
    public void SetLanguage(string language) => Language = language is "it" or "en" ? language : throw new ArgumentException("Unsupported maintenance UI language.", nameof(language));
    /// <summary>Formats already-localized messages without transforming file paths, fingerprints or versions.</summary>
    public string Format(string key, params object?[] values) => string.Format(Culture, this[key], values);

    /// <summary>Loads one trusted assembly resource, never an environment-provided translation file.</summary>
    private static FrozenDictionary<string, string> Read(string language)
    {
        using Stream stream = typeof(MaintenanceStrings).Assembly.GetManifestResourceStream("StudyDesk.Maintenance.Ui." + language + ".json")
            ?? throw new InvalidOperationException("Embedded maintenance translations are missing.");
        return (JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException("Embedded maintenance translations are invalid.")).ToFrozenDictionary(StringComparer.Ordinal);
    }
}
