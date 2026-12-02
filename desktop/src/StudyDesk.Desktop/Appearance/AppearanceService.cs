using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace StudyDesk.Desktop.Appearance;

/// <summary>Applies local appearance preferences without changing documents or operating-system settings.</summary>
public sealed class AppearanceService : INotifyPropertyChanged
{
    private static readonly string[] BrushNames = ["Window", "Panel", "Raised", "Accent", "Text", "MutedText", "Border", "InteractiveBorder", "InteractiveHover", "Selection", "Hover", "AccentText", "Caption", "Library", "CaptionText", "CaptionAccent"];
    private static readonly string[] DarkColors = ["#20252E", "#272F3C", "#303B4D", "#9AE4D5", "#EDF2F8", "#BAC7D9", "#414E63", "#788BA5", "#B4EFE4", "#304F4D", "#354351", "#102D29", "#202A39", "#1E242D", "#EDF2F8", "#9AE4D5"];
    private static readonly string[] LightColors = ["#F3F5F8", "#FFFFFF", "#E8EDF4", "#176A5C", "#172436", "#4C5D73", "#CBD5E2", "#71829A", "#125346", "#D8EFE8", "#E4EBF2", "#FFFFFF", "#202A39", "#E9EEF4", "#EDF2F8", "#9AE4D5"];

    /// <summary>Gets the application-lifetime appearance service.</summary>
    public static AppearanceService Instance { get; } = new();

    private AppearanceService() { }

    /// <summary>Reports changed appearance values to native controls and the isolated editor.</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets dark, light or system, independently of the interface language.</summary>
    public string Preference { get; private set; } = "dark";

    /// <summary>Gets the resolved dark or light appearance used by the editor chrome.</summary>
    public string EffectiveTheme { get; private set; } = "dark";

    /// <summary>Validates and applies one appearance preference on the application dispatcher.</summary>
    public void Apply(string preference)
    {
        if (preference is not ("dark" or "light" or "system"))
        {
            throw new ArgumentException("The appearance preference must be dark, light or system.", nameof(preference));
        }
        Application? application = Application.Current;
        application?.Dispatcher.VerifyAccess();
        bool highContrast = SystemParameters.HighContrast;
        string effective = preference == "system" ? ReadSystemTheme() : preference;
        if (highContrast)
        {
            Color background = SystemColors.WindowColor;
            effective = background.R + background.G + background.B < 384 ? "dark" : "light";
        }
        if (application is not null)
        {
            string[] colors = effective == "dark" ? DarkColors : LightColors;
            for (int index = 0; index < BrushNames.Length; index++)
            {
                Color color = highContrast ? ContrastColor(BrushNames[index]) : (Color)ColorConverter.ConvertFromString(colors[index]);
                SolidColorBrush brush = new(color);
                brush.Freeze();
                application.Resources["StudyDesk." + BrushNames[index] + "Brush"] = brush;
            }
        }
        Preference = preference;
        EffectiveTheme = effective;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Preference)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EffectiveTheme)));
    }

    /// <summary>Reapplies system appearance or high-contrast colors after a Windows preference notification.</summary>
    public void RefreshSystemSettings() => Apply(Preference);

    /// <summary>Reads the Windows application-color preference; no registry or system setting is changed.</summary>
    private static string ReadSystemTheme()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is int value && value != 0
                ? "light" : "dark";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "dark";
        }
    }

    /// <summary>Uses Windows-provided color roles when high contrast is active.</summary>
    private static Color ContrastColor(string name) => name switch
    {
        "Text" or "MutedText" or "InteractiveBorder" or "Border" or "CaptionText" => SystemColors.WindowTextColor,
        "Accent" or "InteractiveHover" or "CaptionAccent" => SystemColors.HighlightColor,
        // These surfaces retain ordinary text roles; filled selected controls use Accent/AccentText.
        "Selection" or "Hover" => SystemColors.WindowColor,
        "AccentText" => SystemColors.HighlightTextColor,
        _ => SystemColors.WindowColor,
    };
}
