using System.Security.Cryptography;

namespace StudyDesk.Launcher;

/// <summary>Signals that a cooperating app or maintenance process currently owns the installation gate.</summary>
public sealed class InstallationBusyException : IOException
{
    /// <summary>Creates a content-free busy result without leaking a package or workspace path.</summary>
    public InstallationBusyException() : base("The installation is in use by an application or maintenance operation.") { }
}

/// <summary>Holds an ordinary fixed gate file across threads and processes without elevation or an editable lock payload.</summary>
public sealed class InstallationLease : IDisposable
{
    /// <summary>Names the only package file allowed to be empty.</summary>
    public const string RelativeLockPath = "runtime/state/installation.lock";
    private readonly FileStream _stream;
    private bool _disposed;

    /// <summary>Owns a checked gate handle until application exit or completion of exclusive maintenance.</summary>
    private InstallationLease(string root, bool exclusive, FileStream stream)
    {
        InstallationRoot = root;
        IsExclusive = exclusive;
        _stream = stream;
    }

    /// <summary>Gets the normalized absolute installation whose gate is held.</summary>
    public string InstallationRoot { get; }
    /// <summary>Gets whether this handle excludes both app readers and other maintenance operations.</summary>
    public bool IsExclusive { get; }

    /// <summary>Acquires an existing empty installation gate for the full application lifetime, allowing other app readers.</summary>
    public static InstallationLease AcquireApplication(string root) => Acquire(root, exclusive: false);

    /// <summary>Acquires an existing empty gate exclusively, failing immediately when the installation is in use.</summary>
    public static InstallationLease AcquireMaintenance(string root) => Acquire(root, exclusive: true);

    /// <summary>Opens only the fixed, existing lock path; never creates an uninventoried gate or follows a reparse point.</summary>
    private static InstallationLease Acquire(string root, bool exclusive)
    {
        string normalized = ValidateRoot(root);
        string lockPath = Path.Combine(normalized, "runtime", "state", "installation.lock");
        for (DirectoryInfo? parent = Directory.GetParent(lockPath); parent is not null; parent = parent.Parent)
        {
            if (!parent.Exists || parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException("Installation gate ancestors must be ordinary directories.");
            }
            if (parent.FullName.Equals(normalized, StringComparison.OrdinalIgnoreCase)) { break; }
        }
        FileAttributes attributes = File.GetAttributes(lockPath);
        if (attributes.HasFlag(FileAttributes.Directory) || attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException("The installation gate must be an ordinary file.");
        }
        FileStream stream;
        try
        {
            stream = NativeFileChecks.OpenGate(lockPath, exclusive);
        }
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
        {
            throw new InstallationBusyException();
        }
        try
        {
            NativeFileChecks.RequireSingleLink(stream.SafeFileHandle);
            if (stream.Length != 0) { throw new InvalidDataException("The installation gate must remain empty."); }
            return new InstallationLease(normalized, exclusive, stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Normalizes the root while rejecting linked or missing ancestors before any gate is opened.</summary>
    internal static string ValidateRoot(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (!Path.IsPathFullyQualified(root)) { throw new InvalidDataException("The installation directory must be absolute."); }
        string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        for (DirectoryInfo? parent = new(normalized); parent is not null; parent = parent.Parent)
        {
            if (!parent.Exists || parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException("The installation directory and ancestors must be ordinary directories.");
            }
        }
        return normalized;
    }

    /// <summary>Checks ownership and the live handle so an unrelated or disposed lease cannot bypass gate validation.</summary>
    internal void VerifyFor(string root, bool requireExclusive = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!InstallationRoot.Equals(ValidateRoot(root), StringComparison.OrdinalIgnoreCase) || (requireExclusive && !IsExclusive))
        {
            throw new InvalidDataException("The installation lease does not match the requested operation.");
        }
        NativeFileChecks.RequireSingleLink(_stream.SafeFileHandle);
        if (_stream.Length != 0) { throw new InvalidDataException("The installation gate is no longer empty."); }
    }

    /// <summary>Verifies the already-owned gate handle rather than reopening a file held with FileShare.None.</summary>
    internal string EmptyGateDigest(string root)
    {
        VerifyFor(root);
        return Convert.ToHexString(SHA256.HashData(ReadOnlySpan<byte>.Empty));
    }

    /// <summary>Releases this one gate without deleting or changing the inventoried gate file.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _stream.Dispose();
    }
}
