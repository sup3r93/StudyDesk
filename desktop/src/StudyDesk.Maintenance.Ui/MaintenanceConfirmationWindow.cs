using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace StudyDesk.Maintenance.Ui;

/// <summary>Provides a separate explicit confirmation, with keyboard focus initially on the safe return action.</summary>
internal sealed class MaintenanceConfirmationWindow : Window
{
    internal MaintenanceConfirmationWindow(Window owner, MaintenancePreview plan, MaintenanceStrings strings)
    {
        MaintenanceWindowStyle.Initialize(this);
        Owner = owner;
        Title = strings[plan.Tool == MaintenanceTool.Updater ? "confirm.update.title" : "confirm.uninstall.title"];
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(strings.Culture.IetfLanguageTag);
        Width = 800;
        Height = 620;
        MinWidth = 520;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Grid layout = new() { Margin = new Thickness(24) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        TextBlock question = new()
        {
            Text = strings[plan.Tool == MaintenanceTool.Updater ? "confirm.update" : "confirm.uninstall"],
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16),
        };
        layout.Children.Add(question);
        TextBox review = new()
        {
            Text = MaintenancePreviewText.Format(plan, strings),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Style = FindResource("StudyDesk.TextBox") as Style,
        };
        AutomationProperties.SetName(review, strings["preview"]);
        Grid.SetRow(review, 1);
        layout.Children.Add(review);
        WrapPanel actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button back = CreateButton(strings["confirm.cancel"], primary: false);
        back.IsCancel = true;
        back.IsDefault = true;
        back.Click += (_, _) => DialogResult = false;
        Button proceed = CreateButton(strings["confirm.continue"], primary: true);
        proceed.Click += (_, _) => DialogResult = true;
        actions.Children.Add(back);
        actions.Children.Add(proceed);
        Grid.SetRow(actions, 2);
        layout.Children.Add(actions);
        Content = layout;
        Loaded += (_, _) => Keyboard.Focus(back);
    }

    /// <summary>Uses wrapped translated labels and the same focus-visible native styles as the main window.</summary>
    private Button CreateButton(string text, bool primary)
    {
        Button button = new()
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
            Style = FindResource(primary ? "StudyDesk.PrimaryButton" : "StudyDesk.SecondaryButton") as Style,
            Margin = new Thickness(8, 0, 0, 6),
            MaxWidth = 280,
        };
        AutomationProperties.SetName(button, text);
        return button;
    }
}
