using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Graph;
using StudyDesk.Desktop.Graph;
using StudyDesk.Desktop.Localization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks an isolated production graph without Window, Loaded, document loading or desktop input.</summary>
public sealed partial class NativeBindingTests
{
    /// <summary>A lone rendered note must remain readable after layout rather than fitting an empty 1200-by-820 scene.</summary>
    [Theory]
    [InlineData(1000, 620)]
    [InlineData(680, 460)]
    public void GraphComponentKeepsAnIsolatedLabelAtNativeScale(double width, double height)
    {
        RunOnSta(() =>
        {
            GraphView view = new();
            PageDto page = new(Guid.NewGuid(), Guid.NewGuid(), null, "Synthetic note Ω", "{}", 1, false,
                new DateTimeOffset(2032, 1, 2, 3, 4, 5, TimeSpan.Zero));
            NoteGraphSnapshot snapshot = new([new(page, 0)], [], 0, 0, false);
            IReadOnlyList<NoteGraphPoint> points = NoteGraphLayout.Create(snapshot);
            MethodInfo render = typeof(GraphView).GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                ?? throw new InvalidOperationException("The production graph render method was not found.");
            render.Invoke(view, [snapshot, points]);
            view.Measure(new Size(width, height));
            view.Arrange(new Rect(0, 0, width, height));
            view.UpdateLayout();
            Canvas scene = FindGraphField<Canvas>(view, "scene");
            ScaleTransform zoom = Assert.IsType<ScaleTransform>(scene.LayoutTransform);
            TextBlock label = Assert.Single(scene.Children.OfType<TextBlock>());
            Assert.Equal(page.Title, label.Text);
            Assert.Equal(12, label.FontSize * zoom.ScaleX, precision: 6);
            Assert.InRange(Canvas.GetLeft(label), 0, scene.Width - label.Width);
            Button open = FindGraphField<Button>(view, "open");
            ListBox nodes = FindGraphField<ListBox>(view, "list");
            Assert.False(open.IsEnabled);
            Guid? requested = null;
            view.PageRequested += (_, id) => requested = id;
            nodes.SelectedIndex = 0;
            Assert.True(open.IsEnabled);
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(page.Id, requested);
            Assert.False(view.IsLoaded);
        });
    }

    /// <summary>The graph query has a visible label as well as an accessible name, without filling it with fake query text.</summary>
    [Fact]
    public void GraphComponentExposesItsSearchCaptionWithoutChangingTheQuery()
    {
        RunOnSta(() =>
        {
            GraphView view = new();
            TextBox query = FindGraphField<TextBox>(view, "search");
            TextBlock caption = FindGraphField<TextBlock>(view, "searchLabel");
            Assert.Equal(LocalizationService.Instance["graph.search"], caption.Text);
            Assert.Equal(string.Empty, query.Text);
            Assert.Same(caption, System.Windows.Automation.AutomationProperties.GetLabeledBy(query));
            Assert.False(view.IsLoaded);
        });
    }

    private static T FindGraphField<T>(GraphView view, string name) where T : class =>
        typeof(GraphView).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(view) as T
        ?? throw new InvalidOperationException("The production graph field was not found: " + name);
}
