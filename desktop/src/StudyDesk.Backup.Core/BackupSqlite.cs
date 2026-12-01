using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using StudyDesk.Maintenance;

namespace StudyDesk.Backup;

/// <summary>Creates consistent per-database SQLite snapshots and validates only closed owned copies.</summary>
internal static partial class BackupSqlite
{
    private sealed record Column(string Name, string Type, bool NotNull, int PrimaryKey);
    private static readonly IReadOnlyDictionary<string, Column[]> Workspace = new Dictionary<string, Column[]>(StringComparer.Ordinal)
    {
        ["entities"] = Columns("id:TEXT:0:1,kind:TEXT:1:0,payload:TEXT:1:0,local_version:INTEGER:1:0,server_version:INTEGER:1:0"),
        ["outbox"] = Columns("sequence:INTEGER:0:1,entity_id:TEXT:1:0,operation_id:TEXT:1:0,operation_json:TEXT:1:0"),
        ["sent_operations"] = Columns("sequence:INTEGER:0:1,entity_id:TEXT:1:0,operation_id:TEXT:1:0,operation_json:TEXT:1:0"),
        ["local_revisions"] = Columns("entity_id:TEXT:1:1,local_version:INTEGER:1:2,payload:TEXT:1:0,created_at:TEXT:1:0"),
        ["sync_issues"] = Columns("operation_id:TEXT:0:1,entity_id:TEXT:1:0,status:TEXT:1:0,current_version:INTEGER:1:0,message:TEXT:0:0"),
        ["server_shadow"] = Columns("entity_id:TEXT:0:1,payload:TEXT:1:0,server_version:INTEGER:1:0"),
        ["sync_metadata"] = Columns("singleton:INTEGER:0:1,server_id:TEXT:1:0,generation:TEXT:1:0,cursor:INTEGER:1:0"),
    };
    private static readonly IReadOnlyDictionary<string, Column[]> Personal = new Dictionary<string, Column[]>(StringComparer.Ordinal)
    {
        ["personal_items"] = Columns("id:TEXT:0:1,kind:INTEGER:1:0,version:INTEGER:1:0,is_trashed:INTEGER:1:0,payload:TEXT:1:0,updated_at:TEXT:1:0"),
        ["personal_revisions"] = Columns("item_id:TEXT:1:1,kind:INTEGER:1:0,version:INTEGER:1:2,payload:TEXT:1:0,recorded_at:TEXT:1:0"),
        ["task_transitions"] = Columns("task_id:TEXT:1:1,version:INTEGER:1:2,transition_kind:INTEGER:1:0,occurred_at:TEXT:1:0"),
    };

    private static readonly Dictionary<string, string> KnownSql = new(StringComparer.Ordinal)
    {
        ["entities"] = "CREATE TABLE entities (id TEXT PRIMARY KEY, kind TEXT NOT NULL CHECK(kind IN('space','page')), payload TEXT NOT NULL, local_version INTEGER NOT NULL CHECK(local_version>0), server_version INTEGER NOT NULL CHECK(server_version>=0))",
        ["outbox"] = "CREATE TABLE outbox (sequence INTEGER PRIMARY KEY AUTOINCREMENT, entity_id TEXT NOT NULL UNIQUE REFERENCES entities(id), operation_id TEXT NOT NULL UNIQUE, operation_json TEXT NOT NULL)",
        ["sent_operations"] = "CREATE TABLE sent_operations (sequence INTEGER PRIMARY KEY, entity_id TEXT NOT NULL UNIQUE REFERENCES entities(id), operation_id TEXT NOT NULL UNIQUE, operation_json TEXT NOT NULL)",
        ["local_revisions"] = "CREATE TABLE local_revisions (entity_id TEXT NOT NULL REFERENCES entities(id), local_version INTEGER NOT NULL, payload TEXT NOT NULL, created_at TEXT NOT NULL, PRIMARY KEY(entity_id,local_version))",
        ["sync_issues"] = "CREATE TABLE sync_issues (operation_id TEXT PRIMARY KEY, entity_id TEXT NOT NULL UNIQUE REFERENCES entities(id), status TEXT NOT NULL, current_version INTEGER NOT NULL, message TEXT)",
        ["server_shadow"] = "CREATE TABLE server_shadow (entity_id TEXT PRIMARY KEY, payload TEXT NOT NULL, server_version INTEGER NOT NULL)",
        ["sync_metadata"] = "CREATE TABLE sync_metadata (singleton INTEGER PRIMARY KEY CHECK(singleton=1), server_id TEXT NOT NULL, generation TEXT NOT NULL, cursor INTEGER NOT NULL CHECK(cursor>=0))",
        ["personal_items"] = "CREATE TABLE personal_items (id TEXT PRIMARY KEY, kind INTEGER NOT NULL CHECK(kind IN(1,2,3)), version INTEGER NOT NULL CHECK(version>0), is_trashed INTEGER NOT NULL CHECK(is_trashed IN(0,1)), payload TEXT NOT NULL, updated_at TEXT NOT NULL)",
        ["personal_revisions"] = "CREATE TABLE personal_revisions (item_id TEXT NOT NULL REFERENCES personal_items(id), kind INTEGER NOT NULL CHECK(kind IN(1,2,3)), version INTEGER NOT NULL CHECK(version>0), payload TEXT NOT NULL, recorded_at TEXT NOT NULL, PRIMARY KEY(item_id,version))",
        ["task_transitions"] = "CREATE TABLE task_transitions (task_id TEXT NOT NULL, version INTEGER NOT NULL CHECK(version>0), transition_kind INTEGER NOT NULL CHECK(transition_kind IN(0,1)), occurred_at TEXT NOT NULL, PRIMARY KEY(task_id,version), FOREIGN KEY(task_id,version) REFERENCES personal_revisions(item_id,version))",
    };

    /// <summary>Opens an existing source read-only and performs the synchronous native backup without cancellation mid-call.</summary>
    internal static BackupDatabaseCapture Capture(BackupInput source, string name, OwnedBackupDirectory stage, string relative, CancellationToken cancellationToken)
    {
        try { return CaptureCore(source, name, stage, relative, cancellationToken); }
        catch (SqliteException) { throw Invalid(); }
    }

    private static BackupDatabaseCapture CaptureCore(BackupInput source, string name, OwnedBackupDirectory stage, string relative, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        source.Recheck(BackupLimits.Database, cancellationToken);
        using IDisposable parents = MaintenanceFileSystem.GuardParents(source.Path);
        using FileStream sourceIdentity = MaintenanceFileSystem.OpenChecked(source.Path);
        if (MaintenanceFileSystem.ReadIdentity(sourceIdentity.SafeFileHandle) != source.Identity) { throw new BackupException("plan_stale", "A source database identity changed."); }
        stage.Write(relative, _ => { });
        string destination = MaintenanceFileSystem.PathInRoot(stage.Path, relative);
        DateTimeOffset start = DateTimeOffset.UtcNow;
        try
        {
            using (SqliteConnection input = Open(source.Path, readOnly: true))
            using (SqliteConnection output = Open(destination, readOnly: false))
            {
                long pages = Number(input, "PRAGMA page_count;");
                long pageSize = Number(input, "PRAGMA page_size;");
                if (pages < 1 || pageSize < 1 || pages > BackupLimits.Database / pageSize) { throw new BackupException("limit_exceeded", "The logical SQLite snapshot exceeds the database limit."); }
                Execute(output, "PRAGMA trusted_schema=OFF; PRAGMA journal_mode=OFF; PRAGMA synchronous=FULL;");
                BackupTestHooks.At("sqlite_before_backup", source.Path);
                cancellationToken.ThrowIfCancellationRequested();
                input.BackupDatabase(output);
                BackupTestHooks.At("sqlite_after_backup", source.Path);
                // This changes only the newly owned copy so it is self-contained without WAL sidecars.
                Execute(output, "PRAGMA journal_mode=DELETE;");
            }
        }
        finally { stage.Refresh(relative); }
        DateTimeOffset end = DateTimeOffset.UtcNow;
        cancellationToken.ThrowIfCancellationRequested();
        using (FileStream durable = new(destination, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { durable.Flush(flushToDisk: true); }
        BackupPrivacy.File(destination);
        return new BackupDatabaseCapture(name, true, ReadProfile(destination, name), start, end);
    }

    /// <summary>Validates integrity, foreign keys and the exact known table/column profiles on a closed snapshot opened read-only.</summary>
    internal static BackupSourceSync? Validate(string path, string name, CancellationToken cancellationToken) =>
        Validate(path, name, null, cancellationToken);

    /// <summary>Requires a declared manifest profile to match the closed copied database.</summary>
    internal static BackupSourceSync? Validate(string path, string name, string? expectedProfile, CancellationToken cancellationToken)
    {
        try { return ValidateCore(path, name, expectedProfile, cancellationToken); }
        catch (SqliteException) { throw Invalid(); }
    }

    private static BackupSourceSync? ValidateCore(string path, string name, string? expectedProfile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BackupPrivacy.File(path);
        using IDisposable parents = MaintenanceFileSystem.GuardParents(path);
        using FileStream identity = MaintenanceFileSystem.OpenChecked(path);
        using SqliteConnection connection = Open(path, readOnly: true);
        Execute(connection, "PRAGMA query_only=ON; PRAGMA trusted_schema=OFF;");
        long application = Number(connection, "PRAGMA application_id;");
        long version = Number(connection, "PRAGMA user_version;");
        string profile = Profile(name, application, version);
        if (expectedProfile is not null && expectedProfile != profile) { throw Invalid(); }
        if (profile == "personal-v2")
        {
            ValidatePersonalVersion2(connection, cancellationToken);
            ValidateIntegrity(connection);
            return null;
        }
        IReadOnlyDictionary<string, Column[]> expected = name == "personal" ? Personal : Workspace;
        HashSet<string> tables = new(StringComparer.Ordinal);
        foreach (SchemaObject item in ReadSchema(connection, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Type == "index" && item.Name.StartsWith("sqlite_autoindex_", StringComparison.Ordinal) && item.Sql is null) { continue; }
            if (item.Type == "table" && name == "workspace" && item.Name == "sqlite_sequence") { continue; }
            if (item.Type != "table" || !expected.ContainsKey(item.Name) || item.Sql is null
                || NormalizeSql(item.Sql) != NormalizeSql(KnownSql[item.Name]) || !tables.Add(item.Name)) { throw Invalid(); }
        }
        if (!tables.SetEquals(expected.Keys)) { throw Invalid(); }
        foreach ((string table, Column[] columns) in expected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info('" + table + "');";
            using SqliteDataReader reader = command.ExecuteReader();
            int index = 0;
            while (reader.Read())
            {
                if (index >= columns.Length) { throw Invalid(); }
                Column column = columns[index++];
                if (reader.GetString(1) != column.Name || reader.GetString(2) != column.Type || reader.GetBoolean(3) != column.NotNull
                    || !reader.IsDBNull(4) || reader.GetInt32(5) != column.PrimaryKey) { throw Invalid(); }
            }
            if (index != columns.Length) { throw Invalid(); }
        }
        ValidateIntegrity(connection);
        if (name != "workspace") { return null; }
        using SqliteCommand binding = connection.CreateCommand();
        binding.CommandText = "SELECT singleton,server_id,generation,cursor FROM sync_metadata;";
        using SqliteDataReader bindings = binding.ExecuteReader();
        if (!bindings.Read()) { return null; }
        if (bindings.GetInt64(0) != 1 || !CanonicalGuid(bindings.GetString(1), out Guid server)
            || !CanonicalGuid(bindings.GetString(2), out Guid generation) || bindings.GetInt64(3) < 0) { throw Invalid(); }
        BackupSourceSync result = new(server, generation, bindings.GetInt64(3), null);
        if (bindings.Read()) { throw Invalid(); }
        return result;
    }

    private static SqliteConnection Open(string path, bool readOnly)
    {
        SqliteConnection connection = new(new SqliteConnectionStringBuilder
        { DataSource = path, Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite, Pooling = false, ForeignKeys = true, DefaultTimeout = 5 }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }
    private static void Execute(SqliteConnection connection, string sql) { using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery(); }
    private static long Number(SqliteConnection connection, string sql) { using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql; return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture); }
    private static string? Text(SqliteConnection connection, string sql) { using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql; return command.ExecuteScalar() as string; }
    private static bool CanonicalGuid(string value, out Guid id) => Guid.TryParseExact(value, "D", out id) && id != Guid.Empty && id.ToString("D") == value;
    private static string NormalizeSql(string sql)
    {
        StringBuilder result = new();
        bool quoted = false;
        for (int index = 0; index < sql.Length; index++)
        {
            char character = sql[index];
            if (character == '\'')
            {
                result.Append(character);
                if (quoted && index + 1 < sql.Length && sql[index + 1] == '\'') { result.Append(sql[++index]); }
                else { quoted = !quoted; }
            }
            else if (quoted || !char.IsWhiteSpace(character)) { result.Append(character); }
        }
        string normalized = result.ToString();
        const string optionalPrefix = "CREATETABLEIFNOTEXISTS";
        return normalized.StartsWith(optionalPrefix, StringComparison.Ordinal)
            ? "CREATETABLE" + normalized[optionalPrefix.Length..] : normalized;
    }
    private static Column[] Columns(string value) => value.Split(',').Select(item => item.Split(':'))
        .Select(parts => new Column(parts[0], parts[1], parts[2] == "1", int.Parse(parts[3], CultureInfo.InvariantCulture))).ToArray();
    private static BackupException Invalid() => new("sqlite_invalid", "A snapshot has an unsupported identity, schema or integrity failure.");
}
