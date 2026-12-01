using System.Windows;
using StudyDesk.Maintenance;
using StudyDesk.Maintenance.Ui;
using Xunit;

namespace StudyDesk.Maintenance.Ui.Tests;

/// <summary>Checks that actual Core activation results never hide outstanding recovery behind a clean success message.</summary>
public sealed class MaintenanceResultTests
{
    /// <summary>Both languages explicitly describe the activated version and outstanding recovery, while retaining the recovery warning state.</summary>
    [Theory]
    [InlineData("it", "recupero")]
    [InlineData("en", "recovery")]
    public void ActivatedUpdateRequiringRecoveryIsExplicitInStatusAndWarning(string language, string recoveryWord)
    {
        MaintenanceStrings strings = new(language);
        using MaintenanceController controller = new(MaintenanceTool.Updater,
            new MaintenanceInput("C:\\InertFixture", string.Empty, string.Empty, string.Empty), strings);
        controller.RecordUpdateResult(new UpdateResult(true, true, "1.0.0", "1.1.0", 3, 4096));
        Assert.True(controller.RecoveryRequired);
        Assert.Equal(strings.Format("status.updateCommittedRecovery", "1.1.0", 3, 4096), controller.Status);
        Assert.NotEqual(strings.Format("status.updateCommitted", "1.1.0", 3, 4096), controller.Status);
        Assert.Contains(recoveryWord, controller.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1.1.0", controller.Status, StringComparison.Ordinal);
        strings.SetLanguage(language == "it" ? "en" : "it");
        Assert.Equal(strings.Format("status.updateCommittedRecovery", "1.1.0", 3, 4096), controller.Status);
        Assert.True(controller.RecoveryRequired);
        Assert.Null(Application.Current);
    }

    /// <summary>A fully completed activation keeps the normal success text and clears any older recovery warning.</summary>
    [Fact]
    public void CompletedUpdateUsesNormalStatusAndClearsRecoveryWarning()
    {
        MaintenanceStrings strings = new("en");
        using MaintenanceController controller = new(MaintenanceTool.Updater,
            new MaintenanceInput("C:\\InertFixture", string.Empty, string.Empty, string.Empty), strings);
        controller.RecordUpdateResult(new UpdateResult(true, true, "1.0.0", "1.1.0", 3, 4096));
        controller.RecordUpdateResult(new UpdateResult(true, false, "1.1.0", "1.2.0", 4, 8192));
        Assert.False(controller.RecoveryRequired);
        Assert.Equal(strings.Format("status.updateCommitted", "1.2.0", 4, 8192), controller.Status);
        Assert.Null(Application.Current);
    }
}
