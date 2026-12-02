using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance;

/// <summary>Verifies the authorized inventory while reporting unknown personal paths without opening their contents.</summary>
internal sealed record InstallationSnapshot(string Root, InstallManifest Manifest, byte[] ManifestBytes,
    VerifiedFile ManifestFile, IReadOnlyList<VerifiedFile> Files, IReadOnlyList<string> UnknownFiles)
{
    internal static InstallationSnapshot Read(string root, InstallationLease lease, bool permitUnknown, CancellationToken cancellationToken, bool allowPending = false)
    {
        root = InstallationLease.ValidateRoot(root);
        lease.VerifyFor(root);
        if (!allowPending) { MaintenanceJournal.RequireNoPending(root); }
        VerifiedFile manifestFile = MaintenanceFileSystem.ReadFile(root, PackageLayout.ManifestPath, cancellationToken);
        byte[] bytes = MaintenanceFileSystem.ReadBytes(root, PackageLayout.ManifestPath, 2 * 1024 * 1024);
        InstallManifest manifest = InstallManifest.Parse(bytes);
        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) != manifestFile.Sha256) { throw Stale(); }
        List<VerifiedFile> files = [];
        long total = 0;
        foreach ((string relative, string digest) in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (relative == InstallationLease.RelativeLockPath)
            {
                if (lease.EmptyGateDigest(root) != digest) { throw new InvalidDataException("The installation gate digest is invalid."); }
                continue;
            }
            VerifiedFile file = MaintenanceFileSystem.ReadFile(root, relative, cancellationToken);
            if (file.Sha256 != digest || file.Length < 1 || (total += file.Length) > MaintenanceFileSystem.MaximumTotalBytes)
            {
                throw new InvalidDataException("An inventoried program file changed or exceeds its bounds.");
            }
            files.Add(file);
        }
        if (!manifest.Files.ContainsKey(InstallationLease.RelativeLockPath)
            || PackageLayout.RootFiles(manifest.Profile).Any(name => !manifest.Files.ContainsKey(name)))
        {
            throw new InvalidDataException("A required installation file is absent from its inventory.");
        }
        Dictionary<string, string> paths = files.ToDictionary(file => file.RelativePath,
            file => MaintenanceFileSystem.PathInRoot(root, file.RelativePath), StringComparer.Ordinal);
        string readme = new UTF8Encoding(false, true).GetString(MaintenanceFileSystem.ReadBytes(root, "README.md", 1024 * 1024));
        if (!readme.Split('\n').Any(line => line.Trim() == "## English") || !readme.Split('\n').Any(line => line.Trim() == "## Italiano"))
        {
            throw new InvalidDataException("The installation README must contain English and Italian sections.");
        }
        string[] versions = manifest.Files.Keys.Where(path => path.StartsWith("runtime/app/", StringComparison.Ordinal))
            .Select(path => path.Split('/')[2]).Distinct(StringComparer.Ordinal).ToArray();
        if (!versions.Contains(manifest.ActiveVersion, StringComparer.Ordinal)) { throw new InvalidDataException("The active app version is absent."); }
        foreach (string version in versions) { ValidateApp("runtime/app/" + version + "/", paths); }
        foreach (string path in paths.Values.Where(path => path.EndsWith(".exe", StringComparison.Ordinal)))
        {
            using IDisposable parents = MaintenanceFileSystem.GuardParents(path);
            PackageLayout.CheckExecutable(path);
        }
        List<string> unknown = FindUnknown(root, manifest.Files.Keys.Append(PackageLayout.ManifestPath));
        if (!permitUnknown && unknown.Count != 0) { throw new InvalidDataException("Unknown files prevent an exhaustive update preview."); }
        return new InstallationSnapshot(root, manifest, bytes, manifestFile,
            new ReadOnlyCollection<VerifiedFile>(files.OrderBy(file => file.RelativePath, StringComparer.Ordinal).ToList()), unknown.AsReadOnly());
    }

    /// <summary>Checks a complete app's pinned filenames, local editor references and inert PE identity before publication.</summary>
    internal static void ValidateApp(string prefix, IReadOnlyDictionary<string, string> paths)
    {
        IEnumerable<string> required = PackageLayout.AppFiles.Concat(PackageLayout.Notices.Select(name => "ThirdParty/" + name))
            .Concat(["editor/index.html", "locales/en-US.pak", "locales/it.pak"]);
        if (required.Any(name => !paths.ContainsKey(prefix + name))) { throw new InvalidDataException("An application version is incomplete."); }
        using IDisposable parents = MaintenanceFileSystem.GuardParents(paths[prefix + "editor/index.html"]);
        PackageLayout.CheckEditor(prefix, paths);
        foreach (string path in paths.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal) && pair.Key.EndsWith(".exe", StringComparison.Ordinal)).Select(pair => pair.Value))
        {
            using IDisposable executableParents = MaintenanceFileSystem.GuardParents(path);
            PackageLayout.CheckExecutable(path);
        }
    }

    /// <summary>Lists unknown paths without descending into unapproved directories or following reparse points.</summary>
    internal static List<string> FindUnknown(string root, IEnumerable<string> knownPaths)
    {
        HashSet<string> known = knownPaths.ToHashSet(StringComparer.Ordinal);
        HashSet<string> knownDirectories = known.SelectMany(path => ParentPaths(path)).ToHashSet(StringComparer.Ordinal);
        List<string> unknown = [];
        Stack<string> pending = new();
        pending.Push(root);
        int count = 0;
        while (pending.TryPop(out string? directory))
        {
            using IDisposable parents = MaintenanceFileSystem.GuardParents(Path.Combine(directory, "probe"));
            foreach (string path in Directory.EnumerateFileSystemEntries(directory))
            {
                if (++count > 12000) { throw new InvalidDataException("The installation path count exceeds its limit."); }
                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                FileAttributes attributes = File.GetAttributes(path);
                bool isDirectory = attributes.HasFlag(FileAttributes.Directory);
                if (known.Contains(relative))
                {
                    if (isDirectory || attributes.HasFlag(FileAttributes.ReparsePoint)) { throw new InvalidDataException("An inventoried path is not an ordinary file."); }
                }
                else if (knownDirectories.Contains(relative))
                {
                    if (!isDirectory || attributes.HasFlag(FileAttributes.ReparsePoint)) { throw new InvalidDataException("An inventoried ancestor is not an ordinary directory."); }
                    pending.Push(path);
                }
                else if (isDirectory && !attributes.HasFlag(FileAttributes.ReparsePoint)
                    && PackageLayout.IsAllowedDirectory(PackageLayout.ValidateRelativePath(relative))
                    && !Directory.EnumerateFileSystemEntries(path).Any()) { }
                else { unknown.Add(relative + (isDirectory ? "/" : "")); }
            }
        }
        return unknown.Order(StringComparer.Ordinal).ToList();
    }

    internal static IEnumerable<string> ParentPaths(string relative)
    {
        int separator = relative.LastIndexOf('/');
        while (separator > 0)
        {
            relative = relative[..separator];
            yield return relative;
            separator = relative.LastIndexOf('/');
        }
    }

    internal byte[] NextManifest(string version, IEnumerable<MaintenanceFile> additions) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        formatVersion = 1,
        applicationId = "StudyDesk",
        installationId = Manifest.InstallationId.ToString("D"),
        profile = Manifest.Profile,
        activeVersion = version,
        files = Manifest.Files.Select(pair => new { path = pair.Key, sha256 = pair.Value })
            .Concat(additions.Select(file => new { path = file.RelativePath, sha256 = file.Sha256 })).OrderBy(file => file.path, StringComparer.Ordinal),
    });

    internal void Recheck(InstallationLease lease, CancellationToken cancellationToken)
    {
        InstallationSnapshot current = Read(Root, lease, permitUnknown: true, cancellationToken);
        if (current.ManifestFile != ManifestFile || current.Manifest.InstallationId != Manifest.InstallationId
            || !current.Files.SequenceEqual(Files) || !current.UnknownFiles.SequenceEqual(UnknownFiles)) { throw Stale(); }
    }

    internal static MaintenanceException Stale() => new("plan_stale", "The installation changed after maintenance preview.");
}
