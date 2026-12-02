using StudyDesk.Maintenance;

namespace StudyDesk.Backup;

/// <summary>Plans verified inert recovery extraction into a new explicit directory; it cannot activate a profile.</summary>
public sealed class RecoveryExtractionPlan
{
    private readonly VerifiedBackupArchive preview;
    private readonly string archivePath;
    private readonly string parent;
    private readonly string name;
    private RecoveryExtractionPlan(VerifiedBackupArchive verified, string archive, string directory)
    { preview = verified; archivePath = archive; Directory = directory; parent = Path.GetDirectoryName(directory)!; name = Path.GetFileName(directory); }
    /// <summary>Gets the explicit new directory, which must not already exist.</summary>
    public string Directory { get; }
    /// <summary>Gets the verified source archive identity.</summary>
    public Guid BackupId => preview.BackupId;

    /// <summary>Verifies the full archive and rejects any existing target before creating an extraction plan.</summary>
    public static RecoveryExtractionPlan Create(string archivePath, string newDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newDirectory);
        if (!Path.IsPathFullyQualified(newDirectory)) { throw new BackupException("output_invalid", "The new extraction directory must be absolute."); }
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(newDirectory));
        string parent = BackupPrivacy.Directory(Path.GetDirectoryName(full)!);
        MaintenanceFileSystem.PathInRoot(parent, Path.GetFileName(full), requireFile: false);
        BackupPlan.RequireAbsent(full);
        VerifiedBackupArchive verified = BackupArchive.Verify(archivePath, cancellationToken);
        return new RecoveryExtractionPlan(verified, Path.GetFullPath(archivePath), full);
    }

    /// <summary>Extracts and checks all bytes and SQLite schemas before a no-overwrite directory publication.</summary>
    public Task<RecoveryExtractionResult> ApplyAsync(CancellationToken cancellationToken = default) => Task.Run(() => Apply(cancellationToken), CancellationToken.None);

    private RecoveryExtractionResult Apply(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BackupPrivacy.Directory(parent);
        BackupPlan.RequireAbsent(Directory);
        OwnedBackupDirectory stage = new(parent);
        bool published = false;
        try
        {
            VerifiedBackupArchive verified = BackupArchive.Extract(archivePath, stage, preview.Source, cancellationToken);
            if (verified.BackupId != BackupId) { throw new BackupException("plan_stale", "The selected archive identity changed after extraction preview."); }
            Dictionary<string, VerifiedFile> expected = verified.Files.Select(file => file.Path).Append(BackupLimits.ManifestName)
                .ToDictionary(path => path, stage.Get, StringComparer.Ordinal);
            cancellationToken.ThrowIfCancellationRequested();
            using (IDisposable sourceParents = MaintenanceFileSystem.GuardParents(stage.Path))
            using (IDisposable destinationParents = MaintenanceFileSystem.GuardParents(Directory))
            {
                BackupPlan.RequireAbsent(Directory);
                BackupTestHooks.At("extraction_before_move", stage.Path);
                cancellationToken.ThrowIfCancellationRequested();
                MaintenanceFileSystem.PublishDirectory(parent, stage.Name, name);
                published = true;
            }
            BackupTestHooks.At("extraction_after_move", Directory);
            ValidatePublished(expected);
            return new RecoveryExtractionResult(true, false, Directory, BackupId);
        }
        catch
        {
            bool clean = stage.Cleanup();
            if (published) { return new RecoveryExtractionResult(true, true, Directory, BackupId, clean ? null : stage.Path); }
            if (!clean) { throw new BackupException("staging_retained", "Private extraction staging was retained for safe inspection.", stage.Path); }
            throw;
        }
    }

    private void ValidatePublished(IReadOnlyDictionary<string, VerifiedFile> expected)
    {
        BackupPrivacy.Directory(Directory);
        HashSet<string> actual = new(StringComparer.Ordinal);
        Stack<string> pending = new();
        pending.Push(Directory);
        while (pending.TryPop(out string? directory))
        {
            using IDisposable parents = MaintenanceFileSystem.GuardParents(Path.Combine(directory, "probe"));
            foreach (string path in System.IO.Directory.EnumerateFileSystemEntries(directory))
            {
                string relative = Path.GetRelativePath(Directory, path).Replace('\\', '/');
                FileAttributes attributes = File.GetAttributes(path);
                if (attributes.HasFlag(FileAttributes.ReparsePoint)) { throw BackupFormat.Invalid("Published extraction contains a redirected path."); }
                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    if (relative is not ("snapshots" or "recovery" or "drafts")) { throw BackupFormat.Invalid("Published extraction contains an unknown directory."); }
                    pending.Push(path);
                }
                else
                {
                    if (!expected.TryGetValue(relative, out VerifiedFile? file)) { throw BackupFormat.Invalid("Published extraction contains an unknown file."); }
                    BackupPrivacy.File(path);
                    VerifiedFile published = MaintenanceFileSystem.ReadFile(Directory, relative, CancellationToken.None);
                    if (published != file) { throw BackupFormat.Invalid("Published extraction differs from its verified staging identity or bytes."); }
                    actual.Add(relative);
                }
            }
        }
        if (!actual.SetEquals(expected.Keys) || File.Exists(Path.Combine(Directory, "workspace.sqlite3")) || File.Exists(Path.Combine(Directory, "personal-study.sqlite3")))
        { throw BackupFormat.Invalid("Published extraction does not match its inert inventory."); }
    }
}
