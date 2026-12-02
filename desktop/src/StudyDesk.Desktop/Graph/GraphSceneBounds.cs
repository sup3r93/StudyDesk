using StudyDesk.Desktop.Core.Graph;

namespace StudyDesk.Desktop.Graph;

/// <summary>Translates a visual projection into a compact scene without changing any graph position, link or note.</summary>
internal sealed record GraphSceneBounds(double Width, double Height, double Left, double Top)
{
    /// <summary>Leaves room for native note labels and dots around the real node bounds, including an isolated note.</summary>
    internal static GraphSceneBounds Create(IReadOnlyList<NoteGraphPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count > NoteGraph.MaximumNodes)
        {
            throw new ArgumentOutOfRangeException(nameof(points));
        }
        if (points.Count == 0) { return new(240, 180, 0, 0); }
        double left = double.PositiveInfinity, top = double.PositiveInfinity;
        double right = double.NegativeInfinity, bottom = double.NegativeInfinity;
        foreach (NoteGraphPoint point in points)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            {
                throw new ArgumentException("Graph coordinates must be finite.", nameof(points));
            }
            left = Math.Min(left, point.X); right = Math.Max(right, point.X);
            top = Math.Min(top, point.Y); bottom = Math.Max(bottom, point.Y);
        }
        double spanX = right - left, spanY = bottom - top;
        double width = Math.Max(240, spanX + 208), height = Math.Max(180, spanY + 112);
        if (!double.IsFinite(width) || !double.IsFinite(height))
        {
            throw new ArgumentException("Graph coordinate ranges must be finite.", nameof(points));
        }
        return new(width, height, left - ((width - spanX) / 2), top - ((height - spanY) / 2));
    }

    /// <summary>Fits the occupied scene, retaining native text size when a small graph already fits.</summary>
    internal double FitZoom(double viewportWidth, double viewportHeight)
    {
        if (!double.IsFinite(viewportWidth) || !double.IsFinite(viewportHeight) || viewportWidth <= 0 || viewportHeight <= 0)
        {
            return 0.2;
        }
        return Math.Clamp(Math.Min((viewportWidth - 24) / Width, (viewportHeight - 24) / Height), 0.2, 1);
    }
}
