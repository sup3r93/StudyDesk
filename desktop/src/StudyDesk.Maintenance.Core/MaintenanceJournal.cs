using System.Security.Cryptography;
using System.Text.Json;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance;

/// <summary>Persists bounded operation metadata only; paths are independently constrained by the fixed app layout.</summary>
internal sealed record JournalFile(string Path, long Length, string Sha256, uint Volume, ulong Index)
{
    internal VerifiedFile Verified => new(Path, Length, Sha256, new FileIdentity(Volume, Index));
    internal static JournalFile From(VerifiedFile file) => new(file.RelativePath, file.Length, file.Sha256, file.Identity.Volume, file.Identity.Index);
}

/// <summary>Names one durable operation and its fixed snapshots without accepting an arbitrary staging path.</summary>
internal sealed record MaintenanceJournal(int FormatVersion, string ApplicationId, Guid InstallationId, Guid OperationId,
    string Kind, string Phase, string BaselineSha256, string? NextSha256, string FromVersion, string? ToVersion,
    Guid PlanId, IReadOnlyList<JournalFile> Files, IReadOnlyList<string> DeletedFiles)
{
    internal const string JournalPath = "runtime/state/maintenance-journal.json";
    internal const string JournalNextPath = "runtime/state/maintenance-journal.next.json";
    internal const string BeforePath = "runtime/state/maintenance-manifest-before.json";
    internal const string NextPath = "runtime/state/maintenance-manifest-next.json";
    internal static readonly string[] Sidecars = [JournalPath, JournalNextPath, BeforePath, NextPath];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    internal string StagingPath => "runtime/staging/" + OperationId.ToString("D");

    internal static void RequireNoPending(string root)
    {
        if (Sidecars.Any(relative => File.Exists(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)))
            || Directory.Exists(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)))))
        {
            throw new MaintenanceException("recovery_required", "Pending maintenance requires explicit recovery.");
        }
    }

    /// <summary>Writes a first durable journal only after bounded baseline snapshots have been made durable.</summary>
    internal void Begin(string root, byte[] before, byte[]? next)
    {
        RequireNoPending(root);
        MaintenanceFileSystem.WriteNew(root, BeforePath, stream => stream.Write(before));
        if (next is not null) { MaintenanceFileSystem.WriteNew(root, NextPath, stream => stream.Write(next)); }
        WriteBytes(root, JournalPath, this);
    }

    /// <summary>Flushes a complete sibling and atomically replaces the previous journal without an unjournaled gap.</summary>
    internal void Save(string root)
    {
        string expected = MaintenanceFileSystem.ReadFile(root, JournalPath, CancellationToken.None).Sha256;
        string nextHash = WriteBytes(root, JournalNextPath, this);
        try
        {
            MaintenanceFileSystem.Replace(root, JournalNextPath, JournalPath, expected, nextHash);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Keep the expected journal sibling when the system replacement consumed it but post-validation failed.
            if (!MaintenanceRecovery.Exists(root, JournalNextPath)) { WriteBytes(root, JournalNextPath, this); }
            throw;
        }
    }

    private static string WriteBytes(string root, string path, MaintenanceJournal journal)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(journal, JsonOptions);
        if (bytes.Length > 8 * 1024 * 1024) { throw new InvalidDataException("The maintenance journal exceeds its byte limit."); }
        MaintenanceFileSystem.WriteNew(root, path, stream => stream.Write(bytes));
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>Rejects duplicate, extra and invalid JSON fields before trusting any recovery operation metadata.</summary>
    internal static MaintenanceJournal Read(string root, string path = JournalPath)
    {
        byte[] bytes = MaintenanceFileSystem.ReadBytes(root, path, 8 * 1024 * 1024);
        using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12 });
        JsonElement value = document.RootElement;
        Fields(value, ["formatVersion", "applicationId", "installationId", "operationId", "kind", "phase", "baselineSha256", "nextSha256", "fromVersion", "toVersion", "planId", "files", "deletedFiles"]);
        if (value.GetProperty("files").ValueKind != JsonValueKind.Array || value.GetProperty("files").GetArrayLength() is < 1 or > 10001
            || value.GetProperty("deletedFiles").ValueKind != JsonValueKind.Array || value.GetProperty("deletedFiles").GetArrayLength() > 10001)
        {
            throw new InvalidDataException("The maintenance journal inventory exceeds its bounds.");
        }
        foreach (JsonElement file in value.GetProperty("files").EnumerateArray()) { Fields(file, ["path", "length", "sha256", "volume", "index"]); }
        MaintenanceJournal journal = JsonSerializer.Deserialize<MaintenanceJournal>(bytes, JsonOptions)
            ?? throw new InvalidDataException("The maintenance journal is absent.");
        if (journal.FormatVersion != 1 || journal.ApplicationId != "StudyDesk" || journal.InstallationId == Guid.Empty
            || journal.OperationId == Guid.Empty || journal.PlanId == Guid.Empty || journal.Kind is not ("update" or "uninstall")
            || journal.Phase is not ("prepared" or "staged" or "manifest_committed" or "removing")
            || !Digest(journal.BaselineSha256) || string.IsNullOrEmpty(journal.FromVersion) || !PackageLayout.IsVersion(journal.FromVersion)
            || (journal.Kind == "update" ? journal.ToVersion is null || !PackageLayout.IsVersion(journal.ToVersion)
                || !Digest(journal.NextSha256) || VersionPolicy.Compare(journal.ToVersion, journal.FromVersion) <= 0
                || journal.Phase == "removing" : journal.ToVersion is not null || journal.NextSha256 is not null || journal.Phase != "removing"))
        {
            throw new InvalidDataException("The maintenance journal schema is invalid.");
        }
        foreach (string name in new[] { "installationId", "operationId", "planId" })
        {
            string? text = value.GetProperty(name).GetString();
            if (!Guid.TryParseExact(text, "D", out Guid identity) || identity == Guid.Empty || text != identity.ToString("D"))
            {
                throw new InvalidDataException("The journal identity is not a canonical nonzero UUID.");
            }
        }
        HashSet<string> aliases = new(StringComparer.OrdinalIgnoreCase);
        foreach (JournalFile file in journal.Files)
        {
            if (string.IsNullOrEmpty(file.Path)) { throw new InvalidDataException("A journal file path is absent."); }
            string[] parts = PackageLayout.ValidateRelativePath(file.Path);
            if (!aliases.Add(file.Path) || file.Length is < 1 or > MaintenanceFileSystem.MaximumFileBytes || !Digest(file.Sha256)
                || !PackageLayout.IsAllowedFile(parts, "final") && file.Path != PackageLayout.ManifestPath
                || file.Path == InstallationLease.RelativeLockPath || file.Path == "Uninstaller.exe"
                || (journal.Kind == "uninstall" || journal.Phase != "prepared") && file.Index == 0
                || journal.Kind == "update" && !file.Path.StartsWith("runtime/app/" + journal.ToVersion + "/", StringComparison.Ordinal))
            {
                throw new InvalidDataException("A journal file is not an authorized program-file target.");
            }
        }
        if (journal.Kind == "update" && journal.DeletedFiles.Count != 0
            || journal.Files.Sum(file => file.Length) > MaintenanceFileSystem.MaximumTotalBytes
            || journal.DeletedFiles.Distinct(StringComparer.Ordinal).Count() != journal.DeletedFiles.Count
            || journal.DeletedFiles.Any(path => !journal.Files.Any(file => file.Path == path)))
        {
            throw new InvalidDataException("The journal progress is inconsistent with its inventory.");
        }
        return journal;
    }

    /// <summary>Checks a possibly durable next journal for the same immutable operation before recovery discards it.</summary>
    internal void ValidateNextSibling(string root)
    {
        if (!File.Exists(Path.Combine(root, JournalNextPath.Replace('/', Path.DirectorySeparatorChar)))) { return; }
        MaintenanceJournal next = Read(root, JournalNextPath);
        if (next.InstallationId != InstallationId || next.OperationId != OperationId || next.Kind != Kind
            || next.BaselineSha256 != BaselineSha256 || next.NextSha256 != NextSha256 || next.PlanId != PlanId
            || next.FromVersion != FromVersion || next.ToVersion != ToVersion
            || !next.Files.Select(file => (file.Path, file.Length, file.Sha256)).SequenceEqual(Files.Select(file => (file.Path, file.Length, file.Sha256))))
        {
            throw new InvalidDataException("The pending journal sibling belongs to a different operation.");
        }
    }

    /// <summary>Checks snapshots against their journal hashes and independently constrains deletion to the original inventory.</summary>
    internal InstallManifest ReadBefore(string root)
    {
        byte[] before = MaintenanceFileSystem.ReadBytes(root, BeforePath, 2 * 1024 * 1024);
        if (Convert.ToHexString(SHA256.HashData(before)) != BaselineSha256) { throw new InvalidDataException("The baseline snapshot digest is invalid."); }
        InstallManifest manifest = InstallManifest.Parse(before);
        if (manifest.InstallationId != InstallationId || manifest.ActiveVersion != FromVersion) { throw new InvalidDataException("The baseline snapshot identity is invalid."); }
        if (Kind == "uninstall" && Files.Any(file => file.Path != PackageLayout.ManifestPath
            && (!manifest.Files.TryGetValue(file.Path, out string? digest) || digest != file.Sha256)))
        {
            throw new InvalidDataException("The removal journal differs from the authorized baseline inventory.");
        }
        return manifest;
    }

    internal static bool Digest(string? value) => value is { Length: 64 } && value.All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static void Fields(JsonElement value, string[] expected)
    {
        if (value.ValueKind != JsonValueKind.Object) { throw new InvalidDataException("A journal schema value is not an object."); }
        HashSet<string> actual = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (!actual.Add(property.Name)) { throw new InvalidDataException("The maintenance journal contains duplicate fields."); }
        }
        if (!actual.SetEquals(expected)) { throw new InvalidDataException("The maintenance journal has missing or unexpected fields."); }
    }

    /// <summary>Removes only checked fixed bookkeeping files, keeping the main journal until the final cleanup step.</summary>
    internal static void Clear(string root)
    {
        foreach (string relative in new[] { JournalNextPath, NextPath, BeforePath, JournalPath }) { MaintenanceFileSystem.DeleteCurrent(root, relative); }
    }
}
