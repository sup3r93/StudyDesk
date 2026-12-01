using System.Text;
using System.Text.Json;
using System.Xml;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Export;
using Xunit;
using static StudyDesk.Desktop.Core.Tests.Export.DocxInspection;

namespace StudyDesk.Desktop.Core.Tests.Export;

/// <summary>Checks privacy, explicit feature fallbacks and resource limits through the real shared parser and binary exporter.</summary>
public sealed class DocxExportBoundaryTests
{
    /// <summary>Sensitive source notes and progress require independent explicit opt-ins; every other source field remains available.</summary>
    [Fact]
    public void SourceNotesAndProgressArePrivateByDefaultAndInputStaysUnchanged()
    {
        PageSourceDto source = new()
        {
            Id = Guid.NewGuid(),
            Kind = "article",
            Title = "Provenance Ω",
            Authors = "Author sentinel",
            Publisher = "Publisher sentinel",
            PublicationYear = 2020,
            Url = "https://example.invalid/reference?a=1&b=2",
            Doi = "10.1234/example",
            Pages = "12–14",
            AccessedOn = new DateOnly(2020, 3, 1),
            Notes = "Private note sentinel\nSecond private line",
        };
        PageStudyDataDto study = new()
        {
            Sources = new[] { source },
            Progress = new StudyProgressDto { Status = "in_progress", Percent = 35, NextReviewDate = new DateOnly(2027, 4, 2) },
        };
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("Body sentinel"))))
            with
        { StudyDataJson = StudyDataCodec.Serialize(study) };
        var original = page with { };
        BinaryDocumentExportResult normal = DocxExporter.Export(page, new DocumentExportOptions { Language = "en" });
        string readable = Readable(Document(normal));
        foreach (string field in new[] { source.Id.ToString("D"), "Article", source.Title, source.Authors, source.Publisher, "2020", source.Url, source.Doi, source.Pages, "2020-03-01" })
        {
            Assert.Contains(field, readable, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("Private note sentinel", readable, StringComparison.Ordinal);
        Assert.DoesNotContain("2027-04-02", readable, StringComparison.Ordinal);
        Assert.Contains("source_notes_omitted", normal.WarningCodes); Assert.Contains("progress_omitted", normal.WarningCodes);
        BinaryDocumentExportResult explicitPrivate = DocxExporter.Export(page, new DocumentExportOptions { Language = "en", IncludeSourceNotes = true, IncludeProgress = true });
        string complete = Readable(Document(explicitPrivate));
        Assert.Contains(source.Notes, complete, StringComparison.Ordinal); Assert.Contains("Study progress", complete, StringComparison.Ordinal);
        Assert.Contains("35%", complete, StringComparison.Ordinal); Assert.Contains("2027-04-02", complete, StringComparison.Ordinal);
        Assert.DoesNotContain("source_notes_omitted", explicitPrivate.WarningCodes); Assert.DoesNotContain("progress_omitted", explicitPrivate.WarningCodes);
        BinaryDocumentExportResult bodyOnly = DocxExporter.Export(page, new DocumentExportOptions { IncludeSources = false, IncludeSourceNotes = true });
        Assert.DoesNotContain(source.Title, Readable(Document(bodyOnly)), StringComparison.Ordinal);
        Assert.Contains("sources_omitted", bodyOnly.WarningCodes); Assert.DoesNotContain("source_notes_omitted", bodyOnly.WarningCodes);
        Assert.Equal(original, page);
    }

    /// <summary>The new shared privacy flag has the same meaning for text exports; an explicit true preserves the authorized complete-source behavior.</summary>
    [Theory]
    [InlineData(DocumentExportFormat.Markdown)]
    [InlineData(DocumentExportFormat.StandaloneHtml)]
    public void SourceNoteOptInAlsoAppliesToExistingFormats(DocumentExportFormat format)
    {
        var page = ExportFixtures.Page(ExportFixtures.Document()) with
        {
            StudyDataJson = StudyDataCodec.Serialize(new PageStudyDataDto
            {
                Sources = new[] { new PageSourceDto { Id = Guid.NewGuid(), Kind = "book", Title = "Public source", Notes = "Sensitive sentinel" } },
            })
        };
        DocumentExportResult normal = DocumentExporter.Export(page, format);
        Assert.DoesNotContain("Sensitive sentinel", normal.Text, StringComparison.Ordinal); Assert.Contains("source_notes_omitted", normal.WarningCodes);
        DocumentExportResult included = DocumentExporter.Export(page, format, new DocumentExportOptions { IncludeSourceNotes = true });
        Assert.Contains("Sensitive sentinel", included.Text, StringComparison.Ordinal); Assert.DoesNotContain("source_notes_omitted", included.WarningCodes);
    }

    /// <summary>Q/A, real diagram edges, internal links, HTTP links and images have explicit readable fallbacks rather than hidden or active content.</summary>
    [Theory]
    [InlineData("it", "Domanda", "Risposta", "Immagine non incorporata")]
    [InlineData("en", "Question", "Answer", "Image not embedded")]
    public void StructuredAtomsAndLinksRemainExplicitAndInert(string language, string questionLabel, string answerLabel, string imageLabel)
    {
        string rootId = new('a', 32), childId = new('b', 32), noteId = Guid.NewGuid().ToString("D");
        object diagram = new
        {
            type = "guidedDiagram",
            attrs = new
            {
                kind = "hierarchy",
                elements = new[]
        {
            new { id = rootId, label = "Root Ω", parentId = (string?)null }, new { id = childId, label = "Child 🩺", parentId = (string?)rootId },
        }
            }
        };
        string json = ExportFixtures.Document(new { type = "questionAnswer", attrs = new { question = "Saved question sentinel", answer = "Saved answer sentinel" } }, diagram,
            ExportFixtures.Paragraph(ExportFixtures.Text("Internal reference", new { type = "noteLink", attrs = new { pageId = noteId } }),
                ExportFixtures.Text("Web reference", new { type = "link", attrs = new { href = "https://example.invalid/path?a=1&b=2", title = "Link title sentinel", target = "_blank" } })),
            new { type = "image", attrs = new { src = "data:image/png;base64,iVBORw0KGgo=", alt = "Image alt sentinel", title = "Image title sentinel", width = "120px", height = 50 } },
            new { type = "codeBlock", attrs = new { language = "csharp" }, content = new[] { ExportFixtures.Text("if (a < b) {\n\treturn;\n}") } },
            new { type = "blockquote", content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Quoted sentinel")) } },
            new { type = "studyCallout", attrs = new { tone = "warning" }, content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Callout sentinel")) } });
        var page = ExportFixtures.Page(json) with { IsTrashed = true };
        BinaryDocumentExportResult result = DocxExporter.Export(page, new DocumentExportOptions { Language = language });
        var document = Document(result);
        string readable = Readable(document);
        foreach (string text in new[] { questionLabel, answerLabel, "Saved question sentinel", "Saved answer sentinel", "Root Ω", "Child 🩺", rootId + " → " + childId,
            noteId, "https://example.invalid/path?a=1&b=2", "Link title sentinel", imageLabel, "Image alt sentinel", "Image title sentinel", "120px", "50",
            "if (a < b) {\n\treturn;\n}", "Quoted sentinel", "Callout sentinel" }) { Assert.Contains(text, readable, StringComparison.Ordinal); }
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName is "hyperlink" or "drawing" or "instrText" or "object");
        foreach (string warning in new[] { "question_answer_layout_simplified", "diagram_layout_simplified", "internal_links_inert", "docx_links_inert", "docx_images_omitted", "link_presentation_simplified", "trashed_page" })
        {
            Assert.Contains(warning, result.WarningCodes);
        }
        Assert.DoesNotContain("data:image", document.ToString(), StringComparison.Ordinal); Assert.Equal(json, page.ContentJson);
    }

    /// <summary>The shared schema/URI boundary also protects the new public entry point and errors never contain private input.</summary>
    [Theory]
    [InlineData("{\"type\":\"doc\",\"attrs\":{\"futureOption\":\"Private sentinel\"}}", "unsupported_schema")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"Private sentinel\",\"marks\":[{\"type\":\"link\",\"attrs\":{\"href\":\"javascript:alert(1)\"}}]}]}]}", "unsafe_uri")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"image\",\"attrs\":{\"src\":\"https://example.invalid/Private-sentinel.png\"}}]}", "invalid_image")]
    public void UnsafeOrFutureInputIsRefusedWithGenericErrors(string json, string code)
    {
        DocumentExportException error = Assert.Throws<DocumentExportException>(() => DocxExporter.Export(ExportFixtures.Page(json)));
        Assert.Equal(code, error.Code); Assert.DoesNotContain("Private", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Future study metadata cannot disappear silently, even when the document body itself is known.</summary>
    [Fact]
    public void FutureMetadataNeedsExplicitOmissionAndCallerContractsAreChecked()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document()) with { StudyDataJson = "{\"formatVersion\":2,\"futureField\":\"Private sentinel\"}" };
        Assert.Equal("unsupported_study_data", Assert.Throws<DocumentExportException>(() => DocxExporter.Export(page)).Code);
        Assert.Contains("study_data_omitted", DocxExporter.Export(page, new DocumentExportOptions { IncludeSources = false }).WarningCodes);
        Assert.Throws<ArgumentNullException>(() => DocxExporter.Export(null!));
        Assert.Equal("not_document", Assert.Throws<DocumentExportException>(() => DocxExporter.Export(page with { ItemKind = PageItemKinds.Folder })).Code);
        Assert.Equal("invalid_options", Assert.Throws<DocumentExportException>(() => DocxExporter.Export(page, new DocumentExportOptions { Language = "de" })).Code);
    }

    /// <summary>XML-forbidden scalars and malformed UTF-16 are refused distinctly instead of being escaped incorrectly or replaced.</summary>
    [Fact]
    public void InvalidXmlCharactersNeverBecomeReplacementText()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("XML forbidden \uFFFE"))));
        Assert.Equal("unsupported_xml_character", Assert.Throws<DocumentExportException>(() => DocxExporter.Export(page)).Code);
        Assert.Equal("invalid_document", Assert.Throws<DocumentExportException>(() => DocxExporter.Export(page with { Title = "\uD800" })).Code);
    }

    /// <summary>The expanded XML cap is enforced even for highly compressible content whose JSON fits the input cap.</summary>
    [Fact]
    public void InputAndExpandedPackageOutputAreBoundedIndependently()
    {
        var tooLarge = ExportFixtures.Page(new string(' ', 1048577));
        Assert.Equal("limit_exceeded", Assert.Throws<DocumentExportException>(() => DocxExporter.Export(tooLarge)).Code);
        string json = ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text(string.Concat(Enumerable.Repeat("x\t", 240000)))));
        Assert.True(Encoding.UTF8.GetByteCount(json) < 1048576);
        Assert.Equal("limit_exceeded", Assert.Throws<DocumentExportException>(() => DocxExporter.Export(ExportFixtures.Page(json))).Code);
    }

    /// <summary>Cancellation stops the public operation and an already-started actual XML part write, without changing its source.</summary>
    [Fact]
    public void CancellationStopsPublicExportAndActiveXmlSerialization()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("Unchanged sentinel"))));
        var original = page with { };
        using CancellationTokenSource before = new(); before.Cancel();
        Assert.Throws<OperationCanceledException>(() => DocxExporter.Export(page, cancellationToken: before.Token));
        using CancellationTokenSource during = new();
        DocxPackage package = new(during.Token);
        Assert.Throws<OperationCanceledException>(() => package.AddXml("word/document.xml", writer =>
        {
            writer.WriteStartElement("document"); writer.WriteString("First real write"); writer.Flush();
            during.Cancel(); writer.WriteString("Second real write"); writer.Flush();
        }));
        Assert.Equal(original, page);
    }
}
