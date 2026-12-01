using System.Diagnostics;
using System.Security.Cryptography;

namespace StudyDesk.Launcher;

/// <summary>Describes one freshly validated fixed app launch, without executing it or reading workspace contents.</summary>
public sealed class LaunchPlan
{
    /// <summary>Retains only safe installation metadata and fixed, absolute executable paths.</summary>
    private LaunchPlan(string root, InstallManifest manifest, int filesChecked, long bytesHashed)
    {
        InstallationRoot = root;
        InstallationId = manifest.InstallationId;
        Profile = manifest.Profile;
        Version = manifest.ActiveVersion;
        AppDirectory = Path.Combine(root, "runtime", "app", Version);
        ExecutablePath = Path.Combine(AppDirectory, "StudyDesk.exe");
        FilesChecked = filesChecked;
        BytesHashed = bytesHashed;
    }

    /// <summary>Gets the ordinary, absolute installation directory selected by the entry executable.</summary>
    public string InstallationRoot { get; }
    /// <summary>Gets the nonsecret installation identity from the exact supported manifest.</summary>
    public Guid InstallationId { get; }
    /// <summary>Gets the declared temporary-development or final static layout profile.</summary>
    public string Profile { get; }
    /// <summary>Gets the safe active version segment.</summary>
    public string Version { get; }
    /// <summary>Gets the absolute app directory, independent of the caller's current directory.</summary>
    public string AppDirectory { get; }
    /// <summary>Gets the fixed absolute host path, never a manifest-supplied command.</summary>
    public string ExecutablePath { get; }
    /// <summary>Gets the number of exhaustively inventoried files whose hashes were checked.</summary>
    public int FilesChecked { get; }
    /// <summary>Gets the total bytes read while verifying package hashes.</summary>
    public long BytesHashed { get; }

    /// <summary>Checks the exact manifest, complete tree, paths, links, pinned assets and every file hash before planning a launch.</summary>
    /// <remarks>Requires a quiescent installation owned by the current user; it is not an atomic defense against same-user file replacement.</remarks>
    public static LaunchPlan Create(string installationDirectory, CancellationToken cancellationToken = default) =>
        CreateCore(installationDirectory, null, cancellationToken);

    /// <summary>Validates while an application or maintenance caller holds the matching gate, including an exclusive gate handle.</summary>
    public static LaunchPlan Create(string installationDirectory, InstallationLease lease, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return CreateCore(installationDirectory, lease, cancellationToken);
    }

    /// <summary>Uses one shared validation implementation while permitting a checked, already-owned empty gate handle.</summary>
    private static LaunchPlan CreateCore(string installationDirectory, InstallationLease? lease, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installationDirectory);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(installationDirectory)) { throw new InvalidDataException("The installation directory must be absolute."); }
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installationDirectory));
        lease?.VerifyFor(root);
        string[] pendingNames = ["maintenance-journal.json", "maintenance-journal.next.json",
            "maintenance-manifest-before.json", "maintenance-manifest-next.json"];
        if (pendingNames.Any(name => File.Exists(Path.Combine(root, "runtime", "state", name))))
        {
            throw new InvalidDataException("Pending maintenance requires explicit recovery before application startup.");
        }
        for (DirectoryInfo? parent = new(root); parent is not null; parent = parent.Parent)
        {
            if (!parent.Exists || parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException("The installation directory and its ancestors must be ordinary directories.");
            }
        }
        string manifestPath = Path.Combine(root, "runtime", "state", "install-manifest.json");
        CheckAncestorsAndFile(root, manifestPath);
        InstallManifest manifest = InstallManifest.Read(manifestPath);
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        HashSet<string> directories = new(StringComparer.Ordinal);
        HashSet<string> aliases = new(StringComparer.OrdinalIgnoreCase);
        Stack<string> pending = new();
        pending.Push(root);
        long totalBytes = 0;
        while (pending.TryPop(out string? directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (string path in Directory.EnumerateFileSystemEntries(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                string[] parts = PackageLayout.ValidateRelativePath(relative);
                if (!aliases.Add(relative)) { throw new InvalidDataException("The installation contains case-insensitive aliases."); }
                FileAttributes attributes = File.GetAttributes(path);
                if (attributes.HasFlag(FileAttributes.ReparsePoint)) { throw new InvalidDataException("Installation reparse points are forbidden."); }
                if (Path.GetFileName(path).Equals("d3dcompiler_47.dll", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The Windows-provided optional compiler must not be bundled.");
                }
                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    if (!PackageLayout.IsAllowedDirectory(parts) || directories.Count >= 1000) { throw new InvalidDataException("An installation directory is unapproved or exceeds its limit."); }
                    directories.Add(relative);
                    pending.Push(path);
                }
                else
                {
                    long length = new FileInfo(path).Length;
                    if (!PackageLayout.IsAllowedFile(parts, manifest.Profile)
                        || (relative == InstallationLease.RelativeLockPath ? length != 0 : length is < 1 or > 1073741824)
                        || files.Count >= 10000 || (totalBytes += length) > 4294967296)
                    {
                        throw new InvalidDataException("An installation file is unapproved, empty or exceeds its limit.");
                    }
                    files.Add(relative, path);
                }
            }
        }
        if (!manifest.Files.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(files.Keys.Where(path => path != PackageLayout.ManifestPath)))
        {
            throw new InvalidDataException("The installation inventory does not exactly cover its files.");
        }
        foreach (string required in PackageLayout.RootFiles(manifest.Profile).Append(InstallationLease.RelativeLockPath))
        {
            if (!files.ContainsKey(required)) { throw new InvalidDataException("A required visible installation file is missing."); }
        }
        string readme = InstallManifest.ReadText(files["README.md"], 1024 * 1024);
        if (!readme.Split('\n').Any(line => line.Trim() == "## English") || !readme.Split('\n').Any(line => line.Trim() == "## Italiano"))
        {
            throw new InvalidDataException("The installation README must contain English and Italian sections.");
        }
        string active = "runtime/app/" + manifest.ActiveVersion;
        if (!directories.Contains(active)) { throw new InvalidDataException("The selected app version is absent."); }
        foreach (string version in directories.Where(path => path.StartsWith("runtime/app/", StringComparison.Ordinal) && path.Split('/').Length == 3))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string prefix = version + "/";
            IEnumerable<string> required = PackageLayout.AppFiles.Concat(PackageLayout.Notices.Select(name => "ThirdParty/" + name))
                .Concat(["editor/index.html", "locales/en-US.pak", "locales/it.pak"]);
            if (required.Any(name => !files.ContainsKey(prefix + name))) { throw new InvalidDataException("A retained application version is incomplete."); }
            PackageLayout.CheckEditor(prefix, files);
        }
        foreach (string relative in files.Keys.Where(path => path.EndsWith(".exe", StringComparison.Ordinal)))
        {
            PackageLayout.CheckExecutable(files[relative]);
        }
        int checkedFiles = 0;
        long hashedBytes = 0;
        byte[] buffer = new byte[1024 * 1024];
        foreach ((string relative, string digest) in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CheckAncestorsAndFile(root, files[relative]);
            if (relative == InstallationLease.RelativeLockPath && lease is not null)
            {
                if (!lease.EmptyGateDigest(root).Equals(digest, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("The installation gate digest is invalid.");
                }
                checkedFiles++;
                continue;
            }
            using FileStream stream = File.OpenRead(files[relative]);
            NativeFileChecks.RequireSingleLink(stream.SafeFileHandle);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long length = 0;
            int count;
            while ((count = stream.Read(buffer)) != 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((length += count) > 1073741824) { throw new InvalidDataException("A file grew beyond its package limit."); }
                hash.AppendData(buffer, 0, count);
            }
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(digest, StringComparison.Ordinal))
            {
                throw new InvalidDataException("An installed file differs from its manifest digest.");
            }
            checkedFiles++;
            hashedBytes += length;
        }
        return new LaunchPlan(root, manifest, checkedFiles, hashedBytes);
    }

    /// <summary>Creates a shell-free child invocation with a fixed working directory and scrubbed .NET injection settings.</summary>
    public ProcessStartInfo CreateStartInfo()
    {
        ProcessStartInfo start = new(ExecutablePath)
        {
            UseShellExecute = false,
            WorkingDirectory = AppDirectory,
        };
        foreach (string key in start.Environment.Keys.ToArray())
        {
            if (key.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase) || key.StartsWith("CORECLR", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("COR_", StringComparison.OrdinalIgnoreCase) || key.StartsWith("COMPLUS_", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("COREHOST_", StringComparison.OrdinalIgnoreCase))
            {
                start.Environment.Remove(key);
            }
        }
        return start;
    }

    /// <summary>Rechecks lexical containment and all file ancestors without following a package reparse point intentionally.</summary>
    private static void CheckAncestorsAndFile(string root, string path)
    {
        string full = Path.GetFullPath(path);
        if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("An installation path escapes its root.");
        }
        FileAttributes fileAttributes = File.GetAttributes(full);
        if (fileAttributes.HasFlag(FileAttributes.ReparsePoint) || fileAttributes.HasFlag(FileAttributes.Directory))
        {
            throw new InvalidDataException("An installation file must be a regular, unlinked file.");
        }
        for (DirectoryInfo? parent = Directory.GetParent(full); parent is not null; parent = parent.Parent)
        {
            if (parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) { throw new InvalidDataException("Installation path ancestors must not be reparse points."); }
            if (parent.FullName.Equals(root, StringComparison.OrdinalIgnoreCase)) { break; }
        }
    }
}
