using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Study;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks actual offline dashboard projections without opening WPF or touching the database.</summary>
public sealed class DashboardSummaryTests
{
    private static readonly DateTimeOffset Updated = new(2030, 1, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2030, 1, 2);

    /// <summary>Only active authorized spaces contribute notes, while trash is counted separately.</summary>
    [Fact]
    public void CountsOnlyActiveSpacesAndSeparatesTrash()
    {
        SpaceDto active = Space("Course");
        SpaceDto removed = Space("Removed") with { IsTrashed = true };
        PageDto note = Page(active.Id);
        DashboardSummary summary = DashboardSummary.Create([active, removed],
            [note, Page(active.Id) with { IsTrashed = true }, Page(removed.Id), Page(Guid.NewGuid())], Today);
        Assert.Equal(1, summary.SpaceCount);
        Assert.Equal(1, summary.NoteCount);
        Assert.Equal(1, summary.TrashCount);
        Assert.Equal(note, Assert.Single(summary.RecentPages));
        Assert.Equal(1, Assert.Single(summary.Spaces).NoteCount);
    }

    /// <summary>Due dates and explicit review state are counted once; completion is independently derived.</summary>
    [Fact]
    public void CountsReviewAndCompletionFromSupportedStudyData()
    {
        SpaceDto space = Space("Course");
        PageDto due = WithProgress(Page(space.Id), new() { Status = "in_progress", Percent = 20, NextReviewDate = Today });
        PageDto marked = WithProgress(Page(space.Id), new() { Status = "to_review", Percent = 100, NextReviewDate = Today.AddDays(-1) });
        PageDto completed = WithProgress(Page(space.Id), new() { Status = "completed", Percent = 100, NextReviewDate = Today.AddDays(1) });
        DashboardSummary summary = DashboardSummary.Create([space], [due, marked, completed, Page(space.Id)], Today);
        Assert.Equal(4, summary.NoteCount);
        Assert.Equal(2, summary.ReviewCount);
        Assert.Equal(1, summary.CompletedCount);
    }

    /// <summary>Future or invalid metadata is retained as opaque text and never turned into invented progress.</summary>
    [Theory]
    [InlineData("{\"formatVersion\":2,\"future\":true}")]
    [InlineData("{\"progress\":{\"status\":\"completed\",\"percent\":5}}")]
    public void UnsupportedStudyDataDoesNotInventCountsOrChangeTheOriginal(string original)
    {
        SpaceDto space = Space("Course");
        PageDto page = Page(space.Id) with { StudyDataJson = original };
        DashboardSummary summary = DashboardSummary.Create([space], [page], Today);
        Assert.Equal(1, summary.UnsupportedStudyCount);
        Assert.Equal(0, summary.ReviewCount);
        Assert.Equal(0, summary.CompletedCount);
        Assert.Equal(original, Assert.Single(summary.RecentPages).StudyDataJson);
    }

    /// <summary>A cross-space read overlap never doubles a record or resurrects its older revision.</summary>
    [Fact]
    public void RepeatedPageIdsUseTheLatestVersionOnly()
    {
        SpaceDto first = Space("First");
        SpaceDto second = Space("Second");
        PageDto old = Page(first.Id);
        PageDto latest = old with { SpaceId = second.Id, Version = 2 };
        DashboardSummary summary = DashboardSummary.Create([first, second], [old, latest], Today);
        Assert.Equal(1, summary.NoteCount);
        Assert.Equal(latest, Assert.Single(summary.RecentPages));
        Assert.Equal(0, summary.Spaces.Single(value => value.Space.Id == first.Id).NoteCount);
        Assert.Equal(1, summary.Spaces.Single(value => value.Space.Id == second.Id).NoteCount);
    }

    /// <summary>Home shows a bounded most-recent subset without limiting full library counts.</summary>
    [Fact]
    public void RecentListIsLimitedAndOrderedWithoutTruncatingStatistics()
    {
        SpaceDto space = Space("Course");
        PageDto[] pages = Enumerable.Range(0, 20).Select(index => Page(space.Id) with { UpdatedAt = Updated.AddMinutes(index) }).ToArray();
        DashboardSummary summary = DashboardSummary.Create([space], pages, Today);
        Assert.Equal(20, summary.NoteCount);
        Assert.Equal(8, summary.RecentPages.Count);
        Assert.Equal(pages[19], summary.RecentPages[0]);
        Assert.Equal(pages[12], summary.RecentPages[^1]);
    }

    /// <summary>Cancellation is honored even when the local archive is empty.</summary>
    [Fact]
    public void EmptyProjectionStillHonorsCancellation()
    {
        using CancellationTokenSource request = new();
        request.Cancel();
        Assert.Throws<OperationCanceledException>(() => DashboardSummary.Create([], [], Today, request.Token));
    }

    /// <summary>Creates a real contract shape with no personal or clinical data.</summary>
    private static SpaceDto Space(string title) => new(Guid.NewGuid(), title, 1, false, Updated);

    /// <summary>Creates an inert note contract for pure projection checks.</summary>
    private static PageDto Page(Guid spaceId) => new(Guid.NewGuid(), spaceId, null, "Synthetic note", "{\"type\":\"doc\"}", 1, false, Updated);

    /// <summary>Uses the production codec rather than assuming a serialized progress format.</summary>
    private static PageDto WithProgress(PageDto page, StudyProgressDto progress) => page with { StudyDataJson = StudyDataCodec.Serialize(new() { Progress = progress }) };
}
