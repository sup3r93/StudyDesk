using System.Security.Cryptography;
using StudyDesk.Maintenance;

namespace StudyDesk.Backup;

/// <summary>Owns only newly created private files and removes them by verified handle without recursive deletion.</summary>
internal sealed class OwnedBackupDirectory
{
    private readonly Dictionary<string, VerifiedFile> owned = new(StringComparer.Ordinal);
    internal OwnedBackupDirectory(string parent)
    {
        Parent = parent;
        Name = ".studydesk-backup-" + Guid.NewGuid().ToString("D");
        Path = BackupPrivacy.CreatePrivateDirectory(parent, Name);
    }
    internal string Parent { get; }
    internal string Name { get; }
    internal string Path { get; }

    internal void Write(string relative, Action<FileStream> writer, long maximum = BackupLimits.Database)
    {
        int separator = relative.LastIndexOf('/');
        if (separator > 0) { MaintenanceFileSystem.CreateDirectories(Path, relative[..separator]); }
        MaintenanceFileSystem.WriteNew(Path, relative, (stream, identity) =>
        {
            owned.Add(relative, new VerifiedFile(relative, 0, Convert.ToHexString(SHA256.HashData(ReadOnlySpan<byte>.Empty)), identity));
            writer(stream);
        });
        Refresh(relative, maximum);
    }

    internal VerifiedFile Refresh(string relative, long maximum = BackupLimits.Database)
    {
        string full = MaintenanceFileSystem.PathInRoot(Path, relative);
        using FileStream input = MaintenanceFileSystem.OpenChecked(full);
        FileIdentity identity = MaintenanceFileSystem.ReadIdentity(input.SafeFileHandle);
        if (!owned.TryGetValue(relative, out VerifiedFile? original) || original.Identity != identity)
        { throw new BackupException("owned_file_changed", "A newly owned staging file was substituted."); }
        (string hash, long length) = MaintenanceFileSystem.Hash(input, maximum, CancellationToken.None);
        VerifiedFile file = new(relative, length, hash, identity);
        owned[relative] = file;
        return file;
    }

    internal VerifiedFile Get(string relative) => owned[relative];

    internal bool Cleanup()
    {
        bool clean = true;
        foreach (VerifiedFile file in owned.Values.Reverse())
        {
            string full = System.IO.Path.Combine(Path, file.RelativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (!File.Exists(full)) { if (System.IO.Directory.Exists(full)) { clean = false; } continue; }
            try { MaintenanceFileSystem.DeleteVerified(Path, file, Math.Max(BackupLimits.Database, file.Length), CancellationToken.None); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { clean = false; }
        }
        foreach (string directory in owned.Keys.SelectMany(Parents).Distinct(StringComparer.Ordinal).OrderByDescending(value => value.Count(character => character == '/')))
        {
            try
            {
                if (System.IO.Directory.Exists(System.IO.Path.Combine(Path, directory.Replace('/', System.IO.Path.DirectorySeparatorChar))))
                { clean &= MaintenanceFileSystem.RemoveEmptyDirectory(Path, directory); }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { clean = false; }
        }
        try { clean &= MaintenanceFileSystem.RemoveEmptyDirectory(Parent, Name); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { clean = false; }
        return clean && !System.IO.Directory.Exists(Path);
    }

    private static IEnumerable<string> Parents(string relative)
    {
        int separator;
        while ((separator = relative.LastIndexOf('/')) > 0) { relative = relative[..separator]; yield return relative; }
    }
}

/// <summary>Captures an exact regular input handle identity and bounded bytes without exposing personal data.</summary>
internal sealed record BackupInput(string Path, FileIdentity Identity, long Length, string Sha256)
{
    internal static BackupInput Read(string path, long maximum, CancellationToken cancellationToken) =>
        Read(path, maximum, allowEmpty: false, cancellationToken);

    internal static BackupInput Read(string path, long maximum, bool allowEmpty, CancellationToken cancellationToken)
    {
        BackupPrivacy.File(path);
        using FileStream input = MaintenanceFileSystem.OpenChecked(path);
        if (input.Length > maximum || !allowEmpty && input.Length == 0)
        { throw new BackupException("limit_exceeded", "A selected source exceeds its bounded file profile."); }
        FileIdentity identity = MaintenanceFileSystem.ReadIdentity(input.SafeFileHandle);
        (string hash, long length) = MaintenanceFileSystem.Hash(input, maximum, cancellationToken);
        return new BackupInput(System.IO.Path.GetFullPath(path), identity, length, hash);
    }
    internal void Recheck(long maximum, CancellationToken cancellationToken)
    {
        if (Read(Path, maximum, cancellationToken) != this) { throw new BackupException("plan_stale", "A selected input changed after preview."); }
    }
}

/// <summary>Provides internal deterministic mutation boundaries without replacing production validation.</summary>
internal static class BackupTestHooks
{
    internal static Action<string, string?>? Boundary { get; set; }
    internal static void At(string name, string? path = null) => Boundary?.Invoke(name, path);
}
