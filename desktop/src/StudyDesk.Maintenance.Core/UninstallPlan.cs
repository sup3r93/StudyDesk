using System.Collections.ObjectModel;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance;

/// <summary>Removes only inventoried unchanged program files, preserving personal paths and the running uninstaller.</summary>
public sealed class UninstallPlan
{
    private readonly string _root;
    private readonly InstallationSnapshot? _snapshot;
    private readonly MaintenanceJournal? _resumeJournal;
    private readonly VerifiedFile? _journalFile;
    private readonly IReadOnlyList<VerifiedFile> _files;
    private UninstallPlan(string root, Guid installationId, IReadOnlyList<VerifiedFile> files, IReadOnlyList<string> unknown,
        InstallationSnapshot? snapshot, MaintenanceJournal? resumeJournal, VerifiedFile? journalFile)
    {
        _root = root;
        InstallationId = installationId;
        _files = files;
        _snapshot = snapshot;
        _resumeJournal = resumeJournal;
        _journalFile = journalFile;
        FilesToDelete = new ReadOnlyCollection<MaintenanceFile>(files.Select(file => file.Preview).ToList());
        PreservedUnknownFiles = new ReadOnlyCollection<string>(unknown.ToList());
        ProtectedSelfFiles = Array.AsReadOnly(new[] { "Uninstaller.exe", InstallationLease.RelativeLockPath });
    }

    /// <summary>Gets the identity of this explicit removal preview.</summary>
    public Guid PlanId { get; } = Guid.NewGuid();
    /// <summary>Gets the verified installation identity.</summary>
    public Guid InstallationId { get; }
    /// <summary>Gets only files whose path, identity, size and digest were verified for removal.</summary>
    public IReadOnlyList<MaintenanceFile> FilesToDelete { get; }
    /// <summary>Gets unknown paths that will be preserved without reading their contents.</summary>
    public IReadOnlyList<string> PreservedUnknownFiles { get; }
    /// <summary>Gets explicitly retained self and live gate paths.</summary>
    public IReadOnlyList<string> ProtectedSelfFiles { get; }
    /// <summary>Gets the total bytes eligible for reviewed removal.</summary>
    public long TotalBytes => FilesToDelete.Sum(file => file.Length);

    /// <summary>Builds a removal preview or an explicit continuation of a verified pending removal.</summary>
    public static UninstallPlan Create(string root, CancellationToken cancellationToken = default)
    {
        using InstallationLease lease = InstallationLease.AcquireApplication(root);
        root = lease.InstallationRoot;
        cancellationToken.ThrowIfCancellationRequested();
        if (!MaintenanceJournal.Sidecars.Any(path => MaintenanceRecovery.Exists(root, path)))
        {
            InstallationSnapshot snapshot = InstallationSnapshot.Read(root, lease, permitUnknown: true, cancellationToken);
            if (snapshot.Manifest.Profile != "final" || !snapshot.Manifest.Files.ContainsKey("Uninstaller.exe"))
            {
                throw new InvalidDataException("Removal requires a complete final-profile installation.");
            }
            List<VerifiedFile> files = snapshot.Files.Where(file => file.RelativePath != "Uninstaller.exe")
                .OrderBy(file => file.RelativePath, StringComparer.Ordinal).Append(snapshot.ManifestFile).ToList();
            return new UninstallPlan(root, snapshot.Manifest.InstallationId, files.AsReadOnly(), snapshot.UnknownFiles, snapshot, null, null);
        }
        MaintenanceJournal journal = MaintenanceJournal.Read(root);
        journal.ValidateNextSibling(root);
        InstallManifest before = MaintenanceRecovery.ValidateRemoval(root, journal);
        List<VerifiedFile> remaining = [];
        foreach (JournalFile expected in journal.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!MaintenanceRecovery.Exists(root, expected.Path)) { continue; }
            VerifiedFile actual = MaintenanceFileSystem.ReadFile(root, expected.Path, cancellationToken);
            if (journal.DeletedFiles.Contains(expected.Path, StringComparer.Ordinal) || actual != expected.Verified) { throw InstallationSnapshot.Stale(); }
            remaining.Add(actual);
        }
        List<string> unknown = InstallationSnapshot.FindUnknown(root, before.Files.Keys.Append(PackageLayout.ManifestPath).Concat(MaintenanceJournal.Sidecars));
        return new UninstallPlan(root, before.InstallationId,
            remaining.OrderBy(file => file.RelativePath == PackageLayout.ManifestPath ? 1 : 0).ThenBy(file => file.RelativePath, StringComparer.Ordinal).ToList().AsReadOnly(),
            unknown.AsReadOnly(), null, journal, MaintenanceFileSystem.ReadFile(root, MaintenanceJournal.JournalPath, cancellationToken));
    }

    /// <summary>Rechecks the preview exclusively and journals every verified file removal without recursive deletion.</summary>
    public Task<UninstallResult> ApplyAsync(CancellationToken cancellationToken = default) => Task.Run(() => Apply(cancellationToken), CancellationToken.None);

    private UninstallResult Apply(CancellationToken cancellationToken)
    {
        using InstallationLease lease = InstallationLease.AcquireMaintenance(_root);
        if (cancellationToken.IsCancellationRequested) { return Result(0, _resumeJournal is not null, true); }
        MaintenanceJournal journal;
        if (_snapshot is not null)
        {
            _snapshot.Recheck(lease, cancellationToken);
            journal = new MaintenanceJournal(1, "StudyDesk", InstallationId, Guid.NewGuid(), "uninstall", "removing",
                _snapshot.ManifestFile.Sha256, null, _snapshot.Manifest.ActiveVersion, null, PlanId,
                _files.Select(JournalFile.From).ToArray(), []);
        }
        else
        {
            journal = _resumeJournal!;
            if (MaintenanceFileSystem.ReadFile(_root, MaintenanceJournal.JournalPath, cancellationToken) != _journalFile) { throw InstallationSnapshot.Stale(); }
            MaintenanceRecovery.ValidateRemoval(_root, journal);
            foreach (VerifiedFile file in _files)
            {
                if (MaintenanceFileSystem.ReadFile(_root, file.RelativePath, cancellationToken) != file) { throw InstallationSnapshot.Stale(); }
            }
            foreach (JournalFile expected in journal.Files.Where(file => !_files.Any(current => current.RelativePath == file.Path)))
            {
                if (MaintenanceRecovery.Exists(_root, expected.Path)) { throw InstallationSnapshot.Stale(); }
            }
            journal = journal with { DeletedFiles = journal.Files.Where(file => !MaintenanceRecovery.Exists(_root, file.Path)).Select(file => file.Path).ToArray() };
        }
        string[] appBinaries = _files.Where(file => file.RelativePath.StartsWith("runtime/app/", StringComparison.Ordinal)
            && (file.RelativePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.RelativePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
            .Select(file => MaintenanceFileSystem.PathInRoot(_root, file.RelativePath)).ToArray();
        if (appBinaries.Length != 0) { InstallationInUse.EnsureUnused(appBinaries); }
        int deleted = 0;
        try
        {
            if (_snapshot is not null) { journal.Begin(_root, _snapshot.ManifestBytes, null); }
            else
            {
                MaintenanceFileSystem.DeleteCurrent(_root, MaintenanceJournal.JournalNextPath);
                journal.Save(_root);
            }
            MaintenanceTestHooks.At("uninstall_prepared");
            foreach (VerifiedFile file in _files)
            {
                if (cancellationToken.IsCancellationRequested) { return Result(deleted, true, true); }
                MaintenanceFileSystem.DeleteVerified(_root, file, cancellationToken);
                deleted++;
                MaintenanceTestHooks.At("uninstall_deleted");
                journal = journal with { DeletedFiles = journal.DeletedFiles.Append(file.RelativePath).ToArray() };
                journal.Save(_root);
            }
            MaintenanceJournal.Clear(_root);
            foreach (string version in journal.Files.Where(file => file.Path.StartsWith("runtime/app/", StringComparison.Ordinal))
                .Select(file => file.Path.Split('/')[2]).Distinct(StringComparer.Ordinal))
            {
                MaintenanceRecovery.RemoveTreeDirectories(_root, "runtime/app/" + version, journal.Files.Select(file => file.Path));
            }
            MaintenanceRecovery.RemoveIfEmpty(_root, "runtime/app");
            MaintenanceRecovery.RemoveIfEmpty(_root, "runtime/tools");
            return Result(deleted, false, cancellationToken.IsCancellationRequested);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException)
        {
            return Result(deleted, true, cancellationToken.IsCancellationRequested);
        }
    }

    private UninstallResult Result(int deleted, bool recovery, bool cancellation)
    {
        string[] remaining = _files.Where(file => MaintenanceRecovery.Exists(_root, file.RelativePath)).Select(file => file.RelativePath)
            .Concat(ProtectedSelfFiles.Where(path => MaintenanceRecovery.Exists(_root, path)))
            .Concat(PreservedUnknownFiles).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return new UninstallResult(deleted, Array.AsReadOnly(remaining), recovery, cancellation);
    }
}
