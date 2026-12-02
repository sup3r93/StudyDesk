using System.Collections;
using System.Globalization;
using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Search;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Search;

/// <summary>Verifies offline phrase search against readable documents without exposing hidden attributes or changing pages.</summary>
public sealed class PageSearchTests
{
    /// <summary>Verifies Italian and English matching with canonical accents, invariant case and normalized whitespace.</summary>
    [Theory]
    [InlineData("Città e PERCHÉ", "citta e perche")]
    [InlineData("Caffe\u0300 e cuore", "CAFFÈ E CUORE")]
    [InlineData("Clinical assessment", "CLINICAL ASSESSMENT")]
    [InlineData("pressione\n\t arteriosa", "  PRESSIONE  \tARTERIOSA  ")]
    public void MatchingUsesDocumentedUnicodeAndWhitespaceRules(string text, string query)
    {
        PageDto page = Page("Unrelated", Document(text));
        Assert.Same(page, Assert.Single(PageSearch.Search([page], query)).Page);
    }

    /// <summary>Verifies matching is independent of the caller's Windows culture.</summary>
    [Fact]
    public void MatchingDoesNotUseTheCurrentCulture()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Single(PageSearch.Search([Page("Clinical", Document("Test"))], "CLINICAL"));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>Verifies title/body/source ranking and stable relative order without sorting the supplied list.</summary>
    [Fact]
    public void TitlesRankFirstThenBodiesThenSourcesWithStableTies()
    {
        PageDto source = WithSource(Page("Source only", Document("Other")), new PageSourceDto { Id = Guid.NewGuid(), Title = "Heart source" });
        PageDto bodyFirst = Page("Body first", Document("Heart rhythm"));
        PageDto titleFirst = Page("Heart title first", Document("Other"));
        PageDto bodySecond = Page("Body second", Document("Heart sounds"));
        PageDto titleSecond = Page("Heart title second", Document("Other"));
        PageDto[] pages = [source, bodyFirst, titleFirst, bodySecond, titleSecond];
        Assert.Equal([titleFirst, titleSecond, bodyFirst, bodySecond, source], PageSearch.Search(pages, "heart").Select(hit => hit.Page));
        Assert.Equal([titleFirst, titleSecond], PageSearch.Search(pages, "heart", 2).Select(hit => hit.Page));
        Assert.Same(source, pages[0]);
    }

    /// <summary>Verifies adjacent formatted text runs stay joined while blocks and explicit line breaks become readable spaces.</summary>
    [Fact]
    public void EditorTraversalPreservesVisibleInlineAndBlockText()
    {
        const string document = """
            {"type":"doc","content":[
              {"type":"paragraph","content":[{"type":"text","text":"car"},{"type":"text","text":"dio","marks":[{"type":"bold"}]}]},
              {"type":"paragraph","content":[{"type":"text","text":"respiro"},{"type":"hardBreak"},{"type":"text","text":"regolare"}]}
            ]}
            """;
        PageSearchHit hit = Assert.Single(PageSearch.Search([Page("Other", document)], "CARDIO RESPIRO REGOLARE"));
        Assert.Equal("cardio respiro regolare", hit.Snippet);
    }

    /// <summary>Verifies URLs, credentials, alternate image text and technical JSON fields never enter the body index or excerpt.</summary>
    [Theory]
    [InlineData("private-token-marker")]
    [InlineData("hidden-alt-marker")]
    [InlineData("paragraph")]
    [InlineData("technical-marker")]
    [InlineData("ignored-payload-marker")]
    public void EditorAttributesAndTechnicalFieldsAreExcluded(string query)
    {
        const string document = """
            {"type":"doc","technical-marker":"ignored-payload-marker","content":[
              {"type":"paragraph","content":[{"type":"text","text":"Visible explanation","marks":[{"type":"link","attrs":{"href":"https://example.invalid/?token=private-token-marker"}}]}]},
              {"type":"image","attrs":{"src":"https://example.invalid/private-token-marker","alt":"hidden-alt-marker","content":[{"type":"text","text":"ignored-payload-marker"}]}}
            ]}
            """;
        PageDto page = Page("Other", document);
        Assert.Empty(PageSearch.Search([page], query));
        Assert.Equal("Visible explanation", Assert.Single(PageSearch.Search([page], "visible")).Snippet);
    }

    /// <summary>Verifies each requested supported reference field is searchable without indexing the reference URL.</summary>
    [Theory]
    [InlineData("title")]
    [InlineData("authors")]
    [InlineData("publisher")]
    [InlineData("doi")]
    [InlineData("notes")]
    public void SupportedReferenceFieldsAreSearchable(string field)
    {
        PageSourceDto source = new() { Id = Guid.NewGuid(), Title = "Ordinary reference" };
        source = field switch
        {
            "title" => source with { Title = "Riferimento Città" },
            "authors" => source with { Authors = "Autrice Città" },
            "publisher" => source with { Publisher = "Editore Città" },
            "doi" => source with { Doi = "10.0000/città" },
            "notes" => source with { Notes = "Nota Città" },
            _ => throw new InvalidOperationException("Unknown fixture field."),
        };
        PageSearchHit hit = Assert.Single(PageSearch.Search([WithSource(Page("Other", Document("Other")), source)], "CITTA"));
        Assert.Contains("Città", hit.Snippet, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Verifies source URL query parameters and unrequested metadata fields are not searchable or displayed.</summary>
    [Fact]
    public void ReferenceUrlAndTechnicalMetadataAreExcluded()
    {
        PageDto page = WithSource(Page("Other", Document("Other")), new PageSourceDto
        {
            Id = Guid.NewGuid(),
            Title = "Useful reference",
            Url = "https://example.invalid/?token=secret-url-marker",
            Kind = "lecture",
            Pages = "hidden-page-marker",
        });
        Assert.Empty(PageSearch.Search([page], "secret-url-marker"));
        Assert.Empty(PageSearch.Search([page], "lecture"));
        Assert.Empty(PageSearch.Search([page], "hidden-page-marker"));
        Assert.Empty(PageSearch.Search([page], "formatVersion"));
        Assert.Equal("Useful reference", Assert.Single(PageSearch.Search([page], "useful")).Snippet);
    }

    /// <summary>Verifies unsupported or malformed metadata stays opaque while title and body search remain available.</summary>
    [Theory]
    [InlineData("{\"formatVersion\":2,\"sources\":[{\"title\":\"Opaque marker\"}]}")]
    [InlineData("{\"formatVersion\":1,\"unknown\":\"Opaque marker\"}")]
    [InlineData("{broken Opaque marker")]
    [InlineData("{\"formatVersion\":1,\"sources\":[{\"id\":\"00000000-0000-0000-0000-000000000001\",\"title\":\"\\uD800\"}]}")]
    public void UnknownAndMalformedMetadataIsNotReinterpreted(string metadata)
    {
        PageDto page = Page("Visible title", Document("Visible body")) with { StudyDataJson = metadata };
        Assert.Empty(PageSearch.Search([page], "opaque marker"));
        Assert.Single(PageSearch.Search([page], "visible title"));
        Assert.Single(PageSearch.Search([page], "visible body"));
        Assert.Equal(metadata, page.StudyDataJson);
    }

    /// <summary>Verifies malformed editor syntax or shape cannot break searches in other fields or other pages.</summary>
    [Theory]
    [InlineData("{broken body-marker")]
    [InlineData("{\"text\":\"body-marker\"}")]
    [InlineData("{\"type\":\"doc\",\"content\":false}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"text\",\"text\":42}]}")]
    [InlineData("[]")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"text\",\"text\":\"\\uD800\"}]}")]
    public void MalformedBodiesAreSkippedWithoutBreakingOtherFields(string content)
    {
        PageDto page = WithSource(Page("Title marker", content), new PageSourceDto { Id = Guid.NewGuid(), Title = "Source marker" });
        Assert.Empty(PageSearch.Search([page], "body-marker"));
        Assert.Single(PageSearch.Search([page], "title marker"));
        Assert.Single(PageSearch.Search([page], "source marker"));
        Assert.Single(PageSearch.Search([page, Page("Other", Document("body-marker"))], "body-marker"));
    }

    /// <summary>Verifies size and nesting bounds skip an unsafe body without losing searches in titles or other pages.</summary>
    [Fact]
    public void ExcessiveBodySizeAndDepthAreSkipped()
    {
        string oversized = Document(new string('x', 2 * 1024 * 1024) + "body-marker");
        string deep = "{\"type\":\"doc\",\"content\":["
            + string.Concat(Enumerable.Repeat("{\"type\":\"paragraph\",\"content\":[", 70))
            + "{\"type\":\"text\",\"text\":\"body-marker\"}"
            + string.Concat(Enumerable.Repeat("]}", 70)) + "]}";
        PageDto[] pages = [Page("Oversized title", oversized), Page("Deep title", deep)];
        Assert.Empty(PageSearch.Search(pages, "body-marker"));
        Assert.Equal(2, PageSearch.Search(pages, "title").Count);
    }

    /// <summary>Verifies the default and maximum result caps do not drop or reorder earlier matching pages.</summary>
    [Fact]
    public void DefaultAndMaximumCapsRetainStableFirstMatches()
    {
        PageDto[] pages = Enumerable.Range(0, 510).Select(index => Page($"Match {index}", "{}")).ToArray();
        Assert.Equal(pages.Take(100), PageSearch.Search(pages, "match").Select(hit => hit.Page));
        Assert.Equal(pages.Take(500), PageSearch.Search(pages, "match", 500).Select(hit => hit.Page));
        Assert.Equal(pages.Take(500), PageSearch.Search(pages, "", 500).Select(hit => hit.Page));
    }

    /// <summary>Verifies empty normalized queries retain the supplied order and original page references, including caller-selected trash.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\t ")]
    public void EmptyQueryReturnsOriginalOrderLimited(string query)
    {
        PageDto first = Page(" First   title ", "malformed");
        PageDto second = Page("Second", "{}") with { IsTrashed = true };
        IReadOnlyList<PageSearchHit> hits = PageSearch.Search([first, second, Page("Third", "{}")], query, 2);
        Assert.Equal([first, second], hits.Select(hit => hit.Page));
        Assert.Same(first, hits[0].Page);
        Assert.Equal("First title", hits[0].Snippet);
    }

    /// <summary>Verifies limits are validated before processing any page.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(501)]
    public void InvalidResultLimitsAreRejected(int limit) => Assert.Throws<ArgumentOutOfRangeException>(() => PageSearch.Search([], "", limit));

    /// <summary>Verifies both inclusive limit boundaries work and a query is bounded after whitespace normalization.</summary>
    [Fact]
    public void QueryAndResultBoundsAreEnforcedPredictably()
    {
        PageDto page = Page(new string('x', 200), "{}");
        Assert.Single(PageSearch.Search([page], new string('x', 200), 1));
        Assert.Single(PageSearch.Search([page], new string('x', 200), 500));
        Assert.Throws<ArgumentException>(() => PageSearch.Search([page], new string('x', 201)));
        Assert.Single(PageSearch.Search([page], "\t" + new string(' ', 600) + new string('x', 200) + "\n"));
    }

    /// <summary>Verifies caller programming errors are reported explicitly instead of silently changing the search scope.</summary>
    [Fact]
    public void NullInputsAreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => PageSearch.Search(null!, "query"));
        Assert.Throws<ArgumentNullException>(() => PageSearch.Search([], null!));
        Assert.Throws<ArgumentException>(() => PageSearch.Search([null!], "query"));
    }

    /// <summary>Verifies excerpts stay bounded, show the actual match and never split a supplementary Unicode character.</summary>
    [Fact]
    public void SnippetsContainReadableMatchWithinTheBound()
    {
        string prefix = string.Concat(Enumerable.Repeat("caffè 😀 ", 45));
        string body = prefix + "Needle marker" + new string('z', 300);
        PageSearchHit hit = Assert.Single(PageSearch.Search([Page("Other", Document(body))], "needle marker"));
        Assert.InRange(hit.Snippet.Length, 1, 160);
        Assert.Contains("Needle marker", hit.Snippet, StringComparison.Ordinal);
        Assert.StartsWith("…", hit.Snippet, StringComparison.Ordinal);
        Assert.EndsWith("…", hit.Snippet, StringComparison.Ordinal);
        Assert.DoesNotContain("\"type\"", hit.Snippet, StringComparison.Ordinal);
        for (int index = 0; index < hit.Snippet.Length; index++)
        {
            if (char.IsHighSurrogate(hit.Snippet[index])) { Assert.True(index + 1 < hit.Snippet.Length && char.IsLowSurrogate(hit.Snippet[++index])); }
            else { Assert.False(char.IsLowSurrogate(hit.Snippet[index])); }
        }
    }

    /// <summary>Verifies no search path mutates documents, metadata, revisions, timestamps or caller ordering.</summary>
    [Fact]
    public void SearchDoesNotMutateAnyInputData()
    {
        PageDto page = WithSource(Page("Città title", Document("Body text")), new PageSourceDto { Id = Guid.NewGuid(), Title = "Source text" });
        PageDto copy = page with { };
        PageDto[] pages = [page];
        foreach (string query in new[] { "citta", "body", "source", "absent", "" }) { PageSearch.Search(pages, query); }
        Assert.Equal(copy, page);
        Assert.Same(page, pages[0]);
    }

    /// <summary>Verifies cancellation is observed before and during traversal, without requiring any storage or timing race.</summary>
    [Fact]
    public void CancellationStopsTraversal()
    {
        using CancellationTokenSource canceled = new();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => PageSearch.Search([], "query", cancellationToken: canceled.Token));
        using CancellationTokenSource during = new();
        CancellingPages pages = new(Page("Other", Document("Other")), during);
        Assert.Throws<OperationCanceledException>(() => PageSearch.Search(pages, "query", cancellationToken: during.Token));
        Assert.Equal(3, pages.Reads);
    }

    /// <summary>Creates an independent page without involving storage or installed application state.</summary>
    private static PageDto Page(string title, string content) => new(Guid.NewGuid(), Guid.NewGuid(), null, title, content, 1, false, DateTimeOffset.UnixEpoch);

    /// <summary>Builds the actual editor JSON shape, retaining correct JSON escaping for authored Unicode text.</summary>
    private static string Document(string text) => JsonSerializer.Serialize(new
    {
        type = "doc",
        content = new[] { new { type = "paragraph", content = new[] { new { type = "text", text } } } },
    });

    /// <summary>Adds a validated reference through the production codec instead of duplicating its serialization.</summary>
    private static PageDto WithSource(PageDto page, PageSourceDto source) => page with
    {
        StudyDataJson = StudyDataCodec.Serialize(new PageStudyDataDto { Sources = [source] }),
    };

    /// <summary>Requests cancellation deterministically while the search reads a page list.</summary>
    private sealed class CancellingPages(PageDto page, CancellationTokenSource cancellation) : IReadOnlyList<PageDto>
    {
        /// <summary>Reports how many page entries the search has inspected.</summary>
        public int Reads { get; private set; }

        /// <summary>Provides enough entries to prove traversal stops at the cancellation boundary.</summary>
        public int Count => 20;

        /// <summary>Cancels during the third page access without using sleeps or a thread race.</summary>
        public PageDto this[int index]
        {
            get
            {
                if (index is < 0 or >= 20) { throw new ArgumentOutOfRangeException(nameof(index)); }
                Reads++;
                if (Reads == 3) { cancellation.Cancel(); }
                return page;
            }
        }

        /// <summary>Enumerates the fixture if requested by a consumer outside the indexed search.</summary>
        public IEnumerator<PageDto> GetEnumerator()
        {
            for (int index = 0; index < Count; index++) { yield return this[index]; }
        }

        /// <summary>Supports the nongeneric collection interface without a separate traversal implementation.</summary>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
