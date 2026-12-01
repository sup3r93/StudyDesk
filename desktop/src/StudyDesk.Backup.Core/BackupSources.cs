using System.Collections.ObjectModel;
using StudyDesk.Maintenance;

namespace StudyDesk.Backup;

/// <summary>Captures a complete fixed source inventory without touching configuration, tokens, browser cache or diagnostics.</summary>
internal sealed record BackupSources(string Directory, BackupInput Workspace, BackupInput? Personal,
    IReadOnlyList<BackupInput> SqliteSidecars, IReadOnlyList<BackupInput> Recovery)
{
    internal static BackupSources Read(string directory, CancellationToken cancellationToken)
    {
        string root = BackupPrivacy.Directory(directory);
        BackupInput workspace = BackupInput.Read(MaintenanceFileSystem.PathInRoot(root, "workspace.sqlite3"), BackupLimits.Database, cancellationToken);
        string personalPath = System.IO.Path.Combine(root, "personal-study.sqlite3");
        if (System.IO.Directory.Exists(personalPath)) { throw BackupFormat.Invalid("The personal database path is not a regular file."); }
        BackupInput? personal = ExistingOptional(personalPath) ? BackupInput.Read(personalPath, BackupLimits.Database, cancellationToken) : null;
        List<BackupInput> sidecars = [];
        foreach (string database in new[] { "workspace.sqlite3", "personal-study.sqlite3" })
        {
            foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
            {
                string path = System.IO.Path.Combine(root, database + suffix);
                if (System.IO.Directory.Exists(path)) { throw BackupFormat.Invalid("A SQLite sidecar is not an ordinary file."); }
                if (!ExistingOptional(path)) { continue; }
                if (database.StartsWith("personal", StringComparison.Ordinal) && personal is null) { throw BackupFormat.Invalid("An absent personal database has orphaned sidecars."); }
                sidecars.Add(BackupInput.Read(path, BackupLimits.Database, allowEmpty: true, cancellationToken));
            }
        }
        List<BackupInput> recovery = [];
        long recoveryBytes = 0;
        string recoveryDirectory = System.IO.Path.Combine(root, "recovery");
        if (File.Exists(recoveryDirectory)) { throw BackupFormat.Invalid("The recovery directory collides with a file."); }
        if (ExistingOptional(recoveryDirectory))
        {
            BackupPrivacy.Directory(recoveryDirectory);
            using IDisposable parents = MaintenanceFileSystem.GuardParents(System.IO.Path.Combine(recoveryDirectory, "probe"));
            foreach (string path in System.IO.Directory.EnumerateFileSystemEntries(recoveryDirectory).Order(StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string relative = "recovery/" + System.IO.Path.GetFileName(path);
                BackupFormat.Limit(relative);
                if (recovery.Count >= 10000) { throw BackupFormat.Invalid("The recovery inventory exceeds its count limit."); }
                BackupInput input = BackupInput.Read(path, BackupLimits.Recovery, cancellationToken);
                if ((recoveryBytes += input.Length) > BackupLimits.Total)
                { throw new BackupException("limit_exceeded", "The durable recovery inventory alone exceeds the total backup limit."); }
                BackupFormat.ValidateRecovery(MaintenanceFileSystem.ReadBytes(root, relative, BackupLimits.Recovery));
                recovery.Add(input);
            }
        }
        return new BackupSources(root, workspace, personal, new ReadOnlyCollection<BackupInput>(sidecars), new ReadOnlyCollection<BackupInput>(recovery));
    }

    internal void Recheck(CancellationToken cancellationToken)
    {
        BackupSources current = Read(Directory, cancellationToken);
        if (current.Workspace != Workspace || current.Personal != Personal || !DurableSidecars(current.SqliteSidecars).SequenceEqual(DurableSidecars(SqliteSidecars))
            || SqliteSidecars.Where(file => file.Path.EndsWith("-shm", StringComparison.Ordinal)).Any(old =>
                current.SqliteSidecars.Any(now => now.Path == old.Path && now.Identity != old.Identity))
            || !current.Recovery.SequenceEqual(Recovery)) { throw new BackupException("plan_stale", "Source databases or the exact recovery inventory changed after preview."); }
    }

    // Read-only SQLite may create an empty WAL and update SHM read marks; neither contains a committed data frame.
    private static IEnumerable<BackupInput> DurableSidecars(IEnumerable<BackupInput> files) =>
        files.Where(file => !file.Path.EndsWith("-shm", StringComparison.Ordinal) && file.Length != 0);

    private static bool ExistingOptional(string path)
    {
        if (new FileInfo(path).LinkTarget is not null)
        { throw new BackupException("source_link", "Known source database, sidecar and recovery paths must not be links, including dangling links."); }
        return File.Exists(path) || System.IO.Directory.Exists(path);
    }
}
