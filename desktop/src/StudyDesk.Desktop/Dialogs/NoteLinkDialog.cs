using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Study;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Lets the owner search authorized local documents and approve an editable plain-text link label.</summary>
internal sealed class NoteLinkDialog : DialogWindow
{
    private readonly IReadOnlyList<SpaceDto> spaces;
    private readonly IReadOnlyList<PageDto> pages;
    private readonly TextBox query = new() { MaxLength = 200 };
    private readonly ListBox targets = new() { DisplayMemberPath = "DisplayLabel", MinHeight = 120, MaxHeight = 220 };
    private readonly TextBox label = new() { MaxLength = NoteLinkSelection.MaximumLabelLength };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 12) };
    private readonly TextBlock validation = new() { TextWrapping = TextWrapping.Wrap, Focusable = true, Margin = new Thickness(0, 8, 0, 0) };
    private FrameworkElement? invalidField;
    private bool changingLabel;
    private bool customLabel;

    /// <summary>Creates a bounded native form using existing local records, without credentials or network requests.</summary>
    internal NoteLinkDialog(Window owner, IReadOnlyList<SpaceDto> spaces, IReadOnlyList<PageDto> pages)
        : base(owner, LocalizationService.Instance["noteLink.heading"], 650)
    {
        this.spaces = spaces;
        this.pages = pages;
        StackPanel form = new();
        form.Children.Add(new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        TextBlock hint = new() { Text = LocalizationService.Instance["noteLink.description"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        form.Children.Add(hint);
        AddField(form, "noteLink.search", query);
        AddField(form, "noteLink.target", targets);
        status.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        form.Children.Add(status);
        AddField(form, "noteLink.label", label);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(validation, System.Windows.Automation.AutomationLiveSetting.Polite);
        form.Children.Add(validation);
        Style itemStyle = new(typeof(ListBoxItem), (Style)FindResource("StudyDesk.ListBoxItem"));
        itemStyle.Setters.Add(new Setter(System.Windows.Automation.AutomationProperties.NameProperty, new Binding("DisplayLabel") { Mode = BindingMode.OneWay }));
        itemStyle.Setters.Add(new Setter(ToolTipProperty, new Binding("SpaceTitle") { Mode = BindingMode.OneWay }));
        targets.ItemContainerStyle = itemStyle;
        query.TextChanged += QueryChanged;
        targets.SelectionChanged += TargetChanged;
        label.TextChanged += LabelChanged;
        WrapPanel actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        actions.Children.Add(new Button { Content = LocalizationService.Instance["common.cancel"], IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
        Button insert = new() { Content = LocalizationService.Instance["noteLink.insert"], IsDefault = true };
        insert.SetResourceReference(StyleProperty, "StudyDesk.PrimaryButton");
        insert.Click += InsertClicked;
        actions.Children.Add(insert);
        SetBody(new DialogContentLayout(form, actions, 530));
        RefreshTargets();
        Loaded += FocusQuery;
    }

    /// <summary>Contains a valid choice only after the owner confirms the target and label.</summary>
    internal NoteLinkChoice? Value { get; private set; }
    /// <summary>Focuses search only when this dialog is actually opened by its owner.</summary>
    private void FocusQuery(object sender, RoutedEventArgs e) => query.Focus();
    /// <summary>Filters the native bounded target list without changing any stored document.</summary>
    private void QueryChanged(object sender, TextChangedEventArgs e) => RefreshTargets();
    /// <summary>Keeps a deliberately customized label while defaulting untouched labels to the selected note title.</summary>
    private void TargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (customLabel || targets.SelectedItem is not NoteLinkTarget target)
        {
            return;
        }
        changingLabel = true;
        label.Text = target.Title;
        changingLabel = false;
    }
    /// <summary>Distinguishes user wording from automatic title defaults.</summary>
    private void LabelChanged(object sender, TextChangedEventArgs e)
    {
        if (!changingLabel)
        {
            customLabel = true;
        }
    }
    /// <summary>Preserves target selection when it remains in the filtered results and labels bounded output honestly.</summary>
    private void RefreshTargets()
    {
        Guid? previous = (targets.SelectedItem as NoteLinkTarget)?.Page.Id;
        IReadOnlyList<NoteLinkTarget> results = NoteLinkSelection.Find(spaces, pages, query.Text);
        targets.ItemsSource = results;
        targets.SelectedItem = results.FirstOrDefault(value => value.Page.Id == previous) ?? (results.Count == 0 ? null : results[0]);
        status.Text = LocalizationService.Instance[results.Count == 0 ? "noteLink.noTargets" : results.Count == NoteLinkSelection.MaximumTargets ? "noteLink.limited" : "noteLink.choose"];
    }
    /// <summary>Approves only a real eligible target and a bounded plain label; invalid input remains visible.</summary>
    private void InsertClicked(object sender, RoutedEventArgs e)
    {
        if (targets.SelectedItem is not NoteLinkTarget target)
        {
            ShowValidation(targets);
            return;
        }
        if (!NoteLinkSelection.TryCreate(target.Page.Id, label.Text, out NoteLinkChoice? choice))
        {
            ShowValidation(label);
            return;
        }
        Value = choice;
        DialogResult = true;
    }
    /// <summary>Keeps validation visible beside its correction target without changing raw input or target selection.</summary>
    private void ShowValidation(Control field)
    {
        if (invalidField is not null)
        {
            System.Windows.Automation.AutomationProperties.SetHelpText(invalidField, string.Empty);
        }
        invalidField = field;
        validation.Text = LocalizationService.Instance["noteLink.invalid"];
        System.Windows.Automation.AutomationProperties.SetHelpText(field, validation.Text);
        if (field.Parent is Panel panel && ReferenceEquals(validation.Parent, panel))
        {
            panel.Children.Remove(validation);
            panel.Children.Insert(panel.Children.IndexOf(field), validation);
        }
        field.UpdateLayout();
        field.Focus();
        field.BringIntoView();
        if (field.Parent is Panel ownerPanel && ReferenceEquals(validation.Parent, ownerPanel))
        {
            Rect correction = field.TransformToAncestor(ownerPanel).TransformBounds(new Rect(field.RenderSize));
            correction.Union(validation.TransformToAncestor(ownerPanel).TransformBounds(new Rect(validation.RenderSize)));
            ownerPanel.BringIntoView(correction);
        }
        else
        {
            validation.BringIntoView();
        }
    }

    /// <summary>Pairs a localized caption with a named keyboard-accessible input.</summary>
    private static void AddField(Panel panel, string key, Control control)
    {
        string text = LocalizationService.Instance[key];
        System.Windows.Automation.AutomationProperties.SetName(control, text);
        panel.Children.Add(new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 7) });
        control.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(control);
    }
}
