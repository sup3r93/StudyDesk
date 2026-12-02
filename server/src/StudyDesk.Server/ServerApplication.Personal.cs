using System.Globalization;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Server.Core.Runtime;
using StudyDesk.Server.Core.Security;
using StudyDesk.Server.Personal;

namespace StudyDesk.Server;

public static partial class ServerApplication
{
    private static void MapPersonalRoutes(WebApplication app, SqliteDeviceStore devices, SqliteServerPersonalStore store,
        PersonalSyncServerOptions options)
    {
        app.MapGet("/v1/personal/access", async Task<IResult> (HttpContext context) => await PersonalAuthorizeAsync(context, devices, options,
            async (device, token) => PersonalJson(await store.AccessAsync(device.Id, token).ConfigureAwait(false))));
        app.MapGet("/v1/personal/snapshot/chunks", async Task<IResult> (HttpContext context) => await PersonalAuthorizeAsync(context, devices, options,
            async (_, token) =>
            {
                PersonalBinding binding = BindingHeaders(context);
                long offset = QueryNumber(context, "offset", required: true)!.Value;
                long? cursor = QueryNumber(context, "cursor", required: false);
                RequireQueryKeys(context, "offset", "cursor");
                return PersonalJson(await store.SnapshotAsync(binding, offset, cursor, token).ConfigureAwait(false));
            }));
        app.MapGet("/v1/personal/changes", async Task<IResult> (HttpContext context) => await PersonalAuthorizeAsync(context, devices, options,
            async (_, token) =>
            {
                PersonalBinding binding = BindingHeaders(context);
                long after = QueryNumber(context, "afterCursor", required: true)!.Value;
                long? through = QueryNumber(context, "throughCursor", required: false);
                RequireQueryKeys(context, "afterCursor", "throughCursor");
                return PersonalJson(await store.ChangesAsync(binding, after, through, token).ConfigureAwait(false));
            }));
        app.MapGet("/v1/personal/receipts/{deviceId:guid}/{operationId:guid}", (HttpContext context, Guid deviceId, Guid operationId) =>
            PersonalAuthorizeAsync(context, devices, options, async (_, token) =>
            {
                RequireQueryKeys(context);
                PersonalReceipt? receipt = await store.GetReceiptAsync(BindingHeaders(context), deviceId, operationId, token).ConfigureAwait(false);
                return receipt is null ? Results.NotFound() : PersonalJson(receipt);
            }));
        app.MapGet("/v1/personal/items/{itemId:guid}/history", (HttpContext context, Guid itemId) =>
            PersonalAuthorizeAsync(context, devices, options, async (_, token) =>
            {
                var categories = context.Request.Query["category"];
                if (categories.Count != 1 || categories[0] is not { } category) { throw new PersonalProtocolException("invalid_history", 400); }
                RequireQueryKeys(context, "category", "throughCursor", "beforeCursor");
                return PersonalJson(await store.HistoryAsync(BindingHeaders(context), itemId, category,
                    QueryNumber(context, "throughCursor", required: false), QueryNumber(context, "beforeCursor", required: false), token).ConfigureAwait(false));
            }));
        app.MapPost("/v1/personal/sync/push", async Task<IResult> (HttpContext context) => await PersonalPushAsync(context, devices, store, options));
    }

    private static Task<IResult> PersonalAuthorizeAsync(HttpContext context, SqliteDeviceStore devices,
        PersonalSyncServerOptions options, Func<DeviceMetadata, CancellationToken, Task<IResult>> operation) =>
        AuthorizeAsync(context, devices, async (device, token) =>
        {
            if (!options.Enabled) { return Results.NotFound(); }
            try { return await operation(device, token).ConfigureAwait(false); }
            catch (PersonalProtocolException error) { return Results.Json(new { code = error.Code }, statusCode: error.StatusCode); }
        });

    private static async Task<IResult> PersonalPushAsync(HttpContext context, SqliteDeviceStore devices,
        SqliteServerPersonalStore store, PersonalSyncServerOptions options)
    {
        // Upload parsing deliberately releases the revocation gate. Every parse outcome re-enters it before returning.
        IResult? refusal = await context.RequestServices.GetRequiredService<DeviceOperationGate>().ExecuteAsync(async token =>
        {
            IResult? denied = RefuseAccess(context, await AuthenticateAsync(context, devices, token).ConfigureAwait(false));
            return denied ?? (!options.Enabled ? Results.NotFound() : null);
        }, context.RequestAborted).ConfigureAwait(false);
        if (refusal is not null) { return refusal; }
        PersonalPushRequest? request = null;
        string? error = null;
        int status = 400;
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            if (!context.Request.HasJsonContentType()) { error = "content_type_required"; status = 415; }
            else if (context.Request.ContentLength > PersonalSyncWire.MaximumMessageBytes) { error = "request_limit_exceeded"; status = 413; }
            else
            {
                using MemoryStream bytes = new();
                byte[] buffer = new byte[8192];
                while (true)
                {
                    int count = await context.Request.Body.ReadAsync(buffer, deadline.Token).ConfigureAwait(false);
                    if (count == 0) { break; }
                    if (bytes.Length + count > PersonalSyncWire.MaximumMessageBytes) { error = "request_limit_exceeded"; status = 413; break; }
                    bytes.Write(buffer, 0, count);
                }
                if (error is null) { request = PersonalSyncWire.Deserialize<PersonalPushRequest>(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length))); }
            }
        }
        catch (InvalidDataException) { error = "invalid_batch"; }
        catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested) { error = "request_timeout"; status = 408; }
        return await PersonalAuthorizeAsync(context, devices, options, async (device, token) =>
        {
            if (error is not null || request is null) { return Results.Json(new { code = error ?? "invalid_batch" }, statusCode: status); }
            return PersonalJson(await store.PushAsync(device.Id, request, token).ConfigureAwait(false));
        }).ConfigureAwait(false);
    }

    private static IResult PersonalJson<T>(T value) => Results.Bytes(PersonalSyncWire.Serialize(value), "application/json");
    private static PersonalBinding BindingHeaders(HttpContext context) => new(
        HeaderGuid(context, "X-StudyDesk-Server-Id"), HeaderGuid(context, "X-StudyDesk-Owner-Archive-Id"), HeaderGuid(context, "X-StudyDesk-Personal-Generation"));
    private static Guid HeaderGuid(HttpContext context, string name)
    {
        var values = context.Request.Headers[name];
        return values.Count == 1 && Guid.TryParseExact(values[0], "D", out Guid id) && id != Guid.Empty && values[0] == id.ToString("D")
            ? id : throw new PersonalProtocolException("binding_required", 400);
    }
    private static long? QueryNumber(HttpContext context, string name, bool required)
    {
        var values = context.Request.Query[name];
        if (values.Count == 0 && !required) { return null; }
        return values.Count == 1 && long.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out long value)
            ? value : throw new PersonalProtocolException("invalid_position", 400);
    }
    private static void RequireQueryKeys(HttpContext context, params string[] keys)
    { if (context.Request.Query.Keys.Any(key => !keys.Contains(key, StringComparer.Ordinal))) { throw new PersonalProtocolException("invalid_query", 400); } }
}
