using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Desktop.History;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Personal;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Browses local saved revisions only; it cannot restore, export, edit, render HTML or open any external resource.</summary>
internal sealed class PageRevisionHistoryDialog : DialogWindow
{
    private readonly SqliteLocalWorkspaceStore store;
    private readonly RevisionHistoryState state;
    private readonly LocalizationService text;
    private readonly ListBox revisions = new() { Height = 150, Margin = new Thickness(0, 6, 0, 12) };
    private readonly TextBlock listStatus = Plain("");
    private readonly TextBlock detailStatus = Plain("");
    private readonly TextBox title = ReadOnlyText();
    private readonly TextBox preview = ReadOnlyText();
    private readonly StackPanel previewBody = new();
    private readonly StackPanel warnings = new();
    private readonly Button refresh;
    private readonly Button older;
    private readonly Button retryList;
    private readonly Button retryDetail;
    private readonly Button close;
    private IReadOnlyList<PageRevisionSummary>? displayedItems;
    private CancellationTokenSource? listCancellation;
    private CancellationTokenSource? detailCancellation;
    private sealed record RevisionRow(PageRevisionSummary Revision, string Label);

    internal PageRevisionHistoryDialog(Window owner, SqliteLocalWorkspaceStore store, Guid pageId)
        : base(owner, LocalizationService.Instance["history.title"], 900)
    {
        ArgumentNullException.ThrowIfNull(store);
        this.store = store; state = new RevisionHistoryState(pageId);
        text = new LocalizationService(LocalizationService.Instance.CurrentLanguage);
        StackPanel form = new();
        form.Children.Add(new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        form.Children.Add(Plain(text["history.description"]));
        TextBlock unsaved = Plain(text["history.unsaved"]); unsaved.FontWeight = FontWeights.SemiBold; form.Children.Add(unsaved);
        form.Children.Add(Plain(text["history.localOnly"]));
        WrapPanel actions = new() { Margin = new Thickness(0, 4, 0, 8) };
        refresh = CreateButton("history.refresh", async (_, _) => await LoadListAsync(state.Refresh));
        older = CreateButton("history.older", async (_, _) => await LoadListAsync(state.Previous));
        retryList = CreateButton("history.retryList", async (_, _) => await LoadListAsync(state.RetryList));
        actions.Children.Add(refresh); actions.Children.Add(older); actions.Children.Add(retryList); form.Children.Add(actions);
        AutomationProperties.SetLiveSetting(listStatus, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(revisions, text["history.title"]);
        VirtualizingStackPanel.SetIsVirtualizing(revisions, true);
        VirtualizingStackPanel.SetVirtualizationMode(revisions, VirtualizationMode.Recycling);
        revisions.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ScrollViewer.SetHorizontalScrollBarVisibility(revisions, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(revisions, ScrollBarVisibility.Auto);
        FrameworkElementFactory rowText = new(typeof(TextBlock));
        rowText.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        rowText.SetBinding(TextBlock.TextProperty, new Binding(nameof(RevisionRow.Label)) { Mode = BindingMode.OneWay });
        revisions.ItemTemplate = new DataTemplate { VisualTree = rowText };
        revisions.SelectionChanged += async (_, _) =>
        {
            if (!state.IsClosed && !state.IsClosing && !state.IsLoadingList && revisions.SelectedItem is RevisionRow row)
            { await LoadDetailAsync(row.Revision.Version); }
        };
        form.Children.Add(listStatus); form.Children.Add(revisions);
        AutomationProperties.SetLiveSetting(detailStatus, AutomationLiveSetting.Polite);
        form.Children.Add(detailStatus);
        retryDetail = CreateButton("history.retryDetail", async (_, _) =>
        { if (state.SelectedVersion.HasValue) { await LoadDetailAsync(state.SelectedVersion.Value); } });
        form.Children.Add(retryDetail);
        previewBody.Children.Add(Plain(text["history.titleLabel"]));
        AutomationProperties.SetName(title, text["history.titleLabel"]); title.MaxHeight = 72;
        previewBody.Children.Add(title);
        previewBody.Children.Add(Plain(text["history.preview"]));
        previewBody.Children.Add(Plain(text["history.previewHint"]));
        preview.Height = 220; preview.MinHeight = 120; preview.FontFamily = new FontFamily("Consolas");
        AutomationProperties.SetName(preview, text["history.preview"]); previewBody.Children.Add(preview);
        form.Children.Add(previewBody); form.Children.Add(warnings);
        close = CreateButton("history.close", (_, _) => Close());
        WrapPanel footer = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        footer.Children.Add(close); SetBody(new DialogContentLayout(form, footer, 520));
        Closing += CloseQueries;
        Loaded += async (_, _) => { refresh.Focus(); await LoadListAsync(state.Refresh); };
        RefreshUi();
    }

    // Each task owns its CTS until its await completes; replacement and closing only request cancellation.
    private async Task LoadListAsync(Func<RevisionListRequest> begin)
    {
        if (state.IsClosed || state.IsClosing) { return; }
        RevisionListRequest request = begin();
        listCancellation?.Cancel(); detailCancellation?.Cancel();
        CancellationTokenSource owned = new(); listCancellation = owned; RefreshUi();
        try
        {
            PageRevisionPage page = await Task.Run(() => store.GetPageRevisionsAsync(request.PageId, request.BeforeVersion,
                RevisionHistoryState.PageSize, owned.Token), owned.Token);
            if (state.CompleteList(request, page)) { RefreshUi(); }
        }
        catch (Exception error) when (error is JsonException || PersonalFailurePolicy.IsExpected(error))
        { if (state.FailList(request)) { RefreshUi(); } }
        finally { if (ReferenceEquals(listCancellation, owned)) { listCancellation = null; } owned.Dispose(); FinishWorker(); }
    }
    private async Task LoadDetailAsync(long version)
    {
        if (state.IsClosed || state.IsClosing || state.IsLoadingList) { return; }
        RevisionDetailRequest request = state.Select(version);
        detailCancellation?.Cancel();
        CancellationTokenSource owned = new(); detailCancellation = owned; RefreshUi();
        try
        {
            RevisionHistoryPreview? result = await Task.Run(async () =>
            {
                PageRevisionDetail? detail = await store.GetPageRevisionAsync(request.PageId, request.Version, owned.Token).ConfigureAwait(false);
                owned.Token.ThrowIfCancellationRequested();
                return detail is null ? null : RevisionHistoryPresentation.Create(detail, request.PageId, request.Version, text.CurrentLanguage, owned.Token);
            }, owned.Token);
            if (state.CompleteDetail(request, result)) { RefreshUi(); }
        }
        catch (Exception error) when (error is JsonException || PersonalFailurePolicy.IsExpected(error))
        { if (state.FailDetail(request)) { RefreshUi(); } }
        finally { if (ReferenceEquals(detailCancellation, owned)) { detailCancellation = null; } owned.Dispose(); FinishWorker(); }
    }
    private void CloseQueries(object? sender, CancelEventArgs e)
    {
        if (state.IsClosed) { return; }
        bool drained = state.RequestClose();
        listCancellation?.Cancel(); detailCancellation?.Cancel();
        if (drained) { state.FinishClose(); return; }
        e.Cancel = true; RefreshUi();
    }
    private void FinishWorker()
    {
        if (!state.WorkerFinished()) { return; }
        state.FinishClose(); Close();
    }

    private void RefreshUi()
    {
        if (state.IsClosed) { return; }
        if (state.IsClosing)
        {
            refresh.IsEnabled = false; older.IsEnabled = false; retryList.IsEnabled = false; retryDetail.IsEnabled = false; close.IsEnabled = false;
            revisions.IsEnabled = false; listStatus.Text = text["history.closing"]; detailStatus.Text = ""; return;
        }
        if (!ReferenceEquals(displayedItems, state.Items))
        {
            displayedItems = state.Items;
            revisions.ItemsSource = state.Items.Select(item => new RevisionRow(item, RevisionHistoryPresentation.ItemLabel(item, text))).ToArray();
        }
        if (!state.SelectedVersion.HasValue) { revisions.SelectedIndex = -1; }
        revisions.IsEnabled = !state.IsLoadingList;
        revisions.Visibility = state.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        older.IsEnabled = !state.IsLoadingList && !state.ListFailed && state.NextBeforeVersion.HasValue;
        retryList.Visibility = state.ListFailed ? Visibility.Visible : Visibility.Collapsed;
        listStatus.Text = state.IsLoadingList ? text["history.loadingList"] : state.ListFailed ? text["history.listError"]
            : state.Items.Count == 0 ? text["history.empty"] : text.Format("history.shownCount", state.Items.Count.ToString("N0", text.Culture));
        detailStatus.Visibility = state.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        detailStatus.Text = state.DetailState switch
        {
            RevisionDetailState.Loading => text["history.loadingDetail"],
            RevisionDetailState.Unavailable => text["history.previewUnavailable"],
            RevisionDetailState.Missing => text["history.detailMissing"],
            RevisionDetailState.Error => text["history.detailError"],
            RevisionDetailState.Ready => "",
            _ => text["history.selectRevision"],
        };
        retryDetail.Visibility = state.DetailState == RevisionDetailState.Error ? Visibility.Visible : Visibility.Collapsed;
        RevisionHistoryPreview? value = state.Preview;
        bool available = value?.IsAvailable == true;
        previewBody.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        title.Text = available ? value!.Title : ""; preview.Text = available ? value!.Text : "";
        warnings.Children.Clear();
        if (value is null) { return; }
        if (value.ImagesOmitted) { warnings.Children.Add(Plain(text["history.imagesOmitted"])); }
        if (value.Abbreviated) { warnings.Children.Add(Plain(text["history.abbreviated"])); }
        if (value.WarningKeys.Count != 0)
        {
            TextBlock heading = Plain(text["history.warnings"]); heading.FontWeight = FontWeights.SemiBold; warnings.Children.Add(heading);
            foreach (string key in value.WarningKeys) { warnings.Children.Add(Plain("• " + text[key])); }
        }
    }
    private Button CreateButton(string key, RoutedEventHandler handler)
    {
        Button button = new() { Content = text[key], Margin = new Thickness(0, 0, 10, 8), Padding = new Thickness(12, 7, 12, 7) };
        AutomationProperties.SetName(button, text[key]); button.Click += handler; return button;
    }
    private static TextBlock Plain(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), FontSize = 13 };
    private static TextBox ReadOnlyText() => new()
    {
        IsReadOnly = true,
        IsReadOnlyCaretVisible = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Margin = new Thickness(0, 0, 0, 10),
        Padding = new Thickness(8)
    };
}
