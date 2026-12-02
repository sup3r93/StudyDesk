using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Synchronization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks item-category downgrade and acknowledgment protection using the actual native HTTP client.</summary>
public sealed partial class NativeTransportTests
{
    /// <summary>A legacy server is rejected before any folder operation reaches its protected push endpoint.</summary>
    [Fact]
    public async Task FolderPushStopsBeforePostingToALegacyServer()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        Task<string> request = ReceiveOneAsync(listener, "200 OK",
            JsonSerializer.Serialize(new ServerInfoResponse(Guid.NewGuid(), Guid.NewGuid(), 1)), null, timeout.Token);
        PageDto folder = new(Guid.NewGuid(), Guid.NewGuid(), null, "Folder", PageItemKinds.EmptyFolderContentJson, 1, false, DateTimeOffset.UtcNow) { ItemKind = PageItemKinds.Folder };
        SyncOperationDto operation = new(Guid.NewGuid(), "upsertPage", folder.Id, 0, JsonSerializer.SerializeToElement(folder, JsonSerializerOptions.Web));
        using DataServerClient client = new(Address(listener), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), true);
        await Assert.ThrowsAsync<ItemKindCompatibilityException>(() => client.PushAsync(new(Guid.NewGuid(), [operation]), timeout.Token));
        Assert.StartsWith("GET /v1/server ", await request, StringComparison.Ordinal);
        Assert.False(listener.Pending());
    }

    /// <summary>Both accepted and duplicate receipts must retain the explicit submitted category.</summary>
    [Theory]
    [InlineData("accepted", "retain")]
    [InlineData("duplicate", "retain")]
    [InlineData("accepted", "omit")]
    [InlineData("duplicate", "omit")]
    [InlineData("accepted", "change")]
    [InlineData("duplicate", "change")]
    public async Task CategorizedReceiptsCannotHideOrChangeTheItemKind(string status, string mode)
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        Guid generation = Guid.NewGuid();
        ServerInfoResponse info = new(Guid.NewGuid(), generation, 1) { Capabilities = [StudyDataCodec.Capability, PageItemKinds.Capability] };
        PageDto page = new(Guid.NewGuid(), Guid.NewGuid(), null, "Folder", PageItemKinds.EmptyFolderContentJson, 1, false, DateTimeOffset.UtcNow) { ItemKind = PageItemKinds.Folder };
        SyncOperationDto operation = new(Guid.NewGuid(), "upsertPage", page.Id, 0, JsonSerializer.SerializeToElement(page, JsonSerializerOptions.Web));
        JsonObject retained = JsonSerializer.SerializeToNode(page, JsonSerializerOptions.Web)!.AsObject();
        if (mode == "omit") { retained.Remove("itemKind"); }
        if (mode == "change") { retained["itemKind"] = PageItemKinds.Note; }
        SyncPushResponse response = new(generation, 1, [new(operation.OperationId, status, 1, null, JsonSerializer.SerializeToElement(retained))]);
        Task<string[]> requests = ServeStudyResponsesAsync(listener, [JsonSerializer.Serialize(info), JsonSerializer.Serialize(response)], timeout.Token);
        using DataServerClient client = new(Address(listener), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), true);
        if (mode == "retain")
        { Assert.Equal(status, (await client.PushAsync(new(generation, [operation]), timeout.Token)).Receipts[0].Status); }
        else
        {
            Exception error = await Record.ExceptionAsync(() => client.PushAsync(new(generation, [operation]), timeout.Token));
            Assert.True(error is HttpRequestException or JsonException);
        }
        Assert.Equal(2, (await requests).Length);
    }

    /// <summary>A capable snapshot cannot omit its raw category field and let the DTO fabricate a default note.</summary>
    [Fact]
    public async Task CapableSnapshotMustIncludeTheRawCategory()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        Guid server = Guid.NewGuid(), generation = Guid.NewGuid();
        ServerInfoResponse info = new(server, generation, 1) { Capabilities = [PageItemKinds.Capability] };
        string body = JsonSerializer.Serialize(new
        {
            serverId = server,
            generation,
            cursor = 0,
            nextOffset = (long?)null,
            spaces = Array.Empty<object>(),
            pages = new[] { new { id = Guid.NewGuid(), spaceId = Guid.NewGuid(), title = "Synthetic", contentJson = "{}", version = 1, isTrashed = false, updatedAt = DateTimeOffset.UtcNow } }
        });
        Task<string[]> requests = ServeStudyResponsesAsync(listener, [JsonSerializer.Serialize(info), body], timeout.Token);
        using DataServerClient client = new(Address(listener), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), true);
        await client.GetInfoAsync(timeout.Token);
        await Assert.ThrowsAsync<JsonException>(() => client.GetSnapshotAsync(timeout.Token));
        Assert.Equal(2, (await requests).Length);
    }

    /// <summary>Even an empty send queue requires a capability gate when the existing archive contains folders.</summary>
    [Fact]
    public async Task CleanStructuredArchiveStillRequiresServerCapability()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        Task<string> request = ReceiveOneAsync(listener, "200 OK",
            JsonSerializer.Serialize(new ServerInfoResponse(Guid.NewGuid(), Guid.NewGuid(), 1)), null, timeout.Token);
        using DataServerClient client = new(Address(listener), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), true);
        await Assert.ThrowsAsync<ItemKindCompatibilityException>(() => client.EnsureItemKindCompatibilityAsync(true, timeout.Token));
        Assert.StartsWith("GET /v1/server ", await request, StringComparison.Ordinal);
        Assert.False(listener.Pending());
    }
}
