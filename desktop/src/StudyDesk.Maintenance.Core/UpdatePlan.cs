using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Security.Cryptography;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance;

/// <summary>Previews and atomically selects a complete authenticated binary version while retaining the previous version.</summary>
public sealed class UpdatePlan
{
    private readonly InstallationSnapshot _snapshot;
    private readonly SignedUpdateBundle _bundle;
    private readonly string _keyPath;
    private UpdatePlan(InstallationSnapshot snapshot, SignedUpdateBundle bundle, string keyPath)
    {
        _snapshot = snapshot;
        _bundle = bundle;
        _keyPath = keyPath;
        Files = new ReadOnlyCollection<MaintenanceFile>(bundle.Files.Select(file => new MaintenanceFile(
            "runtime/app/" + bundle.TargetVersion + "/" + file.RelativePath, file.Length, file.Sha256)).ToList());
    }

    /// <summary>Gets this reviewed preview's unique identity.</summary>
    public Guid PlanId { get; } = Guid.NewGuid();
    /// <summary>Gets the verified installation identity.</summary>
    public Guid InstallationId => _snapshot.Manifest.InstallationId;
    /// <summary>Gets the retained current binary version.</summary>
    public string CurrentVersion => _snapshot.Manifest.ActiveVersion;
    /// <summary>Gets the strictly newer authenticated target version.</summary>
    public string TargetVersion => _bundle.TargetVersion;
    /// <summary>Gets the independently pinned public SPKI fingerprint.</summary>
    public string KeyFingerprint => _bundle.KeyFingerprint;
    /// <summary>Gets the complete target app inventory, without root executable or data targets.</summary>
    public IReadOnlyList<MaintenanceFile> Files { get; }
    /// <summary>Gets the bounded uncompressed target size.</summary>
    public long TotalBytes => _bundle.TotalBytes;

    /// <summary>Verifies the installation and signed local ZIP without downloading, executing or changing any file.</summary>
    public static UpdatePlan Create(string root, string bundlePath, string keyFile, string expectedFingerprint,
        CancellationToken cancellationToken = default)
    {
        using InstallationLease lease = InstallationLease.AcquireApplication(root);
        LaunchPlan.Create(root, lease, cancellationToken);
        InstallationSnapshot snapshot = InstallationSnapshot.Read(root, lease, permitUnknown: false, cancellationToken);
        SignedUpdateBundle bundle = SignedUpdateBundle.Read(bundlePath, keyFile, expectedFingerprint, cancellationToken);
        if (VersionPolicy.Compare(bundle.TargetVersion, snapshot.Manifest.ActiveVersion) <= 0)
        {
            throw new MaintenanceException("bundle_invalid", "The target binary version must be strictly newer than the current version.");
        }
        string target = Path.Combine(snapshot.Root, "runtime", "app", bundle.TargetVersion);
        if (File.Exists(target) || Directory.Exists(target)) { throw new MaintenanceException("bundle_invalid", "The target binary version already exists."); }
        UpdatePlan plan = new(snapshot, bundle, Path.GetFullPath(keyFile));
        byte[] next = snapshot.NextManifest(bundle.TargetVersion, plan.Files);
        InstallManifest.Parse(next);
        if (snapshot.Files.Sum(file => file.Length) + plan.TotalBytes > MaintenanceFileSystem.MaximumTotalBytes)
        {
            throw new MaintenanceException("bundle_invalid", "Retained and new binaries exceed the installation byte limit.");
        }
        return plan;
    }

    /// <summary>Rechecks the exact preview under an exclusive lease and returns the actual durable commit state.</summary>
    public Task<UpdateResult> ApplyAsync(CancellationToken cancellationToken = default) => Task.Run(() => Apply(cancellationToken), CancellationToken.None);

    private UpdateResult Apply(CancellationToken cancellationToken)
    {
        using InstallationLease lease = InstallationLease.AcquireMaintenance(_snapshot.Root);
        cancellationToken.ThrowIfCancellationRequested();
        _snapshot.Recheck(lease, cancellationToken);
        _bundle.Recheck(_keyPath, cancellationToken);
        InstallationInUse.EnsureUnused(_snapshot.Files.Where(file => file.RelativePath.StartsWith("runtime/app/", StringComparison.Ordinal)
            && (file.RelativePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.RelativePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
            .Select(file => MaintenanceFileSystem.PathInRoot(_snapshot.Root, file.RelativePath)));
        byte[] next = _snapshot.NextManifest(TargetVersion, Files);
        string nextHash = Convert.ToHexString(SHA256.HashData(next));
        MaintenanceJournal journal = new(1, "StudyDesk", InstallationId, Guid.NewGuid(), "update", "prepared",
            _snapshot.ManifestFile.Sha256, nextHash, CurrentVersion, TargetVersion, PlanId,
            Files.Select(file => new JournalFile(file.RelativePath, file.Length, file.Sha256, 0, 0)).ToArray(), []);
        int written = 0;
        long bytes = 0;
        bool committed = false;
        try
        {
            journal.Begin(_snapshot.Root, _snapshot.ManifestBytes, next);
            MaintenanceTestHooks.At("update_prepared");
            string stage = journal.StagingPath + "/app";
            MaintenanceFileSystem.CreateDirectories(_snapshot.Root, stage);
            using (FileStream source = MaintenanceFileSystem.OpenExternal(_bundle.Path, MaintenanceFileSystem.MaximumTotalBytes + 16 * 1024 * 1024))
            {
                if (MaintenanceFileSystem.ReadIdentity(source.SafeFileHandle) != _bundle.SourceIdentity
                    || MaintenanceFileSystem.Hash(source, MaintenanceFileSystem.MaximumTotalBytes + 16 * 1024 * 1024, cancellationToken).Digest != _bundle.SourceHash)
                {
                    throw InstallationSnapshot.Stale();
                }
                source.Position = 0;
                using ZipArchive archive = new(source, ZipArchiveMode.Read, leaveOpen: true);
                foreach (BundleFile file in _bundle.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string relative = stage + "/" + file.RelativePath;
                    int separator = relative.LastIndexOf('/');
                    MaintenanceFileSystem.CreateDirectories(_snapshot.Root, relative[..separator]);
                    ZipArchiveEntry entry = archive.GetEntry("app/" + file.RelativePath)
                        ?? throw new InvalidDataException("An authenticated payload entry disappeared.");
                    MaintenanceFileSystem.WriteNew(_snapshot.Root, relative, output =>
                    {
                        using Stream input = entry.Open();
                        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        byte[] buffer = new byte[1024 * 1024];
                        long length = 0;
                        int count;
                        while ((count = input.Read(buffer)) != 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if ((length += count) > file.Length) { throw new InvalidDataException("An extracted payload exceeded its authenticated length."); }
                            output.Write(buffer, 0, count);
                            hash.AppendData(buffer, 0, count);
                        }
                        if (length != file.Length || Convert.ToHexString(hash.GetHashAndReset()) != file.Sha256)
                        {
                            throw new InvalidDataException("An extracted payload differs from its authenticated inventory.");
                        }
                    });
                    written++;
                    bytes += file.Length;
                }
            }
            Dictionary<string, string> staged = _bundle.Files.ToDictionary(file => "app/" + file.RelativePath,
                file => MaintenanceFileSystem.PathInRoot(_snapshot.Root, stage + "/" + file.RelativePath), StringComparer.Ordinal);
            InstallationSnapshot.ValidateApp("app/", staged);
            journal = journal with
            {
                Phase = "staged",
                Files = _bundle.Files.Select(file =>
                {
                    VerifiedFile verified = MaintenanceFileSystem.ReadFile(_snapshot.Root, stage + "/" + file.RelativePath, cancellationToken);
                    if (verified.Length != file.Length || verified.Sha256 != file.Sha256) { throw InstallationSnapshot.Stale(); }
                    return JournalFile.From(verified with { RelativePath = "runtime/app/" + TargetVersion + "/" + file.RelativePath });
                }).ToArray(),
            };
            journal.Save(_snapshot.Root);
            MaintenanceTestHooks.At("update_staged");
            VerifyOriginal(lease, cancellationToken);
            MaintenanceFileSystem.PublishDirectory(_snapshot.Root, stage, "runtime/app/" + TargetVersion);
            MaintenanceTestHooks.At("update_published");
            foreach (JournalFile file in journal.Files)
            {
                if (MaintenanceFileSystem.ReadFile(_snapshot.Root, file.Path, cancellationToken) != file.Verified) { throw InstallationSnapshot.Stale(); }
            }
            VerifyOriginal(lease, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            MaintenanceFileSystem.Replace(_snapshot.Root, MaintenanceJournal.NextPath, PackageLayout.ManifestPath, _snapshot.ManifestFile.Sha256, nextHash);
            if (MaintenanceFileSystem.ReadFile(_snapshot.Root, PackageLayout.ManifestPath, CancellationToken.None).Sha256 != nextHash)
            {
                throw InstallationSnapshot.Stale();
            }
            committed = true;
            MaintenanceTestHooks.At("update_committed");
            journal = journal with { Phase = "manifest_committed" };
            journal.Save(_snapshot.Root);
            foreach (VerifiedFile file in _snapshot.Files.Where(file => !file.RelativePath.Contains('/')))
            {
                if (MaintenanceFileSystem.ReadFile(_snapshot.Root, file.RelativePath, CancellationToken.None) != file) { throw InstallationSnapshot.Stale(); }
            }
            MaintenanceRecovery.RemoveStagingDirectories(_snapshot.Root, journal);
            MaintenanceJournal.Clear(_snapshot.Root);
            return new UpdateResult(true, false, CurrentVersion, TargetVersion, written, bytes);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException or System.Security.Cryptography.CryptographicException
            or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            if (!committed && File.Exists(Path.Combine(_snapshot.Root, PackageLayout.ManifestPath.Replace('/', Path.DirectorySeparatorChar))))
            {
                try { committed = MaintenanceFileSystem.ReadFile(_snapshot.Root, PackageLayout.ManifestPath, CancellationToken.None).Sha256 == nextHash; }
                catch (Exception readError) when (readError is IOException or InvalidDataException or UnauthorizedAccessException) { }
            }
            return new UpdateResult(committed, true, CurrentVersion, committed ? TargetVersion : CurrentVersion, written, bytes);
        }
    }

    private void VerifyOriginal(InstallationLease lease, CancellationToken cancellationToken)
    {
        lease.VerifyFor(_snapshot.Root, requireExclusive: true);
        if (MaintenanceFileSystem.ReadFile(_snapshot.Root, PackageLayout.ManifestPath, cancellationToken) != _snapshot.ManifestFile) { throw InstallationSnapshot.Stale(); }
        foreach (VerifiedFile file in _snapshot.Files)
        {
            if (MaintenanceFileSystem.ReadFile(_snapshot.Root, file.RelativePath, cancellationToken) != file) { throw InstallationSnapshot.Stale(); }
        }
    }
}

/// <summary>Exposes bounded crash boundaries only to the friend test assembly; production callers cannot replace safety checks.</summary>
internal static class MaintenanceTestHooks
{
    internal static Action<string>? Boundary { get; set; }
    internal static void At(string boundary) => Boundary?.Invoke(boundary);
}
