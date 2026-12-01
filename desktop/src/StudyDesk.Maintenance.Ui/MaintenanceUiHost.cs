using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using StudyDesk.Launcher;
using StudyDesk.Maintenance;

namespace StudyDesk.Maintenance.Ui;

/// <summary>Routes read-only commands before constructing any WPF application or window.</summary>
public static class MaintenanceUiHost
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Runs one explicit frontend; no command-line switch can apply or recover changes.</summary>
    public static int Run(MaintenanceTool tool, string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        MaintenanceArguments launch;
        try
        {
            launch = MaintenanceArguments.Parse(tool, arguments, AppContext.BaseDirectory);
        }
        catch (Exception error) when (MaintenanceController.IsExpected(error))
        {
            MaintenanceConsole.AttachParentIfNeeded();
            WriteJson(Console.Out, new { success = false, error = "invalid_arguments", readOnly = true });
            return 2;
        }

        if (launch.Mode != MaintenanceLaunchMode.Interactive)
        {
            MaintenanceConsole.AttachParentIfNeeded();
            return RunReadOnly(tool, launch, Console.Out);
        }

        // Language is the only persisted maintenance preference. Paths and trusted pins are never saved.
        MaintenanceStrings strings = new(MaintenanceLanguagePreference.Load());
        using MaintenanceController controller = new(tool, launch.Input, strings);
        Application application = new() { ShutdownMode = ShutdownMode.OnMainWindowClose };
        return application.Run(new MaintenanceWindow(controller));
    }

    /// <summary>Emits deterministic JSON diagnostics or a verified plan without instantiating WPF objects.</summary>
    public static int RunReadOnly(MaintenanceTool tool, MaintenanceArguments launch, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(output);
        if (launch.Mode is not (MaintenanceLaunchMode.Diagnose or MaintenanceLaunchMode.Plan))
        {
            throw new ArgumentException("The read-only host cannot run an interactive request.", nameof(launch));
        }
        try
        {
            if (launch.Mode == MaintenanceLaunchMode.Diagnose)
            {
                WriteJson(output, new
                {
                    success = true,
                    tool,
                    mode = launch.Mode,
                    readOnly = true,
                    runtime = RuntimeInformation.FrameworkDescription,
                    processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                    operatingSystem = RuntimeInformation.OSDescription,
                    installationRoot = launch.Input.Root,
                    installationInspected = false,
                    automaticApplySupported = false,
                });
            }
            else
            {
                MaintenancePreview preview = PreparedMaintenancePlan.Create(tool, launch.Input, CancellationToken.None).Preview;
                WriteJson(output, new { success = true, tool, mode = launch.Mode, readOnly = true, preview });
            }
            return 0;
        }
        catch (Exception error) when (MaintenanceController.IsExpected(error))
        {
            string code = error switch
            {
                MaintenanceException maintenance => maintenance.Code,
                InstallationBusyException => "installation_busy",
                _ => "validation_failed",
            };
            WriteJson(output, new { success = false, tool, mode = launch.Mode, readOnly = true, error = code });
            return 2;
        }
    }

    /// <summary>Writes only public maintenance metadata and stable codes, never raw exception messages.</summary>
    private static void WriteJson<T>(TextWriter output, T value) => output.WriteLine(JsonSerializer.Serialize(value, JsonOptions));
}
