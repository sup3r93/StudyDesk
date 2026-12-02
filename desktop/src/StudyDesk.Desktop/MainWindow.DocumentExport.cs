using System.IO;
using System.Windows;
using Microsoft.Win32;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Export;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Export;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop;

/// <summary>Exports the latest durable note through the reviewed core renderer and a strictly new-file native save flow.</summary>
public partial class MainWindow
{
    private async void MarkdownExportClicked(object sender, RoutedEventArgs e) => await ExportReadableDocumentAsync(NativeDocumentExportFormat.Markdown);
    private async void HtmlExportClicked(object sender, RoutedEventArgs e) => await ExportReadableDocumentAsync(NativeDocumentExportFormat.StandaloneHtml);

    private async void DocxExportClicked(object sender, RoutedEventArgs e) => await ExportReadableDocumentAsync(NativeDocumentExportFormat.Docx);

    /// <summary>Requires the same retained native page/session and blocks folders, future kinds and lifecycle changes.</summary>
    private bool CanExportReadableDocument(Guid pageId, string expectedSession, bool ownsBusy = false) => initialized && !disposed && !closePending
        && !navigating && (!busy || ownsBusy) && workspaceScreen == WorkspaceScreen.Document
        && current is not null && current.Id == pageId && PageItemKinds.IsKnown(current.ItemKind) && current.ItemKind != PageItemKinds.Folder
        && string.Equals(sessionId, expectedSession, StringComparison.Ordinal);

    /// <summary>Saves before reading; warning cancellation and destination errors can never publish export success.</summary>
    private async Task ExportReadableDocumentAsync(NativeDocumentExportFormat format)
    {
        if (current is null || !CanExportReadableDocument(current.Id, sessionId)) { return; }
        Guid pageId = current.Id;
        string expectedSession = sessionId;
        await RunExclusiveAsync(async () =>
        {
            await SaveCurrentAsync(true);
            if (!CanExportReadableDocument(pageId, expectedSession, ownsBusy: true)) { return; }
            PageDto latest = await store.GetPageAsync(pageId) ?? throw new InvalidOperationException("The saved note is no longer available.");
            if (!PageItemKinds.IsKnown(latest.ItemKind) || latest.ItemKind == PageItemKinds.Folder
                || !workspaceSpaces.Any(space => space.Id == latest.SpaceId && !space.IsTrashed))
            { throw new InvalidDataException("The saved note cannot be exported by this client."); }
            if (!CanExportReadableDocument(pageId, expectedSession, ownsBusy: true)) { return; }
            DocumentExportOptionsDialog optionsDialog = new(this, format);
            if (optionsDialog.ShowDialog() != true || optionsDialog.Value is not DocumentExportOptions options) { return; }
            if (!CanExportReadableDocument(pageId, expectedSession, ownsBusy: true)) { return; }
            SaveStatus.Text = LocalizationService.Instance["documentExport.preparing"];
            PreparedDocumentExport rendered;
            byte[] bytes;
            IReadOnlyList<string> warnings;
            try
            {
                var output = await Task.Run(() =>
                {
                    PreparedDocumentExport result = DocumentExportPolicy.Prepare(latest, format, options);
                    byte[] content = result.GetBytes();
                    return (result, bytes: content);
                });
                rendered = output.result;
                bytes = output.bytes;
                warnings = DocumentExportPolicy.WarningKeys(rendered.WarningCodes, options.IncludeProgress);
            }
            catch (Exception error) when (IsExpectedError(error))
            {
                SaveStatus.Text = LocalizationService.Instance["documentExport.failed"];
                MessageBox.Show(this, LocalizationService.Instance[DocumentExportPolicy.RenderErrorKey(error)],
                    LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!CanExportReadableDocument(pageId, expectedSession, ownsBusy: true)) { return; }
            string? chosenPath = null;
            try
            {
                bool written = await DocumentExportSaveSequence.WriteApprovedAsync(
                    () => CanExportReadableDocument(pageId, expectedSession, ownsBusy: true),
                    () => new DocumentExportReviewDialog(this, warnings).ShowDialog() == true,
                    () =>
                    {
                        SaveFileDialog destination = new()
                        {
                            Title = LocalizationService.Instance["documentExport.chooseFile"],
                            Filter = LocalizationService.Instance[DocumentExportPolicy.FilterKey(format)],
                            DefaultExt = rendered.Extension,
                            FileName = DocumentExportPolicy.DefaultFileName(latest.Title, format, DateTimeOffset.UtcNow, LocalizationService.Instance["documentExport.defaultName"]),
                            AddExtension = true,
                            CheckPathExists = true,
                            ValidateNames = true,
                            OverwritePrompt = false,
                        };
                        if (destination.ShowDialog(this) != true) { return null; }
                        chosenPath = destination.FileName;
                        return chosenPath;
                    },
                    path => Task.Run(() => DocumentExportFileWriter.WriteNewAsync(path, rendered.Extension, bytes)));
                if (!written) { SaveStatus.Text = LocalizationService.Instance["documentExport.canceled"]; }
                else if (CanExportReadableDocument(pageId, expectedSession, ownsBusy: true))
                { SaveStatus.Text = LocalizationService.Instance["documentExport.saved"]; }
            }
            catch (DocumentExportWriteException error)
            {
                SaveStatus.Text = LocalizationService.Instance["documentExport.failed"];
                string message = error.FileCreated ? LocalizationService.Instance.Format("documentExport.partialPreserved", chosenPath!)
                    : LocalizationService.Instance[File.Exists(chosenPath!) ? "documentExport.destinationExists" : "documentExport.writeFailed"];
                MessageBox.Show(this, message, LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            catch (ArgumentException)
            {
                SaveStatus.Text = LocalizationService.Instance["documentExport.failed"];
                MessageBox.Show(this, LocalizationService.Instance["documentExport.invalidDestination"], LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        });
    }
}
