using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Desktop.Personal;
using StudyDesk.Desktop.Synchronization;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Owns every paginated center-history request and drains its original task before the modal can close.</summary>
internal sealed class PersonalSyncHistoryDialog : DialogWindow, IDisposable
{
    private readonly PersonalSyncCoordinator requests = new();
    private readonly PersonalBinding binding;
    private readonly Func<string, long?, long?, CancellationToken, Task<PersonalHistoryPage>> readPage;
    private readonly ComboBox category = new() { MinWidth = 220, Margin = new Thickness(0, 10, 0, 12) };
    private readonly ListBox rows = new() { MinHeight = 100, MaxHeight = 180, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox detail = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 130, MaxHeight = 250, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button refresh;
    private readonly Button older;
    private long? throughCursor;
    private long? nextBefore;
    private bool closing;
    private bool closeApproved;
    private bool disposed;

    internal PersonalSyncHistoryDialog(Window owner, string recordTitle, PersonalBinding binding,
        Func<string, long?, long?, CancellationToken, Task<PersonalHistoryPage>> readPage)
        : base(owner, PersonalUi.Text["personalSync.centerHistory"], 820)
    {
        this.binding = binding;
        this.readPage = readPage;
        StackPanel body = new();
        body.Children.Add(PersonalUi.Caption("personalSync.centerHistory", 24));
        body.Children.Add(new TextBlock { Text = recordTitle, TextWrapping = TextWrapping.Wrap, FontSize = 17, Margin = new Thickness(0, 8, 0, 8) });
        body.Children.Add(PersonalUi.Caption("personalSync.historyRetained", 13, true));
        foreach (string value in new[] { "accepted", "legacy", "recovery" })
        {
            ComboBoxItem option = new() { Tag = value };
            PersonalUi.Bind(option, ContentControl.ContentProperty, PersonalSyncHistoryPresentation.CategoryKey(value));
            category.Items.Add(option);
        }
        category.SelectedIndex = 0;
        AutomationProperties.SetName(category, PersonalUi.Text["personalSync.historyCategory"]);
        body.Children.Add(category);
        FrameworkElementFactory label = new(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(PersonalHistoryRow.Label)));
        label.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        label.SetValue(MarginProperty, new Thickness(6));
        rows.ItemTemplate = new DataTemplate { VisualTree = label };
        AutomationProperties.SetName(rows, PersonalUi.Text["personalSync.centerHistory"]);
        AutomationProperties.SetName(detail, PersonalUi.Text["personalSync.originalRecord"]);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        body.Children.Add(rows);
        body.Children.Add(detail);
        body.Children.Add(status);
        WrapPanel actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        refresh = PersonalUi.Button("personal.refresh", async (_, _) => await LoadAsync(null, true));
        older = PersonalUi.Button("history.older", async (_, _) => { if (nextBefore.HasValue) { await LoadAsync(nextBefore, false); } });
        actions.Children.Add(refresh);
        actions.Children.Add(older);
        actions.Children.Add(PersonalUi.Button("personal.close", (_, _) => Close()));
        SetBody(new DialogContentLayout(body, actions, 680));
        rows.SelectionChanged += (_, _) => { if (rows.SelectedItem is PersonalHistoryRow row) { detail.Text = row.Detail; } };
        category.SelectionChanged += async (_, _) =>
        {
            if (!closing && !requests.IsRunning)
            {
                rows.ItemsSource = null;
                detail.Clear();
                nextBefore = null;
                await LoadAsync(null, false);
            }
        };
        Loaded += async (_, _) => await LoadAsync(null, true);
        Closing += GuardClosing;
        Closed += (_, _) => Dispose();
        UpdateButtons();
    }

    private async Task LoadAsync(long? before, bool resetWindow)
    {
        if (closing || disposed || requests.IsRunning || category.SelectedItem is not ComboBoxItem { Tag: string selected }) { return; }
        long? requestedThrough = resetWindow ? null : throughCursor;
        Task<bool> loading = requests.TryRunAsync(async token =>
        {
            status.Text = PersonalUi.Text["history.loadingList"];
            try
            {
                PersonalHistoryPage page = await readPage(selected, requestedThrough, before, token);
                if (closing || disposed) { return; }
                PersonalHistoryRow[] materialized = page.Entries.Select(entry => PersonalSyncHistoryPresentation.Create(binding, entry, PersonalUi.Text)).ToArray();
                throughCursor = page.ThroughCursor;
                nextBefore = page.NextBeforeCursor;
                rows.ItemsSource = materialized;
                detail.Text = PersonalUi.Text["history.selectRevision"];
                status.Text = page.Entries.Count == 0 ? PersonalUi.Text["personalSync.historyEmpty"] : PersonalUi.Text.Format("history.shownCount", page.Entries.Count);
            }
            catch (Exception error) when (PersonalFailurePolicy.IsExpected(error) || error is System.Net.Http.HttpRequestException)
            { if (!closing && !disposed) { status.Text = PersonalUi.Text[PersonalSyncPresentation.ErrorKey(error)]; } }
        });
        UpdateButtons();
        await loading;
        if (!closing && !disposed) { UpdateButtons(); }
    }

    private void UpdateButtons()
    {
        bool ready = !requests.IsRunning && !closing && !disposed;
        category.IsEnabled = refresh.IsEnabled = ready;
        older.IsEnabled = ready && nextBefore.HasValue;
    }

    private async void GuardClosing(object? sender, CancelEventArgs e)
    {
        if (closeApproved) { return; }
        if (closing) { e.Cancel = true; return; }
        if (!requests.IsRunning) { closeApproved = true; return; }
        e.Cancel = true;
        closing = true;
        UpdateButtons();
        try { await requests.StopAsync(); }
        catch (Exception error) when (PersonalFailurePolicy.IsExpected(error)) { status.Text = PersonalUi.Text[PersonalSyncPresentation.ErrorKey(error)]; }
        closeApproved = true;
        Close();
    }

    public void Dispose()
    {
        if (disposed) { return; }
        requests.CompleteIdleShutdown();
        disposed = true;
        GC.SuppressFinalize(this);
    }
}
