using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using StudyDesk.Desktop.Backup;
using StudyDesk.Desktop.Localization;
using Engine = StudyDesk.Backup;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Offers independent offline backup operations while retaining cancellation ownership until the real worker has completed.</summary>
internal sealed class BackupOperationsDialog : DialogWindow
{
    private readonly string dataDirectory;
    private readonly Engine.BackupDraftCapture? drafts;
    private readonly BackupDialogState state;
    private readonly Button create;
    private readonly Button verify;
    private readonly Button extract;
    private readonly Button chooseParent;
    private readonly Button cancel;
    private readonly Button continueSavedOnly;
    private readonly TextBox parent = ReadOnlyPath();
    private readonly TextBox folderName = new() { Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock status = Caption("backup.ready");
    private readonly StackPanel report = new();
    private readonly StackPanel confirmation = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 12) };
    private readonly ProgressBar progress = new() { IsIndeterminate = true, Height = 5, Margin = new Thickness(0, 10, 0, 12), Visibility = Visibility.Collapsed };
    private CancellationTokenSource? cancellation;
    private static LocalizationService Text => LocalizationService.Instance;

    internal BackupOperationsDialog(Window owner, string dataDirectory, Engine.BackupDraftCapture? drafts, bool captureAvailable)
        : base(owner, LocalizationService.Instance["backup.title"], 840)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        if (!Path.IsPathFullyQualified(dataDirectory)) { throw new ArgumentException("The source data directory must be absolute.", nameof(dataDirectory)); }
        this.dataDirectory = Path.GetFullPath(dataDirectory);
        this.drafts = captureAvailable ? drafts : null;
        state = new BackupDialogState(captureAvailable);
        StackPanel form = new();
        form.Children.Add(new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        form.Children.Add(Caption("backup.description"));
        TextBlock plaintext = Caption("backup.plaintextWarning"); plaintext.FontWeight = FontWeights.SemiBold; form.Children.Add(plaintext);
        form.Children.Add(Caption("backup.integrityWarning"));
        form.Children.Add(Caption("backup.consistencyWarning"));
        TextBox source = ReadOnlyPath(); source.Text = this.dataDirectory;
        form.Children.Add(Field("backup.source", source));
        form.Children.Add(Caption(this.drafts is null ? "backup.coveragePersisted" : "backup.coverageCaptured"));
        form.Children.Add(Caption("backup.coverageScope"));
        create = ActionButton("backup.create", CreateClicked);
        verify = ActionButton("backup.verify", VerifyClicked);
        extract = ActionButton("backup.extract", ExtractClicked);
        WrapPanel commands = new() { Margin = new Thickness(0, 6, 0, 12) };
        commands.Children.Add(create); commands.Children.Add(verify); commands.Children.Add(extract); form.Children.Add(commands);
        confirmation.Children.Add(Caption("backup.confirmSavedOnly"));
        WrapPanel confirmationActions = new();
        continueSavedOnly = ActionButton("backup.continueSavedOnly", ContinueSavedOnlyClicked);
        confirmationActions.Children.Add(continueSavedOnly);
        confirmationActions.Children.Add(ActionButton("backup.cancelConfirmation", (_, _) => { state.DismissCreateApproval(); Refresh(); create.Focus(); }));
        confirmation.Children.Add(confirmationActions); form.Children.Add(confirmation);
        TextBlock destination = Caption("backup.extractDestination"); destination.FontWeight = FontWeights.SemiBold; form.Children.Add(destination);
        form.Children.Add(Field("backup.parent", parent));
        chooseParent = ActionButton("backup.chooseParent", (_, _) => ChooseParent()); form.Children.Add(chooseParent);
        folderName.Text = Text["backup.defaultFolderName"] + "-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        form.Children.Add(Field("backup.newFolderName", folderName));
        form.Children.Add(Caption("backup.newFolderHint"));
        form.Children.Add(progress);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        form.Children.Add(status); form.Children.Add(report);
        cancel = ActionButton("backup.close", (_, _) => { if (state.IsBusy) { RequestCancellation(); } else { Close(); } });
        WrapPanel footer = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        footer.Children.Add(cancel); SetBody(new DialogContentLayout(form, footer, 440));
        Closing += PreventRunningClose;
        Loaded += (_, _) => create.Focus();
        Refresh();
    }

    private async void CreateClicked(object sender, RoutedEventArgs e)
    {
        if (state.IsBusy || state.AwaitingSavedOnlyConfirmation) { return; }
        if (!state.PrepareCreate()) { Refresh(); continueSavedOnly.Focus(); confirmation.BringIntoView(); return; }
        await ChooseAndCreateAsync();
    }
    private async void ContinueSavedOnlyClicked(object sender, RoutedEventArgs e)
    {
        if (state.IsBusy || !state.AwaitingSavedOnlyConfirmation) { return; }
        state.ApproveSavedOnly(); Refresh(); await ChooseAndCreateAsync();
    }
    private async Task ChooseAndCreateAsync()
    {
        SaveFileDialog dialog = new()
        {
            Title = Text["backup.chooseNewArchive"],
            Filter = Text["backup.zipFilter"],
            DefaultExt = ".zip",
            AddExtension = true,
            FileName = Text["backup.defaultArchiveName"] + "-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip",
            CheckPathExists = true,
            ValidateNames = true,
            OverwritePrompt = false,
        };
        if (dialog.ShowDialog(this) != true) { state.DismissCreateApproval(); Refresh(); return; }
        string output;
        try { output = BackupDialogState.NewArchivePath(dialog.FileName); }
        catch (ArgumentException) { state.DismissCreateApproval(); ShowPreparationError("backup.invalidArchiveOutput"); return; }
        await RunAsync(BackupDialogOperation.Create, null, output, async token =>
        {
            Engine.BackupResult result = await BackupOperationService.CreateAsync(dataDirectory, output, drafts, token);
            state.CompleteCreate(result);
        });
    }
    private async void VerifyClicked(object sender, RoutedEventArgs e)
    {
        if (state.IsBusy || state.AwaitingSavedOnlyConfirmation) { return; }
        string? archive = ChooseArchive(); if (archive is null) { return; }
        await RunAsync(BackupDialogOperation.Verify, archive, null, async token =>
        {
            Engine.VerifiedBackupArchive result = await BackupOperationService.VerifyAsync(archive, token);
            state.CompleteVerification(result.BackupId, result.Completeness, result.Files, result.DatabaseCaptures);
        });
    }
    private async void ExtractClicked(object sender, RoutedEventArgs e)
    {
        if (state.IsBusy || state.AwaitingSavedOnlyConfirmation) { return; }
        if (parent.Text.Length == 0 && !ChooseParent()) { return; }
        string output;
        try { output = BackupDialogState.NewExtractionDirectory(parent.Text, folderName.Text); }
        catch (ArgumentException) { ShowPreparationError("backup.invalidNewFolder"); folderName.Focus(); return; }
        string? archive = ChooseArchive(); if (archive is null) { return; }
        await RunAsync(BackupDialogOperation.Extract, archive, output, async token =>
        {
            Engine.RecoveryExtractionResult result = await BackupOperationService.ExtractAsync(archive, output, token);
            state.CompleteExtraction(result);
        });
    }
    private string? ChooseArchive()
    {
        OpenFileDialog dialog = new() { Title = Text["backup.chooseArchive"], Filter = Text["backup.zipFilter"], CheckFileExists = true, Multiselect = false };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
    private bool ChooseParent()
    {
        if (state.IsBusy || state.AwaitingSavedOnlyConfirmation) { return false; }
        OpenFolderDialog dialog = new() { Title = Text["backup.chooseParent"], Multiselect = false };
        if (dialog.ShowDialog(this) != true) { return false; }
        parent.Text = dialog.FolderName; return true;
    }

    // CTS lifetime belongs to this await. Closing/Cancel can request cancellation, never dispose the source or close a running worker.
    private async Task RunAsync(BackupDialogOperation operation, string? input, string? output, Func<CancellationToken, Task> work)
    {
        state.Begin(operation, input, output);
        CancellationTokenSource ownedCancellation = new(); cancellation = ownedCancellation;
        Refresh();
        try { await work(ownedCancellation.Token); }
        catch (Exception error) when (BackupFailurePolicy.IsExpected(error))
        { state.Fail(BackupFailurePolicy.ErrorKey(error), (error as Engine.BackupException)?.RetainedStagingDirectory); }
        finally
        {
            if (state.IsBusy) { state.Fail("backup.failed"); }
            cancellation = null; ownedCancellation.Dispose(); Refresh(); status.BringIntoView();
        }
    }
    private void RequestCancellation()
    {
        if (!state.RequestCancel()) { return; }
        cancellation?.Cancel(); Refresh();
    }
    private void PreventRunningClose(object? sender, CancelEventArgs e)
    {
        if (state.RequestClose()) { return; }
        e.Cancel = true; RequestCancellation();
    }
    private void Refresh()
    {
        bool available = !state.IsBusy && !state.AwaitingSavedOnlyConfirmation;
        create.IsEnabled = available; verify.IsEnabled = available; extract.IsEnabled = available;
        chooseParent.IsEnabled = available; folderName.IsEnabled = available;
        confirmation.Visibility = state.AwaitingSavedOnlyConfirmation ? Visibility.Visible : Visibility.Collapsed;
        progress.Visibility = state.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        cancel.Content = Text[state.IsBusy ? "backup.cancelOperation" : "backup.close"];
        AutomationProperties.SetName(cancel, (string)cancel.Content);
        cancel.IsEnabled = !state.IsBusy || !state.CancellationRequested;
        string key = state.IsBusy ? state.CancellationRequested ? "backup.cancelRequested" : state.Operation switch
        {
            BackupDialogOperation.Create => "backup.busyCreate",
            BackupDialogOperation.Verify => "backup.busyVerify",
            _ => "backup.busyExtract",
        } : state.Report?.SummaryKey ?? "backup.ready";
        status.Text = Text[key]; status.FontWeight = state.Report?.RequiresAttention == true ? FontWeights.Bold : FontWeights.SemiBold;
        report.Children.Clear();
        if (state.Report is not BackupDialogReport result) { return; }
        if (result.InputPath is not null) { PathLine("backup.inputPath", result.InputPath); }
        if (result.OutputPath is not null) { PathLine("backup.outputPath", result.OutputPath); }
        if (result.RetainedStagingDirectory is not null) { PathLine("backup.stagingPath", result.RetainedStagingDirectory); }
        if (result.BackupId.HasValue) { report.Children.Add(Plain(Text.Format("backup.backupId", result.BackupId.Value.ToString("D")))); }
        if (result.Completeness.HasValue) { report.Children.Add(Caption(result.Completeness == Engine.BackupCompleteness.CapturedDraftsIncluded ? "backup.coverageCaptured" : "backup.coveragePersisted")); }
        else if (state.Operation == BackupDialogOperation.Extract && result.BackupId.HasValue) { report.Children.Add(Caption("backup.coverageUnknown")); }
        if (result.FileCount.HasValue) { report.Children.Add(Plain(Text.Format("backup.verifiedInventory", result.FileCount.Value.ToString("N0", Text.Culture), result.TotalBytes!.Value.ToString("N0", Text.Culture)))); }
        foreach (Engine.BackupDatabaseCapture database in result.DatabaseCaptures ?? [])
        {
            string label = Text[database.Name == "workspace" ? "backup.workspaceDatabase" : "backup.personalDatabase"];
            report.Children.Add(Plain(database.Present ? Text.Format("backup.databaseWindow", label,
                database.CaptureStartedUtc?.ToString("u", Text.Culture) ?? "", database.CaptureCompletedUtc?.ToString("u", Text.Culture) ?? "") : Text.Format("backup.databaseAbsent", label)));
        }
    }
    private void PathLine(string key, string path)
    {
        TextBox line = ReadOnlyPath(); line.Text = Text.Format(key, path); AutomationProperties.SetName(line, line.Text); report.Children.Add(line);
    }
    private void ShowPreparationError(string key) { report.Children.Clear(); status.Text = Text[key]; status.FontWeight = FontWeights.Bold; status.BringIntoView(); }
    private static TextBox ReadOnlyPath() => new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 10) };
    private static TextBlock Plain(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), FontSize = 13 };
    private static TextBlock Caption(string key) => Plain(LocalizationService.Instance[key]);
    private static StackPanel Field(string key, Control control)
    {
        string label = LocalizationService.Instance[key]; AutomationProperties.SetName(control, label);
        StackPanel field = new(); field.Children.Add(Plain(label)); field.Children.Add(control); return field;
    }
    private static Button ActionButton(string key, RoutedEventHandler handler)
    {
        string label = LocalizationService.Instance[key]; Button button = new() { Content = label, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(12, 7, 12, 7) };
        AutomationProperties.SetName(button, label); button.Click += handler; return button;
    }
}
