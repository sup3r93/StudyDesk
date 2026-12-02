using System.IO.Compression;
using StudyDesk.Maintenance;

namespace StudyDesk.Backup;

/// <summary>Verifies unencrypted ZIP32 STORED archives as inert recovery data without configuring any live profile.</summary>
public static class BackupArchive
{
    /// <summary>Checks all actual bytes, CRC/SHA integrity, closed SQLite copies and immutable presence metadata.</summary>
    public static VerifiedBackupArchive Verify(string archivePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        BackupPrivacy.File(archivePath);
        string parent = BackupPrivacy.Directory(Path.GetDirectoryName(Path.GetFullPath(archivePath))!);
        OwnedBackupDirectory stage = new(parent);
        try
        {
            VerifiedBackupArchive verified = Extract(archivePath, stage, null, cancellationToken);
            if (!stage.Cleanup()) { throw new BackupException("staging_retained", "Private verification staging could not be fully removed.", stage.Path); }
            return verified;
        }
        catch
        {
            if (!stage.Cleanup()) { throw new BackupException("staging_retained", "Private verification staging was retained for safe inspection.", stage.Path); }
            throw;
        }
    }

    /// <summary>Reads from one unchanged regular handle and verifies every payload before any directory can be published.</summary>
    internal static VerifiedBackupArchive Extract(string archivePath, OwnedBackupDirectory stage, BackupInput? expected, CancellationToken cancellationToken)
    {
        BackupPrivacy.File(archivePath);
        using IDisposable parents = MaintenanceFileSystem.GuardParents(archivePath);
        using FileStream input = MaintenanceFileSystem.OpenExternal(archivePath, BackupLimits.Archive);
        FileIdentity identity = MaintenanceFileSystem.ReadIdentity(input.SafeFileHandle);
        (string archiveHash, long archiveLength) = MaintenanceFileSystem.Hash(input, BackupLimits.Archive, cancellationToken);
        BackupInput source = new(Path.GetFullPath(archivePath), identity, archiveLength, archiveHash);
        if (expected is not null && expected != source) { throw new BackupException("plan_stale", "The selected archive changed after preview."); }
        input.Position = 0;
        using ZipArchive archive = new(input, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count is < 2 or > BackupLimits.Entries) { throw BackupFormat.Invalid("The backup ZIP entry count exceeds its limit."); }
        Dictionary<string, ZipArchiveEntry> entries = new(StringComparer.Ordinal);
        HashSet<string> aliases = new(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = entry.FullName;
            long maximum = BackupFormat.Limit(name);
            int unixType = (entry.ExternalAttributes >> 16) & 0xf000;
            if (!aliases.Add(name) || entry.Length < 1 || entry.Length > maximum || (entry.ExternalAttributes & 0x410) != 0
                || unixType is not (0 or 0x8000)) { throw BackupFormat.Invalid("The ZIP contains linked, aliased or oversized entries."); }
            entries.Add(name, entry);
        }
        if (!entries.TryGetValue(BackupLimits.ManifestName, out ZipArchiveEntry? manifestEntry)) { throw BackupFormat.Invalid("The exact backup manifest is missing."); }
        RawZipPayloads raw = RawZipPayloads.Read(input, archive);
        raw.RequireStored();
        byte[] manifestBytes = Bytes(raw, manifestEntry, BackupLimits.Manifest, cancellationToken);
        BackupManifest manifest = BackupManifest.Read(manifestBytes);
        if (!entries.Keys.Where(path => path != BackupLimits.ManifestName).ToHashSet(StringComparer.Ordinal)
            .SetEquals(manifest.Files.Select(file => file.Path))) { throw BackupFormat.Invalid("The ZIP inventory differs from its exact manifest."); }
        long total = manifestBytes.Length;
        foreach (BackupFile file in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ZipArchiveEntry entry = entries[file.Path];
            if (entry.Length != file.Length || (total += file.Length) > BackupLimits.Total) { throw BackupFormat.Invalid("An actual payload length differs from the manifest."); }
            stage.Write(file.Path, output =>
            {
                using Stream content = raw.Open(file.Path);
                (long length, string hash, uint crc) = BackupContent.Copy(content, output, BackupFormat.Limit(file.Path), cancellationToken);
                if (length != file.Length || hash != file.Sha256 || crc != raw.Crc32(file.Path)) { throw BackupFormat.Invalid("A payload failed its CRC or SHA integrity checks."); }
            });
            VerifiedFile actual = stage.Get(file.Path);
            if (actual.Length != file.Length || actual.Sha256 != file.Sha256) { throw BackupFormat.Invalid("An owned payload changed after extraction."); }
            if (file.Path == BackupLimits.DraftName) { BackupFormat.ValidateDrafts(MaintenanceFileSystem.ReadBytes(stage.Path, file.Path, BackupLimits.Drafts)); }
            else if (file.Path.StartsWith("recovery/", StringComparison.Ordinal)) { BackupFormat.ValidateRecovery(MaintenanceFileSystem.ReadBytes(stage.Path, file.Path, BackupLimits.Recovery)); }
        }
        BackupSourceSync? actualSync = BackupSqlite.Validate(MaintenanceFileSystem.PathInRoot(stage.Path, BackupLimits.Workspace), "workspace", cancellationToken);
        if (manifest.SourceSync != actualSync) { throw BackupFormat.Invalid("The historical synchronization provenance differs from the workspace snapshot."); }
        if (manifest.Databases.Single(database => database.Name == "personal").Present)
        {
            BackupSqlite.Validate(MaintenanceFileSystem.PathInRoot(stage.Path, BackupLimits.Personal), "personal",
                manifest.Databases.Single(database => database.Name == "personal").SchemaVersion, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        stage.Write(BackupLimits.ManifestName, output => output.Write(manifestBytes));
        return new VerifiedBackupArchive(manifest, source);
    }

    private static byte[] Bytes(RawZipPayloads raw, ZipArchiveEntry entry, int maximum, CancellationToken cancellationToken)
    {
        using Stream content = raw.Open(entry.FullName);
        using MemoryStream bytes = new();
        (long length, _, uint crc) = BackupContent.Copy(content, bytes, maximum, cancellationToken);
        if (length != entry.Length || crc != raw.Crc32(entry.FullName)) { throw BackupFormat.Invalid("The manifest ZIP bytes failed their checksum."); }
        return bytes.ToArray();
    }
}
