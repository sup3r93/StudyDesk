using System.Windows;
using System.Windows.Controls;
using StudyDesk.Desktop.Personal;
using StudyDesk.Desktop.Study;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Keeps inclusive date input and separate explicit overlap choices without shifting invalid wall-clock times.</summary>
internal sealed class PersonalCalendarDialog : PersonalEditorDialog<PersonalCalendarDraft, PersonalCalendarEvent>
{
    private readonly StudyDateInput start = new();
    private readonly StudyDateInput end = new();
    private readonly CheckBox allDay = new();
    private readonly TextBox startTime = new() { MaxLength = 24, Text = "09:00" };
    private readonly TextBox endTime = new() { MaxLength = 24, Text = "10:00" };
    private readonly ComboBox zone = new() { IsEditable = true, MaxDropDownHeight = 220 };
    private readonly ComboBox startOffset = new() { DisplayMemberPath = "Label" };
    private readonly ComboBox endOffset = new() { DisplayMemberPath = "Label" };
    private readonly StackPanel timed = new();
    private readonly TextBlock analysis = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) };
    private readonly TextBlock original = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16), FontSize = 12 };
    private readonly StackPanel startChoice;
    private readonly StackPanel endChoice;
    private bool updating;
    private TimedSchedule? savedClock;
    private sealed record OffsetOption(TimeSpan Value, string Label);

    internal PersonalCalendarDialog(Window owner, PersonalCalendarEvent? item, DateOnly selectedDate,
        Func<PersonalCalendarDraft, long, Task<PersonalCalendarEvent>> save, Func<Guid, Task<PersonalCalendarEvent?>> reload)
        : base(owner, item is null ? "personal.eventNew" : "personal.eventEdit", item, save, reload, 740)
    {
        updating = true;
        allDay.IsChecked = true;
        PersonalUi.SetCheckBoxCaption(allDay, "personal.allDay");
        allDay.Margin = new Thickness(0, 0, 0, 14);
        Form.Children.Add(allDay);
        PersonalUi.Pair(Form, "personal.fromDate", start, "personal.toDate", end);
        Form.Children.Add(PersonalUi.Caption("personal.inclusiveEnd", 12, true));
        PersonalUi.Pair(timed, "personal.startTime", startTime, "personal.endTime", endTime);
        zone.ItemsSource = TimeZoneInfo.GetSystemTimeZones().Select(value => value.Id).ToArray();
        zone.Text = TimeZoneInfo.Local.Id;
        timed.Children.Add(PersonalUi.Field("personal.eventZone", zone));
        startChoice = PersonalUi.Field("personal.startOffset", startOffset);
        endChoice = PersonalUi.Field("personal.endOffset", endOffset);
        timed.Children.Add(startChoice);
        timed.Children.Add(endChoice);
        Form.Children.Add(timed);
        Form.Children.Add(analysis);
        original.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        Form.Children.Add(original);
        start.LoadDate(selectedDate);
        end.LoadDate(selectedDate);
        allDay.Checked += Changed;
        allDay.Unchecked += Changed;
        start.SelectedDateChanged += Changed;
        end.SelectedDateChanged += Changed;
        startTime.TextChanged += TextChanged;
        endTime.TextChanged += TextChanged;
        zone.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(TextChanged));
        startOffset.SelectionChanged += OffsetChanged;
        endOffset.SelectionChanged += OffsetChanged;
        CompleteForm(item);
        updating = false;
        RefreshAnalysis();
    }
    private void Changed(object sender, RoutedEventArgs e) => RefreshAnalysis();
    private void TextChanged(object sender, TextChangedEventArgs e) => RefreshAnalysis();
    private void OffsetChanged(object sender, SelectionChangedEventArgs e) => RefreshAnalysis();
    protected override void LoadSpecific(PersonalCalendarEvent item)
    {
        bool wasUpdating = updating;
        updating = true;
        original.Text = string.Empty;
        savedClock = item.Schedule as TimedSchedule;
        if (item.Schedule is AllDaySchedule dates)
        {
            allDay.IsChecked = true;
            start.LoadDate(dates.Start);
            end.LoadDate(dates.EndExclusive.AddDays(-1));
        }
        else if (item.Schedule is TimedSchedule clock)
        {
            allDay.IsChecked = false;
            start.LoadDate(DateOnly.FromDateTime(clock.LocalStart));
            end.LoadDate(DateOnly.FromDateTime(clock.LocalEnd));
            startTime.Text = PersonalInput.TimeText(clock.LocalStart);
            endTime.Text = PersonalInput.TimeText(clock.LocalEnd);
            zone.Text = clock.TimeZoneId;
            Populate(startOffset, clock.StartOffset.HasValue ? [clock.StartOffset.Value] : [], startTime.Text, clock.StartOffset);
            Populate(endOffset, clock.EndOffset.HasValue ? [clock.EndOffset.Value] : [], endTime.Text, clock.EndOffset);
            original.Text = PersonalUi.Text.Format("personal.originalTimes", clock.TimeZoneId,
                PersonalInput.OffsetText(startTime.Text, clock.StartOffset!.Value), PersonalInput.OffsetText(endTime.Text, clock.EndOffset!.Value),
                item.StartUtc!.Value.ToString("u"), item.EndUtc!.Value.ToString("u"));
        }
        updating = wasUpdating;
        RefreshAnalysis();
    }
    private void RefreshAnalysis()
    {
        if (updating) { return; }
        updating = true;
        try
        {
            timed.Visibility = allDay.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
            analysis.Text = string.Empty;
            // Hide stale clock labels while input is incomplete; keep the actual offset choices and selections for correction.
            startChoice.Visibility = Visibility.Collapsed;
            endChoice.Visibility = Visibility.Collapsed;
            if (allDay.IsChecked == true) { return; }
            if (!start.TryGetDate(out DateOnly? first) || !end.TryGetDate(out DateOnly? last) || !first.HasValue || !last.HasValue
                || !PersonalInput.TryTime(startTime.Text, out TimeOnly startClock) || !PersonalInput.TryTime(endTime.Text, out TimeOnly endClock)) { return; }
            TimeSpan? previousStart = (startOffset.SelectedItem as OffsetOption)?.Value;
            TimeSpan? previousEnd = (endOffset.SelectedItem as OffsetOption)?.Value;
            Populate(startOffset, PersonalInput.AmbiguousOffsets(zone.Text, first.Value.ToDateTime(startClock)), startTime.Text, previousStart);
            Populate(endOffset, PersonalInput.AmbiguousOffsets(zone.Text, last.Value.ToDateTime(endClock)), endTime.Text, previousEnd);
            startChoice.Visibility = startOffset.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            endChoice.Visibility = endOffset.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (PersonalInput.TryTimed(first.Value, startTime.Text, last.Value, endTime.Text, zone.Text,
                SelectedOffset(true, first.Value, startTime.Text), SelectedOffset(false, last.Value, endTime.Text), out _, out TimeSpan duration, out string error))
            { analysis.Text = PersonalUi.Text.Format("personal.realDuration", duration.TotalMinutes.ToString("0.####", PersonalUi.Text.Culture)); }
            else { analysis.Text = PersonalUi.Text[error]; }
        }
        finally { updating = false; }
    }
    /// <summary>Retains a saved ordinary offset for unchanged local input so changed OS rules cannot silently move a saved instant.</summary>
    private TimeSpan? SelectedOffset(bool isStart, DateOnly date, string text)
    {
        ComboBox choices = isStart ? startOffset : endOffset;
        if (choices.SelectedItem is OffsetOption explicitChoice) { return explicitChoice.Value; }
        if (choices.Items.Count > 1 || savedClock is null || !string.Equals(zone.Text, savedClock.TimeZoneId, StringComparison.Ordinal)
            || !PersonalInput.TryTime(text, out TimeOnly time)) { return null; }
        DateTime originalLocal = isStart ? savedClock.LocalStart : savedClock.LocalEnd;
        return date.ToDateTime(time, DateTimeKind.Unspecified) == originalLocal ? isStart ? savedClock.StartOffset : savedClock.EndOffset : null;
    }

    private static void Populate(ComboBox input, IReadOnlyList<TimeSpan> offsets, string clock, TimeSpan? previous)
    {
        input.ItemsSource = offsets.Select(value => new OffsetOption(value, PersonalInput.OffsetText(clock, value))).ToArray();
        input.SelectedItem = input.Items.OfType<OffsetOption>().FirstOrDefault(value => value.Value == previous);
    }
    protected override bool TryRead(out PersonalCalendarDraft? draft, out string errorKey)
    {
        draft = null;
        errorKey = "personal.invalidStartDate";
        if (!start.TryGetDate(out DateOnly? first) || !first.HasValue) { start.FocusText(); return false; }
        errorKey = "personal.invalidEndDate";
        if (!end.TryGetDate(out DateOnly? last) || !last.HasValue) { end.FocusText(); return false; }
        CalendarSchedule schedule;
        if (allDay.IsChecked == true)
        {
            errorKey = "personal.invalidInclusiveEnd";
            if (!PersonalInput.TryAllDay(first.Value, last.Value, out AllDaySchedule? dates)) { end.FocusText(); return false; }
            schedule = dates!;
        }
        else
        {
            if (!PersonalInput.TryTimed(first.Value, startTime.Text, last.Value, endTime.Text, zone.Text,
                SelectedOffset(true, first.Value, startTime.Text), SelectedOffset(false, last.Value, endTime.Text),
                out TimedSchedule? clock, out _, out errorKey)) { return false; }
            schedule = clock!;
        }
        draft = new(ItemId, ItemTitle.Text, Notes.Text, schedule);
        return true;
    }
}
