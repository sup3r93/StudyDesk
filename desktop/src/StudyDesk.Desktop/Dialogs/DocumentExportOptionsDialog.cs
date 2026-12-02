using System.Windows;
using System.Windows.Controls;
using StudyDesk.Desktop.Core.Export;
using StudyDesk.Desktop.Export;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Captures explicit source/reference-note inclusion and private progress opt-in before rendering an exchange document.</summary>
internal sealed class DocumentExportOptionsDialog : DialogWindow
{
    private readonly CheckBox sources = new() { IsChecked = true, Margin = new Thickness(0, 0, 0, 16) };
    private readonly CheckBox progress = new() { IsChecked = false, Margin = new Thickness(0, 0, 0, 8) };
    private readonly string language;
    internal DocumentExportOptions? Value { get; private set; }

    internal DocumentExportOptionsDialog(Window owner, NativeDocumentExportFormat format)
        : base(owner, LocalizationService.Instance[DocumentExportPolicy.TitleKey(format)], 660)
    {
        language = LocalizationService.Instance.CurrentLanguage;
        StackPanel form = new();
        form.Children.Add(new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        form.Children.Add(Text("documentExport.description", 0, 18));
        Caption(sources, "documentExport.includeSources");
        Caption(progress, "documentExport.includeProgress");
        form.Children.Add(sources);
        form.Children.Add(progress);
        form.Children.Add(Text("documentExport.privateHint", 0, 18));
        form.Children.Add(new TextBlock
        {
            Text = LocalizationService.Instance.Format("documentExport.language", LocalizationService.Instance[language == "it" ? "language.italian" : "language.english"]),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });
        form.Children.Add(Text("documentExport.newFilesOnly", 0, 4));
        SetBody(DocumentExportDialogLayout.Body(form, "documentExport.review", () =>
        {
            Value = DocumentExportPolicy.Options(language, sources.IsChecked == true, progress.IsChecked == true);
            DialogResult = true;
        }, () => DialogResult = false));
    }

    private static void Caption(CheckBox control, string key)
    {
        string caption = LocalizationService.Instance[key];
        control.Content = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap };
        System.Windows.Automation.AutomationProperties.SetName(control, caption);
    }
    internal static TextBlock Text(string key, double top = 0, double bottom = 10) => new()
    { Text = LocalizationService.Instance[key], FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, bottom) };
}

/// <summary>Uses the existing modal shell and bounded scrolling for both option and warning review forms.</summary>
internal static class DocumentExportDialogLayout
{
    internal static Grid Body(FrameworkElement form, string continueKey, Action approve, Action cancel)
    {
        WrapPanel actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        Button cancelButton = new() { Content = LocalizationService.Instance["common.cancel"], IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        cancelButton.Click += (_, _) => cancel();
        Button next = new() { Content = LocalizationService.Instance[continueKey], IsDefault = true };
        next.SetResourceReference(FrameworkElement.StyleProperty, "StudyDesk.PrimaryButton");
        next.Click += (_, _) => approve();
        actions.Children.Add(cancelButton);
        actions.Children.Add(next);
        return new DialogContentLayout(form, actions, 520);
    }
}
