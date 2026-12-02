using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Personal.Core;

public sealed partial class PersonalStudyStore
{
    private int databaseVersion = PersonalDatabaseSchema.LegacyVersion;
    private sealed record PersonalStoreTables(string Items, string Revisions, string Transitions);
    private static readonly PersonalStoreTables LegacyTables = new("personal_items", "personal_revisions", "task_transitions");
    private static readonly PersonalStoreTables SyncTables = new("personal_v2_items", "personal_v2_revisions", "personal_v2_task_transitions");
    private PersonalStoreTables ActiveTables => databaseVersion == PersonalDatabaseSchema.SyncVersion ? SyncTables : LegacyTables;
    private sealed record SyncContext(SqliteConnection Connection, SqliteTransaction Transaction, SqliteTextEncoding Encoding);
    private sealed record BindingState(Guid ReplicaId, long Epoch, string Mode, PersonalSyncSession? Session, long Cursor);

    private async Task<T> SyncAccessAsync<T>(bool write, Func<SyncContext, Task<T>> action, CancellationToken cancellationToken)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        if (databaseVersion != PersonalDatabaseSchema.SyncVersion) { throw SyncInvalid("Personal synchronization has not been explicitly enabled."); }
        return await AccessAsync(write, async (connection, transaction) =>
        {
            SqliteTextEncoding encoding = await ReadTextEncodingAsync(connection, transaction!, cancellationToken).ConfigureAwait(false);
            return await action(new(connection, transaction!, encoding)).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> SyncExecuteAsync(SyncContext context, string sql, CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand command = SyncCommand(context, sql, parameters);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static SqliteCommand SyncCommand(SyncContext context, string sql, params (string Name, object? Value)[] parameters)
    {
        SqliteCommand command = context.Connection.CreateCommand();
        command.Transaction = context.Transaction;
        command.CommandText = sql;
        foreach ((string name, object? value) in parameters) { command.Parameters.AddWithValue(name, value ?? DBNull.Value); }
        return command;
    }

    private static async Task<long> SyncNumberAsync(SyncContext context, string sql, CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand command = SyncCommand(context, sql, parameters);
        object? value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is long number ? number : throw SyncInvalid("Personal synchronization metadata is invalid.");
    }

    /// <summary>Uses only caller-owned fixed SQL identifiers and bound values; the result bytes are requested after the metadata reader closes.</summary>
    private static async Task<string?> SyncTextAsync(SyncContext context, string table, string column, string predicate,
        int maximumUtf8Bytes, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
    {
        long physical;
        using (SqliteCommand command = SyncCommand(context,
            "SELECT typeof(" + column + "),length(CAST(" + column + " AS BLOB)) FROM " + table + " WHERE " + predicate + ";", parameters))
        using (SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { return null; }
            if (reader.GetString(0) == "null") { return null; }
            if (reader.GetString(0) != "text" || reader.IsDBNull(1)) { throw SyncInvalid("Personal synchronization text is invalid."); }
            physical = reader.GetInt64(1);
            if (physical < 0 || physical > context.Encoding.MaximumPhysicalBytes(maximumUtf8Bytes)) { throw SyncInvalid("Personal synchronization text exceeds its byte limit."); }
        }
        using SqliteCommand content = SyncCommand(context,
            "SELECT CAST(" + column + " AS BLOB) FROM " + table + " WHERE " + predicate + ";", parameters);
        using SqliteDataReader bytesReader = await content.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await bytesReader.ReadAsync(cancellationToken).ConfigureAwait(false) || bytesReader.IsDBNull(0)) { throw SyncInvalid("Personal synchronization text changed within a read snapshot."); }
        byte[] bytes = bytesReader.GetFieldValue<byte[]>(0);
        if (bytes.LongLength != physical) { throw SyncInvalid("Personal synchronization text length is inconsistent."); }
        return context.Encoding.Decode(bytes, maximumUtf8Bytes);
    }

    private static async Task<IReadOnlyList<string>> SyncKeysAsync(SyncContext context, string table, string column,
        string suffix, int maximumAsciiCharacters, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand command = SyncCommand(context,
            "SELECT CASE WHEN typeof(" + column + ")='text' AND length(CAST(" + column + " AS BLOB))<=$keyBytes THEN " + column + " END FROM " + table + " " + suffix + ";", parameters);
        command.Parameters.AddWithValue("$keyBytes", context.Encoding.AsciiPhysicalBytes(maximumAsciiCharacters));
        using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        List<string> result = [];
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (reader.IsDBNull(0)) { throw SyncInvalid("A personal synchronization key is invalid."); }
            string key = reader.GetString(0);
            if (key.Length > maximumAsciiCharacters || key.Any(character => character > 127)) { throw SyncInvalid("A personal synchronization key is invalid."); }
            result.Add(key);
        }
        return result;
    }

    private static async Task<BindingState> ReadBindingStateAsync(SyncContext context, CancellationToken cancellationToken)
    {
        string replica = await SyncTextAsync(context, "personal_sync_binding", "replica_id", "singleton=1", 36, cancellationToken).ConfigureAwait(false)
            ?? throw SyncInvalid("The personal binding is unavailable.");
        string mode = await SyncTextAsync(context, "personal_sync_binding", "mode", "singleton=1", 16, cancellationToken).ConfigureAwait(false)
            ?? throw SyncInvalid("The personal binding is unavailable.");
        long epoch = await SyncNumberAsync(context, "SELECT CASE WHEN typeof(epoch)='integer' THEN epoch END FROM personal_sync_binding WHERE singleton=1;", cancellationToken).ConfigureAwait(false);
        long cursor = await SyncNumberAsync(context, "SELECT CASE WHEN typeof(cursor)='integer' THEN cursor END FROM personal_sync_binding WHERE singleton=1;", cancellationToken).ConfigureAwait(false);
        if (epoch < 0 || cursor < 0 || mode is not ("unbound" or "active" or "suspended")) { throw SyncInvalid("The personal binding metadata is invalid."); }
        PersonalSyncSession? session = null;
        if (mode != "unbound")
        {
            string origin = await SyncTextAsync(context, "personal_sync_binding", "origin", "singleton=1", 2048, cancellationToken).ConfigureAwait(false) ?? throw SyncInvalid("The personal origin is unavailable.");
            Guid server = ParseGuid(await SyncTextAsync(context, "personal_sync_binding", "server_id", "singleton=1", 36, cancellationToken).ConfigureAwait(false));
            Guid archive = ParseGuid(await SyncTextAsync(context, "personal_sync_binding", "owner_archive_id", "singleton=1", 36, cancellationToken).ConfigureAwait(false));
            Guid generation = ParseGuid(await SyncTextAsync(context, "personal_sync_binding", "personal_generation", "singleton=1", 36, cancellationToken).ConfigureAwait(false));
            Guid device = ParseGuid(await SyncTextAsync(context, "personal_sync_binding", "device_id", "singleton=1", 36, cancellationToken).ConfigureAwait(false));
            if (epoch == 0 || NormalizeOrigin(origin) != origin) { throw SyncInvalid("The personal binding metadata is invalid."); }
            session = new(epoch, origin, new(server, archive, generation), device);
        }
        return new(ParseGuid(replica), epoch, mode, session, cursor);
    }

    private static string NormalizeOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || uri.AbsolutePath != "/" || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        { throw SyncInvalid("A deliberately configured secure personal server origin is required."); }
        return uri.GetLeftPart(UriPartial.Authority);
    }

    private static void ValidateAccess(PersonalAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        if (access.Binding is null || access.Binding.ServerId == Guid.Empty || access.Binding.OwnerArchiveId == Guid.Empty
            || access.Binding.PersonalGeneration == Guid.Empty || access.AuthenticatedDeviceId == Guid.Empty || access.Cursor < 0
            || access.Permission != "owner-private" || access.Capability != PersonalSyncWire.Capability || access.Limits != PersonalSyncWire.Limits)
        { throw SyncInvalid("Fresh compatible private owner access is required."); }
    }

    private static async Task<BindingState> RequireSessionAsync(SyncContext context, PersonalSyncSession session,
        PersonalAccess? access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (access is not null) { ValidateAccess(access); }
        BindingState state = await ReadBindingStateAsync(context, cancellationToken).ConfigureAwait(false);
        if (state.Mode != "active" || state.Session != session
            || (access is not null && (access.Binding != session.Binding || access.AuthenticatedDeviceId != session.DeviceId || access.Cursor < state.Cursor)))
        { throw SyncInvalid("The personal archive association or generation changed; local work was preserved."); }
        return state;
    }

    private static Guid ParseGuid(string? text) => Guid.TryParseExact(text, "D", out Guid value) && value != Guid.Empty && text == value.ToString("D")
        ? value : throw SyncInvalid("A personal synchronization identity is invalid.");
    private static string UtcText(DateTimeOffset value) => value.Offset == TimeSpan.Zero ? value.ToString("O", CultureInfo.InvariantCulture)
        : throw SyncInvalid("A personal synchronization instant is not UTC.");
    private static byte[] WireBytes<T>(T value) => PersonalSyncWire.Serialize(value);
    private static string WireText<T>(T value) => Encoding.UTF8.GetString(WireBytes(value));
    private static T ReadWire<T>(string value) where T : class => PersonalSyncWire.Deserialize<T>(Encoding.UTF8.GetBytes(value));
    private static InvalidDataException SyncInvalid(string message) => new(message);
}
