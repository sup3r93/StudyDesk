using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using StudyDesk.Desktop.Localization;
using Calendar = System.Windows.Controls.Calendar;
using Path = System.Windows.Shapes.Path;

namespace StudyDesk.Desktop.Study;

/// <summary>Retains raw date text and validates explicitly; the calendar never silently replaces invalid input.</summary>
public sealed class StudyDateInput : UserControl
{
    private readonly TextBox input = new() { MaxLength = 64 };
    private readonly Calendar calendar = new() { SelectionMode = CalendarSelectionMode.SingleDate, IsTodayHighlighted = true };
    private readonly Popup popup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom };
    private readonly Button open = new() { Width = 36, MinHeight = 36, Padding = new Thickness(8) };
    private CultureInfo culture = LocalizationService.Instance.Culture;
    private bool selectingCalendar;

    /// <summary>Creates a native text field and an explicitly requested, keyboard-accessible calendar.</summary>
    public StudyDateInput()
    {
        MinHeight = 36;
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        input.SetResourceReference(StyleProperty, "StudyDesk.TextBox");
        input.TextChanged += InputChanged;
        grid.Children.Add(input);
        open.SetResourceReference(StyleProperty, "StudyDesk.SecondaryButton");
        Path icon = new() { Data = Geometry.Parse("M 2,4 L 18,4 L 18,18 L 2,18 Z M 2,8 L 18,8 M 6,1 L 6,6 M 14,1 L 14,6"), StrokeThickness = 1.5, Width = 16, Height = 16, Stretch = Stretch.Uniform };
        icon.SetResourceReference(Shape.StrokeProperty, "StudyDesk.TextBrush");
        open.Content = icon;
        open.Click += OpenCalendar;
        Grid.SetColumn(open, 1);
        grid.Children.Add(open);
        Border frame = new() { Child = calendar, BorderThickness = new Thickness(1), Padding = new Thickness(8), CornerRadius = new CornerRadius(8) };
        frame.SetResourceReference(Border.BackgroundProperty, "StudyDesk.PanelBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "StudyDesk.InteractiveBorderBrush");
        popup.Child = frame;
        popup.PlacementTarget = input;
        calendar.SelectedDatesChanged += CalendarSelected;
        calendar.PreviewKeyDown += CalendarKeyDown;
        Content = grid;
        Loaded += InputLoaded;
    }

    /// <summary>Notifies the owner for every raw-text or calendar change, including an incomplete date.</summary>
    public event RoutedEventHandler? SelectedDateChanged;

    /// <summary>Gets or sets the exact date text without moving focus or silently committing a different date.</summary>
    public string Text { get => input.Text; set => input.Text = value; }

    /// <summary>Gets a valid selected date; saves must use TryGetDate to distinguish invalid text from an empty date.</summary>
    public DateTime? SelectedDate
    {
        get => TryGetDate(out DateOnly? value) ? value?.ToDateTime(TimeOnly.MinValue) : null;
        set => LoadDate(value is DateTime date ? DateOnly.FromDateTime(date) : null);
    }

    /// <summary>Parses the latest raw input using the current application culture without modifying it.</summary>
    public bool TryGetDate(out DateOnly? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(input.Text))
        {
            return true;
        }

        if (!DateOnly.TryParse(input.Text, culture, DateTimeStyles.AllowWhiteSpaces, out DateOnly parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    /// <summary>Loads a saved date only when the owner changes documents or explicitly clears the field.</summary>
    public void LoadDate(DateOnly? value) => input.Text = value?.ToString("d", culture) ?? string.Empty;

    /// <summary>Reformats a valid existing value across languages while retaining invalid raw text for correction.</summary>
    public void RefreshCulture()
    {
        bool valid = TryGetDate(out DateOnly? value);
        CultureInfo next = LocalizationService.Instance.Culture;
        if (culture.Name != next.Name)
        {
            culture = next;
            if (valid)
            {
                LoadDate(value);
            }
        }
        calendar.Language = XmlLanguage.GetLanguage(culture.IetfLanguageTag);
        string name = System.Windows.Automation.AutomationProperties.GetName(this);
        System.Windows.Automation.AutomationProperties.SetName(input, name);
        System.Windows.Automation.AutomationProperties.SetName(open, name + " · " + LocalizationService.Instance["date.openCalendar"]);
        open.ToolTip = LocalizationService.Instance["date.openCalendar"];
        input.ToolTip = LocalizationService.Instance.Format("date.formatHint", new DateOnly(2030, 12, 31).ToString("d", culture));
    }

    /// <summary>Places keyboard focus at the preserved raw input after a failed validation.</summary>
    public void FocusText() => input.Focus();

    /// <summary>Applies labels only after the owner has supplied the control's accessible name.</summary>
    private void InputLoaded(object sender, RoutedEventArgs e) => RefreshCulture();

    /// <summary>Propagates raw edits without replacing incomplete or invalid text.</summary>
    private void InputChanged(object sender, TextChangedEventArgs e) => SelectedDateChanged?.Invoke(this, new RoutedEventArgs());

    /// <summary>Opens the calendar without changing an invalid text draft.</summary>
    private void OpenCalendar(object sender, RoutedEventArgs e)
    {
        selectingCalendar = true;
        calendar.SelectedDate = TryGetDate(out DateOnly? value) ? value?.ToDateTime(TimeOnly.MinValue) : null;
        calendar.DisplayDate = calendar.SelectedDate ?? DateTime.Today;
        selectingCalendar = false;
        popup.IsOpen = true;
        calendar.Focus();
    }

    /// <summary>Closes the calendar with Escape before the owning modal's Cancel command can run.</summary>
    private void CalendarKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            popup.IsOpen = false;
            input.Focus();
            e.Handled = true;
        }
    }

    /// <summary>Replaces text only after an explicit calendar selection.</summary>
    private void CalendarSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (selectingCalendar || calendar.SelectedDate is not DateTime date)
        {
            return;
        }

        LoadDate(DateOnly.FromDateTime(date));
        popup.IsOpen = false;
        input.Focus();
    }
}
