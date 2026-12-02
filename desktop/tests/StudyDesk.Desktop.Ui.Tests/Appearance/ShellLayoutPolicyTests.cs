using StudyDesk.Desktop.Appearance;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.Appearance;

/// <summary>Checks finite sidebar allocation and readable statistics without opening native controls.</summary>
public sealed class ShellLayoutPolicyTests
{
    /// <summary>Retains a usable tree when the compact shell has more commands than available vertical space.</summary>
    [Fact]
    public void CompactSidebarRetainsATreeViewportInsteadOfShrinkingItToZero()
    {
        double tree = ShellLayoutPolicy.TreeViewportHeight(608, 610);
        Assert.InRange(tree, 160, 608);
        Assert.True(tree + 610 > 608);
    }

    /// <summary>Uses the remaining large-screen height while reserving margins around fixed sidebar content.</summary>
    [Fact]
    public void AmpleSidebarUsesTheAvailableHeightWithoutHidingTheConnectionArea()
    {
        double tree = ShellLayoutPolicy.TreeViewportHeight(988, 610);
        Assert.True(tree > 300);
        Assert.True(tree + 610 < 988);
    }

    /// <summary>Unsettled measurements cannot request an infinite or negative tree layout.</summary>
    [Theory]
    [InlineData(double.NaN, 100)]
    [InlineData(double.PositiveInfinity, 100)]
    [InlineData(0, 100)]
    [InlineData(600, double.NaN)]
    [InlineData(600, -1)]
    public void UnsettledMeasurementsStayFinite(double height, double fixedHeight)
    {
        double tree = ShellLayoutPolicy.TreeViewportHeight(height, fixedHeight);
        Assert.True(double.IsFinite(tree));
        Assert.InRange(tree, 160, 200);
    }

    /// <summary>Content width selects two or four cards even when the sidebar is independently expanded or collapsed.</summary>
    [Theory]
    [InlineData(700, 2)]
    [InlineData(1030, 4)]
    [InlineData(1600, 4)]
    [InlineData(0, 2)]
    public void StatisticsUseTheReadingWidth(double width, int expected) => Assert.Equal(expected, ShellLayoutPolicy.StatisticsColumns(width));
}
