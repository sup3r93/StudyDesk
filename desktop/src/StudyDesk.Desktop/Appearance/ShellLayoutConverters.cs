using System.Globalization;
using System.Windows.Data;

namespace StudyDesk.Desktop.Appearance;

/// <summary>Bounds the tree before the outer navigation ScrollViewer measures its content with unbounded height.</summary>
public sealed class SidebarTreeViewportConverter : IMultiValueConverter
{
    /// <inheritdoc/>
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        double available = values.Length > 0 && values[0] is double height ? height : 0;
        double fixedHeight = values.Skip(1).OfType<double>().Where(double.IsFinite).Sum();
        return ShellLayoutPolicy.TreeViewportHeight(available, fixedHeight);
    }

    /// <inheritdoc/>
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        targetTypes.Select(_ => Binding.DoNothing).ToArray();
}

/// <summary>Reflows statistics from the measured content width rather than the physical monitor or stored window dimensions.</summary>
public sealed class DashboardStatisticsColumnsConverter : IValueConverter
{
    /// <inheritdoc/>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        ShellLayoutPolicy.StatisticsColumns(value is double width ? width : 0);

    /// <inheritdoc/>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
