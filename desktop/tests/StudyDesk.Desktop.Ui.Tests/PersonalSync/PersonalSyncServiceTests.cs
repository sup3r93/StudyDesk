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

/// <summary>Runs the actual native service against a synthetic SQLite archive and real wire messages without a server process or UI.</summary>
public sealed class PersonalSyncServiceTests
{
    /// <summary>A single cycle refreshes authority after its push and commits the resulting snapshot rather than requiring a second click.</summary>
    [Fact]
    public async Task OneCycleWithAPushCompletesTheFreshCursorSnapshot()
    {
        using Fixture fixture = new();
        using PersonalStudyStore store = new(fixture.DirectoryPath, new FixedClock());
        Center center = new();
        using PersonalDataServerClient client = new(new Uri("https://center.example/"), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), center);
        PersonalAccess access = await client.VerifyPersonalAccessAsync();
        PersonalBindingPreview preview = await store.GetBindingPreviewAsync(new(client.OriginKey, access));
        await store.EnableSynchronizationAsync();
        PersonalSyncSession session = await store.ConfirmBindingAsync(preview, false);
        PersonalTask original = await store.SaveTaskAsync(new(Guid.NewGuid(), "Synthetic Ω 🩺", "Original exact notes", TaskPriority.High,
            new(2032, 7, 8), PersonalTaskState.Completed), 0);

        PersonalSyncView result = await new PersonalSyncService(store).SynchronizeAsync(client, session, CancellationToken.None);

        Assert.True(center.PushCount > 0);
        Assert.True(center.Cursor > 0);
        Assert.Equal(center.Cursor, center.AccessCursors[^1]);
        Assert.Equal("synchronized", result.State);
        Assert.Equal(center.Cursor, result.Cursor);
        Assert.Equal(0, result.PendingCount);
        Assert.Equal(0, result.FrozenCount);
        Assert.Equal(0, result.PendingHistoryCount);
        Assert.Equal(0, result.IssueCount);
        PersonalTask retained = Assert.Single(result.Tasks);
        Assert.Equal(original.Id, retained.Id);
        Assert.Equal(original.Title, retained.Title);
        Assert.Equal(original.Notes, retained.Notes);
        Assert.Equal(original.DueDate, retained.DueDate);
        Assert.Equal(original.CompletedAtUtc, retained.CompletedAtUtc);
        TaskTransition action = Assert.Single(await store.GetTaskHistoryAsync(original.Id));
        Assert.Equal(TaskTransitionKind.Completed, action.Kind);
        Assert.Equal(original.CompletedAtUtc, action.OccurredAtUtc);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2032, 3, 4, 5, 6, 7, TimeSpan.Zero);
    }

    private sealed class Center : HttpMessageHandler
    {
        private readonly PersonalBinding binding = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        private readonly Guid device = Guid.NewGuid();
        private readonly Guid workspaceGeneration = Guid.NewGuid();
        private readonly Dictionary<Guid, PersonalReceipt> receipts = [];
        private readonly Dictionary<Guid, PersonalRecord> heads = [];
        private readonly Dictionary<string, PersonalHistoryEntry> history = new(StringComparer.Ordinal);
        internal long Cursor { get; private set; }
        internal int PushCount { get; private set; }
        internal List<long> AccessCursors { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path == "/v1/server") { return Json(new ServerInfoResponse(binding.ServerId, workspaceGeneration, 1)); }
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            if (path == "/v1/personal/access")
            {
                AccessCursors.Add(Cursor);
                return Json(new PersonalAccess(binding, device, "owner-private", PersonalSyncWire.Capability, Cursor, PersonalSyncWire.Limits));
            }
            if (path == "/v1/personal/sync/push")
            {
                PushCount++;
                PersonalPushRequest batch = PersonalSyncWire.Deserialize<PersonalPushRequest>(await request.Content!.ReadAsByteArrayAsync(cancellationToken));
                Assert.Equal(binding, batch.Binding);
                Assert.Equal(device, batch.ExpectedDeviceId);
                List<PersonalReceipt> results = [];
                foreach (PersonalOperation operation in batch.Operations)
                {
                    if (receipts.TryGetValue(operation.OperationId, out PersonalReceipt? original)) { results.Add(original); continue; }
                    Assert.Equal("writeRecord", operation.Command);
                    Assert.Equal(0, operation.Base?.ExpectedServerVersion);
                    Cursor++;
                    DateTimeOffset recorded = new(2032, 3, 4, 5, 16, 7, TimeSpan.Zero);
                    PersonalRecord record = new(operation.ItemId, operation.Kind, 1, operation.RevisionId, operation.SnapshotJson,
                        PersonalSnapshotCodec.StateSha256(operation.Kind, operation.SnapshotJson), recorded, device, operation.ReplicaId);
                    heads.Add(record.ItemId, record);
                    history.Add("accepted:" + operation.RevisionId, new("accepted", device, operation.OperationId, operation.OperationDigest, operation, record, null, recorded));
                    PersonalReceipt receipt = new(binding, device, operation.OperationId, operation.OperationDigest, "accepted", "ok", 1, record, Cursor);
                    receipts.Add(operation.OperationId, receipt);
                    results.Add(receipt);
                }
                return Json(new PersonalPushResponse(binding, device, Cursor, results));
            }
            if (path == "/v1/personal/snapshot/chunks")
            {
                Assert.Equal(binding.OwnerArchiveId.ToString("D"), Assert.Single(request.Headers.GetValues("X-StudyDesk-Owner-Archive-Id")));
                List<PersonalSnapshotEntry> entries = heads.Values.Select(record => new PersonalSnapshotEntry("head:" + record.ItemId.ToString("D"), record, null)).ToList();
                entries.AddRange(history.Select(pair => new PersonalSnapshotEntry(pair.Key, null, pair.Value)));
                return Json(new PersonalSnapshotChunk(binding, Cursor, 0, null, entries.OrderBy(entry => entry.EntryKey, StringComparer.Ordinal).ToArray()));
            }
            throw new Xunit.Sdk.XunitException("The synthetic center received an unexpected route.");
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(PersonalSyncWire.Serialize(value)) };
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string parent;
        internal string DirectoryPath { get; }
        internal Fixture()
        {
            // Canonicalize the test TEMP alias only; production reparse-point validation stays unchanged.
            string source = Path.GetFullPath(Path.GetTempPath());
            string canonical = Path.GetPathRoot(source) ?? throw new InvalidOperationException("The synthetic TEMP root is invalid.");
            foreach (string segment in Path.GetRelativePath(canonical, source).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                if (segment is "" or ".") { continue; }
                canonical = Path.Combine(canonical, segment);
                DirectoryInfo part = new(canonical);
                if (part.LinkTarget is not null) { canonical = part.ResolveLinkTarget(returnFinalTarget: true)!.FullName; }
            }
            parent = Path.Combine(Path.GetFullPath(canonical), "StudyDesk.PersonalSync.Native.Tests");
            DirectoryPath = Path.Combine(parent, Guid.NewGuid().ToString("N"));
            if (Directory.Exists(DirectoryPath) || File.Exists(DirectoryPath)) { throw new IOException("The synthetic fixture must be new."); }
            Directory.CreateDirectory(DirectoryPath);
        }
        public void Dispose()
        {
            string resolved = Path.GetFullPath(DirectoryPath);
            if (!resolved.StartsWith(Path.GetFullPath(parent) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || new DirectoryInfo(resolved).LinkTarget is not null)
            { throw new InvalidOperationException("The synthetic cleanup escaped its owned directory."); }
            Directory.Delete(resolved, recursive: true);
        }
    }
}
