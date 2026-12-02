using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Configuration;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Desktop.Synchronization;
using StudyDesk.Server.Core.Storage;

internal static partial class FormatThreeTransportQualification
{
    private static readonly JsonSerializerOptions ReportOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions Wire = JsonSerializerOptions.Web;
    private static readonly List<object> Checks = [];
    private static readonly Uri Origin = new("https://example.invalid/");
    private static readonly string[] Kinds = ["upsertPage", "trashPage", "restorePage"];
    private const string V2 = " \r\n{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":2,\"layout\":{\"widthUm\":254000,\"heightUm\":304800,\"marginTopUm\":12700,\"marginRightUm\":25400,\"marginBottomUm\":38100,\"marginLeftUm\":50800}},\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"Kept Ω é 🩺\"}]}]}\t ";
    private static readonly string Newer = V2.Replace("Kept", "Newer", StringComparison.Ordinal);
    private static string root = "";
    internal static string ResultJson { get; private set; } = "";
    internal static async Task RunAsync()
    {
        root = Path.Combine(Path.GetTempPath(), "StudyDesk.ObjectsBoundaryAudit-" + Guid.NewGuid().ToString("D"));
        VerifyOrdinaryAncestors(Path.GetDirectoryName(root)!);
        PrivateDirectoryPolicy.Ensure(root);
        foreach (string kind in Kinds)
        {
            await PositiveAsync(kind);
            await BadReceiptAsync(kind);
            await BadSnapshotAsync(kind);
            await NewerSnapshotAsync(kind);
        }
        await OldReceiptWithNewLocalEditAsync();
        await WitnessOrderAsync();
        await BatchAtomicAsync();
        foreach (string corruption in new[] { "missing", "older", "generation", "server" }) { await SnapshotCoverageAsync(corruption); }
        await UnicodeAndWhitespaceAsync();
        await ObjectCasesAsync();
        ResultJson = JsonSerializer.Serialize(new
        {
            passed = Checks.Count,
            failed = 0,
            fixtureRoot = root,
            actualClientSourceLinked = false,
            actualCopiedHostAssemblyReferenced = true,
            baselineAssertions = BaselineAssertions,
            newObjectAssertions = Checks.Count - BaselineAssertions,
            responseByteSizes = ResponseSizes,
            actualStores = true,
            remoteNetworkUsed = false,
            windowCreated = false,
            hostStarted = false,
            checks = Checks
        }, ReportOptions);
    }
    private static async Task PositiveAsync(string kind)
    {
        using Fixture f = await Fixture.CreateAsync("positive-" + kind, kind);
        SyncPushResponse accepted = await f.Client.PushAsync(f.Request);
        Check(kind + " exact positive receipt accepted", accepted.Receipts.Single().Status == "accepted");
        SyncPushResponse replay = await f.Client.PushAsync(f.Request);
        Check(kind + " durable duplicate is checked and accepted", replay.Receipts.Single().Status == "duplicate");
        await f.Local.ApplySyncAsync(await f.Client.GetSnapshotAsync(), replay);
        PageDto actual = (await f.Local.GetPageAsync(f.Id))!;
        Check(kind + " owner acknowledges only the exact Unicode and whitespace snapshot", (await f.Local.GetPendingOperationsAsync()).Count == 0 && actual.ContentJson == V2 && actual.IsTrashed == (kind == "trashPage"));
    }
    private static async Task BadReceiptAsync(string kind)
    {
        using Fixture f = await Fixture.CreateAsync("receipt-" + kind, kind);
        f.Handler.RewriteReceipt = page => page with { ContentJson = Newer };
        Check(kind + " altered accepted receipt refuses acknowledgement", await RefusesAsync(async () => { await f.Client.PushAsync(f.Request); }));
        Check(kind + " altered acknowledgement keeps frozen intent and local raw", await f.UnchangedAsync());
        // A replay of the actual committed operation returns a durable duplicate, not a synthetic status.
        Check(kind + " altered duplicate receipt is also refused", await RefusesAsync(async () => { await f.Client.PushAsync(f.Request); }));
        f.Handler.RewriteReceipt = null;
        SyncPushResponse retry = await f.Client.PushAsync(f.Request);
        await f.Local.ApplySyncAsync(await f.Client.GetSnapshotAsync(), retry);
        Check(kind + " exact duplicate recovers without resubmitting a new operation", retry.Receipts.Single().Status == "duplicate" && (await f.Local.GetPendingOperationsAsync()).Count == 0);
    }
    private static async Task BadSnapshotAsync(string kind)
    {
        using Fixture f = await Fixture.CreateAsync("snapshot-" + kind, kind);
        SyncPushResponse accepted = await f.Client.PushAsync(f.Request);
        f.Handler.RewriteSnapshot = chunk => chunk with { Pages = chunk.Pages.Select(page => page with { ContentJson = Newer }).ToArray() };
        Check(kind + " same-revision altered snapshot is refused before owner apply", await RefusesAsync(async () => { await f.Client.GetSnapshotAsync(); }));
        Check(kind + " failed snapshot leaves frozen intent and local raw exact", await f.UnchangedAsync());
        f.Handler.RewriteSnapshot = null;
        await f.Local.ApplySyncAsync(await f.Client.GetSnapshotAsync(), accepted);
        Check(kind + " later exact snapshot permits original acknowledgement", (await f.Local.GetPendingOperationsAsync()).Count == 0 && (await f.Local.GetPageAsync(f.Id))!.ContentJson == V2);
    }
    private static async Task NewerSnapshotAsync(string kind)
    {
        using Fixture f = await Fixture.CreateAsync("newer-" + kind, kind);
        SyncPushResponse accepted = await f.Client.PushAsync(f.Request);
        long confirmed = accepted.Receipts.Single().CurrentVersion;
        PageDto updated = await f.RemoteEditAsync(Newer);
        SyncSnapshotResponse snapshot = await f.Client.GetSnapshotAsync();
        Check(kind + " genuinely newer server revision may carry a different body", snapshot.Pages.Single().Version > confirmed && snapshot.Pages.Single().ContentJson == Newer);
        await f.Local.ApplySyncAsync(snapshot, accepted);
        Check(kind + " owner applies newer legitimate snapshot after old receipt", (await f.Local.GetPendingOperationsAsync()).Count == 0 && (await f.Local.GetPageAsync(f.Id))!.ContentJson == updated.ContentJson);
    }
    private static async Task OldReceiptWithNewLocalEditAsync()
    {
        using Fixture f = await Fixture.CreateAsync("old-receipt-new-local-edit", "upsertPage");
        await f.Local.SavePageAsync(f.Id, f.SpaceId, null, "Synthetic layout", Newer);
        SyncPushResponse accepted = await f.Client.PushAsync(f.Request);
        await f.Local.ApplySyncAsync(await f.Client.GetSnapshotAsync(), accepted);
        var pending = await f.Local.GetPendingOperationsAsync();
        Check("old exact receipt never acknowledges the newer local edit", pending.Count == 1 && pending.Single().OperationId != f.Request.Operations.Single().OperationId && pending.Single().Payload.GetProperty("contentJson").GetString() == Newer);
        Check("newer local raw remains displayed while old receipt is acknowledged", (await f.Local.GetPageAsync(f.Id))!.ContentJson == Newer);
        SyncPushResponse newerReceipt = await f.Client.PushAsync(new(f.Request.Generation, pending));
        await f.Local.ApplySyncAsync(await f.Client.GetSnapshotAsync(), newerReceipt);
        Check("newer local operation separately commits and clears its own intent", (await f.Local.GetPendingOperationsAsync()).Count == 0 && (await f.Server.GetSnapshotAsync()).Pages.Single().ContentJson == Newer);
    }
    private static async Task WitnessOrderAsync()
    {
        using Fixture f = await Fixture.CreateAsync("witness-order", "upsertPage");
        await f.Client.PushAsync(f.Request);
        PageDto newer = await f.RemoteEditAsync(Newer);
        // Resend an exact representation of the newer real operation through this client, creating the newer witness.
        SyncOperationDto next = new(Guid.NewGuid(), "upsertPage", f.Id, newer.Version, JsonSerializer.SerializeToElement(newer with { ContentJson = V2 }, Wire));
        SyncPushResponse newest = await f.Client.PushAsync(new(f.Request.Generation, [next]));
        long highest = newest.Receipts.Single().CurrentVersion;
        await f.Client.PushAsync(f.Request);
        f.Handler.RewriteSnapshot = chunk => chunk with { Pages = chunk.Pages.Select(page => page with { Version = highest - 1, ContentJson = V2 }).ToArray() };
        Check("old duplicate cannot replace a newer witness and allow rollback", await RefusesAsync(async () => { await f.Client.GetSnapshotAsync(); }));
        f.Handler.RewriteSnapshot = null;
        Check("newest witness survives the old replay", (await f.Client.GetSnapshotAsync()).Pages.Single().Version == highest);
        // Same revision must not silently replace a previously verified hash, even if a response matches its proposed body.
        SyncOperationDto inconsistent = f.Request.Operations.Single() with { OperationId = Guid.NewGuid(), Payload = JsonSerializer.SerializeToElement(newer, Wire) };
        f.Handler.OverridePush = _ => newest with { Receipts = [new OperationReceiptDto(inconsistent.OperationId, "accepted", highest, null, JsonSerializer.SerializeToElement(newer with { Version = highest }, Wire))] };
        Check("same-version different raw receipt cannot overwrite existing witness", await RefusesAsync(async () => { await f.Client.PushAsync(new(f.Request.Generation, [inconsistent])); }));
    }
    private static async Task BatchAtomicAsync()
    {
        using Fixture f = await Fixture.CreateAsync("atomic-batch", "upsertPage");
        Guid second = Guid.NewGuid();
        await f.Local.SavePageAsync(second, f.SpaceId, null, "Second synthetic layout", V2);
        var batch = await f.Local.GetPendingOperationsAsync();
        f.Handler.RewriteReceipt = page => page.Id == second ? page with { ContentJson = Newer } : page;
        Check("invalid final receipt rejects the complete batch", await RefusesAsync(async () => { await f.Client.PushAsync(new(f.Request.Generation, batch)); }));
        f.Handler.RewriteSnapshot = chunk => chunk with { Pages = chunk.Pages.Select(page => page with { ContentJson = Newer }).ToArray() };
        // No receipt batch was exposed to the owner, so no partial witness may have been published.
        Check("rejected batch publishes no partial witness", (await f.Client.GetSnapshotAsync()).Pages.All(page => page.ContentJson == Newer));
        Check("rejected batch leaves all local intents untouched", JsonSerializer.Serialize(batch, Wire) == JsonSerializer.Serialize(await f.Local.GetPendingOperationsAsync(), Wire));
        f.Handler.RewriteReceipt = null; f.Handler.RewriteSnapshot = null;
        SyncPushResponse replay = await f.Client.PushAsync(new(f.Request.Generation, batch));
        await f.Local.ApplySyncAsync(await f.Client.GetSnapshotAsync(), replay);
        Check("whole-batch retry validates both exact duplicates", (await f.Local.GetPendingOperationsAsync()).Count == 0);
    }
    private static async Task SnapshotCoverageAsync(string corruption)
    {
        using Fixture f = await Fixture.CreateAsync("coverage-" + corruption, "trashPage");
        await f.Client.PushAsync(f.Request);
        f.Handler.RewriteSnapshot = chunk => corruption switch
        {
            "missing" => chunk with { Pages = [] },
            "older" => chunk with { Pages = chunk.Pages.Select(page => page with { Version = page.Version - 1 }).ToArray() },
            "generation" => chunk with { Generation = f.ForeignIdentity },
            "server" => chunk with { ServerId = f.ForeignIdentity },
            _ => throw new InvalidOperationException("Unknown private scenario.")
        };
        Check("snapshot " + corruption + " evidence refuses acknowledgement", await RefusesAsync(async () => { await f.Client.GetSnapshotAsync(); }));
        Check("snapshot " + corruption + " refusal preserves exact local work", await f.UnchangedAsync());
    }
    private static async Task UnicodeAndWhitespaceAsync()
    {
        using Fixture f = await Fixture.CreateAsync("unicode-whitespace", "upsertPage");
        await f.Client.PushAsync(f.Request);
        foreach ((string name, string changed) in new[] { ("Unicode composition", V2.Replace("é", "é", StringComparison.Ordinal)), ("whitespace", V2.Trim()) })
        {
            f.Handler.RewriteSnapshot = chunk => chunk with { Pages = chunk.Pages.Select(page => page with { ContentJson = changed }).ToArray() };
            Check(name + " changes are not normalized by the UTF8 witness", await RefusesAsync(async () => { await f.Client.GetSnapshotAsync(); }));
        }
        f.Handler.RewriteSnapshot = null;
        Check("raw Unicode astral and original whitespace survive exact verification", (await f.Client.GetSnapshotAsync()).Pages.Single().ContentJson == V2 && await f.UnchangedAsync());
    }
    private static async Task<bool> RefusesAsync(Func<Task> action) { try { await action(); return false; } catch (HttpRequestException) { return true; } }
    private static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static string Child(string parent, string name) { string path = Path.Combine(parent, name); PrivateDirectoryPolicy.Ensure(path); VerifyOrdinaryAncestors(path); return path; }
    private static void VerifyOrdinaryAncestors(string path)
    { for (DirectoryInfo? directory = new(path); directory is not null; directory = directory.Parent) { directory.Refresh(); if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) { throw new InvalidOperationException("Synthetic fixture has redirected ancestry."); } } }
    private static void Check(string name, bool condition) { if (!condition) { throw new InvalidOperationException("Qualification failed: " + name); } Checks.Add(new { name, passed = true }); }
    private sealed class Fixture : IDisposable
    {
        internal required SqliteLocalWorkspaceStore Local;
        internal required SqliteServerWorkspaceStore Server;
        internal required MemoryHandler Handler;
        internal required DataServerClient Client;
        internal required SyncPushRequest Request;
        internal required Guid Id, SpaceId;
        internal string OriginalRaw = V2;
        internal readonly Guid ForeignIdentity = Guid.NewGuid();
        private string frozen = "";
        internal static async Task<Fixture> CreateAsync(string name, string kind, string raw = V2)
        {
            string path = Child(root, name);
            SqliteLocalWorkspaceStore local = new(Child(path, "local"));
            SqliteServerWorkspaceStore server = new(Child(path, "server"));
            Guid device = Guid.NewGuid(), id = Guid.NewGuid();
            SpaceDto space = await local.SaveSpaceAsync(Guid.NewGuid(), "Synthetic only");
            await local.SavePageAsync(id, space.Id, null, "Synthetic layout", raw);
            await DirectSync(local, server, device);
            if (kind == "restorePage") { await local.SetPageTrashAsync(id, true); await DirectSync(local, server, device); }
            if (kind == "upsertPage") { await local.SavePageAsync(id, space.Id, null, "Synthetic layout edited", raw); }
            else { await local.SetPageTrashAsync(id, kind == "trashPage"); }
            var pending = await local.GetPendingOperationsAsync();
            if (pending.Count != 1 || pending[0].Kind != kind) { throw new InvalidOperationException("Unexpected synthetic operation."); }
            MemoryHandler handler = new(server, device);
            DataServerClient client = new(Origin, Token(), handler);
            return new Fixture { Local = local, Server = server, Handler = handler, Client = client, Request = new((await server.GetSnapshotAsync()).Generation, pending), Id = id, SpaceId = space.Id, OriginalRaw = raw, frozen = JsonSerializer.Serialize(pending, Wire) };
        }
        internal async Task<bool> UnchangedAsync() => frozen == JsonSerializer.Serialize(await Local.GetPendingOperationsAsync(), Wire) && (await Local.GetPageAsync(Id))!.ContentJson == OriginalRaw;
        internal async Task<PageDto> RemoteEditAsync(string raw)
        {
            var snapshot = await Server.GetSnapshotAsync();
            PageDto page = snapshot.Pages.Single(item => item.Id == Id);
            SyncOperationDto remote = new(Guid.NewGuid(), "upsertPage", Id, page.Version, JsonSerializer.SerializeToElement(page with { ContentJson = raw }, Wire));
            SyncPushResponse response = await Server.ApplyOperationsAsync(Guid.NewGuid(), new(snapshot.Generation, [remote]));
            if (response.Receipts.Single().Status != "accepted") { throw new InvalidOperationException("Synthetic remote edit was not accepted."); }
            return (await Server.GetSnapshotAsync()).Pages.Single(item => item.Id == Id);
        }
        public void Dispose() { Client.Dispose(); Local.Dispose(); Server.Dispose(); }
    }
    private static async Task DirectSync(SqliteLocalWorkspaceStore local, SqliteServerWorkspaceStore server, Guid device)
    {
        var snapshot = await server.GetSnapshotAsync();
        var receipt = await server.ApplyOperationsAsync(device, new(snapshot.Generation, await local.GetPendingOperationsAsync()));
        await local.ApplySyncAsync(await server.GetSnapshotAsync(), receipt);
    }
    private sealed class MemoryHandler(SqliteServerWorkspaceStore server, Guid device) : HttpMessageHandler
    {
        internal Func<PageDto, PageDto>? RewriteReceipt;
        internal IReadOnlyList<string> Capabilities = [StudyDataCodec.Capability, PageItemKinds.Capability, DocumentLayoutContract.Capability];
        internal int Posts, Gets, SnapshotGets, LastAccessBytes;
        internal Func<SyncSnapshotChunkResponse, SyncSnapshotChunkResponse>? RewriteSnapshot;
        internal Func<SyncPushRequest, SyncPushResponse>? OverridePush;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/v1/server")
            {
                if (request.Headers.Authorization is not null) { throw new InvalidOperationException("Public identity leaked a token."); }
                Gets++;
                var identity = await server.GetSnapshotAsync(cancellationToken);
                return Json(new ServerInfoResponse(identity.ServerId, identity.Generation, 1) { Capabilities = Capabilities });
            }
            if (request.Headers.Authorization?.Scheme != "Bearer") { throw new InvalidOperationException("Missing synthetic credential header."); }
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/v1/access")
            {
                var identity = await server.GetSnapshotAsync(cancellationToken);
                ServerInfoResponse info = new(identity.ServerId, identity.Generation, 1) { Capabilities = Capabilities };
                LastAccessBytes = JsonSerializer.SerializeToUtf8Bytes(info, Wire).Length;
                return Json(info);
            }
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/v1/sync/push")
            {
                Posts++;
                var body = (await request.Content!.ReadFromJsonAsync<SyncPushRequest>(Wire, cancellationToken))!;
                SyncPushResponse response = OverridePush is not null ? OverridePush(body) : await server.ApplyOperationsAsync(device, body, cancellationToken);
                if (RewriteReceipt is not null) { response = response with { Receipts = response.Receipts.Select(receipt => receipt.CurrentEntity is JsonElement entity && entity.TryGetProperty("contentJson", out _) ? receipt with { CurrentEntity = JsonSerializer.SerializeToElement(RewriteReceipt(entity.Deserialize<PageDto>(Wire)!), Wire) } : receipt).ToArray() }; }
                return Json(response);
            }
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/v1/snapshot/chunks")
            {
                SnapshotGets++;
                var query = request.RequestUri.Query.TrimStart('?').Split('&').Select(part => part.Split('=')).ToDictionary(part => part[0], part => part[1], StringComparer.Ordinal);
                long offset = long.Parse(query["offset"], System.Globalization.CultureInfo.InvariantCulture);
                long? cursor = query.TryGetValue("cursor", out string? value) ? long.Parse(value, System.Globalization.CultureInfo.InvariantCulture) : null;
                SyncSnapshotChunkResponse chunk = await server.GetSnapshotChunkAsync(offset, cursor, cancellationToken);
                return Json(RewriteSnapshot is null ? chunk : RewriteSnapshot(chunk));
            }
            throw new InvalidOperationException("Unexpected transport request.");
        }
        private static HttpResponseMessage Json<T>(T response) => new(HttpStatusCode.OK) { Content = JsonContent.Create(response) };
    }
}
