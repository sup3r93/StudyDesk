using System.Windows;
using System.Windows.Controls;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Localization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Measures the actual shared form/footer without a Window, profile, network or input device.</summary>
public sealed partial class NativeBindingTests
{
    private static readonly string[] DialogDecisionKeys = ["personalSync.useLocal", "personalSync.useServer", "common.cancel"];
    /// <summary>A tall form must scroll rather than pushing a wrapped footer outside compact logical work areas.</summary>
    [Theory]
    [InlineData("it", 300, 244)]
    [InlineData("en", 300, 244)]
    [InlineData("it", 360, 300)]
    [InlineData("en", 360, 300)]
    [InlineData("it", 660, 480)]
    [InlineData("en", 660, 480)]
    [InlineData("it", 840, 650)]
    [InlineData("en", 840, 650)]
    public void DialogContentKeepsEveryActionInsideItsFiniteBody(string language, double width, double height)
    {
        RunOnSta(() =>
        {
            LocalizationService text = new(language);
            StackPanel form = new();
            form.Children.Add(new TextBlock { Text = text["personalSync.compareDescription"], TextWrapping = TextWrapping.Wrap, FontSize = 18 });
            for (int index = 0; index < 12; index++)
            {
                form.Children.Add(new TextBlock { Text = text["personal.title"], Margin = new Thickness(0, 8, 0, 4) });
                form.Children.Add(new TextBox { Text = "Synthetic unchanged draft Ω", Height = 36 });
            }
            WrapPanel actions = new();
            foreach (string key in DialogDecisionKeys)
            {
                actions.Children.Add(new Button
                {
                    Content = new TextBlock { Text = text[key], TextWrapping = TextWrapping.Wrap },
                    MinHeight = 36,
                    Padding = new Thickness(12, 6, 12, 6),
                    Margin = new Thickness(0, 0, 8, 8),
                    FontSize = 13,
                });
            }
            DialogContentLayout layout = new(form, actions);
            layout.Measure(new Size(width, height));
            layout.Arrange(new Rect(0, 0, width, height));
            layout.UpdateLayout();
            Assert.True(layout.FormScroll.ViewportHeight > 0);
            Assert.True(layout.FormScroll.ScrollableHeight > 0);
            foreach (Button button in actions.Children.OfType<Button>())
            {
                Rect bounds = button.TransformToAncestor(layout).TransformBounds(new Rect(button.RenderSize));
                Assert.InRange(bounds.Left, -0.5, layout.ActualWidth + 0.5);
                Assert.InRange(bounds.Right, 0, layout.ActualWidth + 0.5);
                Assert.InRange(bounds.Top, -0.5, layout.ActualHeight + 0.5);
                Assert.InRange(bounds.Bottom, 0, layout.ActualHeight + 0.5);
                Assert.True(button.ActualHeight >= 36);
            }
            Assert.All(form.Children.OfType<TextBox>(), input => Assert.Equal("Synthetic unchanged draft Ω", input.Text));
        });
    }

    /// <summary>The shared composition must not preselect a conflict choice, replace handlers or accept upload consent.</summary>
    [Fact]
    public void DialogContentPreservesExplicitChoiceAndConsentControls()
    {
        RunOnSta(() =>
        {
            CheckBox consent = new() { IsChecked = false };
            Button first = new() { Content = "Local" };
            Button second = new() { Content = "Center" };
            int clicked = 0;
            first.Click += (_, _) => clicked++;
            WrapPanel actions = new();
            actions.Children.Add(first);
            actions.Children.Add(second);
            DialogContentLayout layout = new(consent, actions);
            Assert.Same(consent, layout.FormScroll.Content);
            Assert.Same(actions, layout.Footer);
            Assert.False(consent.IsChecked);
            Assert.False(first.IsDefault);
            Assert.False(second.IsDefault);
            Assert.Equal(0, clicked);
            first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, clicked);
        });
    }
}
