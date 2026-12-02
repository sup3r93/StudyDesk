using System.Runtime.InteropServices;

namespace StudyDesk.Maintenance.Ui;

/// <summary>Uses an existing parent console only for explicit read-only commands, preserving redirected JSON output.</summary>
internal static partial class MaintenanceConsole
{
    private const int StandardOutputHandle = -11;
    private const uint AttachParentProcess = uint.MaxValue;

    /// <summary>Never allocates a console window and never replaces an inherited redirected output handle.</summary>
    internal static void AttachParentIfNeeded()
    {
        nint output = GetStdHandle(StandardOutputHandle);
        if (output != 0 && output != -1) { return; }
        if (!AttachConsole(AttachParentProcess)) { return; }
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GetStdHandle(int standardHandle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint processId);
}
