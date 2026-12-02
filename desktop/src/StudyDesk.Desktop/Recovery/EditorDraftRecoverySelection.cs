using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Recovery;

/// <summary>Never recreates a missing or unsupported identity when a private draft has been preserved.</summary>
internal static class EditorDraftRecoverySelection
{
    /// <summary>Allows ordinary notes, including read-only trash, only inside an available real space.</summary>
    internal static bool CanReload(PageDto? page, IReadOnlyList<SpaceDto> spaces) =>
        page is not null && PageItemKinds.IsKnown(page.ItemKind) && !PageItemKinds.IsFolder(page.ItemKind)
        && spaces.Any(space => space.Id == page.SpaceId && !space.IsTrashed);
}
