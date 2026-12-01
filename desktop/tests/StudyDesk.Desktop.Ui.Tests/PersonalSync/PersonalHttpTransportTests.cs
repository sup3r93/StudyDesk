using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using StudyDesk.Desktop.Synchronization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.PersonalSync;

/// <summary>Exercises bounded real HTTP messages and streams through an injected handler without making network requests.</summary>
public sealed class PersonalHttpTransportTests
{
    /// <summary>Prevents credential-bearing personal requests from using implicit redirect, cookie or proxy behavior.</summary>
    [Fact]
    public void NativeHandlerDisablesRedirectsCookiesAndProxy()
    {
        using HttpClientHandler handler = PersonalHttpTransport.CreateHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.False(handler.UseProxy);
    }

    /// <summary>Keeps the credential off public discovery while authenticating the separate owner-private route.</summary>
    [Fact]
    public async Task PublicDiscoveryHasNoBearerWhilePersonalAccessHasTheNativeCredential()
    {
        List<(string Path, string? Scheme, string? Value)> requests = [];
        string token = Token();
        using PersonalHttpTransport transport = new(new Uri("https://center.example/"), token, new ProbeHandler(request =>
        {
            requests.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Scheme, request.Headers.Authorization?.Parameter));
            return JsonResponse("{}");
        }));
        await transport.SendAsync(HttpMethod.Get, "v1/server", null, null, CancellationToken.None);
        await transport.SendAsync(HttpMethod.Get, "v1/personal/access", null, null, CancellationToken.None);
        Assert.Equal(("/v1/server", null, null), requests[0]);
        Assert.Equal(("/v1/personal/access", "Bearer", token), requests[1]);
    }

    /// <summary>Rejects external and escaping endpoints before any request reaches a handler.</summary>
    [Theory]
    [InlineData("https://other.example/v1/personal/access")]
    [InlineData("//other.example/v1/personal/access")]
    [InlineData("v1/personal/../../v1/access")]
    [InlineData("v1/access")]
    public async Task ForeignOrEscapingRoutesFailBeforeTheHandler(string path)
    {
        using PersonalHttpTransport transport = new(new Uri("https://center.example/"), Token(), new ProbeHandler(_ => throw new Xunit.Sdk.XunitException("An invalid route cannot send a request.")));
        await Assert.ThrowsAsync<ArgumentException>(() => transport.SendAsync(HttpMethod.Get, path, null, null, CancellationToken.None));
    }

    /// <summary>Rejects an oversized declared response without materializing its content.</summary>
    [Fact]
    public async Task AdvertisedOversizeFailsBeforeAnyBodyRead()
    {
        using PersonalHttpTransport transport = new(new Uri("https://center.example/"), Token(), new ProbeHandler(_ =>
        {
            StreamContent content = new(new NeverReadStream());
            content.Headers.ContentLength = PersonalHttpTransport.MaximumMessageBytes + 1L;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));
        PersonalTransportException failure = await Assert.ThrowsAsync<PersonalTransportException>(() => transport.SendAsync(HttpMethod.Get, "v1/personal/access", null, null, CancellationToken.None));
        Assert.Equal(PersonalTransportFailure.LimitExceeded, failure.Reason);
    }

    /// <summary>Enforces actual streamed bytes when the server supplies no length.</summary>
    [Fact]
    public async Task UnknownLengthResponseCannotExceedEightMiB()
    {
        using PersonalHttpTransport transport = new(new Uri("https://center.example/"), Token(), new ProbeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new RepeatingStream(PersonalHttpTransport.MaximumMessageBytes + 1L)),
        }));
        PersonalTransportException failure = await Assert.ThrowsAsync<PersonalTransportException>(() => transport.SendAsync(HttpMethod.Get, "v1/personal/access", null, null, CancellationToken.None));
        Assert.Equal(PersonalTransportFailure.LimitExceeded, failure.Reason);
    }

    /// <summary>Accepts the exact supported byte boundary without truncating the response.</summary>
    [Fact]
    public async Task ExactlyEightMiBOfUtf8RemainsAccepted()
    {
        using PersonalHttpTransport transport = new(new Uri("https://center.example/"), Token(), new ProbeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new RepeatingStream(PersonalHttpTransport.MaximumMessageBytes)),
        }));
        byte[] bytes = await transport.SendAsync(HttpMethod.Get, "v1/personal/access", null, null, CancellationToken.None);
        Assert.Equal(PersonalHttpTransport.MaximumMessageBytes, bytes.Length);
        Assert.Equal((byte)'x', bytes[0]);
        Assert.Equal((byte)'x', bytes[^1]);
    }

    /// <summary>Rejects invalid source bytes instead of inventing replacement characters.</summary>
    [Fact]
    public async Task InvalidUtf8IsRejectedInsteadOfReplaced()
    {
        using PersonalHttpTransport transport = new(new Uri("https://center.example/"), Token(), new ProbeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([0xFF, 0xFE]),
        }));
        PersonalTransportException failure = await Assert.ThrowsAsync<PersonalTransportException>(() => transport.SendAsync(HttpMethod.Get, "v1/personal/access", null, null, CancellationToken.None));
        Assert.Equal(PersonalTransportFailure.InvalidResponse, failure.Reason);
    }

    /// <summary>Maps authorization refusal without reading a potentially sensitive server body.</summary>
    [Fact]
    public async Task ForbiddenResponseNeverReadsOrExposesItsBody()
    {
        using PersonalHttpTransport transport = new(new Uri("https://center.example/"), Token(), new ProbeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StreamContent(new NeverReadStream()),
        }));
        PersonalTransportException failure = await Assert.ThrowsAsync<PersonalTransportException>(() => transport.SendAsync(HttpMethod.Get, "v1/personal/access", null, null, CancellationToken.None));
        Assert.Equal(PersonalTransportFailure.Forbidden, failure.Reason);
        Assert.Null(failure.InnerException);
    }

    /// <summary>Stops an oversized outgoing body before transport begins.</summary>
    [Fact]
    public async Task OversizedRequestCannotReachTheHandler()
    {
        using PersonalHttpTransport transport = new(new Uri("https://center.example/"), Token(), new ProbeHandler(_ => throw new Xunit.Sdk.XunitException("An oversized body cannot be sent.")));
        PersonalTransportException failure = await Assert.ThrowsAsync<PersonalTransportException>(() => transport.SendAsync(HttpMethod.Post, "v1/personal/sync/push", new byte[PersonalHttpTransport.MaximumMessageBytes + 1], null, CancellationToken.None));
        Assert.Equal(PersonalTransportFailure.LimitExceeded, failure.Reason);
    }

    private static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class ProbeHandler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response(request));
    }

    private class NeverReadStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new Xunit.Sdk.XunitException("The response body must remain unread.");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw new Xunit.Sdk.XunitException("The response body must remain unread.");
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class RepeatingStream(long length) : NeverReadStream
    {
        private long remaining = length;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = (int)Math.Min(buffer.Length, remaining);
            buffer.Span[..count].Fill((byte)'x');
            remaining -= count;
            return ValueTask.FromResult(count);
        }
    }
}
