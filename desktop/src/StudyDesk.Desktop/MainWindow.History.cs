using System.Windows;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.History;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop;

/// <summary>Consults saved local revisions without saving, capturing, reloading or changing the retained editor mode.</summary>
public partial class MainWindow
{
    private bool historyReserved;

    private bool CanOpenRevisionHistory => initialized && !busy && !navigating && !disposed && !closePending
        && !backupReserved && !historyReserved && workspaceScreen == WorkspaceScreen.Document
        && RevisionHistoryEntryPolicy.CanReadPage(current, workspaceSpaces);

    /// <summary>Pauses scheduling and native input only, leaving raw title/date/metadata and renderer readonly state untouched.</summary>
    private async void RevisionHistoryClicked(object sender, RoutedEventArgs e)
    {
        if (!CanOpenRevisionHistory || current is null) { return; }
        Guid pageId = current.Id;
        string expectedSession = sessionId;
        bool autosaveWasEnabled = autosave.IsEnabled;
        bool ownerWasEnabled = IsEnabled;
        IDisposable? personalPause = null;
        historyReserved = true;
        busy = true;
        autosave.Stop();
        UpdateActions();
        IsEnabled = false;
        try
        {
            personalPause = await personalSynchronization.PauseAsync();
            // Complete any earlier save, then release immediately; readonly queries never run while this gate is held.
            await saveGate.WaitAsync();
            saveGate.Release();
            if (!IsHistoryOriginCurrent(pageId, expectedSession)) { return; }
            PageRevisionHistoryDialog dialog = new(this, store, pageId);
            dialog.ShowDialog();
        }
        catch (Exception error) when (IsExpectedError(error))
        {
            if (!disposed)
            {
                // ShowFailure changes note save status; an unsuccessful readonly consultation must not do that.
                MessageBox.Show(this, LocalizationService.Instance["error.actionMessage"], LocalizationService.Instance["app.title"],
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            historyReserved = false;
            busy = false;
            if (!disposed)
            {
                IsEnabled = ownerWasEnabled;
                UpdateActions();
                if (RevisionHistoryEntryPolicy.ShouldResumeAutosave(autosaveWasEnabled, initialized,
                    textSaveState.HasConflict, closePending, disposed)) { autosave.Start(); }
                else { autosave.Stop(); }
                if (ownerWasEnabled && !closePending && RevisionHistoryButton.IsEnabled && RevisionHistoryButton.IsVisible)
                { RevisionHistoryButton.Focus(); }
            }
            personalPause?.Dispose();
        }
    }

    private bool IsHistoryOriginCurrent(Guid pageId, string expectedSession) => historyReserved && busy && initialized
        && !disposed && !closePending && !navigating && !backupReserved && workspaceScreen == WorkspaceScreen.Document
        && RevisionHistoryEntryPolicy.MatchesSelection(pageId, expectedSession, current?.Id, sessionId)
        && RevisionHistoryEntryPolicy.CanReadPage(current, workspaceSpaces);
}
