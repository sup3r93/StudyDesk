using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace StudyDesk.Desktop.Study;

/// <summary>Keeps ordinary hierarchy rows within the sidebar while permitting horizontal scroll for unusually deep trees.</summary>
public sealed class LibraryTreeHeaderWidthConverter : IMultiValueConverter
{
    /// <summary>Reserves native indentation and scrollbar space without allowing negative or nonfinite row widths.</summary>
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        double width = values.Length > 0 && values[0] is double actual && double.IsFinite(actual) ? actual : 200;
        int depth = values.Length > 1 && values[1] is int level ? Math.Max(0, level) : 0;
        return Math.Max(104, width - 54 - ((double)depth * 13));
    }

    /// <summary>Layout measurements are one-way and cannot write back into an archive node.</summary>
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        targetTypes.Select(_ => DependencyProperty.UnsetValue).ToArray();
}
