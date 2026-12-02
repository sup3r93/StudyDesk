using System.Collections.ObjectModel;
using System.IO;
using StudyDesk.Desktop.Core.Storage;

namespace StudyDesk.Desktop.History;

internal sealed record RevisionListRequest(Guid PageId, long Generation, long? BeforeVersion);
internal sealed record RevisionDetailRequest(Guid PageId, long ListGeneration, long Generation, long Version);
internal enum RevisionDetailState { None, Loading, Ready, Unavailable, Missing, Error }

/// <summary>Owns one bounded page of summaries and rejects late results after refresh, selection changes or closure without touching a document.</summary>
internal sealed class RevisionHistoryState
{
    internal const int PageSize = 50;
    private long listGeneration;
    private long detailGeneration;
    private long? requestedBeforeVersion;
    internal RevisionHistoryState(Guid pageId)
    {
        if (pageId == Guid.Empty) { throw new ArgumentException("A page identity is required.", nameof(pageId)); }
        PageId = pageId;
    }
    internal Guid PageId { get; }
    internal IReadOnlyList<PageRevisionSummary> Items { get; private set; } = Array.Empty<PageRevisionSummary>();
    internal long? NextBeforeVersion { get; private set; }
    internal bool IsLoadingList { get; private set; }
    internal bool ListFailed { get; private set; }
    internal bool IsClosed { get; private set; }
    internal bool IsClosing { get; private set; }
    internal int ActiveWorkers { get; private set; }
    internal long? SelectedVersion { get; private set; }
    internal RevisionDetailState DetailState { get; private set; }
    internal RevisionHistoryPreview? Preview { get; private set; }
    internal RevisionListRequest Refresh() { RequireOpen(); Items = Array.Empty<PageRevisionSummary>(); NextBeforeVersion = null; return BeginList(null); }
    internal RevisionListRequest Previous()
    {
        RequireOpen();
        if (IsLoadingList || !NextBeforeVersion.HasValue) { throw new InvalidOperationException("No older revision page is available."); }
        return BeginList(NextBeforeVersion);
    }
    internal RevisionListRequest RetryList()
    {
        RequireOpen();
        if (!ListFailed) { throw new InvalidOperationException("No revision query is awaiting retry."); }
        return BeginList(requestedBeforeVersion);
    }
    private RevisionListRequest BeginList(long? beforeVersion)
    {
        ActiveWorkers++;
        listGeneration++; requestedBeforeVersion = beforeVersion; IsLoadingList = true; ListFailed = false;
        detailGeneration++; SelectedVersion = null; Preview = null; DetailState = RevisionDetailState.None;
        return new RevisionListRequest(PageId, listGeneration, beforeVersion);
    }
    internal bool CompleteList(RevisionListRequest request, PageRevisionPage page)
    {
        if (!IsCurrent(request)) { return false; }
        if (page.Items.Count > PageSize || page.Items.Any(item => item.Version <= 0 || (request.BeforeVersion.HasValue && item.Version >= request.BeforeVersion.Value))
            || page.Items.Zip(page.Items.Skip(1)).Any(pair => pair.First.Version <= pair.Second.Version)
            || (page.NextBeforeVersion.HasValue && (page.Items.Count == 0 || page.NextBeforeVersion.Value != page.Items[^1].Version)))
        { throw new InvalidDataException("The revision page does not satisfy its bounded cursor contract."); }
        Items = new ReadOnlyCollection<PageRevisionSummary>(page.Items.ToArray());
        NextBeforeVersion = page.NextBeforeVersion; IsLoadingList = false; ListFailed = false;
        return true;
    }
    internal bool FailList(RevisionListRequest request)
    {
        if (!IsCurrent(request)) { return false; }
        IsLoadingList = false; ListFailed = true; return true;
    }
    internal RevisionDetailRequest Select(long version)
    {
        RequireOpen();
        if (IsLoadingList || !Items.Any(item => item.Version == version)) { throw new InvalidOperationException("The revision is not in the displayed page."); }
        ActiveWorkers++;
        SelectedVersion = version; detailGeneration++; Preview = null; DetailState = RevisionDetailState.Loading;
        return new RevisionDetailRequest(PageId, listGeneration, detailGeneration, version);
    }
    internal bool CompleteDetail(RevisionDetailRequest request, RevisionHistoryPreview? preview)
    {
        if (!IsCurrent(request)) { return false; }
        Preview = preview;
        DetailState = preview is null ? RevisionDetailState.Missing : preview.IsAvailable ? RevisionDetailState.Ready : RevisionDetailState.Unavailable;
        return true;
    }
    internal bool FailDetail(RevisionDetailRequest request)
    {
        if (!IsCurrent(request)) { return false; }
        Preview = null; DetailState = RevisionDetailState.Error; return true;
    }
    internal bool RequestClose()
    {
        if (!IsClosing) { IsClosing = true; listGeneration++; detailGeneration++; }
        return ActiveWorkers == 0;
    }
    internal bool WorkerFinished()
    {
        if (ActiveWorkers <= 0) { throw new InvalidOperationException("No revision worker is awaiting completion."); }
        ActiveWorkers--;
        return IsClosing && ActiveWorkers == 0;
    }
    internal void FinishClose()
    {
        if (!IsClosing || ActiveWorkers != 0) { throw new InvalidOperationException("Revision workers must finish before closure."); }
        IsClosed = true; IsLoadingList = false; Items = Array.Empty<PageRevisionSummary>(); Preview = null; SelectedVersion = null;
    }
    private bool IsCurrent(RevisionListRequest request) => !IsClosed && !IsClosing && request.PageId == PageId && request.Generation == listGeneration && request.BeforeVersion == requestedBeforeVersion;
    private bool IsCurrent(RevisionDetailRequest request) => !IsClosed && !IsClosing && request.PageId == PageId && request.ListGeneration == listGeneration
        && request.Generation == detailGeneration && request.Version == SelectedVersion;
    private void RequireOpen() { if (IsClosed || IsClosing) { throw new InvalidOperationException("The revision history is closed."); } }
}
