using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Storage;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Storage;

/// <summary>Reads real synthetic local history without restoring data, initializing missing archives or changing durable queues.</summary>
public sealed class PageRevisionHistoryTests
{
    /// <summary>Exclusive keyset pages include Int64.MaxValue, never repeat/skip versions and isolate trashed pages and other entities.</summary>
    [Fact]
    public async Task KeysetPaginationHandlesMaximumVersionTrashAndEntityIsolation()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        PageDto trashed = await store.SetPageTrashAsync(page.Id, true);
        await files.InsertAsync(page.Id, long.MaxValue, JsonSerializer.Serialize(trashed with { Version = long.MaxValue }, JsonSerializerOptions.Web));
        string[] before = files.Rows();
        byte[] bytes = File.ReadAllBytes(files.Database);
        List<long> versions = [];
        long? cursor = null;
        do
        {
            PageRevisionPage result = await store.GetPageRevisionsAsync(page.Id, cursor, 2);
            Assert.IsType<ReadOnlyCollection<PageRevisionSummary>>(result.Items);
            Assert.Throws<NotSupportedException>(() => ((IList<PageRevisionSummary>)result.Items).Add(new(99, DateTimeOffset.UtcNow)));
            versions.AddRange(result.Items.Select(item => item.Version));
            if (result.NextBeforeVersion.HasValue) { Assert.Equal(result.Items[^1].Version, result.NextBeforeVersion); }
            cursor = result.NextBeforeVersion;
        } while (cursor.HasValue);
        Assert.Equal<long>([long.MaxValue, 4, 3, 2, 1], versions);
        Assert.Empty((await store.GetPageRevisionsAsync(page.Id, 1)).Items);
        Assert.Null((await store.GetPageRevisionsAsync(page.Id, 1)).NextBeforeVersion);
        Assert.Equal<long>([4, 3, 2, 1], (await store.GetPageRevisionsAsync(page.Id, long.MaxValue)).Items.Select(item => item.Version));
        Assert.True((await store.GetPageRevisionAsync(page.Id, 4))!.Page.IsTrashed);
        Assert.Equal(long.MaxValue, (await store.GetPageRevisionAsync(page.Id, long.MaxValue))!.Page.Version);
        Assert.Single((await store.GetPageRevisionsAsync(files.OtherPage)).Items);
        Assert.Null(await store.GetPageRevisionAsync(files.OtherPage, 2));
        Assert.Empty((await store.GetPageRevisionsAsync(Guid.NewGuid())).Items);
        await Assert.ThrowsAsync<ArgumentException>(() => store.GetPageRevisionsAsync(page.SpaceId));
        await Assert.ThrowsAsync<ArgumentException>(() => store.GetPageRevisionAsync(page.SpaceId, 1));
        Assert.Equal(before, files.Rows());
        Assert.Equal(bytes, File.ReadAllBytes(files.Database));
    }

    /// <summary>The maximum visible page has a single extra sentinel and the next page starts strictly after its cursor.</summary>
    [Fact]
    public async Task HundredItemBoundaryUsesOneSentinelWithoutAccumulatingAllHistory()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        for (long version = 4; version <= 105; version++)
        { await files.InsertAsync(page.Id, version, JsonSerializer.Serialize(page with { Version = version }, JsonSerializerOptions.Web)); }
        PageRevisionPage first = await store.GetPageRevisionsAsync(page.Id, limit: 100);
        Assert.Equal(100, first.Items.Count);
        Assert.Equal(6, first.NextBeforeVersion);
        PageRevisionPage last = await store.GetPageRevisionsAsync(page.Id, first.NextBeforeVersion, 100);
        Assert.Equal<long>([5, 4, 3, 2, 1], last.Items.Select(item => item.Version));
        Assert.Null(last.NextBeforeVersion);
    }

    /// <summary>Whitespace, escaped Unicode and future envelope fields survive unchanged while preview preserves unknown metadata and category.</summary>
    [Fact]
    public async Task DetailPreservesExactTextFutureFieldsAndLegacyOptionalDefaults()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        JsonObject value = JsonSerializer.SerializeToNode(page, JsonSerializerOptions.Web)!.AsObject();
        const string study = " { \"schemaVersion\":99, \"future\":{\"text\":\"Ω\"} } ";
        value["studyDataJson"] = study;
        value["itemKind"] = "future_note";
        value["futureEnvelope"] = new JsonObject { ["raw"] = "  Ω  " };
        string payload = " \r\n" + value.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n ";
        await files.ReplacePayloadAsync(page.Id, 3, payload);
        PageRevisionDetail detail = (await store.GetPageRevisionAsync(page.Id, 3))!;
        Assert.Equal(payload, detail.PayloadJson);
        Assert.Equal(study, detail.Page.StudyDataJson);
        Assert.Equal("future_note", detail.Page.ItemKind);
        Assert.Equal(3, detail.Revision.Version);
        Assert.Equal(TimeSpan.Zero, detail.Revision.RecordedAtUtc.Offset);
        value.Remove("studyDataJson");
        value.Remove("itemKind");
        await files.ReplacePayloadAsync(page.Id, 3, value.ToJsonString());
        PageRevisionDetail legacy = (await store.GetPageRevisionAsync(page.Id, 3))!;
        Assert.Equal("{}", legacy.Page.StudyDataJson);
        Assert.Equal(PageItemKinds.Note, legacy.Page.ItemKind);
        List<PageRevisionSummary> mutable = [detail.Revision];
        PageRevisionPage immutable = new(mutable, null);
        mutable.Clear();
        Assert.Single(immutable.Items);
    }

    /// <summary>Malformed payloads fail with one content-free error, leave all rows unchanged and release the store semaphore.</summary>
    [Theory]
    [InlineData("root-null")]
    [InlineData("missing-title")]
    [InlineData("null-title")]
    [InlineData("number-title")]
    [InlineData("null-content")]
    [InlineData("number-content")]
    [InlineData("bad-content")]
    [InlineData("null-study")]
    [InlineData("number-study")]
    [InlineData("bad-study")]
    [InlineData("null-kind")]
    [InlineData("number-kind")]
    [InlineData("bad-id")]
    [InlineData("wrong-id")]
    [InlineData("empty-space")]
    [InlineData("empty-parent")]
    [InlineData("wrong-version")]
    [InlineData("string-version")]
    [InlineData("null-trash")]
    [InlineData("non-utc")]
    [InlineData("null-date")]
    [InlineData("duplicate")]
    [InlineData("case-alias")]
    public async Task InvalidPayloadCannotBecomeAValidPreviewOrChangeAnyData(string mutation)
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        JsonObject value = JsonSerializer.SerializeToNode(page, JsonSerializerOptions.Web)!.AsObject();
        switch (mutation)
        {
            case "missing-title": value.Remove("title"); break;
            case "null-title": value["title"] = null; break;
            case "number-title": value["title"] = 7; break;
            case "null-content": value["contentJson"] = null; break;
            case "number-content": value["contentJson"] = 7; break;
            case "bad-content": value["contentJson"] = "[1]"; break;
            case "null-study": value["studyDataJson"] = null; break;
            case "number-study": value["studyDataJson"] = 7; break;
            case "bad-study": value["studyDataJson"] = "[1]"; break;
            case "null-kind": value["itemKind"] = null; break;
            case "number-kind": value["itemKind"] = 7; break;
            case "bad-id": value["id"] = "Synthetic private malformed GUID"; break;
            case "wrong-id": value["id"] = Guid.NewGuid(); break;
            case "empty-space": value["spaceId"] = Guid.Empty; break;
            case "empty-parent": value["parentId"] = Guid.Empty; break;
            case "wrong-version": value["version"] = 2; break;
            case "string-version": value["version"] = "3"; break;
            case "null-trash": value["isTrashed"] = null; break;
            case "non-utc": value["updatedAt"] = "2030-01-02T03:04:05.0000000+01:00"; break;
            case "null-date": value["updatedAt"] = null; break;
            case "case-alias": break;
        }
        string payload = mutation == "root-null" ? "null" : value.ToJsonString();
        if (mutation == "duplicate") { payload = payload.Insert(1, "\"title\":\"Synthetic duplicate\","); }
        if (mutation == "case-alias") { payload = payload.Insert(1, "\"Title\":\"Synthetic alias\","); }
        await files.ReplacePayloadAsync(page.Id, 3, payload);
        string[] before = files.Rows();
        byte[] hash = SHA256.HashData(File.ReadAllBytes(files.Database));
        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionAsync(page.Id, 3));
        Assert.Equal("The stored page revision is invalid.", error.Message);
        Assert.Null(error.InnerException);
        Assert.Equal(3, (await store.GetPageRevisionsAsync(page.Id)).Items.Count);
        Assert.Equal(before, files.Rows());
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(files.Database)));
    }

    /// <summary>Invalid UTF-8 SQLite TEXT and oversized actual bytes are refused before text/JSON materialization; summaries stay payload-free.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidUtf8AndOversizedTextAreRejectedWithoutReplacementOrWrites(bool oversized)
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        await files.ExecuteAsync(oversized
            ? "UPDATE local_revisions SET payload=CAST(zeroblob(16777217) AS TEXT) WHERE entity_id=$id AND local_version=3;"
            : "UPDATE local_revisions SET payload=CAST(X'FFFE' AS TEXT) WHERE entity_id=$id AND local_version=3;", ("$id", page.Id.ToString("D")));
        byte[] hash = SHA256.HashData(File.ReadAllBytes(files.Database));
        Assert.Equal(3, (await store.GetPageRevisionsAsync(page.Id)).Items.Count);
        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionAsync(page.Id, 3));
        Assert.Equal("The stored page revision is invalid.", error.Message);
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(files.Database)));
    }

    /// <summary>Recording times must retain the exact UTC O format and SQLite TEXT type.</summary>
    [Theory]
    [InlineData("2030-01-02T03:04:05.0000000+01:00")]
    [InlineData("2030-01-02T03:04:05+00:00")]
    [InlineData("Synthetic private timestamp")]
    [InlineData("blob")]
    public async Task InvalidRecordingTimestampFailsBothReadsWithoutDataChanges(string timestamp)
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        await files.ExecuteAsync(timestamp == "blob"
            ? "UPDATE local_revisions SET created_at=X'3031' WHERE entity_id=$id AND local_version=3;"
            : "UPDATE local_revisions SET created_at=$stamp WHERE entity_id=$id AND local_version=3;", ("$id", page.Id.ToString("D")), ("$stamp", timestamp));
        byte[] before = File.ReadAllBytes(files.Database);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionsAsync(page.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionAsync(page.Id, 3));
        Assert.Equal(before, File.ReadAllBytes(files.Database));
    }

    /// <summary>Malformed nullable storage and BLOB values cannot bypass SQL type checks or become default preview fields.</summary>
    [Theory]
    [InlineData("null-payload")]
    [InlineData("blob-payload")]
    [InlineData("null-timestamp")]
    public async Task NullAndNonTextSqliteValuesFailClosedWithoutDataChanges(string mutation)
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        // Only this synthetic malformed fixture relaxes NOT NULL so the real reader can encounter damaged storage.
        await files.ExecuteAsync("""
            ALTER TABLE local_revisions RENAME TO original_revisions;
            CREATE TABLE local_revisions(entity_id TEXT,local_version INTEGER,payload TEXT,created_at TEXT,PRIMARY KEY(entity_id,local_version));
            INSERT INTO local_revisions SELECT * FROM original_revisions;
            DROP TABLE original_revisions;
            """);
        string sql = mutation switch
        {
            "null-payload" => "UPDATE local_revisions SET payload=NULL WHERE entity_id=$id AND local_version=3;",
            "blob-payload" => "UPDATE local_revisions SET payload=X'7B7D' WHERE entity_id=$id AND local_version=3;",
            "null-timestamp" => "UPDATE local_revisions SET created_at=NULL WHERE entity_id=$id AND local_version=3;",
            _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
        };
        await files.ExecuteAsync(sql, ("$id", page.Id.ToString("D")));
        byte[] before = File.ReadAllBytes(files.Database);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionAsync(page.Id, 3));
        if (mutation == "null-timestamp") { await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionsAsync(page.Id)); }
        else { Assert.Equal(3, (await store.GetPageRevisionsAsync(page.Id)).Items.Count); }
        Assert.Equal(before, File.ReadAllBytes(files.Database));
    }
    /// <summary>Missing storage is not initialized, cancellation creates no file and invalid boundaries fail before any I/O.</summary>
    [Fact]
    public async Task MissingArchiveCancellationAndInvalidArgumentsNeverCreateStorage()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        Guid id = Guid.NewGuid();
        Assert.Empty((await store.GetPageRevisionsAsync(id)).Items);
        Assert.Null(await store.GetPageRevisionAsync(id, 1));
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetPageRevisionsAsync(id, cancellationToken: cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetPageRevisionAsync(id, 1, cancellation.Token));
        await Assert.ThrowsAsync<ArgumentException>(() => store.GetPageRevisionsAsync(Guid.Empty));
        foreach (int limit in new[] { 0, 101 }) { await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.GetPageRevisionsAsync(id, limit: limit)); }
        foreach (long invalid in new long[] { 0, -1 })
        {
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.GetPageRevisionsAsync(id, invalid));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.GetPageRevisionAsync(id, invalid));
        }
        Assert.False(Directory.Exists(files.DirectoryPath));
        Assert.Empty(Directory.EnumerateFileSystemEntries(files.Owner));
    }

    /// <summary>Concurrent reads through two independent stores return stable snapshots without initializing readers or altering durable queues.</summary>
    [Fact]
    public async Task IndependentAndSameStoreConcurrentReadsPreserveAllRowsAndQueues()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore writer = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(writer);
        using SqliteLocalWorkspaceStore first = new(files.DirectoryPath);
        using SqliteLocalWorkspaceStore second = new(files.DirectoryPath);
        string[] before = files.Rows();
        byte[] bytes = File.ReadAllBytes(files.Database);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(index => Task.Run(async () =>
        {
            SqliteLocalWorkspaceStore reader = index % 2 == 0 ? first : second;
            Assert.Equal<long>([3, 2, 1], (await reader.GetPageRevisionsAsync(page.Id)).Items.Select(item => item.Version));
            Assert.Equal(page.Title, (await reader.GetPageRevisionAsync(page.Id, 3))!.Page.Title);
        })));
        Assert.Equal(before, files.Rows());
        Assert.Equal(bytes, File.ReadAllBytes(files.Database));
    }

    /// <summary>Concurrent WAL commits cannot combine a measured revision timestamp with bytes from a different snapshot.</summary>
    [Fact]
    public Task DetailMeasurementAndContentRemainCoherentDuringConcurrentWalCommits() => AssertWalCoherenceAsync("UTF-8");

    /// <summary>UTF-16 databases retain the same coherent metadata/payload snapshot while WAL commits continue.</summary>
    [Theory]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public Task Utf16DetailMeasurementRemainsCoherentDuringWalCommits(string encoding) => AssertWalCoherenceAsync(encoding);

    private static async Task AssertWalCoherenceAsync(string encoding)
    {
        using Files files = new();
        await files.PrepareEmptyEncodingAsync(encoding);
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        string firstPayload = " \n" + JsonSerializer.Serialize(page with { Title = "Synthetic first Ω" }, JsonSerializerOptions.Web) + "\n";
        string secondPayload = JsonSerializer.Serialize(page with { Title = new string('B', 100) }, JsonSerializerOptions.Web);
        DateTimeOffset firstTime = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        DateTimeOffset secondTime = firstTime.AddSeconds(1);
        await files.ExecuteAsync("UPDATE local_revisions SET payload=$payload,created_at=$stamp WHERE entity_id=$id AND local_version=3;",
            ("$payload", firstPayload), ("$stamp", firstTime.ToString("O", CultureInfo.InvariantCulture)), ("$id", page.Id.ToString("D")));
        string[] immutableRows = files.Rows().Where(row => !row.StartsWith("local_revisions:", StringComparison.Ordinal)).ToArray();
        TaskCompletionSource writerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource firstRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task writer = Task.Run(async () =>
        {
            try
            {
                await using SqliteConnection connection = new(new SqliteConnectionStringBuilder
                {
                    DataSource = files.Database,
                    Mode = SqliteOpenMode.ReadWrite,
                    Pooling = false,
                    DefaultTimeout = 5,
                }.ToString());
                await connection.OpenAsync();
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "UPDATE local_revisions SET payload=$payload,created_at=$stamp WHERE entity_id=$id AND local_version=3;";
                command.Parameters.AddWithValue("$id", page.Id.ToString("D"));
                command.Parameters.AddWithValue("$payload", firstPayload);
                command.Parameters.AddWithValue("$stamp", firstTime.ToString("O", CultureInfo.InvariantCulture));
                for (int iteration = 0; iteration < 64; iteration++)
                {
                    bool first = iteration % 2 == 0;
                    command.Parameters["$payload"].Value = first ? firstPayload : secondPayload;
                    command.Parameters["$stamp"].Value = (first ? firstTime : secondTime).ToString("O", CultureInfo.InvariantCulture);
                    Assert.Equal(1, await command.ExecuteNonQueryAsync());
                    writerStarted.TrySetResult();
                    if (iteration == 0) { await firstRead.Task.WaitAsync(TimeSpan.FromSeconds(15)); }
                    await Task.Yield();
                }
            }
            finally { writerStarted.TrySetResult(); }
        });
        Task reads = Task.Run(async () =>
        {
            try
            {
                await writerStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                for (int iteration = 0; iteration < 32; iteration++)
                {
                    PageRevisionDetail detail = (await store.GetPageRevisionAsync(page.Id, 3))!;
                    Assert.True(detail.PayloadJson == firstPayload || detail.PayloadJson == secondPayload);
                    Assert.Equal(detail.PayloadJson == firstPayload ? firstTime : secondTime, detail.Revision.RecordedAtUtc);
                    Assert.Equal(page.Id, detail.Page.Id);
                    Assert.Equal(3, detail.Page.Version);
                    firstRead.TrySetResult();
                    await Task.Yield();
                }
            }
            finally { firstRead.TrySetResult(); }
        });
        await Task.WhenAll(writer, reads);
        Assert.Equal(immutableRows, files.Rows().Where(row => !row.StartsWith("local_revisions:", StringComparison.Ordinal)).ToArray());
    }
    /// <summary>Initialization of a preexisting empty database preserves all three SQLite encodings and exact Unicode revision text.</summary>
    [Theory]
    [InlineData("UTF-8")]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public async Task ExistingDatabaseEncodingPreservesUnicodeRawHistoryAndMetadata(string encoding)
    {
        using Files files = new(); await files.PrepareEmptyEncodingAsync(encoding);
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        JsonObject value = JsonSerializer.SerializeToNode(page, JsonSerializerOptions.Web)!.AsObject();
        value["title"] = "Synthetic Ω 漢 🩺";
        value["studyDataJson"] = " { \"schemaVersion\":99, \"future\":\"Ω 🩺\" } ";
        value["itemKind"] = "future_note";
        value["futureEnvelope"] = "Ω 漢 🩺";
        string payload = " \r\n" + value.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n ";
        payload = payload.Replace("\\u03A9", "Ω", StringComparison.Ordinal).Replace("\\u6F22", "漢", StringComparison.Ordinal)
            .Replace("\\uD83E\\uDE7A", "🩺", StringComparison.Ordinal);
        Assert.Contains("Ω 漢 🩺", payload, StringComparison.Ordinal);
        await files.ReplacePayloadAsync(page.Id, 3, payload);
        string[] rows = files.Rows(); string hash = files.Fingerprint();
        PageRevisionPage summaries = await store.GetPageRevisionsAsync(page.Id, limit: 2);
        Assert.Equal<long>([3, 2], summaries.Items.Select(item => item.Version)); Assert.Equal(2, summaries.NextBeforeVersion);
        Assert.All(summaries.Items, item => Assert.Equal(TimeSpan.Zero, item.RecordedAtUtc.Offset));
        PageRevisionDetail detail = (await store.GetPageRevisionAsync(page.Id, 3))!;
        Assert.Equal(payload, detail.PayloadJson); Assert.Equal("Synthetic Ω 漢 🩺", detail.Page.Title);
        Assert.Equal(value["studyDataJson"]!.GetValue<string>(), detail.Page.StudyDataJson); Assert.Equal("future_note", detail.Page.ItemKind);
        Assert.Equal(summaries.Items[0], detail.Revision);
        Assert.Equal(encoding, await files.EncodingNameAsync()); Assert.Equal(rows, files.Rows()); Assert.Equal(hash, files.Fingerprint());
    }

    /// <summary>The 16 MiB contract remains logical UTF-8; UTF-16 may use exactly twice that physical size without changing raw text.</summary>
    [Theory]
    [InlineData("UTF-8")]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public async Task ExactLogicalPayloadBoundaryRemainsReadableInEveryEncoding(string encoding)
    {
        using Files files = new(); await files.PrepareEmptyEncodingAsync(encoding);
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        string original = " \n" + JsonSerializer.Serialize(page, JsonSerializerOptions.Web);
        string payload = original + new string(' ', 16 * 1024 * 1024 - Encoding.UTF8.GetByteCount(original));
        await files.ReplacePayloadAsync(page.Id, 3, payload);
        Assert.Equal(16L * 1024 * 1024 * (encoding == "UTF-8" ? 1 : 2), await files.PayloadPhysicalBytesAsync(page.Id, 3));
        string before = files.Fingerprint();
        PageRevisionDetail detail = (await store.GetPageRevisionAsync(page.Id, 3))!;
        Assert.Equal(payload, detail.PayloadJson); Assert.Equal(page.Title, detail.Page.Title);
        Assert.Equal(before, files.Fingerprint()); Assert.Equal(encoding, await files.EncodingNameAsync());
    }

    /// <summary>CJK text can fit the conservative UTF-16 physical cap yet exceed logical UTF-8 size; decoding still refuses it.</summary>
    [Theory]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public async Task Utf16PhysicalAdmissionDoesNotWeakenLogicalUtf8Limit(string encoding)
    {
        using Files files = new(); await files.PrepareEmptyEncodingAsync(encoding);
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        const int limit = 16 * 1024 * 1024;
        string prefix = JsonSerializer.Serialize(page, JsonSerializerOptions.Web)[..^1] + ",\"futureText\":\"";
        string suffix = "\"}";
        string payload = prefix + new string('漢', (limit - Encoding.UTF8.GetByteCount(prefix + suffix)) / 3 + 1) + suffix;
        Assert.True(Encoding.UTF8.GetByteCount(payload) > limit);
        await files.ReplacePayloadAsync(page.Id, 3, payload);
        Assert.True(await files.PayloadPhysicalBytesAsync(page.Id, 3) < 2L * limit);
        string before = files.Fingerprint();
        Assert.Equal(3, (await store.GetPageRevisionsAsync(page.Id)).Items.Count);
        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionAsync(page.Id, 3));
        Assert.Equal("The stored page revision is invalid.", error.Message); Assert.Null(error.InnerException);
        Assert.Equal(before, files.Fingerprint());
    }

    /// <summary>The conservative physical ceiling is enforced before fetching a UTF-16 payload BLOB.</summary>
    [Theory]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public async Task OversizedPhysicalUtf16PayloadIsRejectedWithoutWrites(string encoding)
    {
        using Files files = new(); await files.PrepareEmptyEncodingAsync(encoding);
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        await files.ExecuteAsync("UPDATE local_revisions SET payload=CAST(zeroblob(33554434) AS TEXT) WHERE entity_id=$id AND local_version=3;", ("$id", page.Id.ToString("D")));
        string before = files.Fingerprint();
        Assert.Equal(3, (await store.GetPageRevisionsAsync(page.Id)).Items.Count);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionAsync(page.Id, 3));
        Assert.Equal(before, files.Fingerprint());
    }

    /// <summary>Malformed encoded payloads and exact-width timestamps are rejected strictly, with generic errors and unchanged files.</summary>
    [Theory]
    [InlineData("UTF-8", false)]
    [InlineData("UTF-8", true)]
    [InlineData("UTF-16le", false)]
    [InlineData("UTF-16le", true)]
    [InlineData("UTF-16be", false)]
    [InlineData("UTF-16be", true)]
    public async Task MalformedStoredEncodingCannotBecomeReplacementText(string encoding, bool timestamp)
    {
        using Files files = new(); await files.PrepareEmptyEncodingAsync(encoding);
        using SqliteLocalWorkspaceStore store = new(files.DirectoryPath);
        PageDto page = await files.SeedAsync(store);
        byte[] malformed = timestamp ? EncodeTestText("2030-01-02T03:04:05.0000000+00:00", encoding) : new byte[encoding == "UTF-8" ? 1 : 2];
        if (encoding == "UTF-8") { malformed[0] = 255; }
        else if (encoding == "UTF-16le") { malformed[0] = 0; malformed[1] = 216; }
        else { malformed[0] = 216; malformed[1] = 0; }
        await files.ExecuteAsync(timestamp
            ? "UPDATE local_revisions SET created_at=CAST($bytes AS TEXT) WHERE entity_id=$id AND local_version=3;"
            : "UPDATE local_revisions SET payload=CAST($bytes AS TEXT) WHERE entity_id=$id AND local_version=3;", ("$bytes", malformed), ("$id", page.Id.ToString("D")));
        string before = files.Fingerprint();
        if (timestamp) { await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionsAsync(page.Id)); }
        else { Assert.Equal(3, (await store.GetPageRevisionsAsync(page.Id)).Items.Count); }
        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => store.GetPageRevisionAsync(page.Id, 3));
        Assert.Equal("The stored page revision is invalid.", error.Message); Assert.Null(error.InnerException);
        Assert.Equal(before, files.Fingerprint());
    }

    private static byte[] EncodeTestText(string text, string encoding) => encoding switch
    {
        "UTF-8" => Encoding.UTF8.GetBytes(text),
        "UTF-16le" => Encoding.Unicode.GetBytes(text),
        "UTF-16be" => Encoding.BigEndianUnicode.GetBytes(text),
        _ => throw new ArgumentOutOfRangeException(nameof(encoding)),
    };

    private sealed class Files : IDisposable
    {
        internal string Owner { get; } = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StudyDesk-history-" + Guid.NewGuid().ToString("N")));
        internal string DirectoryPath => Path.Combine(Owner, "archive");
        internal string Database => Path.Combine(DirectoryPath, "workspace.sqlite3");
        internal Guid OtherPage { get; } = Guid.NewGuid();
        internal Files() => Directory.CreateDirectory(Owner);
        internal async Task<PageDto> SeedAsync(SqliteLocalWorkspaceStore store)
        {
            Guid space = Guid.NewGuid();
            Guid page = Guid.NewGuid();
            await store.SaveSpaceAsync(space, "Synthetic history space");
            await store.SavePageAsync(page, space, null, "Synthetic original", "{}");
            await store.GetPendingOperationsAsync();
            await store.SavePageAsync(page, space, null, "Synthetic second", "{\"text\":\"Ω\"}");
            PageDto latest = await store.SavePageAsync(page, space, null, "Synthetic third", "{\"text\":\"Third\"}");
            await store.SavePageAsync(OtherPage, space, null, "Synthetic other page", "{}");
            return latest;
        }
        internal Task ReplacePayloadAsync(Guid page, long version, string payload) => ExecuteAsync(
            "UPDATE local_revisions SET payload=$payload WHERE entity_id=$id AND local_version=$version;",
            ("$payload", payload), ("$id", page.ToString("D")), ("$version", version));
        internal Task InsertAsync(Guid page, long version, string payload) => ExecuteAsync(
            "INSERT INTO local_revisions VALUES($id,$version,$payload,$stamp);", ("$id", page.ToString("D")),
            ("$version", version), ("$payload", payload), ("$stamp", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
        internal async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Database, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            await connection.OpenAsync();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql;
            foreach ((string name, object value) in parameters) { command.Parameters.AddWithValue(name, value); }
            await command.ExecuteNonQueryAsync();
        }
        internal async Task PrepareEmptyEncodingAsync(string encoding)
        {
            Directory.CreateDirectory(DirectoryPath);
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Database, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
            await connection.OpenAsync();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = encoding switch
            {
                "UTF-8" => "PRAGMA encoding='UTF-8';",
                "UTF-16le" => "PRAGMA encoding='UTF-16le';",
                "UTF-16be" => "PRAGMA encoding='UTF-16be';",
                _ => throw new ArgumentOutOfRangeException(nameof(encoding)),
            };
            command.CommandText += " CREATE TABLE encoding_marker(value INTEGER); DROP TABLE encoding_marker;";
            await command.ExecuteNonQueryAsync();
            command.CommandText = "PRAGMA encoding;";
            Assert.Equal(encoding, await command.ExecuteScalarAsync());
        }
        internal async Task<string> EncodingNameAsync()
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            await connection.OpenAsync(); using SqliteCommand command = connection.CreateCommand(); command.CommandText = "PRAGMA encoding;";
            return (string)(await command.ExecuteScalarAsync())!;
        }
        internal async Task<long> PayloadPhysicalBytesAsync(Guid id, long version)
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            await connection.OpenAsync(); using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT length(CAST(payload AS BLOB)) FROM local_revisions WHERE entity_id=$id AND local_version=$version;";
            command.Parameters.AddWithValue("$id", id.ToString("D")); command.Parameters.AddWithValue("$version", version);
            return (long)(await command.ExecuteScalarAsync())!;
        }
        internal string Fingerprint()
        { using FileStream input = File.OpenRead(Database); return Convert.ToHexString(SHA256.HashData(input)); }
        internal string[] Rows()
        {
            using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            connection.Open();
            List<string> tables = [];
            using (SqliteCommand command = connection.CreateCommand())
            {
                command.CommandText = "SELECT name FROM sqlite_schema WHERE type='table' ORDER BY name;";
                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read()) { tables.Add(reader.GetString(0)); }
            }
            List<string> rows = [];
            foreach (string table in tables)
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT * FROM \"" + table.Replace("\"", "\"\"", StringComparison.Ordinal) + "\" ORDER BY rowid;";
                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                {
                    object[] values = new object[reader.FieldCount];
                    reader.GetValues(values);
                    rows.Add(table + ":" + JsonSerializer.Serialize(values));
                }
            }
            return rows.ToArray();
        }
        public void Dispose()
        {
            string full = Path.GetFullPath(Owner);
            if (!string.Equals(Path.GetDirectoryName(full), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())), StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(full).StartsWith("StudyDesk-history-", StringComparison.Ordinal)) { throw new InvalidOperationException("The test cleanup escaped its temporary owner."); }
            Directory.Delete(full, recursive: true);
        }
    }
}
