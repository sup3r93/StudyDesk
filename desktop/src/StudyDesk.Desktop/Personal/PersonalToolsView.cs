using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Personal;

internal enum PersonalSection { Tasks, Calendar, Exams }
internal enum PersonalCommand { Create, Edit, Trash, Complete, History, Refresh, ConnectSync, Synchronize, CancelSync, ReviewSync, Recovery, CenterHistory }
internal sealed class PersonalCommandEventArgs(PersonalCommand command, IPersonalItem? item) : EventArgs
{
    internal PersonalCommand Command { get; } = command;
    internal IPersonalItem? Item { get; } = item;
}
internal sealed record PersonalRow(IPersonalItem Item, string Title, string Detail)
{
    public string DisplayText => Title + " · " + Detail;
    public override string ToString() => DisplayText;
}

/// <summary>Shows three real local tools in one bounded native surface; all writes stay in the owner's reserved command pipeline.</summary>
internal sealed class PersonalToolsView : UserControl
{
    private readonly TextBlock heading = new() { FontSize = 28, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock summary = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBlock dayHeading = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBlock empty = new() { TextWrapping = TextWrapping.Wrap, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border emptySurface = new() { MinHeight = 96, Padding = new Thickness(20), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
    private readonly ListBox rows = new() { MinHeight = 210, MaxHeight = 500, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox trash = new() { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 16, 12) };
    private readonly ComboBox state = new() { MinWidth = 150 };
    private readonly ComboBox order = new() { MinWidth = 160 };
    private readonly StackPanel stateField;
    private readonly StackPanel orderField;
    private readonly ComboBox displayZone = new() { MinWidth = 230, MaxWidth = 300, MaxDropDownHeight = 240, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly System.Windows.Controls.Calendar month = new() { SelectionMode = CalendarSelectionMode.SingleDate, IsTodayHighlighted = true, Margin = new Thickness(0, 0, 0, 14), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Grid calendarLayout = new();
    private readonly StackPanel calendarTools = new();
    private readonly StackPanel day = new();
    private readonly WrapPanel filters = new();
    private readonly Button create;
    private readonly Button edit;
    private readonly Button complete;
    private readonly Button history;
    private readonly Button trashAction;
    private readonly TextBlock disclaimer;
    private readonly TextBlock synchronizationState = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBlock synchronizationNotice = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Button connectSync;
    private readonly Button synchronize;
    private readonly Button cancelSync;
    private readonly Button reviewSync;
    private readonly Button recovery;
    private readonly Button centerHistory;
    private PersonalSyncView? syncView;
    private bool syncRunning;
    private bool centerConfigured;
    private string? syncNoticeKey;
    private IReadOnlyList<PersonalTask> tasks = [];
    private IReadOnlyList<PersonalCalendarEvent> events = [];
    private IReadOnlyList<PersonalExam> exams = [];
    private bool refreshing;
    private string query = string.Empty;
    private bool available = true;
    internal PersonalSection Section { get; private set; }
    internal DateOnly SelectedDate => DateOnly.FromDateTime(month.SelectedDate ?? month.DisplayDate);
    internal event EventHandler<PersonalCommandEventArgs>? CommandRequested;

    internal PersonalToolsView()
    {
        MaxWidth = 1500;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        StackPanel content = new() { Margin = new Thickness(28, 24, 28, 24) };
        content.Children.Add(heading);
        synchronizationState.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        synchronizationNotice.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        AutomationProperties.SetLiveSetting(synchronizationState, AutomationLiveSetting.Polite);
        content.Children.Add(synchronizationState);
        content.Children.Add(synchronizationNotice);
        WrapPanel synchronizationActions = new() { Margin = new Thickness(0, 0, 0, 12) };
        connectSync = Action("personalSync.connect", PersonalCommand.ConnectSync);
        synchronize = Action("personalSync.synchronize", PersonalCommand.Synchronize);
        cancelSync = Action("personalSync.cancel", PersonalCommand.CancelSync);
        reviewSync = Action("personalSync.reviewIssues", PersonalCommand.ReviewSync);
        recovery = Action("personalSync.recovery", PersonalCommand.Recovery);
        centerHistory = Action("personalSync.centerHistory", PersonalCommand.CenterHistory);
        synchronizationActions.Children.Add(connectSync);
        synchronizationActions.Children.Add(synchronize);
        synchronizationActions.Children.Add(cancelSync);
        synchronizationActions.Children.Add(reviewSync);
        synchronizationActions.Children.Add(recovery);
        synchronizationActions.Children.Add(centerHistory);
        content.Children.Add(synchronizationActions);
        WrapPanel actions = new();
        create = Action("personal.new", PersonalCommand.Create, true);
        edit = Action("personal.edit", PersonalCommand.Edit);
        complete = Action("personal.complete", PersonalCommand.Complete);
        history = Action("personal.history", PersonalCommand.History);
        trashAction = Action("personal.trashAction", PersonalCommand.Trash);
        actions.Children.Add(create);
        actions.Children.Add(edit);
        actions.Children.Add(complete);
        actions.Children.Add(history);
        actions.Children.Add(trashAction);
        actions.Children.Add(Action("personal.refresh", PersonalCommand.Refresh));
        content.Children.Add(actions);
        PersonalUi.Bind(trash, ContentControl.ContentProperty, "personal.showTrash");
        PersonalUi.Bind(trash, AutomationProperties.NameProperty, "personal.showTrash");
        filters.Children.Add(trash);
        ComboBoxItem all = new() { Tag = "all" };
        PersonalUi.Bind(all, ContentControl.ContentProperty, "personal.allStates");
        state.Items.Add(all);
        foreach (PersonalTaskState value in Enum.GetValues<PersonalTaskState>())
        {
            ComboBoxItem option = new() { Tag = value };
            PersonalUi.Bind(option, ContentControl.ContentProperty, "personal.state." + value);
            state.Items.Add(option);
        }
        state.SelectedIndex = 1;
        PersonalUi.Bind(state, AutomationProperties.NameProperty, "personal.stateFilter");
        PersonalUi.EnumItems(order, "personal.order.", PersonalTaskOrder.DueDate);
        PersonalUi.Bind(order, AutomationProperties.NameProperty, "personal.order");
        stateField = PersonalUi.Field("personal.stateFilter", state);
        orderField = PersonalUi.Field("personal.order", order);
        stateField.Margin = orderField.Margin = new Thickness(0, 0, 16, 12);
        filters.Children.Add(stateField);
        filters.Children.Add(orderField);
        content.Children.Add(filters);
        summary.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.TextBrush");
        content.Children.Add(summary);
        disclaimer = PersonalUi.Caption("personal.examDisclaimer", 12, true);
        disclaimer.Margin = new Thickness(0, 0, 0, 16);
        content.Children.Add(disclaimer);
        displayZone.ItemsSource = TimeZoneInfo.GetSystemTimeZones().ToArray();
        displayZone.DisplayMemberPath = "Id";
        displayZone.SelectedItem = displayZone.Items.OfType<TimeZoneInfo>().FirstOrDefault(zone => zone.Id == TimeZoneInfo.Local.Id) ?? TimeZoneInfo.Utc;
        calendarTools.Children.Add(PersonalUi.Field("personal.displayZone", displayZone));
        calendarTools.Children.Add(month);
        calendarLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        calendarLayout.ColumnDefinitions.Add(new ColumnDefinition());
        calendarLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        calendarLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        calendarLayout.Children.Add(calendarTools);
        day.Children.Add(dayHeading);
        rows.SetResourceReference(StyleProperty, "StudyDesk.ListBox");
        rows.ItemTemplate = RowTemplate();
        Style rowStyle = new(typeof(ListBoxItem), (Style)FindResource("StudyDesk.ListBoxItem"));
        rowStyle.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding("DisplayText") { Mode = BindingMode.OneWay }));
        rows.ItemContainerStyle = rowStyle;
        day.Children.Add(rows);
        empty.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.TextBrush");
        emptySurface.SetResourceReference(Border.BackgroundProperty, "StudyDesk.PanelBrush");
        emptySurface.SetResourceReference(Border.BorderBrushProperty, "StudyDesk.BorderBrush");
        emptySurface.Child = empty;
        day.Children.Add(emptySurface);
        Grid.SetColumn(day, 1);
        calendarLayout.Children.Add(day);
        content.Children.Add(calendarLayout);
        Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        trash.Checked += FilterChanged;
        trash.Unchecked += FilterChanged;
        state.SelectionChanged += SelectionFilterChanged;
        order.SelectionChanged += SelectionFilterChanged;
        displayZone.SelectionChanged += SelectionFilterChanged;
        rows.SelectionChanged += RowSelected;
        rows.PreviewKeyDown += RowKeyDown;
        rows.MouseDoubleClick += RowDoubleClicked;
        month.SelectedDatesChanged += DayChanged;
        month.DisplayDateChanged += MonthChanged;
        month.SelectedDate = DateTime.Today;
        SizeChanged += LayoutChanged;
        RefreshLanguage();
    }

    /// <summary>Uses two wrapping text lines rather than a dense editable multi-column grid.</summary>
    private static DataTemplate RowTemplate()
    {
        FrameworkElementFactory panel = new(typeof(StackPanel));
        panel.SetValue(MarginProperty, new Thickness(6, 6, 6, 6));
        FrameworkElementFactory title = new(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new Binding("Title") { Mode = BindingMode.OneWay });
        title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        title.SetValue(TextBlock.FontSizeProperty, 15d);
        title.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        panel.AppendChild(title);
        FrameworkElementFactory detail = new(typeof(TextBlock));
        detail.SetBinding(TextBlock.TextProperty, new Binding("Detail") { Mode = BindingMode.OneWay });
        detail.SetValue(TextBlock.FontSizeProperty, 13d);
        detail.SetValue(TextBlock.MarginProperty, new Thickness(0, 5, 0, 0));
        detail.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        detail.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        panel.AppendChild(detail);
        return new DataTemplate { VisualTree = panel };
    }

    private Button Action(string key, PersonalCommand command, bool primary = false) => PersonalUi.Button(key, (_, _) => Request(command), primary);
    private void Request(PersonalCommand command) { if (available) { CommandRequested?.Invoke(this, new(command, (rows.SelectedItem as PersonalRow)?.Item)); } }

    /// <summary>Applies a complete successfully read personal snapshot without clearing selection unnecessarily.</summary>
    internal void SetData(PersonalSection section, IReadOnlyList<PersonalTask> taskItems, IReadOnlyList<PersonalCalendarEvent> eventItems, IReadOnlyList<PersonalExam> examItems)
    {
        Section = section;
        tasks = taskItems;
        events = eventItems;
        exams = examItems;
        RefreshLanguage();
    }
    internal void SetSynchronization(PersonalSyncView? view, bool running, bool hasCenter, string? notice)
    {
        syncView = view;
        syncRunning = running;
        centerConfigured = hasCenter;
        syncNoticeKey = notice;
        RefreshSynchronization();
    }
    internal void SetQuery(string text) { query = text; RefreshRows(); }
    internal void SetAvailable(bool value) { available = value; IsEnabled = value; UpdateCommands(); }

    /// <summary>Returns focus to the result list when the preceding action removed or disabled the selected row.</summary>
    internal void RestoreResultFocus()
    {
        if (rows.SelectedItem is null) { create.Focus(); return; }
        rows.Focus();
    }

    /// <summary>Refreshes only interface wording and date presentation; stored titles, dates and offsets stay unchanged.</summary>
    internal void RefreshLanguage()
    {
        heading.Text = PersonalUi.Text["personal.nav." + Section];
        create.Content = PersonalUi.Text["personal.new." + Section];
        AutomationProperties.SetName(create, create.Content.ToString());
        month.Language = XmlLanguage.GetLanguage(PersonalUi.Text.Culture.IetfLanguageTag);
        month.FirstDayOfWeek = PersonalUi.Text.Culture.DateTimeFormat.FirstDayOfWeek;
        calendarTools.Visibility = Section == PersonalSection.Calendar ? Visibility.Visible : Visibility.Collapsed;
        dayHeading.Visibility = Section == PersonalSection.Calendar ? Visibility.Visible : Visibility.Collapsed;
        stateField.Visibility = orderField.Visibility = Section == PersonalSection.Tasks ? Visibility.Visible : Visibility.Collapsed;
        complete.Visibility = history.Visibility = Section == PersonalSection.Tasks ? Visibility.Visible : Visibility.Collapsed;
        disclaimer.Visibility = Section == PersonalSection.Exams ? Visibility.Visible : Visibility.Collapsed;
        RefreshRows();
        RefreshSynchronization();
        ApplyLayout();
    }

    private void RefreshRows()
    {
        if (refreshing) { return; }
        refreshing = true;
        try
        {
            Guid? previous = (rows.SelectedItem as PersonalRow)?.Item.Id;
            CultureInfo culture = PersonalUi.Text.Culture;
            bool showingTrash = trash.IsChecked == true;
            PersonalRow[] visible;
            if (Section == PersonalSection.Tasks)
            {
                PersonalTaskState? selectedState = state.SelectedItem is ComboBoxItem { Tag: PersonalTaskState value } ? value : null;
                visible = PersonalQueries.Tasks(tasks, showingTrash ? null : selectedState, showingTrash, query: query,
                    order: PersonalUi.Selected(order, PersonalTaskOrder.DueDate)).Select(item => new PersonalRow(item, item.Title,
                        PersonalUi.Text["personal.state." + item.State] + " · " + PersonalUi.Text["personal.priority." + item.Priority] + " · "
                        + (item.DueDate is DateOnly due ? PersonalUi.Text.Format("personal.dueRow", due.ToString("d", culture)) : PersonalUi.Text["personal.noDue"]))).ToArray();
                summary.Text = PersonalUi.Text.FormatCount("personal.taskCount", visible.Length);
            }
            else if (Section == PersonalSection.Calendar)
            {
                TimeZoneInfo visualZone = displayZone.SelectedItem as TimeZoneInfo ?? TimeZoneInfo.Local;
                visible = PersonalQueries.EventsOnDate(events, SelectedDate, visualZone, showingTrash)
                    .Where(item => Matches(item.Title, item.Notes)).Select(item => new PersonalRow(item, item.Title, EventDetail(item, visualZone, culture))).ToArray();
                dayHeading.Text = PersonalUi.Text.Format("personal.dayHeading", SelectedDate.ToString("D", culture));
                summary.Text = PersonalUi.Text.FormatCount("personal.eventCount", visible.Length);
            }
            else
            {
                ExamSummary totals = PersonalQueries.Exams(exams);
                summary.Text = PersonalUi.Text.Format("personal.examSummary", totals.EarnedCredits.ToString(culture), totals.GradedCredits.ToString(culture),
                    totals.WeightedAverage?.ToString("0.00", culture) ?? PersonalUi.Text["personal.noAverage"]);
                visible = exams.Where(item => item.IsTrashed == showingTrash && Matches(item.Title, item.Notes))
                    .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase).Select(item => new PersonalRow(item, item.Title,
                        PersonalUi.Text.Format("personal.examRow", item.Credits.ToString(culture), PersonalUi.Text["personal.outcome." + item.Outcome],
                            item.Grade is int gradeValue ? gradeValue.ToString(culture) + (item.Honors ? " " + PersonalUi.Text["personal.honorsShort"] : "") : PersonalUi.Text["personal.ungraded"],
                            PersonalUi.Text[item.IncludeInAverage ? "personal.inAverage" : "personal.outAverage"]))).ToArray();
            }
            rows.ItemsSource = visible;
            rows.SelectedItem = visible.FirstOrDefault(item => item.Item.Id == previous);
            rows.Visibility = visible.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            emptySurface.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            state.IsEnabled = !showingTrash;
            empty.Text = PersonalUi.Text[!string.IsNullOrWhiteSpace(query) ? "personal.emptyFilter" : showingTrash ? "personal.emptyTrash" : "personal.empty." + Section];
            AutomationProperties.SetName(rows, PersonalUi.Text["personal.nav." + Section]);
            UpdateCommands();
        }
        finally { refreshing = false; }
    }

    private bool Matches(string title, string notes) => title.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) || notes.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string EventDetail(PersonalCalendarEvent item, TimeZoneInfo visualZone, CultureInfo culture) => item.Schedule is AllDaySchedule dates
        ? PersonalUi.Text.Format("personal.allDayRow", dates.Start.ToString("d", culture), dates.EndExclusive.AddDays(-1).ToString("d", culture))
        : PersonalUi.Text.Format("personal.timedRow", TimeZoneInfo.ConvertTime(item.StartUtc!.Value, visualZone).ToString("g", culture),
            TimeZoneInfo.ConvertTime(item.EndUtc!.Value, visualZone).ToString("g", culture), visualZone.Id, ((TimedSchedule)item.Schedule).TimeZoneId);

    private void RefreshSynchronization()
    {
        string key = PersonalSyncPresentation.StatusKey(syncView, syncRunning, syncNoticeKey);
        synchronizationState.Text = PersonalUi.Text[key];
        string? hint = syncNoticeKey == key ? null : syncNoticeKey ?? (key == "personalSync.synchronized" ? "personalSync.confirmedMeaning" : null);
        synchronizationNotice.Text = hint is null ? "" : PersonalUi.Text[hint];
        synchronizationNotice.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
        connectSync.IsEnabled = available && !syncRunning;
        synchronize.IsEnabled = available && centerConfigured && syncView?.Session is not null && !syncRunning;
        cancelSync.Visibility = syncRunning ? Visibility.Visible : Visibility.Collapsed;
        cancelSync.IsEnabled = available && syncRunning;
        reviewSync.IsEnabled = available && !syncRunning && syncView?.IssueCount > 0;
        recovery.IsEnabled = available && !syncRunning && syncView?.DatabaseVersion >= 2;
        centerHistory.IsEnabled = available && !syncRunning && centerConfigured && syncView?.Session is not null && rows.SelectedItem is PersonalRow;
    }

    private void UpdateCommands()
    {
        RefreshSynchronization();
        IPersonalItem? item = (rows.SelectedItem as PersonalRow)?.Item;
        edit.IsEnabled = available && item is { IsTrashed: false };
        trashAction.IsEnabled = available && item is not null;
        complete.IsEnabled = available && item is PersonalTask { IsTrashed: false };
        history.IsEnabled = available && item is PersonalTask;
        complete.Content = PersonalUi.Text[item is PersonalTask { State: PersonalTaskState.Completed } ? "personal.reopen" : "personal.complete"];
        trashAction.Content = PersonalUi.Text[item is { IsTrashed: true } ? "personal.restore" : "personal.trashAction"];
        AutomationProperties.SetName(complete, complete.Content.ToString());
        AutomationProperties.SetName(trashAction, trashAction.Content.ToString());
    }
    private void FilterChanged(object sender, RoutedEventArgs e) => RefreshRows();
    private void SelectionFilterChanged(object sender, SelectionChangedEventArgs e) => RefreshRows();
    private void RowSelected(object sender, SelectionChangedEventArgs e) { if (!refreshing) { UpdateCommands(); } }
    private void RowDoubleClicked(object sender, MouseButtonEventArgs e) { if (edit.IsEnabled) { Request(PersonalCommand.Edit); } }
    private void RowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && edit.IsEnabled) { e.Handled = true; Request(PersonalCommand.Edit); }
    }
    private void DayChanged(object? sender, SelectionChangedEventArgs e) => RefreshRows();
    private void MonthChanged(object? sender, CalendarDateChangedEventArgs e)
    {
        DateTime display = month.DisplayDate;
        if (month.SelectedDate is not DateTime selected || selected.Month != display.Month || selected.Year != display.Year)
        { month.SelectedDate = new DateTime(display.Year, display.Month, 1); }
        RefreshRows();
    }
    private void LayoutChanged(object sender, SizeChangedEventArgs e) => ApplyLayout();
    private void ApplyLayout()
    {
        bool stacked = Section != PersonalSection.Calendar || ActualWidth < 720;
        calendarLayout.ColumnDefinitions[0].Width = stacked ? new GridLength(0) : new GridLength(320);
        Grid.SetColumn(day, stacked ? 0 : 1);
        Grid.SetColumnSpan(day, stacked ? 2 : 1);
        Grid.SetRow(day, Section == PersonalSection.Calendar && stacked ? 1 : 0);
        Grid.SetColumnSpan(calendarTools, stacked ? 2 : 1);
        calendarTools.Margin = new Thickness(0, 0, stacked ? 0 : 20, 0);
        rows.MaxHeight = Math.Max(210, ActualHeight - (Section == PersonalSection.Calendar && stacked ? 500 : 230));
    }
}
