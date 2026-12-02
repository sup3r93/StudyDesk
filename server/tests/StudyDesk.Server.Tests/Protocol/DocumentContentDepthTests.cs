using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Server.Core.Storage;
using Xunit;

namespace StudyDesk.Server.Tests.Protocol;

/// <summary>Exercises the generic JSON depth boundary through real SQLite operations, receipts and snapshots.</summary>
public sealed class DocumentContentDepthTests
{
    private const int MaximumContentBytes = 2 * 1024 * 1024;

    /// <summary>Valid version-three documents deeper than the former syntax limit survive every page lifecycle.</summary>
    [Theory]
    [InlineData(32)]
    [InlineData(46)]
    public async Task ValidVersionThreeDocumentsKeepTheirRawContentAcrossLifecycle(int blockquotes)
    {
        string raw = RichDocument(blockquotes);
        DocumentObjectContract.Validate(raw);
        Assert.InRange(ContainerDepth(raw), 65, 128);
        Assert.True(Encoding.UTF8.GetByteCount(raw) < DocumentObjectContract.MaximumDocumentBytes);

        using Fixture fixture = await Fixture.CreateAsync();
        await AssertLifecycleAsync(fixture, raw);
    }

    /// <summary>The generic server reader accepts its explicit upper depth boundary without imposing editor semantics.</summary>
    [Theory]
    [InlineData(65)]
    [InlineData(96)]
    [InlineData(128)]
    public async Task GenericJsonAtSupportedDepthKeepsRawReceiptsAndSnapshots(int depth)
    {
        string raw = GenericDocument(depth);
        Assert.Equal(depth, ContainerDepth(raw));

        using Fixture fixture = await Fixture.CreateAsync();
        await AssertLifecycleAsync(fixture, raw);
    }

    /// <summary>Excessive nesting or UTF-8 bytes cannot partially mutate any valid lifecycle operation.</summary>
    [Theory]
    [InlineData("depth", "upsertPage")]
    [InlineData("depth", "trashPage")]
    [InlineData("depth", "restorePage")]
    [InlineData("utf8-size", "upsertPage")]
    [InlineData("utf8-size", "trashPage")]
    [InlineData("utf8-size", "restorePage")]
    public async Task UnsupportedContentLeavesCursorVersionAndRevisionUnchanged(string invalidKind, string kind)
    {
        using Fixture fixture = await Fixture.CreateAsync();
        OperationReceiptDto created = Assert.Single((await fixture.PushAsync(
            PageOperation("upsertPage", fixture.Page("{}")))).Receipts);
        Assert.Equal("accepted", created.Status);
        PageDto page = ReceiptPage(created);
        if (kind == "restorePage")
        {
            OperationReceiptDto trashed = Assert.Single((await fixture.PushAsync(
                PageOperation("trashPage", page with { IsTrashed = true }))).Receipts);
            Assert.Equal("accepted", trashed.Status);
            page = ReceiptPage(trashed);
        }

        SyncSnapshotResponse before = await fixture.Store.GetSnapshotAsync();
        string invalid = invalidKind == "depth"
            ? GenericDocument(129)
            : SizedDocument(MaximumContentBytes + 1, useMultibyte: true);
        if (invalidKind == "depth")
        {
            Assert.Equal(129, ContainerDepth(invalid));
        }
        else
        {
            Assert.Equal(MaximumContentBytes + 1, Encoding.UTF8.GetByteCount(invalid));
            Assert.True(invalid.Length < MaximumContentBytes);
        }

        PageDto proposed = page with
        {
            Title = "Must not replace the synthetic page",
            ContentJson = invalid,
            IsTrashed = kind == "trashPage",
        };
        SyncOperationDto operation = PageOperation(kind, proposed);
        // The rejected content must reach ValidContent rather than the earlier outer-payload gate.
        Assert.InRange(Encoding.UTF8.GetByteCount(operation.Payload.GetRawText()), 1,
            (MaximumContentBytes + StudyDataCodec.MaximumUtf8Bytes) * 6 + 8192);
        SyncPushResponse rejected = await fixture.PushAsync(operation);
        OperationReceiptDto original = Assert.Single(rejected.Receipts);
        AssertInvalid(original, operation.OperationId);
        Assert.Equal(before.Cursor, rejected.Cursor);

        SyncPushResponse retry = await fixture.PushAsync(operation);
        AssertSameInvalid(original, Assert.Single(retry.Receipts));
        Assert.Equal(before.Cursor, retry.Cursor);
        SyncSnapshotResponse after = await fixture.Store.GetSnapshotAsync();
        Assert.Equal(before.Cursor, after.Cursor);
        Assert.Equal(Assert.Single(before.Pages), Assert.Single(after.Pages));
        await fixture.AssertRevisionBodiesAsync(page.ContentJson, page.Version);
    }

    /// <summary>The unchanged generic two-MiB limit still accepts an exactly sized JSON object.</summary>
    [Fact]
    public async Task ExactGenericByteLimitIsStillAcceptedWithoutRewriting()
    {
        string raw = SizedDocument(MaximumContentBytes, useMultibyte: false);
        Assert.Equal(MaximumContentBytes, Encoding.UTF8.GetByteCount(raw));
        using Fixture fixture = await Fixture.CreateAsync();
        SyncPushResponse response = await fixture.PushAsync(PageOperation("upsertPage", fixture.Page(raw)));
        OperationReceiptDto receipt = Assert.Single(response.Receipts);
        Assert.Equal("accepted", receipt.Status);
        Assert.Equal(raw, ReceiptPage(receipt).ContentJson);
        await AssertSnapshotsAsync(fixture, ReceiptPage(receipt), response.Cursor);
    }

    /// <summary>A durable rejection from the former depth gate remains immutable even when that content becomes valid.</summary>
    [Fact]
    public async Task StoredDepthRejectionRequiresANewOperationIdentityForTheNowValidContent()
    {
        using Fixture fixture = await Fixture.CreateAsync();
        string raw = RichDocument(32);
        DocumentObjectContract.Validate(raw);
        Assert.InRange(ContainerDepth(raw), 65, 128);
        SyncOperationDto operation = PageOperation("upsertPage", fixture.Page(raw));
        OperationReceiptDto rejected = new(operation.OperationId, "invalid", 0, "Invalid page payload.", null);

        // This is an explicit persisted-receipt fixture, not an execution of a substitute legacy server.
        await fixture.SeedStoredReceiptAsync(operation, rejected);
        SyncSnapshotResponse before = await fixture.Store.GetSnapshotAsync();
        Assert.Empty(before.Pages);
        using SqliteServerWorkspaceStore reopened = new(fixture.DirectoryPath);
        SyncPushResponse retry = await reopened.ApplyOperationsAsync(fixture.DeviceId,
            new SyncPushRequest(fixture.Generation, [operation]));
        AssertSameInvalid(rejected, Assert.Single(retry.Receipts));
        Assert.Equal(before.Cursor, retry.Cursor);
        Assert.Empty((await reopened.GetSnapshotAsync()).Pages);
        await fixture.AssertRevisionBodiesAsync(raw, 0);

        SyncOperationDto newIdentity = operation with { OperationId = Guid.NewGuid() };
        SyncPushResponse accepted = await reopened.ApplyOperationsAsync(fixture.DeviceId,
            new SyncPushRequest(fixture.Generation, [newIdentity]));
        OperationReceiptDto receipt = Assert.Single(accepted.Receipts);
        Assert.Equal("accepted", receipt.Status);
        Assert.Equal(before.Cursor + 1, accepted.Cursor);
        Assert.Equal(raw, ReceiptPage(receipt).ContentJson);
        Assert.Equal(1, receipt.CurrentVersion);

        SyncPushResponse oldRetryAfterCommit = await reopened.ApplyOperationsAsync(fixture.DeviceId,
            new SyncPushRequest(fixture.Generation, [operation]));
        AssertSameInvalid(rejected, Assert.Single(oldRetryAfterCommit.Receipts));
        Assert.Equal(accepted.Cursor, oldRetryAfterCommit.Cursor);
        await AssertSnapshotsAsync(fixture, ReceiptPage(receipt), accepted.Cursor);
        await fixture.AssertRevisionBodiesAsync(raw, 1);
    }

    /// <summary>Runs create, update, trash and restore through immutable operation identities and exact raw assertions.</summary>
    private static async Task AssertLifecycleAsync(Fixture fixture, string raw)
    {
        PageDto page = fixture.Page(raw);
        long cursor = (await fixture.Store.GetSnapshotAsync()).Cursor;
        List<(SyncOperationDto Operation, OperationReceiptDto Receipt)> accepted = [];
        (string Kind, bool Trashed)[] phases =
        [
            ("upsertPage", false),
            ("upsertPage", false),
            ("trashPage", true),
            ("restorePage", false),
        ];
        foreach ((string kind, bool trashed) in phases)
        {
            PageDto proposed = page with { Title = "Synthetic revision " + page.Version, IsTrashed = trashed };
            SyncOperationDto operation = PageOperation(kind, proposed);
            SyncPushResponse response = await fixture.PushAsync(operation);
            OperationReceiptDto receipt = Assert.Single(response.Receipts);
            Assert.Equal("accepted", receipt.Status);
            Assert.Equal(operation.OperationId, receipt.OperationId);
            Assert.Equal(page.Version + 1, receipt.CurrentVersion);
            Assert.Equal(++cursor, response.Cursor);
            PageDto saved = ReceiptPage(receipt);
            Assert.Equal(raw, saved.ContentJson);
            Assert.Equal(trashed, saved.IsTrashed);
            Assert.Equal(page.Version + 1, saved.Version);
            accepted.Add((operation, receipt));

            SyncPushResponse duplicate = await fixture.PushAsync(operation);
            OperationReceiptDto repeated = Assert.Single(duplicate.Receipts);
            Assert.Equal("duplicate", repeated.Status);
            Assert.Equal(receipt.CurrentVersion, repeated.CurrentVersion);
            Assert.True(JsonElement.DeepEquals(ReceiptEntity(receipt), ReceiptEntity(repeated)));
            Assert.Equal(raw, ReceiptPage(repeated).ContentJson);
            Assert.Equal(cursor, duplicate.Cursor);
            await AssertSnapshotsAsync(fixture, saved, cursor);
            page = saved;
        }

        // Even after restore, replaying an older accepted intent returns its original entity/version.
        foreach ((SyncOperationDto operation, OperationReceiptDto receipt) in accepted)
        {
            SyncPushResponse replay = await fixture.PushAsync(operation);
            OperationReceiptDto duplicate = Assert.Single(replay.Receipts);
            Assert.Equal("duplicate", duplicate.Status);
            Assert.Equal(receipt.CurrentVersion, duplicate.CurrentVersion);
            Assert.True(JsonElement.DeepEquals(ReceiptEntity(receipt), ReceiptEntity(duplicate)));
            Assert.Equal(raw, ReceiptPage(duplicate).ContentJson);
            Assert.Equal(cursor, replay.Cursor);
        }
        await AssertSnapshotsAsync(fixture, page, cursor);
        await fixture.AssertRevisionBodiesAsync(raw, phases.Length);
    }

    /// <summary>Checks full and paginated snapshots against the same committed cursor and exact raw entity.</summary>
    private static async Task AssertSnapshotsAsync(Fixture fixture, PageDto expected, long cursor)
    {
        SyncSnapshotResponse snapshot = await fixture.Store.GetSnapshotAsync();
        Assert.Equal(cursor, snapshot.Cursor);
        Assert.Equal(expected, Assert.Single(snapshot.Pages));
        SyncSnapshotChunkResponse first = await fixture.Store.GetSnapshotChunkAsync(0, cursor);
        Assert.Equal(snapshot.ServerId, first.ServerId);
        Assert.Equal(snapshot.Generation, first.Generation);
        Assert.Equal(cursor, first.Cursor);
        Assert.Equal(expected, Assert.Single(first.Pages));
        Assert.Null(first.NextOffset);
        SyncSnapshotChunkResponse pageOffset = await fixture.Store.GetSnapshotChunkAsync(1, cursor);
        Assert.Equal(snapshot.ServerId, pageOffset.ServerId);
        Assert.Equal(snapshot.Generation, pageOffset.Generation);
        Assert.Equal(cursor, pageOffset.Cursor);
        Assert.Equal(expected, Assert.Single(pageOffset.Pages));
        Assert.Null(pageOffset.NextOffset);
    }

    private static SyncOperationDto PageOperation(string kind, PageDto page) =>
        new(Guid.NewGuid(), kind, page.Id, page.Version, JsonSerializer.SerializeToElement(page, JsonSerializerOptions.Web));

    private static JsonElement ReceiptEntity(OperationReceiptDto receipt) =>
        receipt.CurrentEntity ?? throw new InvalidOperationException("The successful fixture receipt has no entity.");

    private static PageDto ReceiptPage(OperationReceiptDto receipt) =>
        ReceiptEntity(receipt).Deserialize<PageDto>(JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("The successful fixture receipt is not a page.");

    private static void AssertInvalid(OperationReceiptDto receipt, Guid operationId)
    {
        Assert.Equal(operationId, receipt.OperationId);
        Assert.Equal("invalid", receipt.Status);
        Assert.Equal("Invalid page payload.", receipt.Message);
        Assert.Equal(0, receipt.CurrentVersion);
        Assert.Null(receipt.CurrentEntity);
    }

    private static void AssertSameInvalid(OperationReceiptDto expected, OperationReceiptDto actual)
    {
        AssertInvalid(actual, expected.OperationId);
        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(expected.CurrentVersion, actual.CurrentVersion);
    }

    /// <summary>Builds a supported format-three document whose ordinary hierarchy reaches below the former JSON gate.</summary>
    private static string RichDocument(int blockquotes)
    {
        const string header = """
            { "type": "doc", "attrs": { "pageFormat": "a4", "pageOrientation": "portrait",
              "pageMarginMm": 20, "documentFormatVersion": 3.0,
              "layout": { "widthUm": 2.1e5, "heightUm": 297000.0, "marginTopUm": 20000,
                "marginRightUm": 20000, "marginBottomUm": 20000, "marginLeftUm": 20000 } },
              "content": [
            """;
        const string paragraph = """
            { "type": "paragraph", "attrs": { "textAlign": null, "lineHeight": null },
              "content": [{ "type": "text", "text": "  synthetic <>& \u03b1 🧪  " }] }
            """;
        StringBuilder json = new(header);
        for (int index = 0; index < blockquotes; index++) { json.Append("{\"type\":\"blockquote\",\"content\":["); }
        json.Append(paragraph);
        for (int index = 0; index < blockquotes; index++) { json.Append("]}"); }
        return json.Append("] }").ToString();
    }

    /// <summary>Creates a JSON object with an exact number of nested containers and deliberately noncanonical bytes.</summary>
    private static string GenericDocument(int depth)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        StringBuilder json = new();
        for (int index = 1; index < depth; index++) { json.Append("{ \"child\" : "); }
        json.Append("""{ "value": 1.00, "marker": "raw <>& \u03b1 🧪" }""");
        return json.Append('}', depth - 1).ToString();
    }

    /// <summary>Creates a well-formed object with an exact UTF-8 size, optionally much larger than its UTF-16 character count.</summary>
    private static string SizedDocument(int utf8Bytes, bool useMultibyte)
    {
        const string prefix = "{\"padding\":\"";
        const string suffix = "\"}";
        int remaining = utf8Bytes - prefix.Length - suffix.Length;
        string body = useMultibyte
            ? new string('é', remaining / 2) + (remaining % 2 == 0 ? "" : "x")
            : new string('x', remaining);
        return prefix + body + suffix;
    }

    /// <summary>Verifies fixture depth with a larger reader budget, without using the production validator.</summary>
    private static int ContainerDepth(string json)
    {
        Utf8JsonReader reader = new(Encoding.UTF8.GetBytes(json), new JsonReaderOptions { MaxDepth = 256 });
        int maximum = 0;
        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            { maximum = Math.Max(maximum, reader.CurrentDepth + 1); }
        }
        return maximum;
    }

    /// <summary>Owns one independent real SQLite store and its synthetic protocol identities.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryStoreDirectory directory;

        private Fixture(TemporaryStoreDirectory directory, SqliteServerWorkspaceStore store, Guid generation)
        { this.directory = directory; Store = store; Generation = generation; }

        public SqliteServerWorkspaceStore Store { get; }
        public Guid Generation { get; }
        public Guid DeviceId { get; } = Guid.NewGuid();
        public Guid SpaceId { get; } = Guid.NewGuid();
        public Guid PageId { get; } = Guid.NewGuid();
        public string DirectoryPath => directory.Path;

        public static async Task<Fixture> CreateAsync()
        {
            TemporaryStoreDirectory directory = new();
            SqliteServerWorkspaceStore store = new(directory.Path);
            try
            {
                SyncSnapshotResponse initial = await store.GetSnapshotAsync();
                Fixture fixture = new(directory, store, initial.Generation);
                SpaceDto space = new(fixture.SpaceId, "Synthetic depth space", 0, false, DateTimeOffset.UtcNow);
                SyncOperationDto operation = new(Guid.NewGuid(), "upsertSpace", space.Id, 0,
                    JsonSerializer.SerializeToElement(space, JsonSerializerOptions.Web));
                Assert.Equal("accepted", Assert.Single((await fixture.PushAsync(operation)).Receipts).Status);
                return fixture;
            }
            catch { store.Dispose(); directory.Dispose(); throw; }
        }

        public PageDto Page(string raw) =>
            new(PageId, SpaceId, null, "Synthetic depth page", raw, 0, false, DateTimeOffset.UtcNow);

        public Task<SyncPushResponse> PushAsync(SyncOperationDto operation) =>
            Store.ApplyOperationsAsync(DeviceId, new SyncPushRequest(Generation, [operation]));

        public async Task AssertRevisionBodiesAsync(string expectedRaw, long expectedCount)
        {
            await using SqliteConnection connection = await OpenAsync();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT entity_json FROM revisions WHERE entity_id=$page ORDER BY version;";
            command.Parameters.AddWithValue("$page", PageId.ToString("D"));
            await using SqliteDataReader reader = await command.ExecuteReaderAsync();
            long count = 0;
            while (await reader.ReadAsync())
            {
                using JsonDocument entity = JsonDocument.Parse(reader.GetString(0));
                Assert.Equal(expectedRaw, entity.RootElement.GetProperty("contentJson").GetString());
                count++;
            }
            Assert.Equal(expectedCount, count);
        }

        /// <summary>Seeds an immutable earlier-policy receipt with its real operation digest into only this fixture database.</summary>
        public async Task SeedStoredReceiptAsync(SyncOperationDto operation, OperationReceiptDto receipt)
        {
            string input = string.Join('\n', operation.Kind, operation.EntityId.ToString("D"),
                operation.ExpectedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), operation.Payload.GetRawText());
            string digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
            await using SqliteConnection connection = await OpenAsync();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "INSERT INTO receipts(device_id,operation_id,digest,receipt_json) VALUES($device,$operation,$digest,$receipt);";
            command.Parameters.AddWithValue("$device", DeviceId.ToString("D"));
            command.Parameters.AddWithValue("$operation", operation.OperationId.ToString("D"));
            command.Parameters.AddWithValue("$digest", digest);
            command.Parameters.AddWithValue("$receipt", JsonSerializer.Serialize(receipt, JsonSerializerOptions.Web));
            await command.ExecuteNonQueryAsync();
        }

        private async Task<SqliteConnection> OpenAsync()
        {
            SqliteConnection connection = new(new SqliteConnectionStringBuilder
            { DataSource = System.IO.Path.Combine(directory.Path, "workspace.sqlite3"), Pooling = false }.ToString());
            try { await connection.OpenAsync(); return connection; }
            catch { await connection.DisposeAsync(); throw; }
        }

        public void Dispose() { Store.Dispose(); directory.Dispose(); }
    }

    /// <summary>Uses the existing checked-location temporary-directory pattern; cleanup cannot target a user-selected path.</summary>
    private sealed class TemporaryStoreDirectory : IDisposable
    {
        private const string Prefix = "StudyDesk.Server.Depth.Tests-";
        private readonly string temporaryRoot = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath());

        public TemporaryStoreDirectory()
        {
            Path = System.IO.Path.Combine(temporaryRoot, Prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            string full = System.IO.Path.GetFullPath(Path);
            string name = System.IO.Path.GetFileName(full);
            if (!string.Equals(System.IO.Path.GetDirectoryName(full),
                    System.IO.Path.TrimEndingDirectorySeparator(temporaryRoot), StringComparison.OrdinalIgnoreCase)
                || !name.StartsWith(Prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(name[Prefix.Length..], "N", out _))
            { throw new InvalidOperationException("The fixture directory is outside its generated temporary location."); }
            if (Directory.Exists(full))
            {
                if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                { throw new InvalidOperationException("The fixture directory became a reparse point."); }
                Directory.Delete(full, recursive: true);
            }
        }
    }
}
