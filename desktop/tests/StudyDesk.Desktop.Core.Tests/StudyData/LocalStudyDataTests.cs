using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Storage;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.StudyData;

/// <summary>Exercises actual offline persistence, immutable uploads and forward-compatible study metadata.</summary>
public sealed class LocalStudyDataTests
{
    /// <summary>Verifies progress and references survive reopening without changing document content.</summary>
    [Fact]
    public async Task StudyDataSurvivesReopenAndPreservesAllPageFields()
    {
        using var files = new StudyFiles();
        Guid pageId;
        PageDto saved;
        var metadata = Metadata(35);
        using (var store = files.Open())
        {
            var page = await SeedAsync(store);
            pageId = page.Id;
            saved = await store.SavePageStudyDataAsync(page.Id, metadata);
            Assert.Equal(page.ContentJson, saved.ContentJson);
            Assert.Equal(page.Title, saved.Title);
            Assert.Equal(page.SpaceId, saved.SpaceId);
            Assert.Equal(page.ParentId, saved.ParentId);
            Assert.Equal(page.IsTrashed, saved.IsTrashed);
            Assert.Equal(page.Version + 1, saved.Version);
        }
        using var reopened = files.Open();
        var durable = (await reopened.GetPageAsync(pageId))!;
        Assert.Equal(saved, durable);
        Assert.Equal(StudyDataCodec.Serialize(metadata), durable.StudyDataJson);
        Assert.True(await reopened.HasStudyDataAsync());
        Assert.Equal(3, await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;"));
    }

    /// <summary>Verifies body autosave uses the latest persisted metadata instead of resetting it.</summary>
    [Fact]
    public async Task BodyAutosavePreservesStudyDataExactly()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var page = await SeedAsync(store);
        var metadataPage = await store.SavePageStudyDataAsync(page.Id, Metadata(40));
        var bodyPage = await store.SavePageAsync(page.Id, page.SpaceId, null, "Revised title", "{\"text\":\"Latest body\"}");
        Assert.Equal(metadataPage.StudyDataJson, bodyPage.StudyDataJson);
        Assert.Equal("{\"text\":\"Latest body\"}", bodyPage.ContentJson);
        Assert.Equal(bodyPage, await store.GetPageAsync(page.Id));
    }

    /// <summary>Verifies concurrent body and metadata saves merge their separate fields under the store gate.</summary>
    [Fact]
    public async Task ConcurrentBodyAndMetadataSavesPreserveBothChanges()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var page = await SeedAsync(store);
        var metadata = Metadata(55);
        await Task.WhenAll(
            Task.Run(() => store.SavePageStudyDataAsync(page.Id, metadata)),
            Task.Run(() => store.SavePageAsync(page.Id, page.SpaceId, null, "Concurrent body", "{\"text\":\"Concurrent\"}")));
        var saved = (await store.GetPageAsync(page.Id))!;
        Assert.Equal("Concurrent body", saved.Title);
        Assert.Equal("{\"text\":\"Concurrent\"}", saved.ContentJson);
        Assert.Equal(StudyDataCodec.Serialize(metadata), saved.StudyDataJson);
    }

    /// <summary>Verifies metadata-only edits retain parent and trash state as well as the latest body.</summary>
    [Fact]
    public async Task MetadataSavePreservesParentBodyAndTrash()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var original = await SeedAsync(store);
        var parent = await store.CreateItemAsync(Guid.NewGuid(), original.SpaceId, null, "Parent folder", PageItemKinds.Folder, PageItemKinds.EmptyFolderContentJson);
        var child = await store.SavePageAsync(Guid.NewGuid(), parent.SpaceId, parent.Id, "Child", "{\"text\":\"Child body\"}");
        var trashed = await store.SetPageTrashAsync(child.Id, true);
        var saved = await store.SavePageStudyDataAsync(child.Id, Metadata(65));
        Assert.Equal(trashed.ContentJson, saved.ContentJson);
        Assert.Equal(trashed.ParentId, saved.ParentId);
        Assert.Equal(trashed.Title, saved.Title);
        Assert.True(saved.IsTrashed);
    }

    /// <summary>Verifies identical canonical metadata does not create another recovery revision or upload identity.</summary>
    [Fact]
    public async Task IdenticalMetadataSaveIsANoOp()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var page = await SeedAsync(store);
        var metadata = Metadata(30);
        var first = await store.SavePageStudyDataAsync(page.Id, metadata);
        var operations = await store.GetPendingOperationsAsync();
        var second = await store.SavePageStudyDataAsync(page.Id, metadata);
        Assert.Equal(first, second);
        Assert.Equal(operations.Select(operation => operation.OperationId), (await store.GetPendingOperationsAsync()).Select(operation => operation.OperationId));
        Assert.Equal(3, await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;"));
    }

    /// <summary>Verifies readonly capability detection does not create a database or its data directory.</summary>
    [Fact]
    public async Task CapabilityReadDoesNotCreateAbsentStorage()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        Assert.False(Directory.Exists(files.DataDirectory));
        Assert.False(await store.HasStudyDataAsync());
        Assert.False(Directory.Exists(files.DataDirectory));
    }

    /// <summary>Verifies a capability check never freezes a pending operation.</summary>
    [Fact]
    public async Task CapabilityReadDoesNotMutateTheOutbox()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var page = await SeedAsync(store);
        Assert.False(await store.HasStudyDataAsync());
        Assert.Equal(0, await files.ScalarAsync("SELECT COUNT(*) FROM sent_operations;"));
        await store.SavePageStudyDataAsync(page.Id, Metadata(10));
        Assert.True(await store.HasStudyDataAsync());
        Assert.Equal(0, await files.ScalarAsync("SELECT COUNT(*) FROM sent_operations;"));
        Assert.Equal(2, await files.ScalarAsync("SELECT COUNT(*) FROM outbox;"));
    }

    /// <summary>Verifies every durable copy protects metadata capability negotiation, including queued recovery state.</summary>
    [Theory]
    [InlineData("entities")]
    [InlineData("outbox")]
    [InlineData("sent_operations")]
    [InlineData("server_shadow")]
    public async Task CapabilityDetectionIncludesEveryDurableCopy(string location)
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var page = await SeedAsync(store);
        var raw = StudyDataCodec.Serialize(Metadata(20));
        if (location == "entities")
        {
            await files.ExecuteAsync("UPDATE entities SET payload=json_set(payload,'$.studyDataJson',$json) WHERE id=$id;", ("$json", raw), ("$id", Key(page.Id)));
        }
        else if (location == "outbox")
        {
            await files.ExecuteAsync("UPDATE outbox SET operation_json=json_set(operation_json,'$.payload.studyDataJson',$json) WHERE entity_id=$id;", ("$json", raw), ("$id", Key(page.Id)));
        }
        else if (location == "sent_operations")
        {
            await store.GetPendingOperationsAsync();
            await files.ExecuteAsync("UPDATE sent_operations SET operation_json=json_set(operation_json,'$.payload.studyDataJson',$json) WHERE entity_id=$id;", ("$json", raw), ("$id", Key(page.Id)));
        }
        else
        {
            await files.ExecuteAsync("INSERT INTO server_shadow VALUES($id,$json,1);", ("$id", Key(page.Id)),
                ("$json", JsonSerializer.Serialize(page with { StudyDataJson = raw }, JsonSerializerOptions.Web)));
        }
        var frozen = await files.ScalarAsync("SELECT COUNT(*) FROM sent_operations;");
        var history = await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;");
        Assert.True(await store.HasStudyDataAsync());
        Assert.Equal(frozen, await files.ScalarAsync("SELECT COUNT(*) FROM sent_operations;"));
        Assert.Equal(history, await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;"));
    }

    /// <summary>Verifies an in-flight nonempty version is still detected after the newest local intent clears metadata.</summary>
    [Fact]
    public async Task ClearingCurrentMetadataDoesNotHideTheFrozenUpload()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var page = await SeedAsync(store);
        await store.SavePageStudyDataAsync(page.Id, Metadata(25));
        var frozen = await store.GetPendingOperationsAsync();
        await store.SavePageStudyDataAsync(page.Id, new PageStudyDataDto());
        Assert.Equal("{}", (await store.GetPageAsync(page.Id))!.StudyDataJson);
        Assert.True(await store.HasStudyDataAsync());
        Assert.Equal(frozen.Select(operation => operation.OperationId), (await store.GetPendingOperationsAsync()).Select(operation => operation.OperationId));
    }

    /// <summary>Verifies newer and unknown metadata remains byte-identical through body, trash and restart paths.</summary>
    [Theory]
    [InlineData("{ \"formatVersion\" : 2, \"opaque\" : {\"future\":[1,2,3]} }")]
    [InlineData("{\"formatVersion\":1,\"unknownRootField\":\"retain exactly\"}")]
    [InlineData("{\"formatVersion\":1,\"progress\":{\"unknownProgressField\":true}}")]
    public async Task OpaqueMetadataSurvivesBodyAndTrashButCannotBeOverwritten(string raw)
    {
        using var files = new StudyFiles();
        PageDto durable;
        using (var store = files.Open())
        {
            var page = await ImportAsync(store, raw);
            var body = await store.SavePageAsync(page.Id, page.SpaceId, null, "Body stays editable", "{\"text\":\"Preserved raw metadata\"}");
            Assert.Equal(raw, body.StudyDataJson);
            await store.SetPageTrashAsync(page.Id, true);
            durable = await store.SetPageTrashAsync(page.Id, false);
            Assert.Equal(raw, durable.StudyDataJson);
            var frozen = await store.GetPendingOperationsAsync();
            var history = await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;");
            await Assert.ThrowsAsync<JsonException>(() => store.SavePageStudyDataAsync(page.Id, Metadata(70)));
            Assert.Equal(durable, await store.GetPageAsync(page.Id));
            Assert.Equal(history, await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;"));
            Assert.Equal(frozen.Select(operation => operation.OperationId), (await store.GetPendingOperationsAsync()).Select(operation => operation.OperationId));
            Assert.True(await store.HasStudyDataAsync());
        }
        using var reopened = files.Open();
        Assert.Equal(durable, await reopened.GetPageAsync(durable.Id));
        var operation = Assert.Single(await reopened.GetPendingOperationsAsync());
        Assert.Equal(raw, operation.Payload.GetProperty("studyDataJson").GetString());
    }

    /// <summary>Verifies an old database and frozen operation missing the additive field remain compatible and immutable.</summary>
    [Fact]
    public async Task LegacyPayloadAndFrozenRetryRemainIntactWhenMetadataIsAdded()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var page = await SeedAsync(store);
        await files.ExecuteAsync("UPDATE entities SET payload=json_remove(payload,'$.studyDataJson') WHERE kind='page'; UPDATE outbox SET operation_json=json_remove(operation_json,'$.payload.studyDataJson');");
        Assert.Equal("{}", (await store.GetPageAsync(page.Id))!.StudyDataJson);
        Assert.False(await store.HasStudyDataAsync());
        var frozen = await store.GetPendingOperationsAsync();
        var legacyPage = Assert.Single(frozen, operation => operation.EntityId == page.Id);
        Assert.False(legacyPage.Payload.TryGetProperty("studyDataJson", out _));
        await store.SavePageStudyDataAsync(page.Id, Metadata(45));
        Assert.Equal(JsonSerializer.Serialize(frozen, JsonSerializerOptions.Web), JsonSerializer.Serialize(await store.GetPendingOperationsAsync(), JsonSerializerOptions.Web));
        var space = Assert.Single(await store.GetSpacesAsync()) with { Version = 1 };
        var snapshot = new SyncSnapshotResponse(Guid.NewGuid(), Guid.NewGuid(), 2, [space], [page with { Version = 1 }]);
        var push = new SyncPushResponse(snapshot.Generation, snapshot.Cursor,
            frozen.Select(operation => new OperationReceiptDto(operation.OperationId, "accepted", 1, null, null)).ToArray());
        await store.ApplySyncAsync(snapshot, push);
        var newer = Assert.Single(await store.GetPendingOperationsAsync());
        Assert.NotEqual(legacyPage.OperationId, newer.OperationId);
        Assert.Equal(1, newer.ExpectedVersion);
        Assert.Equal(StudyDataCodec.Serialize(Metadata(45, SourceIdentity)), newer.Payload.GetProperty("studyDataJson").GetString());
    }

    /// <summary>Verifies the source count and encoded envelope limits fail without partial storage changes.</summary>
    [Fact]
    public async Task InvalidStudyDataCannotPartiallyUpdateThePage()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var page = await SeedAsync(store);
        var allowed = new PageStudyDataDto
        {
            Sources = Enumerable.Range(0, 64).Select(index => new PageSourceDto { Id = Guid.NewGuid(), Kind = "book", Title = "Reference " + index.ToString(CultureInfo.InvariantCulture) }).ToArray(),
        };
        var saved = await store.SavePageStudyDataAsync(page.Id, allowed);
        var before = await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;");
        var tooMany = allowed with { Sources = allowed.Sources.Append(new PageSourceDto { Id = Guid.NewGuid(), Title = "One too many" }).ToArray() };
        await Assert.ThrowsAsync<JsonException>(() => store.SavePageStudyDataAsync(page.Id, tooMany));
        var tooLarge = allowed with { Sources = allowed.Sources.Select(source => source with { Notes = new string('x', 2000) }).ToArray() };
        await Assert.ThrowsAsync<JsonException>(() => store.SavePageStudyDataAsync(page.Id, tooLarge));
        Assert.Equal(saved, await store.GetPageAsync(page.Id));
        Assert.Equal(before, await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;"));
    }

    /// <summary>Verifies snapshot validation bounds future metadata while retaining the existing local draft on rejection.</summary>
    [Fact]
    public async Task MaximumOpaqueEnvelopeIsRetainedAndOversizedSnapshotIsRejected()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var prefix = "{\"formatVersion\":2,\"padding\":\"";
        const string suffix = "\"}";
        var raw = prefix + new string('x', StudyDataCodec.MaximumUtf8Bytes - prefix.Length - suffix.Length) + suffix;
        var page = await ImportAsync(store, raw);
        var saved = await store.SavePageAsync(page.Id, page.SpaceId, null, "Maximum envelope", "{}");
        Assert.Equal(raw, saved.StudyDataJson);
        var invalid = saved with { StudyDataJson = prefix + new string('x', StudyDataCodec.MaximumUtf8Bytes) + suffix };
        var snapshot = new SyncSnapshotResponse(Guid.NewGuid(), Guid.NewGuid(), 2,
            [new SpaceDto(page.SpaceId, "Space", 1, false, DateTimeOffset.UtcNow)], [invalid]);
        await Assert.ThrowsAsync<JsonException>(() => store.ApplySyncAsync(snapshot, new(snapshot.Generation, snapshot.Cursor, [])));
        Assert.Equal(saved, await store.GetPageAsync(page.Id));
    }

    /// <summary>Verifies an outbox write failure rolls back study metadata, the page revision and recovery history together.</summary>
    [Fact]
    public async Task OutboxFailureRollsBackStudyDataAndHistory()
    {
        using var files = new StudyFiles();
        using var store = files.Open();
        var page = await SeedAsync(store);
        var original = await store.SavePageStudyDataAsync(page.Id, Metadata(15));
        var frozen = await store.GetPendingOperationsAsync();
        await files.ExecuteAsync("CREATE TRIGGER fail_study_outbox BEFORE INSERT ON outbox BEGIN SELECT RAISE(ABORT,'Injected study write failure'); END;");
        await Assert.ThrowsAsync<SqliteException>(() => store.SavePageStudyDataAsync(page.Id, Metadata(80)));
        Assert.Equal(original, await store.GetPageAsync(page.Id));
        Assert.Equal(3, await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;"));
        Assert.Equal(frozen.Select(operation => operation.OperationId), (await store.GetPendingOperationsAsync()).Select(operation => operation.OperationId));
    }

    /// <summary>Verifies a separate store can update only the body without invalidating an unchanged metadata draft base.</summary>
    [Fact]
    public async Task MetadataBaseAllowsAnExternalBodyOnlySave()
    {
        using var files = new StudyFiles();
        using var editor = files.Open();
        using var other = files.Open();
        var page = await SeedAsync(editor);
        var original = await editor.SavePageStudyDataAsync(page.Id, Metadata(20));
        var external = await other.SavePageAsync(page.Id, page.SpaceId, null, "External body title", "{\"text\":\"External body\"}");
        Assert.Equal(original.StudyDataJson, external.StudyDataJson);
        var saved = await editor.SavePageStudyDataAsync(page.Id, Metadata(65), original.StudyDataJson);
        Assert.Equal(external.ContentJson, saved.ContentJson);
        Assert.Equal(external.Title, saved.Title);
        Assert.Equal(StudyDataCodec.Serialize(Metadata(65)), saved.StudyDataJson);
    }

    /// <summary>Verifies a separate store's metadata update cannot be overwritten by a stale editor draft.</summary>
    [Fact]
    public async Task MetadataBaseRejectsAnExternalMetadataSaveWithoutDiscardingTheCallerDraft()
    {
        using var files = new StudyFiles();
        using var editor = files.Open();
        using var other = files.Open();
        var page = await SeedAsync(editor);
        var original = await editor.SavePageStudyDataAsync(page.Id, Metadata(20));
        var callerDraft = Metadata(55);
        var callerJson = StudyDataCodec.Serialize(callerDraft);
        var external = await other.SavePageStudyDataAsync(page.Id, Metadata(80));
        var revisions = await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;");
        await Assert.ThrowsAsync<InvalidOperationException>(() => editor.SavePageStudyDataAsync(page.Id, callerDraft, original.StudyDataJson));
        Assert.Equal(external, await editor.GetPageAsync(page.Id));
        Assert.Equal(revisions, await files.ScalarAsync("SELECT COUNT(*) FROM local_revisions;"));
        Assert.Equal(callerJson, StudyDataCodec.Serialize(callerDraft));
        Assert.NotEqual(callerJson, external.StudyDataJson);
    }

    private static readonly Guid SourceIdentity = Guid.Parse("d34222cc-5dc0-489a-bc23-cb3c5b265ae6");

    /// <summary>Creates a stable reference and meaningful owner-private progress for independent storage scenarios.</summary>
    private static PageStudyDataDto Metadata(int percent, Guid? identity = null) => new()
    {
        Progress = new StudyProgressDto { Status = "in_progress", Percent = percent, NextReviewDate = new DateOnly(2030, 1, 15) },
        Sources = [new PageSourceDto { Id = identity ?? SourceIdentity, Kind = "web", Title = "Study reference", Url = "https://example.org/study", Authors = "Reference author" }],
    };

    /// <summary>Creates one ordinary offline page without metadata.</summary>
    private static async Task<PageDto> SeedAsync(SqliteLocalWorkspaceStore store)
    {
        var space = await store.SaveSpaceAsync(Guid.NewGuid(), "Study space");
        return await store.SavePageAsync(Guid.NewGuid(), space.Id, null, "Original title", "{\"type\":\"doc\",\"content\":[]}");
    }

    /// <summary>Imports a coherent remote page carrying raw metadata without passing through an editable metadata DTO.</summary>
    private static async Task<PageDto> ImportAsync(SqliteLocalWorkspaceStore store, string raw)
    {
        var space = new SpaceDto(Guid.NewGuid(), "Imported space", 1, false, DateTimeOffset.UtcNow);
        var page = new PageDto(Guid.NewGuid(), space.Id, null, "Imported note", "{}", 1, false, DateTimeOffset.UtcNow) { StudyDataJson = raw };
        var snapshot = new SyncSnapshotResponse(Guid.NewGuid(), Guid.NewGuid(), 2, [space], [page]);
        await store.ApplySyncAsync(snapshot, new(snapshot.Generation, snapshot.Cursor, []));
        return (await store.GetPageAsync(page.Id))!;
    }

    /// <summary>Formats a SQLite key exactly as the production store does.</summary>
    private static string Key(Guid value) => value.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>Owns one unique real SQLite directory and supports transactional fault fixtures.</summary>
    private sealed class StudyFiles : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "StudyDesk-study-data-tests", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

        /// <summary>Creates only the test parent; the data directory remains absent until ordinary initialization.</summary>
        public StudyFiles() => Directory.CreateDirectory(_root);

        /// <summary>Gets the isolated store directory.</summary>
        public string DataDirectory => Path.Combine(_root, "desktop");

        /// <summary>Creates a store whose lifetime is explicitly scoped by each test.</summary>
        public SqliteLocalWorkspaceStore Open() => new(DataDirectory);

        /// <summary>Applies test-only legacy rows and failure triggers to the actual physical database.</summary>
        public async Task ExecuteAsync(string sql, params (string Name, object? Value)[] parameters)
        {
            await using var connection = Connection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters) { command.Parameters.AddWithValue(name, value ?? DBNull.Value); }
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Reads durable invariants without replacing the production persistence layer.</summary>
        public async Task<long> ScalarAsync(string sql)
        {
            await using var connection = Connection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
        }

        /// <summary>Creates an unpooled connection so cleanup never depends on a shared connection pool.</summary>
        private SqliteConnection Connection() => new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(DataDirectory, "workspace.sqlite3"), Pooling = false }.ToString());

        /// <summary>Deletes only this unique fixture after its store instances have been disposed.</summary>
        public void Dispose() => Directory.Delete(_root, true);
    }
}
