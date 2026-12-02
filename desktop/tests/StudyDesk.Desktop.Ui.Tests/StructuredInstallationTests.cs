using System.IO;
using StudyDesk.Desktop.Packaging;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks the actual native startup path decision without constructing a window or initializing Chromium.</summary>
public sealed class StructuredInstallationTests
{
    /// <summary>All Windows casing aliases must enter the same structured-lease branch.</summary>
    [Theory]
    [InlineData("runtime", "app")]
    [InlineData("RUNTIME", "APP")]
    [InlineData("Runtime", "aPp")]
    [InlineData("rUnTiMe", "App")]
    public void CasingAliasesCannotBypassStructuredStartup(string runtime, string app)
    {
        string root = Path.Combine(Path.GetTempPath(), "StudyDesk.Startup.Tests-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(root, StructuredInstallation.ResolveRoot(Path.Combine(root, runtime, app, "0.2.0-preview.1")));
    }

    /// <summary>Raw compiler outputs do not acquire a fabricated installation lease.</summary>
    [Fact]
    public void OrdinaryDevelopmentDirectoryIsNotMistakenForAnInstallation()
    {
        string root = Path.Combine(Path.GetTempPath(), "StudyDesk.Startup.Tests-" + Guid.NewGuid().ToString("N"));
        Assert.Null(StructuredInstallation.ResolveRoot(Path.Combine(root, "bin", "release")));
        Assert.Throws<ArgumentException>(() => StructuredInstallation.ResolveRoot("relative/app"));
    }
}
