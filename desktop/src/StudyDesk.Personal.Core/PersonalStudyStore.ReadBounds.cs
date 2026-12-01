using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;

namespace StudyDesk.Personal.Core;

public sealed partial class PersonalStudyStore
{
    private const string ItemMetadataColumns = """
        CASE WHEN typeof(id)='text' AND length(CAST(id AS BLOB))=$idBytes THEN id END,
        CASE WHEN typeof(kind)='integer' THEN kind END,
        CASE WHEN typeof(version)='integer' THEN version END,
        CASE WHEN typeof(is_trashed)='integer' THEN is_trashed END,typeof(id),length(CAST(id AS BLOB)),
        typeof(kind),typeof(version),typeof(is_trashed),typeof(payload),length(CAST(payload AS BLOB))
        """;
    private sealed record PersonalItemRead(Guid Id, PersonalItemKind Kind, long Version, bool IsTrashed, long PayloadBytes);
    private sealed record PersonalRevisionRead(PersonalItemKind Kind, long Version, long PayloadBytes, long RecordedBytes);

    /// <summary>Materializes bounded metadata first; payloads are fetched individually only after that reader is closed.</summary>
    private static async Task<IReadOnlyList<T>> ReadMeasuredItemsAsync<T>(SqliteConnection connection, SqliteTransaction transaction,
        PersonalItemKind kind, bool includeTrashed, PersonalStoreTables tables, CancellationToken cancellationToken) where T : class, IPersonalItem
    {
        SqliteTextEncoding encoding = await ReadTextEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        List<PersonalItemRead> metadata = [];
        using (SqliteCommand command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT " + ItemMetadataColumns + " FROM " + tables.Items + " WHERE kind=$kind AND ($trash=1 OR is_trashed=0) ORDER BY id;";
            command.Parameters.AddWithValue("$idBytes", encoding.AsciiPhysicalBytes(36));
            command.Parameters.AddWithValue("$kind", (int)kind);
            command.Parameters.AddWithValue("$trash", includeTrashed ? 1 : 0);
            using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { metadata.Add(ReadItemMetadata(reader, encoding)); }
        }
        List<T> items = [];
        foreach (PersonalItemRead row in metadata)
        {
            string payload = await ReadMeasuredItemPayloadAsync(connection, transaction, row, encoding, tables, cancellationToken).ConfigureAwait(false);
            T item = Decode<T>(payload);
            ValidateRow(item, row.Id.ToString("D"), row.Version, row.IsTrashed);
            items.Add(item);
        }
        return items;
    }

    private static async Task<PersonalItemRead?> MeasureItemAsync(SqliteConnection connection, SqliteTransaction transaction,
        Guid id, SqliteTextEncoding encoding, PersonalStoreTables tables, CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT " + ItemMetadataColumns + " FROM " + tables.Items + " WHERE id=$id;";
        command.Parameters.AddWithValue("$idBytes", encoding.AsciiPhysicalBytes(36));
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadItemMetadata(reader, encoding) : null;
    }

    private static PersonalItemRead ReadItemMetadata(SqliteDataReader reader, SqliteTextEncoding encoding)
    {
        if (reader.GetString(4) != "text" || reader.GetInt64(5) != encoding.AsciiPhysicalBytes(36) || reader.IsDBNull(0)
            || reader.GetString(6) != "integer" || reader.GetString(7) != "integer" || reader.GetString(8) != "integer")
        { throw InvalidStoredSnapshot(); }
        long kind = reader.GetInt64(1);
        long version = reader.GetInt64(2);
        long trashed = reader.GetInt64(3);
        if (kind is < 1 or > 3 || version < 1 || trashed is < 0 or > 1) { throw InvalidStoredSnapshot(); }
        long bytes = MeasuredPayloadBytes(reader, 9, 10, encoding);
        string key = reader.GetString(0);
        if (!Guid.TryParseExact(key, "D", out Guid id) || id == Guid.Empty || key != id.ToString("D")) { throw InvalidStoredSnapshot(); }
        return new(id, (PersonalItemKind)kind, version, trashed == 1, bytes);
    }

    private static async Task<string> ReadMeasuredItemPayloadAsync(SqliteConnection connection, SqliteTransaction transaction,
        PersonalItemRead metadata, SqliteTextEncoding encoding, PersonalStoreTables tables, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CAST(payload AS BLOB) FROM " + tables.Items + " WHERE id=$id AND kind=$kind AND version=$version AND is_trashed=$trash;";
        command.Parameters.AddWithValue("$id", metadata.Id.ToString("D"));
        command.Parameters.AddWithValue("$kind", (int)metadata.Kind);
        command.Parameters.AddWithValue("$version", metadata.Version);
        command.Parameters.AddWithValue("$trash", metadata.IsTrashed ? 1 : 0);
        using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { throw InvalidStoredSnapshot(); }
        return ReadStrictStoredText(reader, 0, metadata.PayloadBytes, encoding, MaximumSnapshotBytes, cancellationToken);
    }

    private static async Task<IReadOnlyList<PersonalRevision>> ReadMeasuredRevisionsAsync(SqliteConnection connection,
        SqliteTransaction transaction, Guid id, PersonalStoreTables tables, CancellationToken cancellationToken)
    {
        SqliteTextEncoding encoding = await ReadTextEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        List<PersonalRevisionRead> metadata = [];
        using (SqliteCommand command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = $"""
                SELECT CASE WHEN typeof(kind)='integer' THEN kind END,
                    CASE WHEN typeof(version)='integer' THEN version END,typeof(kind),typeof(version),typeof(payload),length(CAST(payload AS BLOB)),
                    typeof(recorded_at),length(CAST(recorded_at AS BLOB))
                FROM {tables.Revisions} WHERE item_id=$id ORDER BY version;
                """;
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetString(2) != "integer" || reader.GetString(3) != "integer"
                    || reader.GetString(6) != "text" || reader.IsDBNull(7) || (reader.GetInt64(7) < 1 || reader.GetInt64(7) > encoding.MaximumPhysicalBytes(64)))
                { throw InvalidStoredSnapshot(); }
                long kind = reader.GetInt64(0);
                long version = reader.GetInt64(1);
                if (kind is < 1 or > 3 || version < 1) { throw InvalidStoredSnapshot(); }
                metadata.Add(new((PersonalItemKind)kind, version, MeasuredPayloadBytes(reader, 4, 5, encoding), reader.GetInt64(7)));
            }
        }
        List<PersonalRevision> result = [];
        foreach (PersonalRevisionRead row in metadata)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT CAST(payload AS BLOB),CAST(recorded_at AS BLOB) FROM " + tables.Revisions + " WHERE item_id=$id AND version=$version AND kind=$kind;";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$version", row.Version);
            command.Parameters.AddWithValue("$kind", (int)row.Kind);
            string payload;
            DateTimeOffset recorded;
            using (SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { throw InvalidStoredSnapshot(); }
                payload = ReadStrictStoredText(reader, 0, row.PayloadBytes, encoding, MaximumSnapshotBytes, cancellationToken);
                recorded = ReadUtc(ReadStrictStoredText(reader, 1, row.RecordedBytes, encoding, 64, cancellationToken));
            }
            IPersonalItem snapshot = row.Kind switch
            {
                PersonalItemKind.Task => Decode<PersonalTask>(payload),
                PersonalItemKind.CalendarEvent => Decode<PersonalCalendarEvent>(payload),
                PersonalItemKind.Exam => Decode<PersonalExam>(payload),
                _ => throw InvalidStoredSnapshot(),
            };
            if (snapshot.Id != id || snapshot.Version != row.Version || recorded != snapshot.UpdatedAtUtc) { throw InvalidStoredSnapshot(); }
            result.Add(new(id, row.Kind, row.Version, payload, recorded));
        }
        return result;
    }

    private sealed record PersonalTransitionRead(long Version, TaskTransitionKind Kind, long OccurredBytes);

    private static async Task<IReadOnlyList<TaskTransition>> ReadMeasuredTaskHistoryAsync(SqliteConnection connection,
        SqliteTransaction transaction, Guid id, SqliteTextEncoding encoding, PersonalStoreTables tables, CancellationToken cancellationToken)
    {
        List<PersonalTransitionRead> metadata = [];
        using (SqliteCommand command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = $"""
                SELECT CASE WHEN typeof(version)='integer' THEN version END,
                    CASE WHEN typeof(transition_kind)='integer' THEN transition_kind END,typeof(version),typeof(transition_kind),
                    typeof(occurred_at),length(CAST(occurred_at AS BLOB))
                FROM {tables.Transitions} WHERE task_id=$id
                """ + (tables == SyncTables ? """
                 ORDER BY (SELECT CASE s.state WHEN 'legacy' THEN 0 WHEN 'accepted' THEN 1 ELSE 2 END
                   FROM personal_transition_events e JOIN personal_event_states s ON s.revision_id=e.revision_id
                   WHERE e.transition_id=personal_v2_task_transitions.transition_id),
                   (SELECT COALESCE(s.server_version,e.source_version) FROM personal_transition_events e
                   JOIN personal_event_states s ON s.revision_id=e.revision_id WHERE e.transition_id=personal_v2_task_transitions.transition_id),version;
                """ : " ORDER BY version;");
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetString(2) != "integer" || reader.GetString(3) != "integer" || reader.GetString(4) != "text"
                    || reader.IsDBNull(5) || (reader.GetInt64(5) < 1 || reader.GetInt64(5) > encoding.MaximumPhysicalBytes(64))) { throw InvalidStoredSnapshot(); }
                long version = reader.GetInt64(0);
                long kind = reader.GetInt64(1);
                if (version < 1 || kind is < 0 or > 1) { throw InvalidStoredSnapshot(); }
                metadata.Add(new(version, (TaskTransitionKind)kind, reader.GetInt64(5)));
            }
        }
        List<TaskTransition> result = [];
        foreach (PersonalTransitionRead row in metadata)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT CAST(occurred_at AS BLOB) FROM " + tables.Transitions + " WHERE task_id=$id AND version=$version AND transition_kind=$kind;";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$version", row.Version);
            command.Parameters.AddWithValue("$kind", (int)row.Kind);
            using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { throw InvalidStoredSnapshot(); }
            DateTimeOffset occurred = ReadUtc(ReadStrictStoredText(reader, 0, row.OccurredBytes, encoding, 64, cancellationToken));
            result.Add(new(id, row.Version, row.Kind, occurred));
        }
        return result;
    }
    private static long MeasuredPayloadBytes(SqliteDataReader reader, int typeIndex, int lengthIndex, SqliteTextEncoding encoding)
    {
        if (reader.GetString(typeIndex) != "text" || reader.IsDBNull(lengthIndex)) { throw InvalidStoredSnapshot(); }
        long bytes = reader.GetInt64(lengthIndex);
        return bytes >= 1 && bytes <= encoding.MaximumPhysicalBytes(MaximumSnapshotBytes) ? bytes : throw InvalidStoredSnapshot();
    }

    private static string ReadStrictStoredText(SqliteDataReader reader, int index, long measuredBytes, SqliteTextEncoding encoding,
        int maximumUtf8Bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (reader.IsDBNull(index)) { throw InvalidStoredSnapshot(); }
        byte[] bytes = reader.GetFieldValue<byte[]>(index);
        if (bytes.LongLength != measuredBytes) { throw InvalidStoredSnapshot(); }
        return encoding.Decode(bytes, maximumUtf8Bytes);
    }

    private static async Task<SqliteTextEncoding> ReadTextEncodingAsync(SqliteConnection connection, SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA encoding;";
        object? value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is string name ? SqliteTextEncoding.FromName(name) : throw InvalidStoredSnapshot();
    }
    private static InvalidDataException InvalidStoredSnapshot() => new("The personal snapshot storage is invalid.");
}
