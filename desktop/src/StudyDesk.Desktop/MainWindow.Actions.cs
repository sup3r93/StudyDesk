using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using CefSharp;
using Microsoft.Win32;
using StudyDesk.Desktop.Editor;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Study;

namespace StudyDesk.Desktop;

/// <summary>Contains explicit local file actions and the external issue-report link.</summary>
public partial class MainWindow
{
    /// <summary>Opens the repository's issue form in the system browser without transmitting note data.</summary>
    private void ReportIssueClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/sup3r93/StudyDesk/issues/new/choose") { UseShellExecute = true });
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, LocalizationService.Instance["dialog.issueFallback"], LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private readonly ImageInsertionGate imageInsertion = new();

    /// <summary>Embeds a bounded image using the same native handler as an authenticated editor request.</summary>
    private async void InsertImageClicked(object sender, RoutedEventArgs e)
    {
        if (current is null)
        {
            return;
        }

        Guid pageId = current.Id;
        string expectedSession = sessionId;
        await RunSafelyAsync(() => InsertImageAsync(pageId, expectedSession));
    }

    /// <summary>Checks context at every boundary; only the reserved operation may continue while it owns busy.</summary>
    private bool CanInsertImage(Guid pageId, string expectedSession, bool ownsReservation = false) => initialized && editing
        && (!busy || (ownsReservation && imageInsertion.IsReserved)) && !navigating
        && !closePending && !disposed && workspaceScreen == WorkspaceScreen.Document
        && current is { IsTrashed: false } && current.Id == pageId
        && string.Equals(sessionId, expectedSession, StringComparison.Ordinal);

    /// <summary>Reserves navigation and shutdown until a confirmed image insertion has been durably saved or failed.</summary>
    private Task InsertImageAsync(Guid pageId, string expectedSession) => imageInsertion.RunAsync(
        () => CanInsertImage(pageId, expectedSession),
        reserved =>
        {
            // Existing navigation, synchronization and close handlers all reject the native busy state.
            busy = reserved;
            UpdateActions();
        },
        async () =>
        {
            using IDisposable personalPause = await personalSynchronization.PauseAsync();
            if (!CanInsertImage(pageId, expectedSession, ownsReservation: true))
            {
                return;
            }

            OpenFileDialog dialog = new() { Filter = LocalizationService.Instance["file.imageFilter"], Multiselect = false, CheckFileExists = true };
            if (dialog.ShowDialog(this) != true || !CanInsertImage(pageId, expectedSession, ownsReservation: true))
            {
                return;
            }

            string source = await BoundedImageReader.ReadDataUrlAsync(dialog.FileName);
            if (!CanInsertImage(pageId, expectedSession, ownsReservation: true) || !DocumentPolicy.IsAllowedImage(source))
            {
                return;
            }

            string argument = JsonSerializer.Serialize(source);
            if (!CanInsertImage(pageId, expectedSession, ownsReservation: true))
            {
                return;
            }

            string expected = JsonSerializer.Serialize(new { pageId, sessionId = expectedSession });
            // Recheck the page inside Chromium immediately before touching its document.
            string script = "(() => { const expected = " + expected + "; const raw = window.studyDesk.snapshot(); "
                + "if (!raw) return false; const actual = JSON.parse(raw); "
                + "if (actual.pageId !== expected.pageId || actual.sessionId !== expected.sessionId) return false; "
                + "return window.studyDesk.insertImage(" + argument + "); })()";
            Task<JavascriptResponse> evaluation = EditorBrowser.EvaluateScriptAsync(script);
            JavascriptResponse response = await ImageEvaluationAwaiter.AwaitAsync(evaluation, TimeSpan.FromSeconds(5),
                () => SaveStatus.Text = LocalizationService.Instance["status.imageInsertionPending"]);
            if (!response.Success || response.Result is not true)
            {
                throw new InvalidOperationException("The image was not inserted by the current editor document.");
            }
            if (!CanInsertImage(pageId, expectedSession, ownsReservation: true))
            {
                return;
            }

            await SaveCurrentAsync(true);
            Sections.SelectedIndex = 0;
        });

    /// <summary>Exports the selected note as a portable structured document without connection credentials.</summary>
    private async void ExportClicked(object sender, RoutedEventArgs e)
    {
        if (current is null || busy)
        {
            return;
        }
        Guid expectedPage = current.Id;
        string expectedSession = sessionId;
        using IDisposable personalPause = await personalSynchronization.PauseAsync();
        if (busy || closePending || disposed || !IsCurrentEditorSelection(expectedPage, expectedSession)) { return; }
        SaveFileDialog dialog = new() { Filter = LocalizationService.Instance["file.jsonFilter"], DefaultExt = ".studydesk.json", FileName = "note.studydesk.json", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }
        await RunSafelyAsync(async () =>
        {
            await SaveCurrentAsync(true);
            byte[] content = JsonSerializer.SerializeToUtf8Bytes(new { format = "studydesk-note", formatVersion = 1, page = current }, JsonOptions);
            await File.WriteAllBytesAsync(dialog.FileName, content);
            SaveStatus.Text = LocalizationService.Instance["status.exportedJson"];
        });
    }

    /// <summary>Uses the local Chromium print engine to export the current note to PDF.</summary>
    private async void PdfClicked(object sender, RoutedEventArgs e)
    {
        if (current is null || busy)
        {
            return;
        }
        Guid expectedPage = current.Id;
        string expectedSession = sessionId;
        using IDisposable personalPause = await personalSynchronization.PauseAsync();
        if (busy || closePending || disposed || !IsCurrentEditorSelection(expectedPage, expectedSession)) { return; }
        SaveFileDialog dialog = new() { Filter = LocalizationService.Instance["file.pdfFilter"], DefaultExt = ".pdf", FileName = "note.pdf", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }
        await RunSafelyAsync(async () =>
        {
            await SaveCurrentAsync(true);
            bool success = await EditorBrowser.PrintToPdfAsync(dialog.FileName, new PdfPrintSettings { PreferCssPageSize = true, PrintBackground = true });
            if (!success)
            {
                throw new InvalidOperationException("The PDF could not be written.");
            }
            SaveStatus.Text = LocalizationService.Instance["status.exportedPdf"];
        });
    }

    /// <summary>Moves a note to reversible local trash or restores a previously trashed note.</summary>
    private async void TrashClicked(object sender, RoutedEventArgs e)
    {
        if (current is null || busy)
        {
            return;
        }
        Guid expectedPage = current.Id;
        string expectedSession = sessionId;
        using IDisposable personalPause = await personalSynchronization.PauseAsync();
        if (busy || closePending || disposed || !IsCurrentEditorSelection(expectedPage, expectedSession)) { return; }
        bool trashed = !current.IsTrashed;
        if (trashed && MessageBox.Show(this, LocalizationService.Instance["dialog.trashConfirm"], LocalizationService.Instance["app.title"], MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }
        await RunSafelyAsync(async () =>
        {
            await SaveCurrentAsync(true);
            Guid id = current.Id;
            await store.SetPageTrashAsync(id, trashed);
            var updated = await store.GetPageAsync(id) ?? throw new InvalidOperationException("The note could not be reloaded.");
            await OpenPageAsync(updated, false);
            await ReloadPagesAsync();
        });
    }
}
