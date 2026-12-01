using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Study;

/// <summary>Contains derived local counts and records, never sample or invented dashboard data.</summary>
internal sealed record DashboardSummary(int SpaceCount, int NoteCount, int ReviewCount, int CompletedCount,
    int TrashCount, int UnsupportedStudyCount, IReadOnlyList<PageDto> RecentPages, IReadOnlyList<DashboardSpaceSummary> Spaces)
{
    /// <summary>Builds a consistent projection; unknown study formats remain excluded from study-specific counts.</summary>
    internal static DashboardSummary Create(IReadOnlyList<SpaceDto> spaces, IReadOnlyList<PageDto> pages,
        DateOnly today, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spaces);
        ArgumentNullException.ThrowIfNull(pages);
        cancellationToken.ThrowIfCancellationRequested();
        SpaceDto[] activeSpaces = spaces.Where(space => !space.IsTrashed).ToArray();
        HashSet<Guid> identities = activeSpaces.Select(space => space.Id).ToHashSet();
        PageDto[] scoped = pages.Where(page => identities.Contains(page.SpaceId)).GroupBy(page => page.Id)
            .Select(group => group.OrderByDescending(page => page.Version).ThenByDescending(page => page.UpdatedAt).First()).ToArray();
        PageDto[] active = scoped.Where(page => !page.IsTrashed && page.ItemKind != PageItemKinds.Folder).ToArray();
        int review = 0;
        int completed = 0;
        int unsupported = 0;
        foreach (PageDto page in active)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                StudyProgressDto progress = StudyDataCodec.Deserialize(page.StudyDataJson).Progress;
                if (progress.Status == "completed")
                {
                    completed++;
                }

                if (progress.Status == "to_review" || progress.NextReviewDate <= today)
                {
                    review++;
                }
            }
            catch (JsonException)
            {
                unsupported++;
            }
        }
        DashboardSpaceSummary[] summaries = activeSpaces.OrderBy(space => space.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(space => new DashboardSpaceSummary(space, active.Count(page => page.SpaceId == space.Id))).ToArray();
        return new DashboardSummary(activeSpaces.Length, active.Length, review, completed, scoped.Count(page => page.IsTrashed),
            unsupported, active.OrderByDescending(page => page.UpdatedAt).Take(8).ToArray(), summaries);
    }
}

/// <summary>Pairs a real local space with its active-note count.</summary>
internal sealed record DashboardSpaceSummary(SpaceDto Space, int NoteCount);

/// <summary>Supplies readable card fields without exposing serialized metadata to native accessibility names.</summary>
internal sealed record DashboardSpaceRow(SpaceDto Space, string Title, string Subtitle);

/// <summary>Supplies a real page, its space caption and a culture-formatted update date to native lists.</summary>
internal sealed record DashboardPageRow(PageDto Page, string Title, string SpaceTitle, string UpdatedLabel)
{
    public string KindLabel => Localization.LocalizationService.Instance[PageItemKinds.IsKnown(Page.ItemKind) ? "item." + Page.ItemKind : "item.unknown"];
    public string IconPath => new LibraryTreeNode(new SpaceDto(Page.SpaceId, SpaceTitle, 0, false, Page.UpdatedAt), Page).IconPath;
}
