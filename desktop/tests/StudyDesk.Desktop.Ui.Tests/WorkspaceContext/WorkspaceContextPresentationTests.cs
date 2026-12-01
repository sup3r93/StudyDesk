using StudyDesk.Desktop.Localization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.WorkspaceContext;

/// <summary>Checks native mode text and sidebar selection without a Window, renderer, saved note or operating-system input.</summary>
public sealed class WorkspaceContextPresentationTests
{
    /// <summary>Entering edit mode refreshes the summary immediately, without relying on save feedback, metadata reload or a tab change.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void SummaryFollowsViewingEditingAndViewingTransitions(string language)
    {
        LocalizationService text = new(language);
        string viewing = WorkspaceContextPresentation.EditorSummary(true, false, false, text);
        string editing = WorkspaceContextPresentation.EditorSummary(true, false, true, text);
        Assert.Equal(text.Format("details.summary", text["state.viewing"]), viewing);
        Assert.Equal(text.Format("details.summary", text["state.editing"]), editing);
        Assert.NotEqual(viewing, editing);
        Assert.Equal(viewing, WorkspaceContextPresentation.EditorSummary(true, false, false, text));
        Assert.DoesNotContain("[", editing, StringComparison.Ordinal);
    }

    /// <summary>Missing or trashed pages cannot inherit an old edit-mode label when the active document changes.</summary>
    [Theory]
    [InlineData("it", false, false, false, "empty.summary")]
    [InlineData("en", false, false, false, "empty.summary")]
    [InlineData("it", false, true, true, "empty.summary")]
    [InlineData("en", false, true, true, "empty.summary")]
    [InlineData("it", true, true, false, "state.trashed")]
    [InlineData("en", true, true, false, "state.trashed")]
    [InlineData("it", true, true, true, "state.trashed")]
    [InlineData("en", true, true, true, "state.trashed")]
    public void EmptyAndTrashedContextsTakePrecedence(string language, bool hasPage, bool trashed, bool editing, string expectedKey)
    {
        LocalizationService text = new(language);
        string expected = hasPage ? text.Format("details.summary", text[expectedKey]) : text[expectedKey];
        Assert.Equal(expected, WorkspaceContextPresentation.EditorSummary(hasPage, trashed, editing, text));
    }

    /// <summary>A retained trash filter does not select trash while visiting personal tools, Home or the graph, and is retained on return.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void TrashSelectionRequiresALibrarySurface(bool trashScope, bool librarySurface, bool selected)
    {
        Assert.Equal(selected, WorkspaceContextPresentation.IsTrashNavigationSelected(trashScope, librarySurface));
    }

    /// <summary>Leaving and reentering the library consumes no filter state and never lights trash beside a personal destination.</summary>
    [Fact]
    public void PersonalRoundTripPreservesTheTrashFilterWithoutDoubleSelection()
    {
        const bool retainedTrashScope = true;
        Assert.True(WorkspaceContextPresentation.IsTrashNavigationSelected(retainedTrashScope, true));
        Assert.False(WorkspaceContextPresentation.IsTrashNavigationSelected(retainedTrashScope, false));
        Assert.True(WorkspaceContextPresentation.IsTrashNavigationSelected(retainedTrashScope, true));
    }
}
