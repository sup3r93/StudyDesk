using System.Windows;
using System.Windows.Controls;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Lets a form shrink and scroll while keeping its wrapping action footer inside the available dialog body.</summary>
internal sealed class DialogContentLayout : Grid
{
    /// <summary>Measures the footer first and gives the remaining finite height to the form without a minimum viewport.</summary>
    internal DialogContentLayout(UIElement form, WrapPanel actions, double preferredFormHeight = 560)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(actions);
        if (!double.IsFinite(preferredFormHeight) || preferredFormHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(preferredFormHeight));
        }
        Margin = new Thickness(24, 10, 24, 20);
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        FormScroll = new ScrollViewer
        {
            Content = form,
            MaxHeight = preferredFormHeight,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 10, 0),
            Focusable = false,
        };
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0, 16, 0, 0);
        Footer = actions;
        Children.Add(FormScroll);
        SetRow(actions, 1);
        Children.Add(actions);
    }

    /// <summary>Gets the actual form viewport for disconnected layout verification.</summary>
    internal ScrollViewer FormScroll { get; }
    /// <summary>Gets the existing action controls without changing their handlers, defaults or enabled state.</summary>
    internal WrapPanel Footer { get; }
}
