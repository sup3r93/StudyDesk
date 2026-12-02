using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CefSharp;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Configuration;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Editor;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Recovery;
using StudyDesk.Desktop.Synchronization;

namespace StudyDesk.Desktop;

/// <summary>Owns the native offline workspace, durable saves and isolated editor lifecycle.</summary>
public partial class MainWindow : Window, IDisposable
{
    private const string EmptyDocument = "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\"}]}";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly DesktopSettings settings;
    private readonly SqliteLocalWorkspaceStore store;
    private readonly ConnectionStore connections;
    private readonly SemaphoreSlim saveGate = new(1, 1);
    private TaskCompletionSource editorReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer autosave = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private string bridgeChallenge = Guid.NewGuid().ToString("N");
    private bool initializing;
    private bool storageReady;
    private bool rendererApiReady;
    private bool postMessageAvailable;
    private int receivedBridgeEvents;
    private int rejectedBridgeOrigins;
    private int rejectedBridgePayloads;
    private int frameChecksPassed;
    private int payloadChecksPassed;
    private int queuedUiMessages;
    private int callbackFailures;
    private string callbackFailureStage = "none";
    private string? callbackFailureType;
    private int parsedUiMessages;
    private int rootObjectMessages;
    private int rootStringMessages;
    private int readyTypeMessages;
    private int matchingChannelMessages;
    private int bridgeParseFailures;
    private int acknowledgedReadyEvents;
    private int documentChangeEvents;
    private int capturedSnapshots;
    private int committedSaves;
    private CancellationTokenSource? synchronization;
    private int knownIssueCount;
    private ServerConnection? connection;
    private PageDto? current;
    private string contentJson = EmptyDocument;
    private string sessionId = string.Empty;
    private long sequence;
    private long lastImageRequestSequence;
    private long revision;
    private long savedRevision;
    private bool initialized;
    private bool loading;
    private bool navigating;
    private bool busy;
    private bool editing;
    private bool disposed;
    private bool closeApproved;
    private bool closePending;

    /// <summary>Creates a workspace against its local database without requiring a server.</summary>
    public MainWindow(DesktopSettings settings)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        LocalizationService.Instance.SetLanguage(settings.EffectiveLanguage);
        store = new SqliteLocalWorkspaceStore(settings.DataDirectory);
        connections = new ConnectionStore(settings);
        Appearance.AppearanceService.Instance.Apply(settings.Theme);
        InitializeComponent();
        ApplyInitialWindowBounds();
        InitializeLanguageSelection();
        InitializeAppearanceSelection();
        TitleBox.MaxLength = 200;
        EditorBrowser.RequestHandler = new LocalEditorRequestHandler();
        EditorBrowser.MenuHandler = new LocalizedEditorMenuHandler();
        EditorBrowser.AccessibilityHandler = new CefSharp.Wpf.Experimental.Accessibility.AccessibilityHandler(EditorBrowser);
        EditorBrowser.PackagedMessageReceived += EditorMessageReceived;
        EditorBrowser.JavascriptObjectRepository.Settings.JavascriptBindingApiEnabled = true;
        EditorBrowser.JavascriptObjectRepository.Settings.JavascriptBindingApiAllowOrigins = ["https://studydesk.local"];
        autosave.Tick += AutosaveTick;
        // Navigation is deferred until native resource registration has succeeded.
        UpdateActions();
    }

    /// <summary>Initializes durable storage and opens the previous server association if present.</summary>
    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        await InitializeWorkspaceAsync();
    }

    /// <summary>Retries a failed initialization without enabling commands against an unavailable editor.</summary>
    private async void RetryEditorClicked(object sender, RoutedEventArgs e)
    {
        if (!initialized && !initializing)
        {
            await InitializeWorkspaceAsync();
        }
    }

    /// <summary>Requires a native-observed ready acknowledgement before enabling offline document commands.</summary>
    private async Task InitializeWorkspaceAsync()
    {
        if (initializing || initialized || disposed)
        {
            return;
        }

        initializing = true;
        RetryEditorButton.Visibility = Visibility.Collapsed;
        InitializationBanner.Visibility = Visibility.Visible;
        InitializationStatus.Text = LocalizationService.Instance["status.initializing"];
        SaveStatus.Text = LocalizationService.Instance["status.openingWorkspace"];
        bridgeChallenge = Guid.NewGuid().ToString("N");
        editorReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        UpdateActions();
        try
        {
            await store.InitializeAsync();
            storageReady = true;
            await LocalEditorBrowserProcessHandler.Registration.WaitAsync();
            EditorBrowser.Address = LocalEditorPolicy.EntryPoint;
            await WaitForEditorHandshakeAsync();
            await ApplyEditorLanguageAsync();
            await ApplyEditorAppearanceAsync();
            // Browser and host wrappers share the control's lifetime and must not be disposed here.
            EditorBrowser.GetBrowser().GetHost().SetAccessibilityState(CefState.Enabled);

            initialized = true;
            await ReloadSpacesAsync();
            await RefreshDashboardAsync();
            ShowWorkspaceScreen(WorkspaceScreen.Home);
            try
            {
                connection = connections.LoadConnection();
                if (connection is not null)
                {
                    ServerEndpointPolicy.Validate(connection.ServerUri.AbsoluteUri, settings.AllowInsecureLoopback);
                }
            }
            catch (Exception error) when (IsExpectedError(error))
            {
                connection = null;
            }

            await RefreshIssuesAsync();
            UpdateConnectionStatus();
            InitializationBanner.Visibility = Visibility.Collapsed;
            SaveStatus.Text = LocalizationService.Instance["status.ready"];
            autosave.Start();
        }
        catch (Exception error) when (IsExpectedError(error))
        {
            initialized = false;
            InitializationStatus.Text = storageReady
                ? LocalizationService.Instance["error.editorConnect"]
                : LocalizationService.Instance["error.workspaceOpen"];
            SaveStatus.Text = storageReady ? LocalizationService.Instance["status.editorUnavailable"] : LocalizationService.Instance["status.workspaceUnavailable"];
            RetryEditorButton.Visibility = Visibility.Visible;
        }
        finally
        {
            initializing = false;
            UpdateActions();
            WriteEditorDiagnostics();
        }
    }

    /// <summary>Repeats an idempotent challenge until the trusted main frame acknowledges native message delivery.</summary>
    private async Task WaitForEditorHandshakeAsync()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(25));
        while (!editorReady.Task.IsCompletedSuccessfully)
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (disposed)
            {
                throw new OperationCanceledException("The workspace window has closed.");
            }

            if (EditorBrowser.IsBrowserInitialized)
            {
                // This frame belongs to the browser; disposing it races the native IPC callback.
                IFrame frame = EditorBrowser.GetMainFrame();
                if (frame.IsValid && frame.IsMain && LocalEditorPolicy.IsTrusted(frame.Url))
                {
                    JavascriptResponse response = await frame.EvaluateScriptAsync(EditorProtocol.CreateHandshakeScript(bridgeChallenge)).WaitAsync(TimeSpan.FromSeconds(4), timeout.Token);
                    if (response.Success && response.Result is string state)
                    {
                        using JsonDocument document = JsonDocument.Parse(state);
                        rendererApiReady = document.RootElement.TryGetProperty("editorApiReady", out JsonElement api) && api.ValueKind == JsonValueKind.True;
                        postMessageAvailable = document.RootElement.TryGetProperty("postMessageAvailable", out JsonElement bridge) && bridge.ValueKind == JsonValueKind.True;
                    }
                }
            }

            if (!editorReady.Task.IsCompletedSuccessfully)
            {
                await Task.WhenAny(editorReady.Task, Task.Delay(150, timeout.Token));
            }
        }
    }

    /// <summary>Records only startup flags and event counters; never document text, identifiers or credentials.</summary>
    private void WriteEditorDiagnostics()
    {
        try
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(new
            {
                diagnosticVersion = 1,
                initialized,
                storageReady,
                rendererApiReady,
                postMessageAvailable,
                receivedBridgeEvents,
                rejectedBridgeOrigins,
                rejectedBridgePayloads,
                frameChecksPassed,
                payloadChecksPassed,
                queuedUiMessages,
                callbackFailures,
                callbackFailureStage,
                callbackFailureType,
                parsedUiMessages,
                rootObjectMessages,
                rootStringMessages,
                readyTypeMessages,
                matchingChannelMessages,
                bridgeParseFailures,
                acknowledgedReadyEvents,
                documentChangeEvents,
                capturedSnapshots,
                committedSaves,
            }, JsonOptions);
            File.WriteAllBytes(Path.Combine(settings.DataDirectory, "editor-startup.json"), data);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Optional content-free diagnostics must never prevent local document saving.
        }
    }

    /// <summary>Accepts only document events from the packaged editor's main frame.</summary>
    private void EditorMessageReceived(object? sender, PackagedEditorMessageEventArgs e)
    {
        Interlocked.Increment(ref receivedBridgeEvents);
        string stage = "frame";
        try
        {
            if (!e.IsMainFrame || !e.IsTrustedOrigin)
            {
                Interlocked.Increment(ref rejectedBridgeOrigins);
                return;
            }

            Interlocked.Increment(ref frameChecksPassed);
            stage = "payload";
            if (!EditorMessagePolicy.IsAllowed(e.Message))
            {
                Interlocked.Increment(ref rejectedBridgePayloads);
                return;
            }

            Interlocked.Increment(ref payloadChecksPassed);
            stage = "dispatch";
            Dispatcher.BeginInvoke(() => ReceiveEditorMessage(e.Message));
            Interlocked.Increment(ref queuedUiMessages);
        }
        catch (Exception error)
        {
            Interlocked.Increment(ref callbackFailures);
            callbackFailureStage = stage;
            callbackFailureType = error.GetType().Name;
        }
    }

    /// <summary>Parses bounded bridge messages and marks matching local drafts for durable saving.</summary>
    private void ReceiveEditorMessage(string message)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(message, new JsonDocumentOptions { MaxDepth = 64 });
            JsonElement root = document.RootElement;
            parsedUiMessages++;
            if (root.ValueKind == JsonValueKind.Object)
            {
                rootObjectMessages++;
            }
            if (root.ValueKind == JsonValueKind.String)
            {
                rootStringMessages++;
            }
            if (EditorProtocol.IsMatchingChannel(root, bridgeChallenge))
            {
                matchingChannelMessages++;
            }
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement kind))
            {
                return;
            }

            if (kind.ValueKind == JsonValueKind.String && kind.GetString() == "editorReady")
            {
                readyTypeMessages++;
            }
            if (kind.GetString() == "editorReady" && EditorProtocol.IsReadyAcknowledgement(root, bridgeChallenge))
            {
                acknowledgedReadyEvents++;
                editorReady.TrySetResult();
                return;
            }

            if (kind.GetString() == "requestImage")
            {
                if (current is null || !EditorProtocol.IsMatchingChannel(root, bridgeChallenge)
                    || !EditorImageRequestPolicy.TryRead(root, bridgeChallenge, current.Id, sessionId, lastImageRequestSequence, out long requestSequence))
                {
                    return;
                }
                // Consume the accepted native counter before any modal can run a nested dispatcher loop.
                lastImageRequestSequence = requestSequence;
                Guid requestedPage = current.Id;
                string requestedSession = sessionId;
                _ = RunSafelyAsync(() => InsertImageAsync(requestedPage, requestedSession));
                return;
            }

            if (kind.GetString() == "documentChanged" && editing && !loading)
            {
                documentChangeEvents++;
                AcceptSnapshot(root);
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            bridgeParseFailures++;
            SaveStatus.Text = LocalizationService.Instance["error.editorInvalidChange"];
        }
    }

    /// <summary>Rejects stale page sessions and keeps pagination artifacts out of stored content.</summary>
    private bool AcceptSnapshot(JsonElement snapshot)
    {
        if (disposed || current is null || !EditorSnapshotSelection.TryRead(snapshot, bridgeChallenge, current.Id,
            sessionId, sequence, out long next, out string value))
        {
            return false;
        }
        DocumentPolicy.Validate(value);
        sequence = next;
        if (!SnapshotContentUnchanged(value, contentJson))
        {
            contentJson = value;
            revision++;
            SaveStatus.Text = LocalizationService.Instance["status.unsaved"];
            UpdateTextConflictState();
        }
        return true;
    }

    /// <summary>Ignores only legal JSON whitespace outside an otherwise byte-identical document object.</summary>
    internal static bool SnapshotContentUnchanged(string snapshot, string stored) =>
        string.Equals(snapshot, stored, StringComparison.Ordinal)
        || string.Equals(snapshot, stored.Trim(' ', '\t', '\r', '\n'), StringComparison.Ordinal);

    /// <summary>Reads a final renderer snapshot before navigation, export or shutdown.</summary>
    private async Task CaptureEditorAsync()
    {
        // Home and empty/container workspaces legitimately have no retained document to capture.
        if (current is null) { return; }
        if (disposed || !editorReady.Task.IsCompletedSuccessfully)
        { throw new InvalidOperationException("The retained editor is not ready to capture its draft."); }
        Guid pageId = current.Id;
        string expectedSession = sessionId;
        JavascriptResponse response = await EditorBrowser.EvaluateScriptAsync("window.studyDesk.snapshot()");
        RequireCurrentEditorSelection(pageId, expectedSession);
        if (!response.Success || response.Result is not string value)
        { throw new InvalidOperationException("The editor snapshot could not be read."); }
        using JsonDocument document = JsonDocument.Parse(value, new JsonDocumentOptions { MaxDepth = 64 });
        if (!AcceptSnapshot(document.RootElement))
        { throw new InvalidOperationException("The editor returned a stale or invalid draft snapshot."); }
        capturedSnapshots++;
    }

    /// <summary>Commits against the text actually loaded, acknowledging only this transaction's returned DTO.</summary>
    private async Task SaveCurrentAsync(bool capture, bool requireValidStudyDate = true)
    {
        await Backup.BackupDraftCapturePolicy.WaitForSaveAsync(saveGate,
            () => History.RevisionHistoryEntryPolicy.IsSaveReserved(backupReserved, historyReserved));
        try
        {
            if (capture) { await CaptureEditorAsync(); }
            if (current is null) { return; }
            Guid pageId = current.Id;
            string expectedSession = sessionId;
            RequireCurrentEditorSelection(pageId, expectedSession);
            if (textSaveState.HasConflict) { throw new LocalPageContentConflictException(pageId); }
            await SaveStudyDataCoreAsync(requireValidStudyDate);
            RequireCurrentEditorSelection(pageId, expectedSession);
            if (savedRevision == revision) { return; }

            string title = TitleBox.Text.Trim();
            if (title.Length == 0)
            { throw new InvalidOperationException("Enter a note title before saving."); }
            PageDto expected = textSaveState.Baseline!;
            long savingRevision = revision;
            string body = contentJson;
            PageDto committed;
            try
            {
                committed = await store.SavePageContentAsync(expected, title, body);
            }
            catch (LocalPageContentConflictException)
            {
                if (IsCurrentEditorSelection(pageId, expectedSession))
                {
                    textSaveState.MarkConflict(pageId, expectedSession);
                    autosave.Stop();
                    UpdateTextConflictState();
                }
                throw;
            }
            RequireCurrentEditorSelection(pageId, expectedSession);
            if (textSaveState.Acknowledge(committed, expectedSession))
            {
                current = committed;
                UpdateLibraryPageCache(committed);
                savedRevision = savingRevision;
                SaveStatus.Text = savedRevision == revision && studyRevision == savedStudyRevision && NextReviewPicker.TryGetDate(out _)
                    ? LocalizationService.Instance["status.saved"] : LocalizationService.Instance["status.unsaved"];
                UpdateDetails();
                committedSaves++;
                WriteEditorDiagnostics();
            }
        }
        finally { saveGate.Release(); }
    }

    /// <summary>Debounces changes without treating the server as a prerequisite for saving.</summary>
    private async void AutosaveTick(object? sender, EventArgs e)
    {
        if (initialized && !busy && !navigating && !closePending && !textSaveState.HasConflict && (editing || revision != savedRevision || studyRevision != savedStudyRevision))
        {
            try
            {
                await SaveCurrentAsync(editing, requireValidStudyDate: false);
            }
            catch (Exception error) when (IsExpectedError(error))
            {
                autosave.Stop();
                SaveStatus.Text = LocalizationService.Instance["status.autosavePaused"];
                UpdateTextConflictState();
            }
        }
    }

    /// <summary>Queues title changes with the same durable save path as editor content.</summary>
    private void TitleChanged(object sender, TextChangedEventArgs e)
    {
        if (!loading && editing && current is not null)
        {
            revision++;
            SaveStatus.Text = LocalizationService.Instance["status.unsaved"];
            UpdateTextConflictState();
        }
    }

    /// <summary>Refreshes the actual space/tree cache while preserving its selected destination.</summary>
    private async Task ReloadSpacesAsync(Guid? selected = null)
    {
        Guid? requested = selected ?? selectedSpace?.Id;
        await RefreshDashboardAsync();
        selectedSpace = workspaceSpaces.FirstOrDefault(space => space.Id == requested) ?? workspaceSpaces.FirstOrDefault();
        CurrentSpaceText.Text = selectedSpace?.Title ?? LocalizationService.Instance["workspace.default"];
        await ReloadPagesAsync();
    }

    /// <summary>Refreshes the visible notes without mutating the document currently being edited.</summary>
    private async Task ReloadPagesAsync()
    {
        PageDto[] pages = await ReadLibraryPagesAsync();
        libraryPages = pages;
        await RefreshLibrarySearchAsync(debounce: false);
    }

    /// <summary>Saves the previous document before loading a newly selected note.</summary>
    private async void PageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && !navigating && !busy && initialized && PageList.SelectedItem is PageDto selected)
        {
            await NavigateToPageAsync(selected);
        }
    }

    /// <summary>Filters existing notes without deleting any content.</summary>
    private async void TrashFilterChanged(object sender, RoutedEventArgs e)
    {
        if (initialized && !loading && !busy)
        {
            await RunExclusiveAsync(async () => { await SaveCurrentAsync(true); libraryScope = ShowTrash.IsChecked == true ? LibraryScope.Trash : LibraryScope.Space; await ReloadPagesAsync(); });
        }
    }

    /// <summary>Loads one note with an unpredictable session identifier and viewing as the default.</summary>
    private async Task OpenPageAsync(PageDto page, bool enableEditing)
    {
        if (page.ItemKind == PageItemKinds.Folder)
        {
            throw new InvalidOperationException("A folder is a container and cannot be loaded into the text editor.");
        }
        DocumentPolicy.Validate(page.ContentJson);
        await editorReady.Task.WaitAsync(TimeSpan.FromSeconds(25));
        string newSession = Guid.NewGuid().ToString("N");
        string payload = JsonSerializer.Serialize(new { pageId = page.Id, sessionId = newSession, contentJson = page.ContentJson }, JsonOptions);
        JavascriptResponse loaded = await EditorBrowser.EvaluateScriptAsync("window.studyDesk.load(" + payload + ")");
        if (!loaded.Success)
        {
            throw new InvalidOperationException("This note could not be opened by the editor. Its saved content is preserved.");
        }

        if (disposed) { throw new OperationCanceledException("The editor window has closed."); }
        current = page;
        ShowWorkspaceScreen(WorkspaceScreen.Document);
        AlignLibrarySelection();
        LoadStudyData(page);
        contentJson = page.ContentJson;
        sessionId = newSession;
        textSaveState.Loaded(page, newSession);
        lastImageRequestSequence = 0;
        sequence = 0;
        revision = 0;
        savedRevision = 0;
        loading = true;
        TitleBox.Text = page.Title;
        loading = false;
        editing = enableEditing && Study.ItemCreationModel.CanEditDocument(page);
        UpdateActions();
        await SetEditorReadOnlyAsync(!editing);
        Sections.SelectedIndex = 0;
        SaveStatus.Text = LocalizationService.Instance["status.saved"];
        UpdateDetails();
        CurrentSpaceText.Text = CreateDashboardPageRow(page).SpaceTitle;
    }

    /// <summary>Creates a titled local space without server connectivity.</summary>
    private async void NewSpaceClicked(object sender, RoutedEventArgs e)
    {
        if (!initialized || busy || navigating || closePending || disposed)
        {
            return;
        }
        using IDisposable personalPause = await personalSynchronization.PauseAsync();
        if (!initialized || busy || navigating || closePending || disposed) { return; }
        TextPrompt prompt = new(this, LocalizationService.Instance["dialog.newSpaceTitle"], LocalizationService.Instance["dialog.spaceTitle"]);
        if (prompt.ShowDialog() != true)
        {
            return;
        }
        await RunExclusiveAsync(async () =>
        {
            await SaveCurrentAsync(true);
            Guid id = Guid.NewGuid();
            await store.SaveSpaceAsync(id, prompt.Value);
            libraryScope = LibraryScope.Space;
            await ReloadSpacesAsync(id);
            await RefreshDashboardAsync();
            ShowWorkspaceScreen(WorkspaceScreen.Library);
        });
    }

    /// <summary>Opens the complete item form with a note selected; nothing is persisted before approval.</summary>
    private async void NewNoteClicked(object sender, RoutedEventArgs e) => await CreateFromTopBarAsync();

    /// <summary>Toggles the explicit edit mode after preserving the current draft.</summary>
    private async void EditClicked(object sender, RoutedEventArgs e)
    {
        if (current is null || busy)
        {
            return;
        }
        await RunExclusiveAsync(async () =>
        {
            await SaveCurrentAsync(true);
            editing = !editing;
            UpdateActions();
            await SetEditorReadOnlyAsync(!editing);
        });
    }

    /// <summary>Updates accessible native controls to match the actual document capabilities.</summary>
    private void UpdateActions()
    {
        NewSpaceButton.IsEnabled = initialized && !busy && !navigating;
        NewNoteButton.IsEnabled = initialized && !busy && !navigating;
        PairServerButton.IsEnabled = initialized && !busy && !navigating;
        BackupButton.IsEnabled = CanOpenBackup;
        RevisionHistoryButton.IsEnabled = CanOpenRevisionHistory;
        LibraryTree.IsEnabled = initialized && !busy && !navigating;
        PageList.IsEnabled = initialized && !busy && !navigating;
        ShowTrash.IsEnabled = initialized && !busy && !navigating;
        UpdateIssueActions();
        UpdateStudyActions();
        UpdateNavigationActions();
        UpdateEmptyState();
        bool hasPage = current is not null;
        EmptyNoteState.Visibility = hasPage ? Visibility.Collapsed : Visibility.Visible;
        EditButton.Visibility = hasPage ? Visibility.Visible : Visibility.Collapsed;
        EditorBrowser.IsTabStop = hasPage && workspaceScreen == WorkspaceScreen.Document;
        TitleBox.Focusable = editing;
        EditButton.SetResourceReference(StyleProperty, editing ? "StudyDesk.PrimaryButton" : "StudyDesk.SecondaryButton");
        TitleBox.IsReadOnly = !editing || busy;
        EditButton.IsEnabled = current is not null && Study.ItemCreationModel.CanEditDocument(current) && !busy;
        EditButton.Content = editing ? LocalizationService.Instance["actions.finishEditing"] : LocalizationService.Instance["actions.edit"];
        PageSummary.Text = WorkspaceContextPresentation.EditorSummary(hasPage, current?.IsTrashed == true, editing, LocalizationService.Instance);
        SaveNowButton.IsEnabled = hasPage && !busy;
        ImageButton.IsEnabled = hasPage && editing && !busy;
        NoteLinkButton.IsEnabled = current is not null && CanInsertNoteLink(current.Id, sessionId);
        MarkdownExportButton.IsEnabled = current is not null && CanExportReadableDocument(current.Id, sessionId);
        HtmlExportButton.IsEnabled = MarkdownExportButton.IsEnabled;
        DocxExportButton.IsEnabled = MarkdownExportButton.IsEnabled;
        ExportButton.IsEnabled = hasPage && !busy;
        PdfButton.IsEnabled = hasPage && !busy;
        TrashButton.IsEnabled = hasPage && !busy;
        TrashButton.Content = current?.IsTrashed == true ? LocalizationService.Instance["actions.restore"] : LocalizationService.Instance["actions.trash"];
        SyncButton.IsEnabled = connection is not null && initialized && !busy;
        UpdateTextConflictState();
        UpdatePersonalSyncActions();
    }

    /// <summary>Displays only the local metadata of the selected note.</summary>
    private void UpdateDetails()
    {
        if (current is not PageDto page)
        {
            return;
        }
        PageSummary.Text = LocalizationService.Instance.Format("details.summary", page.IsTrashed ? LocalizationService.Instance["state.trashed"] : editing ? LocalizationService.Instance["state.editing"] : LocalizationService.Instance["state.viewing"]);
        string space = workspaceSpaces.FirstOrDefault(item => item.Id == page.SpaceId)?.Title ?? LocalizationService.Instance["details.localSpace"];
        DetailsText.Text = LocalizationService.Instance.Format("details.template", page.Title, space, page.UpdatedAt.LocalDateTime, page.Version);
    }

    /// <summary>Changes editor mutability through a fixed command with no native object binding.</summary>
    private async Task SetEditorReadOnlyAsync(bool readOnly)
    {
        if (editorReady.Task.IsCompletedSuccessfully)
        {
            JavascriptResponse response = await EditorBrowser.EvaluateScriptAsync("window.studyDesk.setReadOnly(" + (readOnly ? "true" : "false") + ")");
            if (!response.Success)
            {
                throw new InvalidOperationException("The editor could not change its viewing mode.");
            }
        }
    }

    /// <summary>Refreshes details when switching native tabs without changing saved content.</summary>
    private void SectionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized && e.Source == Sections)
        {
            UpdateDetails();
        }
    }

    /// <summary>Provides an explicit save action using the same SQLite transaction as autosave.</summary>
    private async void SaveNowClicked(object sender, RoutedEventArgs e)
    {
        if (busy || backupReserved || closePending || disposed) { return; }
        await RunSafelyAsync(() => SaveCurrentAsync(true));
    }

    /// <summary>Supports the standard keyboard save gesture.</summary>
    private async void WindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            LibrarySearchBox.Focus();
            LibrarySearchBox.SelectAll();
            return;
        }
        if (e.Key == Key.N && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                NewSpaceClicked(this, new RoutedEventArgs());
            }
            else
            {
                NewNoteClicked(this, new RoutedEventArgs());
            }
        }

        if (e.Key == Key.S && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            if (busy || backupReserved || closePending || disposed) { return; }
            await RunSafelyAsync(() => SaveCurrentAsync(true));
        }
    }

    /// <summary>Blocks shutdown until the last renderer snapshot has been durably saved.</summary>
    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (backupReserved || historyReserved || personalSyncModalReserved) { e.Cancel = true; return; }
        if (closeApproved || !initialized)
        {
            return;
        }
        e.Cancel = true;
        if (closePending || busy)
        {
            synchronization?.Cancel();
            return;
        }
        closePending = true;
        autosave.Stop();
        try
        {
            using IDisposable personalPause = await personalSynchronization.PauseAsync();
            await SetEditorReadOnlyAsync(true);
            await SaveCurrentAsync(true);
            await personalSynchronization.StopAsync();
            closeApproved = true;
            Close();
        }
        catch (Exception error) when (IsExpectedError(error))
        {
            ShowFailure(error);
            await SetEditorReadOnlyAsync(!editing);
            closePending = false;
            if (!textSaveState.HasConflict) { autosave.Start(); }
        }
    }

    /// <summary>Disposes renderer and native scheduling resources after a successful close.</summary>
    private void WindowClosed(object? sender, EventArgs e)
    {
        Dispose();
    }

    /// <summary>Releases native resources exactly once after pending saves have completed.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        personalSynchronization.CompleteIdleShutdown();
        disposed = true;
        WriteEditorDiagnostics();
        autosave.Stop();
        StopAppearanceUpdates();
        dashboardLoad?.Cancel();
        dashboardLoad?.Dispose();
        librarySearch?.Cancel();
        librarySearch?.Dispose();
        EditorBrowser.PackagedMessageReceived -= EditorMessageReceived;
        EditorBrowser.Dispose();
        synchronization?.Cancel();
        synchronization?.Dispose();
        if (personalView is not null) { personalView.CommandRequested -= PersonalCommandRequested; }
        personalStore?.Dispose();
        store.Dispose();
        saveGate.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Stabilizes the renderer while a native operation saves or replaces the selected document.</summary>
    private async Task RunExclusiveAsync(Func<Task> action)
    {
        if (busy || closePending || disposed)
        {
            return;
        }

        IDisposable? personalPause = null;
        busy = true;
        UpdateActions();
        try
        {
            personalPause = await personalSynchronization.PauseAsync();
            await SetEditorReadOnlyAsync(true);
            await action();
        }
        catch (Exception error) when (IsExpectedError(error))
        {
            ShowFailure(error);
        }
        finally
        {
            try
            {
                busy = false;
                UpdateActions();
                await RunSafelyAsync(() => SetEditorReadOnlyAsync(!editing));
            }
            finally { personalPause?.Dispose(); }
        }
    }

    /// <summary>Keeps expected I/O failures visible while retaining the in-memory draft for retry.</summary>
    private async Task RunSafelyAsync(Func<Task> action)
    {
        try
        {
            await action();
            if (initialized && !closePending && !busy && !textSaveState.HasConflict)
            {
                autosave.Start();
            }
        }
        catch (Exception error) when (IsExpectedError(error))
        {
            ShowFailure(error);
        }
    }

    /// <summary>Recognizes recoverable storage, renderer and transport errors without revealing secrets.</summary>
    private static bool IsExpectedError(Exception error)
    {
        return Personal.PersonalFailurePolicy.IsExpected(error) || error is JsonException or System.Net.Http.HttpRequestException
            or System.Security.Cryptography.CryptographicException or TimeoutException;
    }

    /// <summary>Reports failure honestly; a failed save is never labelled as durable.</summary>
    private void ShowFailure(Exception? error = null)
    {
        if (error is LocalPageContentConflictException)
        {
            UpdateTextConflictState();
            return;
        }
        SaveStatus.Text = LocalizationService.Instance["error.actionStatus"];
        MessageBox.Show(this, LocalizationService.Instance[error is StudyDateValidationException ? "study.invalidDate" : "error.actionMessage"], LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
