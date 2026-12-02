using System.Collections.ObjectModel;
using System.IO.Compression;
using StudyDesk.Maintenance;

namespace StudyDesk.Backup;

/// <summary>Plans a new private persisted-data backup without opening any server association or changing source data.</summary>
public sealed class BackupPlan
{
    private readonly BackupSources sources;
    private readonly byte[]? drafts;
    private readonly string parent;
    private BackupPlan(BackupSources source, string archivePath, byte[]? capturedDrafts)
    { sources = source; ArchivePath = archivePath; drafts = capturedDrafts; parent = Path.GetDirectoryName(archivePath)!; }
    /// <summary>Gets the explicit new archive path.</summary>
    public string ArchivePath { get; }
    /// <summary>Gets whether draft data was explicitly supplied by the caller.</summary>
    public BackupCompleteness Completeness => drafts is null ? BackupCompleteness.PersistedDataOnly : BackupCompleteness.CapturedDraftsIncluded;

    /// <summary>Validates a private quiescent source, an exact recovery inventory and an absent output physically outside the source.</summary>
    public static BackupPlan Create(string sourceDirectory, string archivePath, BackupDraftCapture? drafts = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        if (!Path.IsPathFullyQualified(archivePath)) { throw new BackupException("output_invalid", "The new archive path must be absolute."); }
        BackupSources source = BackupSources.Read(sourceDirectory, cancellationToken);
        string full = Path.GetFullPath(archivePath);
        string parent = BackupPrivacy.Directory(Path.GetDirectoryName(full)!);
        MaintenanceFileSystem.PathInRoot(parent, Path.GetFileName(full), requireFile: false);
        BackupPrivacy.RequireOutside(source.Directory, parent);
        RequireAbsent(full);
        return new BackupPlan(source, full, drafts?.Bytes);
    }

    /// <summary>Runs native synchronous backups on a worker and honors cancellation before and after each native call.</summary>
    public Task<BackupResult> ApplyAsync(CancellationToken cancellationToken = default) => Task.Run(() => Apply(cancellationToken), CancellationToken.None);

    private BackupResult Apply(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BackupPrivacy.Directory(parent);
        BackupPrivacy.RequireOutside(sources.Directory, parent);
        RequireAbsent(ArchivePath);
        sources.Recheck(cancellationToken);
        OwnedBackupDirectory stage = new(parent);
        Guid id = Guid.NewGuid();
        bool published = false;
        try
        {
            List<BackupDatabaseCapture> captures = [];
            captures.Add(BackupSqlite.Capture(sources.Workspace, "workspace", stage, BackupLimits.Workspace, cancellationToken));
            BackupSourceSync? sync = BackupSqlite.Validate(MaintenanceFileSystem.PathInRoot(stage.Path, BackupLimits.Workspace), "workspace", cancellationToken);
            if (sources.Personal is not null)
            {
                captures.Add(BackupSqlite.Capture(sources.Personal, "personal", stage, BackupLimits.Personal, cancellationToken));
                BackupSqlite.Validate(MaintenanceFileSystem.PathInRoot(stage.Path, BackupLimits.Personal), "personal", cancellationToken);
            }
            else { captures.Add(new BackupDatabaseCapture("personal", false, "personal-v1", null, null)); }
            long expectedPayloadBytes = stage.Get(BackupLimits.Workspace).Length
                + (sources.Personal is null ? 0 : stage.Get(BackupLimits.Personal).Length)
                + sources.Recovery.Sum(file => file.Length) + (drafts?.LongLength ?? 0);
            if (expectedPayloadBytes > BackupLimits.Total)
            { throw new BackupException("limit_exceeded", "The captured databases and supplied recovery data exceed the total backup limit."); }
            foreach (BackupInput recovery in sources.Recovery)
            {
                string relative = Path.GetRelativePath(sources.Directory, recovery.Path).Replace('\\', '/');
                stage.Write(relative, output => CopySource(recovery, output, cancellationToken));
            }
            if (drafts is not null) { stage.Write(BackupLimits.DraftName, output => output.Write(drafts)); }
            sources.Recheck(cancellationToken);
            List<BackupFile> files = captures.Where(capture => capture.Present)
                .Select(capture => capture.Name == "workspace" ? BackupLimits.Workspace : BackupLimits.Personal)
                .Concat(sources.Recovery.Select(recovery => Path.GetRelativePath(sources.Directory, recovery.Path).Replace('\\', '/')))
                .Concat(drafts is null ? [] : new[] { BackupLimits.DraftName })
                .Select(relative => { VerifiedFile file = stage.Get(relative); return new BackupFile(relative, file.Length, file.Sha256); })
                .OrderBy(file => file.Path, StringComparer.Ordinal).ToList();
            BackupManifest manifest = new(id, DateTimeOffset.UtcNow, Completeness, new ReadOnlyCollection<BackupDatabaseCapture>(captures), sync, new ReadOnlyCollection<BackupFile>(files));
            byte[] manifestBytes = manifest.Bytes();
            BackupManifest.Read(manifestBytes);
            stage.Write(BackupLimits.ManifestName, output => output.Write(manifestBytes));
            const string temporaryArchive = "owned-backup.zip";
            stage.Write(temporaryArchive, output =>
            {
                using ZipArchive archive = new(output, ZipArchiveMode.Create, leaveOpen: true);
                foreach (string relative in files.Select(file => file.Path).Append(BackupLimits.ManifestName))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    VerifiedFile expected = stage.Get(relative);
                    using Stream entry = archive.CreateEntry(relative, CompressionLevel.NoCompression).Open();
                    using FileStream input = MaintenanceFileSystem.OpenChecked(MaintenanceFileSystem.PathInRoot(stage.Path, relative));
                    if (MaintenanceFileSystem.ReadIdentity(input.SafeFileHandle) != expected.Identity) { throw new BackupException("plan_stale", "An owned snapshot was substituted before packaging."); }
                    (long length, string hash, _) = BackupContent.Copy(input, entry, BackupFormat.Limit(relative), cancellationToken);
                    if (length != expected.Length || hash != expected.Sha256) { throw new BackupException("plan_stale", "An owned snapshot changed before packaging."); }
                }
            }, BackupLimits.Archive);
            string stagedArchive = MaintenanceFileSystem.PathInRoot(stage.Path, temporaryArchive);
            VerifiedBackupArchive checkedArchive = BackupArchive.Verify(stagedArchive, cancellationToken);
            VerifiedFile ownedArchive = stage.Get(temporaryArchive);
            if (checkedArchive.BackupId != id || checkedArchive.Source.Identity != ownedArchive.Identity || checkedArchive.Source.Sha256 != ownedArchive.Sha256)
            { throw new BackupException("plan_stale", "The completed private archive changed before publication."); }
            sources.Recheck(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            using (IDisposable sourceParents = MaintenanceFileSystem.GuardParents(stagedArchive))
            using (IDisposable destinationParents = MaintenanceFileSystem.GuardParents(ArchivePath))
            {
                RequireAbsent(ArchivePath);
                BackupTestHooks.At("archive_before_move", stagedArchive);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(stagedArchive, ArchivePath, overwrite: false);
                published = true;
            }
            BackupTestHooks.At("archive_after_move", ArchivePath);
            BackupPrivacy.Directory(parent);
            BackupPrivacy.File(ArchivePath);
            BackupInput final = BackupInput.Read(ArchivePath, BackupLimits.Archive, CancellationToken.None);
            bool uncertain = final.Identity != ownedArchive.Identity || final.Sha256 != ownedArchive.Sha256 || final.Length != ownedArchive.Length;
            bool clean = stage.Cleanup();
            return new BackupResult(true, uncertain || !clean, id, ArchivePath, Completeness, clean ? null : stage.Path);
        }
        catch
        {
            bool clean = stage.Cleanup();
            if (published) { return new BackupResult(true, true, id, ArchivePath, Completeness, clean ? null : stage.Path); }
            if (!clean) { throw new BackupException("staging_retained", "Private owned backup staging was retained for safe inspection.", stage.Path); }
            throw;
        }
    }

    private static void CopySource(BackupInput source, Stream output, CancellationToken cancellationToken)
    {
        using FileStream input = MaintenanceFileSystem.OpenChecked(source.Path);
        if (MaintenanceFileSystem.ReadIdentity(input.SafeFileHandle) != source.Identity) { throw new BackupException("plan_stale", "A recovery file identity changed before capture."); }
        (long length, string hash, _) = BackupContent.Copy(input, output, BackupLimits.Recovery, cancellationToken);
        if (length != source.Length || hash != source.Sha256) { throw new BackupException("plan_stale", "A recovery file changed before capture."); }
    }
    internal static void RequireAbsent(string full)
    {
        if (new FileInfo(full).LinkTarget is not null || File.Exists(full) || Directory.Exists(full)) { throw new BackupException("output_exists", "The explicit output path already exists."); }
    }
}
