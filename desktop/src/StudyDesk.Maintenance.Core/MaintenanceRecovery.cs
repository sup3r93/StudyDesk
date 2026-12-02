using System.Security.Cryptography;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance;

/// <summary>Resolves only provable binary commit states; it never reads, downgrades or restores workspace data.</summary>
public static class MaintenanceRecovery
{
    /// <summary>Checks pending metadata under an exclusive lease and refuses unknown or inconsistent crash states.</summary>
    public static Task<RecoveryResult> RecoverAsync(string root, CancellationToken cancellationToken = default) =>
        Task.Run(() => Recover(root, cancellationToken), CancellationToken.None);

    private static RecoveryResult Recover(string root, CancellationToken cancellationToken)
    {
        using InstallationLease lease = InstallationLease.AcquireMaintenance(root);
        root = lease.InstallationRoot;
        if (!MaintenanceJournal.Sidecars.Any(path => Exists(root, path))) { return new RecoveryResult(RecoveryOutcome.None, false, ReadVersion(root)); }
        string? activeVersion = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            MaintenanceJournal journal = MaintenanceJournal.Read(root);
            journal.ValidateNextSibling(root);
            if (journal.Kind == "uninstall")
            {
                ValidateRemoval(root, journal);
                return new RecoveryResult(RecoveryOutcome.UninstallPending, true, ReadVersion(root));
            }
            VerifiedFile current = MaintenanceFileSystem.ReadFile(root, PackageLayout.ManifestPath, cancellationToken);
            InstallationSnapshot snapshot = InstallationSnapshot.Read(root, lease, permitUnknown: true, cancellationToken, allowPending: true);
            activeVersion = snapshot.Manifest.ActiveVersion;
            if (snapshot.Manifest.InstallationId != journal.InstallationId) { throw new InvalidDataException("The recovery installation identity changed."); }
            if (current.Sha256 == journal.BaselineSha256 && snapshot.Manifest.ActiveVersion == journal.FromVersion)
            {
                InstallManifest before = journal.ReadBefore(root);
                byte[] nextBytes = MaintenanceFileSystem.ReadBytes(root, MaintenanceJournal.NextPath, 2 * 1024 * 1024);
                if (Convert.ToHexString(SHA256.HashData(nextBytes)) != journal.NextSha256) { throw new InvalidDataException("The next snapshot digest changed."); }
                InstallManifest next = InstallManifest.Parse(nextBytes);
                ValidateUpdateInventory(journal, before, next);
                foreach (JournalFile file in journal.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string suffix = file.Path[("runtime/app/" + journal.ToVersion + "/").Length..];
                    foreach (string relative in new[] { file.Path, journal.StagingPath + "/app/" + suffix })
                    {
                        if (!Exists(root, relative)) { continue; }
                        VerifiedFile actual = MaintenanceFileSystem.ReadFile(root, relative, cancellationToken);
                        if (actual.Length != file.Length || actual.Sha256 != file.Sha256
                            || file.Index != 0 && actual.Identity != file.Verified.Identity)
                        {
                            throw new InvalidDataException("A rollback candidate changed after authenticated staging.");
                        }
                        MaintenanceFileSystem.DeleteVerified(root, actual, cancellationToken);
                    }
                }
                RemoveTreeDirectories(root, "runtime/app/" + journal.ToVersion, journal.Files.Select(file => file.Path));
                RemoveStagingDirectories(root, journal);
                if (Directory.Exists(Path.Combine(root, "runtime", "app", journal.ToVersion!))) { throw new InvalidDataException("Unknown files prevent binary rollback cleanup."); }
                MaintenanceJournal.Clear(root);
                return new RecoveryResult(RecoveryOutcome.UpdateRolledBackBeforeCommit, false, journal.FromVersion);
            }
            if (current.Sha256 == journal.NextSha256 && snapshot.Manifest.ActiveVersion == journal.ToVersion)
            {
                if (Exists(root, MaintenanceJournal.BeforePath)) { ValidateUpdateInventory(journal, journal.ReadBefore(root), snapshot.Manifest); }
                else { ValidateCommittedFiles(journal, snapshot.Manifest); }
                foreach (JournalFile file in journal.Files)
                {
                    VerifiedFile actual = MaintenanceFileSystem.ReadFile(root, file.Path, cancellationToken);
                    if (actual.Length != file.Length || actual.Sha256 != file.Sha256
                        || file.Index != 0 && actual.Identity != file.Verified.Identity)
                    {
                        throw new InvalidDataException("A committed binary differs from the durable journal.");
                    }
                }
                RemoveStagingDirectories(root, journal);
                MaintenanceJournal.Clear(root);
                return new RecoveryResult(RecoveryOutcome.UpdateCompletedAfterCommit, false, journal.ToVersion);
            }
            return new RecoveryResult(RecoveryOutcome.ManualInterventionRequired, true, activeVersion);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException
            or OperationCanceledException or ArgumentException or InvalidOperationException)
        {
            return new RecoveryResult(RecoveryOutcome.ManualInterventionRequired, true, activeVersion);
        }
    }

    internal static InstallManifest ValidateRemoval(string root, MaintenanceJournal journal)
    {
        if (journal.Kind != "uninstall") { throw new InvalidDataException("The pending operation is not a removal."); }
        InstallManifest before = journal.ReadBefore(root);
        JournalFile manifestFile = journal.Files.Single(file => file.Path == PackageLayout.ManifestPath);
        if (manifestFile.Sha256 != journal.BaselineSha256) { throw new InvalidDataException("The removal manifest digest is inconsistent."); }
        HashSet<string> expected = before.Files.Keys.Where(path => path is not (InstallationLease.RelativeLockPath or "Uninstaller.exe"))
            .Append(PackageLayout.ManifestPath).ToHashSet(StringComparer.Ordinal);
        if (!expected.SetEquals(journal.Files.Select(file => file.Path))) { throw new InvalidDataException("The removal journal does not exactly cover the baseline program files."); }
        if (Exists(root, PackageLayout.ManifestPath))
        {
            if (MaintenanceFileSystem.ReadFile(root, PackageLayout.ManifestPath, CancellationToken.None).Sha256 != journal.BaselineSha256)
            {
                throw new InvalidDataException("The active removal manifest changed.");
            }
        }
        foreach (string rootFile in PackageLayout.RootFiles(before.Profile))
        {
            if (journal.DeletedFiles.Contains(rootFile, StringComparer.Ordinal) || !Exists(root, rootFile)) { continue; }
            if (MaintenanceFileSystem.ReadFile(root, rootFile, CancellationToken.None).Sha256 != before.Files[rootFile])
            {
                throw new InvalidDataException("A protected root binary changed during removal.");
            }
        }
        return before;
    }

    private static void ValidateUpdateInventory(MaintenanceJournal journal, InstallManifest before, InstallManifest next)
    {
        ValidateCommittedFiles(journal, next);
        if (before.InstallationId != next.InstallationId || before.Profile != next.Profile
            || before.Files.Keys.Any(path => path.StartsWith("runtime/app/" + journal.ToVersion + "/", StringComparison.Ordinal)))
        {
            throw new InvalidDataException("The update snapshots do not describe an isolated new version.");
        }
        if (next.Files.Count != before.Files.Count + journal.Files.Count
            || before.Files.Any(pair => !next.Files.TryGetValue(pair.Key, out string? hash) || hash != pair.Value))
        {
            throw new InvalidDataException("The update changes a retained program file.");
        }
    }

    private static void ValidateCommittedFiles(MaintenanceJournal journal, InstallManifest next)
    {
        if (next.InstallationId != journal.InstallationId || next.ActiveVersion != journal.ToVersion
            || journal.Files.Any(file => !next.Files.TryGetValue(file.Path, out string? hash) || hash != file.Sha256)
            || !next.Files.Keys.Where(path => path.StartsWith("runtime/app/" + journal.ToVersion + "/", StringComparison.Ordinal))
                .ToHashSet(StringComparer.Ordinal).SetEquals(journal.Files.Select(file => file.Path)))
        {
            throw new InvalidDataException("The target snapshot differs from the authenticated journal inventory.");
        }
    }

    internal static void RemoveStagingDirectories(string root, MaintenanceJournal journal)
    {
        string prefix = "runtime/app/" + journal.ToVersion + "/";
        RemoveTreeDirectories(root, journal.StagingPath + "/app", journal.Files.Select(file => journal.StagingPath + "/app/" + file.Path[prefix.Length..]));
        RemoveIfEmpty(root, journal.StagingPath);
        if (Directory.Exists(Path.Combine(root, journal.StagingPath.Replace('/', Path.DirectorySeparatorChar))))
        {
            throw new InvalidDataException("Unknown staging files require manual review.");
        }
        RemoveIfEmpty(root, "runtime/staging");
    }

    internal static void RemoveTreeDirectories(string root, string boundary, IEnumerable<string> files)
    {
        foreach (string directory in files.SelectMany(InstallationSnapshot.ParentPaths)
            .Where(path => path == boundary || path.StartsWith(boundary + "/", StringComparison.Ordinal))
            .Append(boundary).Distinct(StringComparer.Ordinal).OrderByDescending(path => path.Count(character => character == '/')))
        {
            RemoveIfEmpty(root, directory);
        }
    }

    internal static void RemoveIfEmpty(string root, string relative)
    {
        if (Directory.Exists(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))))
        {
            MaintenanceFileSystem.RemoveEmptyDirectory(root, relative);
        }
    }

    internal static bool Exists(string root, string relative) => File.Exists(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)))
        || Directory.Exists(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string? ReadVersion(string root)
    {
        try { return InstallManifest.Parse(MaintenanceFileSystem.ReadBytes(root, PackageLayout.ManifestPath, 2 * 1024 * 1024)).ActiveVersion; }
        catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException) { return null; }
    }
}
