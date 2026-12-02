using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Study;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks native link selection and fixed JavaScript arguments without opening a window or invoking Chromium.</summary>
public sealed class NoteLinkSelectionTests
{
    private static readonly DateTimeOffset Updated = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Only actual editable document kinds in authorized active spaces can become link targets.</summary>
    [Fact]
    public void TargetsExcludeContainersTrashUnknownKindsAndUnavailableSpaces()
    {
        SpaceDto active = Space("Active");
        SpaceDto trash = Space("Archived") with { IsTrashed = true };
        PageDto note = Page(active.Id, "Eligible");
        IReadOnlyList<NoteLinkTarget> results = NoteLinkSelection.Find([active, trash],
            [note, note with { Id = Guid.NewGuid(), ItemKind = PageItemKinds.Folder },
             note with { Id = Guid.NewGuid(), ItemKind = "future" }, note with { Id = Guid.NewGuid(), IsTrashed = true },
             Page(trash.Id, "Archived"), Page(Guid.NewGuid(), "Unavailable")], "");
        NoteLinkTarget result = Assert.Single(results);
        Assert.Equal(note, result.Page);
        Assert.Equal("Eligible · Active", result.DisplayLabel);
        Assert.DoesNotContain(note.ContentJson, result.ToString(), StringComparison.Ordinal);
        foreach (string kind in new[] { PageItemKinds.Page, PageItemKinds.Procedure, PageItemKinds.Diagram, PageItemKinds.Note })
        {
            Assert.Single(NoteLinkSelection.Find([active], [note with { ItemKind = kind }], ""));
        }
    }

    /// <summary>A newer tombstone or a move to an unavailable space must win before eligibility filtering.</summary>
    [Fact]
    public void LatestVersionsCannotResurrectArchivedOrMovedTargets()
    {
        SpaceDto space = Space("Space");
        PageDto note = Page(space.Id, "Old active copy");
        Assert.Empty(NoteLinkSelection.Find([space], [note, note with { Version = 2, IsTrashed = true }], ""));
        Assert.Empty(NoteLinkSelection.Find([space], [note, note with { Version = 2, SpaceId = Guid.NewGuid() }], ""));
        Assert.Empty(NoteLinkSelection.Find([space, space with { Version = 2, IsTrashed = true }], [note], ""));
    }

    /// <summary>Search is literal, bounded and case-insensitive over captions rather than document contents.</summary>
    [Fact]
    public void SearchUsesTitlesAndSpaceNamesWithStableBoundedResults()
    {
        SpaceDto space = Space("Anatomy");
        PageDto[] pages = Enumerable.Range(0, 240).Select(index => Page(space.Id, $"Note {index:000}")).ToArray();
        IReadOnlyList<NoteLinkTarget> all = NoteLinkSelection.Find([space], pages.Reverse().ToArray(), "  ANATOMY  ");
        Assert.Equal(NoteLinkSelection.MaximumTargets, all.Count);
        Assert.Equal("Note 000", all[0].Title);
        Assert.Equal("Note 199", all[^1].Title);
        Assert.Equal(pages[12], Assert.Single(NoteLinkSelection.Find([space], pages, "note 012")).Page);
        Assert.Empty(NoteLinkSelection.Find([space], pages, "body-only marker"));
        Assert.Throws<ArgumentException>(() => NoteLinkSelection.Find([space], pages, new string('q', 201)));
    }

    /// <summary>Native viewing mode, folders, tombstones and unknown kinds cannot initiate insertion.</summary>
    [Fact]
    public void WritableOriginRequiresExplicitEditModeAndASupportedActiveDocument()
    {
        PageDto note = Page(Guid.NewGuid(), "Origin");
        Assert.True(NoteLinkSelection.IsWritableOrigin(note, true));
        Assert.False(NoteLinkSelection.IsWritableOrigin(note, false));
        Assert.False(NoteLinkSelection.IsWritableOrigin(null, true));
        Assert.False(NoteLinkSelection.IsWritableOrigin(note with { ItemKind = PageItemKinds.Folder }, true));
        Assert.False(NoteLinkSelection.IsWritableOrigin(note with { ItemKind = "future" }, true));
        Assert.False(NoteLinkSelection.IsWritableOrigin(note with { IsTrashed = true }, true));
    }

    /// <summary>Readable literal labels accept 200 UTF-16 units and reject empty identities, control characters or overflow.</summary>
    [Fact]
    public void LabelValidationEnforcesTheSameRendererBounds()
    {
        Guid id = Guid.NewGuid();
        Assert.True(NoteLinkSelection.TryCreate(id, "  Literal <b>label</b>  ", out NoteLinkChoice? choice));
        Assert.Equal("Literal <b>label</b>", choice!.Label);
        Assert.True(NoteLinkSelection.TryCreate(id, new string('x', 200), out _));
        Assert.False(NoteLinkSelection.TryCreate(id, new string('x', 201), out _));
        Assert.False(NoteLinkSelection.TryCreate(Guid.Empty, "Label", out _));
        foreach (string invalid in new[] { "", "   ", "line\nbreak", "tab\ttext", "zero\0byte", "delete\u007f" })
        {
            Assert.False(NoteLinkSelection.TryCreate(id, invalid, out _));
        }
    }

    /// <summary>Session and label payloads roundtrip as JSON data, while the only executable command stays fixed and scoped.</summary>
    [Fact]
    public void ScriptEscapesUntrustedTextAndScopesTheCanonicalTargetToTheOriginalPageAndSession()
    {
        Guid origin = Guid.NewGuid();
        Guid target = Guid.NewGuid();
        string session = "session\"}; throw new Error('literal'); //";
        string label = "</script><img src=x onerror=alert(1)> \\\" è \u2028 suffix";
        string script = NoteLinkSelection.BuildScopedScript(origin, session, new(target, " " + label + " "));
        int expectedStart = script.IndexOf("const expected = ", StringComparison.Ordinal) + "const expected = ".Length;
        int expectedEnd = script.IndexOf("; const raw", StringComparison.Ordinal);
        using JsonDocument expected = JsonDocument.Parse(script[expectedStart..expectedEnd]);
        Assert.Equal(origin.ToString("D"), expected.RootElement.GetProperty("pageId").GetString());
        Assert.Equal(session, expected.RootElement.GetProperty("sessionId").GetString());
        string command = "return window.studyDesk.insertNoteLink(";
        int argumentsStart = script.IndexOf(command, StringComparison.Ordinal) + command.Length;
        int argumentsEnd = script.LastIndexOf("); })()", StringComparison.Ordinal);
        using JsonDocument arguments = JsonDocument.Parse("[" + script[argumentsStart..argumentsEnd] + "]");
        Assert.Equal(target.ToString("D"), arguments.RootElement[0].GetString());
        Assert.Equal(label, arguments.RootElement[1].GetString());
        Assert.DoesNotContain("</script>", script, StringComparison.Ordinal);
        Assert.Contains("actual.pageId !== expected.pageId || actual.sessionId !== expected.sessionId", script, StringComparison.Ordinal);
        Assert.Contains("if (!raw) return false", script, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => NoteLinkSelection.BuildScopedScript(Guid.Empty, session, new(target, label)));
        Assert.Throws<ArgumentException>(() => NoteLinkSelection.BuildScopedScript(origin, "", new(target, label)));
        Assert.Throws<ArgumentException>(() => NoteLinkSelection.BuildScopedScript(origin, session, new(Guid.Empty, label)));
    }

    /// <summary>Creates a synthetic local space without personal data.</summary>
    private static SpaceDto Space(string title) => new(Guid.NewGuid(), title, 1, false, Updated);
    /// <summary>Creates a supported synthetic document whose body is never included in target search.</summary>
    private static PageDto Page(Guid spaceId, string title) => new(Guid.NewGuid(), spaceId, null, title,
        "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"body-only marker\"}]}]}", 1, false, Updated);
}

/// <summary>Checks the production accepted-link sequence without creating native surfaces or a renderer.</summary>
public sealed class NoteLinkInsertionTests
{
    /// <summary>A slow original evaluation must finish before saving; the owner cannot unlock until graph refresh finishes.</summary>
    [Fact]
    public async Task PendingOriginalEvaluationAndDurableSaveKeepTheAcceptedOperationIncomplete()
    {
        List<string> steps = [];
        TaskCompletionSource<bool> evaluation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource threshold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource refreshing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource refreshed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task operation = NoteLinkInsertion.RunAsync(() => true,
            () => { steps.Add("editable"); return Task.CompletedTask; },
            () => ImageEvaluationAwaiter.AwaitAsync(evaluation.Task, threshold.Task, pending.SetResult),
            async () => { steps.Add("save"); saving.SetResult(); await saved.Task; },
            async () => { steps.Add("graph"); refreshing.SetResult(); await refreshed.Task; });
        threshold.SetResult();
        await pending.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(evaluation.Task.IsCompleted);
        Assert.False(operation.IsCompleted);
        Assert.Equal("editable", Assert.Single(steps));
        evaluation.SetResult(true);
        await saving.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(operation.IsCompleted);
        saved.SetResult();
        await refreshing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(operation.IsCompleted);
        refreshed.SetResult();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Collection(steps, step => Assert.Equal("editable", step), step => Assert.Equal("save", step), step => Assert.Equal("graph", step));
    }

    /// <summary>Loss of the native origin at any asynchronous boundary prevents subsequent mutation or acknowledgement.</summary>
    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1, 1, 0, 0)]
    [InlineData(2, 1, 1, 0)]
    [InlineData(3, 1, 1, 1)]
    public async Task StaleOrReadonlyContextsStopAtTheNextBoundary(int allowedChecks, int editsExpected, int evaluationsExpected, int savesExpected)
    {
        int checks = 0, edits = 0, evaluations = 0, saves = 0, refreshes = 0;
        await NoteLinkInsertion.RunAsync(() => checks++ < allowedChecks,
            () => { edits++; return Task.CompletedTask; },
            () => { evaluations++; return Task.FromResult(true); },
            () => { saves++; return Task.CompletedTask; },
            () => { refreshes++; return Task.CompletedTask; });
        Assert.Equal(editsExpected, edits);
        Assert.Equal(evaluationsExpected, evaluations);
        Assert.Equal(savesExpected, saves);
        Assert.Equal(0, refreshes);
    }

    /// <summary>A renderer rejection is a visible operation failure, never a saved link or refreshed relationship.</summary>
    [Fact]
    public async Task RejectedRendererResponseCannotReachSaveOrGraph()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => NoteLinkInsertion.RunAsync(() => true, () => Task.CompletedTask,
            () => Task.FromResult(false), () => throw new Xunit.Sdk.XunitException("A rejected insertion cannot save."),
            () => throw new Xunit.Sdk.XunitException("A rejected insertion cannot refresh.")));
    }

    /// <summary>A save fault propagates before graph refresh, preserving an honest unsaved state in the owner.</summary>
    [Fact]
    public async Task FailedSaveCannotPublishASavedRelationship()
    {
        await Assert.ThrowsAsync<System.IO.IOException>(() => NoteLinkInsertion.RunAsync(() => true, () => Task.CompletedTask,
            () => Task.FromResult(true), () => throw new System.IO.IOException("Synthetic save failure."),
            () => throw new Xunit.Sdk.XunitException("A failed save cannot refresh.")));
    }
}
