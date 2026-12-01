using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Selects a retained issue for a separate explicit whole-head review, without choosing either version.</summary>
internal sealed class PersonalSyncIssuePickerDialog : DialogWindow
{
    private readonly ListBox items = new() { MinHeight = 160, MaxHeight = 340, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly Button review;
    private sealed record Row(PersonalSyncIssue Issue, string Label);
    internal PersonalSyncIssue? SelectedIssue { get; private set; }

    internal PersonalSyncIssuePickerDialog(Window owner, IReadOnlyList<PersonalSyncIssue> issues)
        : base(owner, PersonalUi.Text["personalSync.issuesTitle"], 720)
    {
        StackPanel body = new();
        body.Children.Add(PersonalUi.Caption("personalSync.issuesTitle", 24));
        TextBlock explanation = PersonalUi.Caption("personalSync.historyRetained", 13, true);
        explanation.Margin = new Thickness(0, 12, 0, 16);
        body.Children.Add(explanation);
        FrameworkElementFactory label = new(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(Row.Label)));
        label.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        label.SetValue(MarginProperty, new Thickness(6));
        items.ItemTemplate = new DataTemplate { VisualTree = label };
        items.ItemsSource = issues.Select(issue => new Row(issue, PersonalSyncPresentation.IssueLabel(issue, PersonalUi.Text))).ToArray();
        AutomationProperties.SetName(items, PersonalUi.Text["personalSync.issuesTitle"]);
        body.Children.Add(items);
        if (issues.Count == 0) { body.Children.Add(PersonalUi.Caption("personalSync.noIssues")); }
        WrapPanel actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        review = PersonalUi.Button("personalSync.compare", (_, _) =>
        {
            if (items.SelectedItem is Row { Issue.DecisionPending: false } selected) { SelectedIssue = selected.Issue; DialogResult = true; }
        });
        review.IsEnabled = false;
        review.IsDefault = true;
        actions.Children.Add(review);
        Button close = PersonalUi.Button("personal.close", (_, _) => DialogResult = false);
        close.IsCancel = true;
        actions.Children.Add(close);
        items.SelectionChanged += (_, _) => review.IsEnabled = items.SelectedItem is Row { Issue.DecisionPending: false };
        SetBody(new DialogContentLayout(body, actions, 500));
    }

}
