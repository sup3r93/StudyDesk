using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Personal.Core;
using StudyDesk.Server.Core.Configuration;
using StudyDesk.Server.Core.Runtime;
using StudyDesk.Server.Core.Security;
using StudyDesk.Server.Personal;
using Xunit;

namespace StudyDesk.Server.Api.Tests.Personal;

/// <summary>Exercises only synthetic owner-private records through real loopback HTTP and durable SQLite transactions.</summary>
public sealed class PersonalServerTests
{
    private static readonly DateTimeOffset OriginalTime = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    /// <summary>Two independently provisioned credentials share an archive, and lost replies replay the exact original receipt.</summary>
    [Fact]
    public async Task TwoOwnersShareHeadsAndOriginalReceiptsWithoutLeakingIntoNotes()
    {
        await using Fixture fixture = await Fixture.StartAsync();
        CreatedDevice a = await fixture.OwnerAsync("Desktop");
        CreatedDevice b = await fixture.OwnerAsync("Laptop");
        PersonalAccess accessA = await fixture.AccessAsync(a);
        PersonalAccess accessB = await fixture.AccessAsync(b);
        Assert.Equal(accessA.Binding, accessB.Binding);
        Assert.NotEqual(accessA.AuthenticatedDeviceId, accessB.AuthenticatedDeviceId);
        Guid item = Guid.NewGuid();
        PersonalOperation seed = Sign(accessA.Binding, a.Device.Id, Task(item, 5), "seedRecord", new(0, null));
        PersonalPushRequest batch = new(accessA.Binding, a.Device.Id, [seed]);
        PersonalPushResponse first = await fixture.PushAsync(a, batch);
        PersonalReceipt receipt = Assert.Single(first.Receipts);
        Assert.Equal("accepted", receipt.Outcome);
        Assert.Equal(1, receipt.ResultServerVersion);
        Assert.Equal(seed.SnapshotJson, receipt.Record!.SnapshotJson);
        PersonalPushResponse retry = await fixture.PushAsync(a, batch);
        Assert.Equal(PersonalSyncWire.Serialize(receipt), PersonalSyncWire.Serialize(Assert.Single(retry.Receipts)));
        PersonalReceipt read = await fixture.GetAsync<PersonalReceipt>(b, accessB.Binding,
            $"/v1/personal/receipts/{a.Device.Id:D}/{seed.OperationId:D}");
        Assert.Equal(receipt, read);
        PersonalSnapshotChunk chunk = await fixture.GetAsync<PersonalSnapshotChunk>(b, accessB.Binding, "/v1/personal/snapshot/chunks?offset=0");
        Assert.Contains(chunk.Entries, entry => entry.Record?.ItemId == item);
        foreach (PersonalSnapshotEntry entry in chunk.Entries) { PersonalSyncValidation.ValidateEntry(accessB.Binding, entry); }
        fixture.Use(b);
        using HttpResponseMessage notes = await fixture.Client.GetAsync("/v1/snapshot/chunks?offset=0");
        Assert.DoesNotContain(item.ToString("D"), await notes.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>Every offline completion/reopening is accepted with its exact predecessor and preserved event time.</summary>
    [Fact]
    public async Task CreateAfterBindingAndOfflineTransitionsRemainThreeImmutableIntents()
    {
        await using Fixture fixture = await Fixture.StartAsync();
        CreatedDevice device = await fixture.OwnerAsync("Task editor");
        PersonalAccess access = await fixture.AccessAsync(device);
        Guid id = Guid.NewGuid();
        PersonalTask open = Task(id, 1);
        PersonalTask completed = open with { Version = 2, State = PersonalTaskState.Completed, UpdatedAtUtc = OriginalTime.AddMinutes(1), CompletedAtUtc = OriginalTime.AddMinutes(1) };
        PersonalTask reopened = open with { Version = 3, UpdatedAtUtc = OriginalTime.AddMinutes(2) };
        PersonalOperation create = Sign(access.Binding, device.Device.Id, open, "writeRecord", new(0, null));
        PersonalOperation complete = Sign(access.Binding, device.Device.Id, completed, "writeRecord", new(null, create.OperationId),
            new(HashId(), TaskTransitionKind.Completed, completed.CompletedAtUtc!.Value));
        PersonalOperation reopen = Sign(access.Binding, device.Device.Id, reopened, "writeRecord", new(null, complete.OperationId),
            new(HashId(), TaskTransitionKind.Reopened, reopened.UpdatedAtUtc));
        PersonalPushResponse response = await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [create, complete, reopen]));
        Assert.Equal(new long?[] { 1, 2, 3 }, response.Receipts.Select(receipt => receipt.ResultServerVersion));
        Assert.All(response.Receipts, receipt => Assert.Equal("accepted", receipt.Outcome));
        PersonalHistoryPage history = await fixture.GetAsync<PersonalHistoryPage>(device, access.Binding,
            $"/v1/personal/items/{id:D}/history?category=accepted");
        Assert.Equal(3, history.Entries.Count);
        Assert.Equal(new[] { reopen.Transition, complete.Transition }, history.Entries.Where(entry => entry.Operation.Transition is not null).Select(entry => entry.Operation.Transition));
        Assert.Equal(reopen.SnapshotJson, history.Entries[0].AcceptedRecord!.SnapshotJson);
        Assert.Equal(OriginalTime.AddMinutes(1), history.Entries[1].Operation.Transition!.OccurredAtUtc);
    }

    /// <summary>Conflict recovery is retained, exact shown revision CAS is mandatory, and resolution creates no business event.</summary>
    [Fact]
    public async Task ResolutionRequiresExactShownRevisionAndNeverPromotesRejectedTransition()
    {
        await using Fixture fixture = await Fixture.StartAsync();
        CreatedDevice a = await fixture.OwnerAsync("A"); CreatedDevice b = await fixture.OwnerAsync("B");
        PersonalAccess access = await fixture.AccessAsync(a);
        Guid id = Guid.NewGuid();
        PersonalTask initial = Task(id, 1);
        PersonalOperation seed = Sign(access.Binding, a.Device.Id, initial, "seedRecord", new(0, null));
        _ = await fixture.PushAsync(a, new(access.Binding, a.Device.Id, [seed]));
        PersonalTask remote = initial with { Version = 2, Title = "Remote retained", UpdatedAtUtc = OriginalTime.AddHours(1) };
        PersonalOperation remoteEdit = Sign(access.Binding, b.Device.Id, remote, "writeRecord", new(1, null));
        PersonalReceipt remoteReceipt = Assert.Single((await fixture.PushAsync(b, new(access.Binding, b.Device.Id, [remoteEdit]))).Receipts);
        PersonalTask local = initial with { Version = 2, State = PersonalTaskState.Completed, CompletedAtUtc = OriginalTime.AddMinutes(1), UpdatedAtUtc = OriginalTime.AddMinutes(1) };
        PersonalOperation rejected = Sign(access.Binding, a.Device.Id, local, "writeRecord", new(1, null),
            new(HashId(), TaskTransitionKind.Completed, local.CompletedAtUtc!.Value));
        Assert.Equal("conflict", Assert.Single((await fixture.PushAsync(a, new(access.Binding, a.Device.Id, [rejected]))).Receipts).Outcome);
        PersonalResolution decision = new(Guid.NewGuid(), HashId(), a.Device.Id, rejected.OperationId, rejected.RevisionId,
            PersonalSyncWire.SnapshotSha256(rejected.SnapshotJson), "local");
        PersonalOperation stale = Sign(access.Binding, a.Device.Id, local, "resolveRecord", new(2, null), resolution: decision);
        PersonalPushRequest staleRequest = new(access.Binding, a.Device.Id, [stale]);
        PersonalReceipt staleReceipt = Assert.Single((await fixture.PushAsync(a, staleRequest)).Receipts);
        Assert.Equal("conflict", staleReceipt.Outcome); Assert.Equal("remote_revision_changed", staleReceipt.Code);
        Assert.Equal(PersonalSyncWire.Serialize(staleReceipt), PersonalSyncWire.Serialize(Assert.Single((await fixture.PushAsync(a, staleRequest)).Receipts)));
        PersonalOperation recycled = Sign(access.Binding, a.Device.Id, local, "resolveRecord", new(2, null),
            resolution: decision with { ExpectedRemoteRevisionId = remoteReceipt.Record!.RevisionId });
        PersonalReceipt reused = Assert.Single((await fixture.PushAsync(a, new(access.Binding, a.Device.Id, [recycled]))).Receipts);
        Assert.Equal("invalid", reused.Outcome); Assert.Equal("decision_reused", reused.Code);
        decision = decision with { DecisionId = Guid.NewGuid(), ExpectedRemoteRevisionId = remoteReceipt.Record.RevisionId };
        PersonalOperation resolve = Sign(access.Binding, a.Device.Id, local, "resolveRecord", new(2, null), resolution: decision);
        PersonalPushRequest resolvedRequest = new(access.Binding, a.Device.Id, [resolve]);
        PersonalReceipt resolved = Assert.Single((await fixture.PushAsync(a, resolvedRequest)).Receipts);
        Assert.Equal("accepted", resolved.Outcome); Assert.Equal(3, resolved.ResultServerVersion);
        Assert.Equal(PersonalSyncWire.Serialize(resolved), PersonalSyncWire.Serialize(Assert.Single((await fixture.PushAsync(a, resolvedRequest)).Receipts)));
        Assert.Equal(rejected.SnapshotJson, resolved.Record!.SnapshotJson);
        Assert.NotEqual(rejected.RevisionId, resolved.Record.RevisionId);
        PersonalHistoryPage accepted = await fixture.GetAsync<PersonalHistoryPage>(a, access.Binding, $"/v1/personal/items/{id:D}/history?category=accepted");
        Assert.Equal(3, accepted.Entries.Count);
        Assert.All(accepted.Entries, entry => Assert.Null(entry.Operation.Transition));
        Assert.NotNull(accepted.Entries[0].Operation.Resolution);
        PersonalHistoryPage recovery = await fixture.GetAsync<PersonalHistoryPage>(a, access.Binding, $"/v1/personal/items/{id:D}/history?category=recovery");
        Assert.Contains(recovery.Entries, entry => entry.Operation.RevisionId == rejected.RevisionId && entry.Operation.Transition == rejected.Transition);
        PersonalOperation fake = Sign(access.Binding, a.Device.Id, local with { CompletedAtUtc = OriginalTime.AddDays(1), UpdatedAtUtc = OriginalTime.AddDays(1) },
            "resolveRecord", new(3, null), resolution: decision with { DecisionId = Guid.NewGuid(), ExpectedRemoteRevisionId = resolved.Record.RevisionId });
        Assert.Equal("invalid", Assert.Single((await fixture.PushAsync(a, new(access.Binding, a.Device.Id, [fake]))).Receipts).Outcome);
        PersonalOperation correctedAfterRefusal = Sign(access.Binding, a.Device.Id, local, "resolveRecord", new(3, null), resolution: fake.Resolution);
        PersonalReceipt repeatedDecision = Assert.Single((await fixture.PushAsync(a, new(access.Binding, a.Device.Id, [correctedAfterRefusal]))).Receipts);
        Assert.Equal("invalid", repeatedDecision.Outcome); Assert.Equal("decision_reused", repeatedDecision.Code);
    }

    /// <summary>A forged digest or reused operation identity rejects the complete batch before any new receipt or head.</summary>
    [Fact]
    public async Task DigestAndDeviceBindingFailuresAreAtomic()
    {
        await using Fixture fixture = await Fixture.StartAsync();
        CreatedDevice device = await fixture.OwnerAsync("Digest"); PersonalAccess access = await fixture.AccessAsync(device);
        PersonalOperation good = Sign(access.Binding, device.Device.Id, Task(Guid.NewGuid(), 1), "writeRecord", new(0, null));
        PersonalOperation forged = Sign(access.Binding, device.Device.Id, Task(Guid.NewGuid(), 1), "writeRecord", new(0, null)) with { OperationDigest = new string('0', 64) };
        using HttpResponseMessage failed = await fixture.SendPushAsync(device, new(access.Binding, device.Device.Id, [good, forged]));
        Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
        Assert.Equal(0, (await fixture.GetAsync<PersonalSnapshotChunk>(device, access.Binding, "/v1/personal/snapshot/chunks?offset=0")).Cursor);
        using HttpResponseMessage missing = await fixture.GetResponseAsync(device, access.Binding, $"/v1/personal/receipts/{device.Device.Id:D}/{good.OperationId:D}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        _ = await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [good]));
        PersonalOperation reused = good with { SnapshotJson = PersonalSnapshotCodec.Encode(Task(good.ItemId, 2) with { Title = "Changed" }) };
        reused = reused with { OperationDigest = PersonalSyncWire.OperationSha256(access.Binding, device.Device.Id, reused) };
        using HttpResponseMessage replay = await fixture.SendPushAsync(device, new(access.Binding, device.Device.Id, [reused]));
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        PersonalBinding other = access.Binding with { PersonalGeneration = Guid.NewGuid() };
        using HttpResponseMessage wrong = await fixture.SendPushAsync(device, new(other, device.Device.Id, [good]));
        Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);
    }

    /// <summary>Snapshot continuation rejects concurrent changes while immutable change paging keeps a stable high-water mark.</summary>
    [Fact]
    public async Task BoundedPagesHaveStableKeysAndExplicitConcurrentChangeRefusal()
    {
        await using Fixture fixture = await Fixture.StartAsync();
        CreatedDevice device = await fixture.OwnerAsync("Pages"); PersonalAccess access = await fixture.AccessAsync(device);
        for (int index = 0; index < 9; index++)
        {
            PersonalOperation[] operations = Enumerable.Range(0, 8).Select(_ => Sign(access.Binding, device.Device.Id,
                Task(Guid.NewGuid(), 1), "writeRecord", new(0, null))).ToArray();
            _ = await fixture.PushAsync(device, new(access.Binding, device.Device.Id, operations));
        }
        PersonalSnapshotChunk first = await fixture.GetAsync<PersonalSnapshotChunk>(device, access.Binding, "/v1/personal/snapshot/chunks?offset=0");
        Assert.Equal(64, first.Entries.Count); Assert.NotNull(first.NextOffset);
        PersonalChanges changes = await fixture.GetAsync<PersonalChanges>(device, access.Binding, "/v1/personal/changes?afterCursor=0");
        Assert.Equal(64, changes.Changes.Count); Assert.Equal(72, changes.ThroughCursor); Assert.NotNull(changes.NextAfterCursor);
        PersonalOperation later = Sign(access.Binding, device.Device.Id, Task(Guid.NewGuid(), 1), "writeRecord", new(0, null));
        _ = await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [later]));
        using HttpResponseMessage stale = await fixture.GetResponseAsync(device, access.Binding,
            $"/v1/personal/snapshot/chunks?offset={first.NextOffset}&cursor={first.Cursor}");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        PersonalChanges terminal = await fixture.GetAsync<PersonalChanges>(device, access.Binding,
            $"/v1/personal/changes?afterCursor={changes.NextAfterCursor}&throughCursor={changes.ThroughCursor}");
        Assert.Equal(8, terminal.Changes.Count); Assert.Null(terminal.NextAfterCursor); Assert.Equal(72, terminal.ThroughCursor);
        Assert.DoesNotContain(terminal.Changes, change => change.Entry.History!.Operation.ItemId == later.ItemId);
    }

    /// <summary>Every personal route refuses missing, reserved guest and revoked credentials before disclosing any record identity.</summary>
    [Theory]
    [InlineData(-1, HttpStatusCode.Unauthorized)]
    [InlineData(1, HttpStatusCode.Forbidden)]
    [InlineData(2, HttpStatusCode.Forbidden)]
    [InlineData(3, HttpStatusCode.Unauthorized)]
    public async Task AllRoutesEnforceOwnerPrivacy(int credential, HttpStatusCode expected)
    {
        await using Fixture fixture = await Fixture.StartAsync();
        CreatedDevice owner = await fixture.OwnerAsync("Owner"); PersonalAccess access = await fixture.AccessAsync(owner);
        Guid item = Guid.NewGuid();
        PersonalOperation operation = Sign(access.Binding, owner.Device.Id, Task(item, 1), "seedRecord", new(0, null));
        _ = await fixture.PushAsync(owner, new(access.Binding, owner.Device.Id, [operation]));
        CreatedDevice untrusted = await fixture.OwnerAsync("Limited");
        if (credential is 1 or 2) { await fixture.SetRoleAsync(untrusted.Device.Id, credential); }
        if (credential == 3) { _ = await fixture.Devices.RevokeAsync(untrusted.Device.Id); }
        fixture.Client.DefaultRequestHeaders.Authorization = credential == -1 ? null : new AuthenticationHeaderValue("Bearer", untrusted.Token);
        string[] routes = ["/v1/personal/access", "/v1/personal/snapshot/chunks?offset=0", "/v1/personal/changes?afterCursor=0",
            $"/v1/personal/receipts/{owner.Device.Id:D}/{operation.OperationId:D}", $"/v1/personal/items/{item:D}/history?category=accepted"];
        foreach (string route in routes)
        {
            using HttpResponseMessage response = await fixture.Client.GetAsync(route);
            Assert.Equal(expected, response.StatusCode);
            Assert.DoesNotContain(item.ToString("D"), await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        using HttpResponseMessage push = await fixture.Client.PostAsync("/v1/personal/sync/push", new StringContent("{broken", Encoding.UTF8, "application/json"));
        Assert.Equal(expected, push.StatusCode);
    }

    /// <summary>The rollout flag exposes no personal capability or archive when disabled.</summary>
    [Fact]
    public async Task DisabledRolloutDoesNotCreateOrExposeArchive()
    {
        await using Fixture fixture = await Fixture.StartAsync(enabled: false);
        CreatedDevice owner = await fixture.OwnerAsync("Owner"); fixture.Use(owner);
        using HttpResponseMessage response = await fixture.Client.GetAsync("/v1/personal/access");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(fixture.DirectoryPath, "workspace.sqlite3"), Pooling = false }.ToString());
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE name='personal_archive';";
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }

    /// <summary>Stored invalid snapshots and blocked predecessor branches are not silently accepted.</summary>
    [Fact]
    public async Task InvalidAndBlockedIntentsRetainHonestReceipts()
    {
        await using Fixture fixture = await Fixture.StartAsync(); CreatedDevice device = await fixture.OwnerAsync("Invalid");
        PersonalAccess access = await fixture.AccessAsync(device);
        PersonalOperation bad = Sign(access.Binding, device.Device.Id, Task(Guid.NewGuid(), 1), "writeRecord", new(0, null));
        bad = bad with { SnapshotJson = bad.SnapshotJson.Replace("\"formatVersion\":1", "\"formatVersion\":99", StringComparison.Ordinal) };
        bad = bad with { OperationDigest = PersonalSyncWire.OperationSha256(access.Binding, device.Device.Id, bad) };
        PersonalReceipt invalid = Assert.Single((await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [bad]))).Receipts);
        Assert.Equal("invalid", invalid.Outcome); Assert.Null(invalid.Record); Assert.Null(invalid.CommitCursor);
        PersonalOperation blocked = Sign(access.Binding, device.Device.Id, Task(Guid.NewGuid(), 1), "writeRecord", new(null, bad.OperationId));
        PersonalReceipt refusal = Assert.Single((await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [blocked]))).Receipts);
        Assert.Equal("blocked", refusal.Outcome); Assert.Null(refusal.Record);
        PersonalHistoryPage history = await fixture.GetAsync<PersonalHistoryPage>(device, access.Binding,
            $"/v1/personal/items/{blocked.ItemId:D}/history?category=recovery");
        Assert.Single(history.Entries);
    }

    /// <summary>Windows time-zone identifiers and original arithmetic facts survive a Linux-independent stored validator.</summary>
    [Fact]
    public async Task CalendarAndExamFactsAreNotRetimedOrRecalculatedByServer()
    {
        await using Fixture fixture = await Fixture.StartAsync(); CreatedDevice device = await fixture.OwnerAsync("Other kinds");
        PersonalAccess access = await fixture.AccessAsync(device);
        DateTime wall = new(2026, 10, 25, 2, 30, 0, DateTimeKind.Unspecified);
        TimeSpan offset = TimeSpan.FromHours(2);
        PersonalCalendarEvent calendar = new(Guid.NewGuid(), 1, 7, false, OriginalTime, "Ambiguous wall clock", "Synthetic",
            new TimedSchedule(wall, wall.AddMinutes(10), "W. Europe Standard Time", offset, offset),
            new DateTimeOffset(wall, offset).ToUniversalTime(), new DateTimeOffset(wall.AddMinutes(10), offset).ToUniversalTime());
        PersonalExam exam = new(Guid.NewGuid(), 1, 9, false, OriginalTime, "Recognized credits", "Synthetic", 6.50m,
            ExamOutcome.Recognized, new DateOnly(2025, 1, 1), 30, true, false);
        PersonalOperation a = Sign(access.Binding, device.Device.Id, calendar, "seedRecord", new(0, null));
        PersonalOperation b = Sign(access.Binding, device.Device.Id, exam, "seedRecord", new(0, null));
        PersonalPushResponse response = await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [a, b]));
        Assert.Equal(a.SnapshotJson, response.Receipts[0].Record!.SnapshotJson);
        Assert.Equal(b.SnapshotJson, response.Receipts[1].Record!.SnapshotJson);
        Assert.Equal(calendar, PersonalSnapshotCodec.Decode(PersonalItemKind.CalendarEvent, response.Receipts[0].Record!.SnapshotJson));
        Assert.Equal(exam, PersonalSnapshotCodec.Decode(PersonalItemKind.Exam, response.Receipts[1].Record!.SnapshotJson));
    }

    /// <summary>Revocation after the first authenticated body read blocks even a valid complete upload and creates no receipt.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevocationDuringUploadWinsBeforePersistence(bool nullOperations)
    {
        await using Fixture fixture = await Fixture.StartAsync(pauseBody: true);
        CreatedDevice revoked = await fixture.OwnerAsync("Revoked during read"); CreatedDevice survivor = await fixture.OwnerAsync("Survivor");
        PersonalAccess access = await fixture.AccessAsync(revoked);
        PersonalOperation operation = Sign(access.Binding, revoked.Device.Id, Task(Guid.NewGuid(), 1), "writeRecord", new(0, null));
        string malformed = "{\"binding\":" + Encoding.UTF8.GetString(PersonalSyncWire.Serialize(access.Binding))
            + ",\"expectedDeviceId\":\"" + revoked.Device.Id.ToString("D") + "\",\"operations\":null}";
        Task<HttpResponseMessage> pending = nullOperations ? fixture.SendRawPushAsync(revoked, malformed)
            : fixture.SendPushAsync(revoked, new(access.Binding, revoked.Device.Id, [operation]));
        await fixture.BodyReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await fixture.RevokeAsync(revoked.Device.Id);
        fixture.ContinueBody.TrySetResult();
        using HttpResponseMessage response = await pending;
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        PersonalSnapshotChunk snapshot = await fixture.GetAsync<PersonalSnapshotChunk>(survivor, access.Binding, "/v1/personal/snapshot/chunks?offset=0");
        Assert.Empty(snapshot.Entries); Assert.Equal(0, snapshot.Cursor);
        using HttpResponseMessage receipt = await fixture.GetResponseAsync(survivor, access.Binding,
            $"/v1/personal/receipts/{revoked.Device.Id:D}/{operation.OperationId:D}");
        Assert.Equal(HttpStatusCode.NotFound, receipt.StatusCode);
    }

    /// <summary>Untrusted null collections, duplicate fields, oversized snapshots and excessive operation counts fail closed.</summary>
    [Fact]
    public async Task StrictGrammarAndLogicalBoundsDoNotCreateHeads()
    {
        await using Fixture fixture = await Fixture.StartAsync(); CreatedDevice device = await fixture.OwnerAsync("Bounds");
        PersonalAccess access = await fixture.AccessAsync(device);
        fixture.Use(device);
        string validBinding = Encoding.UTF8.GetString(PersonalSyncWire.Serialize(access.Binding));
        foreach (string json in new[] { "{\"binding\":" + validBinding + ",\"expectedDeviceId\":\"" + device.Device.Id.ToString("D") + "\",\"operations\":null}",
            "{\"binding\":" + validBinding + ",\"binding\":" + validBinding + ",\"expectedDeviceId\":\"" + device.Device.Id.ToString("D") + "\",\"operations\":[]}" })
        {
            using HttpResponseMessage malformed = await fixture.Client.PostAsync("/v1/personal/sync/push", new StringContent(json, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        }
        PersonalOperation oversized = Sign(access.Binding, device.Device.Id, Task(Guid.NewGuid(), 1), "writeRecord", new(0, null));
        oversized = oversized with { SnapshotJson = oversized.SnapshotJson + new string(' ', PersonalSnapshotCodec.MaximumUtf8Bytes) };
        oversized = oversized with { OperationDigest = PersonalSyncWire.OperationSha256(access.Binding, device.Device.Id, oversized) };
        Assert.Equal("invalid", Assert.Single((await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [oversized]))).Receipts).Outcome);
        PersonalOperation[] tooMany = Enumerable.Range(0, 9).Select(_ => Sign(access.Binding, device.Device.Id, Task(Guid.NewGuid(), 1), "writeRecord", new(0, null))).ToArray();
        using HttpResponseMessage count = await fixture.SendPushAsync(device, new(access.Binding, device.Device.Id, tooMany));
        Assert.Equal(HttpStatusCode.BadRequest, count.StatusCode);
        Assert.Empty((await fixture.GetAsync<PersonalSnapshotChunk>(device, access.Binding, "/v1/personal/snapshot/chunks?offset=0")).Entries);
    }
    /// <summary>Retained receipts from a retired generation cannot acknowledge retries, supply predecessor proofs or disclose an old result.</summary>
    [Fact]
    public async Task ReceiptBindingPreventsRetiredGenerationProofsAtSameNumericVersion()
    {
        await using Fixture fixture = await Fixture.StartAsync(); CreatedDevice device = await fixture.OwnerAsync("Generation");
        PersonalAccess old = await fixture.AccessAsync(device);
        Guid id = Guid.NewGuid();
        PersonalOperation original = Sign(old.Binding, device.Device.Id, Task(id, 1), "writeRecord", new(0, null));
        PersonalReceipt retired = Assert.Single((await fixture.PushAsync(device, new(old.Binding, device.Device.Id, [original]))).Receipts);
        await fixture.RotateGenerationKeepingReceiptsAsync();
        PersonalAccess current = await fixture.AccessAsync(device);
        Assert.NotEqual(old.Binding.PersonalGeneration, current.Binding.PersonalGeneration);
        PersonalOperation fresh = Sign(current.Binding, device.Device.Id, Task(id, 8), "writeRecord", new(0, null));
        PersonalReceipt accepted = Assert.Single((await fixture.PushAsync(device, new(current.Binding, device.Device.Id, [fresh]))).Receipts);
        Assert.Equal(retired.ResultServerVersion, accepted.ResultServerVersion);
        Assert.NotEqual(retired.Record!.RevisionId, accepted.Record!.RevisionId);
        using HttpResponseMessage get = await fixture.GetResponseAsync(device, current.Binding,
            $"/v1/personal/receipts/{device.Device.Id:D}/{original.OperationId:D}");
        Assert.Equal(HttpStatusCode.Conflict, get.StatusCode);
        Assert.DoesNotContain(original.SnapshotJson, await get.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        PersonalOperation rebound = original with { OperationDigest = PersonalSyncWire.OperationSha256(current.Binding, device.Device.Id, original) };
        using HttpResponseMessage retry = await fixture.SendPushAsync(device, new(current.Binding, device.Device.Id, [rebound]));
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        PersonalOperation successor = Sign(current.Binding, device.Device.Id, Task(id, 9), "writeRecord", new(null, original.OperationId));
        using HttpResponseMessage predecessor = await fixture.SendPushAsync(device, new(current.Binding, device.Device.Id, [successor]));
        Assert.Equal(HttpStatusCode.Conflict, predecessor.StatusCode);
        PersonalSnapshotChunk snapshot = await fixture.GetAsync<PersonalSnapshotChunk>(device, current.Binding, "/v1/personal/snapshot/chunks?offset=0");
        Assert.Equal(1, snapshot.Cursor);
        Assert.Equal(fresh.RevisionId, Assert.Single(snapshot.Entries, entry => entry.Record is not null).Record!.RevisionId);
    }

    /// <summary>Trash is reversible only through its dedicated command and cannot be used as an editing bypass.</summary>
    [Fact]
    public async Task TrashedHeadsRejectEditsButAllowExplicitRestore()
    {
        await using Fixture fixture = await Fixture.StartAsync(); CreatedDevice device = await fixture.OwnerAsync("Trash");
        PersonalAccess access = await fixture.AccessAsync(device); Guid id = Guid.NewGuid();
        PersonalTask original = Task(id, 1);
        PersonalOperation create = Sign(access.Binding, device.Device.Id, original, "writeRecord", new(0, null));
        _ = await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [create]));
        PersonalTask trashed = original with { Version = 2, IsTrashed = true, UpdatedAtUtc = OriginalTime.AddMinutes(1) };
        PersonalOperation trash = Sign(access.Binding, device.Device.Id, trashed, "writeRecord", new(1, null)) with { WriteMode = "trash" };
        trash = trash with { OperationDigest = PersonalSyncWire.OperationSha256(access.Binding, device.Device.Id, trash) };
        Assert.Equal("accepted", Assert.Single((await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [trash]))).Receipts).Outcome);
        PersonalOperation edit = Sign(access.Binding, device.Device.Id, trashed with { Version = 3, Title = "Forbidden edit" }, "writeRecord", new(2, null));
        PersonalReceipt refusal = Assert.Single((await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [edit]))).Receipts);
        Assert.Equal("invalid", refusal.Outcome); Assert.Equal("trashed_edit_forbidden", refusal.Code);
        PersonalOperation restore = Sign(access.Binding, device.Device.Id, trashed with { Version = 3, IsTrashed = false, UpdatedAtUtc = OriginalTime.AddMinutes(2) }, "writeRecord", new(2, null)) with { WriteMode = "trash" };
        restore = restore with { OperationDigest = PersonalSyncWire.OperationSha256(access.Binding, device.Device.Id, restore) };
        Assert.Equal("accepted", Assert.Single((await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [restore]))).Receipts).Outcome);
        PersonalHistoryPage history = await fixture.GetAsync<PersonalHistoryPage>(device, access.Binding, $"/v1/personal/items/{id:D}/history?category=accepted");
        Assert.Equal(3, history.Entries.Count); Assert.All(history.Entries, entry => Assert.Null(entry.Operation.Transition));
        Assert.Equal(original.Title, ((PersonalTask)PersonalSnapshotCodec.Decode(PersonalItemKind.Task, history.Entries[0].Operation.SnapshotJson)).Title);
    }

    /// <summary>Cloned legacy facts deduplicate across credentials without becoming a head or accepted business history.</summary>
    [Fact]
    public async Task ClonedLegacyHistoryDeduplicatesStableEventsAndReplaysOriginalReceipt()
    {
        await using Fixture fixture = await Fixture.StartAsync(); CreatedDevice a = await fixture.OwnerAsync("Original copy"); CreatedDevice b = await fixture.OwnerAsync("Cloned copy");
        PersonalAccess access = await fixture.AccessAsync(a);
        PersonalTask task = Task(Guid.NewGuid(), 19) with { State = PersonalTaskState.Completed, CompletedAtUtc = OriginalTime };
        string json = PersonalSnapshotCodec.Encode(task);
        PersonalLegacyOrigin origin = new(task.Version, OriginalTime.AddSeconds(5), PersonalSyncWire.SnapshotSha256(json));
        string revision = PersonalEventIdentity.LegacyRevision(task.Id, PersonalItemKind.Task, task.Version, origin.RecordedAtUtc, json);
        PersonalTransition transition = new(PersonalEventIdentity.LegacyTransition(task.Id, task.Version, TaskTransitionKind.Completed,
            OriginalTime, revision), TaskTransitionKind.Completed, OriginalTime);
        PersonalOperation legacy = Sign(access.Binding, a.Device.Id, task, "importLegacyRevision", null, transition)
            with
        { Legacy = origin, RevisionId = revision };
        legacy = legacy with { OperationDigest = PersonalSyncWire.OperationSha256(access.Binding, a.Device.Id, legacy) };
        PersonalReceipt first = Assert.Single((await fixture.PushAsync(a, new(access.Binding, a.Device.Id, [legacy]))).Receipts);
        Assert.Equal("accepted", first.Outcome); Assert.Null(first.Record); Assert.Null(first.ResultServerVersion); Assert.Equal(1, first.CommitCursor);
        PersonalOperation clone = legacy with { OperationId = Guid.NewGuid(), ReplicaId = Guid.NewGuid() };
        clone = clone with { OperationDigest = PersonalSyncWire.OperationSha256(access.Binding, b.Device.Id, clone) };
        PersonalPushRequest request = new(access.Binding, b.Device.Id, [clone]);
        PersonalReceipt duplicate = Assert.Single((await fixture.PushAsync(b, request)).Receipts);
        Assert.Equal("already_present", duplicate.Outcome); Assert.Equal("legacy_already_present", duplicate.Code);
        Assert.Null(duplicate.Record); Assert.Null(duplicate.ResultServerVersion); Assert.Null(duplicate.CommitCursor);
        PersonalSyncValidation.ValidateReceipt(duplicate);
        Assert.Equal(PersonalSyncWire.Serialize(duplicate), PersonalSyncWire.Serialize(Assert.Single((await fixture.PushAsync(b, request)).Receipts)));
        PersonalHistoryPage history = await fixture.GetAsync<PersonalHistoryPage>(b, access.Binding,
            $"/v1/personal/items/{task.Id:D}/history?category=legacy");
        Assert.Equal(transition, Assert.Single(history.Entries).Operation.Transition);
        Assert.Equal(json, history.Entries[0].Operation.SnapshotJson);
        PersonalOperation forged = clone with { OperationId = Guid.NewGuid(), RevisionId = HashId(), Transition = null };
        forged = forged with { OperationDigest = PersonalSyncWire.OperationSha256(access.Binding, b.Device.Id, forged) };
        Assert.Equal("invalid", Assert.Single((await fixture.PushAsync(b, new(access.Binding, b.Device.Id, [forged]))).Receipts).Outcome);
        PersonalOperation promote = Sign(access.Binding, b.Device.Id, task, "writeRecord", new(0, null), transition);
        PersonalReceipt promotion = Assert.Single((await fixture.PushAsync(b, new(access.Binding, b.Device.Id, [promote]))).Receipts);
        Assert.Equal("invalid", promotion.Outcome); Assert.Equal("event_id_reused", promotion.Code);
        PersonalSnapshotChunk snapshot = await fixture.GetAsync<PersonalSnapshotChunk>(b, access.Binding, "/v1/personal/snapshot/chunks?offset=0");
        Assert.Equal(1, snapshot.Cursor); Assert.Null(Assert.Single(snapshot.Entries).Record);
        PersonalSyncValidation.ValidateEntry(access.Binding, snapshot.Entries[0]);
    }

    /// <summary>Retained history cannot be repackaged or used as source proof under a newly asserted generation.</summary>
    [Fact]
    public async Task RetiredHistoryAndRecoveryAreRefusedAfterRotationWithEntriesRetained()
    {
        await using Fixture fixture = await Fixture.StartAsync(); CreatedDevice a = await fixture.OwnerAsync("A"); CreatedDevice b = await fixture.OwnerAsync("B");
        PersonalAccess access = await fixture.AccessAsync(a); Guid id = Guid.NewGuid(); PersonalTask task = Task(id, 1);
        PersonalOperation seed = Sign(access.Binding, a.Device.Id, task, "seedRecord", new(0, null));
        _ = await fixture.PushAsync(a, new(access.Binding, a.Device.Id, [seed]));
        PersonalOperation edit = Sign(access.Binding, b.Device.Id, task with { Version = 2, Title = "Remote accepted" }, "writeRecord", new(1, null));
        PersonalReceipt remote = Assert.Single((await fixture.PushAsync(b, new(access.Binding, b.Device.Id, [edit]))).Receipts);
        PersonalTask branch = task with { Version = 2, Title = "Rejected branch" };
        PersonalOperation rejected = Sign(access.Binding, a.Device.Id, branch, "writeRecord", new(1, null));
        Assert.Equal("conflict", Assert.Single((await fixture.PushAsync(a, new(access.Binding, a.Device.Id, [rejected]))).Receipts).Outcome);
        string raw = PersonalSnapshotCodec.Encode(task);
        PersonalLegacyOrigin origin = new(task.Version, task.UpdatedAtUtc, PersonalSyncWire.SnapshotSha256(raw));
        PersonalOperation legacy = Sign(access.Binding, a.Device.Id, task, "importLegacyRevision", null) with
        { Legacy = origin, RevisionId = PersonalEventIdentity.LegacyRevision(id, PersonalItemKind.Task, task.Version, origin.RecordedAtUtc, raw) };
        legacy = legacy with { OperationDigest = PersonalSyncWire.OperationSha256(access.Binding, a.Device.Id, legacy) };
        Assert.Equal("accepted", Assert.Single((await fixture.PushAsync(a, new(access.Binding, a.Device.Id, [legacy]))).Receipts).Outcome);
        long count = await fixture.CountHistoryEntriesAsync();
        await fixture.RotateGenerationKeepingEntriesAsync();
        PersonalAccess current = await fixture.AccessAsync(a);
        string[] routes = ["/v1/personal/snapshot/chunks?offset=0", "/v1/personal/changes?afterCursor=0",
            $"/v1/personal/items/{id:D}/history?category=accepted", $"/v1/personal/items/{id:D}/history?category=legacy",
            $"/v1/personal/items/{id:D}/history?category=recovery"];
        foreach (string route in routes)
        {
            using HttpResponseMessage response = await fixture.GetResponseAsync(a, current.Binding, route);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            string text = await response.Content.ReadAsStringAsync();
            Assert.Contains("history_binding_mismatch", text, StringComparison.Ordinal);
            Assert.DoesNotContain(id.ToString("D"), text, StringComparison.Ordinal);
        }
        PersonalResolution decision = new(Guid.NewGuid(), remote.Record!.RevisionId, a.Device.Id, rejected.OperationId,
            rejected.RevisionId, PersonalSyncWire.SnapshotSha256(rejected.SnapshotJson), "local");
        PersonalOperation resolve = Sign(current.Binding, a.Device.Id, branch, "resolveRecord", new(2, null), resolution: decision);
        using HttpResponseMessage source = await fixture.SendPushAsync(a, new(current.Binding, a.Device.Id, [resolve]));
        Assert.Equal(HttpStatusCode.Conflict, source.StatusCode);
        Assert.Contains("history_binding_mismatch", await source.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using HttpResponseMessage receipt = await fixture.GetResponseAsync(a, current.Binding,
            $"/v1/personal/receipts/{a.Device.Id:D}/{resolve.OperationId:D}");
        Assert.Equal(HttpStatusCode.NotFound, receipt.StatusCode);
        Assert.Equal(count, await fixture.CountHistoryEntriesAsync());
        Assert.Equal(current.Cursor, (await fixture.AccessAsync(a)).Cursor);
    }

    /// <summary>A head-only offset and a new push cannot rebind a retained head after generation rotation.</summary>
    [Fact]
    public async Task RetiredHeadOnlyPageAndNewPushRequireCurrentAcceptedProof()
    {
        await using Fixture fixture = await Fixture.StartAsync(); CreatedDevice device = await fixture.OwnerAsync("Head proof");
        PersonalAccess access = await fixture.AccessAsync(device); PersonalTask task = Task(Guid.NewGuid(), 1);
        PersonalOperation seed = Sign(access.Binding, device.Device.Id, task, "seedRecord", new(0, null));
        _ = await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [seed]));
        PersonalSnapshotChunk before = await fixture.GetAsync<PersonalSnapshotChunk>(device, access.Binding,
            "/v1/personal/snapshot/chunks?offset=1&cursor=1");
        Assert.NotNull(Assert.Single(before.Entries).Record); Assert.Null(before.NextOffset);
        await fixture.RotateGenerationKeepingEntriesAsync();
        PersonalAccess current = await fixture.AccessAsync(device);
        foreach (int offset in new[] { 0, 1 })
        {
            using HttpResponseMessage page = await fixture.GetResponseAsync(device, current.Binding,
                $"/v1/personal/snapshot/chunks?offset={offset}&cursor=1");
            Assert.Equal(HttpStatusCode.Conflict, page.StatusCode);
            string text = await page.Content.ReadAsStringAsync();
            Assert.Contains("history_binding_mismatch", text, StringComparison.Ordinal);
            Assert.DoesNotContain(task.Id.ToString("D"), text, StringComparison.Ordinal);
            Assert.DoesNotContain(task.Title, text, StringComparison.Ordinal);
        }
        foreach (string command in new[] { "seedRecord", "writeRecord" })
        {
            PersonalOperation fresh = Sign(current.Binding, device.Device.Id, task, command, new(0, null));
            using HttpResponseMessage response = await fixture.SendPushAsync(device, new(current.Binding, device.Device.Id, [fresh]));
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            string text = await response.Content.ReadAsStringAsync();
            Assert.Contains("history_binding_mismatch", text, StringComparison.Ordinal);
            Assert.DoesNotContain(task.Id.ToString("D"), text, StringComparison.Ordinal);
            using HttpResponseMessage receipt = await fixture.GetResponseAsync(device, current.Binding,
                $"/v1/personal/receipts/{device.Device.Id:D}/{fresh.OperationId:D}");
            Assert.Equal(HttpStatusCode.NotFound, receipt.StatusCode);
        }
        Assert.Equal(1, await fixture.CountHistoryEntriesAsync());
        Assert.Equal(1, (await fixture.AccessAsync(device)).Cursor);
    }

    /// <summary>A missing accepted entry or any unequal head metadata refuses both snapshots and new operation receipts.</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("mismatch")]
    public async Task MissingOrUnequalAcceptedProofRefusesHead(string corruption)
    {
        await using Fixture fixture = await Fixture.StartAsync(); CreatedDevice device = await fixture.OwnerAsync("Exact proof");
        PersonalAccess access = await fixture.AccessAsync(device); PersonalTask task = Task(Guid.NewGuid(), 1);
        PersonalOperation seed = Sign(access.Binding, device.Device.Id, task, "seedRecord", new(0, null));
        PersonalRecord head = Assert.Single((await fixture.PushAsync(device, new(access.Binding, device.Device.Id, [seed]))).Receipts).Record!;
        await fixture.CorruptHeadProofAsync(head, corruption);
        using HttpResponseMessage snapshot = await fixture.GetResponseAsync(device, access.Binding,
            "/v1/personal/snapshot/chunks?offset=0&cursor=1");
        Assert.Equal(HttpStatusCode.Conflict, snapshot.StatusCode);
        Assert.Contains("head_proof_mismatch", await snapshot.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        PersonalOperation edit = Sign(access.Binding, device.Device.Id, task with { Version = 2, Title = "New edit" }, "writeRecord", new(1, null));
        using HttpResponseMessage push = await fixture.SendPushAsync(device, new(access.Binding, device.Device.Id, [edit]));
        Assert.Equal(HttpStatusCode.Conflict, push.StatusCode);
        string text = await push.Content.ReadAsStringAsync();
        Assert.Contains("head_proof_mismatch", text, StringComparison.Ordinal);
        Assert.DoesNotContain(task.Id.ToString("D"), text, StringComparison.Ordinal);
        Assert.Equal(1, (await fixture.AccessAsync(device)).Cursor);
        using HttpResponseMessage receipt = await fixture.GetResponseAsync(device, access.Binding,
            $"/v1/personal/receipts/{device.Device.Id:D}/{edit.OperationId:D}");
        Assert.Equal(HttpStatusCode.NotFound, receipt.StatusCode);
    }

    private static PersonalTask Task(Guid id, long version) => new(id, 1, version, false, OriginalTime, "Synthetic task λ🧪", "Synthetic notes", TaskPriority.None, null, PersonalTaskState.Open, null);
    private static string HashId() => Convert.ToHexStringLower(SHA256.HashData(Guid.NewGuid().ToByteArray()));
    private static PersonalOperation Sign(PersonalBinding binding, Guid device, IPersonalItem snapshot, string command,
        PersonalOperationBase? basis, PersonalTransition? transition = null, PersonalResolution? resolution = null)
    {
        PersonalItemKind kind = snapshot switch { PersonalTask => PersonalItemKind.Task, PersonalCalendarEvent => PersonalItemKind.CalendarEvent, _ => PersonalItemKind.Exam };
        PersonalOperation operation = new(Guid.NewGuid(), Guid.NewGuid(), command, kind, snapshot.Id, HashId(), basis,
            PersonalSnapshotCodec.Encode(snapshot), transition, command == "writeRecord" ? "edit" : null, null, resolution, "");
        return operation with { OperationDigest = PersonalSyncWire.OperationSha256(binding, device, operation) };
    }

    private sealed class PausedReadStream(Stream inner, TaskCompletionSource entered, TaskCompletionSource resume) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { entered.TrySetResult(); await resume.Task.WaitAsync(cancellationToken); return await inner.ReadAsync(buffer, cancellationToken); }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
    private sealed class Fixture(WebApplication application, string directory, HttpClient client) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;
        public string DirectoryPath { get; } = directory;
        public SqliteDeviceStore Devices { get; } = application.Services.GetRequiredService<SqliteDeviceStore>();
        public TaskCompletionSource BodyReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ContinueBody { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<bool> RevokeAsync(Guid device) => application.Services.GetRequiredService<DeviceOperationGate>().ExecuteAsync(token => Devices.RevokeAsync(device, token));
        public static async Task<Fixture> StartAsync(bool enabled = true, bool pauseBody = false)
        {
            string directory = Path.Combine(Path.GetTempPath(), "StudyDesk.Personal.Server.Tests-" + Guid.NewGuid().ToString("N"));
            WebApplication application = await ServerApplication.BuildAsync(new ServerSettings(directory, "http://127.0.0.1", true, "http://127.0.0.1:0"), new PersonalSyncServerOptions(enabled));
            Fixture? fixture = null;
            if (pauseBody)
            {
                application.Use((context, next) =>
            {
                if (context.Request.Path == "/v1/personal/sync/push") { context.Request.Body = new PausedReadStream(context.Request.Body, fixture!.BodyReadStarted, fixture.ContinueBody); }
                return next();
            });
            }
            await application.StartAsync();
            string address = Assert.Single(application.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses);
            fixture = new(application, directory, new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address) });
            return fixture;
        }
        public Task<CreatedDevice> OwnerAsync(string label) => Devices.CreateAsync(label, DeviceRole.Owner);
        public void Use(CreatedDevice device) => Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", device.Token);
        public async Task<PersonalAccess> AccessAsync(CreatedDevice device)
        { Use(device); using HttpResponseMessage response = await Client.GetAsync("/v1/personal/access"); response.EnsureSuccessStatusCode(); return PersonalSyncWire.Deserialize<PersonalAccess>(await response.Content.ReadAsByteArrayAsync()); }
        public async Task<PersonalPushResponse> PushAsync(CreatedDevice device, PersonalPushRequest request)
        { using HttpResponseMessage response = await SendPushAsync(device, request); response.EnsureSuccessStatusCode(); return PersonalSyncWire.Deserialize<PersonalPushResponse>(await response.Content.ReadAsByteArrayAsync()); }
        public Task<HttpResponseMessage> SendRawPushAsync(CreatedDevice device, string json)
        { Use(device); return Client.PostAsync("/v1/personal/sync/push", new StringContent(json, Encoding.UTF8, "application/json")); }
        public Task<HttpResponseMessage> SendPushAsync(CreatedDevice device, PersonalPushRequest request)
        { Use(device); ByteArrayContent content = new(PersonalSyncWire.Serialize(request)); content.Headers.ContentType = new("application/json"); return Client.PostAsync("/v1/personal/sync/push", content); }
        public async Task<T> GetAsync<T>(CreatedDevice device, PersonalBinding binding, string route) where T : class
        { using HttpResponseMessage response = await GetResponseAsync(device, binding, route); response.EnsureSuccessStatusCode(); return PersonalSyncWire.Deserialize<T>(await response.Content.ReadAsByteArrayAsync()); }
        public async Task<HttpResponseMessage> GetResponseAsync(CreatedDevice device, PersonalBinding binding, string route)
        {
            Use(device); using HttpRequestMessage request = new(HttpMethod.Get, route);
            request.Headers.Add("X-StudyDesk-Server-Id", binding.ServerId.ToString("D"));
            request.Headers.Add("X-StudyDesk-Owner-Archive-Id", binding.OwnerArchiveId.ToString("D"));
            request.Headers.Add("X-StudyDesk-Personal-Generation", binding.PersonalGeneration.ToString("D"));
            return await Client.SendAsync(request);
        }
        public async Task CorruptHeadProofAsync(PersonalRecord head, string corruption)
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(DirectoryPath, "workspace.sqlite3"), Pooling = false }.ToString());
            await connection.OpenAsync(); await using SqliteCommand command = connection.CreateCommand();
            if (corruption == "missing")
            {
                command.CommandText = "DELETE FROM personal_entries WHERE entry_key=$key;";
                command.Parameters.AddWithValue("$key", "accepted:" + head.RevisionId);
            }
            else
            {
                command.CommandText = "UPDATE personal_heads SET payload=$payload WHERE item_id=$id;";
                command.Parameters.AddWithValue("$id", head.ItemId.ToString("D"));
                command.Parameters.AddWithValue("$payload", Encoding.UTF8.GetString(PersonalSyncWire.Serialize(head with { OriginReplicaId = Guid.NewGuid() })));
            }
            await command.ExecuteNonQueryAsync();
        }
        public async Task RotateGenerationKeepingEntriesAsync()
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(DirectoryPath, "workspace.sqlite3"), Pooling = false }.ToString());
            await connection.OpenAsync(); await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE personal_archive SET generation=$generation;";
            command.Parameters.AddWithValue("$generation", Guid.NewGuid().ToString("D")); await command.ExecuteNonQueryAsync();
        }
        public async Task<long> CountHistoryEntriesAsync()
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(DirectoryPath, "workspace.sqlite3"), Pooling = false }.ToString());
            await connection.OpenAsync(); await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM personal_entries;";
            return (long)(await command.ExecuteScalarAsync())!;
        }
        public async Task RotateGenerationKeepingReceiptsAsync()
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(DirectoryPath, "workspace.sqlite3"), Pooling = false }.ToString());
            await connection.OpenAsync(); await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE personal_archive SET generation=$generation,cursor=0; DELETE FROM personal_heads; DELETE FROM personal_entries; DELETE FROM personal_event_ids; DELETE FROM personal_decisions;";
            command.Parameters.AddWithValue("$generation", Guid.NewGuid().ToString("D")); await command.ExecuteNonQueryAsync();
        }
        public async Task SetRoleAsync(Guid device, int role)
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(DirectoryPath, "devices.sqlite3"), Pooling = false }.ToString());
            await connection.OpenAsync(); await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE devices SET role=$role WHERE id=$id;";
            command.Parameters.AddWithValue("$role", role); command.Parameters.AddWithValue("$id", device.ToString("D")); await command.ExecuteNonQueryAsync();
        }
        public async ValueTask DisposeAsync()
        {
            Client.Dispose(); await application.StopAsync(); await application.DisposeAsync();
            string target = Path.GetFullPath(DirectoryPath);
            if (Path.GetFileName(target).StartsWith("StudyDesk.Personal.Server.Tests-", StringComparison.Ordinal)
                && string.Equals(Path.GetDirectoryName(target), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
            { Directory.Delete(target, recursive: true); }
        }
    }
}
