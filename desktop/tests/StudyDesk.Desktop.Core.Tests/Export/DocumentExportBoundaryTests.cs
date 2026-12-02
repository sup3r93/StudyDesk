using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Export;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Export;

/// <summary>Checks explicit future-schema refusals, resource bounds and cancellation without invoking storage or a renderer process.</summary>
public sealed class DocumentExportBoundaryTests
{
    /// <summary>Unknown envelopes, node types, attributes and marks are rejected rather than silently projected away.</summary>
    [Theory]
    [InlineData("{\"type\":\"doc\",\"formatVersion\":2,\"content\":[]}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"futureNode\"}]}")]
    [InlineData("{\"type\":\"doc\",\"attrs\":{\"futurePrintOption\":true},\"content\":[]}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"kept\",\"marks\":[{\"type\":\"futureMark\"}]}]}]}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"questionAnswer\",\"attrs\":{\"question\":\"Q\",\"answer\":\"A\",\"folded\":true}}]}")]
    [InlineData("{\"type\":\"doc\",\"type|attrs\":{},\"content\":[]}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"heading\",\"attrs\":{\"level|textAlign\":2}}]}")]
    public void FutureSchemaCannotDisappearSilently(string json)
    {
        Assert.Equal("unsupported_schema", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(ExportFixtures.Page(json), DocumentExportFormat.Markdown)).Code);
    }

    /// <summary>Duplicate fields, illegal child shapes and incomplete structured atoms cannot be mistaken for a complete export.</summary>
    [Theory]
    [InlineData("{\"type\":\"doc\",\"type\":\"doc\",\"content\":[]}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"text\",\"text\":\"orphan\"}]}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"questionAnswer\",\"attrs\":{\"question\":\"Q\"}}]}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":{}}]}")]
    public void MalformedStructureIsRejected(string json)
    {
        Assert.Equal("invalid_document", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(ExportFixtures.Page(json), DocumentExportFormat.StandaloneHtml)).Code);
    }

    /// <summary>Invalid UTF-16 or escaped unpaired surrogates are rejected, never replaced by a Unicode replacement character.</summary>
    [Fact]
    public void InvalidUnicodeCannotBeSilentlyReplaced()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("Valid"))));
        Assert.Equal("invalid_document", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page with { Title = "\uD800" }, DocumentExportFormat.Markdown)).Code);
        string invalidJson = "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"\\uD800\"}]}]}";
        Assert.Equal("invalid_document", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page with { ContentJson = invalidJson }, DocumentExportFormat.Markdown)).Code);
    }

    /// <summary>Future study metadata requires refusal when included, or an explicit omission warning when both study sections are excluded.</summary>
    [Fact]
    public void FutureStudyMetadataIsNeverPretendedToBeComplete()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("Readable body"))))
            with
        { StudyDataJson = "{\"formatVersion\":2,\"futureData\":{\"important\":true}}" };
        Assert.Equal("unsupported_study_data", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, DocumentExportFormat.Markdown)).Code);
        DocumentExportResult bodyOnly = DocumentExporter.Export(page, DocumentExportFormat.Markdown, new DocumentExportOptions { IncludeSources = false, IncludeProgress = false });
        Assert.Contains("Readable body", bodyOnly.Text, StringComparison.Ordinal);
        Assert.Contains("study_data_omitted", bodyOnly.WarningCodes);
        Assert.Equal("{\"formatVersion\":2,\"futureData\":{\"important\":true}}", page.StudyDataJson);
    }

    /// <summary>Input bytes, tree depth, node count and actual expanded Markdown output have independent fixed limits.</summary>
    [Fact]
    public void InputTreeAndExpandedOutputAreAllBounded()
    {
        var oversized = ExportFixtures.Page("{\"type\":\"doc\",\"content\":[],\"padding\":\"" + new string('x', 1048576) + "\"}");
        Assert.Equal("limit_exceeded", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(oversized, DocumentExportFormat.Markdown)).Code);
        string nested = "{\"type\":\"paragraph\"}";
        for (int index = 0; index < 49; index++) { nested = "{\"type\":\"blockquote\",\"content\":[" + nested + "]}"; }
        var tooDeep = ExportFixtures.Page("{\"type\":\"doc\",\"content\":[" + nested + "]}");
        Assert.Equal("limit_exceeded", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(tooDeep, DocumentExportFormat.StandaloneHtml)).Code);
        var tooMany = ExportFixtures.Page(ExportFixtures.Document(Enumerable.Range(0, 10000).Select(_ => ExportFixtures.Paragraph()).ToArray()));
        Assert.Equal("limit_exceeded", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(tooMany, DocumentExportFormat.StandaloneHtml)).Code);
        string large = ExportFixtures.NestedLists(14, string.Concat(Enumerable.Repeat("\nx", 300000)));
        Assert.True(Encoding.UTF8.GetByteCount(large) < 1048576);
        Assert.Equal("limit_exceeded", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(ExportFixtures.Page(large), DocumentExportFormat.Markdown)).Code);
    }

    /// <summary>Cancellation is honored before export and between real walker subtrees after traversal has already begun.</summary>
    [Fact]
    public void CancellationStopsExportAndActiveTraversalWithoutChangingThePage()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("First subtree Ω")),
            ExportFixtures.Paragraph(ExportFixtures.Text("Second subtree 🩺"))));
        string original = page.ContentJson;
        using CancellationTokenSource already = new();
        already.Cancel();
        Assert.Throws<OperationCanceledException>(() => DocumentExporter.Export(page, DocumentExportFormat.Markdown, cancellationToken: already.Token));
        using JsonDocument document = JsonDocument.Parse(page.ContentJson);
        using CancellationTokenSource during = new();
        DocumentExportReader reader = new(during.Token);
        JsonElement content = document.RootElement.GetProperty("content");
        Assert.Equal("paragraph", reader.Read(content[0], depth: 1).Type);
        during.Cancel();
        Assert.Throws<OperationCanceledException>(() => reader.Read(content[1], depth: 1));
        Assert.Equal(original, page.ContentJson);
    }
    /// <summary>Malformed diagrams are refused instead of inventing missing parents or silently breaking a cycle.</summary>
    [Fact]
    public void MissingDiagramParentIsNotInvented()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(new
        {
            type = "guidedDiagram",
            attrs = new
            {
                kind = "hierarchy",
                elements = new[]
        {
            new { id = new string('a', 32), label = "Root", parentId = (string?)null },
            new { id = new string('b', 32), label = "Child", parentId = (string?)new string('c', 32) },
        }
            }
        }));
        Assert.Equal("invalid_document", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, DocumentExportFormat.Markdown)).Code);
    }

    /// <summary>Folders, unknown categories, unsupported language and null input have explicit outcomes.</summary>
    [Fact]
    public void CallerContractsAreValidatedWithoutMutatingRecords()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document());
        Assert.Throws<ArgumentNullException>(() => DocumentExporter.Export(null!, DocumentExportFormat.Markdown));
        Assert.Equal("not_document", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page with { ItemKind = PageItemKinds.Folder }, DocumentExportFormat.Markdown)).Code);
        Assert.Equal("unsupported_schema", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page with { ItemKind = "future_kind" }, DocumentExportFormat.Markdown)).Code);
        Assert.Equal("invalid_options", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, DocumentExportFormat.Markdown, new DocumentExportOptions { Language = "de" })).Code);
        Assert.Equal("unsupported_format", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, (DocumentExportFormat)99)).Code);
    }
}
