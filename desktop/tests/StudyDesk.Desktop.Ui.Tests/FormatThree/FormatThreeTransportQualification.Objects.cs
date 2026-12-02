using System.IO;
using System.Net.Http;
using System.Net;
using System.Text.Json;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Desktop.Editor;
using StudyDesk.Desktop.Synchronization;
using StudyDesk.Server.Core.Storage;

internal static partial class FormatThreeTransportQualification
{
    private static readonly IReadOnlyList<string> BothDocumentCapabilities = [StudyDataCodec.Capability, PageItemKinds.Capability, DocumentLayoutContract.Capability, DocumentObjectContract.Capability];
    private static readonly IReadOnlyList<string> LayoutOnly = [StudyDataCodec.Capability, PageItemKinds.Capability, DocumentLayoutContract.Capability];
    private static readonly IReadOnlyList<string> ObjectsOnly = [StudyDataCodec.Capability, PageItemKinds.Capability, DocumentObjectContract.Capability];
    private static readonly IReadOnlyList<string> NoDocumentCapabilities = [StudyDataCodec.Capability, PageItemKinds.Capability];
    private static readonly string[] InfoPropertyNames = ["capabilities", "generation", "protocolVersion", "serverId"];
    private static readonly Dictionary<string, int> ResponseSizes = [];
    private static int BaselineAssertions;
    private const string V1 = "{\"type\":\"doc\",\"content\":[]}";
    private const string Geometry = "{\"widthUm\":254000,\"heightUm\":304800,\"marginTopUm\":12700,\"marginRightUm\":25400,\"marginBottomUm\":38100,\"marginLeftUm\":50800}";
    private static readonly string V3 = BuildThree();
    private static readonly string V3Newer = V3.Replace("first", "next", StringComparison.Ordinal);
    private static string BuildThree()
    {
        string equation = EquationDataContract.Serialize(EquationDataContract.Parse(" \\frac{a+b}{\\sqrt{x_1^2}}+sin(α)\r\n"));
        string drawing = DrawingDataContract.Serialize(new DrawingData(DrawingKind.Arrow, DrawingAlignment.Center, 40000, 30000, new DrawingPaint(1001, "#AbCdEf", null), "literal Ω é 🩺 <text>"));
        string frame = DrawingDataContract.SerializeTextBoxLayout(new TextBoxLayout(DrawingAlignment.Right, 60000, 30000, new DrawingPaint(1001, "#123456", null), 1234));
        return " \r\n{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":3,\"layout\":" + Geometry + "},\"content\":[{\"type\":\"equation\",\"attrs\":{\"equation\":" + equation + "}},{\"type\":\"drawing\",\"attrs\":{\"drawing\":" + drawing + "}},{\"type\":\"textBox\",\"attrs\":{\"layout\":" + frame + "},\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"first Ω é 🩺\"}]}]}]}\t ";
    }
    private static async Task ObjectCasesAsync()
    {
        BaselineAssertions = Checks.Count;
        NativeBoundary();
        await CapabilityAsync("three-both", V3, BothDocumentCapabilities, null);
        await CapabilityAsync("three-layout-only", V3, LayoutOnly, typeof(DocumentObjectsCompatibilityException));
        await CapabilityAsync("three-objects-only", V3, ObjectsOnly, typeof(DocumentObjectsCompatibilityException));
        await CapabilityAsync("three-neither", V3, NoDocumentCapabilities, typeof(DocumentObjectsCompatibilityException));
        await CapabilityAsync("two-layout-only", V2, LayoutOnly, null);
        await CapabilityAsync("two-objects-only", V2, ObjectsOnly, typeof(DocumentLayoutCompatibilityException));
        await CapabilityAsync("one-neither", V1, NoDocumentCapabilities, null);
        await CapabilityAsync("opaque-unversioned", " \r\n{\"type\":\"doc\",\"attrs\":{\"futureData\":{\"kept\":\"Ω 🩺\"}},\"content\":[{\"type\":\"futureBlock\",\"attrs\":{\"untranslated\":\"é\"}}]}\t ", NoDocumentCapabilities, null);
        await CapabilityAsync("two-over-editor-oneMiB", V2 + new string(' ', 1100000), LayoutOnly, null);
        foreach (int version in new[] { 1, 2 }) { foreach (string kind in new[] { "equation", "drawing", "textBox" }) { await ForbiddenLegacyNodeAsync(version, kind); } }
        string unknownTwo = "{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":2,\"layout\":" + Geometry + "},\"content\":[{\"type\":\"futureNonReserved\",\"attrs\":{\"unknown\":true},\"content\":{\"opaque\":\"retained\"}}]}";
        await CapabilityAsync("two-unknown-ordinary-payload-stays-opaque", unknownTwo, LayoutOnly, null);
        foreach (string kind in Kinds) { await LifecycleThreeAsync(kind); }
        await NewLocalEditThreeAsync();
        await PreFreezeAsync();
        await NoPostMalformedAsync("future-four", V3.Replace("\"documentFormatVersion\":3", "\"documentFormatVersion\":4", StringComparison.Ordinal));
        await NoPostMalformedAsync("three-over-oneMiB", V3 + new string(' ', 1100000));
        await NoPostMalformedAsync("three-invalid-model", V3.Replace("\"formatVersion\":1", "\"formatVersion\":2", StringComparison.Ordinal));
        await NoPostMalformedAsync("three-duplicate-header", V3.Replace("\"documentFormatVersion\":3", "\"documentFormatVersion\":3,\"DocumentFormatVersion\":3", StringComparison.Ordinal));
        await AtomicThreeAsync();
        await AccessSerializationAsync();
        using DataServerClient oldPublicApi = new(Origin, Token(), allowInsecureLoopback: false);
        bool wrongOrigin = false, wrongToken = false;
        try { using DataServerClient invalid = new(new Uri("http://example.invalid/"), Token()); } catch (ArgumentException) { wrongOrigin = true; }
        try { using DataServerClient invalid = new(Origin, "invalid"); } catch (ArgumentException) { wrongToken = true; }
        Check("old public constructor and origin/token policies remain compatible", wrongOrigin && wrongToken);
    }
    private static void NativeBoundary()
    {
        DocumentPolicy.Validate(V3);
        DocumentPolicy.Validate(V2);
        DocumentPolicy.Validate(V1);
        Check("native policy accepts known object3 and legacy1/2 without a renderer", true);
        string exact = V3 + new string(' ', 1024 * 1024 - Encoding.UTF8.GetByteCount(V3));
        DocumentPolicy.Validate(exact);
        Check("native strict UTF8 accepts the exact oneMiB astral/whitespace envelope", Encoding.UTF8.GetByteCount(exact) == 1024 * 1024);
        Check("native rejects one byte over its raw bound", RefusesNative(exact + " "));
        Check("native rejects actual high and low surrogate without replacement", RefusesNative(V3.Replace("first", "first" + new string((char)0xd800, 1), StringComparison.Ordinal)) && RefusesNative(V3.Replace("first", "first" + new string((char)0xdc00, 1), StringComparison.Ordinal)));
        Check("native future version and malformed equation refuse before load", RefusesNative(V3.Replace("\"documentFormatVersion\":3", "\"documentFormatVersion\":4", StringComparison.Ordinal)) && RefusesNative(V3.Replace("\"formatVersion\":1", "\"formatVersion\":2", StringComparison.Ordinal)));
        string paragraph = "{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"deep\"}]}";
        string wrapped = paragraph;
        for (int i = 0; i < 46; i++) { wrapped = "{\"type\":\"blockquote\",\"content\":[" + wrapped + "]}"; }
        DocumentPolicy.Validate(ThreeDocument(wrapped));
        Check("native JSON128 admits document hierarchy depth48 for object3", true);
        Check("native rejects hierarchy depth49", RefusesNative(ThreeDocument("{\"type\":\"blockquote\",\"content\":[" + wrapped + "]}")));
        string png = "data:image/png;base64,iVBORw0KGgo=";
        DocumentPolicy.Validate(ThreeDocument("{\"type\":\"image\",\"attrs\":{\"src\":\"" + png + "\"}}"));
        Check("ordinary raster guard remains intact inside object3", DocumentPolicy.IsAllowedImage(png) && !DocumentPolicy.IsAllowedImage("https://example.invalid/image.png") && RefusesNative(ThreeDocument("{\"type\":\"image\",\"attrs\":{\"src\":\"data:image/svg+xml,<svg/>\"}}")));
        DocumentPolicy.Validate(ReadAggregateFixture("aggregate-exact.json"));
        DocumentPolicy.Validate(ReadAggregateFixture("legacy-many.json"));
        Check("native aggregate3 uses shared fixtures without a new legacy count bound", RefusesNative(ReadAggregateFixture("aggregate-over.json")));
    }
    private static string ThreeDocument(string content) => "{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":3,\"layout\":" + Geometry + "},\"content\":[" + content + "]}";
    private static bool RefusesNative(string raw)
    { try { DocumentPolicy.Validate(raw); return false; } catch (Exception error) when (error is InvalidOperationException or InvalidDataException or System.Text.Json.JsonException) { return true; } }
    private static async Task CapabilityAsync(string name, string raw, IReadOnlyList<string> capabilities, Type? failureType)
    {
        using Fixture f = await Fixture.CreateAsync(name, "upsertPage", raw);
        f.Handler.Capabilities = capabilities;
        SyncPushResponse? accepted = null; Exception? failure = null;
        try { accepted = await f.Client.PushAsync(f.Request); } catch (Exception error) when (error is DocumentObjectsCompatibilityException or DocumentLayoutCompatibilityException or HttpRequestException or JsonException) { failure = error; }
        if (failureType is not null)
        {
            Check(name + " capability refuses before any POST", failure?.GetType() == failureType && accepted is null && f.Handler.Posts == 0);
            Check(name + " preserves exact frozen body and intent", await f.UnchangedAsync());
            return;
        }
        Check(name + " returns real accepted receipt", failure is null && accepted!.Receipts.Single().Status == "accepted");
        await f.Local.ApplySyncAsync(await f.Client.GetSnapshotAsync(), accepted!);
        Check(name + " preserves opaque raw body through server and acknowledgement", (await f.Local.GetPendingOperationsAsync()).Count == 0 && (await f.Local.GetPageAsync(f.Id))!.ContentJson == raw && (await f.Server.GetSnapshotAsync()).Pages.Single().ContentJson == raw);
    }
    private static async Task ForbiddenLegacyNodeAsync(int version, string kind)
    {
        using JsonDocument document = JsonDocument.Parse(V3);
        string node = document.RootElement.GetProperty("content").EnumerateArray().Single(item => item.GetProperty("type").GetString() == kind).GetRawText();
        string raw = version == 1
            ? "{\"type\":\"doc\",\"attrs\":{\"futureOpaque\":true},\"content\":[" + node + "]}"
            : ThreeDocument(node).Replace("\"documentFormatVersion\":3", "\"documentFormatVersion\":2", StringComparison.Ordinal);
        using Fixture f = await Fixture.CreateAsync("reserved-in-legacy-" + version + "-" + kind, "upsertPage", raw);
        f.Handler.Capabilities = BothDocumentCapabilities;
        bool rejected = false;
        try { await f.Client.PushAsync(f.Request); } catch (JsonException) { rejected = true; }
        Check("legacy" + version + " reserved " + kind + " refuses before POST", rejected && f.Handler.Posts == 0);
        Check("legacy" + version + " reserved " + kind + " retains exact recoverable intent", await f.UnchangedAsync());
    }

    private static async Task LifecycleThreeAsync(string kind)
    {
        using Fixture f = await Fixture.CreateAsync("lifecycle-three-" + kind, kind, V3);
        f.Handler.Capabilities = BothDocumentCapabilities;
        f.Handler.RewriteReceipt = page => page with { ContentJson = V3Newer };
        Check("three " + kind + " rejects altered accepted raw receipt", await RefusesAsync(async () => { await f.Client.PushAsync(f.Request); }));
        Check("three " + kind + " rejects altered durable duplicate", await RefusesAsync(async () => { await f.Client.PushAsync(f.Request); }));
        Check("three " + kind + " failed receipts preserve frozen local raw", await f.UnchangedAsync());
        f.Handler.RewriteReceipt = null;
        SyncPushResponse accepted = await f.Client.PushAsync(f.Request);
        Check("three " + kind + " exact durable duplicate is accepted", accepted.Receipts.Single().Status == "duplicate");
        f.Handler.RewriteSnapshot = chunk => chunk with { Pages = chunk.Pages.Select(page => page with { ContentJson = V3Newer }).ToArray() };
        Check("three " + kind + " refuses same-revision altered snapshot before ack", await RefusesAsync(async () => { await f.Client.GetSnapshotAsync(); }));
        Check("three " + kind + " snapshot refusal preserves intent", await f.UnchangedAsync());
        f.Handler.RewriteSnapshot = null;
        await f.RemoteEditAsync(V3Newer);
        SyncSnapshotResponse newer = await f.Client.GetSnapshotAsync();
        Check("three " + kind + " admits legitimate newer body", newer.Pages.Single().Version > accepted.Receipts.Single().CurrentVersion && newer.Pages.Single().ContentJson == V3Newer);
        await f.Local.ApplySyncAsync(newer, accepted);
        Check("three " + kind + " acknowledges only after complete valid snapshot", (await f.Local.GetPendingOperationsAsync()).Count == 0 && (await f.Local.GetPageAsync(f.Id))!.ContentJson == V3Newer);
    }
    private static async Task NewLocalEditThreeAsync()
    {
        using Fixture f = await Fixture.CreateAsync("three-old-ack-new-local", "upsertPage", V3);
        f.Handler.Capabilities = BothDocumentCapabilities;
        await f.Local.SavePageAsync(f.Id, f.SpaceId, null, "New local head", V3Newer);
        SyncPushResponse accepted = await f.Client.PushAsync(f.Request);
        await f.Local.ApplySyncAsync(await f.Client.GetSnapshotAsync(), accepted);
        var pending = await f.Local.GetPendingOperationsAsync();
        Check("three old receipt cannot clear newer local raw or intent", pending.Count == 1 && pending.Single().OperationId != f.Request.Operations.Single().OperationId && (await f.Local.GetPageAsync(f.Id))!.ContentJson == V3Newer);
    }
    private static async Task PreFreezeAsync()
    {
        string path = Child(root, "current-before-freeze"), localPath = Child(path, "local");
        using SqliteLocalWorkspaceStore local = new(localPath);
        using SqliteServerWorkspaceStore server = new(Child(path, "server"));
        var space = await local.SaveSpaceAsync(Guid.NewGuid(), "Synthetic only");
        Guid id = Guid.NewGuid(); await local.SavePageAsync(id, space.Id, null, "Current saved head", V3);
        var before = await LedgerAsync(localPath);
        using MemoryHandler handler = new(server, Guid.NewGuid()) { Capabilities = LayoutOnly };
        using DataServerClient client = new(Origin, Token(), handler);
        Exception? failure = null;
        try { await client.EnsureDocumentCompatibilityAsync((await local.GetPageAsync(id))!.ContentJson); } catch (Exception error) when (error is DocumentObjectsCompatibilityException or DocumentLayoutCompatibilityException or HttpRequestException or JsonException) { failure = error; }
        var after = await LedgerAsync(localPath);
        Check("current saved object3 preflight fails before the first freeze", failure is DocumentObjectsCompatibilityException && before.Sent == 0 && before == after && handler.Posts == 0);
        Check("preflight leaves current raw head exact", (await local.GetPageAsync(id))!.ContentJson == V3);
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        bool canceledBeforeIo = false;
        try { await client.EnsureDocumentCompatibilityAsync(V3, canceled.Token); } catch (OperationCanceledException) { canceledBeforeIo = true; }
        Check("preflight cancellation performs no ledger or POST mutation", canceledBeforeIo && await LedgerAsync(localPath) == before && handler.Posts == 0);
        bool strictRejected = false;
        try { await client.EnsureDocumentCompatibilityAsync(V3.Replace("first", "first" + new string((char)0xd800, 1), StringComparison.Ordinal)); } catch (JsonException) { strictRejected = true; }
        Check("transport strict object3 never replaces unpaired source", strictRejected && handler.Posts == 0);
    }
    private static async Task<(long Outbox, long Sent)> LedgerAsync(string directory)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "workspace.sqlite3"), Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT count(*) FROM outbox),(SELECT count(*) FROM sent_operations);";
        await using var reader = await command.ExecuteReaderAsync(); await reader.ReadAsync();
        return (reader.GetInt64(0), reader.GetInt64(1));
    }
    private static async Task NoPostMalformedAsync(string name, string raw)
    {
        using Fixture f = await Fixture.CreateAsync(name, "upsertPage", raw);
        f.Handler.Capabilities = BothDocumentCapabilities;
        bool rejected = false;
        try { await f.Client.PushAsync(f.Request); } catch (JsonException) { rejected = true; }
        Check(name + " rejects before any POST despite advertised capabilities", rejected && f.Handler.Posts == 0);
        Check(name + " frozen opaque raw remains recoverable", await f.UnchangedAsync());
    }
    private static async Task AtomicThreeAsync()
    {
        using Fixture f = await Fixture.CreateAsync("atomic-three", "upsertPage", V3);
        f.Handler.Capabilities = BothDocumentCapabilities;
        Guid second = Guid.NewGuid(); await f.Local.SavePageAsync(second, f.SpaceId, null, "Second synthetic three", V3);
        var batch = await f.Local.GetPendingOperationsAsync(); string before = JsonSerializer.Serialize(batch, Wire);
        f.Handler.RewriteReceipt = page => page.Id == second ? page with { ContentJson = V3Newer } : page;
        Check("object3 invalid last receipt rejects the complete batch", await RefusesAsync(async () => { await f.Client.PushAsync(new(f.Request.Generation, batch)); }));
        f.Handler.RewriteSnapshot = chunk => chunk with { Pages = chunk.Pages.Select(page => page with { ContentJson = V3Newer }).ToArray() };
        Check("object3 rejected batch does not publish an earlier witness", (await f.Client.GetSnapshotAsync()).Pages.All(page => page.ContentJson == V3Newer));
        Check("object3 invalid batch retains every immutable intent", before == JsonSerializer.Serialize(await f.Local.GetPendingOperationsAsync(), Wire));
        f.Handler.RewriteReceipt = null; f.Handler.RewriteSnapshot = null;
        SyncPushResponse retry = await f.Client.PushAsync(new(f.Request.Generation, batch));
        await f.Local.ApplySyncAsync(await f.Client.GetSnapshotAsync(), retry);
        Check("object3 complete exact retry clears only confirmed intents", (await f.Local.GetPendingOperationsAsync()).Count == 0);
    }
    private static async Task AccessSerializationAsync()
    {
        string path = Child(root, "info-access");
        using SqliteServerWorkspaceStore server = new(path);
        using MemoryHandler handler = new(server, Guid.NewGuid()) { Capabilities = BothDocumentCapabilities };
        using DataServerClient client = new(Origin, Token(), handler);
        ServerInfoResponse info = await client.GetInfoAsync(), access = await client.VerifyAccessAsync();
        Check("info and access carry identical authoritative identity and four capabilities", info.ServerId == access.ServerId && info.Generation == access.Generation && info.Capabilities.SequenceEqual(access.Capabilities, StringComparer.Ordinal) && info.Capabilities.Count == 4);
        ResponseSizes["handler-access-v3"] = handler.LastAccessBytes;
        ServiceCollection services = new(); services.AddLogging(); services.ConfigureHttpJsonOptions(_ => { });
        using ServiceProvider provider = services.BuildServiceProvider();
        foreach (var tuple in new[] { (Name: "aspnet-info-access-v2", Value: info with { Capabilities = LayoutOnly }), (Name: "aspnet-info-access-v3", Value: info) })
        {
            DefaultHttpContext context = new() { RequestServices = provider };
            using MemoryStream bytes = new(); context.Response.Body = bytes;
            await Results.Json(tuple.Value).ExecuteAsync(context);
            byte[] body = bytes.ToArray(); ResponseSizes[tuple.Name] = body.Length;
            using JsonDocument document = JsonDocument.Parse(body);
            Check(tuple.Name + " actual Results.Json stays within unchanged 256 bytes", body.Length is > 0 and <= 256 && document.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).SequenceEqual(InfoPropertyNames, StringComparer.Ordinal));
        }
    }
    private static string ReadAggregateFixture(string name)
    {
        using Stream stream = typeof(FormatThreeTransportQualification).Assembly.GetManifestResourceStream("FormatThree.DocumentAggregate." + name)
            ?? throw new InvalidDataException("An aggregate test resource is missing.");
        using StreamReader reader = new(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
        return reader.ReadToEnd();
    }
}
