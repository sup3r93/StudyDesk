using System.Text;
using System.Text.Json;

namespace StudyDesk.Backup;

/// <summary>Distinguishes persisted data from explicitly supplied captured drafts without claiming an editor backup exists.</summary>
public enum BackupCompleteness
{
    /// <summary>Only committed databases and durable recovery files were supplied.</summary>
    PersistedDataOnly,
    /// <summary>The caller explicitly supplied a captured draft envelope as well.</summary>
    CapturedDraftsIncluded,
}

/// <summary>Contains an immutable bounded caller-supplied draft envelope, never browser cache or configuration.</summary>
public sealed class BackupDraftCapture
{
    private readonly byte[] bytes;
    private BackupDraftCapture(byte[] value) => bytes = value;
    internal byte[] Bytes => bytes.ToArray();

    /// <summary>Captures exact UTF-8 bytes of a version-one envelope; the caller remains responsible for collecting all live drafts.</summary>
    public static BackupDraftCapture FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        byte[] bytes = new UTF8Encoding(false, true).GetBytes(json);
        BackupFormat.ValidateDrafts(bytes);
        return new BackupDraftCapture(bytes);
    }
}

/// <summary>Describes one integrity-checked inert archive payload.</summary>
/// <param name="Path">Fixed snapshot or canonical recovery path.</param>
/// <param name="Length">Actual uncompressed bytes.</param>
/// <param name="Sha256">SHA-256 integrity checksum, not proof of authenticity.</param>
public sealed record BackupFile(string Path, long Length, string Sha256);

/// <summary>Records a present or explicitly absent independent database and its capture window.</summary>
/// <param name="Name">Workspace or personal database role.</param>
/// <param name="Present">Whether the source existed.</param>
/// <param name="SchemaVersion">Recognized schema profile.</param>
/// <param name="CaptureStartedUtc">Beginning of this database's capture window.</param>
/// <param name="CaptureCompletedUtc">End of this database's capture window.</param>
public sealed record BackupDatabaseCapture(string Name, bool Present, string SchemaVersion,
    DateTimeOffset? CaptureStartedUtc, DateTimeOffset? CaptureCompletedUtc);

/// <summary>Preserves historical synchronization provenance without credentials or a reusable device association.</summary>
/// <param name="ServerId">Historical server identity.</param>
/// <param name="Generation">Historical synchronization generation.</param>
/// <param name="Cursor">Historical cursor.</param>
/// <param name="DeviceId">Always absent because the current local database does not store device identity.</param>
public sealed record BackupSourceSync(Guid ServerId, Guid Generation, long Cursor, Guid? DeviceId);

/// <summary>Exposes immutable verified archive metadata without activating any database or synchronization queue.</summary>
public sealed class VerifiedBackupArchive
{
    internal VerifiedBackupArchive(BackupManifest manifest, BackupInput source) { Manifest = manifest; Source = source; }
    internal BackupInput Source { get; }
    internal BackupManifest Manifest { get; }
    /// <summary>Gets the nonzero archive identity.</summary>
    public Guid BackupId => Manifest.BackupId;
    /// <summary>Gets the honest supplied-data coverage.</summary>
    public BackupCompleteness Completeness => Manifest.Completeness;
    /// <summary>Gets the immutable integrity-checked inventory without implying authenticity.</summary>
    public IReadOnlyList<BackupFile> Files => Manifest.Files;
    /// <summary>Gets historical provenance that must never enable sending by itself.</summary>
    public BackupSourceSync? SourceSync => Manifest.SourceSync;
    /// <summary>Gets independent capture windows, not an atomic cross-database snapshot.</summary>
    public IReadOnlyList<BackupDatabaseCapture> DatabaseCaptures => Manifest.Databases;
}

/// <summary>Reports the actual publication state and retains uncertain output instead of deleting it.</summary>
/// <param name="Published">Whether the no-overwrite publication occurred.</param>
/// <param name="Uncertain">Whether post-publication checks failed.</param>
/// <param name="BackupId">Archive identity.</param>
/// <param name="ArchivePath">Explicit output path.</param>
/// <param name="Completeness">Supplied data coverage.</param>
/// <param name="RetainedStagingDirectory">Owned private staging retained when safe cleanup could not be completed.</param>
public sealed record BackupResult(bool Published, bool Uncertain, Guid BackupId, string ArchivePath, BackupCompleteness Completeness, string? RetainedStagingDirectory = null);

/// <summary>Reports inert extraction only; no live profile or connection is activated.</summary>
/// <param name="Published">Whether the new directory was published.</param>
/// <param name="Uncertain">Whether post-publication checks failed.</param>
/// <param name="Directory">Explicit new extraction directory.</param>
/// <param name="BackupId">Source archive identity.</param>
/// <param name="RetainedStagingDirectory">Owned private staging retained when safe cleanup could not be completed.</param>
public sealed record RecoveryExtractionResult(bool Published, bool Uncertain, string Directory, Guid BackupId, string? RetainedStagingDirectory = null)
{
    /// <summary>Always returns false; this engine has no profile activation API.</summary>
    public bool ActivationAvailable { get; }
}

/// <summary>Provides content-free error codes and an owned staging location when safe cleanup cannot be completed.</summary>
public sealed class BackupException : IOException
{
    /// <summary>Creates a stable operational or validation error without logging personal payloads.</summary>
    public BackupException(string code, string message, string? retainedStagingDirectory = null) : base(message)
    { Code = code; RetainedStagingDirectory = retainedStagingDirectory; }
    /// <summary>Gets the nonlocalized failure code.</summary>
    public string Code { get; }
    /// <summary>Gets a private owned staging directory retained for inspection, when applicable.</summary>
    public string? RetainedStagingDirectory { get; }
}

/// <summary>Defines the explicit ZIP32 STORED-only limits of version one.</summary>
internal static class BackupLimits
{
    internal const long Database = 1024L * 1024 * 1024;
    internal const long Total = 3 * Database;
    internal const long Archive = Total + 16 * 1024 * 1024;
    internal const int Entries = 10004;
    internal const int Manifest = 4 * 1024 * 1024;
    internal const int Recovery = 4 * 1024 * 1024;
    internal const int Drafts = 64 * 1024 * 1024;
    internal const string ManifestName = "backup-manifest.json";
    internal const string Workspace = "snapshots/workspace.snapshot.sqlite3";
    internal const string Personal = "snapshots/personal.snapshot.sqlite3";
    internal const string DraftName = "drafts/pending-drafts.json";
}
