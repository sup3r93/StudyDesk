using System.IO;
using System.Reflection;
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
                    using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(60));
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
                    stage = "native-study-workflow";
                    studyMetadataVerified = await VerifyStudyWorkflowAsync(window, storage, open, pageId, value => stage = value, timeout.Token);
                    stage = "native-library-search";
                    librarySearchVerified = await VerifyLibrarySearchAsync(window, storage, pageId, timeout.Token);
                    stage = "dirty-note-navigation-selection";
                    navigationSelectionVerified = await VerifyDirtyNavigationAsync(window, browser, storage, open, pageId, timeout.Token);
                    stage = "home-and-library-navigation";
                    homeNavigationVerified = await VerifyHomeNavigationAsync(window, storage, open, pageId, timeout.Token);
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

                    stage = "close-and-reopen";
                    ((Slider)window.FindName("ProgressSlider")).Value = 68;
                    TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    window.Closed += OnClosed;
                    window.Close();
                    await closed.Task.WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
                    using SqliteLocalWorkspaceStore reopened = new(settings.DataDirectory);
                    PageDto? reopenedPage = await reopened.GetPageAsync(pageId, timeout.Token);
                    PageStudyDataDto? reopenedStudy = reopenedPage is null ? null : StudyDataCodec.Deserialize(reopenedPage.StudyDataJson);
                    reopenedVerified = reopenedPage?.ContentJson.Contains("data:image/png;base64,", StringComparison.Ordinal) == true
                        && reopenedStudy?.Progress.Percent == 68 && reopenedStudy.Progress.NextReviewDate == new DateOnly(2030, 12, 31)
                        && reopenedStudy.Progress.LastReviewedAt.HasValue && reopenedStudy.Sources.Count == 1
                        && reopenedStudy.Sources[0].Title == "Synthetic revised source";
                    result = reopenedVerified && emptyStatesVerified && itemNamesVerified && oversizedRejectedBeforeSubscriber && existingNotesPromptVerified && documentScrollVerified && studyMetadataVerified && librarySearchVerified && navigationSelectionVerified && homeNavigationVerified ? 0 : 1;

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

                    Console.WriteLine(JsonSerializer.Serialize(new { appLocalFxcAbsent = true, expectedRegistrationFailure = rejectRegistration, injectedRegistrarCalls = Volatile.Read(ref injectedRegistrarCalls), injectedRegistrarReturnedFalse = Volatile.Read(ref injectedRegistrarReturnedFalse) == 1, registrationRejectionVerified, firstLaunchReady, oversizedRejectedBeforeSubscriber, existingNotesPromptVerified, emptyStatesVerified, itemNamesVerified, documentScrollVerified, studyMetadataVerified, librarySearchVerified, navigationSelectionVerified, homeNavigationVerified, autosaveVerified, reopenedVerified, stage, failureType, diagnostics }));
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
        await ((Task)open.Invoke(window, [other, false])!).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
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
