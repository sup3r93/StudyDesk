using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Synchronization;

/// <summary>Uses native HTTP transport so credentials never enter the embedded editor.</summary>
public sealed class DataServerClient : IDisposable
{
    private const long MaximumResponseBytes = 32 * 1024 * 1024;
    private const long MaximumSnapshotBytes = 256 * 1024 * 1024;
    private const int MaximumSnapshotEntities = 100000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly HttpClient client;
    private readonly string token;
    private ServerInfoResponse? serverInfo;
    private const int LayoutWitnessBytes = 16 + 16 + 16 + 8 + 32;
    private readonly object layoutWitnessGate = new();
    private readonly Dictionary<Guid, DocumentLayoutWitness> layoutWitnesses = [];
    private long layoutWitnessBytes;
    private sealed record DocumentLayoutWitness(Guid ServerId, Guid Generation, long Version, byte[] ContentHash);

    /// <summary>Creates a bounded client with normal certificate validation and no automatic redirects.</summary>
    public DataServerClient(Uri origin, string token, bool allowInsecureLoopback = false)
        : this(origin, token, null, allowInsecureLoopback)
    {
    }

    /// <summary>Allows isolated transport tests while retaining production origin/token validation and owned handler disposal.</summary>
    internal DataServerClient(Uri origin, string token, HttpMessageHandler? handler, bool allowInsecureLoopback = false)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ServerEndpointPolicy.Validate(origin.AbsoluteUri, allowInsecureLoopback);
        ConnectionStore.ValidateToken(token);
        this.token = token;
        handler ??= new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false };
        client = new HttpClient(handler) { BaseAddress = origin, Timeout = TimeSpan.FromSeconds(30) };
    }

    /// <summary>Obtains public identity without attaching the association token.</summary>
    public async Task<ServerInfoResponse> GetInfoAsync(CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "v1/server");
        using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        serverInfo = await ReadAsync<ServerInfoResponse>(response, cancellationToken).ConfigureAwait(false);
        return serverInfo;
    }

    /// <summary>Checks the device credential without downloading the owner's full workspace.</summary>
    public async Task<ServerInfoResponse> VerifyAccessAsync(CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "v1/access");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<ServerInfoResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stops downgrade synchronization before either an upload or a snapshot can lose native metadata.</summary>
    public async Task EnsureStudyDataCompatibilityAsync(bool hasStudyData, CancellationToken cancellationToken = default)
    {
        if (!hasStudyData)
        {
            return;
        }
        ServerInfoResponse info = serverInfo ?? await GetInfoAsync(cancellationToken).ConfigureAwait(false);
        if (info.Capabilities is null || !info.Capabilities.Contains(StudyDataCodec.Capability, StringComparer.Ordinal))
        {
            throw new StudyDataCompatibilityException();
        }
    }

    /// <summary>Stops downgrade synchronization before folders or categorized documents can lose their type.</summary>
    public async Task EnsureItemKindCompatibilityAsync(bool hasStructuredItems, CancellationToken cancellationToken = default)
    {
        if (!hasStructuredItems) { return; }
        ServerInfoResponse info = serverInfo ?? await GetInfoAsync(cancellationToken).ConfigureAwait(false);
        if (info.Capabilities is null || !info.Capabilities.Contains(PageItemKinds.Capability, StringComparer.Ordinal))
        { throw new ItemKindCompatibilityException(); }
    }

    /// <summary>Validates a known raw document and checks its required capabilities without freezing or acknowledging any local operation.</summary>
    public async Task EnsureDocumentCompatibilityAsync(string contentJson, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contentJson);
        cancellationToken.ThrowIfCancellationRequested();
        int version = ReadDocumentVersion(contentJson);
        if (version == 1) { return; }
        ServerInfoResponse info = serverInfo ?? await GetInfoAsync(cancellationToken).ConfigureAwait(false);
        bool layout = info.Capabilities?.Contains(DocumentLayoutContract.Capability, StringComparer.Ordinal) == true;
        if (version == 3 && (!layout || info.Capabilities?.Contains(DocumentObjectContract.Capability, StringComparer.Ordinal) != true))
        { throw new DocumentObjectsCompatibilityException(); }
        if (!layout) { throw new DocumentLayoutCompatibilityException(); }
    }

    /// <summary>Uploads a bounded operation batch and awaits a durable server receipt.</summary>
    public async Task<SyncPushResponse> PushAsync(SyncPushRequest body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        bool hasStructuredItems = false;
        foreach (SyncOperationDto operation in body.Operations.Where(operation => IsPageOperation(operation.Kind)))
        {
            string kind = PageItemKinds.ReadEnvelope(operation.Payload);
            if (!PageItemKinds.IsKnown(kind)) { throw new JsonException("This client cannot upload a future item category."); }
            hasStructuredItems |= kind != PageItemKinds.Note;
        }
        await EnsureItemKindCompatibilityAsync(hasStructuredItems, cancellationToken).ConfigureAwait(false);
        foreach (SyncOperationDto operation in body.Operations.Where(operation => IsPageOperation(operation.Kind)))
        {
            string? content = ReadDocumentContent(operation.Payload);
            if (content is not null) { await EnsureDocumentCompatibilityAsync(content, cancellationToken).ConfigureAwait(false); }
        }
        bool hasExplicitStudyData = body.Operations.Any(operation => TryGetStudyData(operation.Payload, out _));
        if (hasExplicitStudyData && serverInfo is null)
        {
            // Public callers need the same clear-acknowledgment protection as the native synchronization coordinator.
            await GetInfoAsync(cancellationToken).ConfigureAwait(false);
        }
        bool hasStudyData = body.Operations.Any(operation => TryGetStudyData(operation.Payload, out string? json)
            && !StudyDataCodec.IsEmpty(json!));
        await EnsureStudyDataCompatibilityAsync(hasStudyData, cancellationToken).ConfigureAwait(false);
        using HttpRequestMessage request = new(HttpMethod.Post, "v1/sync/push") { Content = JsonContent.Create(body, options: JsonOptions) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        SyncPushResponse result = await ReadAsync<SyncPushResponse>(response, cancellationToken).ConfigureAwait(false);
        ValidateStudyDataReceipts(body, result, serverInfo?.Capabilities?.Contains(StudyDataCodec.Capability, StringComparer.Ordinal) == true);
        ValidateItemKindReceipts(body, result, serverInfo?.Capabilities?.Contains(PageItemKinds.Capability, StringComparer.Ordinal) == true);
        ValidateDocumentLayoutReceipts(body, result);
        return result;
    }

    /// <summary>Assembles one coherent snapshot from bounded chunks without acknowledging partial downloads.</summary>
    public async Task<SyncSnapshotResponse> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        List<SpaceDto> spaces = [];
        List<PageDto> pages = [];
        HashSet<Guid> identities = [];
        Guid serverId = Guid.Empty;
        Guid generation = Guid.Empty;
        long? cursor = null;
        long offset = 0;
        long totalBytes = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = "v1/snapshot/chunks?offset=" + offset.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + (cursor.HasValue ? "&cursor=" + cursor.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty);
            using HttpRequestMessage request = new(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            JsonElement rawChunk = await ReadAsync<JsonElement>(response, cancellationToken, size =>
            {
                totalBytes += size;
                if (totalBytes > MaximumSnapshotBytes)
                {
                    throw new HttpRequestException("The workspace exceeds this version's 256 MiB snapshot limit. Local notes are unchanged.");
                }
            }).ConfigureAwait(false);
            if (serverInfo?.Capabilities?.Contains(StudyDataCodec.Capability, StringComparer.Ordinal) == true)
            {
                JsonElement rawPages = GetUniqueProperty(rawChunk, "pages");
                if (rawPages.ValueKind != JsonValueKind.Array)
                {
                    throw new JsonException("The server returned an invalid page collection.");
                }
                foreach (JsonElement rawPage in rawPages.EnumerateArray())
                {
                    if (!TryGetStudyData(rawPage, out string? metadata))
                    {
                        throw new HttpRequestException("The server omitted supported study metadata. Local work is preserved.");
                    }
                    StudyDataCodec.ValidateEnvelope(metadata!);
                }
            }
            bool supportsKinds = serverInfo?.Capabilities?.Contains(PageItemKinds.Capability, StringComparer.Ordinal) == true;
            JsonElement typedPages = GetUniqueProperty(rawChunk, "pages");
            if (typedPages.ValueKind != JsonValueKind.Array) { throw new JsonException("The server returned an invalid page collection."); }
            foreach (JsonElement rawPage in typedPages.EnumerateArray())
            {
                string kind = PageItemKinds.ReadEnvelope(rawPage, supportsKinds);
                if (!supportsKinds && kind != PageItemKinds.Note) { throw new ItemKindCompatibilityException(); }
            }
            SyncSnapshotChunkResponse chunk = rawChunk.Deserialize<SyncSnapshotChunkResponse>(JsonOptions)
                ?? throw new JsonException("The server returned an empty snapshot chunk.");
            if (chunk.ServerId == Guid.Empty || chunk.Generation == Guid.Empty || chunk.Cursor < 0 || chunk.Spaces is null || chunk.Pages is null
                || chunk.Spaces.Count > 64 || chunk.Pages.Count > 1)
            {
                throw new HttpRequestException("The server returned an invalid snapshot chunk.");
            }

            if (cursor is null)
            {
                serverId = chunk.ServerId;
                generation = chunk.Generation;
                cursor = chunk.Cursor;
            }
            else if (chunk.ServerId != serverId || chunk.Generation != generation || chunk.Cursor != cursor.Value)
            {
                throw new HttpRequestException("The workspace changed during download. Retry synchronization; local work is preserved.");
            }

            int count = chunk.Spaces.Count + chunk.Pages.Count;
            if (spaces.Count + pages.Count + count > MaximumSnapshotEntities
                || (chunk.NextOffset.HasValue && (count == 0 || chunk.NextOffset.Value != offset + count)))
            {
                throw new HttpRequestException("The server snapshot has an invalid continuation or too many entities.");
            }

            foreach (SpaceDto space in chunk.Spaces)
            {
                if (space is null || space.Id == Guid.Empty || !identities.Add(space.Id))
                {
                    throw new HttpRequestException("The snapshot contains an invalid or repeated entity identity.");
                }

                spaces.Add(space);
            }

            foreach (PageDto page in chunk.Pages)
            {
                if (page is null || page.Id == Guid.Empty || !identities.Add(page.Id))
                {
                    throw new HttpRequestException("The snapshot contains an invalid or repeated entity identity.");
                }

                StudyDataCodec.ValidateEnvelope(page.StudyDataJson);
                PageItemKinds.ValidateEnvelope(page.ItemKind);
                pages.Add(page);
            }

            if (chunk.NextOffset is not long next)
            {
                ValidateDocumentLayoutSnapshot(serverId, generation, pages);
                return new SyncSnapshotResponse(serverId, generation, cursor.Value, spaces, pages);
            }

            offset = next;
        }
    }

    /// <summary>Releases the native connection pool and credential-bearing request headers.</summary>
    public void Dispose()
    {
        client.DefaultRequestHeaders.Authorization = null;
        client.Dispose();
        lock (layoutWitnessGate) { layoutWitnesses.Clear(); layoutWitnessBytes = 0; }
    }

    /// <summary>Identifies only actual page lifecycle operations, never spaces or unrelated future messages.</summary>
    private static bool IsPageOperation(string kind) => kind is "upsertPage" or "trashPage" or "restorePage";

    /// <summary>Verifies immutable item categories before an accepted receipt can clear a local intent.</summary>
    private static void ValidateItemKindReceipts(SyncPushRequest request, SyncPushResponse response, bool supportsKinds)
    {
        foreach (SyncOperationDto operation in request.Operations.Where(operation => IsPageOperation(operation.Kind)))
        {
            string proposed = PageItemKinds.ReadEnvelope(operation.Payload);
            OperationReceiptDto? receipt = response.Receipts?.SingleOrDefault(item => item.OperationId == operation.OperationId);
            if (receipt?.Status is not ("accepted" or "duplicate")) { continue; }
            if (receipt.CurrentEntity is not JsonElement retained)
            { throw new HttpRequestException("The server omitted the accepted item category. Local work is preserved."); }
            string actual = PageItemKinds.ReadEnvelope(retained, supportsKinds || proposed != PageItemKinds.Note);
            if (actual != proposed)
            { throw new HttpRequestException("The server changed the immutable item category. Local work is preserved."); }
        }
    }

    /// <summary>Requires positive receipts to prove that the submitted metadata was retained.</summary>
    private static void ValidateStudyDataReceipts(SyncPushRequest request, SyncPushResponse response, bool supportsStudyData)
    {
        foreach (SyncOperationDto operation in request.Operations)
        {
            if (!TryGetStudyData(operation.Payload, out string? proposed) || (!supportsStudyData && StudyDataCodec.IsEmpty(proposed!)))
            {
                continue;
            }
            OperationReceiptDto? receipt = response.Receipts?.SingleOrDefault(item => item.OperationId == operation.OperationId);
            if (receipt?.Status is "accepted" or "duplicate")
            {
                if (receipt.CurrentEntity is not JsonElement entity || !TryGetStudyData(entity, out string? retained)
                    || (!string.Equals(proposed, retained, StringComparison.Ordinal)
                        && StudyDataCodec.Canonicalize(proposed!) != StudyDataCodec.Canonicalize(retained!)))
                {
                    throw new HttpRequestException("The server did not retain the submitted study metadata. Local work is preserved.");
                }
            }
        }
    }

    /// <summary>Requires every positive page-lifecycle receipt to retain its exact proposed version-two/three body, then records bounded evidence for the following snapshot.</summary>
    private void ValidateDocumentLayoutReceipts(SyncPushRequest request, SyncPushResponse response)
    {
        List<(Guid PageId, DocumentLayoutWitness Witness)> verified = [];
        foreach (SyncOperationDto operation in request.Operations.Where(operation => IsPageOperation(operation.Kind)))
        {
            if (!TryGetVersionedDocument(operation.Payload, out string? proposed)) { continue; }
            OperationReceiptDto? receipt = response.Receipts?.SingleOrDefault(item => item.OperationId == operation.OperationId);
            if (receipt?.Status is not ("accepted" or "duplicate")) { continue; }
            if (receipt.CurrentEntity is not JsonElement entity || !string.Equals(proposed, ReadDocumentContent(entity), StringComparison.Ordinal))
            { throw InconsistentLayout(); }
            JsonElement id = GetUniqueProperty(entity, "id");
            JsonElement version = GetUniqueProperty(entity, "version");
            if (id.ValueKind != JsonValueKind.String || !id.TryGetGuid(out Guid pageId) || pageId != operation.EntityId
                || version.ValueKind != JsonValueKind.Number || !version.TryGetInt64(out long revision) || revision <= 0 || revision != receipt.CurrentVersion
                || serverInfo is null || serverInfo.ServerId == Guid.Empty || response.Generation != request.Generation || response.Generation != serverInfo.Generation)
            { throw InconsistentLayout(); }
            if (verified.Count >= MaximumSnapshotEntities) { throw WitnessLimit(); }
            verified.Add((pageId, new DocumentLayoutWitness(serverInfo.ServerId, response.Generation, revision, LayoutHash(proposed!))));
        }
        lock (layoutWitnessGate)
        {
            Dictionary<Guid, DocumentLayoutWitness> updates = [];
            foreach ((Guid pageId, DocumentLayoutWitness candidate) in verified)
            {
                bool known = updates.TryGetValue(pageId, out DocumentLayoutWitness? previous) || layoutWitnesses.TryGetValue(pageId, out previous);
                if (known)
                {
                    if (previous!.ServerId != candidate.ServerId || previous.Generation != candidate.Generation
                        || (previous.Version == candidate.Version && !CryptographicOperations.FixedTimeEquals(previous.ContentHash, candidate.ContentHash)))
                    { throw InconsistentLayout(); }
                    if (candidate.Version <= previous.Version) { continue; }
                }
                updates[pageId] = candidate;
            }
            int additions = updates.Keys.Count(pageId => !layoutWitnesses.ContainsKey(pageId));
            long bytes = checked(layoutWitnessBytes + (long)additions * LayoutWitnessBytes);
            if (layoutWitnesses.Count + additions > MaximumSnapshotEntities || bytes > MaximumSnapshotBytes) { throw WitnessLimit(); }
            foreach ((Guid pageId, DocumentLayoutWitness witness) in updates) { layoutWitnesses[pageId] = witness; }
            layoutWitnessBytes = bytes;
        }
    }

    /// <summary>Rejects omitted, rolled-back or rewritten confirmed revisions before returning a snapshot that could acknowledge a local intent.</summary>
    private void ValidateDocumentLayoutSnapshot(Guid serverId, Guid generation, IReadOnlyList<PageDto> pages)
    {
        lock (layoutWitnessGate)
        {
            if (layoutWitnesses.Count == 0) { return; }
            HashSet<Guid> found = [];
            foreach (PageDto page in pages)
            {
                if (!layoutWitnesses.TryGetValue(page.Id, out DocumentLayoutWitness? witness)) { continue; }
                if (witness.ServerId != serverId || witness.Generation != generation || page.Version < witness.Version
                    || (page.Version == witness.Version && (page.ContentJson is null
                        || !CryptographicOperations.FixedTimeEquals(witness.ContentHash, LayoutHash(page.ContentJson)))))
                { throw InconsistentLayout(); }
                found.Add(page.Id);
            }
            if (found.Count != layoutWitnesses.Count) { throw InconsistentLayout(); }
        }
    }

    private static byte[] LayoutHash(string content)
    {
        try { return SHA256.HashData(StrictUtf8.GetBytes(content)); }
        catch (EncoderFallbackException) { throw InconsistentLayout(); }
    }
    private static HttpRequestException InconsistentLayout() => new("The server did not retain the confirmed page layout. Local work is preserved.");
    private static HttpRequestException WitnessLimit() => new("The confirmed layout evidence exceeds this client's bounded synchronization limits. Local work is preserved.");

    /// <summary>Interprets known opt-in versions only; unversioned node/attribute payloads remain opaque.</summary>
    private static bool TryGetVersionedDocument(JsonElement entity, out string? json)
    {
        json = ReadDocumentContent(entity);
        return json is not null && ReadDocumentVersion(json) >= 2;
    }

    private static int ReadDocumentVersion(string json)
    {
        if (json.Length > 2 * 1024 * 1024 || Encoding.UTF8.GetByteCount(json) > 2 * 1024 * 1024) { throw InvalidDocument(); }
        try
        {
            int version = ReadDocumentHeader(json);
            if (version == 3 && (json.Length > DocumentObjectContract.MaximumDocumentBytes || StrictUtf8.GetByteCount(json) > DocumentObjectContract.MaximumDocumentBytes)) { throw InvalidDocument(); }
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = version == 3 ? 128 : 64 });
            if (version == 3) { DocumentObjectContract.Validate(document.RootElement); }
            else
            {
                if (version == 2) { _ = DocumentLayoutContract.ReadLayout(document.RootElement); }
                RejectReservedLegacyNodes(document.RootElement);
            }
            return version;
        }
        catch (EncoderFallbackException) { throw InvalidDocument(); }
        catch (JsonException) { throw InvalidDocument(); }
        catch (System.IO.InvalidDataException) { throw InvalidDocument(); }
    }

    // BCL token traversal classifies only the reserved root header. It is bounded to the legacy 2 MiB limit and creates no DOM or rewritten body.
    private static int ReadDocumentHeader(string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        Utf8JsonReader reader = new(bytes, new JsonReaderOptions { MaxDepth = 128 });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) { throw InvalidDocument(); }
        bool attrsFound = false, versionFound = false, layoutFound = false;
        int version = 1;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) { throw InvalidDocument(); }
            string name = reader.GetString()!;
            if (!reader.Read()) { throw InvalidDocument(); }
            if (string.Equals(name, "attrs", StringComparison.OrdinalIgnoreCase))
            {
                if (attrsFound) { throw InvalidDocument(); }
                attrsFound = true;
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) { throw InvalidDocument(); }
                        string attribute = reader.GetString()!;
                        if (!reader.Read()) { throw InvalidDocument(); }
                        if (string.Equals(attribute, "documentFormatVersion", StringComparison.OrdinalIgnoreCase))
                        {
                            if (versionFound || reader.TokenType != JsonTokenType.Number || !reader.TryGetDouble(out double number) || number is not (2 or 3)) { throw InvalidDocument(); }
                            versionFound = true; version = (int)number;
                        }
                        else if (string.Equals(attribute, "layout", StringComparison.OrdinalIgnoreCase))
                        {
                            if (layoutFound) { throw InvalidDocument(); }
                            layoutFound = true;
                        }
                        reader.Skip();
                    }
                }
                else { reader.Skip(); }
            }
            else { reader.Skip(); }
        }
        if (reader.TokenType != JsonTokenType.EndObject || reader.CurrentDepth != 0 || reader.Read() || (layoutFound && !versionFound)) { throw InvalidDocument(); }
        return version;
    }
    // This is a version-name ban only. Unknown legacy fields, node kinds and non-array payload fields stay opaque, as before.
    private static void RejectReservedLegacyNodes(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object) { return; }
        if (node.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String
            && (type.ValueEquals("equation") || type.ValueEquals("drawing") || type.ValueEquals("textBox"))) { throw InvalidDocument(); }
        if (node.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement child in content.EnumerateArray()) { RejectReservedLegacyNodes(child); }
        }
    }
    private static JsonException InvalidDocument() => new("The operation document is malformed or unsupported. Local work is preserved.");

    private static string? ReadDocumentContent(JsonElement entity)
    {
        JsonElement content = GetUniqueProperty(entity, "contentJson");
        if (content.ValueKind == JsonValueKind.Undefined) { return null; }
        if (content.ValueKind != JsonValueKind.String) { throw new JsonException("The operation contains invalid document content."); }
        string json = content.GetString()!;
        if (Encoding.UTF8.GetByteCount(json) > 2 * 1024 * 1024) { throw new JsonException("The operation document exceeds the storage limit."); }
        return json;
    }

    /// <summary>Rejects alias collisions before case-insensitive DTO deserialization can hide missing data.</summary>
    private static JsonElement GetUniqueProperty(JsonElement entity, string name)
    {
        JsonElement result = default;
        if (entity.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("The server returned an invalid object.");
        }
        foreach (JsonProperty property in entity.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                if (result.ValueKind != JsonValueKind.Undefined)
                {
                    throw new JsonException("The server returned a repeated field.");
                }
                result = property.Value;
            }
        }
        return result;
    }

    /// <summary>Distinguishes a missing legacy property from an explicit empty document or invalid alias.</summary>
    private static bool TryGetStudyData(JsonElement entity, out string? json)
    {
        json = null;
        bool found = false;
        if (entity.ValueKind != JsonValueKind.Object)
        {
            return false;
        }
        foreach (JsonProperty property in entity.EnumerateObject())
        {
            if (!string.Equals(property.Name, "studyDataJson", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (found || property.Value.ValueKind != JsonValueKind.String)
            {
                throw new JsonException("The server returned invalid study metadata.");
            }
            json = property.Value.GetString()!;
            StudyDataCodec.ValidateEnvelope(json);
            found = true;
        }
        return found;
    }

    /// <summary>Reads a bounded JSON response and maps protocol failures to safe UI messages.</summary>
    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken, Action<int>? countBytes = null)
    {
        if (!response.IsSuccessStatusCode)
        {
            string message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "This device token was not accepted.",
                HttpStatusCode.Forbidden => "This device does not have permission for the requested operation.",
                HttpStatusCode.Conflict => "The workspace changed during download. Retry synchronization; local work is preserved.",
                _ => "The data server could not complete the request.",
            };
            throw new HttpRequestException(message, null, response.StatusCode);
        }

        if (response.Content.Headers.ContentLength > MaximumResponseBytes)
        {
            throw new HttpRequestException("The server response exceeds the supported size.");
        }

        await response.Content.LoadIntoBufferAsync(MaximumResponseBytes, cancellationToken).ConfigureAwait(false);
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        countBytes?.Invoke(bytes.Length);
        return JsonSerializer.Deserialize<T>(bytes, JsonOptions) ?? throw new JsonException("The server returned an empty response.");
    }
}

/// <summary>Reports a safe, recoverable capability mismatch without changing local data or the send queue.</summary>
public sealed class StudyDataCompatibilityException : InvalidOperationException
{
    /// <summary>Creates the version mismatch surfaced through localized native UI guidance.</summary>
    public StudyDataCompatibilityException()
        : base("Update the data server before synchronizing study progress or sources. Local work is preserved.")
    {
    }
}


/// <summary>Reports a recoverable server-version mismatch without discarding folders, drafts or pending work.</summary>
public sealed class ItemKindCompatibilityException : InvalidOperationException
{
    /// <summary>Creates localized native guidance to upgrade the data server before sending categorized items.</summary>
    public ItemKindCompatibilityException()
        : base("Update the data server before synchronizing folders or categorized documents. Local work is preserved.")
    {
    }
}

/// <summary>Reports a recoverable server capability mismatch without changing page bodies or pending intents.</summary>
public sealed class DocumentLayoutCompatibilityException : InvalidOperationException
{
    /// <summary>Requires a server upgrade before uploading opt-in custom page geometry.</summary>
    public DocumentLayoutCompatibilityException()
        : base("Update the data server before synchronizing custom page layout. Local work is preserved.")
    {
    }
}

/// <summary>Reports a recoverable server capability mismatch without changing object documents or their pending intents.</summary>
public sealed class DocumentObjectsCompatibilityException : InvalidOperationException
{
    /// <summary>Requires both page-layout and rich-object support before an opt-in version-three upload.</summary>
    public DocumentObjectsCompatibilityException()
        : base("Update the data server before synchronizing rich document objects. Local work is preserved.")
    {
    }
}
