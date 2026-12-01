using System.Windows;
using System.Windows.Controls;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Study;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Creates one explicit item in a real local space and optional existing folder.</summary>
internal sealed class CreateItemDialog : DialogWindow
{
    private readonly IReadOnlyList<PageDto> pages;
    private readonly ListBox kind = new() { SelectionMode = SelectionMode.Single, BorderThickness = new Thickness(0), Padding = new Thickness(0) };
    private readonly TextBox title = new() { MaxLength = 200 };
    private readonly ComboBox space = new() { DisplayMemberPath = "Title" };
    private readonly ComboBox parent = new() { DisplayMemberPath = "Label" };
    private readonly ComboBox template = new() { DisplayMemberPath = "Label" };
    private FrameworkElement? invalidField;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Focusable = true, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock templateHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 12 };
    private readonly Guid? initialParent;
    private bool initializing = true;
    private sealed record KindOption(string Kind, string Label);
    private sealed record TemplateOption(string Id, string Label);

    /// <summary>Builds a bounded scrollable form; selected space/folder are defaults rather than hidden implicit destinations.</summary>
    internal CreateItemDialog(Window owner, IReadOnlyList<SpaceDto> spaces, IReadOnlyList<PageDto> pages,
        Guid? selectedSpace = null, Guid? selectedFolder = null, string initialKind = PageItemKinds.Note)
        : base(owner, LocalizationService.Instance["create.heading"], 700)
    {
        this.pages = pages;
        initialParent = selectedFolder;
        StackPanel form = new();
        form.Children.Add(new TextBlock { Text = Title, FontSize = 25, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 18) });
        FrameworkElementFactory options = new(typeof(WrapPanel));
        options.SetValue(WrapPanel.ItemWidthProperty, 112d);
        kind.ItemsPanel = new ItemsPanelTemplate(options);
        kind.DisplayMemberPath = "Label";
        kind.ItemsSource = ItemCreationModel.Kinds.Select(value => new KindOption(value, LocalizationService.Instance["item." + value])).ToArray();
        kind.SelectedItem = kind.Items.OfType<KindOption>().Single(value => value.Kind == initialKind);
        kind.SelectionChanged += KindChanged;
        AddField(form, "create.kind", kind);
        AddField(form, "create.title", title);
        space.ItemsSource = spaces.Where(value => !value.IsTrashed).OrderBy(value => value.Title, StringComparer.OrdinalIgnoreCase).ToArray();
        space.SelectedItem = space.Items.OfType<SpaceDto>().FirstOrDefault(value => value.Id == selectedSpace) ?? space.Items.OfType<SpaceDto>().FirstOrDefault();
        space.SelectionChanged += SpaceChanged;
        Grid destination = new();
        destination.ColumnDefinitions.Add(new ColumnDefinition());
        destination.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        destination.ColumnDefinitions.Add(new ColumnDefinition());
        destination.Children.Add(Field("create.space", space));
        StackPanel folderField = Field("create.parent", parent);
        Grid.SetColumn(folderField, 2);
        destination.Children.Add(folderField);
        form.Children.Add(destination);
        AddField(form, "create.template", template);
        templateHint.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        form.Children.Add(templateHint);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        form.Children.Add(status);
        WrapPanel actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        actions.Children.Add(new Button { Content = LocalizationService.Instance["common.cancel"], IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
        Button create = new() { Content = LocalizationService.Instance["create.confirm"], IsDefault = true };
        create.SetResourceReference(StyleProperty, "StudyDesk.PrimaryButton");
        create.Click += CreateClicked;
        actions.Children.Add(create);
        SetBody(new DialogContentLayout(form, actions, 550));
        initializing = false;
        UpdateDestinations();
        UpdateTemplates();
        Loaded += FocusTitle;
    }

    /// <summary>Gets only values explicitly approved after complete native validation.</summary>
    internal ItemCreationRequest? Value { get; private set; }
    /// <summary>Places focus in the required title input only when the user opens the form.</summary>
    private void FocusTitle(object sender, RoutedEventArgs e) => title.Focus();
    /// <summary>Refreshes only template choices when the item type changes.</summary>
    private void KindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initializing)
        {
            UpdateTemplates();
        }
    }
    /// <summary>Refreshes actual eligible parent folders when the destination space changes.</summary>
    private void SpaceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initializing)
        {
            UpdateDestinations();
        }
    }
    /// <summary>Preserves a parent only when it is a real folder in the selected space.</summary>
    private void UpdateDestinations()
    {
        Guid? previous = (parent.SelectedItem as FolderDestination)?.Id ?? initialParent;
        parent.ItemsSource = space.SelectedItem is SpaceDto selected
            ? ItemCreationModel.Destinations(pages, selected.Id, LocalizationService.Instance["create.root"])
            : [new FolderDestination(null, LocalizationService.Instance["create.root"])];
        parent.SelectedItem = parent.Items.OfType<FolderDestination>().FirstOrDefault(value => value.Id == previous) ?? parent.Items[0];
    }
    /// <summary>Explains that folders have no body and diagram templates contain editable structured elements.</summary>
    private void UpdateTemplates()
    {
        if (kind.SelectedItem is not KindOption selected)
        {
            return;
        }

        template.ItemsSource = ItemCreationModel.Templates(selected.Kind).Select(value => new TemplateOption(value.Id, LocalizationService.Instance[value.LabelKey])).ToArray();
        template.SelectedIndex = 0;
        template.IsEnabled = selected.Kind != PageItemKinds.Folder;
        templateHint.Text = LocalizationService.Instance[selected.Kind == PageItemKinds.Folder ? "create.folderHint" : selected.Kind == PageItemKinds.Diagram ? "create.diagramHint" : "create.templateHint"];
    }
    /// <summary>Rejects incomplete destinations while retaining every entered value for correction.</summary>
    private void CreateClicked(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(title.Text)) { ShowValidation("create.titleRequired", title); return; }
        if (space.SelectedItem is not SpaceDto selected || selected.IsTrashed || kind.SelectedItem is not KindOption selectedKind || template.SelectedItem is not TemplateOption selectedTemplate)
        { ShowValidation("create.spaceRequired", space); return; }
        Guid? parentId = (parent.SelectedItem as FolderDestination)?.Id;
        if (parentId.HasValue && !pages.Any(page => page.Id == parentId && page.SpaceId == selected.Id && page.ItemKind == PageItemKinds.Folder && !page.IsTrashed))
        { ShowValidation("create.parentInvalid", parent); return; }
        string content = ItemCreationModel.CreateContent(selectedKind.Kind, selectedTemplate.Id, key => LocalizationService.Instance[key]);
        Value = new(selected.Id, parentId, title.Text.Trim(), selectedKind.Kind, content);
        DialogResult = true;
    }
    /// <summary>Pairs a localized label and its keyboard-accessible native input.</summary>
    private static StackPanel Field(string key, Control input)
    {
        string label = LocalizationService.Instance[key];
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        StackPanel field = new() { Margin = new Thickness(0, 0, 0, 16) };
        field.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 7) });
        field.Children.Add(input);
        return field;
    }
    /// <summary>Adds one full-width labeled form field.</summary>
    private static void AddField(Panel panel, string key, Control input) => panel.Children.Add(Field(key, input));

    /// <summary>Keeps the error associated with its field and brings the focused correction target into the form viewport.</summary>
    private void ShowValidation(string key, FrameworkElement? field = null)
    {
        if (invalidField is not null)
        {
            System.Windows.Automation.AutomationProperties.SetHelpText(invalidField, string.Empty);
        }
        invalidField = field;
        status.Text = LocalizationService.Instance[key];
        if (field is not null)
        {
            System.Windows.Automation.AutomationProperties.SetHelpText(field, status.Text);
            field.Focus();
            field.BringIntoView();
        }
        else
        {
            status.Focus();
            status.BringIntoView();
        }
    }
}
