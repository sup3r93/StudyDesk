namespace StudyDesk.Desktop.Appearance;

/// <summary>Allocates finite reading regions while letting the surrounding navigation scroll on compact displays.</summary>
internal static class ShellLayoutPolicy
{
    /// <summary>Keeps the tree usable even when global commands consume the compact sidebar height.</summary>
    internal static double TreeViewportHeight(double availableHeight, double fixedHeight)
    {
        if (!double.IsFinite(availableHeight) || !double.IsFinite(fixedHeight) || availableHeight <= 0 || fixedHeight < 0)
        { return 160; }
        return Math.Max(160, availableHeight - fixedHeight - 56);
    }

    /// <summary>Reserves enough room for readable labels in each statistics card, independent of the window's sidebar state.</summary>
    internal static int StatisticsColumns(double availableWidth) => double.IsFinite(availableWidth) && availableWidth >= 800 ? 4 : 2;
}
