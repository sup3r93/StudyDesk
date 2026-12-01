using System.Globalization;
using System.Text.Json;
using System.Windows;
using StudyDesk.Maintenance.Ui;
using Xunit;

namespace StudyDesk.Maintenance.Ui.Tests;

/// <summary>Exercises JSON-only entry routes without installation writes or a WPF application.</summary>
public sealed class MaintenanceReadOnlyHostTests
{
    /// <summary>Diagnostics succeed for a nonexistent root, do not inspect it and never initialize WPF.</summary>
    [Theory]
    [InlineData(MaintenanceTool.Updater)]
    [InlineData(MaintenanceTool.Uninstaller)]
    public void DiagnosticsDoNotInspectInstallationOrCreateWpf(MaintenanceTool tool)
    {
        string root = Path.Combine(Path.GetTempPath(), "StudyDesk-diagnose-" + Guid.NewGuid().ToString("N"));
        MaintenanceArguments launch = MaintenanceArguments.Parse(tool, ["--diagnose", "--root", root], root);
        using StringWriter output = new(CultureInfo.InvariantCulture);
        int exitCode = MaintenanceUiHost.RunReadOnly(tool, launch, output);
        using JsonDocument document = JsonDocument.Parse(output.ToString());
        Assert.Equal(0, exitCode);
        Assert.True(document.RootElement.GetProperty("readOnly").GetBoolean());
        Assert.False(document.RootElement.GetProperty("installationInspected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("automaticApplySupported").GetBoolean());
        Assert.False(Directory.Exists(root));
        Assert.Null(Application.Current);
    }

    /// <summary>A failed read-only plan reports only a stable code, leaves the root absent and creates no window.</summary>
    [Fact]
    public void FailedPlanReturnsSafeJsonWithoutCreatingRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "StudyDesk-plan-" + Guid.NewGuid().ToString("N"));
        MaintenanceArguments launch = MaintenanceArguments.Parse(MaintenanceTool.Uninstaller, ["--plan", "--root", root], root);
        using StringWriter output = new(CultureInfo.InvariantCulture);
        int exitCode = MaintenanceUiHost.RunReadOnly(MaintenanceTool.Uninstaller, launch, output);
        using JsonDocument document = JsonDocument.Parse(output.ToString());
        Assert.Equal(2, exitCode);
        Assert.False(document.RootElement.GetProperty("success").GetBoolean());
        Assert.True(document.RootElement.GetProperty("readOnly").GetBoolean());
        Assert.True(document.RootElement.TryGetProperty("error", out _));
        Assert.DoesNotContain(root, output.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(root));
        Assert.Null(Application.Current);
    }

    /// <summary>The testable read-only host cannot be used as a bypass into interactive or applying code.</summary>
    [Fact]
    public void InteractiveRequestIsRejectedByReadOnlyHost()
    {
        MaintenanceArguments launch = MaintenanceArguments.Parse(MaintenanceTool.Updater, [], "C:\\StudyDesk");
        using StringWriter output = new(CultureInfo.InvariantCulture);
        Assert.Throws<ArgumentException>(() => MaintenanceUiHost.RunReadOnly(MaintenanceTool.Updater, launch, output));
        Assert.Equal(string.Empty, output.ToString());
        Assert.Null(Application.Current);
    }
}
