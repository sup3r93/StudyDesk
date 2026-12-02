using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance;

/// <summary>Pins ordinary parent directories while accessing exact no-follow file handles.</summary>
internal static partial class MaintenanceFileSystem
{
    /// <summary>Opens a single-link regular file without following a final-component reparse point.</summary>
    internal static FileStream OpenChecked(string path)
    {
        using IDisposable parents = GuardParents(path);
        using SafeFileHandle candidate = CreateFile(path, 0x80000000, 1, nint.Zero, 3, 0x00200000, nint.Zero);
        if (candidate.IsInvalid) { throw new IOException("A regular maintenance file could not be opened.", Marshal.GetLastPInvokeError()); }
        ReadIdentity(candidate);
        SafeFileHandle owned = new(candidate.DangerousGetHandle(), ownsHandle: true);
        candidate.SetHandleAsInvalid();
        return new FileStream(owned, FileAccess.Read);
    }

    /// <summary>Reads bounded bytes from a pinned regular file without retaining external contents in diagnostics.</summary>
    internal static byte[] ReadBytes(string root, string relative, int maximum)
    {
        string path = PathInRoot(root, relative);
        using IDisposable parents = GuardParents(path);
        using FileStream stream = OpenChecked(path);
        if (stream.Length > maximum) { throw new InvalidDataException("A maintenance resource exceeds its limit."); }
        using MemoryStream bytes = new();
        byte[] buffer = new byte[16384];
        int count;
        while ((count = stream.Read(buffer)) != 0)
        {
            if (bytes.Length + count > maximum) { throw new InvalidDataException("A maintenance resource exceeds its limit."); }
            bytes.Write(buffer, 0, count);
        }
        return bytes.ToArray();
    }

    /// <summary>Keeps all ordinary ancestors open without delete sharing until the enclosed path operation ends.</summary>
    internal static IDisposable GuardParents(string path)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        List<string> ancestors = [];
        for (DirectoryInfo? current = new(directory!); current is not null; current = current.Parent) { ancestors.Add(current.FullName); }
        ancestors.Reverse();
        HandleGroup group = new();
        try
        {
            foreach (string ancestor in ancestors)
            {
                SafeFileHandle handle = CreateFile(ancestor, 0x80, 3, nint.Zero, 3, 0x02200000, nint.Zero);
                group.Handles.Add(handle);
                if (handle.IsInvalid || !GetFileInformationByHandle(handle, out FileInformation information)
                    || (information.Attributes & 0x410) != 0x10)
                {
                    throw new InvalidDataException("Maintenance ancestors must be ordinary directories.");
                }
            }
            return group;
        }
        catch { group.Dispose(); throw; }
    }

    /// <summary>Publishes a complete staged tree only into an absent fixed version directory.</summary>
    internal static void PublishDirectory(string root, string source, string destination)
    {
        string from = PathInRoot(root, source, requireFile: false);
        string to = PathInRoot(root, destination, requireFile: false);
        using IDisposable fromParents = GuardParents(from);
        using IDisposable toParents = GuardParents(to);
        if ((File.GetAttributes(from) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory
            || File.Exists(to) || Directory.Exists(to)) { throw new InvalidDataException("A staged version cannot replace an existing path."); }
        Directory.Move(from, to);
    }

    /// <summary>Atomically replaces one checked regular state file using an already durable fixed sibling.</summary>
    internal static void Replace(string root, string source, string destination, string expectedDestinationHash, string expectedSourceHash)
    {
        string from = PathInRoot(root, source);
        string to = PathInRoot(root, destination);
        using IDisposable fromParents = GuardParents(from);
        using IDisposable toParents = GuardParents(to);
        VerifiedFile current = ReadFile(root, destination, CancellationToken.None);
        if (current.Sha256 != expectedDestinationHash) { throw new MaintenanceException("plan_stale", "A state file changed before atomic replacement."); }
        VerifiedFile replacement = ReadFile(root, source, CancellationToken.None);
        if (replacement.Sha256 != expectedSourceHash)
        {
            throw new MaintenanceException("plan_stale", "A durable source changed before atomic replacement.");
        }
        MaintenanceTestHooks.At("replace_before_system_call:" + destination);
        File.Replace(from, to, null);
        VerifiedFile published = ReadFile(root, destination, CancellationToken.None);
        if (published.Sha256 != expectedSourceHash || published.Length != replacement.Length || published.Identity != replacement.Identity)
        {
            throw new MaintenanceException("plan_stale", "The replaced state file differs from its verified durable source.");
        }
    }

    /// <summary>Deletes a fixed bookkeeping file by verified handle, never following a substituted path.</summary>
    internal static void DeleteCurrent(string root, string relative)
    {
        if (!File.Exists(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)))) { return; }
        DeleteVerified(root, ReadFile(root, relative, CancellationToken.None), CancellationToken.None);
    }

    /// <summary>Returns a volume-GUID final directory name for physical containment comparisons across SUBST and short-path aliases.</summary>
    internal static unsafe string CanonicalDirectoryPath(string path)
    {
        string normalized = InstallationLease.ValidateRoot(path);
        using IDisposable parents = GuardParents(Path.Combine(normalized, "probe"));
        using SafeFileHandle handle = CreateFile(normalized, 0x80, 3, nint.Zero, 3, 0x02200000, nint.Zero);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out FileInformation information)
            || (information.Attributes & 0x410) != 0x10)
        {
            throw new InvalidDataException("A canonical maintenance directory must be ordinary and unlinked.");
        }
        char* buffer = stackalloc char[32768];
        uint count = GetFinalPathName(handle, buffer, 32768, 1);
        if (count is 0 or >= 32768) { throw new IOException("A final volume directory name could not be determined.", Marshal.GetLastPInvokeError()); }
        return new string(buffer, 0, (int)count).TrimEnd('\\');
    }

    /// <summary>Resolves an already checked directory handle using a volume GUID rather than a caller-controlled drive alias.</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial uint GetFinalPathName(SafeFileHandle handle, char* path, uint capacity, uint flags);

    /// <summary>Owns and deterministically releases the ordinary ancestor handles.</summary>
    private sealed class HandleGroup : IDisposable
    {
        internal List<SafeFileHandle> Handles { get; } = [];
        public void Dispose() { for (int index = Handles.Count - 1; index >= 0; index--) { Handles[index].Dispose(); } }
    }
}
