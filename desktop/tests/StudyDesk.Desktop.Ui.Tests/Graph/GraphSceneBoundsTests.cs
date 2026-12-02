using StudyDesk.Desktop.Core.Graph;
using StudyDesk.Desktop.Graph;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.Graph;

/// <summary>Protects readable isolated notes and visual translation without a graph control, Window or document mutation.</summary>
public sealed class GraphSceneBoundsTests
{
    /// <summary>Fit must use the occupied note bounds, so an isolated note retains its normal label size.</summary>
    [Theory]
    [InlineData(800, 520)]
    [InlineData(500, 350)]
    [InlineData(300, 240)]
    [InlineData(264, 204)]
    public void IsolatedNoteFitsAtItsNativeScale(double width, double height)
    {
        NoteGraphPoint point = new(Guid.NewGuid(), 600, 410);
        GraphSceneBounds bounds = GraphSceneBounds.Create([point]);
        Assert.Equal(1, bounds.FitZoom(width, height));
        Assert.Equal(bounds.Width / 2, point.X - bounds.Left);
        Assert.Equal(bounds.Height / 2, point.Y - bounds.Top);
        Assert.InRange(point.X - bounds.Left - 80, 0, bounds.Width - 160);
        Assert.Equal(600, point.X);
        Assert.Equal(410, point.Y);
    }

    /// <summary>Visual translation preserves relative positions while reserving every label's half width and baseline.</summary>
    [Fact]
    public void OccupiedBoundsKeepAllLabelsInsideAndPreserveTopology()
    {
        NoteGraphPoint first = new(Guid.NewGuid(), 90, 75);
        NoteGraphPoint second = new(Guid.NewGuid(), 1120, 760);
        GraphSceneBounds bounds = GraphSceneBounds.Create([first, second]);
        foreach (NoteGraphPoint point in new[] { first, second })
        {
            double x = point.X - bounds.Left, y = point.Y - bounds.Top;
            Assert.InRange(x - 80, 0, bounds.Width - 160);
            Assert.InRange(y + 34, 0, bounds.Height);
        }
        Assert.Equal(second.X - first.X, (second.X - bounds.Left) - (first.X - bounds.Left));
        Assert.Equal(second.Y - first.Y, (second.Y - bounds.Top) - (first.Y - bounds.Top));
        double fit = bounds.FitZoom(800, 520);
        Assert.InRange(fit, 0.2, 1);
        Assert.True(bounds.Width * fit <= 776);
        Assert.True(bounds.Height * fit <= 496);
    }

    /// <summary>Empty scenes and temporarily unmeasured viewports keep a finite bounded visual scale.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(double.NaN, 400)]
    [InlineData(500, double.PositiveInfinity)]
    [InlineData(-5, 400)]
    public void UnmeasuredViewportNeverProducesAnInvalidScale(double width, double height)
    {
        GraphSceneBounds bounds = GraphSceneBounds.Create([]);
        Assert.True(double.IsFinite(bounds.Width));
        Assert.True(double.IsFinite(bounds.Height));
        Assert.Equal(0.2, bounds.FitZoom(width, height));
    }

    /// <summary>Invalid projection coordinates cannot poison WPF layout with nonfinite sizes.</summary>
    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity, 0)]
    public void NonfiniteCoordinatesAreRejected(double x, double y)
    {
        Assert.Throws<ArgumentException>(() => GraphSceneBounds.Create([new(Guid.NewGuid(), x, y)]));
    }
}
