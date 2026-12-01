using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Personal;
using StudyDesk.Desktop.Synchronization;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop;

/// <summary>Retains note-safe entry while isolating local personal actions and section changes from note saving.</summary>
public partial class MainWindow
{
    private PersonalStudyStore? personalStore;
    private PersonalToolsView? personalView;
    private string? personalSyncNoticeBeforeRefresh;
    private async void PersonalTasksClicked(object sender, RoutedEventArgs e) => await NavigatePersonalAsync(PersonalSection.Tasks);
    private async void PersonalCalendarClicked(object sender, RoutedEventArgs e) => await NavigatePersonalAsync(PersonalSection.Calendar);
    private async void PersonalExamsClicked(object sender, RoutedEventArgs e) => await NavigatePersonalAsync(PersonalSection.Exams);

    /// <summary>Leaves the prior destination and note intact if personal initialization or a read fails.</summary>
    private async Task NavigatePersonalAsync(PersonalSection section)
    {
        if (!initialized || busy || navigating || closePending || disposed) { return; }
        await PersonalCommandEntrySequence.NavigateAsync(workspaceScreen == WorkspaceScreen.Personal,
            () => RunExclusiveAsync(async () =>
            {
                bool noteSaved = false;
                try
                {
                    await PersonalRouteSequence.OpenAsync(() => initialized && !disposed && !closePending,
                        async () => { await SaveCurrentAsync(true); noteSaved = true; },
                        async () =>
                        {
                            PersonalStudyStore personal = personalStore ??= new PersonalStudyStore(settings.DataDirectory);
                            await Task.Run(() => personal.InitializeAsync());
                        },
                        () => RefreshPersonalAsync(section),
                        () => ShowWorkspaceScreen(WorkspaceScreen.Personal));
                }
                catch (Exception error) when (noteSaved && IsExpectedError(error))
                {
                    MessageBox.Show(this, LocalizationService.Instance["personal.unavailable"], LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }),
            () => RunPersonalOperationAsync(() => RefreshPersonalAsync(section)));
    }
    /// <summary>Publishes a complete read atomically to the native view, never a partially read personal collection.</summary>
    private async Task RefreshPersonalAsync(PersonalSection section)
    {
        PersonalStudyStore personal = personalStore ?? throw new InvalidOperationException("The personal store has not been initialized.");
        PersonalSyncView data = await Task.Run(() => personal.GetSyncViewAsync());
        personalSyncView = data;
        if (disposed || closePending) { return; }
        if (personalView is null)
        {
            personalView = new PersonalToolsView();
            personalView.CommandRequested += PersonalCommandRequested;
            PersonalContent.Content = personalView;
        }
        personalView.SetData(section, data.Tasks, data.Events, data.Exams);
        personalView.SetQuery(LibrarySearchBox.Text);
        PersonalSyncStatusPolicy.CompleteRead(ref personalSyncNotice, ref personalSyncNoticeBeforeRefresh);
        UpdatePersonalSyncActions();
    }

    /// <summary>Serializes all accepted personal mutations and modal forms through the owner's real busy reservation.</summary>
    private async void PersonalCommandRequested(object? sender, PersonalCommandEventArgs e) => await ExecutePersonalCommandAsync(e.Command, e.Item);

    private async Task ExecutePersonalCommandAsync(PersonalCommand command, IPersonalItem? selected)
    {
        if (!initialized || busy || navigating || closePending || disposed || workspaceScreen != WorkspaceScreen.Personal
            || personalView is null || personalStore is null) { return; }
        if (command == PersonalCommand.ConnectSync) { await AssociatePersonalAsync(); return; }
        if (command == PersonalCommand.Synchronize) { await SynchronizePersonalAsync(); return; }
        if (command == PersonalCommand.CancelSync) { await CancelPersonalSynchronizationAsync(); return; }
        if (command == PersonalCommand.ReviewSync) { await ReviewPersonalIssuesAsync(); return; }
        if (command == PersonalCommand.Recovery) { await ReviewPersonalRecoveryAsync(); return; }
        if (command == PersonalCommand.CenterHistory && selected is not null) { await ReviewPersonalCenterHistoryAsync(selected); return; }
        PersonalSection section = personalView.Section;
        PersonalStudyStore personal = personalStore;
        await RunPersonalOperationAsync(async () =>
        {
            try
            {
                if (command is PersonalCommand.Create or PersonalCommand.Edit)
                {
                    if (command == PersonalCommand.Edit && selected is not { IsTrashed: false }) { return; }
                    IPersonalItem? editBaseline = selected;
                    if (command == PersonalCommand.Edit && selected is not null)
                    {
                        PersonalSyncView latest = await Task.Run(() => personal.GetSyncViewAsync());
                        editBaseline = latest.Tasks.Cast<IPersonalItem>().Concat(latest.Events).Concat(latest.Exams).FirstOrDefault(item => item.Id == selected.Id);
                        if (editBaseline is null or { IsTrashed: true }) { await RefreshPersonalAsync(section); return; }
                    }
                    ShowPersonalEditor(section, command == PersonalCommand.Create ? null : editBaseline);
                }
                else if (command == PersonalCommand.Trash && selected is not null)
                {
                    if (!selected.IsTrashed && MessageBox.Show(this, LocalizationService.Instance["personal.trashConfirm"],
                        LocalizationService.Instance["app.title"], MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { return; }
                    switch (selected)
                    {
                        case PersonalTask task: await Task.Run(() => personal.SetTaskTrashAsync(task.Id, !task.IsTrashed, task.Version)); break;
                        case PersonalCalendarEvent calendar: await Task.Run(() => personal.SetEventTrashAsync(calendar.Id, !calendar.IsTrashed, calendar.Version)); break;
                        case PersonalExam exam: await Task.Run(() => personal.SetExamTrashAsync(exam.Id, !exam.IsTrashed, exam.Version)); break;
                    }
                }
                else if (command == PersonalCommand.Complete && selected is PersonalTask { IsTrashed: false } task)
                {
                    PersonalTaskDraft draft = new(task.Id, task.Title, task.Notes, task.Priority, task.DueDate,
                        task.State == PersonalTaskState.Completed ? PersonalTaskState.Open : PersonalTaskState.Completed);
                    await Task.Run(() => personal.SaveTaskAsync(draft, task.Version));
                }
                else if (command == PersonalCommand.History && selected is PersonalTask historyTask)
                {
                    IReadOnlyList<TaskTransition> history = await Task.Run(() => personal.GetTaskHistoryAsync(historyTask.Id));
                    new PersonalHistoryDialog(this, historyTask.Title, history).ShowDialog();
                }
                await RefreshPersonalAsync(section);
            }
            catch (DBConcurrencyException)
            {
                MessageBox.Show(this, LocalizationService.Instance["personal.conflictList"], LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Information);
                await RefreshPersonalAsync(section);
            }
        });
    }

    /// <summary>Owns local personal work and section changes without invoking the retained note's save or renderer paths.</summary>
    private async Task RunPersonalOperationAsync(Func<Task> operation)
    {
        if (personalStore is null || personalView is null) { return; }
        PersonalStudyStore personal = personalStore;
        PersonalToolsView view = personalView;
        PersonalSection section = view.Section;
        IInputElement? previousFocus = Keyboard.FocusedElement;
        bool autosaveWasEnabled = autosave.IsEnabled;
        await PersonalCommandEntrySequence.HandleFailureAsync(
            () => PersonalCommandEntrySequence.RunAsync(
                () => initialized && !busy && !navigating && !closePending && !disposed
                    && !backupReserved && !historyReserved && !personalSyncModalReserved && workspaceScreen == WorkspaceScreen.Personal,
                () => { busy = true; autosave.Stop(); UpdateActions(); },
                () => personalSynchronization.PauseAsync(),
                async () => { await saveGate.WaitAsync(); saveGate.Release(); },
                () => initialized && !navigating && !closePending && !disposed && workspaceScreen == WorkspaceScreen.Personal
                    && ReferenceEquals(personalStore, personal) && ReferenceEquals(personalView, view) && view.Section == section,
                operation,
                () =>
                {
                    if (History.RevisionHistoryEntryPolicy.ShouldResumeAutosave(autosaveWasEnabled, initialized,
                        textSaveState.HasConflict, closePending, disposed)) { autosave.Start(); }
                    else { autosave.Stop(); }
                },
                () => { busy = false; if (!disposed) { UpdateActions(); } },
                () => PersonalSyncStatusPolicy.RequireRefresh(ref personalSyncNotice, ref personalSyncNoticeBeforeRefresh)),
            IsExpectedError,
            key => MessageBox.Show(this, LocalizationService.Instance[key], LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Warning));
        if (!disposed && previousFocus is UIElement { IsVisible: true, IsEnabled: true } target) { target.Focus(); }
        else if (!disposed) { view.RestoreResultFocus(); }
    }
    /// <summary>Editors own validation and await their real store writes before closing; failures retain their raw input.</summary>
    private void ShowPersonalEditor(PersonalSection section, IPersonalItem? selected)
    {
        PersonalStudyStore personal = personalStore!;
        switch (section)
        {
            case PersonalSection.Tasks:
                new PersonalTaskDialog(this, selected as PersonalTask, (draft, version) => Task.Run(() => personal.SaveTaskAsync(draft, version)), id => Task.Run(() => personal.GetTaskAsync(id))).ShowDialog();
                break;
            case PersonalSection.Calendar:
                new PersonalCalendarDialog(this, selected as PersonalCalendarEvent, personalView!.SelectedDate,
                    (draft, version) => Task.Run(() => personal.SaveEventAsync(draft, version)), id => Task.Run(() => personal.GetEventAsync(id))).ShowDialog();
                break;
            case PersonalSection.Exams:
                new PersonalExamDialog(this, selected as PersonalExam, (draft, version) => Task.Run(() => personal.SaveExamAsync(draft, version)), id => Task.Run(() => personal.GetExamAsync(id))).ShowDialog();
                break;
        }
    }

    /// <summary>Makes the existing top-bar create action and keyboard shortcut contextual without adding another account or toolbar.</summary>
    private Task CreateFromTopBarAsync() => workspaceScreen == WorkspaceScreen.Personal
        ? ExecutePersonalCommandAsync(PersonalCommand.Create, null) : ShowCreateItemAsync(StudyDesk.Contracts.PageItemKinds.Note);

    /// <summary>Updates route cues and existing top-bar labels; personal data are explicitly local and unsynchronized.</summary>
    private void UpdatePersonalNavigation(bool enabled)
    {
        PersonalTasksNavigationButton.IsEnabled = PersonalCalendarNavigationButton.IsEnabled = PersonalExamsNavigationButton.IsEnabled = enabled;
        bool personal = workspaceScreen == WorkspaceScreen.Personal;
        PersonalSection section = personalView?.Section ?? PersonalSection.Tasks;
        PersonalTasksNavigationButton.SetResourceReference(StyleProperty, personal && section == PersonalSection.Tasks ? "NavigationSelectedButton" : "NavigationButton");
        PersonalCalendarNavigationButton.SetResourceReference(StyleProperty, personal && section == PersonalSection.Calendar ? "NavigationSelectedButton" : "NavigationButton");
        PersonalExamsNavigationButton.SetResourceReference(StyleProperty, personal && section == PersonalSection.Exams ? "NavigationSelectedButton" : "NavigationButton");
        personalView?.SetAvailable(enabled);
        string searchKey = personal ? "personal.search." + section : "search.notes";
        PersonalUi.Bind(GlobalSearchPlaceholder, TextBlock.TextProperty, searchKey);
        PersonalUi.Bind(LibrarySearchBox, System.Windows.Automation.AutomationProperties.NameProperty, searchKey);
        string createKey = personal ? "personal.new." + section : "nav.newElement";
        PersonalUi.Bind(NewNoteButton, ContentControl.ContentProperty, createKey);
        PersonalUi.Bind(NewNoteButton, System.Windows.Automation.AutomationProperties.NameProperty, createKey);
        PersonalUi.Bind(NewNoteButton, ToolTipProperty, personal ? createKey : "create.heading");
        if (personal) { LibrarySearchStatus.Visibility = Visibility.Collapsed; }
    }
}
