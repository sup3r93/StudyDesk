using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Desktop.Synchronization;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.PersonalSync;

/// <summary>Consumes real strict wire messages through an in-memory HTTP handler without network, native windows or notes.</summary>
public sealed class PersonalDataServerClientTests
{
    /// <summary>Obtains personal capability only from authenticated access rather than public metadata.</summary>
    [Fact]
    public async Task PrivateAccessWorksWithoutAPublicPersonalCapability()
    {
        Fixture fixture = new();
        using PersonalDataServerClient client = fixture.Client(_ => throw new Xunit.Sdk.XunitException("Discovery does not send personal operations."));
        PersonalAccess access = await client.VerifyPersonalAccessAsync();
        Assert.Equal(fixture.Access, access);
        Assert.Equal(2, fixture.Requests);
    }

    /// <summary>Stops unsupported access before any queue or snapshot route is requested.</summary>
    [Fact]
    public async Task MissingPrivateCapabilityCannotReachAnyPersonalDataRoute()
    {
        Fixture fixture = new();
        fixture.Access = fixture.Access with { Capability = "unsupported" };
        using PersonalDataServerClient client = fixture.Client(_ => throw new Xunit.Sdk.XunitException("Compatibility must precede any personal data request."));
        await Assert.ThrowsAsync<PersonalCompatibilityException>(() => client.VerifyPersonalAccessAsync());
        Assert.Equal(2, fixture.Requests);
    }

    /// <summary>Rejects an earlier authority after a fresh attestation changed its generation.</summary>
    [Fact]
    public async Task NewAttestationCannotReuseAnOlderAccessObject()
    {
        Fixture fixture = new();
        using PersonalDataServerClient client = fixture.Client(_ => throw new Xunit.Sdk.XunitException("A stale authority cannot send frozen work."));
        PersonalAccess oldAccess = await client.VerifyPersonalAccessAsync();
        fixture.Access = fixture.Access with { Binding = fixture.Binding with { PersonalGeneration = Guid.NewGuid() } };
        await client.VerifyPersonalAccessAsync();
        PersonalPushRequest pending = new(oldAccess.Binding, oldAccess.AuthenticatedDeviceId, [fixture.Operation()]);
        await Assert.ThrowsAsync<PersonalCompatibilityException>(() => client.PushAsync(oldAccess, pending));
        Assert.Equal(4, fixture.Requests);
    }

    /// <summary>Rejects inconsistent pages before a complete staging proof can be returned.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedCursorOrRepeatedIdentityNeverCompletesAStagedSnapshot(bool repeatIdentity)
    {
        Fixture fixture = new();
        PersonalRecord record = fixture.Record(fixture.Operation());
        PersonalSnapshotEntry entry = new("head:" + record.ItemId.ToString("D"), record, null);
        int pages = 0;
        using PersonalDataServerClient client = fixture.Client(request =>
        {
            Assert.Equal(fixture.Binding.OwnerArchiveId.ToString("D"), Assert.Single(request.Headers.GetValues("X-StudyDesk-Owner-Archive-Id")));
            pages++;
            return Json(pages == 1
                ? new PersonalSnapshotChunk(fixture.Binding, 5, 0, 1, [entry])
                : new PersonalSnapshotChunk(fixture.Binding, repeatIdentity ? 5 : 6, 1, null, [entry]));
        });
        PersonalAccess access = await client.VerifyPersonalAccessAsync();
        int stagedPages = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadSnapshotAsync(access,
            (_, _) => { stagedPages++; return Task.CompletedTask; }));
        Assert.Equal(2, pages);
        Assert.Equal(1, stagedPages);
    }

    /// <summary>Prevents a mixed valid and foreign response from acknowledging any batch.</summary>
    [Fact]
    public async Task OneForeignDigestRejectsTheEntireReceiptSet()
    {
        Fixture fixture = new();
        PersonalOperation a = fixture.Operation();
        PersonalOperation b = fixture.Operation();
        PersonalPushRequest request = new(fixture.Binding, fixture.DeviceId, [a, b]);
        using PersonalDataServerClient client = fixture.Client(_ => Json(new PersonalPushResponse(fixture.Binding, fixture.DeviceId, 2,
        [
            new(fixture.Binding, fixture.DeviceId, a.OperationId, a.OperationDigest, "accepted", "accepted", 1, fixture.Record(a), 1),
            new(fixture.Binding, fixture.DeviceId, b.OperationId, Digest(), "accepted", "accepted", 1, fixture.Record(b), 2),
        ])));
        PersonalAccess access = await client.VerifyPersonalAccessAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.PushAsync(access, request));
    }

    /// <summary>Accepts seed equality without confusing an original local CAS value with server identity.</summary>
    [Fact]
    public async Task EqualStateAlreadyPresentCanRetainADifferentSourceLocalVersion()
    {
        Fixture fixture = new();
        PersonalOperation operation = fixture.Operation() with { Command = "seedRecord", WriteMode = null };
        operation = operation with { OperationDigest = PersonalSyncWire.OperationSha256(fixture.Binding, fixture.DeviceId, operation) };
        PersonalTask task = (PersonalTask)PersonalSnapshotCodec.Decode(operation.Kind, operation.SnapshotJson);
        PersonalRecord record = fixture.Record(operation, 7, PersonalSnapshotCodec.Encode(task with { Version = 99 }));
        using PersonalDataServerClient client = fixture.Client(_ => Json(new PersonalPushResponse(fixture.Binding, fixture.DeviceId, 9,
        [new(fixture.Binding, fixture.DeviceId, operation.OperationId, operation.OperationDigest, "already_present", "ok", 7, record, null)])));
        PersonalAccess access = await client.VerifyPersonalAccessAsync();
        PersonalPushResponse response = await client.PushAsync(access, new(fixture.Binding, fixture.DeviceId, [operation]));
        Assert.Equal("already_present", Assert.Single(response.Receipts).Outcome);
        Assert.Equal(record, response.Receipts[0].Record);
    }

    /// <summary>Requires an authored action receipt rather than substituting head equality.</summary>
    [Fact]
    public async Task HeadEqualityCannotAcknowledgeANewAuthoredWrite()
    {
        Fixture fixture = new();
        PersonalOperation operation = fixture.Operation();
        using PersonalDataServerClient client = fixture.Client(_ => Json(new PersonalPushResponse(fixture.Binding, fixture.DeviceId, 9,
        [new(fixture.Binding, fixture.DeviceId, operation.OperationId, operation.OperationDigest, "already_present", "ok", 7, fixture.Record(operation, 7), null)])));
        PersonalAccess access = await client.VerifyPersonalAccessAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.PushAsync(access, new(fixture.Binding, fixture.DeviceId, [operation])));
    }

    /// <summary>Keeps provenance-only deduplication separate from accepted current-head evidence.</summary>
    [Fact]
    public async Task LegacyReceiptCannotAcknowledgeASeedHeadWithoutHeadProof()
    {
        Fixture fixture = new();
        PersonalOperation operation = fixture.Operation() with { Command = "seedRecord", WriteMode = null };
        operation = operation with { OperationDigest = PersonalSyncWire.OperationSha256(fixture.Binding, fixture.DeviceId, operation) };
        using PersonalDataServerClient client = fixture.Client(_ => Json(new PersonalPushResponse(fixture.Binding, fixture.DeviceId, 9,
        [new(fixture.Binding, fixture.DeviceId, operation.OperationId, operation.OperationDigest, "already_present", "legacy_already_present", null, null, null)])));
        PersonalAccess access = await client.VerifyPersonalAccessAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.PushAsync(access, new(fixture.Binding, fixture.DeviceId, [operation])));
    }

    /// <summary>Rejects duplicate history identities and empty continuation pages before a reader can publish a misleading timeline.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidHistoryPageCannotBePublished(bool emptyContinuation)
    {
        Fixture fixture = new();
        PersonalOperation operation = fixture.Operation();
        PersonalHistoryEntry entry = new("accepted", fixture.DeviceId, operation.OperationId, operation.OperationDigest, operation,
            fixture.Record(operation), null, new(2032, 3, 4, 5, 7, 8, TimeSpan.Zero));
        using PersonalDataServerClient client = fixture.Client(_ => Json(new PersonalHistoryPage(fixture.Binding, 5,
            emptyContinuation ? 4 : null, emptyContinuation ? [] : [entry, entry])));
        PersonalAccess access = await client.VerifyPersonalAccessAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetHistoryAsync(access, operation.ItemId, "accepted"));
    }

    private static string Digest() => Convert.ToHexStringLower(SHA256.HashData(Guid.NewGuid().ToByteArray()));
    private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(PersonalSyncWire.Serialize(value)) };

    private sealed class Fixture
    {
        internal PersonalBinding Binding { get; } = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        internal Guid DeviceId { get; } = Guid.NewGuid();
        internal PersonalAccess Access { get; set; }
        internal int Requests { get; private set; }
        internal Fixture() { Access = new(Binding, DeviceId, "owner-private", PersonalSyncWire.Capability, 0, PersonalSyncWire.Limits); }

        internal PersonalDataServerClient Client(Func<HttpRequestMessage, HttpResponseMessage> data) => new(new Uri("https://center.example/"),
            Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), new Handler(request =>
            {
                Requests++;
                return request.RequestUri!.AbsolutePath switch
                {
                    "/v1/server" => Json(new ServerInfoResponse(Binding.ServerId, Guid.NewGuid(), 1)),
                    "/v1/personal/access" => Json(Access),
                    _ => data(request),
                };
            }));

        internal PersonalOperation Operation()
        {
            PersonalTask task = new(Guid.NewGuid(), 1, 3, false, new(2032, 3, 4, 5, 6, 7, TimeSpan.Zero), "Synthetic Ω 🩺", "Synthetic notes", TaskPriority.Medium, new(2032, 7, 8), PersonalTaskState.Open, null);
            PersonalOperation operation = new(Guid.NewGuid(), Guid.NewGuid(), "writeRecord", PersonalItemKind.Task, task.Id,
                Digest(), new(0, null), PersonalSnapshotCodec.Encode(task), null, "edit", null, null, "");
            return operation with { OperationDigest = PersonalSyncWire.OperationSha256(Binding, DeviceId, operation) };
        }

        internal PersonalRecord Record(PersonalOperation operation, long serverVersion = 1, string? snapshot = null)
        {
            string raw = snapshot ?? operation.SnapshotJson;
            return new(operation.ItemId, operation.Kind, serverVersion, operation.RevisionId, raw,
                PersonalSnapshotCodec.StateSha256(operation.Kind, raw), new(2032, 3, 4, 5, 7, 8, TimeSpan.Zero), DeviceId, operation.ReplicaId);
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response(request));
    }
}
