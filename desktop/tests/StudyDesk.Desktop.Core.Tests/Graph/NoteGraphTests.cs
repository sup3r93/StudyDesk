using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Graph;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Graph;

/// <summary>Checks graph relationships against real document marks without UI or network dependencies.</summary>
public sealed class NoteGraphTests
{
    /// <summary>Only explicit links create edges; duplicates collapse and isolated notes remain visible.</summary>
    [Fact]
    public void EdgesComeFromRealInternalLinksAndPreserveIsolatedNotes()
    {
        SpaceDto space = Space();
        PageDto target = Note(space.Id, "Target"), isolated = Note(space.Id, "Isolated");
        PageDto source = Note(space.Id, "Source") with { ContentJson = Links(target.Id, target.Id, Guid.NewGuid()) };
        NoteGraphSnapshot graph = NoteGraph.Create([space], [source, target, isolated]);
        NoteGraphEdge edge = Assert.Single(graph.Edges);
        Assert.Equal(source.Id, edge.SourceId);
        Assert.Equal(target.Id, edge.TargetId);
        Assert.Equal(3, graph.Nodes.Count);
        Assert.Equal(0, graph.Nodes.Single(node => node.Page.Id == isolated.Id).Degree);
        Assert.Equal(1, graph.MissingLinks);
    }

    /// <summary>Folders, trashed notes and unavailable spaces never become graph nodes or fabricated targets.</summary>
    [Fact]
    public void FiltersRespectLocalVisibilityAndDocumentKinds()
    {
        SpaceDto first = Space(), second = Space();
        PageDto target = Note(second.Id, "Other");
        PageDto source = Note(first.Id, "Source") with { ContentJson = Links(target.Id) };
        PageDto folder = Note(first.Id, "Container") with { ItemKind = PageItemKinds.Folder };
        PageDto trash = Note(first.Id, "Trash") with { IsTrashed = true };
        NoteGraphSnapshot local = NoteGraph.Create([first, second], [source, target, folder, trash], first.Id);
        Assert.Equal(source.Id, Assert.Single(local.Nodes).Page.Id);
        Assert.Empty(local.Edges);
        Assert.Equal(1, local.MissingLinks);
        Assert.Single(NoteGraph.Create([first, second], [source, target, folder, trash]).Edges);
    }

    /// <summary>Malformed documents and web links cannot be interpreted as internal note relationships.</summary>
    [Fact]
    public void MalformedBodiesAndTechnicalAttributesDoNotInventEdges()
    {
        SpaceDto space = Space();
        PageDto target = Note(space.Id, "Target");
        PageDto malformed = Note(space.Id, "Broken") with { ContentJson = "{" };
        PageDto web = Note(space.Id, "Web") with
        {
            ContentJson = JsonSerializer.Serialize(new
            {
                type = "doc",
                content = new[] { new { type = "text", text = "Reference", marks = new[] { new { type = "link", attrs = new { pageId = target.Id, href = "https://example.invalid" } } } } },
            })
        };
        NoteGraphSnapshot graph = NoteGraph.Create([space], [target, malformed, web]);
        Assert.Empty(graph.Edges);
        Assert.Equal(1, graph.UnreadableDocuments);
    }

    /// <summary>The view exposes bounded results explicitly instead of silently treating a large archive as complete.</summary>
    [Fact]
    public void LargeGraphsAreBoundedAndReportTruncation()
    {
        SpaceDto space = Space();
        PageDto[] pages = Enumerable.Range(0, NoteGraph.MaximumNodes + 1).Select(index => Note(space.Id, "Note " + index)).ToArray();
        NoteGraphSnapshot graph = NoteGraph.Create([space], pages);
        Assert.Equal(NoteGraph.MaximumNodes, graph.Nodes.Count);
        Assert.True(graph.IsTruncated);
    }

    /// <summary>Deterministic force layout yields finite bounded coordinates and responds to cancellation.</summary>
    [Fact]
    public void LayoutIsStableFiniteAndCancelable()
    {
        SpaceDto space = Space();
        PageDto target = Note(space.Id, "Target");
        PageDto source = Note(space.Id, "Source") with { ContentJson = Links(target.Id) };
        NoteGraphSnapshot graph = NoteGraph.Create([space], [source, target]);
        Assert.Equal(NoteGraphLayout.Create(graph), NoteGraphLayout.Create(graph));
        Assert.All(NoteGraphLayout.Create(graph), point =>
        {
            Assert.True(double.IsFinite(point.X) && double.IsFinite(point.Y));
            Assert.InRange(point.X, 0, 1200);
            Assert.InRange(point.Y, 0, 820);
        });
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => NoteGraphLayout.Create(graph, cancellation.Token));
    }

    /// <summary>Stable user titles filter notes without changing any underlying record or document.</summary>
    [Fact]
    public void TitleSearchAndDuplicateRecordSelectionPreserveCurrentRecords()
    {
        SpaceDto space = Space();
        PageDto earlier = Note(space.Id, "Anatomy");
        PageDto latest = earlier with { Version = 2, Title = "ANATOMY updated" };
        NoteGraphSnapshot graph = NoteGraph.Create([space], [earlier, latest, Note(space.Id, "Other")], query: "anatomy");
        Assert.Equal(latest, Assert.Single(graph.Nodes).Page);
    }

    private static SpaceDto Space() => new(Guid.NewGuid(), "Synthetic space", 1, false, DateTimeOffset.UtcNow);
    private static PageDto Note(Guid space, string title) => new(Guid.NewGuid(), space, null, title, PageItemKinds.EmptyFolderContentJson, 1, false, DateTimeOffset.UtcNow);
    private static string Links(params Guid[] targets) => JsonSerializer.Serialize(new
    {
        type = "doc",
        content = targets.Select(target => new
        {
            type = "text",
            text = "Reference",
            marks = new[] { new { type = "noteLink", attrs = new { pageId = target.ToString("D") } } },
        }),
    });
}
