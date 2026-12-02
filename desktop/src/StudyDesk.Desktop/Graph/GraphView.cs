using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Graph;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop.Graph;

/// <summary>Displays real offline note relationships with a keyboard-accessible list alongside the visual graph.</summary>
public sealed class GraphView : UserControl
{
    private readonly ComboBox space = new() { MinWidth = 160, MaxWidth = 240, DisplayMemberPath = "Title" };
    private readonly TextBox search = new() { MinWidth = 150, MaxWidth = 300 };
    private readonly TextBlock searchLabel = new() { FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock title = new() { FontSize = 26, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBlock hint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
    private readonly Canvas scene = new() { Width = 240, Height = 180, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private GraphSceneBounds sceneBounds = GraphSceneBounds.Create([]);
    private bool fitToViewport = true;
    private readonly ScrollViewer viewport = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ListBox list = new() { DisplayMemberPath = "Caption", MinWidth = 180, MaxWidth = 280 };
    private readonly Button zoomIn = new(), zoomOut = new(), fit = new(), open = new() { IsEnabled = false };
    private readonly CheckBox showList = new() { IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly ScaleTransform zoom = new(1, 1);
    private IReadOnlyList<SpaceDto> spaces = [];
    private IReadOnlyList<PageDto> pages = [];
    private CancellationTokenSource? refresh;
    private bool changing;
    private bool subscribed;
    private Point? panStart;
    private double horizontalStart, verticalStart;

    /// <summary>Builds native controls only; no application window or network surface is created.</summary>
    public GraphView()
    {
        Grid root = new() { Margin = new Thickness(24) };
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(title);
        WrapPanel toolbar = new() { Margin = new Thickness(0, 16, 0, 0) };
        StackPanel queryField = new();
        queryField.Children.Add(searchLabel);
        queryField.Children.Add(search);
        AutomationProperties.SetLabeledBy(search, searchLabel);
        foreach (FrameworkElement control in new FrameworkElement[] { space, queryField, zoomOut, zoomIn, fit, showList })
        {
            control.Margin = new Thickness(0, 0, 10, 8);
            control.VerticalAlignment = VerticalAlignment.Bottom;
            toolbar.Children.Add(control);
        }
        Grid.SetRow(toolbar, 1); root.Children.Add(toolbar);
        Grid.SetRow(status, 2); root.Children.Add(status);
        Grid.SetRow(hint, 3); root.Children.Add(hint);
        Grid body = new();
        body.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        scene.LayoutTransform = zoom;
        scene.Background = Brushes.Transparent;
        viewport.HorizontalContentAlignment = HorizontalAlignment.Center;
        viewport.VerticalContentAlignment = VerticalAlignment.Center;
        viewport.Content = scene;
        viewport.SizeChanged += (_, _) => { if (fitToViewport) { Fit(); } };
        body.Children.Add(viewport);
        DockPanel accessible = new() { Margin = new Thickness(16, 0, 0, 0) };
        open.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(open, Dock.Bottom);
        accessible.Children.Add(open);
        accessible.Children.Add(list);
        Grid.SetColumn(accessible, 1); body.Children.Add(accessible);
        showList.Checked += (_, _) => accessible.Visibility = Visibility.Visible;
        showList.Unchecked += (_, _) => accessible.Visibility = Visibility.Collapsed;
        Grid.SetRow(body, 4); root.Children.Add(body);
        Content = root;
        status.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        hint.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        searchLabel.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        search.MaxLength = 200;
        search.TextChanged += (_, _) => StartRefresh();
        space.SelectionChanged += (_, _) => { if (!changing) { StartRefresh(); } };
        zoomIn.Click += (_, _) => SetZoom(zoom.ScaleX * 1.2);
        zoomOut.Click += (_, _) => SetZoom(zoom.ScaleX / 1.2);
        fit.Click += (_, _) => Fit();
        open.Click += (_, _) => OpenSelected();
        list.SelectionChanged += (_, _) => open.IsEnabled = list.SelectedItem is NodeOption;
        list.MouseDoubleClick += (_, _) => OpenSelected();
        list.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; } };
        viewport.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            { SetZoom(zoom.ScaleX * (e.Delta > 0 ? 1.1 : 1 / 1.1)); e.Handled = true; }
        };
        scene.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                panStart = e.GetPosition(viewport);
                horizontalStart = viewport.HorizontalOffset; verticalStart = viewport.VerticalOffset;
                scene.CaptureMouse(); e.Handled = true;
            }
        };
        scene.MouseMove += (_, e) =>
        {
            if (panStart is Point start)
            {
                Point current = e.GetPosition(viewport);
                viewport.ScrollToHorizontalOffset(horizontalStart - current.X + start.X);
                viewport.ScrollToVerticalOffset(verticalStart - current.Y + start.Y);
            }
        };
        scene.MouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle) { panStart = null; scene.ReleaseMouseCapture(); }
        };
        Loaded += (_, _) =>
        {
            if (!subscribed) { LocalizationService.Instance.PropertyChanged += LanguageChanged; subscribed = true; }
            RefreshLabels();
            StartRefresh();
        };
        Unloaded += (_, _) =>
        {
            refresh?.Cancel();
            if (subscribed) { LocalizationService.Instance.PropertyChanged -= LanguageChanged; subscribed = false; }
        };
        RefreshLabels();
    }

    /// <summary>Requests normal host navigation; the host must apply its existing unsaved-document guard.</summary>
    public event EventHandler<Guid>? PageRequested;

    /// <summary>Replaces only the authorized local graph input; documents and study metadata are never edited.</summary>
    public void SetPages(IReadOnlyList<SpaceDto> availableSpaces, IReadOnlyList<PageDto> availablePages)
    {
        ArgumentNullException.ThrowIfNull(availableSpaces);
        ArgumentNullException.ThrowIfNull(availablePages);
        spaces = availableSpaces.ToArray();
        pages = availablePages.ToArray();
        RefreshLabels();
        StartRefresh();
    }

    /// <summary>Localizes controls while preserving user-written names, query and selected space.</summary>
    private void RefreshLabels()
    {
        LocalizationService language = LocalizationService.Instance;
        Guid? selected = (space.SelectedItem as SpaceOption)?.Id;
        changing = true;
        try
        {
            SpaceOption[] options = [new(null, language["graph.allSpaces"]),
                .. spaces.Where(value => !value.IsTrashed).Select(value => new SpaceOption(value.Id, value.Title))];
            space.ItemsSource = options;
            space.SelectedItem = options.FirstOrDefault(value => value.Id == selected) ?? options[0];
        }
        finally { changing = false; }
        title.Text = language["graph.title"];
        searchLabel.Text = language["graph.search"];
        hint.Text = language["graph.hint"];
        zoomIn.Content = "+"; zoomOut.Content = "−";
        fit.Content = language["graph.fit"];
        showList.Content = language["graph.list"];
        open.Content = language["graph.open"];
        foreach ((DependencyObject control, string key) in new (DependencyObject, string)[]
        {
            (space, "graph.space"), (search, "graph.search"), (zoomIn, "graph.zoomIn"),
            (zoomOut, "graph.zoomOut"), (fit, "graph.fit"), (list, "graph.list"), (open, "graph.open"),
        })
        {
            AutomationProperties.SetName(control, language[key]);
            if (control is FrameworkElement element) { element.ToolTip = language[key]; }
        }
    }

    /// <summary>Updates a localized graph without translating stored titles or resetting document state.</summary>
    private void LanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalizationService.CurrentLanguage)) { RefreshLabels(); StartRefresh(); }
    }

    /// <summary>Cancels a superseded projection before scheduling bounded layout work off the dispatcher.</summary>
    private async void StartRefresh()
    {
        if (changing) { return; }
        refresh?.Cancel();
        refresh?.Dispose();
        CancellationTokenSource request = new();
        refresh = request;
        CancellationToken token = request.Token;
        Guid? selected = (space.SelectedItem as SpaceOption)?.Id;
        string query = search.Text;
        IReadOnlyList<SpaceDto> selectedSpaces = spaces;
        IReadOnlyList<PageDto> selectedPages = pages;
        status.Text = LocalizationService.Instance["graph.loading"];
        try
        {
            await Task.Delay(120, token);
            var projection = await Task.Run(() =>
            {
                NoteGraphSnapshot snapshot = NoteGraph.Create(selectedSpaces, selectedPages, selected, query, token);
                return (Snapshot: snapshot, Points: NoteGraphLayout.Create(snapshot, token));
            }, token);
            if (token.IsCancellationRequested || refresh != request) { return; }
            Render(projection.Snapshot, projection.Points);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    /// <summary>Draws each known edge and note; labels are native text controls rather than executable markup.</summary>
    private void Render(NoteGraphSnapshot snapshot, IReadOnlyList<NoteGraphPoint> points)
    {
        LocalizationService language = LocalizationService.Instance;
        scene.Children.Clear();
        sceneBounds = GraphSceneBounds.Create(points);
        scene.Width = sceneBounds.Width;
        scene.Height = sceneBounds.Height;
        Dictionary<Guid, NoteGraphPoint> coordinates = points.ToDictionary(point => point.PageId,
            point => point with { X = point.X - sceneBounds.Left, Y = point.Y - sceneBounds.Top });
        foreach (NoteGraphEdge edge in snapshot.Edges)
        {
            NoteGraphPoint source = coordinates[edge.SourceId], target = coordinates[edge.TargetId];
            // Opaque relations retain the interactive palette contrast against the graph surface.
            Line line = new() { X1 = source.X, Y1 = source.Y, X2 = target.X, Y2 = target.Y, StrokeThickness = 1.5, IsHitTestVisible = false };
            line.SetResourceReference(Shape.StrokeProperty, "StudyDesk.InteractiveBorderBrush");
            scene.Children.Add(line);
        }
        foreach (NoteGraphNode node in snapshot.Nodes)
        {
            NoteGraphPoint point = coordinates[node.Page.Id];
            Ellipse dot = new() { Width = 14 + Math.Min(10, node.Degree), Height = 14 + Math.Min(10, node.Degree) };
            dot.SetResourceReference(Shape.FillProperty, node.Degree > 0 ? "StudyDesk.AccentBrush" : "StudyDesk.MutedTextBrush");
            Button button = new() { Width = 32, Height = 32, Content = dot, IsTabStop = false, ToolTip = node.Page.Title };
            button.SetResourceReference(StyleProperty, "StudyDesk.IconButton");
            AutomationProperties.SetName(button, node.Page.Title);
            Guid pageId = node.Page.Id;
            button.Click += (_, _) => PageRequested?.Invoke(this, pageId);
            Canvas.SetLeft(button, point.X - 16); Canvas.SetTop(button, point.Y - 16);
            scene.Children.Add(button);
            TextBlock label = new()
            {
                Text = node.Page.Title,
                Width = 160,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center,
                FontSize = 12,
                IsHitTestVisible = false
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.TextBrush");
            Canvas.SetLeft(label, point.X - 80); Canvas.SetTop(label, point.Y + 18);
            scene.Children.Add(label);
        }
        list.ItemsSource = snapshot.Nodes.Select(node => new NodeOption(node.Page.Id,
            node.Page.Title + " · " + language.FormatCount("graph.links", node.Degree))).ToArray();
        open.IsEnabled = list.SelectedItem is NodeOption;
        status.Text = snapshot.Nodes.Count == 0 ? language["graph.empty"] : language.Format("graph.summary", language.FormatCount("graph.notes", snapshot.Nodes.Count), language.FormatCount("graph.links", snapshot.Edges.Count));
        if (snapshot.IsTruncated) { status.Text += " · " + language["graph.limited"]; }
        if (snapshot.MissingLinks > 0) { status.Text += " · " + language.Format("graph.unresolved", snapshot.MissingLinks); }
        if (snapshot.UnreadableDocuments > 0) { status.Text += " · " + language.Format("graph.unreadable", snapshot.UnreadableDocuments); }
        Fit();
    }

    /// <summary>Provides a keyboard path independent of mouse hit-testing on graph dots.</summary>
    private void OpenSelected()
    {
        if (list.SelectedItem is NodeOption selected) { PageRequested?.Invoke(this, selected.Id); }
    }

    /// <summary>Bounds purely visual zoom; no graph position or note body is persisted.</summary>
    private void SetZoom(double value, bool automatic = false)
    {
        fitToViewport = automatic;
        zoom.ScaleX = zoom.ScaleY = Math.Clamp(value, .2, 2.5);
    }

    /// <summary>Fits the actual occupied scene without reducing a lone note to a tiny label on an empty canvas.</summary>
    private void Fit()
    {
        if (viewport.ActualWidth > 0 && viewport.ActualHeight > 0)
        { SetZoom(sceneBounds.FitZoom(viewport.ActualWidth, viewport.ActualHeight), automatic: true); }
    }

    /// <summary>Retains stable filter identity separately from its user-authored display name.</summary>
    private sealed record SpaceOption(Guid? Id, string Title);
    /// <summary>Retains a keyboard-openable identity separately from the localized list caption.</summary>
    private sealed record NodeOption(Guid Id, string Caption);
}
