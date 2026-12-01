using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Server.Core.Storage;
using Xunit;

namespace StudyDesk.Sync.Integration.Tests;

/// <summary>Verifies study progress and references across real desktop and authoritative SQLite stores.</summary>
public sealed class StudyDataSynchronizationTests
{
    /// <summary>Verifies study metadata survives the initial upload, a server restart and another client's download.</summary>
    [Fact]
    public async Task StudyDataRoundTripsAcrossDevicesAndServerRestart()
    {
        using var files = new StudySyncFiles();
        using var first = files.Local("first");
        var page = await SeedAsync(first, 35);
        using (var original = files.Server())
        {
            await SynchronizeAsync(first, original, Guid.NewGuid());
            Assert.Equal(page.StudyDataJson, Assert.Single((await original.GetSnapshotAsync()).Pages).StudyDataJson);
        }
        using var reopened = files.Server();
        using var second = files.Local("second");
        await SynchronizeAsync(second, reopened, Guid.NewGuid());
        var received = (await second.GetPageAsync(page.Id))!;
        Assert.Equal(page.ContentJson, received.ContentJson);
        Assert.Equal(page.StudyDataJson, received.StudyDataJson);
        Assert.True(await second.HasStudyDataAsync());
        Assert.Empty(await second.GetPendingOperationsAsync());
    }

    /// <summary>Verifies an old metadata acknowledgement cannot consume newer body and metadata changes.</summary>
    [Fact]
    public async Task FrozenMetadataUploadRetainsNewerBodyAndMetadataIntent()
    {
        using var files = new StudySyncFiles();
        using var server = files.Server();
        using var local = files.Local("desktop");
        var page = await SeedAsync(local, 10);
        var device = Guid.NewGuid();
        await SynchronizeAsync(local, server, device);
        await local.SavePageStudyDataAsync(page.Id, Metadata(30));
        var frozen = Assert.Single(await local.GetPendingOperationsAsync());
        await local.SavePageAsync(page.Id, page.SpaceId, null, "New body while uploading", "{\"text\":\"New body\"}");
        var newest = await local.SavePageStudyDataAsync(page.Id, Metadata(60));
        var retry = Assert.Single(await local.GetPendingOperationsAsync());
        Assert.Equal(JsonSerializer.Serialize(frozen, JsonSerializerOptions.Web), JsonSerializer.Serialize(retry, JsonSerializerOptions.Web));
        var before = await server.GetSnapshotAsync();
        var accepted = await server.ApplyOperationsAsync(device, new(before.Generation, [frozen]));
        Assert.Equal("accepted", Assert.Single(accepted.Receipts).Status);
        await local.ApplySyncAsync(await server.GetSnapshotAsync(), accepted);
        Assert.Equal(newest, await local.GetPageAsync(page.Id));
        var next = Assert.Single(await local.GetPendingOperationsAsync());
        Assert.NotEqual(frozen.OperationId, next.OperationId);
        Assert.Equal(2, next.ExpectedVersion);
        Assert.Equal(newest.StudyDataJson, next.Payload.GetProperty("studyDataJson").GetString());
        await SynchronizeAsync(local, server, device);
        var stored = Assert.Single((await server.GetSnapshotAsync()).Pages);
        Assert.Equal(newest.ContentJson, stored.ContentJson);
        Assert.Equal(newest.StudyDataJson, stored.StudyDataJson);
        Assert.Empty(await local.GetPendingOperationsAsync());
    }

    /// <summary>Verifies a metadata/body conflict keeps the rejected complete page until an explicit resolution.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentMetadataAndBodyEditsPreserveTheDraftAndResolveExplicitly(bool keepLocalDraft)
    {
        using var files = new StudySyncFiles();
        using var server = files.Server();
        using var first = files.Local("first");
        using var second = files.Local("second");
        var page = await SeedAsync(first, 10);
        var firstDevice = Guid.NewGuid();
        var secondDevice = Guid.NewGuid();
        await SynchronizeAsync(first, server, firstDevice);
        await SynchronizeAsync(second, server, secondDevice);
        var remote = await first.SavePageStudyDataAsync(page.Id, Metadata(80, "Remote reference revision"));
        var privateDraft = await second.SavePageAsync(page.Id, page.SpaceId, null, "Private body draft", "{\"text\":\"Private body draft\"}");
        await SynchronizeAsync(first, server, firstDevice);
        var rejected = await SynchronizeAsync(second, server, secondDevice);
        Assert.Equal("conflict", Assert.Single(rejected.Receipts).Status);
        Assert.Equal(privateDraft, await second.GetPageAsync(page.Id));
        Assert.Equal(page.StudyDataJson, privateDraft.StudyDataJson);
        Assert.Equal(remote.StudyDataJson, Assert.Single((await server.GetSnapshotAsync()).Pages).StudyDataJson);
        Assert.Single(await second.GetSyncIssuesAsync());
        await second.ResolveSyncIssueAsync(page.Id, keepLocalDraft);
        await SynchronizeAsync(second, server, secondDevice);
        var final = (await second.GetPageAsync(page.Id))!;
        var authoritative = Assert.Single((await server.GetSnapshotAsync()).Pages);
        Assert.Equal(keepLocalDraft ? privateDraft.ContentJson : remote.ContentJson, final.ContentJson);
        Assert.Equal(keepLocalDraft ? privateDraft.StudyDataJson : remote.StudyDataJson, final.StudyDataJson);
        Assert.Equal(final.ContentJson, authoritative.ContentJson);
        Assert.Equal(final.StudyDataJson, authoritative.StudyDataJson);
        Assert.Equal(1, await files.LocalScalarAsync("second", "SELECT EXISTS(SELECT 1 FROM local_revisions WHERE payload LIKE '%Private body draft%');"));
    }

    /// <summary>Verifies old clients can update text and lifecycle without an additive metadata field or a changed retry digest.</summary>
    [Fact]
    public async Task LegacyBodyTrashAndRestoreOperationsPreserveExistingMetadata()
    {
        using var files = new StudySyncFiles();
        using var server = files.Server();
        using var local = files.Local("desktop");
        var page = await SeedAsync(local, 75);
        await SynchronizeAsync(local, server, Guid.NewGuid());
        var before = await server.GetSnapshotAsync();
        var current = Assert.Single(before.Pages);
        var device = Guid.NewGuid();
        var update = LegacyOperation(current with { Title = "Legacy text update", ContentJson = "{\"text\":\"Legacy body\"}" }, "upsertPage");
        var request = new SyncPushRequest(before.Generation, [update]);
        var accepted = await server.ApplyOperationsAsync(device, request);
        Assert.Equal("accepted", Assert.Single(accepted.Receipts).Status);
        current = Assert.Single((await server.GetSnapshotAsync()).Pages);
        Assert.Equal(page.StudyDataJson, current.StudyDataJson);
        var trash = await server.ApplyOperationsAsync(device, new(before.Generation, [LegacyOperation(current with { IsTrashed = true }, "trashPage")]));
        Assert.Equal("accepted", Assert.Single(trash.Receipts).Status);
        current = Assert.Single((await server.GetSnapshotAsync()).Pages);
        var restore = await server.ApplyOperationsAsync(device, new(before.Generation, [LegacyOperation(current with { IsTrashed = false }, "restorePage")]));
        Assert.Equal("accepted", Assert.Single(restore.Receipts).Status);
        var final = await server.GetSnapshotAsync();
        Assert.Equal(page.StudyDataJson, Assert.Single(final.Pages).StudyDataJson);
        Assert.False(Assert.Single(final.Pages).IsTrashed);
        var duplicate = await server.ApplyOperationsAsync(device, request);
        Assert.Equal("duplicate", Assert.Single(duplicate.Receipts).Status);
        Assert.Equal(final.Cursor, duplicate.Cursor);
    }

    /// <summary>Verifies already stored opaque metadata can transit unchanged while genuinely new unsupported metadata stays rejected.</summary>
    [Theory]
    [InlineData("{ \"formatVersion\": 2, \"opaque\": {\"future\":true} }")]
    [InlineData("{\"formatVersion\":1,\"unknownField\":\"preserve\"}")]
    public async Task ExistingOpaqueMetadataSurvivesBodyAndTrashWithoutBecomingEditable(string raw)
    {
        using var files = new StudySyncFiles();
        using var server = files.Server();
        using var creator = files.Local("creator");
        var page = await SeedAsync(creator, 5);
        await SynchronizeAsync(creator, server, Guid.NewGuid());
        await files.SetOpaqueServerMetadataAsync(page.Id, raw);
        using var reader = files.Local("reader");
        var device = Guid.NewGuid();
        await SynchronizeAsync(reader, server, device);
        Assert.Equal(raw, (await reader.GetPageAsync(page.Id))!.StudyDataJson);
        await reader.SavePageAsync(page.Id, page.SpaceId, null, "Opaque metadata, edited body", "{\"text\":\"New body\"}");
        var bodyPush = await SynchronizeAsync(reader, server, device);
        Assert.Equal("accepted", Assert.Single(bodyPush.Receipts).Status);
        await reader.SetPageTrashAsync(page.Id, true);
        Assert.Equal("accepted", Assert.Single((await SynchronizeAsync(reader, server, device)).Receipts).Status);
        await reader.SetPageTrashAsync(page.Id, false);
        Assert.Equal("accepted", Assert.Single((await SynchronizeAsync(reader, server, device)).Receipts).Status);
        Assert.Equal(raw, Assert.Single((await server.GetSnapshotAsync()).Pages).StudyDataJson);
        await Assert.ThrowsAsync<JsonException>(() => reader.SavePageStudyDataAsync(page.Id, Metadata(90)));
        var state = await server.GetSnapshotAsync();
        var stored = Assert.Single(state.Pages);
        var attempted = stored with { StudyDataJson = raw + " " };
        var operation = new SyncOperationDto(Guid.NewGuid(), "upsertPage", page.Id, stored.Version,
            JsonSerializer.SerializeToElement(attempted, JsonSerializerOptions.Web));
        var invalid = await server.ApplyOperationsAsync(device, new(state.Generation, [operation]));
        Assert.Equal("invalid", Assert.Single(invalid.Receipts).Status);
        Assert.Equal(state.Cursor, (await server.GetSnapshotAsync()).Cursor);
        Assert.Equal(raw, (await reader.GetPageAsync(page.Id))!.StudyDataJson);
    }

    /// <summary>Verifies an explicit supported metadata clear remains detectable until the server confirms it.</summary>
    [Fact]
    public async Task MetadataRemovalRemainsCapabilityProtectedUntilConfirmation()
    {
        using var files = new StudySyncFiles();
        using var server = files.Server();
        using var local = files.Local("desktop");
        var page = await SeedAsync(local, 45);
        var device = Guid.NewGuid();
        await SynchronizeAsync(local, server, device);
        await local.SavePageStudyDataAsync(page.Id, new PageStudyDataDto());
        Assert.True(await local.HasStudyDataAsync());
        await SynchronizeAsync(local, server, device);
        Assert.Equal("{}", (await local.GetPageAsync(page.Id))!.StudyDataJson);
        Assert.Equal("{}", Assert.Single((await server.GetSnapshotAsync()).Pages).StudyDataJson);
        Assert.False(await local.HasStudyDataAsync());
    }

    /// <summary>Creates a page and a version-one metadata document before any synchronization.</summary>
    private static async Task<PageDto> SeedAsync(SqliteLocalWorkspaceStore local, int percent)
    {
        var space = await local.SaveSpaceAsync(Guid.NewGuid(), "Study space");
        var page = await local.SavePageAsync(Guid.NewGuid(), space.Id, null, "Original note", "{\"text\":\"Original body\"}");
        return await local.SavePageStudyDataAsync(page.Id, Metadata(percent));
    }

    /// <summary>Creates a stable, bounded progress-and-reference document without contacting external sources.</summary>
    private static PageStudyDataDto Metadata(int percent, string title = "Study reference") => new()
    {
        Progress = new StudyProgressDto { Status = "in_progress", Percent = percent },
        Sources = [new PageSourceDto { Id = Guid.Parse("2d2461c1-d719-460e-9eea-3c9cdf0c30b0"), Title = title, Url = "https://example.org/reference" }],
    };

    /// <summary>Performs a complete owner-authorized storage exchange, using the current committed snapshot after push.</summary>
    private static async Task<SyncPushResponse> SynchronizeAsync(SqliteLocalWorkspaceStore local, SqliteServerWorkspaceStore server, Guid device)
    {
        var before = await server.GetSnapshotAsync();
        var push = await server.ApplyOperationsAsync(device, new(before.Generation, await local.GetPendingOperationsAsync()));
        await local.ApplySyncAsync(await server.GetSnapshotAsync(), push);
        return push;
    }

    /// <summary>Produces an old-client wire payload without changing it later for current-version deserialization.</summary>
    private static SyncOperationDto LegacyOperation(PageDto page, string kind)
    {
        var payload = JsonSerializer.SerializeToNode(page, JsonSerializerOptions.Web)!.AsObject();
        payload.Remove("studyDataJson");
        return new SyncOperationDto(Guid.NewGuid(), kind, page.Id, page.Version, JsonSerializer.SerializeToElement(payload));
    }

    /// <summary>Owns isolated desktop and server stores plus a restored-future-server fixture.</summary>
    private sealed class StudySyncFiles : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "StudyDesk-study-sync-tests", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

        /// <summary>Creates only this test's unique parent directory.</summary>
        public StudySyncFiles() => Directory.CreateDirectory(_root);

        /// <summary>Opens a local copy with an explicitly scoped lifetime.</summary>
        public SqliteLocalWorkspaceStore Local(string name) => new(Path.Combine(_root, name));

        /// <summary>Opens the authoritative database with an explicitly scoped lifetime.</summary>
        public SqliteServerWorkspaceStore Server() => new(Path.Combine(_root, "server"));

        /// <summary>Simulates a database written by a newer server while advancing its committed version and cursor.</summary>
        public async Task SetOpaqueServerMetadataAsync(Guid pageId, string json)
        {
            await using var connection = Connection("server");
            await connection.OpenAsync();
            using var transaction = connection.BeginTransaction();
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE pages SET study_data_json=$json,version=version+1 WHERE id=$id; UPDATE installation SET cursor=cursor+1 WHERE singleton=1;";
            command.Parameters.AddWithValue("$json", json);
            command.Parameters.AddWithValue("$id", pageId.ToString("D", CultureInfo.InvariantCulture));
            await command.ExecuteNonQueryAsync();
            transaction.Commit();
        }

        /// <summary>Reads recovery-history invariants from a physical local database.</summary>
        public async Task<long> LocalScalarAsync(string name, string sql)
        {
            await using var connection = Connection(name);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
        }

        /// <summary>Creates an unpooled connection for deterministic fixture cleanup.</summary>
        private SqliteConnection Connection(string name) => new(new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(_root, name, "workspace.sqlite3"), Pooling = false }.ToString());

        /// <summary>Deletes only this unique fixture after all explicitly scoped stores have been disposed.</summary>
        public void Dispose() => Directory.Delete(_root, true);
    }
}
