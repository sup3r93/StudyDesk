using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Graph;
using StudyDesk.Desktop.Core.Search;
using Xunit;

namespace StudyDesk.PrivateProjectionTests;

/// <summary>Exercises readonly rich-object projections without activating the format or accessing a store.</summary>
public sealed class ProjectionTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 128 };

    /// <summary>Only complete semantic object text joins the normal search body, retaining the exact supplied page.</summary>
    [Fact]
    public void SemanticTextIsSearchableWithoutTechnicalAttributes()
    {
        JsonObject doc = Document(Shape("Pressione brachiale Ω"), Equation("x+1"), Box(Paragraph("Ordinary child content")));
        PageDto page = Page(doc);
        foreach (string query in new[] { "pressione brachiale", "x+1", "x + 1", "ordinary child" })
        {
            PageSearchHit hit = Assert.Single(PageSearch.Search([page], query));
            Assert.Same(page, hit.Page);
            Assert.InRange(hit.Snippet.Length, 1, 160);
        }
        foreach (string query in new[] { "rectangle", "#Ab12Cd", "widthUm", "identifier", "strokeWidthUm", "formatVersion" })
        {
            Assert.Empty(PageSearch.Search([page], query));
        }
        Assert.Equal(Serialize(doc), page.ContentJson);
    }

    /// <summary>Malformed object data skips that body instead of aborting an archive search or graph.</summary>
    [Theory]
    [InlineData("kind")]
    [InlineData("text")]
    [InlineData("paint")]
    [InlineData("version")]
    [InlineData("layout")]
    public void MalformedObjectsAreIsolatedToTheirPage(string corruption)
    {
        JsonObject doc = Document(Shape("Unique caption"), Paragraph("Ordinary text"));
        JsonObject drawing = doc["content"]![0]!["attrs"]!["drawing"]!.AsObject();
        if (corruption == "kind")
        {
            drawing["kind"] = "foreign-kind";
        }
        if (corruption == "text")
        {
            drawing["text"] = 7;
        }
        if (corruption == "paint")
        {
            drawing["strokeColor"] = "url(https://example.invalid)";
        }
        if (corruption == "version")
        {
            doc["attrs"]!["documentFormatVersion"] = 4;
        }
        if (corruption == "layout")
        {
            doc["attrs"]!["layout"]!["widthUm"] = 0;
        }
        PageDto malformed = Page(doc), valid = Page(Document(Paragraph("Ordinary text")));
        Assert.Same(valid, Assert.Single(PageSearch.Search([malformed, valid], "ordinary text")).Page);
        SpaceDto space = Space(valid.SpaceId);
        malformed = malformed with { SpaceId = space.Id };
        Assert.Equal(1, NoteGraph.Create([space], [malformed, valid]).UnreadableDocuments);
    }

    /// <summary>Version-three documents at the supported hierarchy depth retain ordinary linked text through text boxes.</summary>
    [Fact]
    public void DeepKnownDocumentsKeepRealRelationships()
    {
        PageDto target = Page(Document(Paragraph("Target content")));
        JsonNode node = Paragraph("Linked content", target.Id);
        for (int i = 0; i < 45; i++)
        {
            node = new JsonObject { ["type"] = "blockquote", ["content"] = new JsonArray(node) };
        }
        JsonObject doc = Document(Box(node));
        string raw = Serialize(doc);
        using JsonDocument parsed = JsonDocument.Parse(raw, new JsonDocumentOptions { MaxDepth = 128 });
        DocumentObjectContract.Validate(parsed.RootElement);
        PageDto source = Page(doc) with { SpaceId = target.SpaceId };
        NoteGraphSnapshot graph = NoteGraph.Create([Space(target.SpaceId)], [source, target]);
        Assert.Equal(new NoteGraphEdge(source.Id, target.Id), Assert.Single(graph.Edges));
        Assert.Equal(0, graph.UnreadableDocuments);
        Assert.Same(source, Assert.Single(PageSearch.Search([source], "linked content")).Page);
        Assert.Equal(raw, source.ContentJson);
    }

    /// <summary>Graph edges never arise from mark envelopes or contexts rejected by the known text-link contract.</summary>
    [Theory]
    [InlineData("paragraph")]
    [InlineData("code")]
    [InlineData("duplicate-mark")]
    [InlineData("extra-mark")]
    [InlineData("extra-target")]
    [InlineData("duplicate-target")]
    [InlineData("alias")]
    [InlineData("upper-guid")]
    public void InvalidLinkEnvelopesNeverCreateRelationships(string corruption)
    {
        PageDto target = Page(Document(Paragraph("Target"))) with { Id = Guid.Parse("9f417b63-87ca-4aed-81be-fac01ae8c611") };
        JsonObject paragraph = Paragraph("Linked", target.Id);
        JsonObject text = paragraph["content"]![0]!.AsObject();
        JsonObject mark = text["marks"]![0]!.AsObject();
        if (corruption == "paragraph") { paragraph["marks"] = text["marks"]!.DeepClone(); text.Remove("marks"); }
        if (corruption == "code")
        {
            paragraph["type"] = "codeBlock";
        }
        if (corruption == "duplicate-mark")
        {
            text["marks"]!.AsArray().Add(mark.DeepClone());
        }
        if (corruption == "extra-mark")
        {
            mark["extra"] = "ignored";
        }
        if (corruption == "extra-target")
        {
            mark["attrs"]!["href"] = "https://example.invalid";
        }
        if (corruption == "alias")
        {
            mark["attrs"] = new JsonObject { ["PageId"] = target.Id.ToString("D") };
        }
        if (corruption == "upper-guid")
        {
            mark["attrs"]!["pageId"] = target.Id.ToString("D").ToUpperInvariant();
        }
        string raw = Serialize(Document(paragraph));
        if (corruption == "duplicate-target")
        {
            raw = raw.Replace("\"pageId\":", "\"pageId\":\"" + target.Id.ToString("D") + "\",\"pageId\":", StringComparison.Ordinal);
        }
        PageDto source = Page(Document(Paragraph("Unused"))) with { ContentJson = raw, SpaceId = target.SpaceId };
        Assert.Empty(NoteGraph.Create([Space(target.SpaceId)], [source, target]).Edges);
    }

    /// <summary>Literal shape captions containing an identity are searchable text, never an inferred link.</summary>
    [Fact]
    public void LiteralObjectIdentitiesAreNotGraphMarks()
    {
        PageDto target = Page(Document(Paragraph("Target"))) with { Id = Guid.Parse("9f417b63-87ca-4aed-81be-fac01ae8c611") };
        PageDto source = Page(Document(Shape(target.Id.ToString("D")), Box(Paragraph("Inner text")))) with { SpaceId = target.SpaceId };
        Assert.Same(source, Assert.Single(PageSearch.Search([source], target.Id.ToString("D"))).Page);
        Assert.Empty(NoteGraph.Create([Space(target.SpaceId)], [source, target]).Edges);
    }

    /// <summary>A late invalid relationship discards that page's earlier candidate edges without hiding unrelated pages.</summary>
    [Fact]
    public void InvalidPageDoesNotPublishPartialRelationships()
    {
        PageDto target = Page(Document(Paragraph("Target content")));
        JsonObject bad = Paragraph("Invalid link", target.Id);
        bad["content"]![0]!["marks"]![0]!["attrs"]!["foreign"] = "not allowed";
        PageDto invalid = Page(Document(bad, Paragraph("Earlier candidate", target.Id))) with { SpaceId = target.SpaceId };
        PageDto valid = Page(Document(Paragraph("Valid relationship", target.Id))) with { SpaceId = target.SpaceId };
        NoteGraphSnapshot graph = NoteGraph.Create([Space(target.SpaceId)], [invalid, valid, target]);
        Assert.Equal(new NoteGraphEdge(valid.Id, target.Id), Assert.Single(graph.Edges));
        Assert.Equal(1, graph.UnreadableDocuments);
    }

    /// <summary>A recognized malformed noteLink invalidates all candidate relationships from its page.</summary>
    [Theory]
    [InlineData("uppercase")]
    [InlineData("missing")]
    [InlineData("number")]
    [InlineData("empty")]
    [InlineData("attrs-missing")]
    [InlineData("attrs-number")]
    public void InvalidTargetCannotBeSilentlyOmittedFromAnOtherwiseReadablePage(string corruption)
    {
        PageDto target = Page(Document(Paragraph("Target content"))) with { Id = Guid.Parse("9f417b63-87ca-4aed-81be-fac01ae8c611") };
        JsonObject bad = Paragraph("Invalid target", target.Id);
        JsonObject mark = bad["content"]![0]!["marks"]![0]!.AsObject();
        JsonObject attributes = mark["attrs"]!.AsObject();
        if (corruption == "uppercase") { attributes["pageId"] = target.Id.ToString("D").ToUpperInvariant(); }
        if (corruption == "missing") { attributes.Remove("pageId"); }
        if (corruption == "number") { attributes["pageId"] = 7; }
        if (corruption == "empty") { attributes["pageId"] = Guid.Empty.ToString("D"); }
        if (corruption == "attrs-missing") { mark.Remove("attrs"); }
        if (corruption == "attrs-number") { mark["attrs"] = 7; }
        PageDto source = Page(Document(bad, Paragraph("Valid target", target.Id))) with { SpaceId = target.SpaceId };
        NoteGraphSnapshot graph = NoteGraph.Create([Space(target.SpaceId)], [source, target]);
        Assert.Empty(graph.Edges);
        Assert.Equal(1, graph.UnreadableDocuments);
    }

    /// <summary>The exact shared aggregate fixtures retain the renderer/native boundary decisions in graph projection.</summary>
    [Theory]
    [InlineData("aggregate-exact.json", 0)]
    [InlineData("aggregate-over.json", 1)]
    [InlineData("legacy-many.json", 0)]
    public void SharedAggregateFixturesHaveMatchingProjectionDecisions(string fixture, int unreadable)
    {
        string resource = "GraphProjection." + fixture;
        using Stream stream = typeof(ProjectionTests).Assembly.GetManifestResourceStream(resource)!;
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        string raw = reader.ReadToEnd();
        PageDto page = Page(Document(Paragraph("Placeholder"))) with { ContentJson = raw };
        Assert.Equal(unreadable, NoteGraph.Create([Space(page.SpaceId)], [page]).UnreadableDocuments);
        Assert.Equal(raw, page.ContentJson);
    }

    /// <summary>The known version-three aggregate/depth/raw bounds fail per page without truncating accepted semantics.</summary>
    [Theory]
    [InlineData("depth")]
    [InlineData("aggregate")]
    [InlineData("raw")]
    [InlineData("unicode")]
    public void VersionThreeBudgetsRefuseBeforeProjection(string budget)
    {
        JsonObject doc = Document(Shape("Budget marker"));
        if (budget == "depth")
        {
            JsonNode child = Paragraph("Budget marker");
            for (int i = 0; i < 48; i++)
            {
                child = new JsonObject { ["type"] = "blockquote", ["content"] = new JsonArray(child) };
            }
            doc = Document(child);
        }
        if (budget == "aggregate")
        {
            doc["content"] = new JsonArray(Enumerable.Range(0, 10000).Select(_ => (JsonNode)Paragraph("Budget marker")).ToArray());
        }
        string raw = Serialize(doc);
        if (budget == "raw")
        {
            raw += new string(' ', DocumentObjectContract.MaximumDocumentBytes + 1 - Encoding.UTF8.GetByteCount(raw));
        }
        if (budget == "unicode")
        {
            raw = raw.Replace("Budget marker", "Budget marker" + '\ud800', StringComparison.Ordinal);
        }
        PageDto page = Page(doc) with { ContentJson = raw };
        Assert.Empty(PageSearch.Search([page], "budget marker"));
        Assert.Equal(1, NoteGraph.Create([Space(page.SpaceId)], [page]).UnreadableDocuments);
    }

    /// <summary>Exactly bounded UTF-8 containing astral text remains accepted rather than measured through a reserialization.</summary>
    [Fact]
    public void ExactRawBudgetWithAstralTextIsAccepted()
    {
        JsonObject doc = Document(Shape("Astral marker 🩺"));
        string raw = Serialize(doc);
        raw += new string(' ', DocumentObjectContract.MaximumDocumentBytes - Encoding.UTF8.GetByteCount(raw));
        PageDto page = Page(doc) with { ContentJson = raw };
        Assert.Same(page, Assert.Single(PageSearch.Search([page], "astral marker")).Page);
        Assert.Equal(0, NoteGraph.Create([Space(page.SpaceId)], [page]).UnreadableDocuments);
    }

    /// <summary>The old two-MiB envelope and opaque nonreserved fields remain readable for both legacy forms.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void LegacyEnvelopeAndUnknownFieldsAreRetained(int version)
    {
        JsonObject doc = Document(Paragraph("Legacy marker"));
        if (version == 1)
        {
            doc.Remove("attrs");
        }
        else
        {
            doc["attrs"]!["documentFormatVersion"] = 2;
        }
        doc["foreign"] = new JsonObject { ["value"] = "opaque" };
        string raw = Serialize(doc);
        raw += new string(' ', 2 * 1024 * 1024 - Encoding.UTF8.GetByteCount(raw));
        PageDto page = Page(doc) with { ContentJson = raw };
        Assert.Same(page, Assert.Single(PageSearch.Search([page], "legacy marker")).Page);
        Assert.Equal(0, NoteGraph.Create([Space(page.SpaceId)], [page]).UnreadableDocuments);
        Assert.Empty(PageSearch.Search([page with { ContentJson = raw + " " }], "legacy marker"));
    }

    /// <summary>A canceled projection never turns into an empty successful result.</summary>
    [Fact]
    public void CancellationRemainsObservable()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        PageDto page = Page(Document(Shape("Visible")));
        Assert.Throws<OperationCanceledException>(() => PageSearch.Search([page], "Visible", cancellationToken: cancellation.Token));
        Assert.Throws<OperationCanceledException>(() => NoteGraph.Create([Space(page.SpaceId)], [page], cancellationToken: cancellation.Token));
    }

    private static JsonObject Document(params JsonNode[] content) => new()
    {
        ["type"] = "doc",
        ["attrs"] = new JsonObject { ["documentFormatVersion"] = 3, ["layout"] = new JsonObject { ["widthUm"] = 210000, ["heightUm"] = 297000, ["marginTopUm"] = 20000, ["marginRightUm"] = 20000, ["marginBottomUm"] = 20000, ["marginLeftUm"] = 20000 } },
        ["content"] = new JsonArray(content),
    };
    private static JsonObject Paragraph(string value, Guid? target = null)
    {
        JsonObject text = new() { ["type"] = "text", ["text"] = value };
        if (target.HasValue)
        {
            text["marks"] = new JsonArray(new JsonObject { ["type"] = "noteLink", ["attrs"] = new JsonObject { ["pageId"] = target.Value.ToString("D") } });
        }
        return new JsonObject { ["type"] = "paragraph", ["content"] = new JsonArray(text) };
    }
    private static JsonObject Shape(string text) => new()
    {
        ["type"] = "drawing",
        ["attrs"] = new JsonObject { ["drawing"] = new JsonObject { ["kind"] = "rectangle", ["alignment"] = "left", ["widthUm"] = 40000, ["heightUm"] = 30000, ["strokeWidthUm"] = 1000, ["strokeColor"] = "#Ab12Cd", ["fillColor"] = null, ["text"] = text } },
    };
    private static JsonObject Equation(string source) => new()
    {
        ["type"] = "equation",
        ["attrs"] = new JsonObject { ["equation"] = JsonNode.Parse(EquationDataContract.Serialize(EquationDataContract.Parse(source))) },
    };
    private static JsonObject Box(JsonNode child) => new()
    {
        ["type"] = "textBox",
        ["attrs"] = new JsonObject { ["layout"] = new JsonObject { ["alignment"] = "left", ["widthUm"] = 80000, ["minHeightUm"] = 40000, ["strokeWidthUm"] = 1000, ["strokeColor"] = "#000000", ["fillColor"] = null, ["paddingUm"] = 2000 } },
        ["content"] = new JsonArray(child),
    };
    private static string Serialize(JsonNode value) => value.ToJsonString(JsonOptions);
    private static PageDto Page(JsonObject document) => new(Guid.NewGuid(), Guid.NewGuid(), null, "Neutral title", Serialize(document), 1, false, DateTimeOffset.UtcNow);
    private static SpaceDto Space(Guid id) => new(id, "Synthetic", 1, false, DateTimeOffset.UtcNow);
}
