using System.Diagnostics;
using System.Text.Json;

namespace StudyDesk.Launcher;

/// <summary>Validates one local installation and starts only its fixed WPF host without elevation.</summary>
public static class Program
{
    /// <summary>Supports ordinary startup or content-free diagnostics; no arbitrary command forwarding is accepted.</summary>
    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        bool diagnose = args.Length == 1 && args[0] == "--diagnose";
        if (args.Length != 0 && !diagnose)
        {
            Console.Error.WriteLine("Usage: StudyDesk.exe [--diagnose]");
            return 2;
        }
        try
        {
            using InstallationLease lease = InstallationLease.AcquireApplication(AppContext.BaseDirectory);
            LaunchPlan plan = LaunchPlan.Create(AppContext.BaseDirectory, lease);
            if (diagnose)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    valid = true,
                    profile = plan.Profile,
                    version = plan.Version,
                    filesChecked = plan.FilesChecked,
                    bytesHashed = plan.BytesHashed,
                    runtimePolicy = "global",
                    prerequisite = "Microsoft.WindowsDesktop.App 10 x64",
                    executableStarted = false,
                    scope = "Static consistency only; no release authenticity or clean-machine qualification.",
                }));
                return 0;
            }
            // This scrub protects the child. Native host startup happens before Main and remains caller-controlled.
            using Process? child = Process.Start(plan.CreateStartInfo());
            if (child is null) { throw new InvalidOperationException("The desktop process could not be created."); }
            // Keep the shared lease until the host has completed its own Chromium shutdown.
            child.WaitForExit();
            return child.ExitCode;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            if (diagnose)
            {
                Console.WriteLine("{\"valid\":false,\"executableStarted\":false,\"error\":\"Installation validation failed.\"}");
            }
            else
            {
                Console.Error.WriteLine("The StudyDesk installation could not be validated or started. No workspace data was changed.");
            }
            return 1;
        }
    }
}
