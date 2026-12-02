using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Study;

namespace StudyDesk.Desktop;

/// <summary>Owns native study drafts and commits them through the same gate as the note body.</summary>
public partial class MainWindow
{
    private PageStudyDataDto? studyData;
    private string studyBaseJson = "{}";
    private long studyRevision;
    private long savedStudyRevision;
    private bool loadingStudy;
    private bool studyConflict;

    /// <summary>Loads editable metadata separately from the body and retains unsupported JSON without rewriting it.</summary>
    private void LoadStudyData(PageDto? page)
    {
        studyData = null;
        studyConflict = false;
        studyBaseJson = page?.StudyDataJson ?? "{}";
        studyRevision = 0;
        savedStudyRevision = 0;
        if (page is not null)
        {
            try
            {
                studyData = StudyDataCodec.Deserialize(page.StudyDataJson);
            }
            catch (JsonException)
            {
                // The body stays readable/editable and the original opaque metadata stays in storage.
            }
        }
        RefreshStudyControls(loadDate: true);
    }

    /// <summary>Refreshes only native metadata controls, including local language changes.</summary>
    private void RefreshStudyControls(bool loadDate = false)
    {
        loadingStudy = true;
        try
        {
            StudyProgressDto progress = studyData?.Progress ?? new();
            ProgressStatusPicker.SelectedItem = ProgressStatusPicker.Items.OfType<ComboBoxItem>()
                .First(item => Equals(item.Tag, progress.Status));
            ProgressSlider.Value = progress.Percent;
            ProgressPercentText.Text = progress.Percent.ToString(LocalizationService.Instance.Culture) + "%";
            NextReviewPicker.RefreshCulture();
            if (loadDate)
            {
                NextReviewPicker.LoadDate(progress.NextReviewDate);
            }

            LastReviewedText.Text = progress.LastReviewedAt is DateTimeOffset reviewed
                ? reviewed.LocalDateTime.ToString("g", LocalizationService.Instance.Culture) : LocalizationService.Instance["study.neverReviewed"];
            Guid? selected = (SourcesList.SelectedItem as SourceListItem)?.Source.Id;
            SourceListItem[] items = studyData?.Sources.Select(source => new SourceListItem(source, source.Title, BibliographyFormatter.Format(source))).ToArray() ?? [];
            SourcesList.ItemsSource = items;
            SourcesList.SelectedItem = items.FirstOrDefault(item => item.Source.Id == selected) ?? items.FirstOrDefault();
            UpdateStudyStatus();
            UpdateStudyActions();
        }
        finally
        {
            loadingStudy = false;
        }
    }

    /// <summary>Enables owner-local metadata work independently of the editor's explicit text-edit mode.</summary>
    private void UpdateStudyActions()
    {
        bool hasPage = current is not null;
        bool canChange = hasPage && studyData is not null && ItemCreationModel.CanEditDocument(current!) && !busy && !navigating && !closePending;
        ProgressTab.IsEnabled = hasPage;
        SourcesTab.IsEnabled = hasPage;
        ProgressForm.IsEnabled = canChange;
        AddSourceButton.IsEnabled = canChange && studyData!.Sources.Count < StudyDataCodec.MaximumSources;
        bool selected = SourcesList.SelectedItem is SourceListItem;
        SourcePreviewCard.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        EditSourceButton.IsEnabled = canChange && selected;
        RemoveSourceButton.IsEnabled = canChange && selected;
        CopySourceButton.IsEnabled = selected;
        CopyBibliographyButton.IsEnabled = studyData?.Sources.Count > 0;
        OpenSourceButton.IsEnabled = SourcesList.SelectedItem is SourceListItem item && BibliographyFormatter.GetExternalUri(item.Source) is not null;
        SourcePreview.Text = SourcesList.SelectedItem is SourceListItem preview
            ? preview.Citation + (string.IsNullOrWhiteSpace(preview.Source.Notes) ? string.Empty : Environment.NewLine + Environment.NewLine + preview.Source.Notes)
            : LocalizationService.Instance["sources.select"];
    }

    /// <summary>Reports metadata durability without making any claim about clinical verification.</summary>
    private void UpdateStudyStatus()
    {
        string key = current is not null && studyData is null ? "study.unsupported"
            : studyConflict ? "study.concurrent"
            : !NextReviewPicker.TryGetDate(out _) ? "study.invalidDate"
            : studyRevision == savedStudyRevision ? "study.saved" : "study.unsaved";
        StudyStatusText.Text = LocalizationService.Instance[key];
        SourcesStatusText.Text = LocalizationService.Instance[key];
    }

    /// <summary>Normalizes status/percentage transitions and keeps a pending valid native draft.</summary>
    private void StudyProgressChanged(object sender, RoutedEventArgs e)
    {
        if (loadingStudy || current is null || studyData is null || current.IsTrashed || busy || closePending)
        {
            return;
        }
        bool validDate = NextReviewPicker.TryGetDate(out DateOnly? nextReview);
        if (!validDate)
        {
            nextReview = studyData.Progress.NextReviewDate;
        }
        string status = (ProgressStatusPicker.SelectedItem as ComboBoxItem)?.Tag as string ?? studyData.Progress.Status;
        int percent = checked((int)Math.Round(ProgressSlider.Value));
        if (sender == ProgressStatusPicker)
        {
            if (status == "completed")
            {
                percent = 100;
            }
            else if (status == "not_started")
            {
                percent = 0;
            }
        }
        else if ((status == "not_started" && percent > 0) || (status == "completed" && percent < 100))
        {
            status = "in_progress";
        }
        StudyProgressDto progress = studyData.Progress with
        {
            Status = status,
            Percent = percent,
            NextReviewDate = nextReview,
        };
        if (progress == studyData.Progress)
        {
            UpdateStudyStatus();
            if (!validDate)
            {
                SaveStatus.Text = LocalizationService.Instance["study.invalidDate"];
            }

            return;
        }

        studyData = studyData with { Progress = progress };
        studyRevision++;
        SaveStatus.Text = LocalizationService.Instance["status.unsaved"];
        RefreshStudyControls();
        autosave.Start();
    }

    /// <summary>Clears only the selected review date through the normal metadata-change event.</summary>
    private void ClearReviewDateClicked(object sender, RoutedEventArgs e) => NextReviewPicker.SelectedDate = null;

    /// <summary>Records the owner's explicit review action durably without inventing a next-review schedule.</summary>
    private async void MarkReviewedClicked(object sender, RoutedEventArgs e)
    {
        if (studyData is null || current is null || current.IsTrashed || busy)
        {
            return;
        }

        studyData = studyData with { Progress = studyData.Progress with { LastReviewedAt = DateTimeOffset.UtcNow } };
        studyRevision++;
        SaveStatus.Text = LocalizationService.Instance["status.unsaved"];
        RefreshStudyControls();
        await RunSafelyAsync(() => SaveCurrentAsync(true));
    }

    /// <summary>Commits the latest native study draft while the caller owns the shared save gate.</summary>
    private async Task SaveStudyDataCoreAsync(bool requireValidDate)
    {
        if (current is not null && studyData is not null && !NextReviewPicker.TryGetDate(out _))
        {
            UpdateStudyStatus();
            if (requireValidDate)
            {
                Sections.SelectedItem = ProgressTab;
                NextReviewPicker.FocusText();
                throw new StudyDateValidationException();
            }
            return;
        }
        if (current is null || studyData is null || studyRevision == savedStudyRevision)
        {
            return;
        }

        PageDto expected = current;
        PageDto latest = await store.GetPageAsync(expected.Id) ?? throw new InvalidOperationException("The note is no longer available for its study update.");
        if (!string.Equals(latest.StudyDataJson, studyBaseJson, StringComparison.Ordinal))
        {
            studyConflict = true;
            UpdateStudyStatus();
            throw new InvalidOperationException("Study metadata changed outside this draft; its current input has not been saved.");
        }
        // Capture after the await: UI changes made while reading the latest row must not be acknowledged as older data.
        PageStudyDataDto value = studyData;
        long savingRevision = studyRevision;
        PageDto updated;
        try
        {
            updated = await store.SavePageStudyDataAsync(expected.Id, value, studyBaseJson);
        }
        catch (InvalidOperationException)
        {
            PageDto? conflicting = await store.GetPageAsync(expected.Id);
            if (conflicting is not null && !string.Equals(conflicting.StudyDataJson, studyBaseJson, StringComparison.Ordinal))
            {
                studyConflict = true;
                UpdateStudyStatus();
            }
            throw;
        }
        if (current?.Id == expected.Id)
        {
            current = updated;
            UpdateLibraryPageCache(updated);
            studyBaseJson = updated.StudyDataJson;
            savedStudyRevision = savingRevision;
            UpdateStudyStatus();
            SaveStatus.Text = LocalizationService.Instance[revision == savedRevision && studyRevision == savedStudyRevision ? "status.saved" : "status.unsaved"];
            UpdateDetails();
            UpdateTextConflictState();
        }
    }

    /// <summary>Creates a source only after a full-context native form has validated the proposed metadata.</summary>
    private async void AddSourceClicked(object sender, RoutedEventArgs e) => await EditSourceAsync(null);

    /// <summary>Edits the selected reference without changing its stable identifier.</summary>
    private async void EditSourceClicked(object sender, RoutedEventArgs e)
    {
        if (SourcesList.SelectedItem is SourceListItem selected)
        {
            await EditSourceAsync(selected.Source);
        }
    }

    /// <summary>Flushes prior work, then applies the approved source to the current metadata draft.</summary>
    private async Task EditSourceAsync(PageSourceDto? existing)
    {
        if (studyData is null || current is null || current.IsTrashed || busy)
        {
            return;
        }

        Guid expectedPage = current.Id;
        string expectedSession = sessionId;
        await RunSafelyAsync(async () =>
        {
            using IDisposable personalPause = await personalSynchronization.PauseAsync();
            if (busy || closePending || disposed || !IsCurrentEditorSelection(expectedPage, expectedSession)) { return; }
            await SaveCurrentAsync(true);
            SourceDialog dialog = new(this, studyData, existing);
            if (dialog.ShowDialog() != true || dialog.Value is not PageSourceDto value)
            {
                return;
            }

            await ApplyApprovedSourceAsync(value);
        });
    }

    /// <summary>Removes only the explicitly selected reference after native confirmation.</summary>
    private async void RemoveSourceClicked(object sender, RoutedEventArgs e)
    {
        if (studyData is null || current is null || current.IsTrashed || busy || SourcesList.SelectedItem is not SourceListItem selected)
        {
            return;
        }

        Guid expectedPage = current.Id;
        string expectedSession = sessionId;
        using IDisposable personalPause = await personalSynchronization.PauseAsync();
        if (busy || closePending || disposed || !IsCurrentEditorSelection(expectedPage, expectedSession)
            || SourcesList.SelectedItem is not SourceListItem now || now.Source.Id != selected.Source.Id) { return; }
        if (MessageBox.Show(this, LocalizationService.Instance["sources.removeConfirm"], LocalizationService.Instance["app.title"], MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        await RunSafelyAsync(() => RemoveApprovedSourceAsync(selected.Source.Id));
    }

    /// <summary>Applies a validated source against the latest native draft, then commits through the shared save gate.</summary>
    private async Task ApplyApprovedSourceAsync(PageSourceDto value)
    {
        if (studyData is null || current is null || current.IsTrashed)
        {
            return;
        }

        IReadOnlyList<PageSourceDto> sources = studyData.Sources.Any(source => source.Id == value.Id)
            ? studyData.Sources.Select(source => source.Id == value.Id ? value : source).ToArray()
            : [.. studyData.Sources, value];
        PageStudyDataDto proposed = studyData with { Sources = sources };
        _ = StudyDataCodec.Serialize(proposed);
        studyData = proposed;
        studyRevision++;
        SaveStatus.Text = LocalizationService.Instance["status.unsaved"];
        RefreshStudyControls();
        SourcesList.SelectedItem = SourcesList.Items.OfType<SourceListItem>().First(item => item.Source.Id == value.Id);
        await SaveCurrentAsync(false);
    }

    /// <summary>Removes an already confirmed source while preserving all other current metadata fields.</summary>
    private async Task RemoveApprovedSourceAsync(Guid id)
    {
        if (studyData is null || current is null || current.IsTrashed)
        {
            return;
        }

        studyData = studyData with { Sources = studyData.Sources.Where(source => source.Id != id).ToArray() };
        studyRevision++;
        SaveStatus.Text = LocalizationService.Instance["status.unsaved"];
        RefreshStudyControls();
        await SaveCurrentAsync(true);
    }

    /// <summary>Updates only the source preview and explicitly available actions.</summary>
    private void SourceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized)
        {
            UpdateStudyActions();
        }
    }

    /// <summary>Copies a selected reference as plain text, excluding private source notes.</summary>
    private void CopySourceClicked(object sender, RoutedEventArgs e)
    {
        if (SourcesList.SelectedItem is SourceListItem selected)
        {
            CopyReferenceText(selected.Citation);
        }
    }

    /// <summary>Copies the ordered plain-text bibliography without automatically contacting any source.</summary>
    private void CopyBibliographyClicked(object sender, RoutedEventArgs e)
    {
        if (studyData?.Sources.Count > 0)
        {
            CopyReferenceText(string.Join(Environment.NewLine + Environment.NewLine, studyData.Sources.Select(BibliographyFormatter.Format)));
        }
    }

    /// <summary>Handles a temporarily locked Windows clipboard without losing saved reference information.</summary>
    private void CopyReferenceText(string value)
    {
        try
        {
            Clipboard.SetText(value);
            SourcesStatusText.Text = LocalizationService.Instance["sources.copied"];
        }
        catch (ExternalException)
        {
            SourcesStatusText.Text = LocalizationService.Instance["sources.copyFailed"];
        }
    }

    /// <summary>Opens only an explicitly requested, validated HTTP(S) address in the operating system browser.</summary>
    private void OpenSourceClicked(object sender, RoutedEventArgs e)
    {
        if (SourcesList.SelectedItem is not SourceListItem selected || BibliographyFormatter.GetExternalUri(selected.Source) is not Uri uri)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SourcesStatusText.Text = LocalizationService.Instance["sources.openFailed"];
        }
    }

    /// <summary>Blocks navigation or close while preserving an invalid raw review-date draft.</summary>
    private sealed class StudyDateValidationException : InvalidOperationException
    {
        /// <summary>Creates a typed validation failure without including any personal field value.</summary>
        internal StudyDateValidationException() : base("The review date is invalid; its raw draft is preserved.") { }
    }

    /// <summary>Supplies safe, explicit native item names rather than exposing DTO serialization to accessibility tools.</summary>
    private sealed record SourceListItem(PageSourceDto Source, string Label, string Citation);
}
