using StudyDesk.Maintenance.Ui;

namespace StudyDesk.Uninstaller;

/// <summary>Starts the explicit uninstaller frontend or its strictly read-only command-line modes.</summary>
public static class Program
{
    /// <summary>Creates no WPF application or window for diagnostic, planning or rejected arguments.</summary>
    [STAThread]
    public static int Main(string[] args) => MaintenanceUiHost.Run(MaintenanceTool.Uninstaller, args);
}
