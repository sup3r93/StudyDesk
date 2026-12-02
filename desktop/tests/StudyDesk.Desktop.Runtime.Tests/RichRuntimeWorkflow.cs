using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CefSharp;
using CefSharp.Internals;
using CefSharp.Wpf;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Storage;

namespace StudyDesk.Desktop.Runtime.Tests;

/// <summary>Future CI-only orchestration of the complete rich renderer; never executed during private preparation.</summary>
internal static class RichRuntimeWorkflow
{
    internal sealed record SavedCase(Guid Id, string Body, string Study);
    internal sealed record Result(IReadOnlyDictionary<string, bool> Flags, IReadOnlyList<SavedCase> Saved)
    {
        internal bool Complete => Flags.Count == 11 && Flags.Values.All(value => value);
    }

    internal static Task<Result> VerifyAsync(MainWindow window, ChromiumWebBrowser browser, SqliteLocalWorkspaceStore store,
        PageDto original, Action<string> stage, Action<object?> diagnostics, CancellationToken cancellationToken)
        => new Runner(window, browser, store, original, stage, diagnostics).RunAsync(cancellationToken);

    internal static async Task<bool> VerifyClosedArchiveAsync(SqliteLocalWorkspaceStore store, Result result, CancellationToken cancellationToken)
    {
        if (!result.Complete || result.Saved.Count != 3)
        {
            return false;
        }
        foreach (SavedCase expected in result.Saved)
        {
            PageDto actual = await store.GetPageAsync(expected.Id, cancellationToken)
                ?? throw new InvalidOperationException("A durable rich fixture is unavailable after close.");
            if (actual.ContentJson != expected.Body || actual.StudyDataJson != expected.Study)
            {
                throw new InvalidOperationException("A durable rich fixture changed after archive reopen.");
            }
        }
        return true;
    }

    internal static async Task<bool> ArmCloseProbeAsync(ChromiumWebBrowser browser, CancellationToken cancellationToken)
    {
        string fixture = ReadResource("StudyDesk.Runtime.RichFixture.js");
        string actions = ReadResource("StudyDesk.Runtime.RichActions.js");
        string setup = fixture + "\n" + actions + "\nwindow.__r30Close=installR30RichActions();window.__r30Close.probe.prepare('equation');";
        JavascriptResponse response = await browser.EvaluateScriptAsync(setup).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        if (!response.Success || response.Result is not true)
        {
            throw new InvalidOperationException("The rich close probe could not be prepared.");
        }
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        await WaitAsync("window.__r30Close.probe.captureStableGeometry()");
        await CheckAsync("window.__r30Close.probe.open()");
        await WaitAsync("window.__r30Close.probe.popupReady()");
        await CheckAsync("window.__r30Close.fillExact({source:'x^2'})");
        await CheckAsync("window.__r30Close.probe.rememberAttempt()");
        await CheckAsync("window.__r30Close.probe.preview()");
        await WaitAsync("window.__r30Close.probe.unchangedAttempt()");
        await WaitAsync("window.__r30Close.probe.equationRendered(0,'(x)^{2}',false,true)");
        return true;

        async Task CheckAsync(string script)
        {
            JavascriptResponse result = await browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(5), deadline.Token);
            if (!result.Success || result.Result is not true)
            {
                throw new InvalidOperationException("A rich close-probe assertion failed.");
            }
        }
        async Task WaitAsync(string script)
        {
            while (true)
            {
                JavascriptResponse result = await browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(5), deadline.Token);
                if (!result.Success || result.Result is not bool)
                {
                    throw new InvalidOperationException("A rich close-probe observation failed.");
                }
                if (result.Result is true)
                {
                    return;
                }
                await Task.Delay(50, deadline.Token);
            }
        }
    }

    private static string ReadResource(string name)
    {
        using Stream stream = typeof(RichRuntimeWorkflow).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("A rich runtime resource is unavailable.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    private sealed class Runner
    {
        private readonly MainWindow window;
        private readonly ChromiumWebBrowser browser;
        private readonly SqliteLocalWorkspaceStore store;
        private readonly PageDto original;
        private readonly Action<string> stage;
        private readonly Action<object?> diagnostics;
        private readonly DispatcherTimer timer;
        private readonly MethodInfo navigate;
        private readonly MethodInfo open;
        private readonly MethodInfo save;
        private readonly JsonObject data;
        private readonly Dictionary<string, bool> flags = new(StringComparer.Ordinal)
        {
            ["popupSurfaces"] = false,
            ["localizedNames"] = false,
            ["invalidInputs"] = false,
            ["previewNoMutation"] = false,
            ["equations"] = false,
            ["fiveDrawings"] = false,
            ["textBoxBody"] = false,
            ["selectionSemantics"] = false,
            ["readonlyContexts"] = false,
            ["nativeSaveFreshReload"] = false,
            ["nodeViewLifetime"] = false,
        };
        private readonly List<SavedCase> saved = [];
        private readonly bool originalEditing;
        private readonly bool originalTimer;
        private readonly double originalWidth;
        private readonly double originalHeight;
        private CancellationToken token;
        private PageDto? current;
        private bool installed;
        private ExceptionDispatchInfo? primaryFailure;
        private ExceptionDispatchInfo? cleanupFailure;
        private long startedAtMilliseconds;
        private Counters persistenceStarted;
        private bool saveInvoked;
        private bool saveReturned;
        private bool casVerified;
        private bool reloadInvoked;
        private bool reloadReturned;
        private bool reloadedBodyVerified;
        private bool freshSessionVerified;
        private bool pointerCoordinatesObserved;
        private PointerCoordinates pointerCoordinates;

        internal Runner(MainWindow window, ChromiumWebBrowser browser, SqliteLocalWorkspaceStore store, PageDto original,
            Action<string> stage, Action<object?> diagnostics)
        {
            this.window = window; this.browser = browser; this.store = store; this.original = original;
            this.stage = stage; this.diagnostics = diagnostics;
            timer = (DispatcherTimer)Field("autosave").GetValue(window)!;
            originalTimer = timer.IsEnabled;
            originalEditing = (bool)Field("editing").GetValue(window)!;
            originalWidth = browser.Width; originalHeight = browser.Height;
            navigate = Method("NavigateToPageAsync"); open = Method("OpenPageAsync"); save = Method("SaveCurrentAsync");
            data = JsonNode.Parse(Resource("StudyDesk.Runtime.RichFixtures.json"))!.AsObject();
        }

        internal async Task<Result> RunAsync(CancellationToken cancellationToken)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(120));
            token = deadline.Token;
            startedAtMilliseconds = Environment.TickCount64;
            try
            {
                timer.Stop();
                stage("rich-qualified-runtime-required");
                await ResetAsync(OrdinaryDocument());
                await ActAsync(Resource("StudyDesk.Runtime.RichFixture.js") + "\n" + Resource("StudyDesk.Runtime.RichActions.js") +
                    "\nwindow.__r30Rich = installR30RichActions(); true;");
                installed = true;
                await PopupMatrixAsync();
                await InvalidMatrixAsync();
                await InsertUndoAsync("equation", Fields("equation"));
                await UpdateAndPersistAsync("equation");
                flags["equations"] = true;
                foreach (string kind in Strings(data["drawingKinds"]!))
                {
                    await InsertUndoAsync("drawing", Fields("drawing", kind));
                }
                await UpdateAndPersistAsync("drawing");
                flags["fiveDrawings"] = true;
                await InsertUndoAsync("textBox", Fields("textBox"));
                await TextBoxTypingAsync();
                await UpdateAndPersistAsync("textBox");
                flags["textBoxBody"] = true;
                await SelectionMatrixAsync();
                flags["selectionSemantics"] = true;
                await ContextMatrixAsync();
                flags["readonlyContexts"] = true;
                await LifetimeAsync();
                flags["nodeViewLifetime"] = true;
                flags["nativeSaveFreshReload"] = saved.Count == 3;
                if (flags.Values.Any(value => !value))
                {
                    throw new InvalidOperationException("A required rich runtime phase did not complete.");
                }
            }
            catch (Exception error)
            {
                primaryFailure = ExceptionDispatchInfo.Capture(error);
                await CaptureDiagnosticsAsync();
            }
            finally
            {
                await CleanupAsync(RestoreAsync);
                Cleanup(() => browser.Width = originalWidth);
                Cleanup(() => browser.Height = originalHeight);
                Cleanup(() => { if (originalTimer) { timer.Start(); } else { timer.Stop(); } });
            }
            primaryFailure?.Throw();
            cleanupFailure?.Throw();
            return new Result(new Dictionary<string, bool>(flags), saved.AsReadOnly());
        }

        private async Task PopupMatrixAsync()
        {
            string[] languages = ["it", "en"];
            string[] tools = ["equation", "drawing", "textBox"];
            (int Width, int Height)[] sizes = [(900, 620), (500, 420)];
            foreach (string language in languages)
            {
                foreach ((int width, int height) in sizes)
                {
                    browser.Width = width; browser.Height = height;
                    await RequireAsync(A("visibleViewport", width, height));
                    await LanguageAsync(language);
                    foreach (string tool in tools)
                    {
                        stage("rich-popup-" + tool + "-" + language + "-" + width);
                        await ReloadAsync(current!);
                        await PrepareAsync(tool);
                        Counters before = Count(); string snapshot = (await ReadAsync()).Raw;
                        await ActAsync(P("open")); await RequireAsync(P("popupReady"));
                        await ActAsync(P("applyNameEquivalent"));
                        stage("rich-native-tab-" + tool + "-" + language + "-" + width);
                        await ActAsync(A("rememberActive")); SendKey(0x09);
                        await RequireAsync(A("nativeTabMovedInside"));
                        await ActAsync(A("fillExact", Fields(tool)));
                        await ActAsync(P("rememberAttempt")); await ActAsync(P("preview"));
                        await RequireAsync(P("unchangedAttempt"));
                        await RenderAsync(tool, preview: true);
                        await ActAsync(A("footerReachable"));
                        await ActAsync(A("rememberActive")); SendKey(0x09);
                        await RequireAsync(A("nativeTabMovedInside")); SendKey(0x09);
                        await RequireAsync(P("closedWithoutOldFocus"));
                        await PrepareAsync(tool); await ActAsync(P("open")); await RequireAsync(P("popupReady"));
                        SendKey(0x1B); await RequireAsync(P("escaped"));
                        await NoMutationAsync(before, snapshot);
                    }
                }
            }
            flags["popupSurfaces"] = true; flags["previewNoMutation"] = true;
            browser.Width = 900; browser.Height = 620;
            await RequireAsync(A("visibleViewport", 900, 620));
        }

        private async Task InvalidMatrixAsync()
        {
            string[] languages = ["it", "en"];
            foreach (string language in languages)
            {
                await LanguageAsync(language);
                foreach (JsonNode? item in data["invalidRawInputs"]!.AsArray())
                {
                    string tool = item!["tool"]!.GetValue<string>();
                    stage("rich-invalid-" + tool + "-" + language);
                    await ReloadAsync(current!); await PrepareAsync(tool);
                    await ActAsync(P("open")); await RequireAsync(P("popupReady"));
                    await ActAsync(A("fillExact", Fields(tool)));
                    await ActAsync(A("fillExact", item["fields"]!));
                    Counters before = Count(); string snapshot = (await ReadAsync()).Raw;
                    await ActAsync(P("rememberAttempt")); await ActAsync(P("submit"));
                    await RequireAsync(P("rejected"));
                    await LanguageAsync(language == "it" ? "en" : "it");
                    await ActAsync(P("beginGeometryCapture")); await RequireAsync(P("captureStableGeometry"));
                    await RequireAsync(P("rejected"));
                    await LanguageAsync(language);
                    await ActAsync(P("beginGeometryCapture")); await RequireAsync(P("captureStableGeometry"));
                    await RequireAsync(P("rejected"));
                    SendKey(0x1B); await RequireAsync(P("escaped"));
                    await NoMutationAsync(before, snapshot);
                }
            }
            foreach ((string tool, string field, string raw) in new (string, string, string)[]
            {
                ("equation", "source", new string('x', 2049)),
                ("equation", "source", "\ud800"),
                ("drawing", "text", new string('A', 2001)),
                ("drawing", "text", "\u0001"),
            })
            {
                stage("rich-invalid-literal-bound-" + tool);
                await ReloadAsync(current!); await PrepareAsync(tool); await ActAsync(P("open"));
                await RequireAsync(P("popupReady")); await ActAsync(A("fillExact", Fields(tool)));
                if (raw.Length == 1 && char.IsSurrogate(raw[0]))
                {
                    await ActAsync("window.__r30Rich.fillExact({source:String.fromCharCode(0xd800)})");
                }
                else
                {
                    await ActAsync(A("fillExact", new JsonObject { [field] = raw }));
                }
                Counters before = Count(); string snapshot = (await ReadAsync()).Raw;
                await ActAsync(P("rememberAttempt")); await ActAsync(P("preview"));
                await RequireAsync(P("rejected")); SendKey(0x1B); await RequireAsync(P("escaped"));
                await NoMutationAsync(before, snapshot);
            }
            flags["invalidInputs"] = true;
        }

        private async Task InsertUndoAsync(string tool, JsonObject fields)
        {
            stage("rich-insert-single-undo-" + tool);
            await ResetAsync(OrdinaryDocument()); await PrepareAsync(tool);
            await ActAsync(P("open")); await RequireAsync(P("popupReady"));
            await ActAsync(P("applyNameEquivalent")); await ActAsync(A("fillExact", fields));
            Counters before = Count(); Snapshot snapshot = await ReadAsync();
            await ActAsync(P("submit")); await RequireAsync(P("changedAndFocused", tool, 1));
            await OneChangeAsync(before, snapshot.Sequence);
            await RenderAsync(tool, expectedKind: tool == "drawing" ? fields["kind"]!.GetValue<string>() : null);
            SendKey(0x5A, control: true); await RequireAsync(P("undoRestored"));
            await RequireCounterAsync(before.Changes + 2);
            if ((await ReadAsync()).Body != snapshot.Body || Count().Saves != before.Saves)
            {
                throw new InvalidOperationException("Rich insertion Undo did not restore its complete body.");
            }
        }

        private async Task UpdateAndPersistAsync(string tool)
        {
            BeginPersistenceObservation();
            string[] languages = ["it", "en"];
            foreach (string language in languages)
            {
                string editPhase = "rich-edit-undo-name-" + tool + "-" + language;
                stage(editPhase + "-load");
                await ResetAsync(DocumentWith(tool));
                stage(editPhase + "-locale");
                await LanguageAsync(language);
                stage(editPhase + "-select");
                await SelectAsync(tool, editPhase + "-select");
                stage(editPhase + "-prepare");
                await PrepareAsync(tool, editing: true);
                stage(editPhase + "-open");
                await ActAsync(P("open"));
                stage(editPhase + "-popup-ready");
                await RequireAsync(P("popupReady"));
                stage(editPhase + "-name");
                await ActAsync(P("applyNameEquivalent"));
                if (tool == "textBox") { await ActAsync(P("rememberTextBoxBody", 0)); }
                stage(editPhase + "-fill");
                await ActAsync(A("fillExact", UpdateFields(tool)));
                Counters before = Count(); Snapshot snapshot = await ReadAsync();
                stage(editPhase + "-submit");
                await ActAsync(P("submit"));
                stage(editPhase + "-changed-focused");
                await RequireAsync(P("changedAndFocused", tool, 1));
                stage(editPhase + "-one-change");
                await OneChangeAsync(before, snapshot.Sequence);
                await RenderAsync(tool, updated: true, phase: editPhase);
                if (tool == "textBox") { await ActAsync(P("textBoxBodyRetained", 0)); }
                stage(editPhase + "-one-undo");
                SendKey(0x5A, control: true); await RequireAsync(P("undoRestored"));
                stage(editPhase + "-undo-counter");
                await RequireCounterAsync(before.Changes + 2);
                stage(editPhase + "-undo-body");
                // A real edit/Undo uses JavaScript JSON escaping; compare every restored document value.
                using JsonDocument beforeUndo = JsonDocument.Parse(snapshot.Body);
                using JsonDocument afterUndo = JsonDocument.Parse((await ReadAsync()).Body);
                if (!JsonElement.DeepEquals(beforeUndo.RootElement, afterUndo.RootElement)) { throw new InvalidOperationException("Object update Undo lost data."); }
                stage(editPhase + "-new-mode-name");
                await PrepareAsync(tool); await ActAsync(P("open")); await RequireAsync(P("popupReady"));
                await ActAsync(P("applyNameEquivalent")); SendKey(0x1B); await RequireAsync(P("escaped"));
            }
            BeginPersistenceObservation();
            string phase = "rich-update-save-fresh-load-" + tool;
            stage(phase + "-reset");
            await ResetAsync(DocumentWith(tool));
            stage(phase + "-select");
            await SelectAsync(tool, phase + "-select");
            stage(phase + "-prepare");
            await PrepareAsync(tool, editing: true);
            stage(phase + "-open");
            await ActAsync(P("open"));
            stage(phase + "-popup-ready");
            await RequireAsync(P("popupReady"));
            stage(phase + "-name");
            await ActAsync(P("applyNameEquivalent"));
            if (tool == "textBox") { await ActAsync(P("rememberTextBoxBody", 0)); }
            stage(phase + "-fill");
            await ActAsync(A("fillExact", UpdateFields(tool)));
            Counters changed = Count(); Snapshot previous = await ReadAsync();
            stage(phase + "-submit");
            await ActAsync(P("submit"));
            stage(phase + "-changed-focused");
            await RequireAsync(P("changedAndFocused", tool, 1));
            stage(phase + "-one-change");
            await OneChangeAsync(changed, previous.Sequence);
            await RenderAsync(tool, updated: true, phase: phase + "-before-save");
            if (tool == "textBox") { await ActAsync(P("textBoxBodyRetained", 0)); }
            await SaveReloadAsync(tool);
            await RenderAsync(tool, updated: true, phase: phase + "-final");
            flags["localizedNames"] = true;
        }

        private void BeginPersistenceObservation()
        {
            persistenceStarted = Count();
            saveInvoked = false;
            saveReturned = false;
            casVerified = false;
            reloadInvoked = false;
            reloadReturned = false;
            reloadedBodyVerified = false;
            freshSessionVerified = false;
        }

        private async Task TextBoxTypingAsync()
        {
            stage("rich-textbox-real-cef-typing");
            await ResetAsync(DocumentWith("textBox", populated: false));
            await ClickAsync(A("pointForRichNode", "textBox", 0));
            const string text = "R30_TYPED_BODY";
            Counters before = Count();
            IBrowserHost host = browser.GetBrowser().GetHost();
            host.SendFocusEvent(true);
            foreach (char character in text)
            {
                host.SendKeyEvent(new KeyEvent { Type = KeyEventType.Char, WindowsKeyCode = character });
            }
            await RequireAsync(A("bodyTyped", text));
            await RequireAtLeastChangesAsync(before.Changes + 1);
            await InvokeAsync(save, [true, true], token);
            PageDto stored = await store.GetPageAsync(current!.Id, token) ?? throw new InvalidOperationException("The typed box was not saved.");
            await ReloadAsync(stored); await RequireAsync(A("bodyTyped", text));
            stage("rich-textbox-expanding-body");
            await ResetAsync(DocumentWith("textBox"));
            await ActAsync(P("textBoxExpanded", 0, BoxText));
        }

        private async Task SelectionMatrixAsync()
        {
            string[] tools = ["equation", "drawing", "textBox"];
            foreach (string tool in tools)
            {
                stage("rich-ordinary-selection-" + tool);
                await ResetAsync(OrdinaryDocument()); await ClickAsync(A("ordinaryPoint"));
                SendKey(0x27, shift: true); await RequireAsync(A("ordinarySelectionRemembered"));
                await PrepareAsync(tool); await ActAsync(P("open")); await RequireAsync(P("popupReady"));
                await ActAsync(A("fillExact", Fields(tool)));
                Counters before = Count(); Snapshot snapshot = await ReadAsync();
                await ActAsync(P("rememberAttempt")); await ActAsync(P("submit"));
                if (tool == "textBox")
                {
                    await RequireAsync(P("rejected")); SendKey(0x1B); await RequireAsync(P("escaped"));
                    await NoMutationAsync(before, snapshot.Raw);
                }
                else
                {
                    await RequireAsync(P("changedAndFocused", tool, 1)); await OneChangeAsync(before, snapshot.Sequence);
                    await ActAsync(A("ordinarySelectionReplaced"));
                    SendKey(0x5A, control: true); await RequireAsync(P("undoRestored"));
                    await RequireCounterAsync(before.Changes + 2);
                }
            }
            stage("rich-insert-after-atom");
            await ResetAsync(DocumentWith("drawing")); await SelectAsync("drawing");
            await PrepareAsync("textBox"); await ActAsync(P("open")); await RequireAsync(P("popupReady"));
            await ActAsync(A("fillExact", Fields("textBox")));
            Counters atomBefore = Count(); Snapshot atomSnapshot = await ReadAsync();
            await ActAsync(P("submit")); await RequireAsync(P("changedAndFocused", "textBox", 1));
            await OneChangeAsync(atomBefore, atomSnapshot.Sequence); await ActAsync(A("textboxAfterDrawing"));
            SendKey(0x5A, control: true); await RequireAsync(P("undoRestored"));
            await RequireCounterAsync(atomBefore.Changes + 2);
            stage("rich-unchanged-edit-refusal");
            await ResetAsync(DocumentWith("equation")); await SelectAsync("equation");
            await PrepareAsync("equation", editing: true); await ActAsync(P("open")); await RequireAsync(P("popupReady"));
            Counters noop = Count(); string raw = (await ReadAsync()).Raw;
            await ActAsync(P("rememberAttempt")); await ActAsync(P("submit")); await RequireAsync(P("rejected"));
            SendKey(0x1B); await RequireAsync(P("escaped")); await NoMutationAsync(noop, raw);
        }

        private async Task ContextMatrixAsync()
        {
            string[] tools = ["equation", "drawing", "textBox"];
            string[] modes = ["readonly", "clear", "load"];
            foreach (string tool in tools)
            {
                foreach (string mode in modes)
                {
                    stage("rich-context-" + mode + "-" + tool);
                    await ResetAsync(OrdinaryDocument()); await PrepareAsync(tool);
                    await ActAsync(P("open")); await RequireAsync(P("popupReady"));
                    Counters before = Count(); Snapshot snapshot = await ReadAsync();
                    try
                    {
                        if (mode == "readonly")
                        {
                            await ActAsync("(() => {window.studyDesk.setReadOnly(true); return true;})()");
                            await RequireAsync(P("closedWithoutOldFocus"));
                            if ((await ReadAsync()).Raw != snapshot.Raw) { throw new InvalidOperationException("Readonly closure changed a snapshot."); }
                        }
                        else if (mode == "clear")
                        {
                            await ActAsync("(() => {window.studyDesk.clear(); return true;})()");
                            await RequireAsync(P("closedWithoutOldFocus") + " && window.studyDesk.snapshot() === null");
                        }
                        else
                        {
                            using JsonDocument old = JsonDocument.Parse(snapshot.Raw);
                            string oldSession = old.RootElement.GetProperty("sessionId").GetString()!;
                            await ReloadAsync(current!);
                            await RequireAsync(P("closedWithoutOldFocus"));
                            using JsonDocument after = JsonDocument.Parse((await ReadAsync()).Raw);
                            if (after.RootElement.GetProperty("sessionId").GetString() == oldSession) { throw new InvalidOperationException("Native replacement reused its session."); }
                        }
                        Counters afterCounters = Count();
                        if (afterCounters.Received != before.Received || afterCounters.Changes != before.Changes || afterCounters.Saves != before.Saves)
                        {
                            throw new InvalidOperationException("Context closure emitted a document mutation.");
                        }
                    }
                    finally
                    {
                        await CleanupAsync(() => ReloadAsync(current!, CancellationToken.None));
                    }
                    cleanupFailure?.Throw();
                }
            }
        }

        private async Task LifetimeAsync()
        {
            stage("rich-nodeview-clear-lifetime");
            await ResetAsync(DocumentWith("textBox"));
            await ActAsync(A("rememberViews")); Counters before = Count();
            try
            {
                await ActAsync("(() => {window.studyDesk.clear(); return true;})()");
                JavascriptResponse languageResponse = await browser.EvaluateScriptAsync("document.documentElement.lang").WaitAsync(TimeSpan.FromSeconds(5), token);
                if (!languageResponse.Success || languageResponse.Result is not string language || (language != "it" && language != "en"))
                {
                    throw new InvalidOperationException("The rich lifetime locale is unavailable.");
                }
                await LanguageAsync(language == "it" ? "en" : "it");
                await RequireAsync(A("oldViewsDetachedAndUnaffected"));
                await LanguageAsync(language);
                await RequireAsync(A("oldViewsDetachedAndUnaffected"));
                if (Count().Changes != before.Changes || Count().Saves != before.Saves)
                {
                    throw new InvalidOperationException("Destroyed node views emitted a late mutation.");
                }
            }
            finally
            {
                await CleanupAsync(() => ReloadAsync(current!, CancellationToken.None));
            }
            cleanupFailure?.Throw();
        }

        private async Task SaveReloadAsync(string tool)
        {
            string phase = "rich-update-save-fresh-load-" + tool;
            stage(phase + "-save-baseline");
            Snapshot expected = await ReadAsync(); Counters before = Count();
            PageDto previous = await store.GetPageAsync(current!.Id, token) ?? throw new InvalidOperationException("The rich CAS baseline is missing.");
            await ActAsync(P("rememberSavedBody"));
            stage(phase + "-save-invoke");
            saveInvoked = true;
            await InvokeAsync(save, [true, true], token);
            saveReturned = true;
            stage(phase + "-save-returned-read");
            PageDto actual = await store.GetPageAsync(current.Id, token) ?? throw new InvalidOperationException("The rich save disappeared.");
            stage(phase + "-cas-proof");
            if (actual.ContentJson != expected.Body || actual.StudyDataJson != previous.StudyDataJson || actual.Version <= previous.Version || Count().Saves != before.Saves + 1)
            {
                throw new InvalidOperationException("The native rich save was not a durable CAS commit.");
            }
            casVerified = true;
            saved.Add(new SavedCase(actual.Id, actual.ContentJson, actual.StudyDataJson));
            string oldSession;
            using (JsonDocument old = JsonDocument.Parse(expected.Raw)) { oldSession = old.RootElement.GetProperty("sessionId").GetString()!; }
            stage(phase + "-reload-invoke");
            reloadInvoked = true;
            await ReloadAsync(actual);
            reloadReturned = true;
            stage(phase + "-reload-body");
            await RequireAsync(P("reloadedBodyMatches"));
            reloadedBodyVerified = true;
            stage(phase + "-fresh-session");
            using JsonDocument fresh = JsonDocument.Parse((await ReadAsync()).Raw);
            if (fresh.RootElement.GetProperty("sessionId").GetString() == oldSession)
            {
                throw new InvalidOperationException("The saved rich document did not receive a fresh native session.");
            }
            freshSessionVerified = true;
            await RenderAsync(tool, updated: true, phase: phase + "-after-load");
        }

        private async Task RenderAsync(string tool, bool updated = false, bool preview = false, string? expectedKind = null, string? phase = null)
        {
            if (phase is not null) { stage(phase + "-actual-markup"); }
            if (tool == "equation")
            {
                string plain = data[updated ? "equationUpdate" : "equationFraction"]!["plain"]!.GetValue<string>();
                string source = data[updated ? "equationUpdate" : "equationFraction"]!["payload"]!["source"]!.GetValue<string>();
                await RequireAsync(P("equationRendered", 0, plain, !updated, preview, source));
            }
            else if (tool == "drawing")
            {
                await RequireAsync(P("drawingRendered", 0, DrawingText(updated), preview));
            }
            else if (preview)
            {
                await ActAsync("(() => {const e=document.querySelector('#ribbon-rich-objects .rich-text-box-content');return !!e && e.childElementCount===0 && e.textContent==='';})()");
            }
            else
            {
                // Empty inserted boxes are real containers; the populated scenario separately requires expansion.
                await ActAsync("(() => {const e=document.querySelector('.tiptap .rich-text-box-content');return !!e && e.getBoundingClientRect().width>0;})()");
                if (updated) { await RequireAsync(P("textBoxExpanded", 0, BoxText)); }
            }
            if (!preview)
            {
                if (phase is not null) { stage(phase + "-typed-payload"); }
                await PayloadAsync(tool, updated, expectedKind);
            }
        }

        private async Task PayloadAsync(string tool, bool updated, string? expectedKind)
        {
            using JsonDocument document = JsonDocument.Parse((await ReadAsync()).Body);
            JsonElement node = FindNode(document.RootElement, tool);
            JsonNode expected = Payload(tool);
            if (tool == "drawing" && expectedKind is not null)
            {
                expected["kind"] = expectedKind;
            }
            if (updated)
            {
                if (tool == "equation") { expected = data["equationUpdate"]!["payload"]!.DeepClone(); }
                else { expected["widthUm"] = 110000; if (tool == "drawing") { expected["text"] = DrawingText(true); } }
            }
            string field = tool == "textBox" ? "layout" : tool;
            using JsonDocument wanted = JsonDocument.Parse(expected.ToJsonString());
            if (!JsonElement.DeepEquals(node.GetProperty("attrs").GetProperty(field), wanted.RootElement))
            {
                throw new InvalidOperationException("A rich payload was not retained exactly.");
            }
        }

        private async Task PrepareAsync(string tool, bool editing = false)
        {
            await ActAsync(P("prepare", tool, editing)); await RequireAsync(P("captureStableGeometry"));
        }
        private async Task SelectAsync(string tool, string? phase = null)
        {
            string selectionPhase = phase ?? "rich-object-select-" + tool;
            await ClickAsync(A("pointForRichNode", tool, 0), selectionPhase);
            stage(selectionPhase + "-offers-edit");
            await RequireAsync(P("selectionOffersEdit"));
        }
        private async Task ClickAsync(string expression, string? phase = null)
        {
            pointerCoordinatesObserved = false;
            if (phase is not null) { stage(phase + "-single-click-ready"); }
            await RequireAsync(A("singleClickReady"));
            if (phase is not null) { stage(phase + "-point"); }
            JavascriptResponse response = await browser.EvaluateScriptAsync(expression).WaitAsync(TimeSpan.FromSeconds(5), token);
            if (!response.Success || response.Result is not string json) { throw new InvalidOperationException("A CEF click location is unavailable."); }
            using JsonDocument point = JsonDocument.Parse(json);
            double x = point.RootElement.GetProperty("x").GetDouble(), y = point.RootElement.GetProperty("y").GetDouble();
            double width = point.RootElement.GetProperty("viewportWidth").GetDouble(), height = point.RootElement.GetProperty("viewportHeight").GetDouble();
            CefSharp.Structs.Rect rect = ((IRenderWebBrowser)browser).GetViewRect();
            DpiScale dpi = VisualTreeHelper.GetDpi(browser);
            double ratioX = rect.Width / width, ratioY = rect.Height / height;
            double[] coordinates = [x, y, width, height, ratioX, ratioY, dpi.DpiScaleX, dpi.DpiScaleY, browser.DpiScaleFactor];
            if (!coordinates.All(double.IsFinite)
                || width <= 0 || height <= 0 || ratioX <= 0 || ratioY <= 0 || Math.Abs(ratioX - ratioY) > 0.03 || x < 0 || y < 0 || x >= width || y >= height)
            {
                throw new InvalidOperationException("CEF view/DPI coordinates are inconsistent.");
            }
            MouseEvent location = new(checked((int)Math.Round(x * ratioX)), checked((int)Math.Round(y * ratioY)), CefEventFlags.None);
            pointerCoordinates = new PointerCoordinates(x, y, location.X, location.Y, width, height,
                rect.Width, rect.Height, ratioX, ratioY, dpi.DpiScaleX, dpi.DpiScaleY, browser.DpiScaleFactor);
            pointerCoordinatesObserved = true;
            if (phase is not null) { stage(phase + "-dispatch"); }
            IBrowserHost host = browser.GetBrowser().GetHost(); host.SendFocusEvent(true);
            host.SendMouseClickEvent(location, MouseButtonType.Left, mouseUp: false, clickCount: 1);
            host.SendMouseClickEvent(location, MouseButtonType.Left, mouseUp: true, clickCount: 1);
        }
        private void SendKey(int code, bool control = false, bool shift = false)
        {
            IBrowserHost host = browser.GetBrowser().GetHost(); host.SendFocusEvent(true);
            CefEventFlags modifiers = (control ? CefEventFlags.ControlDown : CefEventFlags.None) | (shift ? CefEventFlags.ShiftDown : CefEventFlags.None);
            if (control) { host.SendKeyEvent(new KeyEvent { Type = KeyEventType.RawKeyDown, WindowsKeyCode = 0x11, Modifiers = modifiers }); }
            if (shift) { host.SendKeyEvent(new KeyEvent { Type = KeyEventType.RawKeyDown, WindowsKeyCode = 0x10, Modifiers = modifiers }); }
            host.SendKeyEvent(new KeyEvent { Type = KeyEventType.RawKeyDown, WindowsKeyCode = code, Modifiers = modifiers });
            host.SendKeyEvent(new KeyEvent { Type = KeyEventType.KeyUp, WindowsKeyCode = code, Modifiers = modifiers });
            if (control) { host.SendKeyEvent(new KeyEvent { Type = KeyEventType.KeyUp, WindowsKeyCode = 0x11 }); }
            if (shift) { host.SendKeyEvent(new KeyEvent { Type = KeyEventType.KeyUp, WindowsKeyCode = 0x10 }); }
        }
        private async Task OneChangeAsync(Counters before, int sequence)
        {
            await RequireCounterAsync(before.Changes + 1);
            Snapshot after = await ReadAsync();
            if (Count().Changes != before.Changes + 1 || after.Sequence != sequence + 1 || Count().Saves != before.Saves)
            {
                throw new InvalidOperationException("The rich command was not one retained transaction.");
            }
        }
        private async Task NoMutationAsync(Counters before, string snapshot)
        {
            if ((await ReadAsync()).Raw != snapshot || Count() != before)
            {
                throw new InvalidOperationException("A view/refusal phase mutated the native editor boundary.");
            }
            PageDto actual = await store.GetPageAsync(current!.Id, token)
                ?? throw new InvalidOperationException("The view-only rich fixture disappeared.");
            if (actual.Version != current.Version || actual.ContentJson != current.ContentJson || actual.StudyDataJson != current.StudyDataJson)
            {
                throw new InvalidOperationException("A view/refusal phase wrote the synthetic database row.");
            }
        }
        private Task RequireCounterAsync(int expected) => WaitAsync(() => Count().Changes == expected);
        private Task RequireAtLeastChangesAsync(int expected) => WaitAsync(() => Count().Changes >= expected);
        private async Task WaitAsync(Func<bool> done)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (!done()) { await Task.Delay(25, deadline.Token); }
        }
        private async Task ResetAsync(JsonObject document)
        {
            Guid id = Guid.NewGuid();
            await store.SavePageAsync(id, original.SpaceId, null, "Synthetic rich runtime fixture", document.ToJsonString(), token);
            PageDto page = await store.GetPageAsync(id, token) ?? throw new InvalidOperationException("The rich fixture was not created.");
            await InvokeAsync(navigate, [page], token); await ReloadAsync(page);
        }
        private async Task ReloadAsync(PageDto page, CancellationToken? cancellationToken = null)
        {
            current = page;
            await InvokeAsync(open, [page, true], cancellationToken ?? token); timer.Stop();
        }
        private async Task<Snapshot> ReadAsync()
        {
            JavascriptResponse response = await browser.EvaluateScriptAsync("window.studyDesk.snapshot()").WaitAsync(TimeSpan.FromSeconds(5), token);
            if (!response.Success || response.Result is not string raw) { throw new InvalidOperationException("The rich snapshot is unavailable."); }
            using JsonDocument value = JsonDocument.Parse(raw);
            return new Snapshot(raw, value.RootElement.GetProperty("content").GetRawText(), value.RootElement.GetProperty("sequence").GetInt32());
        }
        private async Task ActAsync(string script)
        {
            JavascriptResponse response = await browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(5), token);
            if (!response.Success || response.Result is not true) { throw new InvalidOperationException("A rich runtime action or assertion failed."); }
        }
        private async Task RequireAsync(string script)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (true)
            {
                JavascriptResponse response = await browser.EvaluateScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(5), deadline.Token);
                if (!response.Success || response.Result is not bool) { throw new InvalidOperationException("A rich runtime observation failed."); }
                if (response.Result is true) { return; }
                await Task.Delay(50, deadline.Token);
            }
        }
        private async Task LanguageAsync(string language)
        {
            await ActAsync("(() => {window.studyDesk.setLanguage(" + JsonSerializer.Serialize(language) + ",{});return document.documentElement.lang === " + JsonSerializer.Serialize(language) + ";})()");
        }
        private static string P(string method, params object?[] values) => "window.__r30Rich.probe." + method + "(" + Arguments(values) + ")";
        private static string A(string method, params object?[] values) => "window.__r30Rich." + method + "(" + Arguments(values) + ")";
        private static string Arguments(object?[] values) => string.Join(',', values.Select(value => value is JsonNode node ? node.ToJsonString() : JsonSerializer.Serialize(value)));
        private string BoxText => string.Concat(Strings(data["ordinaryBodyLiterals"]!));
        private string DrawingText(bool updated) => data["drawing"]!["text"]!.GetValue<string>() + (updated ? " updated" : string.Empty);
        private JsonNode Payload(string tool) => (tool == "equation" ? data["equationFraction"]!["payload"]! : data[tool == "drawing" ? "drawing" : "textBoxLayout"]!).DeepClone();
        private JsonObject Fields(string tool, string? kind = null)
        {
            if (tool == "equation") { return new JsonObject { ["source"] = data["equationFraction"]!["payload"]!["source"]!.GetValue<string>() }; }
            JsonObject fields = new() { ["widthUm"] = "100", ["strokeWidthUm"] = "0.25", ["strokeColor"] = "#223344", ["alignment"] = tool == "drawing" ? "center" : "left", ["transparent"] = true };
            if (tool == "drawing") { fields["kind"] = kind ?? "rectangle"; fields["heightUm"] = "60"; fields["text"] = DrawingText(false); }
            else { fields["minHeightUm"] = "30"; fields["paddingUm"] = "3"; }
            return fields;
        }
        private JsonObject UpdateFields(string tool) => tool == "equation"
            ? new JsonObject { ["source"] = data["equationUpdate"]!["payload"]!["source"]!.GetValue<string>() }
            : tool == "drawing" ? new JsonObject { ["widthUm"] = "110", ["text"] = DrawingText(true) } : new JsonObject { ["widthUm"] = "110" };
        private static JsonObject OrdinaryDocument() => new() { ["type"] = "doc", ["attrs"] = new JsonObject { ["pageFormat"] = "a4", ["pageOrientation"] = "portrait", ["pageMarginMm"] = 20 }, ["content"] = new JsonArray(Paragraph("R30 ordinary selection remains literal and protected before and after each object."), Paragraph("R30 trailing ordinary body.")) };
        private JsonObject DocumentWith(string tool, bool populated = true)
        {
            JsonObject document = OrdinaryDocument(); document["attrs"]!["documentFormatVersion"] = 3; document["attrs"]!["layout"] = data["pageGeometry"]!.DeepClone();
            JsonObject node = new() { ["type"] = tool, ["attrs"] = new JsonObject { [tool == "textBox" ? "layout" : tool] = Payload(tool) } };
            if (tool == "textBox") { node["content"] = populated ? new JsonArray(Strings(data["ordinaryBodyLiterals"]!).Select(value => (JsonNode)Paragraph(value)).ToArray()) : new JsonArray(Paragraph(string.Empty)); }
            document["content"]!.AsArray().Insert(1, node); return document;
        }
        private static JsonObject Paragraph(string value) => new() { ["type"] = "paragraph", ["attrs"] = new JsonObject { ["textAlign"] = null, ["lineHeight"] = null }, ["content"] = value.Length == 0 ? new JsonArray() : new JsonArray(new JsonObject { ["type"] = "text", ["text"] = value }) };
        private static IEnumerable<string> Strings(JsonNode value) => value.AsArray().Select(item => item!.GetValue<string>());
        private static JsonElement FindNode(JsonElement root, string type)
        {
            if (root.GetProperty("type").GetString() == type) { return root; }
            if (root.TryGetProperty("content", out JsonElement content))
            {
                foreach (JsonElement child in content.EnumerateArray()) { JsonElement result = FindNode(child, type); if (result.ValueKind != JsonValueKind.Undefined) { return result; } }
            }
            return default;
        }
        private static string Resource(string name) => ReadResource(name);
        private static MethodInfo Method(string name) => typeof(MainWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new InvalidOperationException("A native runtime method is unavailable.");
        private static FieldInfo Field(string name) => typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new InvalidOperationException("A native runtime counter is unavailable.");
        private Counters Count() => new((int)Field("receivedBridgeEvents").GetValue(window)!, (int)Field("documentChangeEvents").GetValue(window)!, (int)Field("capturedSnapshots").GetValue(window)!, (int)Field("committedSaves").GetValue(window)!);
        private async Task InvokeAsync(MethodInfo method, object?[] arguments, CancellationToken cancellationToken)
        {
            Task operation;
            try { operation = (Task)(method.Invoke(window, arguments) ?? throw new InvalidOperationException("A native runtime action did not start.")); }
            catch (TargetInvocationException error) when (error.InnerException is not null) { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
            await operation.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
        private async Task CaptureDiagnosticsAsync()
        {
            try
            {
                JavascriptResponse response = await browser.EvaluateScriptAsync(A("summary")).WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
                diagnostics(new
                {
                    available = response.Success,
                    renderer = response.Success ? response.Result : null,
                    native = Count(),
                    phaseStarted = persistenceStarted,
                    elapsedMilliseconds = Environment.TickCount64 - startedAtMilliseconds,
                    flowCancellationRequested = token.IsCancellationRequested,
                    completedPhases = new Dictionary<string, bool>(flags),
                    saveInvoked,
                    saveReturned,
                    casVerified,
                    reloadInvoked,
                    reloadReturned,
                    reloadedBodyVerified,
                    freshSessionVerified,
                    pointerCoordinatesObserved,
                    pointerCoordinates,
                });
            }
            catch (Exception)
            {
                try { diagnostics(new { available = false }); }
                catch (Exception) { }
            }
        }
        private async Task RestoreAsync()
        {
            if (installed) { await CleanupAsync(RemoveAsync); }
            await CleanupAsync(async () =>
            {
                string language = JsonSerializer.Serialize(Localization.LocalizationService.Instance.CurrentLanguage);
                string dictionary = JsonSerializer.Serialize(Localization.LocalizationService.Instance.Translations);
                JavascriptResponse response = await browser.EvaluateScriptAsync("window.studyDesk.setLanguage(" + language + "," + dictionary + ")").WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
                if (!response.Success) { throw new InvalidOperationException("Rich runtime locale restoration failed."); }
            });
            await CleanupAsync(async () =>
            {
                PageDto page = await store.GetPageAsync(original.Id, CancellationToken.None) ?? throw new InvalidOperationException("The original runtime note is unavailable.");
                await InvokeAsync(navigate, [page], CancellationToken.None); await InvokeAsync(open, [page, originalEditing], CancellationToken.None);
            });
        }
        private async Task RemoveAsync()
        {
            JavascriptResponse response = await browser.EvaluateScriptAsync("(() => {window.__r30Rich.dispose();delete window.__r30Rich;return true;})()").WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            if (!response.Success || response.Result is not true) { throw new InvalidOperationException("Rich runtime fixture cleanup failed."); }
        }
        private async Task CleanupAsync(Func<Task> action) { try { await action(); } catch (Exception error) { cleanupFailure ??= ExceptionDispatchInfo.Capture(error); } }
        private void Cleanup(Action action) { try { action(); } catch (Exception error) { cleanupFailure ??= ExceptionDispatchInfo.Capture(error); } }
        private sealed record Snapshot(string Raw, string Body, int Sequence);
        private readonly record struct Counters(int Received, int Changes, int Captures, int Saves);
        private readonly record struct PointerCoordinates(double CssX, double CssY, int CefX, int CefY,
            double CssWidth, double CssHeight, int ViewWidth, int ViewHeight, double RatioX, double RatioY,
            double WpfScaleX, double WpfScaleY, double BrowserScale);
    }
}
