using System.IO;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Desktop.History;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.History;

/// <summary>Checks pure pagination, stale-result rejection and store-lifetime drain without creating a Window or using storage.</summary>
public sealed class RevisionHistoryStateTests
{
    private static readonly long[] OlderVersions = [7, 6];
    private static readonly DateTimeOffset Recorded = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static PageRevisionPage Page(long? cursor, params long[] versions) => new(versions.Select(version => new PageRevisionSummary(version, Recorded)).ToArray(), cursor);

    /// <summary>Older navigation replaces one bounded page and refresh returns to the newest cursor without claiming a total count.</summary>
    [Fact]
    public void CursorPagesReplaceRatherThanAccumulate()
    {
        RevisionHistoryState state = new(Guid.NewGuid());
        RevisionListRequest latest = state.Refresh();
        Assert.Null(latest.BeforeVersion); Assert.True(state.IsLoadingList);
        Assert.True(state.CompleteList(latest, Page(8, 10, 9, 8))); state.WorkerFinished();
        Assert.Equal(3, state.Items.Count); Assert.Equal(8, state.NextBeforeVersion);
        RevisionListRequest older = state.Previous(); Assert.Equal(8, older.BeforeVersion);
        Assert.True(state.CompleteList(older, Page(null, 7, 6))); state.WorkerFinished();
        Assert.Equal(OlderVersions, state.Items.Select(item => item.Version)); Assert.Null(state.NextBeforeVersion);
        Assert.Throws<InvalidOperationException>(() => state.Previous());
        Assert.Throws<NotSupportedException>(() => ((IList<PageRevisionSummary>)state.Items)[0] = new PageRevisionSummary(999, Recorded));
        RevisionListRequest refreshed = state.Refresh(); Assert.Null(refreshed.BeforeVersion); Assert.Empty(state.Items);
        Assert.True(state.CompleteList(refreshed, Page(null))); state.WorkerFinished();
        Assert.False(state.ListFailed); Assert.False(state.IsLoadingList); Assert.Empty(state.Items);
    }

    /// <summary>Errors retain an explicit retry cursor; a failure is not presented as an empty successful page.</summary>
    [Fact]
    public void ErrorRetryAndEmptyHaveDifferentStates()
    {
        RevisionHistoryState state = new(Guid.NewGuid());
        RevisionListRequest first = state.Refresh(); state.CompleteList(first, Page(4, 5, 4)); state.WorkerFinished();
        RevisionListRequest older = state.Previous(); Assert.True(state.FailList(older)); state.WorkerFinished();
        Assert.True(state.ListFailed); Assert.Equal(2, state.Items.Count);
        RevisionListRequest retry = state.RetryList(); Assert.Equal(4, retry.BeforeVersion); Assert.False(state.ListFailed);
        state.CompleteList(retry, Page(null)); state.WorkerFinished();
        Assert.Empty(state.Items); Assert.False(state.ListFailed);
    }

    /// <summary>A refreshed page and a rapid new selection survive completions and failures from cancelled older tasks.</summary>
    [Fact]
    public void LateListAndDetailResultsCannotReplaceNewerSelection()
    {
        RevisionHistoryState state = new(Guid.NewGuid());
        RevisionListRequest first = state.Refresh(), newer = state.Refresh();
        Assert.False(state.CompleteList(first, Page(null, 99))); Assert.False(state.FailList(first)); state.WorkerFinished();
        state.CompleteList(newer, Page(null, 10, 9)); state.WorkerFinished();
        RevisionDetailRequest ten = state.Select(10), nine = state.Select(9);
        RevisionHistoryPreview preview = RevisionHistoryPreview.Available("Chosen", "Saved text", false, false, []);
        Assert.True(state.CompleteDetail(nine, preview)); state.WorkerFinished();
        Assert.False(state.CompleteDetail(ten, RevisionHistoryPreview.Unavailable())); Assert.False(state.FailDetail(ten)); state.WorkerFinished();
        Assert.Equal(9, state.SelectedVersion); Assert.Same(preview, state.Preview); Assert.Equal(RevisionDetailState.Ready, state.DetailState);
        RevisionListRequest refresh = state.Refresh(); Assert.Null(state.SelectedVersion); Assert.Null(state.Preview);
        Assert.False(state.CompleteDetail(nine, preview)); state.CompleteList(refresh, Page(null, 11)); state.WorkerFinished();
    }

    /// <summary>Closing holds the store reservation until every old/new worker has finished, without accepting late content or new commands.</summary>
    [Fact]
    public void ClosureDrainsAllCancelledWorkersBeforeStoreMayBeReleased()
    {
        RevisionHistoryState state = new(Guid.NewGuid());
        RevisionListRequest list = state.Refresh(); state.CompleteList(list, Page(null, 3, 2)); state.WorkerFinished();
        RevisionDetailRequest old = state.Select(3), current = state.Select(2);
        Assert.Equal(2, state.ActiveWorkers); Assert.False(state.RequestClose()); Assert.True(state.IsClosing); Assert.False(state.IsClosed);
        Assert.Throws<InvalidOperationException>(() => state.FinishClose()); Assert.Throws<InvalidOperationException>(() => state.Refresh());
        Assert.Throws<InvalidOperationException>(() => state.Select(2));
        Assert.False(state.CompleteDetail(current, RevisionHistoryPreview.Unavailable())); Assert.False(state.WorkerFinished());
        Assert.False(state.FailDetail(old)); Assert.True(state.WorkerFinished());
        state.FinishClose(); Assert.True(state.IsClosed); Assert.Equal(0, state.ActiveWorkers); Assert.Null(state.Preview);
    }

    /// <summary>Wrong page identities and malformed cursor/order/count contracts fail closed before replacing the displayed list.</summary>
    [Fact]
    public void InvalidPagesAndForeignRequestsAreRejected()
    {
        RevisionHistoryState state = new(Guid.NewGuid()); RevisionListRequest request = state.Refresh();
        Assert.False(state.CompleteList(request with { PageId = Guid.NewGuid() }, Page(null, 5)));
        Assert.Throws<InvalidDataException>(() => state.CompleteList(request, Page(null, 4, 5)));
        Assert.Throws<InvalidDataException>(() => state.CompleteList(request, Page(3, 5, 4)));
        Assert.Throws<InvalidDataException>(() => state.CompleteList(request, Page(null, Enumerable.Range(1, 51).Reverse().Select(index => (long)index).ToArray())));
        Assert.Empty(state.Items); state.FailList(request); state.WorkerFinished();
        Assert.Throws<ArgumentException>(() => new RevisionHistoryState(Guid.Empty));
    }

    /// <summary>Missing, unsupported and transient-error detail responses remain distinct.</summary>
    [Fact]
    public void MissingUnavailableAndErrorDetailsRemainDistinct()
    {
        RevisionHistoryState state = new(Guid.NewGuid()); RevisionListRequest list = state.Refresh(); state.CompleteList(list, Page(null, 2)); state.WorkerFinished();
        RevisionDetailRequest missing = state.Select(2); state.CompleteDetail(missing, null); state.WorkerFinished(); Assert.Equal(RevisionDetailState.Missing, state.DetailState);
        RevisionDetailRequest future = state.Select(2); state.CompleteDetail(future, RevisionHistoryPreview.Unavailable()); state.WorkerFinished(); Assert.Equal(RevisionDetailState.Unavailable, state.DetailState);
        RevisionDetailRequest failed = state.Select(2); state.FailDetail(failed); state.WorkerFinished(); Assert.Equal(RevisionDetailState.Error, state.DetailState);
    }
}
