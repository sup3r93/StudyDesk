using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;

namespace StudyDesk.Personal.Core;

public sealed partial class PersonalStudyStore
{
    private const int ApplicationId = 1398034481;
    private const int MaximumSnapshotBytes = PersonalSnapshotCodec.MaximumUtf8Bytes;
    private const int DatabaseVersion = 1;

    /// <summary>Creates or validates only the personal schema, atomically and without opening any shared workspace database.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (initialized) { return; }
            ValidateStorageLocation();
            Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
            ValidateStorageLocation();
            await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            if (await TryInitializeVersion2Async(connection, cancellationToken).ConfigureAwait(false)) { return; }
            // Preflight before changing journal mode so unrelated or future databases remain byte-identical.
            await ValidateDatabaseIdentityAsync(connection, null, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, null, "PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            using SqliteTransaction transaction = connection.BeginTransaction();
            await ValidateDatabaseIdentityAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, """
                CREATE TABLE IF NOT EXISTS personal_items (
                    id TEXT PRIMARY KEY, kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),
                    version INTEGER NOT NULL CHECK(version>0), is_trashed INTEGER NOT NULL CHECK(is_trashed IN(0,1)),
                    payload TEXT NOT NULL, updated_at TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS personal_revisions (
                    item_id TEXT NOT NULL REFERENCES personal_items(id), kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),
                    version INTEGER NOT NULL CHECK(version>0), payload TEXT NOT NULL, recorded_at TEXT NOT NULL,
                    PRIMARY KEY(item_id,version));
                CREATE TABLE IF NOT EXISTS task_transitions (
                    task_id TEXT NOT NULL, version INTEGER NOT NULL CHECK(version>0),
                    transition_kind INTEGER NOT NULL CHECK(transition_kind IN(0,1)), occurred_at TEXT NOT NULL,
                    PRIMARY KEY(task_id,version), FOREIGN KEY(task_id,version) REFERENCES personal_revisions(item_id,version));
                PRAGMA application_id=1398034481;
                PRAGMA user_version=1;
                """, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            initialized = true;
        }
        finally { gate.Release(); }
    }

    /// <summary>Refuses unknown schemas and unrelated user tables before the store can alter their database.</summary>
    private static async Task ValidateDatabaseIdentityAsync(SqliteConnection connection, SqliteTransaction? transaction, CancellationToken cancellationToken)
    {
        long application = await ScalarAsync(connection, transaction, "PRAGMA application_id;", cancellationToken).ConfigureAwait(false);
        long version = await ScalarAsync(connection, transaction, "PRAGMA user_version;", cancellationToken).ConfigureAwait(false);
        if ((application != 0 && application != ApplicationId) || (version != 0 && version != DatabaseVersion)
            || (application == ApplicationId && version != DatabaseVersion))
        { throw new InvalidDataException("The personal database identity or schema version is unsupported."); }
        if (application == 0 && (version != 0 || await ScalarAsync(connection, transaction,
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';", cancellationToken).ConfigureAwait(false) != 0))
        { throw new InvalidDataException("An existing unrelated database cannot become the personal store."); }
        if (application == ApplicationId && await ScalarAsync(connection, transaction,
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN('personal_items','personal_revisions','task_transitions');", cancellationToken).ConfigureAwait(false) != 3)
        { throw new InvalidDataException("The personal database schema is incomplete."); }
    }

    /// <summary>Rejects a reparse point at the selected directory, an existing ancestor or the fixed database file.</summary>
    private void ValidateStorageLocation()
    {
        DirectoryInfo? directory = new(Path.GetDirectoryName(databasePath)!);
        while (directory is not null)
        {
            if (directory.LinkTarget is not null || (directory.Exists && directory.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            { throw new IOException("The personal application directory cannot traverse a filesystem reparse point."); }
            directory = directory.Parent;
        }
        FileInfo file = new(databasePath);
        if (file.LinkTarget is not null || (file.Exists && file.Attributes.HasFlag(FileAttributes.ReparsePoint)) || Directory.Exists(databasePath))
        { throw new IOException("The personal database path cannot be a reparse point or directory."); }
    }

    /// <summary>Applies one transaction and one cancellation boundary to an entire personal operation.</summary>
    private async Task<T> AccessAsync<T>(bool write, Func<SqliteConnection, SqliteTransaction?, Task<T>> action, CancellationToken cancellationToken)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ValidateStorageLocation();
            await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            using SqliteTransaction transaction = write ? connection.BeginTransaction() : connection.BeginTransaction(deferred: true);
            T result = await action(connection, transaction).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (write) { transaction.Commit(); }
            return result;
        }
        finally { gate.Release(); }
    }

    /// <summary>Rejects invalid identities before opening storage for history or trash operations.</summary>
    private Task<T> AccessForItemAsync<T>(Guid id, bool write, Func<SqliteConnection, SqliteTransaction?, Task<T>> action, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty) { throw new ArgumentException("A nonempty personal identity is required.", nameof(id)); }
        return AccessAsync(write, action, cancellationToken);
    }

    /// <summary>Uses strict local durability and foreign keys without retaining pooled handles after operations.</summary>
    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        SqliteConnection connection = new(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, null, "PRAGMA synchronous=FULL;", cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Reads one exact kind without allowing an identity to be converted into another personal record type.</summary>
    private Task<T?> GetOneAsync<T>(Guid id, PersonalItemKind kind, CancellationToken cancellationToken) where T : class, IPersonalItem
    {
        if (id == Guid.Empty) { throw new ArgumentException("A nonempty personal identity is required.", nameof(id)); }
        return AccessAsync(false, (connection, transaction) => ReadOneAsync<T>(connection, transaction, id, kind, cancellationToken), cancellationToken);
    }

    /// <summary>Reads all selected records as immutable, validated snapshots.</summary>
    private Task<IReadOnlyList<T>> GetManyAsync<T>(PersonalItemKind kind, bool includeTrashed, CancellationToken cancellationToken) where T : class, IPersonalItem =>
        AccessAsync<IReadOnlyList<T>>(false, (connection, transaction) =>
            ReadMeasuredItemsAsync<T>(connection, transaction!, kind, includeTrashed, ActiveTables, cancellationToken), cancellationToken);

    /// <summary>Reads the row inside the caller's transaction so bounds and CAS comparisons share one snapshot.</summary>
    private async Task<T?> ReadOneAsync<T>(SqliteConnection connection, SqliteTransaction? transaction, Guid id,
        PersonalItemKind kind, CancellationToken cancellationToken, SqliteTextEncoding? encoding = null) where T : class, IPersonalItem
    {
        encoding ??= await ReadTextEncodingAsync(connection, transaction!, cancellationToken).ConfigureAwait(false);
        PersonalItemRead? metadata = await MeasureItemAsync(connection, transaction!, id, encoding, ActiveTables, cancellationToken).ConfigureAwait(false);
        if (metadata is null) { return null; }
        if (metadata.Kind != kind) { throw new InvalidOperationException("This identity belongs to another personal record kind."); }
        string payload = await ReadMeasuredItemPayloadAsync(connection, transaction!, metadata, encoding, ActiveTables, cancellationToken).ConfigureAwait(false);
        T item = Decode<T>(payload);
        ValidateRow(item, metadata.Id.ToString("D"), metadata.Version, metadata.IsTrashed);
        return item;
    }
    /// <summary>Delegates bounded format-one reads to the exact shared persisted codec.</summary>
    private static T Decode<T>(string payload) where T : class, IPersonalItem
    {
        PersonalItemKind kind = typeof(T) == typeof(PersonalTask) ? PersonalItemKind.Task
            : typeof(T) == typeof(PersonalCalendarEvent) ? PersonalItemKind.CalendarEvent
            : typeof(T) == typeof(PersonalExam) ? PersonalItemKind.Exam
            : throw new InvalidDataException("The personal record kind is unsupported.");
        return (T)PersonalSnapshotCodec.Decode(kind, payload);
    }
    /// <summary>Checks duplicated relational metadata rather than trusting only a JSON payload.</summary>
    private static void ValidateRow(IPersonalItem item, string id, long version, bool trashed)
    {
        if (item.Id.ToString("D") != id || item.Version != version || item.IsTrashed != trashed)
        { throw new InvalidDataException("Personal row metadata does not match its snapshot."); }
    }

    /// <summary>Stores the item and full recovery snapshot together; a failed revision rolls back the item write.</summary>
    private async Task WriteRevisionAsync<T>(SqliteConnection connection, SqliteTransaction transaction,
        PersonalItemKind kind, T item, long expectedVersion, CancellationToken cancellationToken) where T : class, IPersonalItem
    {
        if (databaseVersion == 2) { await WriteSyncRevisionAsync(connection, transaction, kind, item, expectedVersion, cancellationToken).ConfigureAwait(false); return; }
        string payload = PersonalSnapshotCodec.Encode(item);
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO personal_items(id,kind,version,is_trashed,payload,updated_at)
            VALUES($id,$kind,$version,$trash,$payload,$at)
            ON CONFLICT(id) DO UPDATE SET version=$version,is_trashed=$trash,payload=$payload,updated_at=$at
            WHERE personal_items.version=$expected AND personal_items.kind=$kind;
            """;
        command.Parameters.AddWithValue("$id", item.Id.ToString("D"));
        command.Parameters.AddWithValue("$kind", (int)kind);
        command.Parameters.AddWithValue("$version", item.Version);
        command.Parameters.AddWithValue("$trash", item.IsTrashed ? 1 : 0);
        command.Parameters.AddWithValue("$payload", payload);
        command.Parameters.AddWithValue("$at", item.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$expected", expectedVersion);
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        { throw new DBConcurrencyException("The personal record changed before the transaction could commit."); }
        command.CommandText = "INSERT INTO personal_revisions(item_id,kind,version,payload,recorded_at) VALUES($id,$kind,$version,$payload,$at);";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Changes only the reversible marker and metadata, preserving the original personal content.</summary>
    private Task<T> SetTrashAsync<T>(Guid id, PersonalItemKind kind, bool trashed, long expectedVersion,
        Func<T, long, DateTimeOffset, T> change, CancellationToken cancellationToken) where T : class, IPersonalItem =>
        AccessForItemAsync(id, true, async (connection, transaction) =>
        {
            T? current = await ReadOneAsync<T>(connection, transaction, id, kind, cancellationToken).ConfigureAwait(false);
            RequireVersion(current, expectedVersion);
            if (current is null) { throw new InvalidOperationException("The personal record does not exist."); }
            if (current.IsTrashed == trashed) { return current; }
            T saved = change(current, await NextLocalVersionAsync(connection, transaction!, id, current.Version, cancellationToken).ConfigureAwait(false), clock.GetUtcNow().ToUniversalTime());
            await WriteRevisionAsync(connection, transaction!, kind, saved, expectedVersion, cancellationToken).ConfigureAwait(false);
            return saved;
        }, cancellationToken);

    /// <summary>Records a transition in the same transaction as its task snapshot and recovery revision.</summary>
    private async Task WriteTransitionAsync(SqliteConnection connection, SqliteTransaction transaction, Guid id, long version,
        TaskTransitionKind transition, DateTimeOffset at, CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        if (databaseVersion == 2) { await WriteSyncTransitionAsync(connection, transaction, id, version, transition, at, cancellationToken).ConfigureAwait(false); return; }
        command.CommandText = "INSERT INTO task_transitions(task_id,version,transition_kind,occurred_at) VALUES($id,$version,$kind,$at);";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$kind", (int)transition);
        command.Parameters.AddWithValue("$at", at.ToString("O", CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads all committed completion/reopening actions even after reopening or moving the task to trash.</summary>
    public Task<IReadOnlyList<TaskTransition>> GetTaskHistoryAsync(Guid id, CancellationToken cancellationToken = default) =>
        AccessForItemAsync<IReadOnlyList<TaskTransition>>(id, false, async (connection, transaction) =>
        {
            SqliteTextEncoding encoding = await ReadTextEncodingAsync(connection, transaction!, cancellationToken).ConfigureAwait(false);
            _ = await ReadOneAsync<PersonalTask>(connection, transaction, id, PersonalItemKind.Task, cancellationToken, encoding).ConfigureAwait(false);
            return await ReadMeasuredTaskHistoryAsync(connection, transaction!, id, encoding, ActiveTables, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    /// <summary>Reads immutable full local revisions without discarding history or exposing any network capability.</summary>
    public Task<IReadOnlyList<PersonalRevision>> GetRevisionsAsync(Guid id, CancellationToken cancellationToken = default) =>
        AccessForItemAsync<IReadOnlyList<PersonalRevision>>(id, false, (connection, transaction) =>
            ReadMeasuredRevisionsAsync(connection, transaction!, id, ActiveTables, cancellationToken), cancellationToken);
    /// <summary>Requires invariant UTC timestamps rather than accepting machine-culture or local-zone interpretation.</summary>
    private static DateTimeOffset ReadUtc(string value)
    {
        if (!DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset at) || at.Offset != TimeSpan.Zero)
        { throw new InvalidDataException("A personal history timestamp is invalid."); }
        return at;
    }

    /// <summary>Executes only fixed internal schema/pragma statements.</summary>
    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a fixed internal database/schema scalar.</summary>
    private static async Task<long> ScalarAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }
}
