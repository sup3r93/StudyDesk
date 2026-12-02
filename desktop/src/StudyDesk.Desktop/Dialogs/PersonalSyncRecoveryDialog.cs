using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Browses bounded retained originals as inert selectable text; no restore, resubmit or accepted-history promotion exists here.</summary>
internal sealed class PersonalSyncRecoveryDialog : DialogWindow, IDisposable
{
    private readonly Func<string?, CancellationToken, Task<PersonalRecoveryPage>> readPage;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ListBox items = new() { MaxHeight = 180, MinHeight = 110, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox preview = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button older;
    private readonly Button refresh;
    private PersonalRecoveryPage page;
    private bool loading;
    private bool disposed;
    private bool closeAfterLoad;
    private sealed record Row(PersonalRecoveryRevision Revision, string Label);

    internal PersonalSyncRecoveryDialog(Window owner, PersonalRecoveryPage initial,
        Func<string?, CancellationToken, Task<PersonalRecoveryPage>> readPage)
        : base(owner, PersonalUi.Text["personalSync.recovery"], 800)
    {
        this.readPage = readPage;
        page = initial;
        StackPanel body = new();
        body.Children.Add(PersonalUi.Caption("personalSync.recovery", 24));
        TextBlock hint = PersonalUi.Caption("personalSync.recoveryHint", 13, true);
        hint.Margin = new Thickness(0, 12, 0, 16);
        body.Children.Add(hint);
        FrameworkElementFactory label = new(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(Row.Label)));
        label.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        label.SetValue(MarginProperty, new Thickness(6));
        items.ItemTemplate = new DataTemplate { VisualTree = label };
        AutomationProperties.SetName(items, PersonalUi.Text["personalSync.recovery"]);
        AutomationProperties.SetName(preview, PersonalUi.Text["personalSync.originalRecord"]);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        body.Children.Add(items);
        body.Children.Add(PersonalUi.Caption("personalSync.originalRecord", 14));
        body.Children.Add(preview);
        body.Children.Add(status);
        WrapPanel actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        refresh = PersonalUi.Button("personal.refresh", async (_, _) => await LoadAsync(null));
        older = PersonalUi.Button("history.older", async (_, _) => { if (page.NextBeforeRevisionId is string cursor) { await LoadAsync(cursor); } });
        actions.Children.Add(refresh);
        actions.Children.Add(older);
        actions.Children.Add(PersonalUi.Button("personal.close", (_, _) => Close()));
        SetBody(new DialogContentLayout(body, actions, 680));
        items.SelectionChanged += SelectionChanged;
        Closing += GuardClosing;
        Closed += (_, _) => Dispose();
        ApplyPage(initial);
    }

    private async Task LoadAsync(string? cursor)
    {
        if (loading) { return; }
        loading = true;
        refresh.IsEnabled = older.IsEnabled = false;
        status.Text = PersonalUi.Text["history.loadingList"];
        try
        {
            PersonalRecoveryPage loaded = await readPage(cursor, lifetime.Token);
            if (!closeAfterLoad) { ApplyPage(loaded); }
        }
        catch (Exception error) when (PersonalFailurePolicy.IsExpected(error)) { status.Text = PersonalUi.Text[PersonalSyncPresentation.ErrorKey(error)]; }
        finally
        {
            loading = false;
            refresh.IsEnabled = true;
            older.IsEnabled = page.NextBeforeRevisionId is not null;
            if (closeAfterLoad) { Close(); }
        }
    }

    private void ApplyPage(PersonalRecoveryPage loaded)
    {
        page = loaded;
        items.ItemsSource = loaded.Items.Select(item => new Row(item, RevisionLabel(item))).ToArray();
        preview.Text = PersonalUi.Text["history.selectRevision"];
        status.Text = loaded.Items.Count == 0 ? PersonalUi.Text["personalSync.recoveryEmpty"] : PersonalUi.Text.Format("history.shownCount", loaded.Items.Count);
        older.IsEnabled = loaded.NextBeforeRevisionId is not null;
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (items.SelectedItem is not Row row) { return; }
        try
        {
            IPersonalItem snapshot = PersonalSnapshotCodec.Decode(row.Revision.Kind, row.Revision.SnapshotJson);
            preview.Text = PersonalSyncPresentation.RecordText(snapshot, PersonalUi.Text);
            status.Text = PersonalUi.Text["personalSync.recoveryState." + row.Revision.State];
        }
        catch (Exception error) when (PersonalFailurePolicy.IsExpected(error)) { status.Text = PersonalUi.Text[PersonalSyncPresentation.ErrorKey(error)]; }
    }

    /// <summary>Distinguishes retained copies using their original version and UTC time, without exposing technical identities.</summary>
    private static string RevisionLabel(PersonalRecoveryRevision revision)
    {
        IPersonalItem snapshot = PersonalSnapshotCodec.Decode(revision.Kind, revision.SnapshotJson);
        string title = snapshot switch
        {
            PersonalTask task => task.Title,
            PersonalCalendarEvent calendar => calendar.Title,
            PersonalExam exam => exam.Title,
            _ => throw new InvalidOperationException("The personal recovery record kind is unsupported."),
        };
        return title + " · " + PersonalUi.Text["personalSync.recoveryState." + revision.State] + Environment.NewLine
            + PersonalUi.Text.Format("personalSync.issueOriginalVersion", snapshot.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
                snapshot.UpdatedAtUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Dispose()
    {
        if (disposed) { return; }
        if (loading) { throw new InvalidOperationException("The personal recovery query must finish before disposal."); }
        disposed = true;
        lifetime.Dispose();
        GC.SuppressFinalize(this);
    }

    private void GuardClosing(object? sender, CancelEventArgs e)
    {
        if (!loading) { return; }
        e.Cancel = true;
        closeAfterLoad = true;
        lifetime.Cancel();
    }
}
