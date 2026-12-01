using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Study;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Edits only user-supplied reference metadata without fetching any remote content.</summary>
public sealed class SourceDialog : DialogWindow
{
    private readonly Guid sourceId;
    private readonly PageStudyDataDto context;
    private readonly ComboBox kind = new();
    private readonly TextBox title = new() { MaxLength = 300 };
    private readonly TextBox authors = new() { MaxLength = 500 };
    private readonly TextBox publisher = new() { MaxLength = 300 };
    private readonly TextBox year = new() { MaxLength = 4 };
    private readonly TextBox url = new() { MaxLength = 2048 };
    private readonly TextBox doi = new() { MaxLength = 256 };
    private readonly TextBox pages = new() { MaxLength = 100 };
    private readonly StudyDateInput accessed = new();
    private readonly TextBox notes = new() { MaxLength = 2000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 76, MaxHeight = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private FrameworkElement? invalidField;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Focusable = true, Margin = new Thickness(0, 12, 0, 0) };

    /// <summary>Creates a bounded, scrollable native source form with explicit save and cancel actions.</summary>
    public SourceDialog(Window owner, PageStudyDataDto context, PageSourceDto? source = null)
        : base(owner, LocalizationService.Instance[source is null ? "source.dialogNew" : "source.dialogEdit"], 660)
    {
        this.context = context ?? throw new ArgumentNullException(nameof(context));
        sourceId = source?.Id ?? Guid.NewGuid();
        StackPanel form = new();
        form.Children.Add(new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        TextBlock description = new() { Text = LocalizationService.Instance["source.dialogDescription"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 20) };
        description.SetResourceReference(TextBlock.ForegroundProperty, "StudyDesk.MutedTextBrush");
        form.Children.Add(description);
        foreach (string value in new[] { "web", "book", "article", "video", "lecture", "other" })
        {
            kind.Items.Add(new ComboBoxItem { Tag = value, Content = LocalizationService.Instance["source." + value] });
        }
        AddPair(form, "source.kind", kind, "source.year", year);
        AddField(form, "source.title", title);
        AddField(form, "source.authors", authors);
        AddPair(form, "source.publisher", publisher, "source.pages", pages);
        AddField(form, "source.url", url);
        AddPair(form, "source.doi", doi, "source.accessed", accessed);
        AddField(form, "source.notes", notes);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        form.Children.Add(status);
        WrapPanel buttons = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(new Button { Content = LocalizationService.Instance["common.cancel"], IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
        Button save = new() { Content = LocalizationService.Instance["source.save"], IsDefault = true };
        save.SetResourceReference(StyleProperty, "StudyDesk.PrimaryButton");
        save.Click += SaveClicked;
        buttons.Children.Add(save);
        SetBody(new DialogContentLayout(form, buttons));
        kind.SelectedItem = kind.Items.OfType<ComboBoxItem>().First(item => Equals(item.Tag, source?.Kind ?? "web"));
        title.Text = source?.Title ?? string.Empty;
        authors.Text = source?.Authors ?? string.Empty;
        publisher.Text = source?.Publisher ?? string.Empty;
        year.Text = source?.PublicationYear?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        url.Text = source?.Url ?? string.Empty;
        doi.Text = source?.Doi ?? string.Empty;
        pages.Text = source?.Pages ?? string.Empty;
        accessed.SelectedDate = source?.AccessedOn?.ToDateTime(TimeOnly.MinValue);
        notes.Text = source?.Notes ?? string.Empty;
        Loaded += FocusTitle;
    }

    /// <summary>Gets the validated source only after explicit approval.</summary>
    public PageSourceDto? Value { get; private set; }

    /// <summary>Places keyboard focus in the required title field.</summary>
    private void FocusTitle(object sender, RoutedEventArgs e) => title.Focus();

    /// <summary>Pairs a localized label and native input without altering the control's accessible value.</summary>
    private static StackPanel Field(string key, Control input)
    {
        StackPanel field = new() { Margin = new Thickness(0, 0, 0, 13) };
        string label = LocalizationService.Instance[key];
        field.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        field.Children.Add(input);
        return field;
    }

    /// <summary>Adds one full-width form field.</summary>
    private static void AddField(Panel panel, string key, Control input) => panel.Children.Add(Field(key, input));

    /// <summary>Uses equal form columns with a fixed gutter while keeping keyboard order predictable.</summary>
    private static void AddPair(Panel panel, string firstKey, Control first, string secondKey, Control second)
    {
        Grid row = new();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(Field(firstKey, first));
        StackPanel other = Field(secondKey, second);
        Grid.SetColumn(other, 2);
        row.Children.Add(other);
        panel.Children.Add(row);
    }

    /// <summary>Validates with the shared contract codec before returning any form data.</summary>
    private void SaveClicked(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(title.Text))
        {
            ShowValidation("source.titleRequired", title);
            return;
        }
        if (!StudyDataCodec.IsSafeSourceUrl(url.Text.Trim()))
        {
            ShowValidation("source.invalidUrl", url);
            return;
        }
        int? publicationYear = null;
        if (!string.IsNullOrWhiteSpace(year.Text))
        {
            if (!int.TryParse(year.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) || parsed is < 1 or > 9999)
            {
                ShowValidation("source.invalidYear", year);
                return;
            }
            publicationYear = parsed;
        }
        if (!accessed.TryGetDate(out DateOnly? accessedOn))
        {
            ShowValidation("study.invalidDate", accessed);
            accessed.FocusText();
            return;
        }
        PageSourceDto candidate = new()
        {
            Id = sourceId,
            Kind = (string)((ComboBoxItem)kind.SelectedItem).Tag,
            Title = title.Text.Trim(),
            Authors = authors.Text.Trim(),
            Publisher = publisher.Text.Trim(),
            PublicationYear = publicationYear,
            Url = url.Text.Trim(),
            Doi = doi.Text.Trim(),
            Pages = pages.Text.Trim(),
            AccessedOn = accessedOn,
            Notes = notes.Text,
        };
        try
        {
            IReadOnlyList<PageSourceDto> sources = context.Sources.Any(source => source.Id == candidate.Id)
                ? context.Sources.Select(source => source.Id == candidate.Id ? candidate : source).ToArray()
                : [.. context.Sources, candidate];
            _ = StudyDataCodec.Serialize(context with { Sources = sources });
            Value = candidate;
            DialogResult = true;
        }
        catch (Exception error) when (error is ArgumentException or System.Text.Json.JsonException or System.IO.InvalidDataException or NotSupportedException)
        {
            ShowValidation("source.invalid");
        }
    }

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
