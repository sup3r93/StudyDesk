using System.Windows;
using System.Windows.Input;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Personal;
using StudyDesk.Desktop.Synchronization;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop;

/// <summary>Owns explicit private personal synchronization without reading, saving or normalizing the note draft.</summary>
public partial class MainWindow
{
    private readonly PersonalSyncCoordinator personalSynchronization = new();
    private PersonalSyncView? personalSyncView;
    private string? personalSyncNotice;
    private bool personalSyncModalReserved;

    private bool CanUsePersonalSynchronization => initialized && !busy && !navigating && !closePending && !disposed
        && !backupReserved && !historyReserved && !personalSyncModalReserved;

    /// <summary>The global entry remains available while a note has invalid raw input; it never performs note navigation.</summary>
    private async void PersonalSynchronizationClicked(object sender, RoutedEventArgs e)
    {
        if (personalSynchronization.IsRunning) { await CancelPersonalSynchronizationAsync(); }
        else { await SynchronizePersonalAsync(); }
    }

    private PersonalStudyStore EnsurePersonalStore() => personalStore ??= new PersonalStudyStore(settings.DataDirectory);

    private async Task SynchronizePersonalAsync()
    {
        if (!CanUsePersonalSynchronization || personalSynchronization.IsRunning) { return; }
        if (connection is not ServerConnection paired) { ShowPersonalSyncMessage("personalSync.connectFirst"); return; }
        bool needsAssociation = false;
        Task<bool> running = personalSynchronization.TryRunAsync(async token =>
        {
            PersonalStudyStore? personal = null;
            personalSyncNotice = null;
            try
            {
                personal = EnsurePersonalStore();
                PersonalSyncView view = await Task.Run(() => personal.GetSyncViewAsync(token));
                token.ThrowIfCancellationRequested();
                if (connection != paired || disposed || closePending) { throw new PersonalCompatibilityException(true); }
                personalSyncView = view;
                if (view.Session is null) { needsAssociation = true; return; }
                PersonalSyncSession session = view.Session;
                personalSyncView = await Task.Run(async () =>
                {
                    using PersonalDataServerClient client = CreatePersonalClient(paired);
                    return await new PersonalSyncService(personal).SynchronizeAsync(client, session, token);
                });
            }
            catch (Exception error) when (IsExpectedError(error)) { personalSyncNotice = PersonalSyncPresentation.ErrorKey(error); }
            finally
            {
                if (personal is not null) { await ReadPersonalSyncViewAfterOperationAsync(personal); }
                if (token.IsCancellationRequested) { needsAssociation = false; }
                PublishPersonalSyncView();
            }
        });
        UpdatePersonalSyncActions();
        await running;
        if (!disposed) { UpdatePersonalSyncActions(); }
        if (needsAssociation && CanUsePersonalSynchronization && connection == paired) { await AssociatePersonalAsync(); }
    }

    private async Task CancelPersonalSynchronizationAsync()
    {
        if (disposed || !personalSynchronization.IsRunning) { return; }
        personalSyncNotice = "personalSync.cancelling";
        UpdatePersonalSyncActions();
        try
        {
            await personalSynchronization.CancelAsync();
            personalSyncNotice = "personalSync.cancelled";
        }
        catch (Exception error) when (IsExpectedError(error)) { personalSyncNotice = PersonalSyncPresentation.ErrorKey(error); }
        finally { if (!disposed) { UpdatePersonalSyncActions(); } }
    }

    private async Task AssociatePersonalAsync()
    {
        if (!CanUsePersonalSynchronization) { return; }
        if (connection is not ServerConnection paired) { ShowPersonalSyncMessage("personalSync.connectFirst"); return; }
        await RunPersonalSyncModalAsync(async personal =>
        {
            bool reviewAgain;
            do
            {
                using PersonalDataServerClient client = CreatePersonalClient(paired);
                PersonalAccess access = await client.VerifyPersonalAccessAsync();
                RequirePersonalConnection(paired, access);
                PersonalBindingPreview preview = await Task.Run(() => personal.GetBindingPreviewAsync(new PersonalSyncAuthority(client.OriginKey, access)));
                PersonalSyncReviewDialog dialog = PersonalSyncReviewDialog.Association(this, preview, async includeExisting =>
                {
                    PersonalAccess confirmation = await client.VerifyPersonalAccessAsync();
                    RequirePersonalConnection(paired, confirmation);
                    if (confirmation.Binding != preview.Authority.Access.Binding || confirmation.AuthenticatedDeviceId != preview.Authority.Access.AuthenticatedDeviceId)
                    { throw new PersonalCompatibilityException(true); }
                    // The schema-one preview and explicit user choice precede every migration and first-upload consent.
                    await Task.Run(() => personal.EnableSynchronizationAsync());
                    await Task.Run(() => personal.ConfirmBindingAsync(preview, includeExisting));
                    personalSyncNotice = "personalSync.pending";
                });
                dialog.ShowDialog();
                reviewAgain = dialog.RestartRequested;
            } while (reviewAgain && !closePending && !disposed && connection == paired);
        });
    }

    private async Task ReviewPersonalIssuesAsync()
    {
        if (!CanUsePersonalSynchronization) { return; }
        if (connection is not ServerConnection paired) { ShowPersonalSyncMessage("personalSync.connectFirst"); return; }
        await RunPersonalSyncModalAsync(async personal =>
        {
            PersonalSyncView view = await Task.Run(() => personal.GetSyncViewAsync());
            if (view.Session is not PersonalSyncSession session) { ShowPersonalSyncMessage("personalSync.localOnly"); return; }
            bool reviewAgain;
            do
            {
                using PersonalDataServerClient client = CreatePersonalClient(paired);
                PersonalAccess access = await Task.Run(() => new PersonalSyncService(personal).RefreshForReviewAsync(client, session, CancellationToken.None));
                RequirePersonalConnection(paired, access);
                IReadOnlyList<PersonalSyncIssue> issues = await Task.Run(() => personal.GetSyncIssuesAsync());
                PersonalSyncIssuePickerDialog picker = new(this, issues);
                if (picker.ShowDialog() != true || picker.SelectedIssue is not PersonalSyncIssue issue) { return; }
                PersonalRecord? remoteShown = await Task.Run(() => personal.GetResolutionRemoteRecordAsync(session, issue.IssueId));
                if (remoteShown is null) { ShowPersonalSyncMessage("personalSync.remoteUnavailable"); return; }
                PersonalResolutionPreview preview = await Task.Run(() => personal.GetResolutionPreviewAsync(session, access, issue.IssueId, remoteShown));
                PersonalSyncReviewDialog dialog = PersonalSyncReviewDialog.Conflict(this, preview, async choice =>
                {
                    // The exact displayed remote Version/RevisionId and rejected local source remain inside preview; never fetch a new head here.
                    await Task.Run(() => personal.ResolveIssueAsync(session, access, preview, choice));
                    personalSyncNotice = "personalSync.choicePending";
                });
                dialog.ShowDialog();
                reviewAgain = dialog.RestartRequested;
            } while (reviewAgain && !closePending && !disposed && connection == paired);
        });
    }

    private async Task ReviewPersonalCenterHistoryAsync(IPersonalItem selected)
    {
        if (!CanUsePersonalSynchronization) { return; }
        if (connection is not ServerConnection paired) { ShowPersonalSyncMessage("personalSync.connectFirst"); return; }
        await RunPersonalSyncModalAsync(async personal =>
        {
            PersonalSyncView view = await Task.Run(() => personal.GetSyncViewAsync());
            if (view.Session is not PersonalSyncSession session) { ShowPersonalSyncMessage("personalSync.localOnly"); return; }
            using PersonalDataServerClient client = CreatePersonalClient(paired);
            PersonalAccess access = await client.VerifyPersonalAccessAsync();
            RequirePersonalConnection(paired, access);
            PersonalSyncService.RequireSession(session, client.Origin, access);
            string title = selected switch
            {
                PersonalTask task => task.Title,
                PersonalCalendarEvent calendar => calendar.Title,
                PersonalExam exam => exam.Title,
                _ => throw new InvalidOperationException("The personal history record is unsupported."),
            };
            bool first = true;
            PersonalSyncHistoryDialog dialog = new(this, title, access.Binding, async (category, through, before, token) =>
            {
                PersonalSyncView currentScope = await Task.Run(() => personal.GetSyncViewAsync(token));
                if (currentScope.Session != session) { throw new PersonalCompatibilityException(true); }
                if (!first && through is null && before is null) { access = await client.VerifyPersonalAccessAsync(token); }
                first = false;
                RequirePersonalConnection(paired, access);
                PersonalSyncService.RequireSession(session, client.Origin, access);
                PersonalHistoryPage page = await client.GetHistoryAsync(access, selected.Id, category, through, before, token);
                currentScope = await Task.Run(() => personal.GetSyncViewAsync(token));
                RequirePersonalConnection(paired, access);
                if (currentScope.Session != session) { throw new PersonalCompatibilityException(true); }
                return page;
            });
            dialog.ShowDialog();
        });
    }

    private async Task ReviewPersonalRecoveryAsync()
    {
        if (!CanUsePersonalSynchronization) { return; }
        await RunPersonalSyncModalAsync(async personal =>
        {
            PersonalSyncView view = await Task.Run(() => personal.GetSyncViewAsync());
            if (view.DatabaseVersion < 2) { ShowPersonalSyncMessage("personalSync.localOnly"); return; }
            PersonalRecoveryPage first = await Task.Run(() => personal.GetRecoveryRevisionsAsync());
            PersonalSyncRecoveryDialog dialog = new(this, first,
                (cursor, token) => Task.Run(() => personal.GetRecoveryRevisionsAsync(cursor, 50, token)));
            dialog.ShowDialog();
        });
    }

    /// <summary>Preserves note timer/mode/input while draining personal work before the complete modal lifetime.</summary>
    private async Task RunPersonalSyncModalAsync(Func<PersonalStudyStore, Task> operation)
    {
        if (!CanUsePersonalSynchronization) { return; }
        bool autosaveWasEnabled = autosave.IsEnabled;
        bool ownerWasEnabled = IsEnabled;
        IInputElement? previousFocus = Keyboard.FocusedElement;
        IDisposable? pause = null;
        personalSyncModalReserved = true;
        busy = true;
        autosave.Stop();
        IsEnabled = false;
        UpdateActions();
        try
        {
            pause = await personalSynchronization.PauseAsync();
            // Drain earlier note saves without starting one or holding their gate during HTTP, SQLite or a dialog.
            await saveGate.WaitAsync();
            saveGate.Release();
            if (disposed || closePending) { return; }
            await operation(EnsurePersonalStore());
        }
        catch (Exception error) when (IsExpectedError(error))
        {
            personalSyncNotice = PersonalSyncPresentation.ErrorKey(error);
            if (!disposed) { ShowPersonalSyncMessage(personalSyncNotice); }
        }
        finally
        {
            try
            {
                if (personalStore is not null) { await ReadPersonalSyncViewAfterOperationAsync(personalStore); }
                personalSyncModalReserved = false;
                busy = false;
                if (!disposed)
                {
                    IsEnabled = ownerWasEnabled;
                    PublishPersonalSyncView();
                    UpdateActions();
                    if (History.RevisionHistoryEntryPolicy.ShouldResumeAutosave(autosaveWasEnabled, initialized,
                        textSaveState.HasConflict, closePending, disposed)) { autosave.Start(); }
                    else { autosave.Stop(); }
                    if (ownerWasEnabled && !closePending && previousFocus is UIElement { IsEnabled: true, IsVisible: true } target) { target.Focus(); }
                }
            }
            finally { pause?.Dispose(); }
        }
    }

    private async Task ReadPersonalSyncViewAfterOperationAsync(PersonalStudyStore personal)
    {
        try { personalSyncView = await Task.Run(() => personal.GetSyncViewAsync()); }
        catch (Exception error) when (IsExpectedError(error)) { personalSyncNotice ??= PersonalSyncPresentation.ErrorKey(error); }
    }

    private PersonalDataServerClient CreatePersonalClient(ServerConnection paired) => new(paired.ServerUri, connections.LoadToken(paired), settings.AllowInsecureLoopback);

    private void RequirePersonalConnection(ServerConnection expected, PersonalAccess access)
    {
        if (disposed || closePending || connection != expected || access.Binding.ServerId != expected.ServerId)
        { throw new PersonalCompatibilityException(true); }
    }

    private void PublishPersonalSyncView()
    {
        if (disposed) { return; }
        if (!busy && workspaceScreen == WorkspaceScreen.Personal && personalView is not null && personalSyncView is PersonalSyncView data)
        {
            personalView.SetData(personalView.Section, data.Tasks, data.Events, data.Exams);
            personalView.SetQuery(LibrarySearchBox.Text);
        }
        UpdatePersonalSyncActions();
    }

    private void UpdatePersonalSyncActions()
    {
        PersonalSynchronizationButton.IsEnabled = CanUsePersonalSynchronization;
        string label = LocalizationService.Instance[personalSynchronization.IsRunning ? "personalSync.cancel" : "personalSync.open"];
        PersonalSynchronizationLabel.Text = label;
        System.Windows.Automation.AutomationProperties.SetName(PersonalSynchronizationButton, label);
        string statusKey = PersonalSyncPresentation.StatusKey(personalSyncView, personalSynchronization.IsRunning, personalSyncNotice);
        PersonalSynchronizationButton.ToolTip = LocalizationService.Instance[statusKey];
        personalView?.SetSynchronization(personalSyncView, personalSynchronization.IsRunning, connection is not null, personalSyncNotice);
    }

    private void ShowPersonalSyncMessage(string key) => MessageBox.Show(this, LocalizationService.Instance[key],
        LocalizationService.Instance["personalSync.open"], MessageBoxButton.OK, MessageBoxImage.Information);
}
