using System.Runtime.InteropServices;

namespace StudyDesk.Maintenance;

/// <summary>Queries only installed app binaries for surviving host/CEF usage without stopping or restarting any process.</summary>
internal static unsafe partial class InstallationInUse
{
    /// <summary>Fails closed if Restart Manager reports resource users or cannot give a stable bounded answer.</summary>
    internal static void EnsureUnused(IEnumerable<string> appBinaryPaths)
    {
        string[] paths = appBinaryPaths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (paths.Length == 0 || paths.Length > 10000)
        {
            throw new MaintenanceException("in_use_check_failed", "The app binary resource list is invalid.");
        }
        char* sessionKey = stackalloc char[33];
        uint start = StartSession(out uint session, 0, sessionKey);
        if (start != 0) { throw Failure(); }
        nint[] strings = new nint[paths.Length];
        bool inUse;
        uint closeResult = 0;
        try
        {
            for (int index = 0; index < paths.Length; index++) { strings[index] = Marshal.StringToCoTaskMemUni(paths[index]); }
            fixed (nint* pointers = strings)
            {
                if (RegisterResources(session, (uint)strings.Length, (char**)pointers, 0, null, 0, null) != 0) { throw Failure(); }
            }
            inUse = QueryUsers(session);
        }
        finally
        {
            foreach (nint pointer in strings) { if (pointer != nint.Zero) { Marshal.FreeCoTaskMem(pointer); } }
            closeResult = EndSession(session);
        }
        if (closeResult != 0) { throw Failure(); }
        if (inUse) { throw new StudyDesk.Launcher.InstallationBusyException(); }
    }

    /// <summary>Reads only a bounded usage count, without converting or exposing process names.</summary>
    private static bool QueryUsers(uint session)
    {
        uint count = 0;
        uint reasons = 0;
        uint result = GetList(session, out uint needed, ref count, null, ref reasons);
        if (result == 0 && needed == 0) { return false; }
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (result != 234 || needed is 0 or > 4096) { throw Failure(); }
            ProcessInformation[] processes = new ProcessInformation[needed];
            count = needed;
            fixed (ProcessInformation* information = processes)
            {
                result = GetList(session, out needed, ref count, information, ref reasons);
            }
            if (result == 0) { return count != 0; }
        }
        throw Failure();
    }

    /// <summary>Creates a stable content-free failure rather than assuming unknown process state is safe.</summary>
    private static MaintenanceException Failure() => new("in_use_check_failed", "The installation's binary usage could not be verified.");

    /// <summary>Matches a process identity without inspecting user command lines or payload data.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess
    {
        public uint ProcessId;
        public uint StartLow;
        public uint StartHigh;
    }

    /// <summary>Matches Restart Manager output; names are never decoded or reported.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public UniqueProcess Process;
        public fixed char AppName[256];
        public fixed char ServiceName[64];
        public uint ApplicationType;
        public uint AppStatus;
        public uint SessionId;
        public int Restartable;
    }

    /// <summary>Begins a read-only resource-query session through the Windows system library.</summary>
    [LibraryImport("rstrtmgr.dll", EntryPoint = "RmStartSession")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint StartSession(out uint session, uint flags, char* key);

    /// <summary>Registers only explicitly selected program EXE/DLL paths.</summary>
    [LibraryImport("rstrtmgr.dll", EntryPoint = "RmRegisterResources")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint RegisterResources(uint session, uint fileCount, char** files, uint appCount, UniqueProcess* apps, uint serviceCount, char** services);

    /// <summary>Reads a bounded list of processes using the registered resources without shutdown or kill calls.</summary>
    [LibraryImport("rstrtmgr.dll", EntryPoint = "RmGetList")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetList(uint session, out uint needed, ref uint count, ProcessInformation* information, ref uint reasons);

    /// <summary>Closes only the query session; it never manipulates application lifetime.</summary>
    [LibraryImport("rstrtmgr.dll", EntryPoint = "RmEndSession")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint EndSession(uint session);
}
