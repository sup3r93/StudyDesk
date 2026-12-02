using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using Xunit;
using Calendar = System.Windows.Controls.Calendar;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Exercises compiled calendar templates and native date selection without a Window, input device or Chromium.</summary>
public sealed partial class NativeBindingTests
{
    /// <summary>Template parts must drive actual native month navigation and preserve culture-specific headings.</summary>
    [Theory]
    [InlineData("it-IT")]
    [InlineData("en-US")]
    public void CalendarTemplateRetainsNativeDateSelectionAndMonthNavigation(string cultureName)
    {
        RunOnSta(() =>
        {
            Calendar calendar = CreateThemedCalendar(cultureName);
            CalendarItem item = GetCalendarItem(calendar);
            Assert.InRange(calendar.DesiredSize.Width, 280, 320);
            Assert.InRange(calendar.DesiredSize.Height, 1, 360);
            Grid month = Assert.IsType<Grid>(item.Template.FindName("PART_MonthView", item));
            Assert.Equal(49, month.Children.Count);
            CalendarDayButton selected = month.Children.OfType<CalendarDayButton>()
                .Single(button => button.DataContext is DateTime date && date == calendar.SelectedDate);
            Assert.True(selected.IsSelected);
            Button header = Assert.IsType<Button>(item.Template.FindName("PART_HeaderButton", item));
            Assert.Contains(CultureInfo.GetCultureInfo(cultureName).DateTimeFormat.GetMonthName(11),
                Assert.IsType<string>(header.Content), StringComparison.OrdinalIgnoreCase);
            Button next = Assert.IsType<Button>(item.Template.FindName("PART_NextButton", item));
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(12, calendar.DisplayDate.Month);
            Button previous = Assert.IsType<Button>(item.Template.FindName("PART_PreviousButton", item));
            previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(11, calendar.DisplayDate.Month);
            Assert.Equal(new DateTime(2026, 11, 29), calendar.SelectedDate);
        });
    }

    /// <summary>Year and decade views remain reachable rather than disappearing behind an incomplete custom template.</summary>
    [Fact]
    public void CalendarTemplateRetainsYearAndDecadeNativeViews()
    {
        RunOnSta(() =>
        {
            Calendar calendar = CreateThemedCalendar("en-US");
            CalendarItem item = GetCalendarItem(calendar);
            Grid year = Assert.IsType<Grid>(item.Template.FindName("PART_YearView", item));
            Grid month = Assert.IsType<Grid>(item.Template.FindName("PART_MonthView", item));
            Button header = Assert.IsType<Button>(item.Template.FindName("PART_HeaderButton", item));
            header.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(CalendarMode.Year, calendar.DisplayMode);
            Assert.Equal(Visibility.Visible, year.Visibility);
            Assert.Equal(Visibility.Collapsed, month.Visibility);
            Assert.Equal(12, year.Children.OfType<CalendarButton>().Count());
            header.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(CalendarMode.Decade, calendar.DisplayMode);
            Assert.Equal(Visibility.Visible, year.Visibility);
            calendar.DisplayMode = CalendarMode.Month;
            Assert.Equal(Visibility.Visible, month.Visibility);
            Assert.Equal(Visibility.Collapsed, year.Visibility);
        });
    }

    /// <summary>Selection and accessible arrow names must follow live resources without a hard-coded light surface.</summary>
    [Fact]
    public void CalendarTemplateResolvesLiveAppearanceAndAccessibleArrowNames()
    {
        RunOnSta(() =>
        {
            Calendar calendar = CreateThemedCalendar("en-US");
            CalendarItem item = GetCalendarItem(calendar);
            calendar.Resources["StudyDesk.CalendarPreviousLabel"] = "Previous calendar period";
            calendar.Resources["StudyDesk.CalendarNextLabel"] = "Next calendar period";
            Button previous = Assert.IsType<Button>(item.Template.FindName("PART_PreviousButton", item));
            Button next = Assert.IsType<Button>(item.Template.FindName("PART_NextButton", item));
            Assert.Equal("Previous calendar period", AutomationProperties.GetName(previous));
            Assert.Equal("Next calendar period", AutomationProperties.GetName(next));
            Grid month = Assert.IsType<Grid>(item.Template.FindName("PART_MonthView", item));
            CalendarDayButton selected = month.Children.OfType<CalendarDayButton>().Single(button => button.IsSelected);
            SolidColorBrush changed = new(Colors.DarkMagenta);
            changed.Freeze();
            calendar.Resources["StudyDesk.AccentBrush"] = changed;
            Assert.Same(changed, selected.Background);
        });
    }

    /// <summary>Loads the production BAML dictionary into an isolated control tree, never into an application window.</summary>
    private static Calendar CreateThemedCalendar(string cultureName)
    {
        ResourceDictionary theme = Assert.IsType<ResourceDictionary>(Application.LoadComponent(
            new Uri("/StudyDesk;component/Themes/StudyDeskTheme.xaml", UriKind.Relative)));
        Calendar calendar = new()
        {
            Style = Assert.IsType<Style>(theme[typeof(Calendar)]),
            Language = XmlLanguage.GetLanguage(cultureName),
            DisplayDate = new DateTime(2026, 11, 29),
            SelectedDate = new DateTime(2026, 11, 29),
            SelectionMode = CalendarSelectionMode.SingleDate,
        };
        calendar.Resources.MergedDictionaries.Add(theme);
        calendar.ApplyTemplate();
        calendar.Measure(new Size(320, 600));
        calendar.Arrange(new Rect(0, 0, 320, 600));
        calendar.UpdateLayout();
        return calendar;
    }

    private static CalendarItem GetCalendarItem(Calendar calendar)
    {
        CalendarItem item = Assert.IsType<CalendarItem>(calendar.Template.FindName("PART_CalendarItem", calendar));
        item.ApplyTemplate();
        return item;
    }
}
