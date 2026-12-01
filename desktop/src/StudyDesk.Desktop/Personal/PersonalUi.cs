using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop.Personal;

/// <summary>Builds native controls from existing theme resources and localized accessible captions.</summary>
internal static class PersonalUi
{
    internal static LocalizationService Text => LocalizationService.Instance;

    /// <summary>Uses a read-only resource binding that refreshes without translating user content.</summary>
    internal static void Bind(DependencyObject target, DependencyProperty property, string key) =>
        BindingOperations.SetBinding(target, property, new Binding("[" + key + "]") { Source = Text, Mode = BindingMode.OneWay });

    /// <summary>Creates a wrapping resource caption.</summary>
    internal static TextBlock Caption(string key, double size = 13, bool muted = false)
    {
        TextBlock text = new() { TextWrapping = TextWrapping.Wrap, FontSize = size };
        Bind(text, TextBlock.TextProperty, key);
        if (muted) { text.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush"); }
        return text;
    }

    /// <summary>Creates an existing themed native button with a localized accessible name.</summary>
    internal static Button Button(string key, RoutedEventHandler click, bool primary = false)
    {
        Button button = new() { Margin = new Thickness(0, 0, 8, 8), MinHeight = 36 };
        Bind(button, ContentControl.ContentProperty, key);
        Bind(button, AutomationProperties.NameProperty, key);
        button.SetResourceReference(FrameworkElement.StyleProperty, primary ? "StudyDesk.PrimaryButton" : "StudyDesk.SecondaryButton");
        button.Click += click;
        return button;
    }

    /// <summary>Keeps a checkbox label readable at compact widths while retaining its full localized accessible name.</summary>
    internal static void SetCheckBoxCaption(CheckBox input, string key)
    {
        TextBlock caption = new() { TextWrapping = TextWrapping.Wrap };
        Bind(caption, TextBlock.TextProperty, key);
        input.Content = caption;
        Bind(input, AutomationProperties.NameProperty, key);
    }

    /// <summary>Pairs a caption with a named input in the same keyboard order as the visible layout.</summary>
    internal static StackPanel Field(string key, Control input)
    {
        StackPanel field = new() { Margin = new Thickness(0, 0, 0, 14) };
        TextBlock caption = Caption(key);
        caption.FontWeight = FontWeights.SemiBold;
        caption.Margin = new Thickness(0, 0, 0, 6);
        field.Children.Add(caption);
        Bind(input, AutomationProperties.NameProperty, key);
        field.Children.Add(input);
        return field;
    }

    /// <summary>Adds two bounded fields without compressing five or more columns into a small dialog.</summary>
    internal static void Pair(Panel form, string firstKey, Control first, string secondKey, Control second)
    {
        Grid row = new();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(Field(firstKey, first));
        StackPanel other = Field(secondKey, second);
        Grid.SetColumn(other, 2);
        row.Children.Add(other);
        form.Children.Add(row);
    }

    /// <summary>Shows all supported enum values using dedicated resource keys rather than technical names.</summary>
    internal static void EnumItems<T>(ComboBox control, string prefix, T selected) where T : struct, Enum
    {
        control.Items.Clear();
        foreach (T value in Enum.GetValues<T>())
        {
            ComboBoxItem option = new() { Tag = value };
            Bind(option, ContentControl.ContentProperty, prefix + value);
            control.Items.Add(option);
            if (value.Equals(selected)) { control.SelectedItem = option; }
        }
    }

    /// <summary>Reads an explicitly selected typed value without parsing a translated caption.</summary>
    internal static T Selected<T>(ComboBox control, T fallback) where T : struct, Enum =>
        control.SelectedItem is ComboBoxItem { Tag: T value } ? value : fallback;
}
