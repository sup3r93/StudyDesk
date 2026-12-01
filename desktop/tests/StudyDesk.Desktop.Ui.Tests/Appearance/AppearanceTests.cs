using System.IO;
using StudyDesk.Desktop.Appearance;
using StudyDesk.Desktop.Configuration;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Verifies appearance persistence independently of language, documents and desktop input.</summary>
public sealed partial class DesktopBoundaryTests
{
    /// <summary>All supported choices survive a new settings load without changing other configuration.</summary>
    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    [InlineData("system")]
    public void ThemePreferencePersistsWithoutChangingLanguageOrPaths(string theme)
    {
        string? previous = Environment.GetEnvironmentVariable("STUDYDESK_DESKTOP_THEME");
        Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_THEME", null);
        try
        {
            using PrivateWorkspace fixture = new();
            DesktopSettings settings = DesktopSettings.Load();
            Assert.Equal("dark", settings.Theme);
            settings.SaveLanguagePreference("it");
            settings.SaveThemePreference(theme);
            DesktopSettings reloaded = DesktopSettings.Load();
            Assert.Equal(theme, reloaded.Theme);
            Assert.Equal("it", reloaded.Language);
            Assert.Equal(settings.DataDirectory, reloaded.DataDirectory);
            Assert.Equal(settings.TokenFile, reloaded.TokenFile);
            Assert.Equal(settings.ConnectionFile, reloaded.ConnectionFile);
            reloaded.SaveLanguagePreference("en");
            Assert.Equal(theme, DesktopSettings.Load().Theme);
        }
        finally { Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_THEME", previous); }
    }

    /// <summary>Archives created before the appearance option default safely to dark without rewriting the file.</summary>
    [Fact]
    public void LegacyEnvironmentDefaultsToDarkWithoutRewriting()
    {
        string? previous = Environment.GetEnvironmentVariable("STUDYDESK_DESKTOP_THEME");
        Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_THEME", null);
        try
        {
            using PrivateWorkspace fixture = new();
            DesktopSettings.Load();
            string path = Path.Combine(fixture.Root, ".env");
            File.WriteAllLines(path, File.ReadAllLines(path).Where(line => !line.StartsWith("STUDYDESK_DESKTOP_THEME=", StringComparison.Ordinal)));
            byte[] before = File.ReadAllBytes(path);
            Assert.Equal("dark", DesktopSettings.Load().Theme);
            Assert.Equal(before, File.ReadAllBytes(path));
        }
        finally { Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_THEME", previous); }
    }

    /// <summary>An invalid preference cannot alter the environment or its current in-memory value.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("Dark")]
    public void InvalidThemeDoesNotChangeConfiguration(string theme)
    {
        using PrivateWorkspace fixture = new();
        DesktopSettings settings = DesktopSettings.Load();
        string path = Path.Combine(fixture.Root, ".env");
        byte[] before = File.ReadAllBytes(path);
        string original = settings.Theme;
        Assert.Throws<ArgumentException>(() => settings.SaveThemePreference(theme));
        Assert.Equal(original, settings.Theme);
        Assert.Equal(before, File.ReadAllBytes(path));
    }
}

/// <summary>Checks the appearance preference contract without opening a native window.</summary>
public sealed partial class NativeBindingTests
{
    /// <summary>Invalid values do not update the application-lifetime preference.</summary>
    [Fact]
    public void AppearanceRejectsUnsupportedValueBeforeChangingState()
    {
        RunOnSta(() =>
        {
            AppearanceService service = AppearanceService.Instance;
            string original = service.Preference;
            Assert.Throws<ArgumentException>(() => service.Apply("unknown"));
            Assert.Equal(original, service.Preference);
        });
    }
}
