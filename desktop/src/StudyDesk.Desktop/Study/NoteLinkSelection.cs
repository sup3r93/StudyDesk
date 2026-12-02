using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Study;

/// <summary>Provides only an authorized local target and a readable native caption.</summary>
internal sealed record NoteLinkTarget(PageDto Page, string Title, string SpaceTitle)
{
    /// <summary>Distinguishes matching note titles in different study spaces without exposing document bodies.</summary>
    public string DisplayLabel => Title + " · " + SpaceTitle;
    /// <summary>Prevents native fallback presentation from serializing document contents.</summary>
    public override string ToString() => DisplayLabel;
}
/// <summary>Contains one explicitly approved internal target identity and plain text label.</summary>
internal sealed record NoteLinkChoice(Guid PageId, string Label);

/// <summary>Filters actual local note-link targets and encodes a fixed scoped editor command.</summary>
internal static class NoteLinkSelection
{
    internal const int MaximumTargets = 200;
    internal const int MaximumLabelLength = 200;

    /// <summary>Limits results without granting access to folders, trash, unknown kinds or inactive spaces.</summary>
    internal static IReadOnlyList<NoteLinkTarget> Find(IReadOnlyList<SpaceDto> spaces, IReadOnlyList<PageDto> pages, string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Length > 200)
        {
            throw new ArgumentException("The note-link query is too long.", nameof(query));
        }
        Dictionary<Guid, SpaceDto> active = spaces.GroupBy(space => space.Id).Select(group => group.OrderByDescending(space => space.Version).First())
            .Where(space => !space.IsTrashed).ToDictionary(space => space.Id);
        string filter = query.Trim();
        return pages.GroupBy(page => page.Id).Select(group => group.OrderByDescending(page => page.Version).ThenByDescending(page => page.UpdatedAt).First())
            .Where(page => active.ContainsKey(page.SpaceId) && ItemCreationModel.CanEditDocument(page)
                && (page.Title.Contains(filter, StringComparison.OrdinalIgnoreCase) || active[page.SpaceId].Title.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(page => page.Title, StringComparer.OrdinalIgnoreCase).ThenBy(page => page.Id).Take(MaximumTargets)
            .Select(page => new NoteLinkTarget(page, page.Title, active[page.SpaceId].Title)).ToArray();
    }

    /// <summary>Readonly origins and containers cannot initiate a native note-link insertion.</summary>
    internal static bool IsWritableOrigin(PageDto? page, bool editing) => editing && page is not null && ItemCreationModel.CanEditDocument(page);

    /// <summary>Validates plain user text without interpreting it as HTML, an address or executable code.</summary>
    internal static bool TryCreate(Guid pageId, string label, out NoteLinkChoice? choice)
    {
        choice = null;
        if (pageId == Guid.Empty || string.IsNullOrWhiteSpace(label))
        {
            return false;
        }
        string normalized = label.Trim();
        if (normalized.Length > MaximumLabelLength || normalized.Any(char.IsControl))
        {
            return false;
        }
        choice = new(pageId, normalized);
        return true;
    }

    /// <summary>Serializes every value and checks the current page/session inside Chromium immediately before insertion.</summary>
    internal static string BuildScopedScript(Guid originPageId, string originSession, NoteLinkChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (originPageId == Guid.Empty || string.IsNullOrEmpty(originSession) || !TryCreate(choice.PageId, choice.Label, out NoteLinkChoice? normalized))
        {
            throw new ArgumentException("The scoped note-link command is invalid.");
        }
        string expected = JsonSerializer.Serialize(new { pageId = originPageId, sessionId = originSession });
        string target = JsonSerializer.Serialize(choice.PageId.ToString("D"));
        string label = JsonSerializer.Serialize(normalized!.Label);
        return "(() => { const expected = " + expected + "; const raw = window.studyDesk.snapshot(); "
            + "if (!raw) return false; const actual = JSON.parse(raw); "
            + "if (actual.pageId !== expected.pageId || actual.sessionId !== expected.sessionId) return false; "
            + "return window.studyDesk.insertNoteLink(" + target + "," + label + "); })()";
    }
}
