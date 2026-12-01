using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Server.Core.Security;
using StudyDesk.Server.Core.Storage;
using Xunit;

namespace StudyDesk.Server.Tests.StudyData;

/// <summary>Checks durable study-data migration, backward compatibility and conditional page writes.</summary>
public sealed class ServerStudyDataTests
{
    private static readonly JsonSerializerOptions IndentedJsonOptions = new(JsonSerializerOptions.Web) { WriteIndented = true };
    private const string Body = "{\"type\":\"doc\",\"content\":[]}";

    /// <summary>Migrating the actual previous page schema preserves identities, notes, cursor and historical JSON.</summary>
    [Fact]
    public async Task LegacyDatabaseMigrationIsTransactionalAndIdempotentAcrossRestart()
    {
        using TestDirectory directory = new();
        Guid server = Guid.NewGuid();
        Guid generation = Guid.NewGuid();
        Guid space = Guid.NewGuid();
        Guid page = Guid.NewGuid();
        Guid operation = Guid.NewGuid();
        string legacy = JsonSerializer.Serialize(new
        {
            id = page,
            spaceId = space,
            parentId = (Guid?)null,
            title = "Legacy page",
            contentJson = Body,
            version = 3,
            isTrashed = false,
            updatedAt = DateTimeOffset.UtcNow,
        }, JsonSerializerOptions.Web);
        using JsonDocument legacyDocument = JsonDocument.Parse(legacy);
        string receipt = JsonSerializer.Serialize(new OperationReceiptDto(operation, "accepted", 3, null,
            legacyDocument.RootElement.Clone()), JsonSerializerOptions.Web);
        await using (SqliteConnection connection = await OpenAsync(directory.Path))
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE installation(singleton INTEGER PRIMARY KEY,server_id TEXT NOT NULL,generation TEXT NOT NULL,cursor INTEGER NOT NULL);
                CREATE TABLE spaces(id TEXT PRIMARY KEY,title TEXT NOT NULL,version INTEGER NOT NULL,is_trashed INTEGER NOT NULL,updated_at TEXT NOT NULL);
                CREATE TABLE pages(id TEXT PRIMARY KEY,space_id TEXT NOT NULL,parent_id TEXT,title TEXT NOT NULL,content_json TEXT NOT NULL,version INTEGER NOT NULL,is_trashed INTEGER NOT NULL,updated_at TEXT NOT NULL);
                CREATE TABLE receipts(device_id TEXT NOT NULL,operation_id TEXT NOT NULL,digest TEXT NOT NULL,receipt_json TEXT NOT NULL,PRIMARY KEY(device_id,operation_id));
                CREATE TABLE revisions(entity_id TEXT NOT NULL,version INTEGER NOT NULL,entity_json TEXT NOT NULL,created_at TEXT NOT NULL,PRIMARY KEY(entity_id,version));
                INSERT INTO installation VALUES(1,$server,$generation,7);
                INSERT INTO spaces VALUES($space,'Legacy space',2,0,$stamp);
                INSERT INTO pages VALUES($page,$space,NULL,'Legacy page',$body,3,0,$stamp);
                INSERT INTO revisions VALUES($page,3,$legacy,$stamp);
                INSERT INTO receipts VALUES($device,$operation,'original-digest',$receipt);
                """;
            command.Parameters.AddWithValue("$server", server.ToString("D"));
            command.Parameters.AddWithValue("$generation", generation.ToString("D"));
            command.Parameters.AddWithValue("$space", space.ToString("D"));
            command.Parameters.AddWithValue("$page", page.ToString("D"));
            command.Parameters.AddWithValue("$device", Guid.NewGuid().ToString("D"));
            command.Parameters.AddWithValue("$operation", operation.ToString("D"));
            command.Parameters.AddWithValue("$stamp", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$body", Body);
            command.Parameters.AddWithValue("$legacy", legacy);
            command.Parameters.AddWithValue("$receipt", receipt);
            await command.ExecuteNonQueryAsync();
        }

        for (int restart = 0; restart < 2; restart++)
        {
            using SqliteServerWorkspaceStore store = new(directory.Path);
            SyncSnapshotResponse snapshot = await store.GetSnapshotAsync();
            Assert.Equal(server, snapshot.ServerId);
            Assert.Equal(generation, snapshot.Generation);
            Assert.Equal(7, snapshot.Cursor);
            Assert.Equal(space, Assert.Single(snapshot.Spaces).Id);
            PageDto migrated = Assert.Single(snapshot.Pages);
            Assert.Equal(page, migrated.Id);
            Assert.Equal(3, migrated.Version);
            Assert.Equal(Body, migrated.ContentJson);
            Assert.Equal("{}", migrated.StudyDataJson);
            Assert.Equal(legacy, await ScalarAsync(directory.Path, "SELECT entity_json FROM revisions;"));
            Assert.Equal(receipt, await ScalarAsync(directory.Path, "SELECT receipt_json FROM receipts;"));
            Assert.Equal("original-digest", await ScalarAsync(directory.Path, "SELECT digest FROM receipts;"));
            Assert.Equal("1", await ScalarAsync(directory.Path, "SELECT COUNT(*) FROM pragma_table_info('pages') WHERE name='study_data_json';"));
        }
    }

    /// <summary>Older text/trash/restore intents preserve existing metadata, including idempotent retries.</summary>
    [Fact]
    public async Task LegacyOperationsPreserveStudyDataAcrossLifecycleAndRetries()
    {
        string metadata = Metadata(40);
        using Fixture fixture = await Fixture.CreateAsync(metadata);
        foreach (string kind in new[] { "upsertPage", "trashPage", "restorePage" })
        {
            PageDto before = Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages);
            PageDto edited = before with { Title = "Legacy edit", IsTrashed = kind == "trashPage" };
            SyncOperationDto operation = new(Guid.NewGuid(), kind, edited.Id, before.Version, LegacyPayload(edited));
            SyncPushResponse pushed = await fixture.PushAsync(operation);
            Assert.Equal("accepted", Assert.Single(pushed.Receipts).Status);
            Assert.Equal(metadata, Assert.Single(pushed.Receipts).CurrentEntity!.Value.Deserialize<PageDto>(JsonSerializerOptions.Web)!.StudyDataJson);
            SyncPushResponse repeated = await fixture.PushAsync(operation);
            Assert.Equal("duplicate", Assert.Single(repeated.Receipts).Status);
            Assert.Equal(pushed.Cursor, repeated.Cursor);
            SyncSnapshotChunkResponse chunk = await fixture.Store.GetSnapshotChunkAsync(0, null);
            Assert.Equal(metadata, Assert.Single(chunk.Pages).StudyDataJson);
            Assert.Equal(kind == "trashPage", Assert.Single(chunk.Pages).IsTrashed);
        }
    }

    /// <summary>Omission preserves unknown future metadata byte-for-byte instead of reserializing it as version one.</summary>
    [Fact]
    public async Task LegacyOmissionPreservesFutureOpaqueMetadata()
    {
        using Fixture fixture = await Fixture.CreateAsync("{}");
        const string future = "{ \"formatVersion\": 2, \"futureField\": [\"keep verbatim\"] }";
        await using (SqliteConnection connection = await OpenAsync(fixture.Directory.Path))
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE pages SET study_data_json=$data WHERE id=$id;";
            command.Parameters.AddWithValue("$data", future);
            command.Parameters.AddWithValue("$id", fixture.PageId.ToString("D"));
            await command.ExecuteNonQueryAsync();
        }

        PageDto before = Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages);
        SyncPushResponse pushed = await fixture.PushAsync(new SyncOperationDto(Guid.NewGuid(), "upsertPage", before.Id,
            before.Version, LegacyPayload(before with { Title = "Edited by an older client" })));
        Assert.Equal("accepted", Assert.Single(pushed.Receipts).Status);
        Assert.Equal(future, Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages).StudyDataJson);
        Assert.Equal(future, Assert.Single(pushed.Receipts).CurrentEntity!.Value.Deserialize<PageDto>(JsonSerializerOptions.Web)!.StudyDataJson);
    }

    /// <summary>Present unsupported data passes through body, trash and restore only when byte-identical and CAS-valid.</summary>
    [Theory]
    [InlineData("{ \"formatVersion\": 2, \"futureField\": [\"keep verbatim\"] }")]
    [InlineData("{ \"formatVersion\": 1, \"futureField\": [\"unknown field\"] }")]
    public async Task IdenticalOpaqueFutureDataCanPassThroughButCannotBeReplaced(string future)
    {
        using Fixture fixture = await Fixture.CreateAsync("{}");
        await using (SqliteConnection connection = await OpenAsync(fixture.Directory.Path))
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE pages SET study_data_json=$data WHERE id=$id;";
            command.Parameters.AddWithValue("$data", future);
            command.Parameters.AddWithValue("$id", fixture.PageId.ToString("D"));
            await command.ExecuteNonQueryAsync();
        }

        foreach (string kind in new[] { "upsertPage", "trashPage", "restorePage" })
        {
            PageDto before = Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages);
            PageDto proposed = before with { Title = "Body changed without editing future data", IsTrashed = kind == "trashPage" };
            SyncOperationDto operation = new(Guid.NewGuid(), kind, before.Id, before.Version, JsonSerializer.SerializeToElement(proposed, JsonSerializerOptions.Web));
            SyncPushResponse accepted = await fixture.PushAsync(operation);
            Assert.Equal("accepted", Assert.Single(accepted.Receipts).Status);
            Assert.Equal(future, Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages).StudyDataJson);
            SyncPushResponse stale = await fixture.PushAsync(operation with { OperationId = Guid.NewGuid() });
            Assert.Equal("conflict", Assert.Single(stale.Receipts).Status);
            Assert.Equal(accepted.Cursor, stale.Cursor);
        }

        SyncSnapshotResponse current = await fixture.Store.GetSnapshotAsync();
        PageDto page = Assert.Single(current.Pages);
        SyncPushResponse replaced = await fixture.PushAsync(new SyncOperationDto(Guid.NewGuid(), "upsertPage", page.Id, page.Version,
            JsonSerializer.SerializeToElement(page with { StudyDataJson = "{\"formatVersion\":2,\"futureField\":[\"changed\"]}" }, JsonSerializerOptions.Web)));
        Assert.Equal("invalid", Assert.Single(replaced.Receipts).Status);
        SyncSnapshotResponse after = await fixture.Store.GetSnapshotAsync();
        Assert.Equal(current.Cursor, after.Cursor);
        Assert.Equal(page, Assert.Single(after.Pages));
        PageDto newPage = page with { Id = Guid.NewGuid(), Version = 0, StudyDataJson = future };
        SyncPushResponse created = await fixture.PushAsync(new SyncOperationDto(Guid.NewGuid(), "upsertPage", newPage.Id, 0,
            JsonSerializer.SerializeToElement(newPage, JsonSerializerOptions.Web)));
        Assert.Equal("invalid", Assert.Single(created.Receipts).Status);
        Assert.Equal(current.Cursor, created.Cursor);
        Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages);
    }

    /// <summary>A single case-insensitive field alias is treated as an explicit supported update.</summary>
    [Fact]
    public async Task SingleStudyDataAliasUsesCaseInsensitiveWebBinding()
    {
        using Fixture fixture = await Fixture.CreateAsync("{}");
        PageDto page = Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages);
        string metadata = Metadata(35);
        string payload = JsonSerializer.Serialize(page with { StudyDataJson = metadata }, JsonSerializerOptions.Web)
            .Replace("\"studyDataJson\":", "\"STUDYDATAJSON\":", StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(payload);
        SyncPushResponse accepted = await fixture.PushAsync(new SyncOperationDto(Guid.NewGuid(), "upsertPage", page.Id, page.Version, document.RootElement.Clone()));
        Assert.Equal("accepted", Assert.Single(accepted.Receipts).Status);
        Assert.Equal(metadata, Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages).StudyDataJson);
    }

    /// <summary>Explicit metadata updates are canonical, included in history and receipts, and durable after restart.</summary>
    [Fact]
    public async Task ExplicitStudyDataIsCanonicalDurableAndReplayable()
    {
        using Fixture fixture = await Fixture.CreateAsync("{}");
        PageStudyDataDto value = StudyDataCodec.Deserialize(Metadata(55));
        string formatted = JsonSerializer.Serialize(value, IndentedJsonOptions);
        PageDto before = Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages);
        SyncOperationDto operation = new(Guid.NewGuid(), "upsertPage", before.Id, before.Version,
            JsonSerializer.SerializeToElement(before with { StudyDataJson = formatted }, JsonSerializerOptions.Web));
        SyncPushResponse accepted = await fixture.PushAsync(operation);
        string canonical = StudyDataCodec.Serialize(value);
        Assert.Equal("accepted", Assert.Single(accepted.Receipts).Status);
        Assert.Equal(canonical, Assert.Single(accepted.Receipts).CurrentEntity!.Value.Deserialize<PageDto>(JsonSerializerOptions.Web)!.StudyDataJson);
        string history = await ScalarAsync(fixture.Directory.Path, "SELECT entity_json FROM revisions WHERE version=2;");
        Assert.Equal(canonical, JsonSerializer.Deserialize<PageDto>(history, JsonSerializerOptions.Web)!.StudyDataJson);
        SyncPushResponse retried = await fixture.PushAsync(operation);
        Assert.Equal("duplicate", Assert.Single(retried.Receipts).Status);
        Assert.Equal(accepted.Cursor, retried.Cursor);
        Assert.True(JsonElement.DeepEquals(Assert.Single(accepted.Receipts).CurrentEntity!.Value, Assert.Single(retried.Receipts).CurrentEntity!.Value));
        SyncPushResponse reused = await fixture.PushAsync(operation with
        {
            Payload = JsonSerializer.SerializeToElement(before with { StudyDataJson = canonical }, JsonSerializerOptions.Web),
        });
        Assert.Equal("invalid", Assert.Single(reused.Receipts).Status);
        SyncPushResponse originalRetry = await fixture.PushAsync(operation);
        Assert.Equal("duplicate", Assert.Single(originalRetry.Receipts).Status);
        Assert.Equal(accepted.Cursor, originalRetry.Cursor);
        using SqliteServerWorkspaceStore reopened = new(fixture.Directory.Path);
        Assert.Equal(canonical, Assert.Single((await reopened.GetSnapshotAsync()).Pages).StudyDataJson);
    }

    /// <summary>Body and metadata share one page version, so concurrent metadata cannot overwrite a newer body.</summary>
    [Fact]
    public async Task BodyAndMetadataShareTheSameCompareAndSwap()
    {
        using Fixture fixture = await Fixture.CreateAsync(Metadata(10));
        PageDto original = Assert.Single((await fixture.Store.GetSnapshotAsync()).Pages);
        string newerMetadata = Metadata(40);
        PageDto bodyEdit = original with { ContentJson = "{\"type\":\"doc\",\"marker\":\"newer body\"}", StudyDataJson = newerMetadata };
        SyncPushResponse first = await fixture.PushAsync(new SyncOperationDto(Guid.NewGuid(), "upsertPage", original.Id,
            original.Version, JsonSerializer.SerializeToElement(bodyEdit, JsonSerializerOptions.Web)));
        Assert.Equal("accepted", Assert.Single(first.Receipts).Status);
        SyncPushResponse stale = await fixture.PushAsync(new SyncOperationDto(Guid.NewGuid(), "upsertPage", original.Id,
            original.Version, JsonSerializer.SerializeToElement(original with { StudyDataJson = Metadata(70) }, JsonSerializerOptions.Web)));
        OperationReceiptDto receipt = Assert.Single(stale.Receipts);
        Assert.Equal("conflict", receipt.Status);
        Assert.Equal(2, receipt.CurrentVersion);
        PageDto actual = receipt.CurrentEntity!.Value.Deserialize<PageDto>(JsonSerializerOptions.Web)!;
        Assert.Equal(bodyEdit.ContentJson, actual.ContentJson);
        Assert.Equal(newerMetadata, actual.StudyDataJson);
        Assert.Equal(first.Cursor, stale.Cursor);
        Assert.Equal("2", await ScalarAsync(fixture.Directory.Path, "SELECT COUNT(*) FROM revisions WHERE entity_id=(SELECT id FROM pages LIMIT 1);"));
    }

    /// <summary>Invalid study metadata cannot partially change the body, revision history or workspace cursor.</summary>
    [Theory]
    [InlineData("unknown-format")]
    [InlineData("unsafe-url")]
    [InlineData("too-many-sources")]
    [InlineData("too-many-bytes")]
    [InlineData("null")]
    [InlineData("object")]
    [InlineData("duplicate-alias")]
    [InlineData("duplicate-exact")]
    public async Task InvalidStudyDataCannotPartiallyMutateAPage(string scenario)
    {
        using Fixture fixture = await Fixture.CreateAsync(Metadata(25));
        SyncSnapshotResponse before = await fixture.Store.GetSnapshotAsync();
        PageDto page = Assert.Single(before.Pages);
        string payload = JsonSerializer.Serialize(page with { Title = "Must not replace the original", ContentJson = "{\"marker\":\"must not persist\"}" }, JsonSerializerOptions.Web);
        using JsonDocument baseDocument = JsonDocument.Parse(payload);
        Dictionary<string, object?> fields = baseDocument.RootElement.EnumerateObject().ToDictionary(property => property.Name, property => (object?)property.Value.Clone());
        fields["studyDataJson"] = scenario switch
        {
            "unknown-format" => "{\"formatVersion\":2}",
            "unsafe-url" => JsonSerializer.Serialize(new PageStudyDataDto { Sources = [new PageSourceDto { Id = Guid.NewGuid(), Title = "Unsafe reference", Url = "javascript:alert(1)" }] }, JsonSerializerOptions.Web),
            "too-many-sources" => JsonSerializer.Serialize(new PageStudyDataDto { Sources = Enumerable.Range(0, StudyDataCodec.MaximumSources + 1).Select(index => new PageSourceDto { Id = Guid.NewGuid(), Title = "Source " + index }).ToArray() }, JsonSerializerOptions.Web),
            "too-many-bytes" => "{\"padding\":\"" + new string('a', StudyDataCodec.MaximumUtf8Bytes) + "\"}",
            "null" => null,
            "object" => new { formatVersion = 1 },
            _ => "{}",
        };
        string invalid = JsonSerializer.Serialize(fields, JsonSerializerOptions.Web);
        if (scenario is "duplicate-alias" or "duplicate-exact")
        {
            string key = scenario == "duplicate-alias" ? "StudyDataJson" : "studyDataJson";
            invalid = invalid[..^1] + ",\"" + key + "\":\"{}\"}";
        }
        using JsonDocument document = JsonDocument.Parse(invalid);
        SyncPushResponse pushed = await fixture.PushAsync(new SyncOperationDto(Guid.NewGuid(), "upsertPage", page.Id, page.Version, document.RootElement.Clone()));
        Assert.Equal("invalid", Assert.Single(pushed.Receipts).Status);
        SyncSnapshotResponse after = await fixture.Store.GetSnapshotAsync();
        Assert.Equal(before.Cursor, after.Cursor);
        Assert.Equal(page, Assert.Single(after.Pages));
        Assert.Equal("1", await ScalarAsync(fixture.Directory.Path, "SELECT COUNT(*) FROM revisions WHERE entity_id=(SELECT id FROM pages LIMIT 1);"));
    }

    /// <summary>Creates canonical synthetic reference metadata without making any network request.</summary>
    private static string Metadata(int percent) => StudyDataCodec.Serialize(new PageStudyDataDto
    {
        Progress = new StudyProgressDto { Status = "in_progress", Percent = percent, NextReviewDate = new DateOnly(2026, 12, 2) },
        Sources = [new PageSourceDto { Id = Guid.NewGuid(), Title = "Owner reference", Url = "https://example.invalid/reference" }],
    });

    /// <summary>Produces an actual older-client payload whose studyDataJson property does not exist.</summary>
    private static JsonElement LegacyPayload(PageDto page) => JsonSerializer.SerializeToElement(new
    {
        page.Id,
        page.SpaceId,
        page.ParentId,
        page.Title,
        page.ContentJson,
        page.Version,
        page.IsTrashed,
        page.UpdatedAt,
    }, JsonSerializerOptions.Web);

    /// <summary>Opens only the generated fixture database using a connection-string builder.</summary>
    private static async Task<SqliteConnection> OpenAsync(string directory)
    {
        SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "workspace.sqlite3"), Pooling = false }.ToString());
        await connection.OpenAsync();
        return connection;
    }

    /// <summary>Reads a synthetic fixture scalar for migration and history assertions.</summary>
    private static async Task<string> ScalarAsync(string directory, string sql)
    {
        await using SqliteConnection connection = await OpenAsync(directory);
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture)!;
    }

    /// <summary>Owns one real server store initialized with a page and optional study metadata.</summary>
    private sealed class Fixture : IDisposable
    {
        /// <summary>Captures resources that are closed before their private temporary directory is removed.</summary>
        private Fixture(TestDirectory directory, SqliteServerWorkspaceStore store, Guid pageId, Guid generation)
        { Directory = directory; Store = store; PageId = pageId; Generation = generation; }

        /// <summary>Gets the generated private directory.</summary>
        public TestDirectory Directory { get; }
        /// <summary>Gets the actual SQLite store.</summary>
        public SqliteServerWorkspaceStore Store { get; }
        /// <summary>Gets the seeded page identity.</summary>
        public Guid PageId { get; }
        /// <summary>Gets the stable installation generation.</summary>
        private Guid Generation { get; }
        /// <summary>Gets the independent runtime-generated device identity.</summary>
        private Guid DeviceId { get; } = Guid.NewGuid();

        /// <summary>Seeds through the actual operation protocol rather than bypassing persistence.</summary>
        public static async Task<Fixture> CreateAsync(string studyData)
        {
            TestDirectory directory = new();
            SqliteServerWorkspaceStore store = new(directory.Path);
            SyncSnapshotResponse initial = await store.GetSnapshotAsync();
            Guid space = Guid.NewGuid();
            Guid page = Guid.NewGuid();
            Fixture fixture = new(directory, store, page, initial.Generation);
            SyncPushResponse result = await store.ApplyOperationsAsync(fixture.DeviceId, new SyncPushRequest(initial.Generation,
            [
                new SyncOperationDto(Guid.NewGuid(), "upsertSpace", space, 0, JsonSerializer.SerializeToElement(new SpaceDto(space, "Study space", 0, false, DateTimeOffset.UtcNow), JsonSerializerOptions.Web)),
                new SyncOperationDto(Guid.NewGuid(), "upsertPage", page, 0, JsonSerializer.SerializeToElement(new PageDto(page, space, null, "Original page", Body, 0, false, DateTimeOffset.UtcNow) { StudyDataJson = studyData }, JsonSerializerOptions.Web)),
            ]));
            Assert.All(result.Receipts, receipt => Assert.Equal("accepted", receipt.Status));
            return fixture;
        }

        /// <summary>Submits one actual operation in the established installation generation.</summary>
        public Task<SyncPushResponse> PushAsync(SyncOperationDto operation) => Store.ApplyOperationsAsync(DeviceId, new SyncPushRequest(Generation, [operation]));
        /// <summary>Closes SQLite coordination before deleting only fixture-owned files.</summary>
        public void Dispose() { Store.Dispose(); Directory.Dispose(); }
    }

    /// <summary>Creates and removes only a verified, uniquely named private test directory.</summary>
    private sealed class TestDirectory : IDisposable
    {
        /// <summary>Creates a private synthetic directory directly below the system temporary directory.</summary>
        public TestDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "StudyDesk.StudyData.Tests-" + Guid.NewGuid().ToString("N"));
            PrivateFile.EnsureDirectory(Path);
        }
        /// <summary>Gets the absolute fixture location.</summary>
        public string Path { get; }
        /// <summary>Checks the parent and prefix before removing fixture files.</summary>
        public void Dispose()
        {
            string full = System.IO.Path.GetFullPath(Path);
            if (System.IO.Path.GetFileName(full).StartsWith("StudyDesk.StudyData.Tests-", StringComparison.Ordinal)
                && string.Equals(System.IO.Path.GetDirectoryName(full), System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
            { System.IO.Directory.Delete(full, recursive: true); }
        }
    }
}
