using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Backup.Tests;

public sealed partial class BackupEngineTests
{
    /// <summary>Preserves both original personal data and every synchronization table in an inert schema-2 copy.</summary>
    [Fact]
    public async Task PersonalVersion2RoundTripsWithoutActivatingOrRebinding()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        CreateSyntheticVersion2(fixture);
        SeedSyntheticFrozenQueue(fixture);
        string source = Path.Combine(fixture.Source, PersonalStudyStore.DatabaseFileName);
        IReadOnlyList<string> original = BackupFixture.Rows(source);
        BackupResult result = await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        Assert.True(result.Published);
        VerifiedBackupArchive verified = BackupArchive.Verify(fixture.Archive);
        Assert.Equal("personal-v2", verified.DatabaseCaptures.Single(database => database.Name == "personal").SchemaVersion);
        await RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction).ApplyAsync();
        Assert.Equal(original, BackupFixture.Rows(source));
        Assert.Equal(original, BackupFixture.Rows(Path.Combine(fixture.Extraction, BackupLimits.Personal)));
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "device-token.bin")));
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "connection.json")));
        fixture.AssertSentinel();
    }

    /// <summary>Refuses an omitted legacy write fence rather than allowing an older process to mutate without an intent.</summary>
    [Fact]
    public async Task PersonalVersion2MissingFenceIsRejected()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        CreateSyntheticVersion2(fixture);
        string path = Path.Combine(fixture.Source, PersonalStudyStore.DatabaseFileName);
        string trigger = FirstFence(path);
        BackupFixture.Execute(path, "DROP TRIGGER \"" + trigger.Replace("\"", "\"\"", StringComparison.Ordinal) + "\";");
        await Assert.ThrowsAsync<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync());
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Rejects extra SQL objects even when all expected synchronization tables remain present.</summary>
    [Fact]
    public async Task PersonalVersion2UnknownTriggerIsRejected()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        CreateSyntheticVersion2(fixture);
        BackupFixture.Execute(Path.Combine(fixture.Source, PersonalStudyStore.DatabaseFileName),
            "CREATE TRIGGER unexpected_personal AFTER INSERT ON personal_items BEGIN SELECT 1; END;");
        await Assert.ThrowsAsync<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync());
        Assert.False(File.Exists(fixture.Archive));
    }

    /// <summary>Requires a declared personal profile to equal the copied database version in either direction.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PersonalManifestCannotRelabelDatabaseVersion(bool version2)
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        if (version2) { CreateSyntheticVersion2(fixture); }
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        RewriteArchive(fixture.Archive, files =>
        {
            JsonNode manifest = JsonNode.Parse(files[BackupLimits.ManifestName])!;
            JsonNode personal = manifest["databases"]!.AsArray().Single(value => value!["name"]!.GetValue<string>() == "personal")!;
            personal["schemaVersion"] = version2 ? "personal-v1" : "personal-v2";
            files[BackupLimits.ManifestName] = System.Text.Encoding.UTF8.GetBytes(manifest.ToJsonString());
        });
        Assert.Throws<BackupException>(() => RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction));
        Assert.False(Directory.Exists(fixture.Extraction));
        fixture.AssertSentinel();
    }

    /// <summary>Refuses a future schema before publishing an archive under a known profile.</summary>
    [Fact]
    public async Task PersonalVersion3CannotBeCapturedAsVersion2()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        CreateSyntheticVersion2(fixture);
        BackupFixture.Execute(Path.Combine(fixture.Source, PersonalStudyStore.DatabaseFileName), "PRAGMA user_version=3;");
        await Assert.ThrowsAsync<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync());
        Assert.False(File.Exists(fixture.Archive));
    }

    /// <summary>Refuses large schema text through a physical CASE gate before managed decoding, for both supported profiles.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OversizedPersonalSchemaTextIsRejected(bool version2)
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        if (version2) { CreateSyntheticVersion2(fixture); }
        string path = Path.Combine(fixture.Source, PersonalStudyStore.DatabaseFileName);
        using (SqliteConnection connection = new(new SqliteConnectionStringBuilder
        { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA writable_schema=ON; UPDATE sqlite_schema SET sql=sql || $padding WHERE name='personal_items'; PRAGMA writable_schema=OFF;";
            command.Parameters.AddWithValue("$padding", " /*" + new string('x', 1024 * 1024) + "*/");
            command.ExecuteNonQuery();
        }
        await Assert.ThrowsAsync<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync());
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Validates bounded schema BLOBs using each actual SQLite text encoding without converting the recovered database.</summary>
    [Theory]
    [InlineData("UTF-8")]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public async Task PersonalVersion2SchemaSupportsExistingSqliteTextEncodings(string encoding)
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync(personal: false);
        string path = Path.Combine(fixture.Source, PersonalStudyStore.DatabaseFileName);
        using (SqliteConnection connection = new(new SqliteConnectionStringBuilder
        { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString()))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA encoding='" + encoding + "';" + PersonalDatabaseSchema.CreateVersion2Sql
                + "PRAGMA application_id=1398034481; PRAGMA user_version=2;";
            command.ExecuteNonQuery();
        }
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        Assert.Equal("personal-v2", BackupArchive.Verify(fixture.Archive).DatabaseCaptures.Single(database => database.Name == "personal").SchemaVersion);
        await RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction).ApplyAsync();
        using SqliteConnection recovered = new(new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(fixture.Extraction, BackupLimits.Personal), Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        recovered.Open();
        using SqliteCommand inspect = recovered.CreateCommand();
        inspect.CommandText = "PRAGMA encoding;";
        Assert.Equal(encoding, inspect.ExecuteScalar());
    }

    /// <summary>Builds trusted DDL in a synthetic fixture only; no production migration API is called.</summary>
    private static void CreateSyntheticVersion2(BackupFixture fixture) => BackupFixture.Execute(
        Path.Combine(fixture.Source, PersonalStudyStore.DatabaseFileName), PersonalDatabaseSchema.CreateVersion2Sql + "PRAGMA user_version=2;");

    /// <summary>Adds a legitimate frozen seed and incomplete download to prove backup extraction preserves queues without activating them.</summary>
    private static void SeedSyntheticFrozenQueue(BackupFixture fixture)
    {
        string path = Path.Combine(fixture.Source, PersonalStudyStore.DatabaseFileName);
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder
        { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false, ForeignKeys = true }.ToString());
        connection.Open();
        using SqliteTransaction transaction = connection.BeginTransaction();
        string snapshot;
        using (SqliteCommand original = connection.CreateCommand())
        {
            original.Transaction = transaction;
            original.CommandText = "SELECT payload FROM personal_items WHERE kind=1 LIMIT 1;";
            snapshot = (string)original.ExecuteScalar()!;
        }
        PersonalTask item = (PersonalTask)PersonalSnapshotCodec.Decode(PersonalItemKind.Task, snapshot);
        Guid replica = Guid.NewGuid();
        Guid device = Guid.NewGuid();
        Guid archive = Guid.NewGuid();
        Guid generation = Guid.NewGuid();
        Guid intent = Guid.NewGuid();
        Guid operationId = Guid.NewGuid();
        Guid downloadId = Guid.NewGuid();
        PersonalBinding binding = new(fixture.Server, archive, generation);
        string revision = PersonalEventIdentity.LegacyRevision(item.Id, PersonalItemKind.Task, item.Version, item.UpdatedAtUtc, snapshot);
        PersonalOperation operation = new(operationId, replica, "seedRecord", PersonalItemKind.Task, item.Id, revision,
            new(0, null), snapshot, null, null, null, null, "");
        operation = operation with { OperationDigest = PersonalSyncWire.OperationSha256(binding, device, operation) };
        string operationJson = System.Text.Encoding.UTF8.GetString(PersonalSyncWire.Serialize(operation));
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO personal_revision_events(revision_id,item_id,kind,source_version,snapshot_json,snapshot_sha256,recorded_at,provenance)
              VALUES($revision,$item,1,$version,$snapshot,$snapshotHash,$at,'legacy');
            INSERT INTO personal_sync_binding(singleton,replica_id,epoch,mode,origin,server_id,owner_archive_id,personal_generation,device_id,cursor)
              VALUES(1,$replica,1,'active','https://sync.example.invalid',$server,$archive,$generation,$device,0);
            INSERT INTO personal_sync_intents(intent_id,item_id,kind,revision_id,command,authored_epoch,base_server_version,created_at)
              VALUES($intent,$item,1,$revision,'seedRecord',1,0,$at);
            INSERT INTO personal_sync_operations(operation_id,intent_id,epoch,origin,server_id,owner_archive_id,personal_generation,device_id,operation_json,operation_sha256)
              VALUES($operation,$intent,1,'https://sync.example.invalid',$server,$archive,$generation,$device,$operationJson,$operationHash);
            INSERT INTO personal_sync_downloads(download_id,epoch,origin,server_id,owner_archive_id,personal_generation,device_id,download_kind,cursor,next_offset,complete,byte_count)
              VALUES($download,1,'https://sync.example.invalid',$server,$archive,$generation,$device,'snapshot',0,0,0,0);
            """;
        foreach ((string name, object value) in new (string, object)[]
        {
            ("$revision", revision), ("$item", item.Id.ToString("D")), ("$version", item.Version), ("$snapshot", snapshot),
            ("$snapshotHash", PersonalSyncWire.SnapshotSha256(snapshot)), ("$at", item.UpdatedAtUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture)),
            ("$replica", replica.ToString("D")), ("$server", fixture.Server.ToString("D")), ("$archive", archive.ToString("D")),
            ("$generation", generation.ToString("D")), ("$device", device.ToString("D")), ("$intent", intent.ToString("D")),
            ("$operation", operationId.ToString("D")), ("$operationJson", operationJson), ("$operationHash", operation.OperationDigest),
            ("$download", downloadId.ToString("D")),
        }) { command.Parameters.AddWithValue(name, value); }
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    private static string FirstFence(string path)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder
        { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_schema WHERE type='trigger' ORDER BY name LIMIT 1;";
        return command.ExecuteScalar() as string ?? throw new InvalidDataException("The synthetic version-2 schema has no legacy write fence.");
    }
}
