using System.Windows;
using System.Windows.Input;
using StudyDesk.Backup;
using StudyDesk.Desktop.Backup;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Recovery;

namespace StudyDesk.Desktop;

/// <summary>Reserves the native workspace for offline backup without saving or normalizing an invalid editor draft.</summary>
public partial class MainWindow
{
    private bool backupReserved;

    private bool CanOpenBackup => !initializing && !busy && !navigating && !closePending && !disposed && !backupReserved;

    /// <summary>Owns capture and the complete modal lifetime while leaving the save gate free for the backup service.</summary>
    private async void BackupClicked(object sender, RoutedEventArgs e)
    {
        if (!CanOpenBackup) { return; }
        bool autosaveWasEnabled = autosave.IsEnabled;
        bool ownerWasEnabled = IsEnabled;
        IInputElement? previousFocus = Keyboard.FocusedElement;
        bool readOnlyRestored = false;
        IDisposable? personalPause = null;
        bool restoreFailed = false;
        backupReserved = true;
        busy = true;
        autosave.Stop();
        UpdateActions();
        IsEnabled = false;
        try
        {
            personalPause = await personalSynchronization.PauseAsync();
            bool readOnlyReady = true;
            try { await SetEditorReadOnlyAsync(true); }
            catch (Exception error) when (IsExpectedError(error)) { readOnlyReady = false; }
            if (!IsBackupReservationCurrent()) { return; }

            // Wait for any save already in progress, then release before capture, hashing, SQLite or the modal.
            await saveGate.WaitAsync();
            saveGate.Release();
            if (!IsBackupReservationCurrent()) { return; }

            BackupDraftCapture? drafts = null;
            bool captureAvailable = false;
            if (readOnlyReady)
            {
                Guid? pageId = current?.Id;
                string expectedSession = sessionId;
                try
                {
                    if (pageId is not null) { await CaptureEditorAsync(); }
                    RequireBackupSelection(pageId, expectedSession);
                    EditorDraftRecoveryData? draft = pageId is Guid id ? CaptureNativeRecoveryData(id) : null;
                    DateTimeOffset capturedAt = DateTimeOffset.UtcNow;
                    drafts = await Task.Run(() => BackupDraftCapturePolicy.Capture(draft, capturedAt));
                    RequireBackupSelection(pageId, expectedSession);
                    if (draft is not null && draft != CaptureNativeRecoveryData(pageId!.Value))
                    { throw new InvalidOperationException("The native draft changed after its backup capture."); }
                    captureAvailable = true;
                }
                catch (Exception error) when (IsExpectedError(error))
                {
                    // The dialog requires deliberate persisted-only confirmation before creating an archive.
                    drafts = null;
                    captureAvailable = false;
                }
            }
            if (!IsBackupReservationCurrent()) { return; }
            BackupOperationsDialog dialog = new(this, settings.DataDirectory, drafts, captureAvailable);
            dialog.ShowDialog();
        }
        catch (Exception error) when (IsExpectedError(error))
        {
            if (!disposed)
            {
                MessageBox.Show(this, LocalizationService.Instance["backup.failed"], LocalizationService.Instance["backup.title"],
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (!disposed && !closePending)
            {
                try { await SetEditorReadOnlyAsync(!editing); readOnlyRestored = true; }
                catch (Exception error) when (IsExpectedError(error)) { restoreFailed = true; }
            }
            backupReserved = false;
            busy = false;
            if (!disposed)
            {
                IsEnabled = ownerWasEnabled;
                UpdateActions();
                if (BackupDraftCapturePolicy.ShouldResumeAutosave(autosaveWasEnabled, initialized && readOnlyRestored,
                    textSaveState.HasConflict, closePending, disposed)) { autosave.Start(); }
                else { autosave.Stop(); }
                if (ownerWasEnabled && !closePending)
                {
                    if (previousFocus is UIElement { IsEnabled: true, IsVisible: true } focused) { focused.Focus(); }
                    else { BackupButton.Focus(); }
                }
                if (restoreFailed)
                {
                    MessageBox.Show(this, LocalizationService.Instance["backup.editorRestoreFailed"], LocalizationService.Instance["backup.title"],
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            personalPause?.Dispose();
        }
    }

    private bool IsBackupReservationCurrent() => backupReserved && busy && !disposed && !closePending;

    private void RequireBackupSelection(Guid? expectedPage, string expectedSession)
    {
        if (!IsBackupReservationCurrent() || !BackupDraftCapturePolicy.IsSelectionCurrent(expectedPage, expectedSession, current?.Id, sessionId)
            || (expectedPage is Guid id && !IsCurrentEditorSelection(id, expectedSession)))
        { throw new OperationCanceledException("The selected native editor changed before backup capture completed."); }
    }
}
