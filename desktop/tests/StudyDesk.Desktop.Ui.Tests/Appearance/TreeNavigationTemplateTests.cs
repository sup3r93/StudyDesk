using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.Appearance;

/// <summary>Exercises production tree templates in disconnected controls; no Window, MainWindow, dispatcher loop or input device is used.</summary>
public sealed class TreeNavigationTemplateTests
{
    /// <summary>Native parts must move real content, retain logical scrolling and report the resulting offsets and viewport.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TreeScrollPartsRetainRealOffsetsAndContent(bool deep, bool logical)
    {
        RunOnSta(() =>
        {
            var (surface, tree) = CreateTree(deep, logical);
            ScrollViewer scroll = Assert.IsType<ScrollViewer>(tree.Template.FindName("PART_ScrollViewer", tree));
            Assert.False(scroll.Focusable);
            Assert.Equal(logical, scroll.CanContentScroll);
            Assert.Equal(KeyboardNavigationMode.Contained, System.Windows.Input.KeyboardNavigation.GetDirectionalNavigation(tree));
            ScrollContentPresenter content = Assert.IsType<ScrollContentPresenter>(scroll.Template.FindName("PART_ScrollContentPresenter", scroll));
            Assert.Same(scroll.Content, content.Content);
            Assert.IsType<ItemsPresenter>(content.Content);
            scroll.ScrollToEnd();
            scroll.ScrollToRightEnd();
            Layout(surface);
            var (nativeSurface, nativeTree) = CreateTree(deep, logical, frameworkTemplate: true);
            Assert.Null(nativeTree.Style);
            Assert.Null(nativeTree.Template.FindName("LibraryTreeChrome", nativeTree));
            ScrollViewer native = VisualDescendants(nativeTree).OfType<ScrollViewer>().First();
            native.ScrollToEnd();
            native.ScrollToRightEnd();
            Layout(nativeSurface);
            // Compare the real framework virtualization trigger rather than inventing logical or pixel extents.
            Assert.Equal(native.ScrollableHeight, scroll.ScrollableHeight, 5);
            Assert.Equal(native.ScrollableWidth, scroll.ScrollableWidth, 5);
            Assert.Equal(native.VerticalOffset, scroll.VerticalOffset, 5);
            Assert.Equal(native.HorizontalOffset, scroll.HorizontalOffset, 5);
            if (!logical) { Assert.True(scroll.VerticalOffset > 0); }
            Assert.Equal(deep, scroll.HorizontalOffset > 0);
            ScrollBar vertical = Assert.IsType<ScrollBar>(scroll.Template.FindName("PART_VerticalScrollBar", scroll));
            ScrollBar horizontal = Assert.IsType<ScrollBar>(scroll.Template.FindName("PART_HorizontalScrollBar", scroll));
            Assert.Equal(scroll.VerticalOffset, vertical.Value, 5);
            Assert.Equal(scroll.HorizontalOffset, horizontal.Value, 5);
            Assert.Equal(scroll.ScrollableHeight, vertical.Maximum, 5);
            Assert.Equal(scroll.ScrollableWidth, horizontal.Maximum, 5);
            Assert.Equal(scroll.ViewportHeight, vertical.ViewportSize, 5);
            Assert.Equal(scroll.ViewportWidth, horizontal.ViewportSize, 5);
            Assert.Equal(deep ? Visibility.Visible : Visibility.Collapsed, horizontal.Visibility);
            Assert.False(vertical.Focusable);
            Assert.False(horizontal.Focusable);
            scroll.ScrollToHome();
            scroll.ScrollToLeftEnd();
            Layout(surface);
            Assert.Equal(0, scroll.VerticalOffset);
            Assert.Equal(0, scroll.HorizontalOffset);
        });
    }

    /// <summary>Disabling the owner cannot introduce a system-gray tree surface; live palette changes also update the two-axis corner.</summary>
    [Theory]
    [InlineData("#1E242D")]
    [InlineData("#E9EEF4")]
    public void DisabledTreeRetainsItsSurfaceAndLiveCorner(string color)
    {
        RunOnSta(() =>
        {
            var (surface, tree) = CreateTree(true, false);
            SolidColorBrush library = new((Color)ColorConverter.ConvertFromString(color));
            surface.Resources["StudyDesk.LibraryBrush"] = library;
            Border chrome = Assert.IsType<Border>(tree.Template.FindName("LibraryTreeChrome", tree));
            ScrollViewer scroll = Assert.IsType<ScrollViewer>(tree.Template.FindName("PART_ScrollViewer", tree));
            Border corner = Assert.IsType<Border>(scroll.Template.FindName("TreeScrollCorner", scroll));
            Assert.Same(tree.Background, chrome.Background);
            surface.IsEnabled = false;
            Layout(surface);
            Assert.False(tree.IsEnabled);
            Assert.Same(tree.Background, chrome.Background);
            Assert.Equal(BaseValueSource.ParentTemplate, DependencyPropertyHelper.GetValueSource(chrome, Border.BackgroundProperty).BaseValueSource);
            Assert.Same(library, corner.Background);
            SolidColorBrush highContrastLibrary = new(Colors.Black);
            surface.Resources["StudyDesk.LibraryBrush"] = highContrastLibrary;
            surface.Resources["StudyDesk.TextBrush"] = new SolidColorBrush(Colors.White);
            surface.Resources["StudyDesk.MutedTextBrush"] = new SolidColorBrush(Colors.White);
            Layout(surface);
            Assert.Same(highContrastLibrary, corner.Background);
            Assert.Same(tree.Background, chrome.Background);
            Assert.NotEmpty(tree.Items);
        });
    }

    /// <summary>Selection remains distinguishable from hover even in a contrast palette where both fills are equal.</summary>
    [Fact]
    public void ActiveNavigationRetainsANonColorMarkerAndNativeFocusStyle()
    {
        RunOnSta(() =>
        {
            ResourceDictionary resources = LoadResources();
            resources["StudyDesk.SelectionBrush"] = new SolidColorBrush(Colors.Black);
            resources["StudyDesk.HoverBrush"] = new SolidColorBrush(Colors.Black);
            resources["StudyDesk.AccentBrush"] = new SolidColorBrush(Colors.Yellow);
            Button normal = new() { Content = "Trash", Style = Assert.IsType<Style>(resources["NavigationButton"]) };
            Button active = new() { Content = "Tasks", Style = Assert.IsType<Style>(resources["NavigationSelectedButton"]) };
            StackPanel buttons = new(); buttons.Children.Add(normal); buttons.Children.Add(active);
            Border surface = new() { Resources = resources, Child = buttons };
            Layout(surface);
            Assert.True(active.BorderThickness.Left > active.BorderThickness.Right);
            Assert.Equal(normal.BorderThickness.Left, normal.BorderThickness.Right);
            Assert.NotNull(normal.FocusVisualStyle);
            Assert.Same(normal.FocusVisualStyle, active.FocusVisualStyle);
            Assert.Equal("Trash", normal.Content);
            Assert.Equal("Tasks", active.Content);
        });
    }

    /// <summary>A pointer over a tree row cannot replace its selected state with a hover fill.</summary>
    [Fact]
    public void TreeHoverRequiresAnUnselectedRow()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement style = LoadSource().Descendants(presentation + "Style").Single(node => (string?)node.Attribute(xaml + "Key") == "LibraryTreeItem");
        XElement hover = style.Descendants(presentation + "MultiTrigger").Single(node => node.Descendants(presentation + "Condition")
            .Any(condition => (string?)condition.Attribute("Property") == "IsMouseOver"));
        Assert.Contains(hover.Descendants(presentation + "Condition"), node => (string?)node.Attribute("Property") == "IsSelected" && (string?)node.Attribute("Value") == "False");
        Assert.Contains(hover.Descendants(presentation + "Setter"), node => (string?)node.Attribute("Property") == "Background" && (string?)node.Attribute("Value") == "{DynamicResource StudyDesk.HoverBrush}");
    }

    private static (Border Surface, TreeView Tree) CreateTree(bool deep, bool logical, bool frameworkTemplate = false)
    {
        ResourceDictionary resources = LoadResources();
        Style itemStyle = Assert.IsType<Style>(resources["LibraryTreeItem"]);
        TreeView tree = new()
        {
            Width = 210,
            Height = 160,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Style = frameworkTemplate ? null : Assert.IsType<Style>(resources["StudyDesk.LibraryTree"]),
            ItemContainerStyle = itemStyle,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(tree, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(tree, ScrollBarVisibility.Auto);
        ScrollViewer.SetCanContentScroll(tree, logical);
        VirtualizingPanel.SetIsVirtualizing(tree, logical);
        if (deep)
        {
            TreeViewItem parent = new() { Header = "Original synthetic Ω 🩺", Style = itemStyle, IsExpanded = true };
            tree.Items.Add(parent);
            for (int index = 0; index < 18; index++)
            {
                TreeViewItem child = new() { Header = "Retained child " + index, Style = itemStyle, IsExpanded = true };
                parent.Items.Add(child); parent = child;
            }
        }
        else
        {
            for (int index = 0; index < 10; index++) { tree.Items.Add(new TreeViewItem { Header = "Row " + index, Style = itemStyle }); }
        }
        Border surface = new() { Resources = resources, Child = tree };
        Layout(surface);
        return (surface, tree);
    }

    private static ResourceDictionary LoadResources()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement dictionary = new(presentation + "ResourceDictionary", new XAttribute(XNamespace.Xmlns + "x", xaml.NamespaceName),
            new XElement(presentation + "ResourceDictionary.MergedDictionaries", new XElement(presentation + "ResourceDictionary",
                new XAttribute("Source", "pack://application:,,,/StudyDesk;component/Themes/StudyDeskTheme.xaml"))));
        foreach (XElement style in LoadSource().Descendants(presentation + "Style").Where(node => (string?)node.Attribute(xaml + "Key") is "NavigationButton" or "NavigationSelectedButton" or "LibraryTreeItem"))
        { dictionary.Add(new XElement(style)); }
        return Assert.IsType<ResourceDictionary>(XamlReader.Parse(dictionary.ToString()));
    }

    private static XDocument LoadSource() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "TestSources", "MainWindow.xaml"));

    private static void Layout(Border root)
    {
        for (int pass = 0; pass < 3; pass++) { root.Measure(new Size(260, 240)); root.Arrange(new Rect(0, 0, 260, 240)); root.UpdateLayout(); }
    }

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in VisualDescendants(child)) { yield return descendant; }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        Thread thread = new(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) { ExceptionDispatchInfo.Capture(failure).Throw(); }
    }
}
