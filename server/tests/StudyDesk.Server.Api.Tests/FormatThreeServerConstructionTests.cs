using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using StudyDesk.Contracts;
using StudyDesk.Server.Core.Configuration;
using StudyDesk.Server.Core.Security;
using StudyDesk.Server.Personal;
using Xunit;

namespace StudyDesk.Server.Api.Tests;

/// <summary>Invokes mapped endpoint delegates of an unstarted private application, never a listener or network HTTP client.</summary>
public sealed class FormatThreeServerConstructionTests
{
    private static readonly string[] MetadataFields = ["capabilities", "generation", "protocolVersion", "serverId"];

    /// <summary>Construction stays unstarted while real owner authorization and the fixed identity response retain their reviewed bounds.</summary>
    [Fact]
    public async Task ConstructedAppHasRealBoundedInfoAndAccessWithoutStarting()
    {
        string temporaryParent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string expectedContentRoot = Environment.GetEnvironmentVariable("DOTNET_CONTENTROOT")
            ?? throw new InvalidOperationException("The test runner must supply an isolated content root.");
        Assert.True(Path.IsPathFullyQualified(expectedContentRoot));
        expectedContentRoot = Path.GetFullPath(expectedContentRoot);
        Assert.StartsWith(temporaryParent, expectedContentRoot, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFileSystemEntries(expectedContentRoot));
        string testRoot = Path.Combine(temporaryParent, "StudyDesk.Unstarted.Server", Guid.NewGuid().ToString("D"));
        Assert.StartsWith(temporaryParent, Path.GetFullPath(testRoot), StringComparison.OrdinalIgnoreCase);
        ServerSettings settings = new(testRoot, "http://127.0.0.1:0", true, "http://127.0.0.1:0");
        await using var application = await ServerApplication.BuildAsync(settings, new PersonalSyncServerOptions(false));
        IHostApplicationLifetime lifetime = application.Services.GetRequiredService<IHostApplicationLifetime>();
        Assert.False(lifetime.ApplicationStarted.IsCancellationRequested);
        Assert.Equal("Production", application.Environment.EnvironmentName);
        Assert.Equal(expectedContentRoot, Path.GetFullPath(application.Environment.ContentRootPath), StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<RouteEndpoint> routes = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToArray();
        RouteEndpoint info = Assert.Single(routes, route => route.RoutePattern.RawText == "/v1/server");
        RouteEndpoint access = Assert.Single(routes, route => route.RoutePattern.RawText == "/v1/access");
        var anonymous = await InvokeAsync(access, null);
        Assert.Equal(401, anonymous.Status);
        SqliteDeviceStore devices = application.Services.GetRequiredService<SqliteDeviceStore>();
        CreatedDevice owner = await devices.CreateAsync("Synthetic owner", DeviceRole.Owner);
        var publicResult = await InvokeAsync(info, null);
        var ownerResult = await InvokeAsync(access, owner.Token);
        Assert.Equal(200, publicResult.Status); Assert.Equal(200, ownerResult.Status);
        Assert.InRange(publicResult.Bytes.Length, 1, 256); Assert.InRange(ownerResult.Bytes.Length, 1, 256);
        Assert.Equal(publicResult.Bytes, ownerResult.Bytes);
        using JsonDocument identity = JsonDocument.Parse(ownerResult.Bytes);
        Assert.Equal(MetadataFields, identity.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray());
        ServerInfoResponse actual = identity.RootElement.Deserialize<ServerInfoResponse>(JsonSerializerOptions.Web)!;
        Assert.Contains(DocumentLayoutContract.Capability, actual.Capabilities);
        Assert.Contains(DocumentObjectContract.Capability, actual.Capabilities);
        Assert.True(await devices.RevokeAsync(owner.Device.Id));
        Assert.Equal(401, (await InvokeAsync(access, owner.Token)).Status);
        Assert.False(lifetime.ApplicationStarted.IsCancellationRequested);
        async Task<(int Status, byte[] Bytes)> InvokeAsync(RouteEndpoint endpoint, string? token)
        {
            await using AsyncServiceScope scope = application.Services.CreateAsyncScope();
            DefaultHttpContext context = new() { RequestServices = scope.ServiceProvider };
            context.Request.Scheme = "https";
            if (token is not null) { context.Request.Headers.Authorization = "Bearer " + token; }
            using MemoryStream output = new(); context.Response.Body = output;
            await endpoint.RequestDelegate!(context);
            return (context.Response.StatusCode, output.ToArray());
        }
    }
}
