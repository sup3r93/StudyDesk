using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core.Storage;

public sealed partial class SqliteLocalWorkspaceStore
{
    private const int MaximumRevisionPayloadBytes = 16 * 1024 * 1024;
    private const int HistoryTimestampCharacters = 33;
    private const string HistoryTimestampColumn = "CASE WHEN typeof(created_at)='text' AND length(CAST(created_at AS BLOB))=$stampBytes THEN CAST(created_at AS BLOB) END";

    /// <summary>Reads a bounded newest-first page using an exclusive version cursor without initializing storage or loading payloads.</summary>
    public async Task<PageRevisionPage> GetPageRevisionsAsync(Guid pageId, long? beforeVersion = null, int limit = 50,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentity(pageId);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 100);
        if (beforeVersion is <= 0) { throw new ArgumentOutOfRangeException(nameof(beforeVersion)); }
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(_databasePath)) { return new PageRevisionPage([], null); }
            await using SqliteConnection connection = await OpenAsync(cancellationToken, readOnly: true).ConfigureAwait(false);
            using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
            if (!await HistoryPageExistsAsync(connection, transaction, pageId, cancellationToken).ConfigureAwait(false))
            { return new PageRevisionPage([], null); }
            SqliteTextEncoding encoding = await HistoryEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            int timestampBytes = encoding.AsciiPhysicalBytes(HistoryTimestampCharacters);
            string sql = beforeVersion.HasValue
                ? "SELECT local_version," + HistoryTimestampColumn + ",typeof(local_version),typeof(created_at),length(CAST(created_at AS BLOB)) FROM local_revisions WHERE entity_id=$id AND local_version<$before ORDER BY local_version DESC LIMIT $take;"
                : "SELECT local_version," + HistoryTimestampColumn + ",typeof(local_version),typeof(created_at),length(CAST(created_at AS BLOB)) FROM local_revisions WHERE entity_id=$id ORDER BY local_version DESC LIMIT $take;";
            await using SqliteCommand command = Command(connection, transaction, sql,
                ("$id", Key(pageId)), ("$before", beforeVersion), ("$take", limit + 1), ("$stampBytes", timestampBytes));
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            List<PageRevisionSummary> items = [];
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetString(2) != "integer" || reader.GetString(3) != "text" || reader.GetInt64(4) != timestampBytes)
                { throw InvalidHistory(); }
                items.Add(HistorySummary(reader.GetInt64(0), HistoryStoredText(reader, 1, timestampBytes, encoding, HistoryTimestampCharacters, cancellationToken)));
            }
            long? next = null;
            if (items.Count > limit)
            {
                items.RemoveAt(limit);
                next = items[^1].Version;
            }
            return new PageRevisionPage(items, next);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Reads one exact bounded local revision as inert original text without restoring, migrating or queuing it.</summary>
    public async Task<PageRevisionDetail?> GetPageRevisionAsync(Guid pageId, long version, CancellationToken cancellationToken = default)
    {
        ValidateIdentity(pageId);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(_databasePath)) { return null; }
            await using SqliteConnection connection = await OpenAsync(cancellationToken, readOnly: true).ConfigureAwait(false);
            using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
            if (!await HistoryPageExistsAsync(connection, transaction, pageId, cancellationToken).ConfigureAwait(false)) { return null; }
            SqliteTextEncoding encoding = await HistoryEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            int timestampBytes = encoding.AsciiPhysicalBytes(HistoryTimestampCharacters);
            int maximumPhysicalPayload = encoding.MaximumPhysicalBytes(MaximumRevisionPayloadBytes);
            PageRevisionSummary summary;
            long measuredBytes;
            await using (SqliteCommand measure = Command(connection, transaction, """
                SELECT local_version,
                    CASE WHEN typeof(created_at)='text' AND length(CAST(created_at AS BLOB))=$stampBytes THEN CAST(created_at AS BLOB) END,
                    length(CAST(payload AS BLOB)),typeof(payload),
                    typeof(local_version),typeof(created_at),length(CAST(created_at AS BLOB))
                FROM local_revisions WHERE entity_id=$id AND local_version=$version;
                """, ("$id", Key(pageId)), ("$version", version), ("$stampBytes", timestampBytes)))
            await using (SqliteDataReader metadata = await measure.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await metadata.ReadAsync(cancellationToken).ConfigureAwait(false)) { return null; }
                if (metadata.GetString(4) != "integer" || metadata.GetString(5) != "text" || metadata.GetInt64(6) != timestampBytes
                    || metadata.GetString(3) != "text" || metadata.IsDBNull(2)
                    || metadata.GetInt64(2) < 1 || metadata.GetInt64(2) > maximumPhysicalPayload) { throw InvalidHistory(); }
                summary = HistorySummary(metadata.GetInt64(0), HistoryStoredText(metadata, 1, timestampBytes, encoding, HistoryTimestampCharacters, cancellationToken));
                if (summary.Version != version) { throw InvalidHistory(); }
                measuredBytes = metadata.GetInt64(2);
            }
            // The metadata reader is closed and all bounds are validated before requesting the BLOB result.
            // Both statements share the read snapshot already established by the entity-kind check.
            cancellationToken.ThrowIfCancellationRequested();
            await using SqliteCommand content = Command(connection, transaction,
                "SELECT CAST(payload AS BLOB) FROM local_revisions WHERE entity_id=$id AND local_version=$version;",
                ("$id", Key(pageId)), ("$version", version));
            await using SqliteDataReader reader = await content.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) || reader.IsDBNull(0)) { throw InvalidHistory(); }
            cancellationToken.ThrowIfCancellationRequested();
            string payload = HistoryStoredText(reader, 0, measuredBytes, encoding, MaximumRevisionPayloadBytes, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            PageDto page = HistoryPage(payload, pageId, version);
            return new PageRevisionDetail(summary, page, payload);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Uses the database's actual text encoding inside the same read snapshot; no database conversion is performed.</summary>
    private static async Task<SqliteTextEncoding> HistoryEncodingAsync(SqliteConnection connection, SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using SqliteCommand command = Command(connection, transaction, "PRAGMA encoding;");
        object? name = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        try { return SqliteTextEncoding.FromName(name as string ?? ""); }
        catch (InvalidDataException) { throw InvalidHistory(); }
    }

    private static string HistoryStoredText(SqliteDataReader reader, int index, long measuredBytes, SqliteTextEncoding encoding,
        int maximumUtf8Bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (reader.IsDBNull(index)) { throw InvalidHistory(); }
        byte[] bytes = reader.GetFieldValue<byte[]>(index);
        if (bytes.LongLength != measuredBytes) { throw InvalidHistory(); }
        try { return encoding.Decode(bytes, maximumUtf8Bytes); }
        catch (InvalidDataException) { throw InvalidHistory(); }
    }

    private static async Task<bool> HistoryPageExistsAsync(SqliteConnection connection, SqliteTransaction transaction,
        Guid pageId, CancellationToken cancellationToken)
    {
        await using SqliteCommand command = Command(connection, transaction, "SELECT kind,typeof(kind) FROM entities WHERE id=$id;", ("$id", Key(pageId)));
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { return false; }
        if (reader.GetString(1) != "text") { throw InvalidHistory(); }
        string kind = reader.GetString(0);
        if (kind == "space") { throw new ArgumentException("The entity identity is already used by another type.", nameof(pageId)); }
        if (kind != "page") { throw InvalidHistory(); }
        return true;
    }

    private static PageRevisionSummary HistorySummary(long version, string created)
    {
        if (version <= 0 || !DateTimeOffset.TryParseExact(created, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset instant)
            || instant.Offset != TimeSpan.Zero || created != instant.ToString("O", CultureInfo.InvariantCulture)) { throw InvalidHistory(); }
        return new PageRevisionSummary(version, instant);
    }

    private static PageDto HistoryPage(string payload, Guid pageId, long version)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(payload);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { throw InvalidHistory(); }
            string[] known = ["id", "spaceId", "parentId", "title", "contentJson", "version", "isTrashed", "updatedAt", "studyDataJson", "itemKind"];
            HashSet<string> fields = new(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (!fields.Add(property.Name) || known.Any(name => name.Equals(property.Name, StringComparison.OrdinalIgnoreCase) && name != property.Name))
                { throw InvalidHistory(); }
            }
            Guid id = root.GetProperty("id").GetGuid();
            Guid space = root.GetProperty("spaceId").GetGuid();
            JsonElement parentValue = root.GetProperty("parentId");
            Guid? parent = parentValue.ValueKind == JsonValueKind.Null ? null : parentValue.GetGuid();
            string title = HistoryText(root, "title");
            string content = HistoryText(root, "contentJson");
            long storedVersion = root.GetProperty("version").GetInt64();
            bool trashed = root.GetProperty("isTrashed").GetBoolean();
            DateTimeOffset updated = root.GetProperty("updatedAt").GetDateTimeOffset();
            if (id != pageId || space == Guid.Empty || parent == Guid.Empty || parent == id || storedVersion != version
                || updated.Offset != TimeSpan.Zero) { throw InvalidHistory(); }
            ValidateTitle(title);
            ValidateContent(content);
            string study = root.TryGetProperty("studyDataJson", out _) ? HistoryText(root, "studyDataJson") : "{}";
            StudyDataCodec.ValidateEnvelope(study);
            string kind = PageItemKinds.ReadEnvelope(root);
            return new PageDto(id, space, parent, title, content, version, trashed, updated) { StudyDataJson = study, ItemKind = kind };
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException or KeyNotFoundException)
        { throw InvalidHistory(); }
    }

    private static string HistoryText(JsonElement root, string name) => root.GetProperty(name).ValueKind == JsonValueKind.String
        ? root.GetProperty(name).GetString()! : throw InvalidHistory();

    private static InvalidDataException InvalidHistory() => new("The stored page revision is invalid.");
}
