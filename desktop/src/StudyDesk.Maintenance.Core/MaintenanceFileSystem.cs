using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance;

/// <summary>Identifies one actual Windows file rather than trusting a reusable path alone.</summary>
internal readonly record struct FileIdentity(uint Volume, ulong Index);

/// <summary>Captures verified immutable file bytes and identity for a reviewed maintenance plan.</summary>
internal sealed record VerifiedFile(string RelativePath, long Length, string Sha256, FileIdentity Identity)
{
    /// <summary>Provides only nonsecret program-file preview metadata.</summary>
    internal MaintenanceFile Preview => new(RelativePath, Length, Sha256);
}

/// <summary>Bounds package I/O and removes only verified file handles, without recursive deletion or workspace access.</summary>
internal static partial class MaintenanceFileSystem
{
    internal const long MaximumFileBytes = 1024L * 1024 * 1024;
    internal const long MaximumTotalBytes = 4 * MaximumFileBytes;

    /// <summary>Validates a contained lexical path and every existing ancestor before use.</summary>
    internal static string PathInRoot(string root, string relative, bool requireFile = true)
    {
        PackageLayout.ValidateRelativePath(relative);
        string normalized = InstallationLease.ValidateRoot(root);
        string full = Path.GetFullPath(Path.Combine(normalized, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(normalized + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("A maintenance path escapes its installation.");
        }
        for (DirectoryInfo? parent = Directory.GetParent(full); parent is not null; parent = parent.Parent)
        {
            if (!parent.Exists || parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException("Maintenance ancestors must be ordinary directories.");
            }
            if (parent.FullName.Equals(normalized, StringComparison.OrdinalIgnoreCase)) { break; }
        }
        if (requireFile)
        {
            FileAttributes attributes = File.GetAttributes(full);
            if (attributes.HasFlag(FileAttributes.ReparsePoint) || attributes.HasFlag(FileAttributes.Directory))
            {
                throw new InvalidDataException("A maintenance file is not an ordinary regular file.");
            }
        }
        return full;
    }

    /// <summary>Opens a public-key or bundle input selected explicitly by the caller, never a path from archive metadata.</summary>
    internal static FileStream OpenExternal(string path, long maximum)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path)) { throw new InvalidDataException("Maintenance input paths must be absolute."); }
        string full = Path.GetFullPath(path);
        InstallationLease.ValidateRoot(Path.GetDirectoryName(full)!);
        FileAttributes attributes = File.GetAttributes(full);
        if (attributes.HasFlag(FileAttributes.ReparsePoint) || attributes.HasFlag(FileAttributes.Directory))
        {
            throw new InvalidDataException("A maintenance input must be a regular file.");
        }
        FileStream stream = OpenChecked(full);
        try
        {
            ReadIdentity(stream.SafeFileHandle);
            if (stream.Length < 1 || stream.Length > maximum) { throw new InvalidDataException("A maintenance input exceeds its bounds."); }
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Hashes one actual package file and records the live handle identity for later comparison.</summary>
    internal static VerifiedFile ReadFile(string root, string relative, CancellationToken cancellationToken)
    {
        string path = PathInRoot(root, relative);
        using IDisposable parents = GuardParents(path);
        using FileStream stream = OpenChecked(path);
        FileIdentity identity = ReadIdentity(stream.SafeFileHandle);
        (string digest, long length) = Hash(stream, MaximumFileBytes, cancellationToken);
        return new VerifiedFile(relative, length, digest, identity);
    }

    /// <summary>Hashes a bounded stream from the beginning while respecting cancellation at every chunk.</summary>
    internal static (string Digest, long Length) Hash(Stream stream, long maximum, CancellationToken cancellationToken)
    {
        if (stream.CanSeek) { stream.Position = 0; }
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[1024 * 1024];
        long length = 0;
        int count;
        while ((count = stream.Read(buffer)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((length += count) > maximum) { throw new InvalidDataException("A maintenance file exceeds its byte limit."); }
            hash.AppendData(buffer, 0, count);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return (Convert.ToHexString(hash.GetHashAndReset()), length);
    }

    /// <summary>Creates only ordinary directories below a checked root, refusing any existing reparse ancestor.</summary>
    internal static void CreateDirectories(string root, string relative)
    {
        string current = InstallationLease.ValidateRoot(root);
        foreach (string part in PackageLayout.ValidateRelativePath(relative))
        {
            current = Path.Combine(current, part);
            if (File.Exists(current)) { throw new InvalidDataException("A maintenance directory collides with a file."); }
            using IDisposable parents = GuardParents(current);
            if (!Directory.Exists(current)) { Directory.CreateDirectory(current); }
            if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException("A maintenance directory is a reparse point.");
            }
        }
    }

    /// <summary>Writes only a new file and keeps partial bytes delete-pending on its own handle until durable completion.</summary>
    internal static void WriteNew(string root, string relative, Action<FileStream> writer) =>
        WriteNew(root, relative, (stream, _) => writer(stream));

    /// <summary>Passes the owned regular-file identity captured before delete-pending reduces its visible link count.</summary>
    internal static void WriteNew(string root, string relative, Action<FileStream, FileIdentity> writer)
    {
        string path = PathInRoot(root, relative, requireFile: false);
        using IDisposable parents = GuardParents(path);
        using SafeFileHandle handle = CreateFile(path, 0xc0010000, 0, nint.Zero, 1, 0x00200000, nint.Zero);
        if (handle.IsInvalid) { throw new IOException("A new maintenance file could not be created.", Marshal.GetLastPInvokeError()); }
        FileIdentity identity = ReadIdentity(handle);
        SetDeletePending(handle, true);
        using FileStream stream = new(handle, FileAccess.ReadWrite);
        writer(stream, identity);
        stream.Flush(flushToDisk: true);
        SetDeletePending(handle, false);
    }

    /// <summary>Deletes only the currently opened verified file, rejecting replacements, links and changed bytes.</summary>
    internal static void DeleteVerified(string root, VerifiedFile expected, CancellationToken cancellationToken) =>
        DeleteVerified(root, expected, MaximumFileBytes, cancellationToken);

    /// <summary>Deletes an owned verified file with a separately bounded backup-archive hash profile.</summary>
    internal static void DeleteVerified(string root, VerifiedFile expected, long maximumBytes, CancellationToken cancellationToken)
    {
        if (maximumBytes < 1 || maximumBytes > 3 * MaximumFileBytes + 16 * 1024 * 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        }
        string path = PathInRoot(root, expected.RelativePath);
        using IDisposable parents = GuardParents(path);
        using SafeFileHandle handle = CreateFile(path, 0x80010000, 0, nint.Zero, 3, 0x00200000, nint.Zero);
        if (handle.IsInvalid) { throw new IOException("A verified program file could not be opened for removal.", Marshal.GetLastPInvokeError()); }
        FileIdentity identity = ReadIdentity(handle);
        using FileStream stream = new(handle, FileAccess.Read);
        (string digest, long length) = Hash(stream, maximumBytes, cancellationToken);
        if (identity != expected.Identity || length != expected.Length || !digest.Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new MaintenanceException("plan_stale", "A previewed program file changed before removal.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        SetDeletePending(handle, true);
    }

    /// <summary>Removes a known empty directory only; it never recursively erases a tree or follows a link.</summary>
    internal static bool RemoveEmptyDirectory(string root, string relative)
    {
        string path = PathInRoot(root, relative, requireFile: false);
        if (!Directory.Exists(path)) { return true; }
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) { return false; }
        try
        {
            using IDisposable parents = GuardParents(path);
            Directory.Delete(path, recursive: false);
            return true;
        }
        catch (IOException) { return false; }
    }

    /// <summary>Returns identity only for a regular, single-link Windows file.</summary>
    internal static FileIdentity ReadIdentity(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out FileInformation information)
            || information.NumberOfLinks != 1 || (information.Attributes & 0x410) != 0)
        {
            throw new InvalidDataException("A maintenance file is linked, nonregular or cannot be identified.");
        }
        return new FileIdentity(information.VolumeSerial, ((ulong)information.IndexHigh << 32) | information.IndexLow);
    }

    /// <summary>Marks only the owned file handle for removal or clears that mark after a complete durable new write.</summary>
    private static unsafe void SetDeletePending(SafeFileHandle handle, bool pending)
    {
        byte value = pending ? (byte)1 : (byte)0;
        if (!SetFileInformationByHandle(handle, 4, &value, 1))
        {
            throw new IOException("The owned maintenance file disposition could not be set.", Marshal.GetLastPInvokeError());
        }
    }

    /// <summary>Matches the Win32 regular-file identity layout.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public uint CreationLow;
        public uint CreationHigh;
        public uint AccessLow;
        public uint AccessHigh;
        public uint WriteLow;
        public uint WriteHigh;
        public uint VolumeSerial;
        public uint SizeHigh;
        public uint SizeLow;
        public uint NumberOfLinks;
        public uint IndexHigh;
        public uint IndexLow;
    }

    /// <summary>Opens an exact Windows file path through System32 with explicit access, sharing and reparse behavior.</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

    /// <summary>Reads regular-file identity from the system library only.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

    /// <summary>Applies FILE_DISPOSITION_INFO to the verified handle instead of a reusable path.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, void* information, uint size);
}
