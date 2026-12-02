using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Synchronization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Verifies metadata downgrade and acknowledgement defenses using the real native HTTP client.</summary>
public sealed partial class NativeTransportTests
{
    /// <summary>A legacy server cannot erase clean metadata even when there is no outgoing operation.</summary>
    [Fact]
    public async Task ExistingStudyDataRequiresServerCapabilityBeforeSnapshot()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        string info = JsonSerializer.Serialize(new ServerInfoResponse(Guid.NewGuid(), Guid.NewGuid(), 1));
        Task<string> request = ReceiveOneAsync(listener, "200 OK", info, null, timeout.Token);
        using DataServerClient client = new(Address(listener), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), true);
        await Assert.ThrowsAsync<StudyDataCompatibilityException>(() => client.EnsureStudyDataCompatibilityAsync(true, timeout.Token));
        Assert.StartsWith("GET /v1/server ", await request, StringComparison.Ordinal);
        Assert.False(listener.Pending());
    }

    /// <summary>An accepted or duplicate receipt must retain the exact supported submitted metadata.</summary>
    [Theory]
    [InlineData("accepted", false, false)]
    [InlineData("duplicate", false, false)]
    [InlineData("accepted", true, false)]
    [InlineData("duplicate", true, false)]
    [InlineData("accepted", false, true)]
    [InlineData("duplicate", false, true)]
    [InlineData("accepted", true, true)]
    [InlineData("duplicate", true, true)]
    public async Task PositiveMetadataReceiptsMustProveRetention(string status, bool retain, bool future)
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        Guid generation = Guid.NewGuid();
        ServerInfoResponse info = new(Guid.NewGuid(), generation, 1) { Capabilities = [StudyDataCodec.Capability] };
        string metadata = future ? "{\"formatVersion\":2,\"future\":true}" : StudyDataCodec.Serialize(new() { Progress = new() { Status = "in_progress", Percent = 40 } });
        PageDto page = new(Guid.NewGuid(), Guid.NewGuid(), null, "Synthetic note", "{\"type\":\"doc\",\"content\":[]}", 1, false, DateTimeOffset.UtcNow) { StudyDataJson = metadata };
        Guid operationId = Guid.NewGuid();
        SyncOperationDto operation = new(operationId, "upsertPage", page.Id, 0, JsonSerializer.SerializeToElement(page));
        PageDto echoed = page with { StudyDataJson = retain ? metadata : "{}" };
        SyncPushResponse response = new(generation, 1, [new(operationId, status, 1, null, JsonSerializer.SerializeToElement(echoed))]);
        Task<string[]> requests = ServeStudyResponsesAsync(listener, [JsonSerializer.Serialize(info), JsonSerializer.Serialize(response)], timeout.Token);
        using DataServerClient client = new(Address(listener), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), true);
        if (retain)
        {
            Assert.Equal(status, (await client.PushAsync(new(generation, [operation]), timeout.Token)).Receipts[0].Status);
        }
        else
        {
            Exception error = await Record.ExceptionAsync(() => client.PushAsync(new(generation, [operation]), timeout.Token));
            Assert.True(error is HttpRequestException or JsonException);
        }
        string[] captured = await requests;
        Assert.StartsWith("GET /v1/server ", captured[0], StringComparison.Ordinal);
        Assert.StartsWith("POST /v1/sync/push ", captured[1], StringComparison.Ordinal);
    }

    /// <summary>A server advertising metadata cannot omit its property in a later snapshot.</summary>
    [Fact]
    public async Task CapableServerMustIncludeSnapshotMetadata()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        Guid serverId = Guid.NewGuid();
        Guid generation = Guid.NewGuid();
        ServerInfoResponse info = new(serverId, generation, 1) { Capabilities = [StudyDataCodec.Capability] };
        string snapshot = JsonSerializer.Serialize(new { serverId, generation, cursor = 0, nextOffset = (long?)null, spaces = Array.Empty<object>(), pages = new[] { new { id = Guid.NewGuid(), spaceId = Guid.NewGuid(), title = "Synthetic", contentJson = "{}", version = 1, isTrashed = false, updatedAt = DateTimeOffset.UtcNow } } });
        Task<string[]> requests = ServeStudyResponsesAsync(listener, [JsonSerializer.Serialize(info), snapshot], timeout.Token);
        using DataServerClient client = new(Address(listener), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), true);
        await client.GetInfoAsync(timeout.Token);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetSnapshotAsync(timeout.Token));
        Assert.Equal(2, (await requests).Length);
    }

    /// <summary>Direct public pushes negotiate capabilities before accepting explicit clears, without a preliminary identity call.</summary>
    [Theory]
    [InlineData("accepted", true)]
    [InlineData("duplicate", true)]
    [InlineData("accepted", false)]
    [InlineData("duplicate", false)]
    public async Task MetadataClearRequiresMatchingReceipt(string status, bool retain)
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        Guid generation = Guid.NewGuid();
        ServerInfoResponse info = new(Guid.NewGuid(), generation, 1) { Capabilities = [StudyDataCodec.Capability] };
        PageDto cleared = new(Guid.NewGuid(), Guid.NewGuid(), null, "Synthetic note", "{}", 1, false, DateTimeOffset.UtcNow);
        PageDto echoed = cleared with { StudyDataJson = retain ? "{}" : StudyDataCodec.Serialize(new() { Progress = new() { Status = "in_progress", Percent = 70 } }) };
        Guid operationId = Guid.NewGuid();
        SyncOperationDto operation = new(operationId, "upsertPage", cleared.Id, 1, JsonSerializer.SerializeToElement(cleared));
        SyncPushResponse response = new(generation, 2, [new(operationId, status, 2, null, JsonSerializer.SerializeToElement(echoed))]);
        Task<string[]> requests = ServeStudyResponsesAsync(listener, [JsonSerializer.Serialize(info), JsonSerializer.Serialize(response)], timeout.Token);
        using DataServerClient client = new(Address(listener), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), true);
        if (retain)
        {
            Assert.Equal(status, (await client.PushAsync(new(generation, [operation]), timeout.Token)).Receipts[0].Status);
        }
        else
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => client.PushAsync(new(generation, [operation]), timeout.Token));
        }
        Assert.Equal(2, (await requests).Length);
    }

    /// <summary>Empty new-client pages remain compatible with a legacy server that has no metadata extension.</summary>
    [Fact]
    public async Task LegacyEmptyMetadataDoesNotRequireReceiptExtension()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        Guid generation = Guid.NewGuid();
        ServerInfoResponse info = new(Guid.NewGuid(), generation, 1);
        PageDto page = new(Guid.NewGuid(), Guid.NewGuid(), null, "Synthetic note", "{}", 1, false, DateTimeOffset.UtcNow);
        Guid operationId = Guid.NewGuid();
        SyncOperationDto operation = new(operationId, "upsertPage", page.Id, 0, JsonSerializer.SerializeToElement(page));
        JsonElement legacy = JsonSerializer.SerializeToElement(new { page.Id, page.SpaceId, page.ParentId, page.Title, page.ContentJson, page.Version, page.IsTrashed, page.UpdatedAt });
        SyncPushResponse response = new(generation, 1, [new(operationId, "accepted", 1, null, legacy)]);
        Task<string[]> requests = ServeStudyResponsesAsync(listener, [JsonSerializer.Serialize(info), JsonSerializer.Serialize(response)], timeout.Token);
        using DataServerClient client = new(Address(listener), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), true);
        Assert.Equal("accepted", (await client.PushAsync(new(generation, [operation]), timeout.Token)).Receipts[0].Status);
        Assert.Equal(2, (await requests).Length);
    }

    private static async Task<string[]> ServeStudyResponsesAsync(TcpListener listener, string[] bodies, CancellationToken cancellationToken)
    {
        List<string> requests = [];
        foreach (string body in bodies)
        {
            requests.Add(await ReceiveOneAsync(listener, "200 OK", body, null, cancellationToken));
        }
        return requests.ToArray();
    }
}
