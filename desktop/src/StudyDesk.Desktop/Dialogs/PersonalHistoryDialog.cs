using System.Windows;
using System.Windows.Controls;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Displays committed UTC completion/reopening events without replacing the current task state.</summary>
internal sealed class PersonalHistoryDialog : DialogWindow
{
    internal PersonalHistoryDialog(Window owner, string title, IReadOnlyList<TaskTransition> history)
        : base(owner, PersonalUi.Text["personal.history"], 650)
    {
        StackPanel body = new();
        body.Children.Add(new TextBlock { Text = title, FontSize = 23, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        TextBox text = new()
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 380,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = history.Count == 0 ? PersonalUi.Text["personal.noHistory"]
                : string.Join(Environment.NewLine + Environment.NewLine, history.Select(item => PersonalUi.Text["personal.transition." + item.Kind] + " · " + item.OccurredAtUtc.ToString("u")))
        };
        System.Windows.Automation.AutomationProperties.SetName(text, PersonalUi.Text["personal.history"]);
        body.Children.Add(text);
        Button close = PersonalUi.Button("personal.close", (_, _) => DialogResult = true);
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 18, 0, 0);
        WrapPanel actions = new();
        actions.Children.Add(close);
        SetBody(new DialogContentLayout(body, actions, 430));
    }
}
