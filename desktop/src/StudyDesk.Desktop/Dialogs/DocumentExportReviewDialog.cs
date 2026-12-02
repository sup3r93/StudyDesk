using System.Windows;
using System.Windows.Controls;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Requires explicit approval of localized fidelity/privacy warnings before any destination file is opened.</summary>
internal sealed class DocumentExportReviewDialog : DialogWindow
{
    internal DocumentExportReviewDialog(Window owner, IReadOnlyList<string> warningKeys)
        : base(owner, LocalizationService.Instance["documentExport.reviewHeading"], 700)
    {
        StackPanel form = new();
        form.Children.Add(new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        foreach (string key in warningKeys)
        {
            TextBlock warning = DocumentExportOptionsDialog.Text(key, 0, 12);
            warning.Text = "• " + warning.Text;
            form.Children.Add(warning);
        }
        form.Children.Add(DocumentExportOptionsDialog.Text("documentExport.newFilesOnly", 8, 0));
        SetBody(DocumentExportDialogLayout.Body(form, "documentExport.chooseFile", () => DialogResult = true, () => DialogResult = false));
    }
}
