using System.ComponentModel;
using System.Data;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Retains an explicit association or exact whole-head comparison until the real local operation completes.</summary>
internal sealed class PersonalSyncReviewDialog : DialogWindow
{
    private readonly StackPanel body = new();
    private readonly WrapPanel actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Focusable = true, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button restart;
    private readonly List<Button> choices = [];
    private Func<string, Task>? commit;
    private Func<bool>? consentGuard;
    private bool working;
    private bool stale;

    private PersonalSyncReviewDialog(Window owner, string titleKey, double width) : base(owner, PersonalUi.Text[titleKey], width)
    {
        body.Children.Add(PersonalUi.Caption(titleKey, 24));
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        restart = PersonalUi.Button("personalSync.compareAgain", (_, _) => { if (!working) { RestartRequested = true; DialogResult = false; } });
        restart.Visibility = Visibility.Collapsed;
        Closing += PreventPendingClose;
    }

    internal bool RestartRequested { get; private set; }

    internal static PersonalSyncReviewDialog Association(Window owner, PersonalBindingPreview preview, Func<bool, Task> confirm)
    {
        PersonalSyncReviewDialog dialog = new(owner, "personalSync.connect", 690);
        dialog.AddHint("personalSync.connectDescription");
        dialog.body.Children.Add(new TextBlock { Text = preview.Authority.Origin, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 12) });
        dialog.body.Children.Add(new TextBlock { Text = PersonalUi.Text.Format("personalSync.existingCounts", preview.LocalItemCount, preview.LocalRevisionCount), TextWrapping = TextWrapping.Wrap });
        CheckBox includeExisting = new() { IsChecked = false, IsEnabled = preview.RequiresUploadConsent, Margin = new Thickness(0, 18, 0, 8) };
        includeExisting.Content = new TextBlock { Text = PersonalUi.Text["personalSync.includeExisting"], TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(includeExisting, PersonalUi.Text["personalSync.includeExisting"]);
        dialog.body.Children.Add(includeExisting);
        dialog.AddHint("personalSync.noExistingUpload");
        dialog.AddHint("personalSync.sameOwner");
        dialog.commit = _ => confirm(includeExisting.IsChecked == true);
        dialog.consentGuard = () => !preview.RequiresUploadConsent || includeExisting.IsChecked == true;
        includeExisting.Checked += (_, _) => dialog.SetChoices(!dialog.working && !dialog.stale);
        includeExisting.Unchecked += (_, _) => dialog.SetChoices(!dialog.working && !dialog.stale);
        dialog.AddChoice("personalSync.connect", "connect");
        dialog.Complete();
        dialog.SetChoices(true);
        return dialog;
    }

    internal static PersonalSyncReviewDialog Conflict(Window owner, PersonalResolutionPreview preview, Func<string, Task> resolve)
    {
        PersonalSyncReviewDialog dialog = new(owner, "personalSync.compare", 840);
        dialog.AddHint("personalSync.compareDescription");
        IPersonalItem local = PersonalSnapshotCodec.Decode(preview.Issue.Kind, preview.Issue.LocalOperation.SnapshotJson);
        IPersonalItem remote = PersonalSnapshotCodec.Decode(preview.RemoteRecord.Kind, preview.RemoteRecord.SnapshotJson);
        Grid comparison = new() { Margin = new Thickness(0, 12, 0, 12) };
        comparison.ColumnDefinitions.Add(new ColumnDefinition());
        comparison.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        comparison.ColumnDefinitions.Add(new ColumnDefinition());
        comparison.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        comparison.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        StackPanel localPanel = RecordPanel(local, "personalSync.thisPc", true);
        StackPanel remotePanel = RecordPanel(remote, "personalSync.center", false);
        Grid.SetColumn(remotePanel, 2);
        comparison.Children.Add(localPanel);
        comparison.Children.Add(remotePanel);
        comparison.SizeChanged += (_, _) =>
        {
            bool stacked = comparison.ActualWidth < 660;
            comparison.ColumnDefinitions[1].Width = new GridLength(stacked ? 0 : 20);
            comparison.ColumnDefinitions[2].Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(remotePanel, stacked ? 0 : 2);
            Grid.SetRow(remotePanel, stacked ? 1 : 0);
        };
        dialog.body.Children.Add(comparison);
        dialog.AddHint("personalSync.historyRetained");
        dialog.AddHint("personalSync.choiceScope");
        dialog.commit = resolve;
        dialog.AddChoice("personalSync.useLocal", "local");
        dialog.AddChoice("personalSync.useServer", "server");
        dialog.Complete();
        return dialog;
    }

    private void AddHint(string key)
    {
        TextBlock hint = PersonalUi.Caption(key, 13, true);
        hint.Margin = new Thickness(0, 10, 0, 8);
        body.Children.Add(hint);
    }

    private static StackPanel RecordPanel(IPersonalItem item, string nameKey, bool rejected)
    {
        StackPanel panel = new();
        panel.Children.Add(PersonalUi.Caption(nameKey, 18));
        if (rejected) { panel.Children.Add(PersonalUi.Caption("personalSync.rejectedVersion", 12, true)); }
        TextBox text = new()
        {
            Text = PersonalSyncPresentation.RecordText(item, PersonalUi.Text),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 100,
            MaxHeight = 210,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 8, 0, 16),
        };
        AutomationProperties.SetName(text, PersonalUi.Text[nameKey]);
        panel.Children.Add(text);
        return panel;
    }

    private void AddChoice(string key, string value)
    {
        Button button = PersonalUi.Button(key, CommitClicked);
        button.Tag = value;
        // Whole-record choices intentionally have neither a default selection nor an Enter-triggered default button.
        choices.Add(button);
        actions.Children.Add(button);
    }

    private void Complete()
    {
        body.Children.Add(status);
        actions.Children.Add(restart);
        actions.Children.Add(PersonalUi.Button("common.cancel", (_, _) => { if (!working) { DialogResult = false; } }));
        SetBody(new DialogContentLayout(body, actions, 600));

    }

    private async void CommitClicked(object sender, RoutedEventArgs e)
    {
        if (working || stale || sender is not Button { Tag: string choice }) { return; }
        if (consentGuard is not null && !consentGuard()) { status.Text = PersonalUi.Text["personalSync.consentRequired"]; return; }
        working = true;
        SetChoices(false);
        status.Text = PersonalUi.Text["personalSync.savingChoice"];
        try
        {
            await (commit ?? throw new InvalidOperationException("The personal review has no persistence action."))(choice);
            working = false;
            DialogResult = true;
        }
        catch (Exception error) when (PersonalFailurePolicy.IsExpected(error) || error is System.Net.Http.HttpRequestException)
        {
            stale = error is DBConcurrencyException or Synchronization.PersonalCompatibilityException;
            restart.Visibility = stale ? Visibility.Visible : Visibility.Collapsed;
            status.Text = PersonalUi.Text[PersonalSyncPresentation.ErrorKey(error)];
            status.Focus();
        }
        finally { working = false; SetChoices(!stale); }
    }

    private void SetChoices(bool enabled) { foreach (Button button in choices) { button.IsEnabled = enabled && (consentGuard?.Invoke() ?? true); } restart.IsEnabled = !working; }
    private void PreventPendingClose(object? sender, CancelEventArgs e) { if (working) { e.Cancel = true; } }
}
