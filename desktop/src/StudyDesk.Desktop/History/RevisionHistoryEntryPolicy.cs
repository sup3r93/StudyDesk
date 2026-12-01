using StudyDesk.Contracts;

namespace StudyDesk.Desktop.History;

/// <summary>Gates saved-history consultation independently of live editor input validity.</summary>
internal static class RevisionHistoryEntryPolicy
{
    /// <summary>Allows known documents, including trash, only within a currently visible active space.</summary>
    internal static bool CanReadPage(PageDto? page, IReadOnlyList<SpaceDto> visibleSpaces) =>
        page is not null && PageItemKinds.IsKnown(page.ItemKind) && !PageItemKinds.IsFolder(page.ItemKind)
        && visibleSpaces.Any(space => space.Id == page.SpaceId && !space.IsTrashed);

    /// <summary>Preserves backup reservation while adding the readonly history modal to the existing save gate.</summary>
    internal static bool IsSaveReserved(bool backupReserved, bool historyReserved) => backupReserved || historyReserved;

    /// <summary>Rejects an earlier editor lifetime after draining a save already in progress.</summary>
    internal static bool MatchesSelection(Guid expectedPage, string expectedSession, Guid? page, string session) =>
        expectedPage == page && string.Equals(expectedSession, session, StringComparison.Ordinal);

    /// <summary>Restores a previously enabled timer only while the retained editor can safely resume it.</summary>
    internal static bool ShouldResumeAutosave(bool wasEnabled, bool initialized, bool conflicted, bool closing, bool disposed) =>
        wasEnabled && initialized && !conflicted && !closing && !disposed;
}
