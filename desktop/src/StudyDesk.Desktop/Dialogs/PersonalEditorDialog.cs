using System.ComponentModel;
using System.Data;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Keeps a native form open through validation, awaited persistence and explicitly resolved CAS conflicts.</summary>
internal abstract class PersonalEditorDialog<TDraft, TItem> : DialogWindow where TDraft : class where TItem : class, IPersonalItem
{
    protected readonly TextBox ItemTitle = new() { MaxLength = 200 };
    protected readonly TextBox Notes = new() { MaxLength = 10_000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 88, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    protected readonly StackPanel Form = new();
    protected Guid ItemId { get; }
    private readonly Func<TDraft, long, Task<TItem>> saveItem;
    private readonly Func<Guid, Task<TItem?>> reloadItem;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Focusable = true, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button save;
    private readonly Button cancel;
    private readonly Button reload;
    private bool saving;
    private bool needsReload;
    private bool blockedByTrash;
    private long expectedVersion;

    /// <summary>Creates a modal editor whose owner already holds the native navigation reservation.</summary>
    protected PersonalEditorDialog(Window owner, string headingKey, TItem? item, Func<TDraft, long, Task<TItem>> saveItem,
        Func<Guid, Task<TItem?>> reloadItem, double width = 700) : base(owner, PersonalUi.Text[headingKey], width)
    {
        this.saveItem = saveItem;
        this.reloadItem = reloadItem;
        ItemId = item?.Id ?? Guid.NewGuid();
        expectedVersion = item?.Version ?? 0;
        Form.Children.Add(PersonalUi.Caption(headingKey, 24));
        TextBlock scope = PersonalUi.Caption("personalSync.editorLocal", 12, true);
        scope.Margin = new Thickness(0, 8, 0, 20);
        Form.Children.Add(scope);
        Form.Children.Add(PersonalUi.Field("personal.title", ItemTitle));
        save = PersonalUi.Button("personal.save", SaveClicked, primary: true);
        save.IsDefault = true;
        cancel = PersonalUi.Button("common.cancel", CancelClicked);
        cancel.IsCancel = true;
        reload = PersonalUi.Button("personal.reloadDiscard", ReloadClicked);
        reload.Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        Closing += PreventPendingClose;
        Loaded += FocusTitle;
    }

    /// <summary>Completes the derived form without invoking virtual input readers during construction.</summary>
    protected void CompleteForm(TItem? initial)
    {
        Form.Children.Add(PersonalUi.Field("personal.notes", Notes));
        Form.Children.Add(status);
        WrapPanel actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        actions.Children.Add(reload);
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        SetBody(new DialogContentLayout(Form, actions));
        if (initial is not null) { ApplySnapshot(initial); }
    }

    /// <summary>Loads only explicit initial or user-requested current data, never after a failed save.</summary>
    private void ApplySnapshot(TItem item)
    {
        (string title, string notes) = item switch
        {
            PersonalTask task => (task.Title, task.Notes),
            PersonalCalendarEvent calendar => (calendar.Title, calendar.Notes),
            PersonalExam exam => (exam.Title, exam.Notes),
            _ => throw new InvalidOperationException("Unsupported personal editor snapshot."),
        };
        ItemTitle.Text = title;
        Notes.Text = notes;
        expectedVersion = item.Version;
        blockedByTrash = item.IsTrashed;
        LoadSpecific(item);
    }

    /// <summary>Reads current raw fields without changing them on failure.</summary>
    protected abstract bool TryRead(out TDraft? draft, out string errorKey);
    /// <summary>Loads type-specific fields after an explicit snapshot change.</summary>
    protected abstract void LoadSpecific(TItem item);
    private void FocusTitle(object sender, RoutedEventArgs e) => ItemTitle.Focus();
    private void CancelClicked(object sender, RoutedEventArgs e) { if (!saving) { DialogResult = false; } }
    private void PreventPendingClose(object? sender, CancelEventArgs e) { if (saving) { e.Cancel = true; } }

    /// <summary>Awaits the real write; failed forms retain every field and conflicts require an explicit reload before retrying.</summary>
    private async void SaveClicked(object sender, RoutedEventArgs e)
    {
        if (saving || needsReload || blockedByTrash) { return; }
        if (string.IsNullOrWhiteSpace(ItemTitle.Text)) { ShowStatus("personal.titleRequired"); ItemTitle.Focus(); return; }
        if (!TryRead(out TDraft? draft, out string error)) { ShowStatus(error); return; }
        SetSaving(true);
        try
        {
            Exception? failure = await PersonalFailurePolicy.TryCompleteAsync(() => saveItem(draft!, expectedVersion),
                () => { saving = false; DialogResult = true; });
            if (failure is DBConcurrencyException)
            {
                needsReload = true;
                reload.Visibility = Visibility.Visible;
                ShowStatus("personal.conflictForm");
            }
            else if (failure is not null) { ShowStatus(PersonalFailurePolicy.FormMessage(failure)); }
        }
        finally { SetSaving(false); }
    }

    /// <summary>Only this explicit action discards a stale form and loads the current record; it never saves automatically.</summary>
    private async void ReloadClicked(object sender, RoutedEventArgs e)
    {
        if (saving) { return; }
        SetSaving(true);
        try
        {
            TItem? current = await reloadItem(ItemId);
            if (current is null) { ShowStatus("personal.missing"); return; }
            ApplySnapshot(current);
            needsReload = false;
            reload.Visibility = Visibility.Collapsed;
            ShowStatus(blockedByTrash ? "personal.restoreFirst" : "personal.reloaded");
        }
        catch (Exception error) when (IsFormError(error))
        { ShowStatus(error is InvalidDataException ? "personal.invalidArchiveForm" : "personal.loadFailed"); }
        finally { SetSaving(false); }
    }

    private void SetSaving(bool value)
    {
        saving = value;
        Form.IsEnabled = !value;
        save.IsEnabled = !value && !needsReload && !blockedByTrash;
        cancel.IsEnabled = !value;
        reload.IsEnabled = !value;
        if (value) { status.Text = PersonalUi.Text["personal.saving"]; }
    }
    private void ShowStatus(string key) { status.Text = PersonalUi.Text[key]; status.Focus(); }
    private static bool IsFormError(Exception error) => PersonalFailurePolicy.IsExpected(error);
}
