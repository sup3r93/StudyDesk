using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace StudyDesk.Launcher;

/// <summary>Checks Windows file identity through the system library without loading app-local native modules.</summary>
internal static partial class NativeFileChecks
{
    /// <summary>Rejects file aliases before trusting a package hash as one installed file.</summary>
    internal static void RequireSingleLink(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out FileInformation information) || information.NumberOfLinks != 1 || (information.FileAttributes & 0x410) != 0)
        {
            throw new InvalidDataException("An installation file has aliases or its link identity could not be checked.");
        }
    }

    /// <summary>Opens the live empty gate without following a final-component reparse point.</summary>
    internal static FileStream OpenGate(string path, bool exclusive)
    {
        SafeFileHandle handle = CreateFile(path, 0x80000000, exclusive ? 0u : 1u, nint.Zero, 3, 0x00200000, nint.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new IOException("The installation gate could not be opened.", error);
        }
        try
        {
            RequireSingleLink(handle);
            return new FileStream(handle, FileAccess.Read);
        }
        catch { handle.Dispose(); throw; }
    }

    /// <summary>Opens only an existing exact gate through System32 with explicit sharing and no-follow behavior.</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

    /// <summary>Matches the Windows BY_HANDLE_FILE_INFORMATION layout used only for link-count inspection.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint FileAttributes;
        public uint CreationTimeLow;
        public uint CreationTimeHigh;
        public uint LastAccessTimeLow;
        public uint LastAccessTimeHigh;
        public uint LastWriteTimeLow;
        public uint LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    /// <summary>Reads link identity from kernel32 in System32 exclusively, never the caller's current directory.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);
}
