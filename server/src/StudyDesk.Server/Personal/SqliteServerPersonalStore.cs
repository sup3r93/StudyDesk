using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Server.Personal;

/// <summary>Stores the owner's separate archive in the existing private workspace database; network authorization belongs to the host.</summary>
public sealed partial class SqliteServerPersonalStore(string dataDirectory)
{
    private const int MaximumStoredJsonBytes = 2 * 1024 * 1024;
    private readonly string databasePath = Path.Combine(dataDirectory, "workspace.sqlite3");

    /// <summary>Creates durable archive identity before HTTP requests and never chooses an owner from the first caller.</summary>
    public async Task InitializeAsync(Guid expectedServerId, CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        using SqliteTransaction transaction = connection.BeginTransaction();
        await ExecuteAsync(connection, transaction, """
            CREATE TABLE IF NOT EXISTS personal_archive(singleton INTEGER PRIMARY KEY CHECK(singleton=1),
                server_id TEXT NOT NULL,archive_id TEXT NOT NULL,generation TEXT NOT NULL,cursor INTEGER NOT NULL CHECK(cursor>=0));
            CREATE TABLE IF NOT EXISTS personal_heads(item_id TEXT PRIMARY KEY,kind INTEGER NOT NULL,payload TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS personal_entries(entry_key TEXT PRIMARY KEY,item_id TEXT NOT NULL,category TEXT NOT NULL,
                cursor INTEGER NOT NULL UNIQUE,payload TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS personal_entries_item ON personal_entries(item_id,category,cursor);
            CREATE TABLE IF NOT EXISTS personal_receipts(device_id TEXT NOT NULL,operation_id TEXT NOT NULL,digest TEXT NOT NULL,
                payload TEXT NOT NULL,PRIMARY KEY(device_id,operation_id));
            CREATE TABLE IF NOT EXISTS personal_event_ids(event_id TEXT PRIMARY KEY,category TEXT NOT NULL,fact_digest TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS personal_decisions(decision_id TEXT PRIMARY KEY,revision_id TEXT NOT NULL UNIQUE);
            CREATE TABLE IF NOT EXISTS personal_decision_reservations(decision_id TEXT PRIMARY KEY,device_id TEXT NOT NULL,
                operation_id TEXT NOT NULL,digest TEXT NOT NULL);
            INSERT OR IGNORE INTO personal_archive(singleton,server_id,archive_id,generation,cursor) VALUES(1,$server,$archive,$generation,0);
            """, cancellationToken, ("$server", Key(expectedServerId)), ("$archive", Key(Guid.NewGuid())), ("$generation", Key(Guid.NewGuid()))).ConfigureAwait(false);
        (PersonalBinding binding, _) = await IdentityAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        if (binding.ServerId != expectedServerId || expectedServerId == Guid.Empty) { throw new InvalidDataException("The personal archive identity is inconsistent."); }
        transaction.Commit();
    }

    /// <summary>Returns the freshly authorized owner's archive attestation.</summary>
    public async Task<PersonalAccess> AccessAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
        (PersonalBinding binding, long cursor) = await IdentityAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        return new(binding, deviceId, "owner-private", PersonalSyncWire.Capability, cursor, PersonalSyncWire.Limits);
    }

    private static async Task<(PersonalBinding Binding, long Cursor)> IdentityAsync(SqliteConnection connection,
        SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        await using SqliteCommand command = Command(connection, transaction,
            "SELECT server_id,archive_id,generation,cursor FROM personal_archive WHERE singleton=1;");
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { throw new InvalidDataException("The personal archive is unavailable."); }
        return (new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), Guid.Parse(reader.GetString(2))), reader.GetInt64(3));
    }

    private static void RequireBinding(PersonalBinding actual, PersonalBinding expected)
    { if (actual != expected) { throw new PersonalProtocolException("binding_mismatch"); } }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        SqliteConnection connection = new(new SqliteConnectionStringBuilder
        { DataSource = databasePath, Pooling = false, ForeignKeys = true, DefaultTimeout = 5 }.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, null, "PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;", cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch { await connection.DisposeAsync().ConfigureAwait(false); throw; }
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql,
        params (string Name, object? Value)[] parameters)
    {
        SqliteCommand command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql;
        foreach ((string name, object? value) in parameters) { command.Parameters.AddWithValue(name, value ?? DBNull.Value); }
        return command;
    }

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql,
        CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
    {
        await using SqliteCommand command = Command(connection, transaction, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<long> ScalarLongAsync(SqliteConnection connection, SqliteTransaction transaction, string sql,
        CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
    {
        await using SqliteCommand command = Command(connection, transaction, sql, parameters);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    // The first statement measures storage before selecting a BLOB. The same transaction pins both reads,
    // and the encoding policy preserves UTF-16 databases without SQLite's replacement-character conversion.
    private static async Task<T?> ReadJsonAsync<T>(SqliteConnection connection, SqliteTransaction transaction,
        string metadataSql, string blobSql, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters) where T : class
    {
        SqliteTextEncoding encoding;
        await using (SqliteCommand pragma = Command(connection, transaction, "PRAGMA encoding;"))
        { encoding = SqliteTextEncoding.FromName((string)(await pragma.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!); }
        long length;
        await using (SqliteCommand measure = Command(connection, transaction, metadataSql, parameters))
        await using (SqliteDataReader reader = await measure.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { return null; }
            if (reader.GetString(0) != "text" || reader.GetInt64(1) is var size && (size < 0 || size > encoding.MaximumPhysicalBytes(MaximumStoredJsonBytes)))
            { throw new InvalidDataException("The personal storage payload is invalid."); }
            length = reader.GetInt64(1);
        }
        await using SqliteCommand read = Command(connection, transaction, blobSql, parameters);
        byte[] bytes = (byte[])(await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("The personal storage payload disappeared."));
        if (bytes.LongLength != length) { throw new InvalidDataException("The personal storage payload changed."); }
        string json = encoding.Decode(bytes, MaximumStoredJsonBytes);
        return PersonalSyncWire.Deserialize<T>(new UTF8Encoding(false, true).GetBytes(json));
    }

    private static async Task<PersonalRecord?> HeadAsync(SqliteConnection connection, SqliteTransaction transaction,
        PersonalBinding binding, Guid itemId, CancellationToken cancellationToken)
    {
        PersonalRecord? head = await ReadJsonAsync<PersonalRecord>(connection, transaction,
            "SELECT typeof(payload),length(CAST(payload AS BLOB)) FROM personal_heads WHERE item_id=$id;",
            "SELECT CAST(payload AS BLOB) FROM personal_heads WHERE item_id=$id;", cancellationToken, ("$id", Key(itemId))).ConfigureAwait(false);
        if (head is null) { return null; }
        try { PersonalSyncValidation.ValidateRecord(head); }
        catch (InvalidDataException) { throw new PersonalProtocolException("head_proof_mismatch"); }
        PersonalHistoryEntry? proof = await EntryAsync(connection, transaction, binding,
            "accepted:" + head.RevisionId, cancellationToken).ConfigureAwait(false);
        // A page offset or new push must never rebind a retained head independently of its accepted source.
        // Both bounded reads use this same transaction, including the source's archive/device digest validation.
        if (head.ItemId != itemId || proof?.Category != "accepted" || proof.AcceptedRecord != head)
        { throw new PersonalProtocolException("head_proof_mismatch"); }
        return head;
    }

    private static async Task<PersonalReceipt?> ReceiptAsync(SqliteConnection connection, SqliteTransaction transaction,
        PersonalBinding binding, Guid deviceId, Guid operationId, CancellationToken cancellationToken)
    {
        PersonalReceipt? receipt = await ReadJsonAsync<PersonalReceipt>(connection, transaction,
            "SELECT typeof(payload),length(CAST(payload AS BLOB)) FROM personal_receipts WHERE device_id=$device AND operation_id=$op;",
            "SELECT CAST(payload AS BLOB) FROM personal_receipts WHERE device_id=$device AND operation_id=$op;", cancellationToken,
            ("$device", Key(deviceId)), ("$op", Key(operationId))).ConfigureAwait(false);
        if (receipt is not null && receipt.Binding != binding)
        { throw new PersonalProtocolException("receipt_binding_mismatch"); }
        return receipt;
    }

    private static string Json<T>(T value) => Encoding.UTF8.GetString(PersonalSyncWire.Serialize(value));
    private static string Key(Guid value) => value.ToString("D", CultureInfo.InvariantCulture);
}
