using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace StudyDesk.Desktop.Synchronization;

internal enum PersonalTransportFailure { Unavailable, NotFound, Unauthorized, Forbidden, Conflict, LimitExceeded, InvalidResponse }

/// <summary>Contains only a safe reason code; server bodies, credentials and personal content never become error messages.</summary>
internal sealed class PersonalTransportException(PersonalTransportFailure reason) : IOException("The personal synchronization request could not complete.")
{
    internal PersonalTransportFailure Reason { get; } = reason;
}

/// <summary>Restricts native personal HTTP to the verified origin and bounded JSON, independently of note synchronization.</summary>
internal sealed class PersonalHttpTransport : IDisposable
{
    internal const int MaximumMessageBytes = 8 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly HttpClient client;
    private readonly Uri origin;
    private readonly string token;

    internal PersonalHttpTransport(Uri origin, string token, bool allowInsecureLoopback = false)
        : this(origin, token, CreateHandler(), allowInsecureLoopback) { }

    /// <summary>The injected handler is a headless test seam; production always uses the restrictive native handler.</summary>
    internal PersonalHttpTransport(Uri origin, string token, HttpMessageHandler handler, bool allowInsecureLoopback = false)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(handler);
        this.origin = ServerEndpointPolicy.Validate(origin.AbsoluteUri, allowInsecureLoopback);
        DeviceTokenFormat.Validate(token);
        this.token = token;
        client = new HttpClient(handler) { BaseAddress = this.origin, Timeout = TimeSpan.FromSeconds(30) };
    }

    internal static HttpClientHandler CreateHandler() => new() { AllowAutoRedirect = false, UseCookies = false, UseProxy = false };

    /// <summary>Uses per-request credentials and never follows redirects or attaches them to public capability discovery.</summary>
    internal async Task<byte[]> SendAsync(HttpMethod method, string path, ReadOnlyMemory<byte>? body,
        IReadOnlyDictionary<string, string>? bindingHeaders, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(method);
        bool isPublic = path == "v1/server";
        if ((method != HttpMethod.Get && method != HttpMethod.Post) || string.IsNullOrEmpty(path)
            || (!isPublic && !path.StartsWith("v1/personal/", StringComparison.Ordinal))
            || !Uri.TryCreate(path, UriKind.Relative, out _)) { throw new ArgumentException("The personal endpoint is invalid.", nameof(path)); }
        Uri destination = new(origin, path);
        if (destination.GetLeftPart(UriPartial.Authority) != origin.GetLeftPart(UriPartial.Authority)
            || (!isPublic && !destination.AbsolutePath.StartsWith("/v1/personal/", StringComparison.Ordinal)))
        { throw new ArgumentException("The personal endpoint cannot leave its verified origin or route.", nameof(path)); }
        if (body is { Length: > MaximumMessageBytes }) { throw new PersonalTransportException(PersonalTransportFailure.LimitExceeded); }
        if ((method == HttpMethod.Get && body.HasValue) || (isPublic && (method != HttpMethod.Get || bindingHeaders is not null)))
        { throw new ArgumentException("The personal request shape is invalid.", nameof(body)); }

        using HttpRequestMessage request = new(method, destination);
        if (!isPublic) { request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token); }
        if (bindingHeaders is not null)
        {
            foreach ((string name, string value) in bindingHeaders)
            {
                if (name is not ("X-StudyDesk-Server-Id" or "X-StudyDesk-Owner-Archive-Id" or "X-StudyDesk-Personal-Generation"))
                { throw new ArgumentException("The personal binding header is invalid.", nameof(bindingHeaders)); }
                request.Headers.Add(name, value);
            }
        }
        if (body.HasValue)
        {
            request.Content = new ByteArrayContent(body.Value.ToArray());
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        }
        using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new PersonalTransportException(response.StatusCode switch
            {
                HttpStatusCode.NotFound => PersonalTransportFailure.NotFound,
                HttpStatusCode.Unauthorized => PersonalTransportFailure.Unauthorized,
                HttpStatusCode.Forbidden => PersonalTransportFailure.Forbidden,
                HttpStatusCode.Conflict => PersonalTransportFailure.Conflict,
                HttpStatusCode.RequestEntityTooLarge => PersonalTransportFailure.LimitExceeded,
                _ => PersonalTransportFailure.Unavailable,
            });
        }
        if (response.Content.Headers.ContentLength > MaximumMessageBytes)
        { throw new PersonalTransportException(PersonalTransportFailure.LimitExceeded); }
        await using Stream source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        byte[] result = await ReadBoundedAsync(source, cancellationToken).ConfigureAwait(false);
        try { _ = StrictUtf8.GetCharCount(result); }
        catch (DecoderFallbackException) { throw new PersonalTransportException(PersonalTransportFailure.InvalidResponse); }
        return result;
    }

    /// <summary>Enforces actual bytes even without Content-Length and caps the backing capacity before every growth.</summary>
    private static async Task<byte[]> ReadBoundedAsync(Stream source, CancellationToken cancellationToken)
    {
        using MemoryStream output = new();
        byte[] chunk = new byte[16 * 1024];
        while (true)
        {
            int count = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (count == 0) { return output.ToArray(); }
            if (count > MaximumMessageBytes - output.Length)
            { throw new PersonalTransportException(PersonalTransportFailure.LimitExceeded); }
            int needed = checked((int)output.Length + count);
            if (needed > output.Capacity)
            {
                output.Capacity = Math.Min(MaximumMessageBytes, Math.Max(needed, Math.Max(4096, output.Capacity * 2)));
            }
            output.Write(chunk.AsSpan(0, count));
        }
    }

    public void Dispose() => client.Dispose();
}
