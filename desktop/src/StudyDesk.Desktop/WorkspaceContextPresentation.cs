using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop;

/// <summary>Derives native route selection and editor mode text without changing filters, drafts or saved-state feedback.</summary>
internal static class WorkspaceContextPresentation
{
    /// <summary>Keeps the trash destination selected only within its library surfaces, without consuming the retained filter.</summary>
    internal static bool IsTrashNavigationSelected(bool trashScope, bool librarySurface) => trashScope && librarySurface;

    /// <summary>Uses the editor's actual mode independently from save, export or synchronization messages.</summary>
    internal static string EditorSummary(bool hasPage, bool trashed, bool editing, LocalizationService text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!hasPage) { return text["empty.summary"]; }
        string state = trashed ? "state.trashed" : editing ? "state.editing" : "state.viewing";
        return text.Format("details.summary", text[state]);
    }
}
