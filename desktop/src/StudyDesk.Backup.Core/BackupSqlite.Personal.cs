using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;

namespace StudyDesk.Backup;

internal static partial class BackupSqlite
{
    private sealed record SchemaObject(string Type, string Name, string Table, string? Sql);

    /// <summary>Identifies only a closed owned copy; a manifest cannot relabel an older or future database.</summary>
    private static string ReadProfile(string path, string name)
    {
        using SqliteConnection connection = Open(path, readOnly: true);
        Execute(connection, "PRAGMA query_only=ON; PRAGMA trusted_schema=OFF;");
        return Profile(name, Number(connection, "PRAGMA application_id;"), Number(connection, "PRAGMA user_version;"));
    }

    private static string Profile(string name, long application, long version) => (name, application, version) switch
    {
        ("workspace", 0, 0) => "workspace-legacy-v1",
        ("personal", 1398034481, 1) => "personal-v1",
        ("personal", 1398034481, 2) => "personal-v2",
        _ => throw Invalid(),
    };

    /// <summary>Compares every schema object with trusted compiled DDL before evaluating integrity constraints.</summary>
    private static void ValidatePersonalVersion2(SqliteConnection actual, CancellationToken cancellationToken)
    {
        using SqliteConnection model = new(new SqliteConnectionStringBuilder
        { DataSource = ":memory:", Pooling = false, ForeignKeys = true }.ToString());
        model.Open();
        Execute(model, PersonalDatabaseSchema.CreateVersion2Sql);
        IReadOnlyList<SchemaObject> expected = ReadSchema(model, cancellationToken);
        IReadOnlyList<SchemaObject> observed = ReadSchema(actual, cancellationToken);
        if (observed.Count != expected.Count) { throw Invalid(); }
        for (int index = 0; index < expected.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SchemaObject wanted = expected[index];
            SchemaObject found = observed[index];
            if (wanted.Type != found.Type || wanted.Name != found.Name || wanted.Table != found.Table
                || (wanted.Sql is null ? found.Sql is not null : found.Sql is null || NormalizeSql(wanted.Sql) != NormalizeSql(found.Sql)))
            { throw Invalid(); }
        }
    }

    /// <summary>Bounds schema metadata and preserves SQL string literals while comparing tables, indexes and write fences.</summary>
    private static List<SchemaObject> ReadSchema(SqliteConnection connection, CancellationToken cancellationToken)
    {
        SqliteTextEncoding encoding = SqliteTextEncoding.FromName(Text(connection, "PRAGMA encoding;") ?? throw Invalid());
        List<SchemaObject> result = [];
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT
              CASE WHEN typeof(type)='text' AND length(CAST(type AS BLOB)) BETWEEN 1 AND $type THEN CAST(type AS BLOB) END,
              CASE WHEN typeof(name)='text' AND length(CAST(name AS BLOB)) BETWEEN 1 AND $name THEN CAST(name AS BLOB) END,
              CASE WHEN typeof(tbl_name)='text' AND length(CAST(tbl_name AS BLOB)) BETWEEN 1 AND $name THEN CAST(tbl_name AS BLOB) END,
              sql IS NULL,
              CASE WHEN typeof(sql)='text' AND length(CAST(sql AS BLOB)) BETWEEN 1 AND $sql THEN CAST(sql AS BLOB) END
            FROM sqlite_schema ORDER BY type,name;
            """;
        command.Parameters.AddWithValue("$type", encoding.MaximumPhysicalBytes(16));
        command.Parameters.AddWithValue("$name", encoding.MaximumPhysicalBytes(128));
        command.Parameters.AddWithValue("$sql", encoding.MaximumPhysicalBytes(16384));
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Count >= 128) { throw Invalid(); }
            string type = ReadSchemaText(reader, 0, encoding, 16);
            string name = ReadSchemaText(reader, 1, encoding, 128);
            string table = ReadSchemaText(reader, 2, encoding, 128);
            string? sql = reader.GetBoolean(3) ? null : ReadSchemaText(reader, 4, encoding, 16384);
            result.Add(new SchemaObject(type, name, table, sql));
        }
        return result;
    }

    /// <summary>Materializes only a CASE-gated BLOB and then enforces its logical UTF-8 quota for the database encoding.</summary>
    private static string ReadSchemaText(SqliteDataReader reader, int ordinal, SqliteTextEncoding encoding, int maximum)
    {
        if (reader.IsDBNull(ordinal)) { throw Invalid(); }
        byte[] bytes = reader.GetFieldValue<byte[]>(ordinal);
        if (bytes.Length > encoding.MaximumPhysicalBytes(maximum)) { throw Invalid(); }
        try { return encoding.Decode(bytes, maximum); }
        catch (InvalidDataException) { throw Invalid(); }
    }

    /// <summary>Runs only after the snapshot's complete schema has matched a closed compiled profile.</summary>
    private static void ValidateIntegrity(SqliteConnection connection)
    {
        if (Text(connection, "PRAGMA integrity_check(1);") != "ok") { throw Invalid(); }
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_key_check;";
        using SqliteDataReader reader = command.ExecuteReader();
        if (reader.Read()) { throw Invalid(); }
    }
}
