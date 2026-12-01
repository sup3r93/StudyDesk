using System.Windows;
using CefSharp;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Study;

namespace StudyDesk.Desktop;

/// <summary>Inserts explicit internal note relationships through the trusted native editing/save gate.</summary>
public partial class MainWindow
{
    /// <summary>Requires the same editable native page/session at each asynchronous boundary.</summary>
    private bool CanInsertNoteLink(Guid pageId, string expectedSession, bool ownsBusy = false) =>
        initialized && !disposed && (!busy || ownsBusy) && !navigating && !closePending
        && workspaceScreen == WorkspaceScreen.Document && NoteLinkSelection.IsWritableOrigin(current, editing)
        && current!.Id == pageId && string.Equals(sessionId, expectedSession, StringComparison.Ordinal);

    /// <summary>Reserves navigation until a selected internal link has a confirmed renderer result and durable save.</summary>
    private async void InsertNoteLinkClicked(object sender, RoutedEventArgs e)
    {
        if (current is null || !CanInsertNoteLink(current.Id, sessionId))
        {
            return;
        }
        Guid originId = current.Id;
        string originSession = sessionId;
        await RunExclusiveAsync(async () =>
        {
            await SaveCurrentAsync(true);
            if (!CanInsertNoteLink(originId, originSession, ownsBusy: true))
            {
                return;
            }
            await RefreshDashboardAsync();
            NoteLinkDialog dialog = new(this, workspaceSpaces, workspacePages);
            if (dialog.ShowDialog() != true || dialog.Value is not NoteLinkChoice choice)
            {
                return;
            }
            if (!CanInsertNoteLink(originId, originSession, ownsBusy: true))
            {
                return;
            }
            PageDto? target = await store.GetPageAsync(choice.PageId);
            if (target is null || !ItemCreationModel.CanEditDocument(target) || !workspaceSpaces.Any(space => space.Id == target.SpaceId && !space.IsTrashed))
            {
                throw new InvalidOperationException("The selected note-link target is no longer available.");
            }
            if (!CanInsertNoteLink(originId, originSession, ownsBusy: true))
            {
                return;
            }
            // The exclusive wrapper made the modal readonly; only this reserved, still-matching insertion may write.
            string script = NoteLinkSelection.BuildScopedScript(originId, originSession, choice);
            await NoteLinkInsertion.RunAsync(
                () => CanInsertNoteLink(originId, originSession, ownsBusy: true),
                () => SetEditorReadOnlyAsync(false),
                async () =>
                {
                    Task<JavascriptResponse> evaluation = EditorBrowser.EvaluateScriptAsync(script);
                    JavascriptResponse response = await ImageEvaluationAwaiter.AwaitAsync(evaluation, TimeSpan.FromSeconds(5),
                        () => SaveStatus.Text = LocalizationService.Instance["status.noteLinkInsertionPending"]);
                    return response.Success && response.Result is true;
                },
                () => SaveCurrentAsync(true),
                async () =>
                {
                    await RefreshDashboardAsync();
                    WorkspaceGraph.SetPages(workspaceSpaces, workspacePages);
                    Sections.SelectedIndex = 0;
                });
        });
    }
}
