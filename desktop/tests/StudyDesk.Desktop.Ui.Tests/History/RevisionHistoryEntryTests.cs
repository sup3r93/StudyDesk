using StudyDesk.Contracts;
using StudyDesk.Desktop.Backup;
using StudyDesk.Desktop.History;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.History;

/// <summary>Checks history access and scheduling reservations without constructing a Window or touching native editor input.</summary>
public sealed class RevisionHistoryEntryTests
{
    /// <summary>All real document kinds and trash remain consultable, but folders, future kinds and invisible spaces do not.</summary>
    [Fact]
    public void EntryRequiresKnownDocumentInVisibleSpace()
    {
        PageDto page = Page();
        SpaceDto space = new(page.SpaceId, "Visible", 1, false, DateTimeOffset.UtcNow);
        foreach (string kind in new[] { PageItemKinds.Note, PageItemKinds.Page, PageItemKinds.Procedure, PageItemKinds.Diagram })
        {
            Assert.True(RevisionHistoryEntryPolicy.CanReadPage(page with { ItemKind = kind }, [space]));
        }
        Assert.True(RevisionHistoryEntryPolicy.CanReadPage(page with { IsTrashed = true }, [space]));
        Assert.False(RevisionHistoryEntryPolicy.CanReadPage(null, [space]));
        Assert.False(RevisionHistoryEntryPolicy.CanReadPage(page with { ItemKind = PageItemKinds.Folder }, [space]));
        Assert.False(RevisionHistoryEntryPolicy.CanReadPage(page with { ItemKind = "future" }, [space]));
        Assert.False(RevisionHistoryEntryPolicy.CanReadPage(page, [space with { IsTrashed = true }]));
        Assert.False(RevisionHistoryEntryPolicy.CanReadPage(page, []));
    }

    /// <summary>The entry policy neither parses nor normalizes draft-shaped text or unsupported metadata when reading history.</summary>
    [Fact]
    public void ConsultationDoesNotRequireValidTitleBodyOrStudyInput()
    {
        const string title = " \t ";
        const string body = " { future document input ";
        const string study = "{\"progress\":{\"nextReviewDate\":\"31/02/2031 ?\"},\"future\":true}";
        PageDto page = Page() with { Title = title, ContentJson = body, StudyDataJson = study };
        SpaceDto space = new(page.SpaceId, "Visible", 1, false, DateTimeOffset.UtcNow);
        Assert.True(RevisionHistoryEntryPolicy.CanReadPage(page, [space]));
        Assert.Same(title, page.Title);
        Assert.Same(body, page.ContentJson);
        Assert.Same(study, page.StudyDataJson);
    }

    /// <summary>A save queued before history opens must not write or acknowledge after the history reservation starts.</summary>
    [Fact]
    public async Task QueuedSaveCannotRunDuringHistoryAndGateIsReleasedOnce()
    {
        using SemaphoreSlim gate = new(0, 1);
        bool historyReserved = false;
        bool wrote = false;
        bool acknowledged = false;
        Task waiter = WriteAfterWaitAsync();
        historyReserved = true;
        gate.Release();
        await Assert.ThrowsAsync<OperationCanceledException>(() => waiter);
        Assert.False(wrote);
        Assert.False(acknowledged);
        Assert.Equal(1, gate.CurrentCount);

        async Task WriteAfterWaitAsync()
        {
            await BackupDraftCapturePolicy.WaitForSaveAsync(gate,
                () => RevisionHistoryEntryPolicy.IsSaveReserved(false, historyReserved));
            try { wrote = true; acknowledged = true; }
            finally { gate.Release(); }
        }
    }

    /// <summary>Ending history cannot release an independent backup reservation; idle saves remain possible afterwards.</summary>
    [Fact]
    public async Task SaveReservationIncludesBothBackupAndHistory()
    {
        using SemaphoreSlim gate = new(1, 1);
        await Assert.ThrowsAsync<OperationCanceledException>(() => BackupDraftCapturePolicy.WaitForSaveAsync(gate,
            () => RevisionHistoryEntryPolicy.IsSaveReserved(true, false)));
        await Assert.ThrowsAsync<OperationCanceledException>(() => BackupDraftCapturePolicy.WaitForSaveAsync(gate,
            () => RevisionHistoryEntryPolicy.IsSaveReserved(false, true)));
        Assert.Equal(1, gate.CurrentCount);
        await BackupDraftCapturePolicy.WaitForSaveAsync(gate,
            () => RevisionHistoryEntryPolicy.IsSaveReserved(false, false));
        Assert.Equal(0, gate.CurrentCount);
        gate.Release();
    }

    /// <summary>The same page reopened in another session is not the origin that requested the history dialog.</summary>
    [Fact]
    public void SelectionGuardRejectsChangedPageOrEditorLifetime()
    {
        Guid page = Guid.NewGuid();
        Assert.True(RevisionHistoryEntryPolicy.MatchesSelection(page, "session", page, "session"));
        Assert.False(RevisionHistoryEntryPolicy.MatchesSelection(page, "old", page, "new"));
        Assert.False(RevisionHistoryEntryPolicy.MatchesSelection(page, "session", Guid.NewGuid(), "session"));
        Assert.False(RevisionHistoryEntryPolicy.MatchesSelection(page, "session", null, string.Empty));
    }

    /// <summary>A readonly consultation preserves a paused timer and never resumes saving on conflict or shutdown.</summary>
    [Theory]
    [InlineData(false, true, false, false, false, false)]
    [InlineData(true, false, false, false, false, false)]
    [InlineData(true, true, true, false, false, false)]
    [InlineData(true, true, false, true, false, false)]
    [InlineData(true, true, false, false, true, false)]
    [InlineData(true, true, false, false, false, true)]
    public void ResumeRequiresPreviouslyRunningTimerAndSafeEditor(bool wasEnabled, bool initialized,
        bool conflict, bool closing, bool disposed, bool expected)
    {
        Assert.Equal(expected, RevisionHistoryEntryPolicy.ShouldResumeAutosave(wasEnabled, initialized, conflict, closing, disposed));
    }

    private static PageDto Page() => new(Guid.NewGuid(), Guid.NewGuid(), null, "Note", "{\"type\":\"doc\",\"content\":[]}",
        7, false, DateTimeOffset.UtcNow);
}
