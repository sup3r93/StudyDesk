using System.IO;
using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Configuration;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Desktop.Recovery;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.Recovery;

/// <summary>Exercises editor baselines and private recovery against real local stores/files without creating windows.</summary>
public sealed class EditorDraftRecoveryTests
{
    private const string BodyA = "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"A\"}]}]}";
    private const string BodyC = "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"C Ω\"}]}]}";

    /// <summary>A metadata result can contain unseen text but cannot advance the native text baseline.</summary>
    [Fact]
    public async Task MetadataRefreshCannotAuthorizeAnUnseenTextOverwrite()
    {
        using RecoveryDirectory directory = new();
        using SqliteLocalWorkspaceStore first = new(directory.PathValue);
        using SqliteLocalWorkspaceStore second = new(directory.PathValue);
        Guid space = Guid.NewGuid(), id = Guid.NewGuid();
        await first.SaveSpaceAsync(space, "Synthetic");
        PageDto original = await first.SavePageAsync(id, space, null, "A", BodyA);
        EditorTextSaveState state = new();
        state.Loaded(original, "first-session");
        await second.SavePageContentAsync(original, "B", BodyA.Replace("\"A\"", "\"B\"", StringComparison.Ordinal));
        PageStudyDataDto metadata = new() { Progress = new StudyProgressDto { Status = "in_progress", Percent = 25 } };
        PageDto metadataResult = await first.SavePageStudyDataAsync(id, metadata, original.StudyDataJson);
        Assert.NotEqual(original.ContentJson, metadataResult.ContentJson);
        Assert.Same(original, state.Baseline);
        await Assert.ThrowsAsync<LocalPageContentConflictException>(() => first.SavePageContentAsync(state.Baseline!, "C", BodyC));
        state.MarkConflict(id, "first-session");
        Assert.True(state.HasConflict);
        Assert.False(state.Acknowledge(metadataResult, "first-session"));
        Assert.Same(original, state.Baseline);
        Assert.Equal(metadataResult, await first.GetPageAsync(id));
    }

    /// <summary>A later database read cannot replace the committed text this editor actually acknowledges.</summary>
    [Fact]
    public async Task OwnCommitBaselineRemainsExactWhenAnotherWriterCommitsBeforeAcknowledgement()
    {
        using RecoveryDirectory directory = new();
        using SqliteLocalWorkspaceStore first = new(directory.PathValue);
        using SqliteLocalWorkspaceStore second = new(directory.PathValue);
        Guid space = Guid.NewGuid(), id = Guid.NewGuid();
        await first.SaveSpaceAsync(space, "Synthetic");
        PageDto original = await first.SavePageAsync(id, space, null, "A", BodyA);
        EditorTextSaveState state = new();
        state.Loaded(original, "session");
        PageDto committed = await first.SavePageContentAsync(state.Baseline!, "C", BodyC);
        PageDto later = await second.SavePageContentAsync(committed, "D", BodyA);
        Assert.True(state.Acknowledge(committed, "session"));
        Assert.Equal(committed, state.Baseline);
        Assert.NotEqual(later, state.Baseline);
        await Assert.ThrowsAsync<LocalPageContentConflictException>(() => first.SavePageContentAsync(state.Baseline!, "E", BodyC));
    }

    /// <summary>Reopening the same page creates a new scope; old saves and recovery callbacks must not publish into it.</summary>
    [Fact]
    public void ReopenedSelectionRejectsOldAcknowledgementConflictAndDisposedCallbacks()
    {
        PageDto page = Page();
        EditorTextSaveState state = new();
        state.Loaded(page, "old");
        state.Loaded(page with { Title = "new selection" }, "new");
        Assert.False(state.Acknowledge(page, "old"));
        state.MarkConflict(page.Id, "old");
        Assert.False(state.HasConflict);
        Assert.False(state.Matches(page.Id, "new", disposed: true));
        Assert.Equal("new selection", state.Baseline!.Title);
        state.MarkConflict(page.Id, "new");
        Assert.True(state.HasConflict);
        state.Loaded(page, "recovered");
        Assert.False(state.HasConflict);
        state.Clear();
        Assert.False(state.Matches(page.Id, "recovered"));
    }

    /// <summary>Raw invalid dates, spacing, Unicode and opaque future metadata survive both UI cultures unchanged.</summary>
    [Theory]
    [InlineData("it-IT")]
    [InlineData("en-US")]
    public void EnvelopePreservesExactRawFieldsAndCanonicalUtc(string culture)
    {
        PageDto page = Page() with { Version = 19 };
        const string opaque = " { \"schemaVersion\": 99, \"unknown\": \"Ω\" } ";
        EditorDraftRecoveryData draft = Draft(page, culture) with { StudyDataJson = null, StudyBaseJson = opaque };
        DateTimeOffset capture = new(2031, 4, 5, 6, 7, 8, TimeSpan.FromHours(2));
        byte[] bytes = EditorDraftRecoveryEnvelope.Serialize(draft, capture);
        using JsonDocument document = JsonDocument.Parse(bytes);
        JsonElement root = document.RootElement;
        Assert.Equal(4, root.EnumerateObject().Count());
        Assert.Equal("studydesk-editor-draft-recovery", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("formatVersion").GetInt32());
        Assert.Equal("2031-04-05T04:07:08.0000000+00:00", root.GetProperty("capturedAtUtc").GetString());
        JsonElement saved = root.GetProperty("draft");
        Assert.Equal(page.Id.ToString("D"), saved.GetProperty("pageId").GetString());
        Assert.False(saved.TryGetProperty("sessionId", out _));
        Assert.Equal(draft.RawTitle, saved.GetProperty("rawTitle").GetString());
        Assert.Equal(draft.ContentJson, saved.GetProperty("contentJson").GetString());
        Assert.Equal(" 31/02/2031 ? ", saved.GetProperty("rawNextReviewText").GetString());
        Assert.Equal(culture, saved.GetProperty("culture").GetString());
        Assert.Equal(opaque, saved.GetProperty("studyBaseJson").GetString());
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("studyDataJson").ValueKind);
        Assert.Equal(19, saved.GetProperty("baseline").GetProperty("version").GetInt64());
        Assert.Equal(page.ContentJson, saved.GetProperty("baseline").GetProperty("contentJson").GetString());
        Assert.Equal(7, saved.GetProperty("revision").GetInt64());
        Assert.Equal(2, saved.GetProperty("savedStudyRevision").GetInt64());
    }

    /// <summary>The bound applies to escaped UTF-8 bytes, before a recovery destination can be created.</summary>
    [Fact]
    public void OversizedExactEnvelopeIsRejectedWithoutTruncatingInput()
    {
        EditorDraftRecoveryData draft = Draft(Page(), "it-IT") with { RawTitle = new string('Ω', EditorDraftRecoveryEnvelope.MaximumBytes) };
        Assert.Throws<InvalidDataException>(() => EditorDraftRecoveryEnvelope.Serialize(draft, DateTimeOffset.UtcNow));
        Assert.Equal(EditorDraftRecoveryEnvelope.MaximumBytes, draft.RawTitle.Length);
    }

    /// <summary>Oversized native strings fail before JSON allocation or file creation and remain untouched.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OversizedRawTitleOrDateIsRejectedBeforeCopy(bool date)
    {
        using RecoveryDirectory directory = new();
        EditorDraftRecoveryData original = Draft(Page(), "it-IT");
        _ = EditorDraftRecoveryEnvelope.Serialize(original, DateTimeOffset.UtcNow);
        string raw = new('x', EditorDraftRecoveryEnvelope.MaximumBytes + 1);
        EditorDraftRecoveryData draft = date ? original with { RawNextReviewText = raw } : original with { RawTitle = raw };
        long before = GC.GetAllocatedBytesForCurrentThread();
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => EditorDraftRecoveryEnvelope.Serialize(draft, DateTimeOffset.UtcNow));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 256 * 1024, "Oversized input must be rejected before allocating an encoded envelope.");
        Assert.Null(error.InnerException);
        Assert.Same(raw, date ? draft.RawNextReviewText : draft.RawTitle);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            byte[] bytes = EditorDraftRecoveryEnvelope.Serialize(draft, DateTimeOffset.UtcNow);
            await EditorDraftRecoveryFileWriter.WriteNewAsync(directory.PathValue, draft.PageId, bytes);
        });
        Assert.Empty(Directory.GetFileSystemEntries(directory.PathValue));
    }

    /// <summary>Individually bounded fields cannot combine into an unbounded intermediate JSON document.</summary>
    [Fact]
    public void AggregateInputBoundIncludesOriginalAndDraftContent()
    {
        EditorDraftRecoveryData original = Draft(Page(), "it-IT");
        _ = EditorDraftRecoveryEnvelope.Serialize(original, DateTimeOffset.UtcNow);
        string half = new('a', EditorDraftRecoveryEnvelope.MaximumBytes / 2);
        EditorDraftRecoveryData draft = original with { Baseline = original.Baseline with { ContentJson = half }, ContentJson = half };
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => EditorDraftRecoveryEnvelope.Serialize(draft, DateTimeOffset.UtcNow));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 256 * 1024,
            "The aggregate raw bound must be checked before allocating an encoded envelope.");
        Assert.Same(half, draft.Baseline.ContentJson);
        Assert.Same(half, draft.ContentJson);
    }

    /// <summary>Escaping can exceed the output bound even when all raw input fits; no partial JSON reaches a file.</summary>
    [Fact]
    public async Task EscapingBeyondOutputLimitCreatesNoFileOrTruncatedDraft()
    {
        using RecoveryDirectory directory = new();
        string raw = new('<', EditorDraftRecoveryEnvelope.MaximumBytes / 3);
        EditorDraftRecoveryData draft = Draft(Page(), "it-IT") with { RawTitle = raw };
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            byte[] bytes = EditorDraftRecoveryEnvelope.Serialize(draft, DateTimeOffset.UtcNow);
            await EditorDraftRecoveryFileWriter.WriteNewAsync(directory.PathValue, draft.PageId, bytes);
        });
        Assert.Same(raw, draft.RawTitle);
        Assert.Empty(Directory.GetFileSystemEntries(directory.PathValue));
    }

    /// <summary>The actual backing allocation is capped, including non-power-of-two growth and refused sync/async writes.</summary>
    [Fact]
    public async Task BoundedBufferCannotGrowBeyondItsLimit()
    {
        using BoundedRecoveryBuffer buffer = new(513);
        byte[] prefix = new byte[512];
        Array.Fill(prefix, (byte)42);
        buffer.Write(prefix, 0, 256);
        Assert.InRange(buffer.Capacity, 256, 513);
        await buffer.WriteAsync(prefix.AsMemory(256));
        Assert.InRange(buffer.Capacity, 512, 513);
        buffer.WriteByte(7);
        Assert.Equal(513, buffer.Length);
        Assert.Equal(513, buffer.Capacity);
        Assert.Throws<InvalidDataException>(() => buffer.WriteByte(8));
        await Assert.ThrowsAsync<InvalidDataException>(async () => await buffer.WriteAsync(new byte[] { 9 }));
        Assert.Equal(513, buffer.Length);
        Assert.Equal(513, buffer.Capacity);
        Assert.Equal(prefix, buffer.ToArray()[..512]);
        Assert.Equal(7, buffer.ToArray()[512]);
    }

    /// <summary>An emoji crossing the 256-character boundary survives exactly even in an envelope at the byte limit.</summary>
    [Fact]
    public void SurrogatePairBoundaryRoundTripsAtExactOutputLimit()
    {
        DateTimeOffset capture = new(2031, 4, 5, 6, 7, 8, TimeSpan.FromHours(2));
        string prefix = new string('a', 255) + "🩺";
        EditorDraftRecoveryData small = Draft(Page(), "it-IT") with { RawTitle = prefix };
        int overhead = EditorDraftRecoveryEnvelope.Serialize(small, capture).Length;
        EditorDraftRecoveryData draft = small with { RawTitle = prefix + new string('a', EditorDraftRecoveryEnvelope.MaximumBytes - overhead) };
        byte[] bytes = EditorDraftRecoveryEnvelope.Serialize(draft, capture);
        Assert.Equal(EditorDraftRecoveryEnvelope.MaximumBytes, bytes.Length);
        using JsonDocument document = JsonDocument.Parse(bytes);
        Assert.Equal(draft.RawTitle, document.RootElement.GetProperty("draft").GetProperty("rawTitle").GetString());
        Assert.Equal("2031-04-05T04:07:08.0000000+00:00", document.RootElement.GetProperty("capturedAtUtc").GetString());
        Assert.Throws<InvalidDataException>(() => EditorDraftRecoveryEnvelope.Serialize(draft with { RawTitle = draft.RawTitle + "a" }, capture));
    }

    /// <summary>Invalid UTF-16 is retained and rejected explicitly rather than silently replaced during JSON encoding.</summary>
    [Theory]
    [InlineData("title")]
    [InlineData("date")]
    [InlineData("metadata")]
    [InlineData("baseline")]
    public void UnpairedSurrogatesAreRejectedWithoutReplacement(string field)
    {
        string raw = "private sentinel " + '\uD800';
        EditorDraftRecoveryData original = Draft(Page(), "it-IT");
        EditorDraftRecoveryData draft = field switch
        {
            "date" => original with { RawNextReviewText = raw },
            "metadata" => original with { StudyBaseJson = raw },
            "baseline" => original with { Baseline = original.Baseline with { ContentJson = raw } },
            _ => original with { RawTitle = raw },
        };
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => EditorDraftRecoveryEnvelope.Serialize(draft, DateTimeOffset.UtcNow));
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("private sentinel", error.Message, StringComparison.Ordinal);
        Assert.Equal('\uD800', raw[^1]);
    }

    /// <summary>Real private files retain exact bytes and CreateNew never replaces an earlier recovery file.</summary>
    [Fact]
    public async Task PrivateWriterPreservesBytesAndRejectsExistingDestination()
    {
        using RecoveryDirectory directory = new();
        PageDto page = Page();
        byte[] bytes = EditorDraftRecoveryEnvelope.Serialize(Draft(page, "it-IT"), DateTimeOffset.UtcNow);
        Guid nonce = Guid.NewGuid();
        using MemoryStream source = new(bytes, writable: false);
        string path = await EditorDraftRecoveryFileWriter.WriteNewAsync(directory.PathValue, page.Id, nonce, source, bytes.Length);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        PrivateDirectoryPolicy.ValidateExistingFile(path);
        using MemoryStream other = new("different"u8.ToArray(), writable: false);
        EditorDraftRecoveryWriteException error = await Assert.ThrowsAsync<EditorDraftRecoveryWriteException>(() =>
            EditorDraftRecoveryFileWriter.WriteNewAsync(directory.PathValue, page.Id, nonce, other, other.Length));
        Assert.False(error.FileCreated);
        Assert.Equal(path, error.RecoveryPath);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Equal(page.Id.ToString("N") + "-" + nonce.ToString("N") + ".json", Path.GetFileName(path));
    }

    /// <summary>A real partial copy remains a reported failure and cannot overwrite unrelated database/config files.</summary>
    [Fact]
    public async Task CopyFailureKeepsPartialFileAndAllExistingData()
    {
        using RecoveryDirectory directory = new();
        string database = Path.Combine(directory.PathValue, "workspace.sqlite3");
        string configuration = Path.Combine(directory.PathValue, "desktop-settings.json");
        await File.WriteAllTextAsync(database, "synthetic database sentinel");
        await File.WriteAllTextAsync(configuration, "synthetic configuration sentinel");
        using FailingSource source = new();
        EditorDraftRecoveryWriteException error = await Assert.ThrowsAsync<EditorDraftRecoveryWriteException>(() =>
            EditorDraftRecoveryFileWriter.WriteNewAsync(directory.PathValue, Guid.NewGuid(), Guid.NewGuid(), source, 6));
        Assert.True(error.FileCreated);
        Assert.Equal("abc"u8.ToArray(), await File.ReadAllBytesAsync(error.RecoveryPath));
        Assert.Equal("synthetic database sentinel", await File.ReadAllTextAsync(database));
        Assert.Equal("synthetic configuration sentinel", await File.ReadAllTextAsync(configuration));
        Assert.IsType<IOException>(error.InnerException);
    }

    /// <summary>Invalid lengths and cancellation are rejected before even creating the private recovery directory.</summary>
    [Fact]
    public async Task InvalidOrCancelledCopyCreatesNoOutput()
    {
        using RecoveryDirectory directory = new();
        using MemoryStream source = new([1], writable: false);
        await Assert.ThrowsAsync<ArgumentException>(() => EditorDraftRecoveryFileWriter.WriteNewAsync(
            directory.PathValue, Guid.NewGuid(), Guid.NewGuid(), source, EditorDraftRecoveryEnvelope.MaximumBytes + 1L));
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => EditorDraftRecoveryFileWriter.WriteNewAsync(
            directory.PathValue, Guid.NewGuid(), [1], cancelled.Token));
        Assert.False(Directory.Exists(Path.Combine(directory.PathValue, "recovery")));
    }

    /// <summary>Missing, folder, future and unavailable-space records have no automatic recreation/reload path.</summary>
    [Fact]
    public void RecoverySelectionRequiresAccessibleDocumentButAllowsReadOnlyTrash()
    {
        PageDto page = Page();
        SpaceDto space = new(page.SpaceId, "Synthetic", 1, false, DateTimeOffset.UtcNow);
        Assert.True(EditorDraftRecoverySelection.CanReload(page, [space]));
        Assert.True(EditorDraftRecoverySelection.CanReload(page with { IsTrashed = true }, [space]));
        Assert.False(EditorDraftRecoverySelection.CanReload(null, [space]));
        Assert.False(EditorDraftRecoverySelection.CanReload(page with { ItemKind = PageItemKinds.Folder }, [space]));
        Assert.False(EditorDraftRecoverySelection.CanReload(page with { ItemKind = "future" }, [space]));
        Assert.False(EditorDraftRecoverySelection.CanReload(page, [space with { IsTrashed = true }]));
        Assert.False(EditorDraftRecoverySelection.CanReload(page, []));
    }

    /// <summary>Only the exact current selection/channel and a nondecreasing counter can supply recovery content.</summary>
    [Theory]
    [InlineData("channel")]
    [InlineData("pageId")]
    [InlineData("sessionId")]
    [InlineData("sequence")]
    [InlineData("counterType")]
    [InlineData("content")]
    [InlineData("root")]
    public void SnapshotSelectionRejectsStaleOrMalformedEnvelopes(string changed)
    {
        Guid id = Guid.NewGuid();
        Dictionary<string, object?> snapshot = new()
        {
            ["channel"] = "channel",
            ["pageId"] = id,
            ["sessionId"] = "session",
            ["sequence"] = 4,
            ["content"] = JsonSerializer.Deserialize<JsonElement>(BodyC),
        };
        using JsonDocument original = JsonDocument.Parse(JsonSerializer.Serialize(snapshot));
        Assert.True(EditorSnapshotSelection.TryRead(original.RootElement, "channel", id, "session", 4, out long sequence, out string content));
        Assert.Equal(4, sequence);
        Assert.Equal(original.RootElement.GetProperty("content").GetRawText(), content);
        switch (changed)
        {
            case "channel": snapshot["channel"] = "old"; break;
            case "pageId": snapshot["pageId"] = Guid.NewGuid(); break;
            case "sessionId": snapshot["sessionId"] = "old"; break;
            case "sequence": snapshot["sequence"] = 3; break;
            case "counterType": snapshot["sequence"] = "4"; break;
            case "content": snapshot["content"] = "not an object"; break;
        }
        using JsonDocument stale = JsonDocument.Parse(changed == "root" ? "null" : JsonSerializer.Serialize(snapshot));
        Assert.False(EditorSnapshotSelection.TryRead(stale.RootElement, "channel", id, "session", 4, out _, out _));
    }

    private static PageDto Page() => new(Guid.NewGuid(), Guid.NewGuid(), null, "A", BodyA, 1, false, DateTimeOffset.UtcNow);
    private static EditorDraftRecoveryData Draft(PageDto page, string culture) =>
        new(page.Id, EditorDraftBaseline.From(page), "  Ω raw title  ", " \n" + BodyC + "\n", "{\"raw\":\"metadata\"}",
            "{}", " 31/02/2031 ? ", culture, 7, 1, 4, 2);

    private sealed class RecoveryDirectory : IDisposable
    {
        private readonly string owner = Path.Combine(Path.GetTempPath(), "StudyDesk.Recovery.Ui.Tests");
        internal string PathValue { get; }
        internal RecoveryDirectory() { PathValue = Path.Combine(owner, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(PathValue); }
        public void Dispose()
        {
            string path = Path.GetFullPath(PathValue);
            if (!path.StartsWith(Path.GetFullPath(owner) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            { throw new InvalidOperationException("The synthetic recovery cleanup escaped its owner."); }
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class FailingSource : Stream
    {
        private bool emitted;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (emitted) { throw new IOException("Synthetic read failure after a real partial write."); }
            "abc"u8.CopyTo(buffer.Span);
            emitted = true;
            return ValueTask.FromResult(3);
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
