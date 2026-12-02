using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StudyDesk.Backup;

/// <summary>Defines closed archive paths and bounded inert recovery envelopes without accepting live database targets.</summary>
internal static partial class BackupFormat
{
    private static readonly Regex RecoveryName = new("\\Arecovery/[0-9a-f]{32}-[0-9a-f]{32}\\.json\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    internal static long Limit(string path) => path switch
    {
        BackupLimits.Workspace or BackupLimits.Personal => BackupLimits.Database,
        BackupLimits.DraftName => BackupLimits.Drafts,
        BackupLimits.ManifestName => BackupLimits.Manifest,
        _ when RecoveryName.IsMatch(path) => BackupLimits.Recovery,
        _ => throw Invalid("An archive path is not an approved inert payload."),
    };
    internal static void ValidateRecovery(byte[] bytes)
    {
        if (bytes.Length is < 1 or > BackupLimits.Recovery) { throw Invalid("A recovery envelope exceeds its byte limit."); }
        using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 80 });
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out JsonElement format)
            || format.ValueKind != JsonValueKind.String) { throw Invalid("A recovery envelope is unsupported."); }
        switch (format.GetString())
        {
            case "studydesk-conflict-recovery":
                Fields(root, ["format", "formatVersion", "entity"]);
                if (Number(root, "formatVersion") != 1 || root.GetProperty("entity").ValueKind != JsonValueKind.Object)
                { throw Invalid("A recovery envelope is unsupported."); }
                break;
            case "studydesk-editor-draft-recovery":
                Fields(root, ["format", "formatVersion", "capturedAtUtc", "draft"]);
                if (Number(root, "formatVersion") != 1 || root.GetProperty("draft").ValueKind != JsonValueKind.Object)
                { throw Invalid("A recovery envelope is unsupported."); }
                _ = Instant(root, "capturedAtUtc");
                break;
            default:
                throw Invalid("A recovery envelope is unsupported.");
        }
    }
    internal static void ValidateDrafts(byte[] bytes)
    {
        if (bytes.Length is < 1 or > BackupLimits.Drafts) { throw Invalid("A captured draft envelope exceeds its byte limit."); }
        using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 80 });
        JsonElement root = document.RootElement;
        Fields(root, ["formatVersion", "drafts"]);
        JsonElement drafts = root.GetProperty("drafts");
        if (Number(root, "formatVersion") != 1 || drafts.ValueKind != JsonValueKind.Array || drafts.GetArrayLength() > 1024
            || drafts.EnumerateArray().Any(draft => draft.ValueKind != JsonValueKind.Object)) { throw Invalid("A captured draft envelope is unsupported."); }
    }
    internal static void Fields(JsonElement value, string[] expected)
    {
        if (value.ValueKind != JsonValueKind.Object) { throw Invalid("A backup schema value is not an object."); }
        HashSet<string> actual = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject()) { if (!actual.Add(property.Name)) { throw Invalid("A backup object contains duplicate fields."); } }
        if (!actual.SetEquals(expected)) { throw Invalid("A backup object contains missing or unexpected fields."); }
    }
    internal static string Text(JsonElement value, string name) => value.GetProperty(name).ValueKind == JsonValueKind.String
        ? value.GetProperty(name).GetString()! : throw Invalid("A backup string has an invalid type.");
    internal static long Number(JsonElement value, string name) => value.GetProperty(name).ValueKind == JsonValueKind.Number
        && value.GetProperty(name).TryGetInt64(out long result) ? result : throw Invalid("A backup integer has an invalid type.");
    internal static Guid Identity(JsonElement value, string name)
    {
        string text = Text(value, name);
        return Guid.TryParseExact(text, "D", out Guid id) && id != Guid.Empty && text == id.ToString("D") ? id : throw Invalid("A backup identity is not a canonical UUID.");
    }
    internal static DateTimeOffset Instant(JsonElement value, string name)
    {
        string text = Text(value, name);
        return DateTimeOffset.TryParseExact(text, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset instant)
            && instant.Offset == TimeSpan.Zero ? instant : throw Invalid("A capture instant is not canonical UTC.");
    }
    internal static BackupException Invalid(string message) => new("backup_invalid", message);
}

/// <summary>Retains an immutable exact manifest that describes independent snapshots and honest draft coverage.</summary>
internal sealed record BackupManifest(Guid BackupId, DateTimeOffset CreatedAtUtc, BackupCompleteness Completeness,
    IReadOnlyList<BackupDatabaseCapture> Databases, BackupSourceSync? SourceSync, IReadOnlyList<BackupFile> Files)
{
    internal byte[] Bytes() => JsonSerializer.SerializeToUtf8Bytes(new
    {
        format = "studydesk-offline-backup",
        formatVersion = 1,
        applicationId = "StudyDesk",
        backupId = BackupId.ToString("D"),
        createdAtUtc = CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture),
        consistencyMode = "per-database",
        draftsState = Completeness == BackupCompleteness.PersistedDataOnly ? "omitted" : "captured",
        databases = Databases.Select(database => new
        {
            name = database.Name,
            present = database.Present,
            schemaVersion = database.SchemaVersion,
            captureStartedUtc = database.CaptureStartedUtc?.ToString("O", CultureInfo.InvariantCulture),
            captureCompletedUtc = database.CaptureCompletedUtc?.ToString("O", CultureInfo.InvariantCulture),
        }),
        sourceSync = SourceSync is null ? null : new { serverId = SourceSync.ServerId.ToString("D"), generation = SourceSync.Generation.ToString("D"), cursor = SourceSync.Cursor, deviceId = (string?)null },
        files = Files.Select(file => new { path = file.Path, length = file.Length, sha256 = file.Sha256 }),
    });

    internal static BackupManifest Read(byte[] bytes)
    {
        if (bytes.Length is < 1 or > BackupLimits.Manifest) { throw BackupFormat.Invalid("The manifest exceeds its byte limit."); }
        using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12 });
        JsonElement value = document.RootElement;
        BackupFormat.Fields(value, ["format", "formatVersion", "applicationId", "backupId", "createdAtUtc", "consistencyMode", "draftsState", "databases", "sourceSync", "files"]);
        if (BackupFormat.Text(value, "format") != "studydesk-offline-backup" || BackupFormat.Number(value, "formatVersion") != 1
            || BackupFormat.Text(value, "applicationId") != "StudyDesk" || BackupFormat.Text(value, "consistencyMode") != "per-database")
        { throw BackupFormat.Invalid("The backup format is unsupported."); }
        Guid id = BackupFormat.Identity(value, "backupId");
        DateTimeOffset created = BackupFormat.Instant(value, "createdAtUtc");
        BackupCompleteness completeness = BackupFormat.Text(value, "draftsState") switch
        {
            "omitted" => BackupCompleteness.PersistedDataOnly,
            "captured" => BackupCompleteness.CapturedDraftsIncluded,
            _ => throw BackupFormat.Invalid("The draft coverage is unsupported."),
        };
        JsonElement databasesValue = value.GetProperty("databases");
        if (databasesValue.ValueKind != JsonValueKind.Array || databasesValue.GetArrayLength() != 2) { throw BackupFormat.Invalid("Both database presence states are required."); }
        List<BackupDatabaseCapture> databases = [];
        foreach (JsonElement database in databasesValue.EnumerateArray())
        {
            BackupFormat.Fields(database, ["name", "present", "schemaVersion", "captureStartedUtc", "captureCompletedUtc"]);
            string name = BackupFormat.Text(database, "name");
            string schema = BackupFormat.Text(database, "schemaVersion");
            if (name is not ("workspace" or "personal") || (name == "workspace" ? schema != "workspace-legacy-v1" : schema is not ("personal-v1" or "personal-v2"))
                || databases.Any(existing => existing.Name == name) || database.GetProperty("present").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            { throw BackupFormat.Invalid("A database capture profile is invalid."); }
            bool present = database.GetProperty("present").GetBoolean();
            DateTimeOffset? start = null;
            DateTimeOffset? end = null;
            if (present)
            {
                start = BackupFormat.Instant(database, "captureStartedUtc");
                end = BackupFormat.Instant(database, "captureCompletedUtc");
                if (start > end || end > created) { throw BackupFormat.Invalid("A capture time window is inconsistent."); }
            }
            else if (schema != (name == "workspace" ? "workspace-legacy-v1" : "personal-v1")
                || database.GetProperty("captureStartedUtc").ValueKind != JsonValueKind.Null || database.GetProperty("captureCompletedUtc").ValueKind != JsonValueKind.Null)
            { throw BackupFormat.Invalid("An absent database cannot have capture instants."); }
            databases.Add(new BackupDatabaseCapture(name, present, schema, start, end));
        }
        if (!databases.Single(database => database.Name == "workspace").Present) { throw BackupFormat.Invalid("The workspace database must be present."); }
        BackupSourceSync? sync = null;
        JsonElement sourceSync = value.GetProperty("sourceSync");
        if (sourceSync.ValueKind != JsonValueKind.Null)
        {
            BackupFormat.Fields(sourceSync, ["serverId", "generation", "cursor", "deviceId"]);
            long cursor = BackupFormat.Number(sourceSync, "cursor");
            if (cursor < 0 || sourceSync.GetProperty("deviceId").ValueKind != JsonValueKind.Null) { throw BackupFormat.Invalid("Historical synchronization provenance is invalid."); }
            sync = new BackupSourceSync(BackupFormat.Identity(sourceSync, "serverId"), BackupFormat.Identity(sourceSync, "generation"), cursor, null);
        }
        JsonElement filesValue = value.GetProperty("files");
        if (filesValue.ValueKind != JsonValueKind.Array || filesValue.GetArrayLength() is < 1 or >= BackupLimits.Entries) { throw BackupFormat.Invalid("The backup inventory exceeds its entry limit."); }
        List<BackupFile> files = [];
        HashSet<string> aliases = new(StringComparer.OrdinalIgnoreCase);
        long total = bytes.Length;
        foreach (JsonElement file in filesValue.EnumerateArray())
        {
            BackupFormat.Fields(file, ["path", "length", "sha256"]);
            string path = BackupFormat.Text(file, "path");
            long maximum = BackupFormat.Limit(path);
            long length = BackupFormat.Number(file, "length");
            string hash = BackupFormat.Text(file, "sha256");
            if (path == BackupLimits.ManifestName || !aliases.Add(path) || length < 1 || length > maximum
                || hash.Length != 64 || !hash.All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F')
                || (total += length) > BackupLimits.Total) { throw BackupFormat.Invalid("An inventory entry is invalid or exceeds its limit."); }
            files.Add(new BackupFile(path, length, hash));
        }
        if (!aliases.Contains(BackupLimits.Workspace)
            || aliases.Contains(BackupLimits.Personal) != databases.Single(database => database.Name == "personal").Present
            || aliases.Contains(BackupLimits.DraftName) != (completeness == BackupCompleteness.CapturedDraftsIncluded))
        { throw BackupFormat.Invalid("The inventory does not match declared database and draft presence."); }
        return new BackupManifest(id, created, completeness, new ReadOnlyCollection<BackupDatabaseCapture>(databases), sync,
            new ReadOnlyCollection<BackupFile>(files.OrderBy(file => file.Path, StringComparer.Ordinal).ToList()));
    }
}
