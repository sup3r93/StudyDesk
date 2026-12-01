using System.Windows;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Recovery;

namespace StudyDesk.Desktop;

/// <summary>Keeps local text conflicts actionable without overwriting another writer or discarding native input.</summary>
public partial class MainWindow
{
    private readonly EditorTextSaveState textSaveState = new();

    /// <summary>Requires both the selected native page and its loaded editor baseline after asynchronous work.</summary>
    private bool IsCurrentEditorSelection(Guid pageId, string expectedSession) =>
        current?.Id == pageId && string.Equals(sessionId, expectedSession, StringComparison.Ordinal)
        && textSaveState.Matches(pageId, expectedSession, disposed);

    /// <summary>Prevents a completed callback from publishing into another page or editor lifetime.</summary>
    private void RequireCurrentEditorSelection(Guid pageId, string expectedSession)
    {
        if (!IsCurrentEditorSelection(pageId, expectedSession))
        { throw new OperationCanceledException("The selected editor changed before this draft operation completed."); }
    }

    /// <summary>Remains visible above every destination while automatic saving is suspended for this draft.</summary>
    private void UpdateTextConflictState()
    {
        bool conflict = textSaveState.HasConflict;
        TextConflictBanner.Visibility = conflict ? Visibility.Visible : Visibility.Collapsed;
        RecoverEditorDraftButton.IsEnabled = conflict && initialized && !busy && !navigating && !closePending && !disposed;
        if (conflict)
        {
            autosave.Stop();
            SaveStatus.Text = LocalizationService.Instance["recovery.conflictStatus"];
        }
    }

    /// <summary>Captures every native draft field without parsing the review-date text or trimming the title.</summary>
    private EditorDraftRecoveryData CaptureNativeRecoveryData(Guid pageId) =>
        new(pageId, EditorDraftBaseline.From(textSaveState.Baseline!), TitleBox.Text, contentJson,
            studyData is null ? null : StudyDataCodec.Serialize(studyData), studyBaseJson, NextReviewPicker.Text,
            LocalizationService.Instance.Culture.Name, revision, savedRevision, studyRevision, savedStudyRevision);

    /// <summary>Captures raw fields without SaveCurrentAsync, then reloads only after a durable private copy exists.</summary>
    private async void RecoverEditorDraftClicked(object sender, RoutedEventArgs e)
    {
        if (!initialized || busy || navigating || closePending || disposed || !textSaveState.HasConflict || current is null)
        { return; }
        Guid pageId = current.Id;
        string expectedSession = sessionId;
        await RunExclusiveAsync(async () =>
        {
            string? recoveryPath = null;
            await saveGate.WaitAsync();
            try
            {
                RequireCurrentEditorSelection(pageId, expectedSession);
                await CaptureEditorAsync();
                RequireCurrentEditorSelection(pageId, expectedSession);
                EditorDraftRecoveryData draft = CaptureNativeRecoveryData(pageId);
                recoveryPath = await Task.Run(async () =>
                {
                    byte[] bytes = EditorDraftRecoveryEnvelope.Serialize(draft, DateTimeOffset.UtcNow);
                    return await EditorDraftRecoveryFileWriter.WriteNewAsync(settings.DataDirectory, pageId, bytes);
                });
                RequireCurrentEditorSelection(pageId, expectedSession);
                if (closePending) { throw new OperationCanceledException("Shutdown began before recovery reload."); }
                PageDto? latest = await store.GetPageAsync(pageId);
                RequireCurrentEditorSelection(pageId, expectedSession);
                IReadOnlyList<SpaceDto> spaces = await store.GetSpacesAsync();
                RequireCurrentEditorSelection(pageId, expectedSession);
                bool available = EditorDraftRecoverySelection.CanReload(latest, spaces);
                await ReloadSpacesAsync();
                RequireCurrentEditorSelection(pageId, expectedSession);
                if (draft != CaptureNativeRecoveryData(pageId))
                { throw new InvalidOperationException("Native draft input changed after the recovery copy was captured."); }
                if (available)
                {
                    await OpenPageAsync(latest!, false);
                }
                else
                {
                    // The file already contains the exact draft; an inaccessible identity is never recreated.
                    await ClearPageAsync();
                    ShowWorkspaceScreen(WorkspaceScreen.Home);
                }
                if (disposed) { return; }
                SaveStatus.Text = LocalizationService.Instance[available ? "recovery.reloaded" : "recovery.unavailable"];
                MessageBox.Show(this, LocalizationService.Instance.Format(
                    available ? "recovery.savedMessage" : "recovery.unavailableMessage", recoveryPath),
                    LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Information);
                AlignLibrarySelection();
            }
            catch (Exception error) when (IsExpectedError(error))
            {
                if (!disposed)
                {
                    string message = recoveryPath is not null
                        ? LocalizationService.Instance.Format("recovery.copiedReloadFailed", recoveryPath)
                        : error is EditorDraftRecoveryWriteException { FileCreated: true } partial
                            ? LocalizationService.Instance.Format("recovery.partialFailed", partial.RecoveryPath)
                            : LocalizationService.Instance[error is System.IO.InvalidDataException ? "recovery.tooLarge" : "recovery.copyFailed"];
                    UpdateTextConflictState();
                    MessageBox.Show(this, message, LocalizationService.Instance["app.title"],
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            finally { saveGate.Release(); }
        });
    }
}
