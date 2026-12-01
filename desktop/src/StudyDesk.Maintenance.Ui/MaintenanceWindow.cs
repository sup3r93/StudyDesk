using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace StudyDesk.Maintenance.Ui;

/// <summary>Shows real asynchronous maintenance with a complete read-only preview and a separate human confirmation.</summary>
internal sealed class MaintenanceWindow : Window
{
    private readonly MaintenanceController controller;
    private readonly List<(DependencyObject Element, string Key)> localized = [];
    private readonly List<Button> browseButtons = [];
    private readonly TextBox root = new();
    private readonly TextBox bundle = new();
    private readonly TextBox key = new();
    private readonly TextBox fingerprint = new();
    private readonly ComboBox language = new();
    private readonly ComboBox zoom = new();
    private readonly TextBox preview = new();
    private readonly TextBox remaining = new();
    private readonly TextBlock status = new();
    private readonly TextBlock recoveryWarning = new();
    private readonly TextBlock preferenceWarning = new();
    private readonly TextBlock noPreview = new();
    private readonly TextBlock resultHeading = new();
    private readonly CheckBox acknowledgement = new();
    private readonly Button verify = new();
    private readonly Button apply = new();
    private readonly Button recover = new();
    private readonly Button cancel = new();
    private readonly StackPanel scrollContent = new();
    private bool refreshing;

    /// <summary>Builds only presentation controls; no plan or application starts from the constructor.</summary>
    internal MaintenanceWindow(MaintenanceController controller)
    {
        this.controller = controller;
        MaintenanceWindowStyle.Initialize(this);
        Width = 1040;
        Height = 840;
        MinWidth = 640;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = BuildContent();
        root.Text = controller.Input.Root;
        bundle.Text = controller.Input.BundlePath;
        key.Text = controller.Input.PublicKeyPath;
        fingerprint.Text = controller.Input.Fingerprint;
        language.Items.Add(new ComboBoxItem { Content = "Italiano", Tag = "it" });
        language.Items.Add(new ComboBoxItem { Content = "English", Tag = "en" });
        language.SelectedIndex = Strings.Language == "it" ? 0 : 1;
        foreach (int percentage in new[] { 100, 125, 150, 175, 200 })
        {
            zoom.Items.Add(new ComboBoxItem { Content = percentage.ToString(CultureInfo.InvariantCulture) + "%", Tag = percentage });
        }
        zoom.SelectedIndex = 0;
        language.SelectionChanged += LanguageChanged;
        zoom.SelectionChanged += ZoomChanged;
        foreach (TextBox input in new[] { root, bundle, key, fingerprint }) { input.TextChanged += InputsChanged; }
        acknowledgement.Checked += AcknowledgementChanged;
        acknowledgement.Unchecked += AcknowledgementChanged;
        verify.Click += async (_, _) => await controller.VerifyAsync();
        apply.Click += async (_, _) => await controller.ApplyAsync(Confirm);
        recover.Click += async (_, _) => await controller.RecoverAsync();
        cancel.Click += (_, _) => controller.RequestCancellation();
        controller.Changed += ControllerChanged;
        Closing += WindowClosing;
        Closed += (_, _) => controller.Changed -= ControllerChanged;
        Loaded += (_, _) => root.Focus();
        RefreshLanguage();
        Refresh();
    }

    private MaintenanceStrings Strings => controller.Strings;

    /// <summary>Keeps status and actions visible while all fields and exact file lists can scroll at high DPI or zoom.</summary>
    private Grid BuildContent()
    {
        Grid layout = new() { Margin = new Thickness(24) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        StackPanel header = new() { Margin = new Thickness(0, 0, 0, 16) };
        TextBlock heading = AddText(header, TitleKey, 26);
        heading.FontWeight = FontWeights.SemiBold;
        AddText(header, controller.Tool == MaintenanceTool.Updater ? "updater.intro" : "uninstaller.intro");
        WrapPanel options = new() { Margin = new Thickness(0, 12, 0, 0) };
        AddChoice(options, language, "language");
        AddChoice(options, zoom, "zoom");
        header.Children.Add(options);
        preferenceWarning.TextWrapping = TextWrapping.Wrap;
        preferenceWarning.Visibility = Visibility.Collapsed;
        preferenceWarning.Margin = new Thickness(0, 8, 0, 0);
        header.Children.Add(preferenceWarning);
        layout.Children.Add(header);

        ScrollViewer scroll = new()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = scrollContent,
            Focusable = false,
            Padding = new Thickness(4, 4, 16, 8),
        };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        AddInput(root, "root", BrowseRoot);
        if (controller.Tool == MaintenanceTool.Updater)
        {
            AddInput(bundle, "bundle", () => BrowseFile(bundle, "zipFilter"));
            AddInput(key, "key", () => BrowseFile(key, "pemFilter"));
            AddInput(fingerprint, "fingerprint", null);
            fingerprint.MaxLength = 64;
            AddText(scrollContent, "trustHint");
        }
        else
        {
            AddText(scrollContent, "uninstallResidue");
            AddText(scrollContent, "personalData");
        }
        AddText(scrollContent, "preview", 20).Margin = new Thickness(0, 22, 0, 8);
        Register(noPreview, "noPreview");
        noPreview.TextWrapping = TextWrapping.Wrap;
        scrollContent.Children.Add(noPreview);
        ConfigureReviewBox(preview, "preview", 280);
        scrollContent.Children.Add(preview);
        acknowledgement.Style = FindResource("StudyDesk.CheckBox") as Style;
        acknowledgement.Margin = new Thickness(0, 14, 0, 8);
        acknowledgement.Content = new TextBlock { TextWrapping = TextWrapping.Wrap };
        scrollContent.Children.Add(acknowledgement);
        Register(resultHeading, "remaining");
        resultHeading.FontSize = 20;
        resultHeading.Margin = new Thickness(0, 18, 0, 8);
        scrollContent.Children.Add(resultHeading);
        ConfigureReviewBox(remaining, "remaining", 180);
        scrollContent.Children.Add(remaining);

        StackPanel footer = new() { Margin = new Thickness(0, 12, 0, 0) };
        status.TextWrapping = TextWrapping.Wrap;
        status.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        footer.Children.Add(status);
        Register(recoveryWarning, "status.recoveryNeeded");
        recoveryWarning.Margin = new Thickness(0, 8, 0, 0);
        recoveryWarning.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(recoveryWarning);
        WrapPanel actions = new() { Margin = new Thickness(0, 10, 0, 0) };
        AddButton(actions, verify, "verify", primary: false);
        verify.IsDefault = true;
        AddButton(actions, apply, controller.Tool == MaintenanceTool.Updater ? "apply.update" : "apply.uninstall", primary: true);
        AddButton(actions, cancel, "cancel", primary: false);
        Button close = new();
        AddButton(actions, close, "close", primary: false);
        close.Click += (_, _) => Close();
        footer.Children.Add(actions);
        WrapPanel recoveryRow = new() { Margin = new Thickness(0, 8, 0, 0) };
        AddButton(recoveryRow, recover, "recover", primary: false);
        footer.Children.Add(recoveryRow);
        AddText(footer, "recoveryHint", 12);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        return layout;
    }

    private string TitleKey => controller.Tool == MaintenanceTool.Updater ? "updater.title" : "uninstaller.title";

    /// <summary>Associates each input with a localized visible label and its UI Automation name.</summary>
    private void AddInput(TextBox input, string resource, Action? browse)
    {
        Label label = new() { Target = input, Padding = new Thickness(0), Margin = new Thickness(0, 8, 0, 6) };
        Register(label, resource);
        scrollContent.Children.Add(label);
        Grid row = new();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        input.Style = FindResource("StudyDesk.TextBox") as Style;
        input.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        Register(input, resource);
        row.Children.Add(input);
        if (browse is not null)
        {
            Button button = new() { Margin = new Thickness(8, 0, 0, 0) };
            button.Style = FindResource("StudyDesk.SecondaryButton") as Style;
            Register(button, "browse");
            AutomationProperties.SetHelpText(button, Strings[resource]);
            button.Tag = resource;
            button.Click += (_, _) => browse();
            browseButtons.Add(button);
            Grid.SetColumn(button, 1);
            row.Children.Add(button);
        }
        scrollContent.Children.Add(row);
    }

    /// <summary>Uses native accessible combo boxes and avoids a fixed-width header that clips translated text.</summary>
    private void AddChoice(Panel parent, ComboBox choice, string resource)
    {
        StackPanel group = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 20, 4) };
        Label label = new() { Target = choice, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 0, 8, 0) };
        Register(label, resource);
        group.Children.Add(label);
        choice.Style = FindResource("StudyDesk.ComboBox") as Style;
        choice.MinWidth = 124;
        Register(choice, resource);
        group.Children.Add(choice);
        parent.Children.Add(group);
    }

    private TextBlock AddText(Panel parent, string resource, double fontSize = 14)
    {
        TextBlock text = new() { TextWrapping = TextWrapping.Wrap, FontSize = fontSize, Margin = new Thickness(0, 4, 0, 0) };
        Register(text, resource);
        parent.Children.Add(text);
        return text;
    }

    private void AddButton(Panel parent, Button button, string resource, bool primary)
    {
        button.Style = FindResource(primary ? "StudyDesk.PrimaryButton" : "StudyDesk.SecondaryButton") as Style;
        button.Margin = new Thickness(0, 0, 8, 6);
        button.Content = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        button.MaxWidth = 310;
        Register(button, resource);
        parent.Children.Add(button);
    }

    private void ConfigureReviewBox(TextBox box, string resource, double height)
    {
        box.Style = FindResource("StudyDesk.TextBox") as Style;
        box.IsReadOnly = true;
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        box.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        box.Height = height;
        box.FontFamily = new FontFamily("Consolas");
        Register(box, resource);
    }

    private void Register(DependencyObject element, string resource) => localized.Add((element, resource));

    /// <summary>Relocalizes labels and current result without resetting user input, focus or approval.</summary>
    private void RefreshLanguage()
    {
        Title = Strings[TitleKey];
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(Strings.Culture.IetfLanguageTag);
        foreach ((DependencyObject element, string resource) in localized)
        {
            string text = Strings[resource];
            AutomationProperties.SetName(element, text);
            switch (element)
            {
                case TextBlock block: block.Text = text; break;
                case Label label: label.Content = text; break;
                case Button { Content: TextBlock content }: content.Text = text; break;
                case Button button: button.Content = text; break;
            }
        }
        foreach (Button button in browseButtons)
        {
            string field = Strings[(string)button.Tag];
            AutomationProperties.SetName(button, Strings["browse"] + " " + field);
            AutomationProperties.SetHelpText(button, field);
        }
        string acknowledge = Strings[controller.Tool == MaintenanceTool.Updater ? "ack.update" : "ack.uninstall"];
        ((TextBlock)acknowledgement.Content).Text = acknowledge;
        AutomationProperties.SetName(acknowledgement, acknowledge);
        Refresh();
    }

    private void LanguageChanged(object sender, SelectionChangedEventArgs args)
    {
        if (language.SelectedItem is not ComboBoxItem { Tag: string selected }) { return; }
        Strings.SetLanguage(selected);
        bool persisted = MaintenanceLanguagePreference.TrySave(selected);
        RefreshLanguage();
        preferenceWarning.Text = persisted ? string.Empty : Strings["preference.saveFailed"];
        preferenceWarning.Visibility = persisted ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ZoomChanged(object sender, SelectionChangedEventArgs args)
    {
        if (zoom.SelectedItem is ComboBoxItem { Tag: int percentage })
        {
            double factor = percentage / 100.0;
            scrollContent.LayoutTransform = new ScaleTransform(factor, factor);
        }
    }

    private void InputsChanged(object sender, TextChangedEventArgs args)
    {
        if (!refreshing) { controller.ChangeInput(new MaintenanceInput(root.Text, bundle.Text, key.Text, fingerprint.Text)); }
    }

    private void AcknowledgementChanged(object sender, RoutedEventArgs args)
    {
        if (!refreshing) { controller.AcknowledgeReview(acknowledgement.IsChecked == true); }
    }

    private void ControllerChanged(object? sender, EventArgs args) => Refresh();

    /// <summary>Renders only Core results and stage text; no timer, percentage estimate or automatic retry is used.</summary>
    private void Refresh()
    {
        refreshing = true;
        try
        {
            foreach (TextBox field in new[] { root, bundle, key, fingerprint }) { field.IsReadOnly = controller.IsBusy; }
            foreach (Button button in browseButtons) { button.IsEnabled = !controller.IsBusy; }
            language.IsEnabled = !controller.IsBusy;
            verify.IsEnabled = !controller.IsBusy;
            recover.IsEnabled = !controller.IsBusy;
            apply.IsEnabled = controller.CanApply;
            cancel.IsEnabled = controller.CanCancel;
            acknowledgement.IsEnabled = !controller.IsBusy && controller.Preview is not null;
            acknowledgement.IsChecked = controller.ReviewAcknowledged;
            preview.Visibility = controller.Preview is null ? Visibility.Collapsed : Visibility.Visible;
            noPreview.Visibility = controller.Preview is null ? Visibility.Visible : Visibility.Collapsed;
            preview.Text = controller.Preview is MaintenancePreview plan ? MaintenancePreviewText.Format(plan, Strings) : string.Empty;
            Visibility resultVisibility = controller.RemainingFiles.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            resultHeading.Visibility = resultVisibility;
            remaining.Visibility = resultVisibility;
            remaining.Text = string.Join(Environment.NewLine, controller.RemainingFiles);
            recoveryWarning.Visibility = controller.RecoveryRequired ? Visibility.Visible : Visibility.Collapsed;
            string nextStatus = controller.Status;
            if (status.Text != nextStatus)
            {
                status.Text = nextStatus;
                AutomationPeer? peer = UIElementAutomationPeer.FromElement(status) ?? UIElementAutomationPeer.CreatePeerForElement(status);
                peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        }
        finally { refreshing = false; }
    }

    private void BrowseRoot()
    {
        OpenFolderDialog dialog = new() { Title = Strings["root"], Multiselect = false };
        if (dialog.ShowDialog(this) == true) { root.Text = dialog.FolderName; }
    }

    private void BrowseFile(TextBox target, string filter)
    {
        OpenFileDialog dialog = new() { Title = Strings[target == bundle ? "bundle" : "key"], Filter = Strings[filter], CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(this) == true) { target.Text = dialog.FileName; }
    }

    /// <summary>Requires a human response to a separate dialog containing the exact frozen plan.</summary>
    private bool Confirm(MaintenancePreview plan) => new MaintenanceConfirmationWindow(this, plan, Strings).ShowDialog() == true;

    /// <summary>Prevents teardown during a write; cancellation waits for Core to report its actual commit state.</summary>
    private void WindowClosing(object? sender, CancelEventArgs args)
    {
        if (!controller.IsBusy) { return; }
        args.Cancel = true;
        controller.RequestCancellation();
    }
}

/// <summary>Loads the shared native visual language as a read-only linked resource.</summary>
internal static class MaintenanceWindowStyle
{
    internal static void Initialize(Window window)
    {
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/StudyDesk.Maintenance.Ui;component/Themes/StudyDeskTheme.xaml", UriKind.Relative),
        });
        window.Style = window.FindResource("StudyDesk.WindowStyle") as Style;
        window.Icon = BitmapFrame.Create(new Uri("pack://application:,,,/StudyDesk.Maintenance.Ui;component/Assets/StudyDesk.ico", UriKind.Absolute));
    }
}
