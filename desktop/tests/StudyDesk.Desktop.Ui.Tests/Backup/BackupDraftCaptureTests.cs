using System.Text.Json;
using StudyDesk.Backup;
using StudyDesk.Desktop.Backup;
using StudyDesk.Desktop.Recovery;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.Backup;

/// <summary>Exercises actual backup capture and save-reservation helpers without creating native windows or source files.</summary>
public sealed class BackupDraftCaptureTests
{
    /// <summary>An empty workspace supplies an explicit captured empty list, rather than claiming unavailable drafts.</summary>
    [Fact]
    public void NoRetainedEditorProducesExplicitEmptyCapture()
    {
        string json = BackupDraftCapturePolicy.CreateJson(null, DateTimeOffset.UtcNow);
        using JsonDocument document = JsonDocument.Parse(json);
        Assert.Equal(2, document.RootElement.EnumerateObject().Count());
        Assert.Equal(1, document.RootElement.GetProperty("formatVersion").GetInt32());
        Assert.Equal(0, document.RootElement.GetProperty("drafts").GetArrayLength());
        Assert.IsType<BackupDraftCapture>(BackupDraftCapturePolicy.Capture(null, DateTimeOffset.UtcNow));
    }

    /// <summary>Invalid raw date/title input and opaque metadata are embedded as an inert object, never normalized into a PageDto.</summary>
    [Theory]
    [InlineData("it-IT")]
    [InlineData("en-US")]
    public void ExactDraftObjectPreservesRawInputAndExcludesTransientBridgeState(string culture)
    {
        EditorDraftRecoveryData draft = Draft(culture);
        DateTimeOffset capture = new(2031, 4, 5, 6, 7, 8, TimeSpan.FromHours(2));
        string json = BackupDraftCapturePolicy.CreateJson(draft, capture);
        Assert.IsType<BackupDraftCapture>(BackupDraftCapture.FromJson(json));
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement envelope = document.RootElement.GetProperty("drafts")[0];
        Assert.Equal(JsonValueKind.Object, envelope.ValueKind);
        Assert.Equal("studydesk-editor-draft-recovery", envelope.GetProperty("format").GetString());
        Assert.Equal("2031-04-05T04:07:08.0000000+00:00", envelope.GetProperty("capturedAtUtc").GetString());
        JsonElement saved = envelope.GetProperty("draft");
        Assert.True(string.IsNullOrWhiteSpace(draft.RawTitle));
        Assert.Equal(draft.RawTitle, saved.GetProperty("rawTitle").GetString());
        Assert.Equal(draft.RawNextReviewText, saved.GetProperty("rawNextReviewText").GetString());
        Assert.Equal(draft.ContentJson, saved.GetProperty("contentJson").GetString());
        Assert.Equal(draft.StudyBaseJson, saved.GetProperty("studyBaseJson").GetString());
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("studyDataJson").ValueKind);
        Assert.Equal(draft.Revision, saved.GetProperty("revision").GetInt64());
        Assert.Equal(draft.SavedRevision, saved.GetProperty("savedRevision").GetInt64());
        Assert.False(saved.TryGetProperty("sessionId", out _));
        Assert.False(saved.TryGetProperty("token", out _));
        Assert.Equal(12, saved.EnumerateObject().Count());
        Assert.Equal(7, saved.GetProperty("baseline").EnumerateObject().Count());
    }

    /// <summary>A failed bounded capture remains a failure for the caller's deliberate persisted-only fallback.</summary>
    [Fact]
    public void OversizedCaptureDoesNotBecomeAnEmptyOrTruncatedSuccess()
    {
        string raw = new('x', EditorDraftRecoveryEnvelope.MaximumBytes + 1);
        EditorDraftRecoveryData draft = Draft("it-IT") with { RawNextReviewText = raw };
        Assert.Throws<System.IO.InvalidDataException>(() => BackupDraftCapturePolicy.Capture(draft, DateTimeOffset.UtcNow));
        Assert.Same(raw, draft.RawNextReviewText);
    }

    /// <summary>A waiter already queued before backup cannot write or acknowledge after reservation begins.</summary>
    [Fact]
    public async Task QueuedSaveIsRejectedAndReleasesGateWithoutWriteOrAcknowledgement()
    {
        using SemaphoreSlim gate = new(0, 1);
        bool reserved = false;
        bool wrote = false;
        bool acknowledged = false;
        Task waiter = WriteAfterWaitAsync();
        reserved = true;
        gate.Release();
        await Assert.ThrowsAsync<OperationCanceledException>(() => waiter);
        Assert.False(wrote);
        Assert.False(acknowledged);
        Assert.Equal(1, gate.CurrentCount);

        async Task WriteAfterWaitAsync()
        {
            await BackupDraftCapturePolicy.WaitForSaveAsync(gate, () => reserved);
            try { wrote = true; acknowledged = true; }
            finally { gate.Release(); }
        }
    }

    /// <summary>A new save is rejected before taking the gate; releasing backup allows normal saves again.</summary>
    [Fact]
    public async Task NewSaveCannotAcquireDuringReservationAndCanResumeAfterRelease()
    {
        using SemaphoreSlim gate = new(1, 1);
        bool reserved = true;
        await Assert.ThrowsAsync<OperationCanceledException>(() => BackupDraftCapturePolicy.WaitForSaveAsync(gate, () => reserved));
        Assert.Equal(1, gate.CurrentCount);
        reserved = false;
        await BackupDraftCapturePolicy.WaitForSaveAsync(gate, () => reserved);
        Assert.Equal(0, gate.CurrentCount);
        gate.Release();
    }

    /// <summary>A page or session change after capture cannot publish a capture into another retained editor.</summary>
    [Fact]
    public void SelectionGuardIncludesEmptyWorkspaceAndReopenedSamePage()
    {
        Guid page = Guid.NewGuid();
        Assert.True(BackupDraftCapturePolicy.IsSelectionCurrent(null, string.Empty, null, string.Empty));
        Assert.True(BackupDraftCapturePolicy.IsSelectionCurrent(page, "session", page, "session"));
        Assert.False(BackupDraftCapturePolicy.IsSelectionCurrent(page, "old", page, "new"));
        Assert.False(BackupDraftCapturePolicy.IsSelectionCurrent(page, "session", Guid.NewGuid(), "session"));
        Assert.False(BackupDraftCapturePolicy.IsSelectionCurrent(null, string.Empty, page, "session"));
    }

    /// <summary>Closing backup preserves a paused timer and never starts autosave against conflict or a closing editor.</summary>
    [Theory]
    [InlineData(false, true, false, false, false, false)]
    [InlineData(true, false, false, false, false, false)]
    [InlineData(true, true, true, false, false, false)]
    [InlineData(true, true, false, true, false, false)]
    [InlineData(true, true, false, false, true, false)]
    [InlineData(true, true, false, false, false, true)]
    public void AutosaveResumeRequiresItsPreviousEnabledStateAndSafeLifecycle(bool wasEnabled, bool ready,
        bool conflict, bool closing, bool disposed, bool expected)
    {
        Assert.Equal(expected, BackupDraftCapturePolicy.ShouldResumeAutosave(wasEnabled, ready, conflict, closing, disposed));
    }

    private static EditorDraftRecoveryData Draft(string culture) => new(Guid.NewGuid(),
        new(Guid.NewGuid(), null, "Original", "{\"type\":\"doc\",\"content\":[]}", "note", false, 9),
        "  \t  ", " {\"type\":\"doc\",\"content\":[]} ", null,
        " {\"schemaVersion\":99,\"opaque\":true} ", " 31/02/2031 ? ", culture, 7, 2, 4, 1);
}
