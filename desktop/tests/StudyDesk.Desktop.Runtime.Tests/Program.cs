using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CefSharp;
using CefSharp.Wpf;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Configuration;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Editor;
using StudyDesk.Desktop.Study;

namespace StudyDesk.Desktop.Runtime.Tests;

/// <summary>Runs the actual packaged CEF editor and native window against an isolated synthetic workspace.</summary>
public static class Program
{
    /// <summary>Executes a noninteractive offscreen smoke check and emits only flags and counters.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        string[] names = ["STUDYDESK_DESKTOP_ENV_FILE", "STUDYDESK_DESKTOP_DATA_DIR", "STUDYDESK_DESKTOP_TOKEN_FILE", "STUDYDESK_DESKTOP_CONNECTION_FILE", "STUDYDESK_DESKTOP_LANGUAGE", "STUDYDESK_DESKTOP_THEME", "STUDYDESK_DESKTOP_ALLOW_INSECURE_LOOPBACK"];
        Dictionary<string, string?> previous = names.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StudyDeskRuntimeTests", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_ENV_FILE", Path.Combine(directory, ".env"));
        Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_DATA_DIR", Path.Combine(directory, "workspace"));
        Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_TOKEN_FILE", Path.Combine(directory, "device.bin"));
        Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_CONNECTION_FILE", Path.Combine(directory, "connection.json"));
        Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_LANGUAGE", "auto");
        Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_THEME", "dark");
        Environment.SetEnvironmentVariable("STUDYDESK_DESKTOP_ALLOW_INSECURE_LOOPBACK", "false");
        bool rejectRegistration = args.Contains("--reject-editor-factory", StringComparer.Ordinal);
        int injectedRegistrarCalls = 0;
        int injectedRegistrarReturnedFalse = 0;
        int result = 1;
        WindowsCefBootstrap? bootstrap = null;
        try
        {
            // The runtime probe must exercise the same OS-provided FXC policy as the packaged host.
            if (Directory.EnumerateFiles(AppContext.BaseDirectory, "d3dcompiler_47.dll", SearchOption.AllDirectories).Any())
            {
                throw new InvalidOperationException("An optional app-local D3D compiler must not be redistributed.");
            }
            DesktopSettings settings = DesktopSettings.Load();
            using CefSettings browserSettings = new()
            {
                CachePath = Path.Combine(settings.DataDirectory, "browser-cache"),
                LogSeverity = LogSeverity.Disable,
                WindowlessRenderingEnabled = true,
            };
            string bundle = Path.Combine(AppContext.BaseDirectory, "editor");
            LocalEditorBrowserProcessHandler processHandler = rejectRegistration
                ? new LocalEditorBrowserProcessHandler(bundle, (_, _) =>
                {
                    Interlocked.Increment(ref injectedRegistrarCalls);
                    Interlocked.Exchange(ref injectedRegistrarReturnedFalse, 1);
                    return false;
                })
                : new LocalEditorBrowserProcessHandler(bundle);
            bootstrap = WindowsCefBootstrap.Prepare(browserSettings);
            if (!Cef.Initialize(browserSettings, performDependencyCheck: false, browserProcessHandler: processHandler))
            {
                throw new InvalidOperationException("The packaged CEF runtime could not initialize.");
            }

            Application application = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/StudyDesk;component/Themes/StudyDeskTheme.xaml", UriKind.Relative) });
            AddImplicitStyles(application.Resources);
            MainWindow window = new(settings)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -16000,
                Top = -16000,
                Width = 1280,
                Height = 800,
                ShowInTaskbar = false,
                ShowActivated = false,
            };
            application.MainWindow = window;
            window.Loaded += ProbeLoaded;
            window.Show();
            application.Run();

            // Uses native document methods and real editor events without sending live keyboard or mouse input.
            async void ProbeLoaded(object sender, RoutedEventArgs eventArgs)
            {
                bool firstLaunchReady = false;
                bool registrationRejectionVerified = false;
                bool oversizedRejectedBeforeSubscriber = false;
                bool existingNotesPromptVerified = false;
                bool emptyStatesVerified = false;
                bool itemNamesVerified = false;
                bool documentScrollVerified = false;
                bool ribbonPopupsVerified = false;
                object? ribbonPopupDiagnostics = null;
                bool richObjectsVerified = false;
                bool richRowsReopenedVerified = false;
                bool richCloseLifecycleVerified = false;
                object? richRuntimeDiagnostics = null;
                RichRuntimeWorkflow.Result? richRuntime = null;
                bool studyMetadataVerified = false;
                bool librarySearchVerified = false;
                bool navigationSelectionVerified = false;
                bool homeNavigationVerified = false;
                bool autosaveVerified = false;
                bool reopenedVerified = false;
                string stage = "readiness";
                string? failureType = null;
                try
                {
                    using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(240));
                    Button create = (Button)window.FindName("NewSpaceButton");
                    PackagedEditorBrowser packagedBrowser = (PackagedEditorBrowser)window.FindName("EditorBrowser");
                    if (rejectRegistration)
                    {
                        stage = "registration-rejection";
                        bool gateRejected = false;
                        try
                        {
                            await LocalEditorBrowserProcessHandler.Registration.WaitAsync(timeout.Token);
                        }
                        catch (InvalidOperationException)
                        {
                            gateRejected = true;
                        }

                        FieldInfo subscriber = typeof(MainWindow).GetField("receivedBridgeEvents", BindingFlags.NonPublic | BindingFlags.Instance)
                            ?? throw new InvalidOperationException("The native subscriber counter is unavailable.");
                        registrationRejectionVerified = gateRejected && Volatile.Read(ref injectedRegistrarCalls) == 1
                            && Volatile.Read(ref injectedRegistrarReturnedFalse) == 1
                            && !LocalEditorBrowserProcessHandler.Registration.IsRegistered
                            && !create.IsEnabled && !LocalEditorPolicy.IsTrusted(packagedBrowser.Address)
                            && (int)(subscriber.GetValue(window) ?? -1) == 0;
                        result = registrationRejectionVerified ? 0 : 1;
                        return;
                    }

                    while (!create.IsEnabled)
                    {
                        timeout.Token.ThrowIfCancellationRequested();
                        await Task.Delay(100, timeout.Token);
                    }

                    firstLaunchReady = true;
                    stage = "oversized-native-envelope";
                    long rejectedBefore = packagedBrowser.RejectedMessages;
                    FieldInfo received = typeof(MainWindow).GetField("receivedBridgeEvents", BindingFlags.NonPublic | BindingFlags.Instance)
                        ?? throw new InvalidOperationException("The native subscriber counter is unavailable.");
                    int subscriberBefore = (int)(received.GetValue(window) ?? -1);
                    JavascriptResponse oversized = await packagedBrowser.EvaluateScriptAsync("window.CefSharp.PostMessage('x'.repeat(" + (EditorMessagePolicy.MaximumMessageCharacters + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "))").WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
                    if (!oversized.Success)
                    {
                        throw new InvalidOperationException("The synthetic oversized message was not sent.");
                    }
                    while (packagedBrowser.RejectedMessages == rejectedBefore)
                    {
                        timeout.Token.ThrowIfCancellationRequested();
                        await Task.Delay(50, timeout.Token);
                    }
                    oversizedRejectedBeforeSubscriber = (int)(received.GetValue(window) ?? -1) == subscriberBefore;
                    if (!oversizedRejectedBeforeSubscriber)
                    {
                        throw new InvalidOperationException("An oversized envelope reached the native subscriber.");
                    }
                    stage = "synthetic-document";
                    using SqliteLocalWorkspaceStore storage = new(settings.DataDirectory);
                    Guid spaceId = Guid.NewGuid();
                    Guid pageId = Guid.NewGuid();
                    await storage.SaveSpaceAsync(spaceId, "Synthetic runtime space", timeout.Token);
                    MethodInfo reloadSpaces = typeof(MainWindow).GetMethod("ReloadSpacesAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                        ?? throw new InvalidOperationException("The native space-refresh method was not found.");
                    await ((Task)(reloadSpaces.Invoke(window, new object?[] { spaceId }) ?? throw new InvalidOperationException("The native space list did not refresh."))).WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
                    Button emptyAction = (Button)window.FindName("EmptyStateAction");
                    emptyStatesVerified = Equals(emptyAction.Content, Localization.LocalizationService.Instance["empty.createNote"]);
                    if (!emptyStatesVerified)
                    {
                        throw new InvalidOperationException("An existing empty space must offer note creation.");
                    }
                    CheckBox trash = (CheckBox)window.FindName("ShowTrash");
                    trash.IsChecked = true;
                    while (!Equals(emptyAction.Content, Localization.LocalizationService.Instance["empty.backToNotes"]))
                    {
                        timeout.Token.ThrowIfCancellationRequested();
                        await Task.Delay(50, timeout.Token);
                    }
                    trash.IsChecked = false;
                    while (!Equals(emptyAction.Content, Localization.LocalizationService.Instance["empty.createNote"]))
                    {
                        timeout.Token.ThrowIfCancellationRequested();
                        await Task.Delay(50, timeout.Token);
                    }
                    const string shortDocument = "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"Synthetic short note remains visible.\"}]}]}";
                    await storage.SavePageAsync(pageId, spaceId, null, "Synthetic runtime note", shortDocument, timeout.Token);
                    PageDto page = await storage.GetPageAsync(pageId, timeout.Token) ?? throw new InvalidOperationException("The synthetic note was not persisted.");
                    MethodInfo refreshExisting = typeof(MainWindow).GetMethod("ReloadPagesAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                        ?? throw new InvalidOperationException("The native note refresh is unavailable.");
                    await ((Task)(refreshExisting.Invoke(window, null) ?? throw new InvalidOperationException("The native note list did not refresh."))).WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
                    existingNotesPromptVerified = ((TextBlock)window.FindName("EmptyStateHeading")).Text == Localization.LocalizationService.Instance["empty.chooseHeading"];
                    if (!existingNotesPromptVerified)
                    {
                        throw new InvalidOperationException("An existing note must offer selection, not a first-note message.");
                    }
                    MethodInfo open = typeof(MainWindow).GetMethod("OpenPageAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                        ?? throw new InvalidOperationException("The native document-opening method was not found.");
                    await ((Task)(open.Invoke(window, [page, true]) ?? throw new InvalidOperationException("The native document did not open."))).WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
                    MethodInfo reloadPages = typeof(MainWindow).GetMethod("ReloadPagesAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                        ?? throw new InvalidOperationException("The native note-refresh method was not found.");
                    await ((Task)(reloadPages.Invoke(window, null) ?? throw new InvalidOperationException("The native note list did not refresh."))).WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
                    TreeView noteTree = (TreeView)window.FindName("LibraryTree");
                    noteTree.UpdateLayout();
                    if (noteTree.ItemContainerGenerator.ContainerFromIndex(0) is not TreeViewItem spaceContainer)
                    {
                        throw new InvalidOperationException("The native space tree item was not realized.");
                    }
                    spaceContainer.IsExpanded = true;
                    noteTree.UpdateLayout();
                    if (spaceContainer.ItemContainerGenerator.ContainerFromIndex(0) is not TreeViewItem noteContainer)
                    {
                        throw new InvalidOperationException("The native note tree item was not realized.");
                    }
                    itemNamesVerified = System.Windows.Automation.AutomationProperties.GetName(noteContainer) == "Synthetic runtime note";
                    if (!itemNamesVerified)
                    {
                        throw new InvalidOperationException("The native note name exposes metadata instead of its title.");
                    }
                    ChromiumWebBrowser browser = (ChromiumWebBrowser)window.FindName("EditorBrowser");
                    stage = "document-navigation-scroll";
                    documentScrollVerified = await VerifyDocumentScrollAsync(window, browser, storage, open, page, timeout.Token);
                    stage = "editor-popup-workflow";
                    ribbonPopupsVerified = await VerifyRibbonPopupsAsync(window, browser, storage, page, value => stage = value, value => ribbonPopupDiagnostics = value, timeout.Token);
                    stage = "native-study-workflow";
                    studyMetadataVerified = await VerifyStudyWorkflowAsync(window, storage, open, pageId, value => stage = value, timeout.Token);
                    stage = "native-library-search";
                    librarySearchVerified = await VerifyLibrarySearchAsync(window, storage, pageId, timeout.Token);
                    stage = "dirty-note-navigation-selection";
                    navigationSelectionVerified = await VerifyDirtyNavigationAsync(window, browser, storage, open, pageId, timeout.Token);
                    stage = "home-and-library-navigation";
                    homeNavigationVerified = await VerifyHomeNavigationAsync(window, storage, open, pageId, timeout.Token);
                    stage = "future-rich-runtime-workflow";
                    richRuntime = await RichRuntimeWorkflow.VerifyAsync(window, browser, storage, page,
                        value => stage = value, value => richRuntimeDiagnostics = value, timeout.Token);
                    richObjectsVerified = richRuntime.Complete;
                    const string image = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
                    JavascriptResponse edit = await browser.EvaluateScriptAsync("window.studyDesk.insertImage(" + JsonSerializer.Serialize(image) + ")").WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
                    if (!edit.Success)
                    {
                        throw new InvalidOperationException("The synthetic editor operation failed.");
                    }

                    stage = "native-autosave";
                    while (!autosaveVerified)
                    {
                        timeout.Token.ThrowIfCancellationRequested();
                        PageDto? saved = await storage.GetPageAsync(pageId, timeout.Token);
                        autosaveVerified = saved?.ContentJson.Contains("data:image/png;base64,", StringComparison.Ordinal) == true;
                        if (!autosaveVerified)
                        {
                            await Task.Delay(100, timeout.Token);
                        }
                    }

                    stage = "rich-popup-close-lifetime";
                    ((System.Windows.Threading.DispatcherTimer)typeof(MainWindow).GetField("autosave", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!).Stop();
                    ((Slider)window.FindName("ProgressSlider")).Value = 68;
                    bool richCloseArmed = await RichRuntimeWorkflow.ArmCloseProbeAsync(browser, timeout.Token);
                    FieldInfo changedEvents = typeof(MainWindow).GetField("documentChangeEvents", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    int changesBeforeClose = (int)changedEvents.GetValue(window)!;
                    stage = "close-and-reopen";
                    TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    window.Closed += OnClosed;
                    window.Close();
                    await closed.Task.WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
                    using SqliteLocalWorkspaceStore reopened = new(settings.DataDirectory);
                    richRowsReopenedVerified = await RichRuntimeWorkflow.VerifyClosedArchiveAsync(reopened, richRuntime, timeout.Token);
                    using (CancellationTokenSource disposeDeadline = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
                    {
                        disposeDeadline.CancelAfter(TimeSpan.FromSeconds(5));
                        while (!browser.IsDisposed)
                        {
                            await Task.Delay(25, disposeDeadline.Token);
                        }
                    }
                    richCloseLifecycleVerified = richCloseArmed && browser.IsDisposed && (int)changedEvents.GetValue(window)! == changesBeforeClose;
                    PageDto? reopenedPage = await reopened.GetPageAsync(pageId, timeout.Token);
                    PageStudyDataDto? reopenedStudy = reopenedPage is null ? null : StudyDataCodec.Deserialize(reopenedPage.StudyDataJson);
                    reopenedVerified = reopenedPage?.ContentJson.Contains("data:image/png;base64,", StringComparison.Ordinal) == true
                        && reopenedStudy?.Progress.Percent == 68 && reopenedStudy.Progress.NextReviewDate == new DateOnly(2030, 12, 31)
                        && reopenedStudy.Progress.LastReviewedAt.HasValue && reopenedStudy.Sources.Count == 1
                        && reopenedStudy.Sources[0].Title == "Synthetic revised source";
                    result = reopenedVerified && emptyStatesVerified && itemNamesVerified && oversizedRejectedBeforeSubscriber && existingNotesPromptVerified && documentScrollVerified && ribbonPopupsVerified && studyMetadataVerified && librarySearchVerified && navigationSelectionVerified && homeNavigationVerified && richObjectsVerified && richRowsReopenedVerified && richCloseLifecycleVerified ? 0 : 1;

                    // Observes the real native close pipeline after its final durable save.
                    void OnClosed(object? eventSender, EventArgs eventArgs)
                    {
                        closed.TrySetResult();
                    }
                }
                catch (Exception error)
                {
                    failureType = error.GetType().Name;
                }
                finally
                {
                    typeof(MainWindow).GetMethod("WriteEditorDiagnostics", BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(window, null);
                    object? diagnostics = null;
                    string path = Path.Combine(settings.DataDirectory, "editor-startup.json");
                    if (File.Exists(path))
                    {
                        diagnostics = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(path));
                    }

                    Console.WriteLine(JsonSerializer.Serialize(new { appLocalFxcAbsent = true, expectedRegistrationFailure = rejectRegistration, injectedRegistrarCalls = Volatile.Read(ref injectedRegistrarCalls), injectedRegistrarReturnedFalse = Volatile.Read(ref injectedRegistrarReturnedFalse) == 1, registrationRejectionVerified, firstLaunchReady, oversizedRejectedBeforeSubscriber, existingNotesPromptVerified, emptyStatesVerified, itemNamesVerified, documentScrollVerified, ribbonPopupsVerified, ribbonPopupDiagnostics, richObjectsVerified, richRowsReopenedVerified, richCloseLifecycleVerified, richProcessRestartExecuted = false, richFlags = richRuntime?.Flags, richRuntimeDiagnostics, studyMetadataVerified, librarySearchVerified, navigationSelectionVerified, homeNavigationVerified, autosaveVerified, reopenedVerified, stage, failureType, diagnostics }));
                    if (window.IsVisible)
                    {
                        TaskCompletionSource cleanupClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        window.Closed += (_, _) => cleanupClosed.TrySetResult();
                        window.Close();
                        // Keep the dispatcher alive for the native final-snapshot pipeline, including a failed regression.
                        await cleanupClosed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    application.Shutdown(result);
                }
            }
        }
        catch (Exception error)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { startupFailure = error.GetType().Name }));
        }
        finally
        {
            try
            {
                if (Cef.IsInitialized == true)
                {
                    Cef.Shutdown();
                }
            }
            finally
            {
                bootstrap?.Dispose();
                foreach ((string name, string? value) in previous)
                {
                    Environment.SetEnvironmentVariable(name, value);
                }
            }
        }

        return result;
    }

    /// <summary>Qualifies real packaged popup layout, focus, raw inputs and deferred search in CEF on the CI runner.</summary>
    private static async Task<bool> VerifyRibbonPopupsAsync(MainWindow window, ChromiumWebBrowser browser,
        SqliteLocalWorkspaceStore storage, PageDto original, Action<string> checkpoint, Action<object?> recordDiagnostics, CancellationToken cancellationToken)
    {
        const string probeName = "__studyDeskRuntimePopupProbe";
        const string fixture = """
            (() => {
                if (Object.hasOwn(window, '__studyDeskRuntimePopupProbe')) return false;
                const toolbar = document.getElementById('toolbar'), paper = document.getElementById('paper-scroll');
                const editor = document.querySelector('.tiptap');
                if (!toolbar || !paper || !editor || typeof window.studyDesk.snapshot() !== 'string') return false;
                const originalStyle = toolbar.getAttribute('style');
                toolbar.style.width = '360px';
                const originalContent = JSON.stringify(JSON.parse(window.studyDesk.snapshot()).content);
                const definitions = {
                    case: ['text', 'editor.textTools', '.ribbon-case-menu'],
                    table: ['insert', 'editor.table', '#ribbon-insert-tools'],
                    cover: ['insert', 'editor.cover', '#ribbon-insert-tools'],
                    link: ['insert', 'editor.link', '#ribbon-link'],
                    find: ['text', 'editor.findReplace', '#ribbon-find'],
                    layout: ['layout', 'editor.pageLayout.title', '#ribbon-page-layout'],
                };
                let trigger = null, tool = null, candidate = null, baseline = null, stableCount = 0;
                let invalid = null, searchBottom = 0, pendingCheck = null, probeFrame = null;
                let queryKeyDowns = 0, enterKeyDowns = 0, enterTrusted = false, enterKeyKnown = false, enterPrevented = false, enterScrollBefore = 0;
                const queryInput = document.querySelector('#ribbon-find input[data-title="editor.find"]');
                const observeQueryKey = event => {
                    queryKeyDowns++;
                    if (event.key !== 'Enter' && event.keyCode !== 13) return;
                    enterKeyDowns++;
                    enterTrusted = event.isTrusted;
                    enterKeyKnown = event.key === 'Enter';
                    enterScrollBefore = paper.scrollTop;
                    queueMicrotask(() => { enterPrevented = event.defaultPrevented; });
                };
                queryInput.addEventListener('keydown', observeQueryKey, true);
                const visible = node => !!node && !node.closest('[hidden]') && node.getClientRects().length > 0;
                const fixedAndClamped = popup => {
                    if (!visible(popup) || popup.parentElement !== document.body || getComputedStyle(popup).position !== 'fixed') return false;
                    const rect = popup.getBoundingClientRect();
                    return [rect.left, rect.top, rect.width, rect.height, rect.right, rect.bottom].every(Number.isFinite) && rect.width > 0 && rect.height > 0 && rect.left >= -1 && rect.top >= -1 && rect.right <= innerWidth + 1 && rect.bottom <= innerHeight + 1;
                };
                const contentUnchanged = () => JSON.stringify(JSON.parse(window.studyDesk.snapshot()).content) === originalContent;
                const geometry = () => {
                    const rect = paper.getBoundingClientRect();
                    return [rect.left, rect.top, rect.width, rect.height, paper.scrollLeft, paper.scrollTop, toolbar.getBoundingClientRect().height];
                };
                const same = (left, right) => !!left && !!right && left.every((value, i) => Number.isFinite(value) && Math.abs(value - right[i]) <= 1);
                const surface = () => document.querySelector(definitions[tool][2]);
                const closed = () => !visible(surface()) && trigger.getAttribute('aria-expanded') === 'false';
                const unchanged = () => contentUnchanged() && same(geometry(), baseline);
                const inputs = () => Array.from(surface().querySelectorAll('input,select')).map(node => [node.id, node.value, node.type === 'checkbox' ? node.checked : null]);
                window.__studyDeskRuntimePopupProbe = {
                    prepare(next, reveal = true) {
                        if (!definitions[next]) return false;
                        document.getElementById('ribbon-tab-' + definitions[next][0]).click();
                        tool = next;
                        trigger = toolbar.querySelector('[data-title="' + definitions[next][1] + '"]');
                        if (!trigger || trigger.disabled) return false;
                        const groups = trigger.closest('.ribbon-groups');
                        if (!groups) return false;
                        groups.scrollLeft = 0;
                        if (reveal) trigger.scrollIntoView({ behavior: 'instant', block: 'nearest', inline: 'nearest' });
                        paper.scrollTop = Math.min(120, paper.scrollHeight - paper.clientHeight);
                        if (paper.scrollTop < 50) return false;
                        candidate = null; baseline = null; stableCount = 0; invalid = null;
                        return true;
                    },
                    resetCapture() { candidate = null; baseline = null; stableCount = 0; return true; },
                    capture() {
                        const current = geometry();
                        stableCount = same(current, candidate) ? stableCount + 1 : 0;
                        candidate = current;
                        if (stableCount < 2) return false;
                        baseline = current;
                        return contentUnchanged();
                    },
                    open() { trigger.click(); return true; },
                    opened() {
                        const popup = surface();
                        if (!fixedAndClamped(popup)) return false;
                        if (!popup.contains(document.activeElement) || trigger.getAttribute('aria-expanded') !== 'true' || !unchanged()) return false;
                        if (tool === 'case') {
                            const menu = popup.querySelector('[role="menu"]');
                            return !!menu && menu.querySelectorAll('[role="menuitem"]').length === 5 && !!menu.getAttribute('aria-label');
                        }
                        const heading = popup.querySelector('h2');
                        return popup.getAttribute('role') === 'dialog' && popup.getAttribute('aria-modal') === 'false' && !!popup.getAttribute('aria-label') && !!heading?.textContent.trim();
                    },
                    escaped() { return closed() && document.activeElement === trigger && unchanged(); },
                    invalidate() {
                        const popup = surface();
                        if (tool === 'table') {
                            popup.querySelector('[data-title="editor.table.rows"]').value = '0';
                            popup.querySelector('[data-title="editor.table.columns"]').value = '21';
                            popup.querySelector('[data-title="editor.table.withHeader"]').checked = false;
                            popup.querySelector('button[data-title="editor.table.insert"]').click();
                        } else if (tool === 'layout') {
                            popup.querySelector('#ribbon-page-layout-widthUm').value = '1,2345';
                            popup.querySelector('button[data-title="editor.pageLayout.apply"]').click();
                        } else if (tool === 'link') {
                            popup.querySelector('input').value = 'javascript:synthetic-invalid-link';
                            popup.querySelector('button[data-title="editor.applyLink"]').click();
                        } else return false;
                        invalid = JSON.stringify(inputs());
                        return this.invalidRetained();
                    },
                    invalidRetained(requireFeedback = true) {
                        const popup = surface();
                        const message = tool === 'layout' ? popup.querySelector('#ribbon-page-layout-status') : tool === 'table' ? popup.querySelector('#ribbon-insert-status') : popup.querySelector('[role="status"]');
                        if (!fixedAndClamped(popup) || (requireFeedback && !message?.textContent.trim()) || JSON.stringify(inputs()) !== invalid || !unchanged()) return false;
                        if (tool !== 'link') {
                            const field = popup.querySelector('[aria-invalid="true"]');
                            if (!field || document.activeElement !== field) return false;
                            const bounds = popup.getBoundingClientRect(), rect = field.getBoundingClientRect();
                            if (rect.top < bounds.top - 1 || rect.bottom > bounds.bottom + 1) return false;
                        }
                        return true;
                    },
                    prepareSearch() {
                        queryKeyDowns = 0; enterKeyDowns = 0; enterTrusted = false; enterKeyKnown = false; enterPrevented = false; enterScrollBefore = 0;
                        const popup = surface();
                        const query = popup.querySelector('input[data-title="editor.find"]');
                        query.value = 'RUNTIME_POPUP_TOKEN';
                        popup.querySelector('input[data-title="editor.replaceWith"]').value = 'synthetic replacement retained';
                        query.dispatchEvent(new Event('input', { bubbles: true }));
                        query.focus({ preventScroll: true });
                        paper.scrollTop = paper.scrollHeight;
                        searchBottom = paper.scrollTop;
                        return searchBottom > 100;
                    },
                    queryRetained(replace = false) {
                        const popup = surface();
                        const query = popup.querySelector('input[data-title="editor.find"]');
                        const replacement = popup.querySelector('input[data-title="editor.replaceWith"]');
                        return visible(popup) && query.value === 'RUNTIME_POPUP_TOKEN' && replacement.value === 'synthetic replacement retained' && document.activeElement === (replace ? replacement : query) && contentUnchanged();
                    },
                    enterObserved() { return enterKeyDowns > 0 && enterTrusted && enterKeyKnown; },
                    searchNavigated() { return this.queryRetained() && paper.scrollTop < searchBottom - 20; },
                    insertTable() {
                        if (tool !== 'table') return false;
                        const popup = surface();
                        popup.querySelector('[data-title="editor.table.rows"]').value = '2';
                        popup.querySelector('[data-title="editor.table.columns"]').value = '3';
                        popup.querySelector('[data-title="editor.table.withHeader"]').checked = true;
                        popup.querySelector('button[data-title="editor.table.insert"]').click();
                        return true;
                    },
                    inserted() { return closed() && document.activeElement === editor && !contentUnchanged() && !!editor.querySelector('table'); },
                    undone() { return document.activeElement === editor && contentUnchanged(); },
                    lowLayoutViewport() { return innerWidth >= 616 && innerHeight >= 200 && innerHeight <= 440; },
                    footerReachable() {
                        if (tool !== 'layout' || !this.lowLayoutViewport() || !this.opened()) return false;
                        const popup = surface(), apply = popup.querySelector('button[data-title="editor.pageLayout.apply"]');
                        if (popup.getBoundingClientRect().width < 590) return false;
                        popup.scrollTop = popup.scrollHeight;
                        apply.focus({ preventScroll: true });
                        const bounds = popup.getBoundingClientRect(), rect = apply.getBoundingClientRect();
                        return document.activeElement === apply && rect.top >= bounds.top && rect.bottom <= bounds.bottom && unchanged();
                    },
                    beginPending(mode, pageId, sessionId) {
                        if (tool !== 'find' || !closed() || !this.focusEditor()) return false;
                        const before = window.studyDesk.snapshot();
                        const oldQuery = document.querySelector('#ribbon-find input[data-title="editor.find"]');
                        const oldReplacement = document.querySelector('#ribbon-find input[data-title="editor.replaceWith"]');
                        // Deliberately use the real DOM key handler in one stack, not a native-key default assertion.
                        document.dispatchEvent(new KeyboardEvent('keydown', { key: 'f', ctrlKey: true, bubbles: true, cancelable: true }));
                        if (mode === 'readonly') window.studyDesk.setReadOnly(true);
                        else if (mode === 'clear') window.studyDesk.clear();
                        else if (mode === 'load') window.studyDesk.load({ pageId, sessionId, contentJson: JSON.stringify(JSON.parse(before).content) });
                        else return false;
                        pendingCheck = { mode, before, pageId, sessionId, oldQuery, oldReplacement, settled: false };
                        probeFrame = requestAnimationFrame(() => {
                            probeFrame = requestAnimationFrame(() => { probeFrame = null; pendingCheck.settled = true; });
                        });
                        return true;
                    },
                    pendingCancelled() {
                        if (!pendingCheck?.settled || visible(document.getElementById('ribbon-find')) || document.activeElement === trigger || document.activeElement === pendingCheck.oldQuery || document.activeElement === pendingCheck.oldReplacement) return false;
                        const after = window.studyDesk.snapshot();
                        if (pendingCheck.mode === 'readonly') return after === pendingCheck.before;
                        if (pendingCheck.mode === 'clear') return after === null;
                        const snapshot = JSON.parse(after), before = JSON.parse(pendingCheck.before);
                        return snapshot.pageId === pendingCheck.pageId && snapshot.sessionId === pendingCheck.sessionId && snapshot.sequence === 0 && JSON.stringify(snapshot.content) === JSON.stringify(before.content);
                    },
                    overflowing() {
                        const groups = trigger.closest('.ribbon-groups');
                        const bounds = groups.getBoundingClientRect(), rect = trigger.getBoundingClientRect();
                        return groups.scrollWidth > groups.clientWidth + 100 && groups.scrollLeft === 0 && rect.left >= bounds.right;
                    },
                    focusEditor() { editor.focus({ preventScroll: true }); return document.activeElement === editor; },
                    diagnostics() {
                        const popup = document.getElementById('ribbon-find');
                        const replacement = popup.querySelector('input[data-title="editor.replaceWith"]');
                        const match = popup.querySelector('[role="status"]')?.textContent.match(/[0-9]+/u);
                        const selection = document.getSelection();
                        const count = match ? Number(match[0]) : -1;
                        let snapshotUnchanged = false;
                        try { snapshotUnchanged = contentUnchanged(); } catch { /* An intentionally cleared renderer has no snapshot. */ }
                        return {
                            available: true,
                            popupVisible: visible(popup),
                            queryFocus: document.activeElement === queryInput,
                            replacementFocus: document.activeElement === replacement,
                            editorFocus: document.activeElement === editor,
                            queryRetained: queryInput.value === 'RUNTIME_POPUP_TOKEN',
                            replacementRetained: replacement.value === 'synthetic replacement retained',
                            snapshotUnchanged,
                            queryKeyDowns,
                            enterSeen: enterKeyDowns > 0,
                            enterKeyDowns,
                            enterTrusted,
                            enterKeyKnown,
                            enterPrevented,
                            matchCount: Number.isFinite(count) ? count : -1,
                            searchScrollBefore: Number.isFinite(searchBottom) ? searchBottom : -1,
                            enterScrollBefore: Number.isFinite(enterScrollBefore) ? enterScrollBefore : -1,
                            paperScrollAfter: Number.isFinite(paper.scrollTop) ? paper.scrollTop : -1,
                            paperScrollHeight: paper.scrollHeight,
                            paperViewportHeight: paper.clientHeight,
                            domSelectionAnchorInsideEditor: !!selection?.anchorNode && editor.contains(selection.anchorNode),
                            domSelectionFocusInsideEditor: !!selection?.focusNode && editor.contains(selection.focusNode),
                        };
                    },
                    cleanup() {
                        queryInput.removeEventListener('keydown', observeQueryKey, true);
                        if (probeFrame !== null) cancelAnimationFrame(probeFrame);
                        if (originalStyle === null) toolbar.removeAttribute('style'); else toolbar.setAttribute('style', originalStyle);
                        delete window.__studyDeskRuntimePopupProbe;
                        return true;
                    },
                };
                return true;
            })()
            """;
        Guid fixtureId = Guid.NewGuid();
        string document = JsonSerializer.Serialize(new
        {
            type = "doc",
            attrs = new { pageFormat = "a4", pageOrientation = "portrait", pageMarginMm = 20 },
            content = Enumerable.Range(1, 45).Select(index => new
            {
                type = "paragraph",
                attrs = new { textAlign = (string?)null, lineHeight = (double?)null },
                content = new[] { new { type = "text", text = (index == 1 ? "RUNTIME_POPUP_TOKEN " : string.Empty) + string.Join(' ', Enumerable.Repeat("Synthetic popup geometry and search content.", 12)) } },
            }),
        });
        MethodInfo navigate = typeof(MainWindow).GetMethod("NavigateToPageAsync", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("The synthetic popup navigation method is unavailable.");
        MethodInfo open = typeof(MainWindow).GetMethod("OpenPageAsync", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("The synthetic popup load method is unavailable.");
        FieldInfo received = typeof(MainWindow).GetField("receivedBridgeEvents", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("The synthetic popup bridge counter is unavailable.");
        System.Windows.Threading.DispatcherTimer timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow).GetField("autosave", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        bool timerWasEnabled = timer.IsEnabled;
        bool originalEditing = (bool)(typeof(MainWindow).GetField("editing", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window) ?? false);
        double browserWidth = browser.Width, browserHeight = browser.Height;
        bool fixtureInstalled = false;
        ExceptionDispatchInfo? primaryFailure = null;
        ExceptionDispatchInfo? cleanupFailure = null;
        try
        {
            timer.Stop();
            checkpoint("popup-synthetic-note");
            await storage.SavePageAsync(fixtureId, original.SpaceId, null, "Synthetic popup runtime note", document, cancellationToken);
            PageDto fixturePage = await storage.GetPageAsync(fixtureId, cancellationToken)
                ?? throw new InvalidOperationException("The synthetic popup note is unavailable.");
            await NavigateAsync(fixturePage, cancellationToken);
            // Navigation deliberately opens a read view; explicitly enable the known synthetic note after its save barrier.
            await ReloadFixtureAsync();
            timer.Stop();
            await ActAsync(fixture);
            fixtureInstalled = true;
            string[] languages = ["it", "en"];
            string[] tools = ["case", "table", "cover", "link", "find", "layout"];
            bool[] replaceModes = [false, true];
            foreach (string language in languages)
            {
                await SetLanguageAsync(language);
                foreach (string tool in tools)
                {
                    checkpoint("popup-" + tool + "-" + language);
                    string key = JsonSerializer.Serialize(tool);
                    await ActAsync("window." + probeName + ".prepare(" + key + ")");
                    await RequireAsync("window." + probeName + ".capture()");
                    int bridgeBefore = ReadBridgeCounter();
                    await ActAsync("window." + probeName + ".open()");
                    await RequireAsync("window." + probeName + ".opened()");
                    if (tool is "table" or "layout" or "link")
                    {
                        checkpoint("popup-invalid-" + tool + "-" + language);
                        await ActAsync("window." + probeName + ".invalidate()");
                        // Locale refresh must not rewrite rejected field strings or reset a checkbox.
                        await SetLanguageAsync(language == "it" ? "en" : "it");
                        // Translation may legitimately reflow the narrow ribbon; rebase only after locale and stable layout.
                        await ActAsync("window." + probeName + ".resetCapture()");
                        await RequireAsync("window." + probeName + ".capture()");
                        await RequireAsync("window." + probeName + ".invalidRetained(" + (tool == "link" ? "false" : "true") + ")");
                        await SetLanguageAsync(language);
                        await ActAsync("window." + probeName + ".resetCapture()");
                        await RequireAsync("window." + probeName + ".capture()");
                        await RequireAsync("window." + probeName + ".invalidRetained(" + (tool == "link" ? "false" : "true") + ")");
                    }
                    if (tool == "find")
                    {
                        checkpoint("popup-find-prepare-" + language);
                        await ActAsync("window." + probeName + ".prepareSearch()");
                        checkpoint("popup-find-query-" + language);
                        await RequireAsync("window." + probeName + ".queryRetained()");
                        checkpoint("popup-find-enter-" + language);
                        SendKey(0x0D);
                        await RequireAsync("window." + probeName + ".enterObserved()");
                        checkpoint("popup-find-result-scroll-" + language);
                        await RequireAsync("window." + probeName + ".searchNavigated()");
                        checkpoint("popup-find-result-stable-" + language);
                        await RequireAsync("window." + probeName + ".capture()");
                    }
                    SendKey(0x1B);
                    await RequireAsync("window." + probeName + ".escaped()");
                    if (ReadBridgeCounter() != bridgeBefore)
                    {
                        throw new InvalidOperationException("A view-only popup emitted a native editor message.");
                    }
                }
                foreach (bool replace in replaceModes)
                {
                    checkpoint(replace ? "popup-overflow-control-h-" + language : "popup-overflow-control-f-" + language);
                    await ActAsync("window." + probeName + ".prepare('find', false)");
                    await ActAsync("window." + probeName + ".overflowing()");
                    await ActAsync("window." + probeName + ".focusEditor()");
                    await RequireAsync("window." + probeName + ".capture()");
                    SendKey(replace ? 0x48 : 0x46, control: true);
                    await RequireAsync("window." + probeName + ".opened() && window." + probeName + ".queryRetained(" + (replace ? "true" : "false") + ")");
                    // A second renderer round trip observes the state after opening scroll events and a frame.
                    await Task.Delay(100, cancellationToken);
                    await ActAsync("window." + probeName + ".opened() && window." + probeName + ".queryRetained(" + (replace ? "true" : "false") + ")");
                    SendKey(0x1B);
                    await RequireAsync("window." + probeName + ".escaped()");
                }
            }
            checkpoint("popup-english-low-viewport-layout");
            browser.Width = 800;
            browser.Height = 420;
            try
            {
                await SetLanguageAsync("en");
                await RequireAsync("window." + probeName + ".lowLayoutViewport()");
                await ActAsync("window." + probeName + ".prepare('layout')");
                await RequireAsync("window." + probeName + ".capture()");
                await ActAsync("window." + probeName + ".open()");
                await RequireAsync("window." + probeName + ".opened()");
                await ActAsync("window." + probeName + ".footerReachable()");
                SendKey(0x1B);
                await RequireAsync("window." + probeName + ".escaped()");
            }
            finally
            {
                CaptureCleanup(() => browser.Width = browserWidth);
                CaptureCleanup(() => browser.Height = browserHeight);
            }
            cleanupFailure?.Throw();
            checkpoint("popup-retained-table-and-single-undo");
            await ActAsync("window." + probeName + ".prepare('table')");
            await RequireAsync("window." + probeName + ".capture()");
            await ActAsync("window." + probeName + ".open()");
            await RequireAsync("window." + probeName + ".opened()");
            await ActAsync("window." + probeName + ".insertTable()");
            await RequireAsync("window." + probeName + ".inserted()");
            SendKey(0x5A, control: true);
            await RequireAsync("window." + probeName + ".undone()");
            // Reload only after actual Undo restored the complete fixture, giving each cancellation a fresh native session.
            await ReloadFixtureAsync();
            string[] pendingModes = ["readonly", "clear", "load"];
            foreach (string mode in pendingModes)
            {
                checkpoint("popup-pending-cancel-" + mode);
                await ActAsync("window." + probeName + ".prepare('find', false)");
                await RequireAsync("window." + probeName + ".capture()");
                int bridgeBefore = ReadBridgeCounter();
                try
                {
                    await ActAsync("window." + probeName + ".beginPending(" + JsonSerializer.Serialize(mode) + "," + JsonSerializer.Serialize(Guid.NewGuid().ToString("D")) + "," + JsonSerializer.Serialize(Guid.NewGuid().ToString("N")) + ")");
                    await RequireAsync("window." + probeName + ".pendingCancelled()");
                    if (ReadBridgeCounter() != bridgeBefore)
                    {
                        throw new InvalidOperationException("Cancelling a pending search emitted a native editor message.");
                    }
                }
                finally
                {
                    // Clear/load deliberately test renderer context replacement; restore through the native loader, not a fake editor.
                    await CaptureCleanupAsync(ReloadFixtureAsync);
                }
                cleanupFailure?.Throw();
            }
        }
        catch (Exception error)
        {
            primaryFailure = ExceptionDispatchInfo.Capture(error);
            await CapturePopupDiagnosticsAsync();
        }
        finally
        {
            // Cleanup never changes the stage or masks an earlier assertion; every presentation restore is attempted.
            if (primaryFailure is null && cleanupFailure is null)
            {
                CaptureCleanup(() => checkpoint("popup-cleanup"));
            }
            await CaptureCleanupAsync(RestoreFixtureAsync);
            CaptureCleanup(() => browser.Width = browserWidth);
            CaptureCleanup(() => browser.Height = browserHeight);
            CaptureCleanup(() =>
            {
                if (timerWasEnabled)
                {
                    timer.Start();
                }
                else
                {
                    timer.Stop();
                }
            });
        }
        primaryFailure?.Throw();
        cleanupFailure?.Throw();
        return true;

        // A failed probe samples only explicit booleans/numbers before outer cleanup; diagnostics never replace its exception or stage.
        async Task CapturePopupDiagnosticsAsync()
        {
            try
            {
                JavascriptResponse response = await browser.EvaluateScriptAsync("window." + probeName + "?.diagnostics()")
                    .WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
                recordDiagnostics(response.Success && response.Result is not null ? response.Result : new { available = false });
            }
            catch (Exception)
            {
                recordDiagnostics(new { available = false });
            }
        }

        // All cleanup assertions live outside finally clauses and remain mandatory for a successful result.
        async Task RestoreFixtureAsync()
        {
            if (fixtureInstalled)
            {
                await CaptureCleanupAsync(RemoveRendererFixtureAsync);
            }
            await CaptureCleanupAsync(RestoreLanguageAsync);
            await CaptureCleanupAsync(RestoreOriginalNoteAsync);
        }

        async Task RemoveRendererFixtureAsync()
        {
            SendKey(0x1B);
            JavascriptResponse cleanup = await browser.EvaluateScriptAsync("window." + probeName + "?.cleanup()")
                .WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            if (!cleanup.Success || cleanup.Result is not true)
            {
                throw new InvalidOperationException("The synthetic popup fixture did not clean up.");
            }
        }

        async Task RestoreLanguageAsync()
        {
            string language = JsonSerializer.Serialize(Localization.LocalizationService.Instance.CurrentLanguage);
            string dictionary = JsonSerializer.Serialize(Localization.LocalizationService.Instance.Translations);
            JavascriptResponse locale = await browser.EvaluateScriptAsync("window.studyDesk.setLanguage(" + language + "," + dictionary + ")")
                .WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            if (!locale.Success)
            {
                throw new InvalidOperationException("The synthetic popup language did not restore.");
            }
        }

        async Task RestoreOriginalNoteAsync()
        {
            PageDto restored = await storage.GetPageAsync(original.Id, CancellationToken.None)
                ?? throw new InvalidOperationException("The original synthetic note is unavailable.");
            await NavigateAsync(restored, CancellationToken.None);
            // Restore the caller's edit/read mode, not the read-only default selected by navigation.
            await ((Task)(open.Invoke(window, [restored, originalEditing]) ?? throw new InvalidOperationException("The original synthetic edit mode did not restore.")))
                .WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            PageDto retained = await storage.GetPageAsync(fixtureId, CancellationToken.None)
                ?? throw new InvalidOperationException("The synthetic popup row disappeared.");
            if (retained.ContentJson != document)
            {
                throw new InvalidOperationException("A popup check changed the persisted synthetic note.");
            }
        }

        // Record cleanup faults without throwing from finally or replacing a primary failure and its original stack.
        async Task CaptureCleanupAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception error)
            {
                cleanupFailure ??= ExceptionDispatchInfo.Capture(error);
            }
        }

        void CaptureCleanup(Action action)
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                cleanupFailure ??= ExceptionDispatchInfo.Capture(error);
            }
        }

        // Route through the ordinary native save-before-navigation pipeline, including its body CAS baseline.
        async Task NavigateAsync(PageDto page, CancellationToken token)
        {
            await ((Task)(navigate.Invoke(window, [page]) ?? throw new InvalidOperationException("The synthetic popup navigation did not start.")))
                .WaitAsync(TimeSpan.FromSeconds(5), token);
        }

        async Task ReloadFixtureAsync()
        {
            PageDto page = await storage.GetPageAsync(fixtureId, CancellationToken.None)
                ?? throw new InvalidOperationException("The synthetic popup reload row is unavailable.");
            await ((Task)(open.Invoke(window, [page, true]) ?? throw new InvalidOperationException("The synthetic popup reload did not start.")))
                .WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            timer.Stop();
        }

        int ReadBridgeCounter() => (int)(received.GetValue(window)
            ?? throw new InvalidOperationException("The synthetic popup bridge counter is unavailable."));

        // Only this test process and the embedded renderer receive these key events; no Windows input is sent.
        void SendKey(int code, bool control = false)
        {
            // These are the current browser wrappers owned by the WPF control, not new browser instances.
            IBrowser nativeBrowser = browser.GetBrowser();
            IBrowserHost host = nativeBrowser.GetHost();
            host.SendFocusEvent(true);
            if (control)
            {
                host.SendKeyEvent(new KeyEvent { Type = KeyEventType.RawKeyDown, WindowsKeyCode = 0x11, Modifiers = CefEventFlags.ControlDown });
            }
            host.SendKeyEvent(new KeyEvent { Type = KeyEventType.RawKeyDown, WindowsKeyCode = code, Modifiers = control ? CefEventFlags.ControlDown : CefEventFlags.None });
            host.SendKeyEvent(new KeyEvent { Type = KeyEventType.KeyUp, WindowsKeyCode = code, Modifiers = control ? CefEventFlags.ControlDown : CefEventFlags.None });
            if (control)
            {
                host.SendKeyEvent(new KeyEvent { Type = KeyEventType.KeyUp, WindowsKeyCode = 0x11, Modifiers = CefEventFlags.None });
            }
        }

        // Use the exact embedded catalogs via the existing public language bridge, without changing user preferences.
        async Task SetLanguageAsync(string language)
        {
            using Stream catalog = typeof(MainWindow).Assembly.GetManifestResourceStream("StudyDesk.Desktop.Localization." + language + ".json")
                ?? throw new InvalidOperationException("A synthetic popup language catalog is unavailable.");
            using JsonDocument dictionary = await JsonDocument.ParseAsync(catalog, cancellationToken: cancellationToken);
            string script = "(() => { window.studyDesk.setLanguage(" + JsonSerializer.Serialize(language) + "," + dictionary.RootElement.GetRawText() + "); return document.documentElement.lang === " + JsonSerializer.Serialize(language) + "; })()";
            await ActAsync(script);
        }

        // Actions run once; only side-effect-free assertions and the fixture's layout sampling are polled.
        async Task ActAsync(string script)
        {
            JavascriptResponse response = await browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            if (!response.Success || response.Result is not true)
            {
                throw new InvalidOperationException("The synthetic popup action or assertion failed.");
            }
        }

        async Task RequireAsync(string script)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (true)
            {
                JavascriptResponse response = await browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(5), deadline.Token);
                if (!response.Success || response.Result is not bool)
                {
                    throw new InvalidOperationException("The synthetic popup assertion could not execute.");
                }
                if (response.Result is true)
                {
                    return;
                }
                await Task.Delay(50, deadline.Token);
            }
        }
    }


    /// <summary>Exercises Home and all-notes commands against real records without mutating note contents.</summary>
    private static async Task<bool> VerifyHomeNavigationAsync(MainWindow window, SqliteLocalWorkspaceStore storage,
        MethodInfo open, Guid pageId, CancellationToken cancellationToken)
    {
        PageDto before = await storage.GetPageAsync(pageId, cancellationToken) ?? throw new InvalidOperationException("The synthetic navigation note is unavailable.");
        FrameworkElement home = (FrameworkElement)window.FindName("HomeWorkspace");
        Grid library = (Grid)window.FindName("LibraryWorkspace");
        Grid document = (Grid)window.FindName("DocumentWorkspace");
        FieldInfo busy = typeof(MainWindow).GetField("busy", BindingFlags.NonPublic | BindingFlags.Instance)!;
        FieldInfo navigating = typeof(MainWindow).GetField("navigating", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ((Button)window.FindName("HomeNavigationButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitAsync(() => home.Visibility == Visibility.Visible && !(bool)busy.GetValue(window)!);
        IReadOnlyList<SpaceDto> spaces = await storage.GetSpacesAsync(cancellationToken);
        int expectedNotes = 0;
        foreach (SpaceDto space in spaces.Where(value => !value.IsTrashed))
        {
            expectedNotes += (await storage.GetPagesAsync(space.Id, cancellationToken)).Count(value => !value.IsTrashed);
        }
        if (((TextBlock)window.FindName("DashboardNotesCount")).Text != expectedNotes.ToString(Localization.LocalizationService.Instance.Culture))
        {
            throw new InvalidOperationException("Home did not display the actual local note count.");
        }
        ((Button)window.FindName("AllNotesNavigationButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitAsync(() => library.Visibility == Visibility.Visible && !(bool)busy.GetValue(window)!);
        ListBox notes = (ListBox)window.FindName("LibraryPageList");
        notes.SelectedItem = notes.Items.OfType<DashboardPageRow>().Single(row => row.Page.Id == pageId);
        await WaitAsync(() => document.Visibility == Visibility.Visible && !(bool)busy.GetValue(window)! && !(bool)navigating.GetValue(window)!);
        PageDto after = await storage.GetPageAsync(pageId, cancellationToken) ?? throw new InvalidOperationException("The synthetic navigation note disappeared.");
        if (before.ContentJson != after.ContentJson || before.StudyDataJson != after.StudyDataJson)
        {
            throw new InvalidOperationException("Home navigation changed saved note contents.");
        }
        await ((Task)open.Invoke(window, [after, true])!).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        return true;

        // Poll actual native state; no live keyboard or pointer input is sent.
        async Task WaitAsync(Func<bool> complete)
        {
            while (!complete())
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(50, cancellationToken);
            }
        }
    }

    /// <summary>Checks selection consistency when changing notes before the ordinary autosave timer can fire.</summary>
    private static async Task<bool> VerifyDirtyNavigationAsync(MainWindow window, ChromiumWebBrowser browser,
        SqliteLocalWorkspaceStore storage, MethodInfo open, Guid pageId, CancellationToken cancellationToken)
    {
        MethodInfo reload = typeof(MainWindow).GetMethod("ReloadPagesAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await ((Task)reload.Invoke(window, null)!).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        System.Windows.Threading.DispatcherTimer timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow).GetField("autosave", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        ListBox list = (ListBox)window.FindName("PageList");
        FieldInfo current = typeof(MainWindow).GetField("current", BindingFlags.NonPublic | BindingFlags.Instance)!;
        FieldInfo navigating = typeof(MainWindow).GetField("navigating", BindingFlags.NonPublic | BindingFlags.Instance)!;
        timer.Stop();
        try
        {
            const string image = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
            JavascriptResponse edit = await browser.EvaluateScriptAsync("window.studyDesk.insertImage(" + JsonSerializer.Serialize(image) + ")").WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            if (!edit.Success)
            {
                throw new InvalidOperationException("The synthetic dirty-navigation edit failed.");
            }

            PageDto target = list.Items.OfType<PageDto>().First(page => page.Id != pageId);
            list.SelectedItem = target;
            await WaitForPageAsync(target.Id);
            if (list.SelectedItem is not PageDto selected || selected.Id != target.Id)
            {
                throw new InvalidOperationException("The library selection disagrees with the opened note after saving its predecessor.");
            }
            PageDto saved = await storage.GetPageAsync(pageId, cancellationToken) ?? throw new InvalidOperationException("The preceding note disappeared.");
            if (!saved.ContentJson.Contains("data:image/png;base64,", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Navigation did not save the preceding editor change.");
            }
            list.SelectedItem = list.Items.OfType<PageDto>().Single(page => page.Id == pageId);
            await WaitForPageAsync(pageId);
            if (list.SelectedItem is not PageDto reopened || reopened.Id != pageId)
            {
                throw new InvalidOperationException("The preceding note could not be selected again.");
            }
            JavascriptResponse snapshot = await browser.EvaluateScriptAsync("window.studyDesk.snapshot()").WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            bool retained = snapshot.Success && snapshot.Result is string body && body.Contains("data:image/png;base64,", StringComparison.Ordinal);
            await ((Task)open.Invoke(window, [await storage.GetPageAsync(pageId, cancellationToken), true])!).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            return retained;
        }
        finally
        {
            timer.Start();
        }

        // Observes completed native navigation without sending keyboard or mouse input.
        async Task WaitForPageAsync(Guid id)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (current.GetValue(window) is not PageDto page || page.Id != id || (bool)navigating.GetValue(window)!)
            {
                await Task.Delay(30, deadline.Token);
            }
        }
    }

    /// <summary>Proves native filtering neither saves nor replaces an open document or its independent metadata base.</summary>
    private static async Task<bool> VerifyLibrarySearchAsync(MainWindow window, SqliteLocalWorkspaceStore storage,
        Guid pageId, CancellationToken cancellationToken)
    {
        MethodInfo save = typeof(MainWindow).GetMethod("SaveCurrentAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await ((Task)save.Invoke(window, [true, true])!).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        System.Windows.Threading.DispatcherTimer timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow).GetField("autosave", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        timer.Stop();
        TextBox search = (TextBox)window.FindName("LibrarySearchBox");
        ListBox list = (ListBox)window.FindName("PageList");
        FieldInfo current = typeof(MainWindow).GetField("current", BindingFlags.NonPublic | BindingFlags.Instance)!;
        FieldInfo metadataBase = typeof(MainWindow).GetField("studyBaseJson", BindingFlags.NonPublic | BindingFlags.Instance)!;
        object? originalPage = current.GetValue(window);
        object? originalBase = metadataBase.GetValue(window);
        PageDto saved = await storage.GetPageAsync(pageId, cancellationToken) ?? throw new InvalidOperationException("The synthetic search page is unavailable.");
        int total = ((PageDto[])typeof(MainWindow).GetField("libraryPages", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!).Length;
        try
        {
            search.Text = "no-match-" + Guid.NewGuid().ToString("N");
            await WaitForAsync(() => list.Items.Count == 0);
            if (!ReferenceEquals(originalPage, current.GetValue(window)) || !Equals(originalBase, metadataBase.GetValue(window)))
            {
                throw new InvalidOperationException("Filtering replaced the open document or its metadata base.");
            }
            search.Text = "revised source";
            await WaitForAsync(() => list.Items.Count == 1 && list.Items[0] is PageDto hit && hit.Id == pageId);
            search.Clear();
            await WaitForAsync(() => list.Items.Count == total);
            PageDto after = await storage.GetPageAsync(pageId, cancellationToken) ?? throw new InvalidOperationException("The synthetic search page disappeared.");
            return ReferenceEquals(originalPage, current.GetValue(window)) && Equals(originalBase, metadataBase.GetValue(window))
                && after.Version == saved.Version && after.ContentJson == saved.ContentJson && after.StudyDataJson == saved.StudyDataJson;
        }
        finally
        {
            search.Clear();
            timer.Start();
        }

        // Waits only for the debounced native filter; no keyboard, focus change or document flush is sent.
        async Task WaitForAsync(Func<bool> ready)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (!ready())
            {
                await Task.Delay(50, deadline.Token);
            }
        }
    }

    /// <summary>Uses native fields and source-form save handlers without live keyboard, clipboard or browser navigation.</summary>
    private static async Task<bool> VerifyStudyWorkflowAsync(MainWindow window, SqliteLocalWorkspaceStore storage,
        MethodInfo open, Guid pageId, Action<string> checkpoint, CancellationToken cancellationToken)
    {
        checkpoint("study-progress-autosave");
        TabControl sections = (TabControl)window.FindName("Sections");
        sections.SelectedItem = window.FindName("ProgressTab");
        Slider percent = (Slider)window.FindName("ProgressSlider");
        ComboBox status = (ComboBox)window.FindName("ProgressStatusPicker");
        StudyDateInput date = (StudyDateInput)window.FindName("NextReviewPicker");
        percent.Value = 37;
        status.SelectedItem = status.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, "to_review"));
        date.Text = new DateOnly(2030, 12, 31).ToString("d", Localization.LocalizationService.Instance.Culture);
        await WaitForStudyAsync(value => value.Progress.Percent == 37 && value.Progress.Status == "to_review" && value.Progress.NextReviewDate == new DateOnly(2030, 12, 31));
        checkpoint("study-reviewed-save");
        ((Button)window.FindName("MarkReviewedButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForStudyAsync(value => value.Progress.LastReviewedAt.HasValue);
        checkpoint("study-invalid-date-preservation");
        date.Text = "30/02/2030";
        percent.Value = 48;
        bool invalidDateRejected = false;
        try
        {
            await SaveAsync();
        }
        catch (InvalidOperationException)
        {
            invalidDateRejected = true;
        }
        if (!invalidDateRejected || date.Text != "30/02/2030" || percent.Value != 48)
        {
            throw new InvalidOperationException("An invalid review date or its surrounding native draft was not preserved.");
        }
        checkpoint("study-valid-date-save");
        date.Text = new DateOnly(2030, 12, 31).ToString("d", Localization.LocalizationService.Instance.Culture);
        await SaveAsync();
        sections.SelectedItem = window.FindName("SourcesTab");
        PageStudyDataDto context = await ReadStudyAsync();
        checkpoint("study-source-create");
        PageSourceDto created = EditForm(context, null, "Synthetic source", checkInvalidDate: true);
        await InvokeAsync("ApplyApprovedSourceAsync", [created]);
        checkpoint("study-source-edit");
        PageSourceDto edited = EditForm(await ReadStudyAsync(), created, "Synthetic revised source", checkInvalidDate: false);
        await InvokeAsync("ApplyApprovedSourceAsync", [edited]);
        checkpoint("study-source-remove");
        PageSourceDto removed = EditForm(await ReadStudyAsync(), null, "Synthetic removable source", checkInvalidDate: false);
        await InvokeAsync("ApplyApprovedSourceAsync", [removed]);
        await InvokeAsync("RemoveApprovedSourceAsync", [removed.Id]);
        checkpoint("study-source-roundtrip");
        PageStudyDataDto sources = await ReadStudyAsync();
        if (sources.Sources.Count != 1 || sources.Sources[0].Id != created.Id || sources.Sources[0].Title != "Synthetic revised source"
            || sources.Sources[0].AccessedOn != new DateOnly(2030, 12, 31))
        {
            throw new InvalidOperationException("Native source create/edit/remove did not preserve its approved fields.");
        }
        checkpoint("study-language-roundtrip");
        ComboBox language = (ComboBox)window.FindName("LanguagePicker");
        string targetLanguage = Localization.LocalizationService.Instance.CurrentLanguage == "it" ? "en" : "it";
        language.SelectedItem = language.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, targetLanguage));
        await SaveAsync();
        if (percent.Value != 48 || !date.TryGetDate(out DateOnly? dateAfterLanguage) || dateAfterLanguage != new DateOnly(2030, 12, 31))
        {
            throw new InvalidOperationException("Changing the UI language replaced native study fields.");
        }
        checkpoint("study-navigation-flush");
        percent.Value = 57;
        PageDto[] pages = (await storage.GetPagesAsync((await storage.GetPageAsync(pageId, cancellationToken))!.SpaceId, cancellationToken)).ToArray();
        PageDto other = pages.First(page => page.Id != pageId);
        await InvokeAsync("NavigateToPageAsync", [other]);
        PageStudyDataDto savedOnNavigation = await ReadStudyAsync();
        if (savedOnNavigation.Progress.Percent != 57)
        {
            throw new InvalidOperationException("Navigation did not flush the native study draft.");
        }

        checkpoint("study-reopen");
        PageDto restored = await storage.GetPageAsync(pageId, cancellationToken) ?? throw new InvalidOperationException("The synthetic note disappeared.");
        await ((Task)open.Invoke(window, [restored, true])!).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        return ((Slider)window.FindName("ProgressSlider")).Value == 57 && ((ListBox)window.FindName("SourcesList")).Items.Count == 1;

        // Executes the same native persistence helpers used after an approved modal/confirmation.
        async Task InvokeAsync(string name, object?[] arguments)
        {
            MethodInfo method = typeof(MainWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new InvalidOperationException("The native study action is unavailable.");
            await ((Task)method.Invoke(window, arguments)!).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }

        // Uses the real body/metadata gate and requires a valid current raw date, without a focus-change shortcut.
        Task SaveAsync() => InvokeAsync("SaveCurrentAsync", [true, true]);

        // Rereads the actual durable row rather than trusting a label or an in-memory DTO.
        async Task<PageStudyDataDto> ReadStudyAsync()
        {
            PageDto saved = await storage.GetPageAsync(pageId, cancellationToken) ?? throw new InvalidOperationException("The synthetic study row is unavailable.");
            return StudyDataCodec.Deserialize(saved.StudyDataJson);
        }

        // Requires the normal autosave handler to complete its SQLite transaction.
        async Task WaitForStudyAsync(Func<PageStudyDataDto, bool> predicate)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (!predicate(await ReadStudyAsync()))
            {
                await Task.Delay(50, deadline.Token);
            }
        }

        // Opens the actual WPF source form offscreen and drives its native input/save handler, not physical input.
        PageSourceDto EditForm(PageStudyDataDto value, PageSourceDto? existing, string title, bool checkInvalidDate)
        {
            SourceDialog dialog = new(window, value, existing)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -16000,
                Top = -16000,
                ShowActivated = false,
                ShowInTaskbar = false,
            };
            Exception? formFailure = null;
            dialog.Loaded += FormLoaded;
            bool? accepted = dialog.ShowDialog();
            if (formFailure is not null || accepted != true || dialog.Value is not PageSourceDto result)
            {
                throw new InvalidOperationException("The synthetic native source form did not validate and save.", formFailure);
            }
            return result;

            // Keeps the invalid date visible, then saves a valid typed date without moving focus with Tab.
            void FormLoaded(object sender, RoutedEventArgs e)
            {
                try
                {
                    TextBox titleInput = (TextBox)typeof(SourceDialog).GetField("title", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(dialog)!;
                    TextBox urlInput = (TextBox)typeof(SourceDialog).GetField("url", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(dialog)!;
                    StudyDateInput accessed = (StudyDateInput)typeof(SourceDialog).GetField("accessed", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(dialog)!;
                    MethodInfo save = typeof(SourceDialog).GetMethod("SaveClicked", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    titleInput.Text = title;
                    urlInput.Text = "https://example.org/synthetic-reference";
                    if (checkInvalidDate)
                    {
                        accessed.Text = "30/02/2030";
                        save.Invoke(dialog, [dialog, new RoutedEventArgs()]);
                        if (dialog.Value is not null || accessed.Text != "30/02/2030")
                        {
                            throw new InvalidOperationException("An invalid source date was silently replaced or accepted.");
                        }
                    }
                    accessed.Text = new DateOnly(2030, 12, 31).ToString("d", Localization.LocalizationService.Instance.Culture);
                    save.Invoke(dialog, [dialog, new RoutedEventArgs()]);
                }
                catch (Exception error)
                {
                    formFailure = error;
                    dialog.DialogResult = false;
                }
            }
        }
    }

    /// <summary>Exercises real multi-sheet navigation and clear while preserving content and non-navigation scroll position.</summary>
    private static async Task<bool> VerifyDocumentScrollAsync(MainWindow window, ChromiumWebBrowser browser,
        SqliteLocalWorkspaceStore storage, MethodInfo open, PageDto shortPage, CancellationToken cancellationToken)
    {
        string paragraph = string.Join(' ', Enumerable.Repeat("Synthetic pagination content for the scroll regression.", 8));
        string longDocument = JsonSerializer.Serialize(new
        {
            type = "doc",
            content = Enumerable.Range(1, 45).Select(index => new
            {
                type = "paragraph",
                content = new[] { new { type = "text", text = index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ". " + paragraph } },
            }),
        });
        Guid longPageId = Guid.NewGuid();
        await storage.SavePageAsync(longPageId, shortPage.SpaceId, null, "Synthetic multi-sheet note", longDocument, cancellationToken);
        PageDto longPage = await storage.GetPageAsync(longPageId, cancellationToken)
            ?? throw new InvalidOperationException("The synthetic long note was not persisted.");
        const string scrollLongNote = """
            (() => {
                const viewport = document.getElementById('paper-scroll');
                if (document.getElementById('sheets').children.length < 3 || viewport.scrollHeight <= viewport.clientHeight) return false;
                viewport.scrollTop = viewport.scrollHeight;
                return viewport.scrollTop > 100;
            })()
            """;
        const string shortNoteAtTop = """
            (() => {
                const viewport = document.getElementById('paper-scroll');
                const paragraph = document.querySelector('.tiptap p');
                const snapshot = JSON.parse(window.studyDesk.snapshot());
                const top = paragraph.getBoundingClientRect().top;
                const bounds = viewport.getBoundingClientRect();
                return viewport.scrollTop === 0 && viewport.scrollLeft === 0 &&
                    snapshot.content.content[0].content[0].text === 'Synthetic short note remains visible.' &&
                    paragraph.textContent === 'Synthetic short note remains visible.' && top >= bounds.top && top < bounds.bottom;
            })()
            """;
        await OpenAsync(longPage);
        await RequireFlagAsync(scrollLongNote);
        string language = JsonSerializer.Serialize(Localization.LocalizationService.Instance.CurrentLanguage);
        string dictionary = JsonSerializer.Serialize(Localization.LocalizationService.Instance.Translations);
        await RequireFlagAsync("(() => { window.studyDesk.snapshot(); window.studyDesk.setLanguage(" + language + ", " + dictionary + "); return document.getElementById('paper-scroll').scrollTop > 100; })()");
        await OpenAsync(shortPage);
        await RequireFlagAsync(shortNoteAtTop);
        await OpenAsync(longPage);
        await RequireFlagAsync(scrollLongNote);
        await RequireFlagAsync("(() => { window.studyDesk.clear(); const viewport = document.getElementById('paper-scroll'); return viewport.scrollTop === 0 && viewport.scrollLeft === 0 && window.studyDesk.snapshot() === null; })()");
        await OpenAsync(shortPage);
        await RequireFlagAsync(shortNoteAtTop);
        return true;

        // Reuses the real native capture/save/load pipeline instead of bypassing the document bridge.
        async Task OpenAsync(PageDto page)
        {
            await ((Task)(open.Invoke(window, [page, true]) ?? throw new InvalidOperationException("The synthetic note did not open.")))
                .WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }

        // Waits for Chromium's actual layout frames, with a bounded failure even when a viewport never resets.
        async Task RequireFlagAsync(string script)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (true)
            {
                JavascriptResponse response = await browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(5), deadline.Token);
                if (!response.Success || response.Result is not bool flag)
                {
                    throw new InvalidOperationException("The synthetic document-scroll check could not run.");
                }
                if (flag)
                {
                    return;
                }
                await Task.Delay(50, deadline.Token);
            }
        }
    }

    /// <summary>Uses the production shared theme for the actual native controls without launching the application's normal entry point.</summary>
    private static void AddImplicitStyles(ResourceDictionary resources)
    {
        foreach ((Type type, string key) in new[]
        {
            (typeof(Button), "StudyDesk.SecondaryButton"), (typeof(TextBox), "StudyDesk.TextBox"),
            (typeof(ComboBox), "StudyDesk.ComboBox"), (typeof(CheckBox), "StudyDesk.CheckBox"),
            (typeof(TabControl), "StudyDesk.TabControl"), (typeof(TabItem), "StudyDesk.TabItem"),
            (typeof(ListBox), "StudyDesk.ListBox"), (typeof(ListBoxItem), "StudyDesk.ListBoxItem"),
        })
        {
            resources.Add(type, new Style(type, (Style)resources[key]));
        }
    }
}
