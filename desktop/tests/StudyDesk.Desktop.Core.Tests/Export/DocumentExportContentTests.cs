using System.Net;
using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Export;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Export;

/// <summary>Checks actual saved structures, provenance and opt-in private metadata in both exchange formats.</summary>
public sealed class DocumentExportContentTests
{
    /// <summary>Nested blocks, checklists, multiline code and complex table cells remain readable without losing any saved text.</summary>
    [Theory]
    [InlineData(DocumentExportFormat.Markdown)]
    [InlineData(DocumentExportFormat.StandaloneHtml)]
    public void RealBlockStructuresAndComplexTablesRetainEverySavedText(DocumentExportFormat format)
    {
        object item = new { type = "listItem", content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Nested list text")) } };
        object table = new
        {
            type = "table",
            content = new object[]
            {
                new { type = "tableRow", content = new[] { new { type = "tableHeader", attrs = new { colspan = 2, rowspan = 1, colwidth = new[] { 120, 120 } }, content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Table heading")) } } } },
                new { type = "tableRow", content = new object[]
                {
                    new { type = "tableCell", content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("First cell")), new { type = "bulletList", content = new[] { item } } } },
                    new { type = "tableCell", content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Second cell 🩺")) } },
                } },
            },
        };
        var page = ExportFixtures.Page(ExportFixtures.Document(
            new { type = "heading", attrs = new { level = 2, textAlign = "center", lineHeight = 1.5 }, content = new[] { ExportFixtures.Text("Heading Ω") } },
            new { type = "blockquote", content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Quoted user text")) } },
            new
            {
                type = "taskList",
                content = new[]
            {
                new { type = "taskItem", attrs = new { @checked = true }, content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Done")) } },
                new { type = "taskItem", attrs = new { @checked = false }, content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Todo")) } },
            }
            },
            new { type = "codeBlock", attrs = new { language = "C#" }, content = new[] { ExportFixtures.Text("line1\n```\n<script>literal code</script>") } },
            table, new { type = "pageBreak" }));
        string original = page.ContentJson;
        DocumentExportResult result = DocumentExporter.Export(page, format, new DocumentExportOptions { Language = "en", IncludeSourceNotes = true });
        string readable = WebUtility.HtmlDecode(result.Text);
        foreach (string text in new[] { "Heading Ω", "Quoted user text", "Done", "Todo", "Table heading", "Nested list text", "First cell", "Second cell 🩺", "Page break" })
        {
            Assert.Contains(text, readable, StringComparison.Ordinal);
        }
        if (format == DocumentExportFormat.StandaloneHtml)
        {
            Assert.Contains("<th colspan=\"2\" rowspan=\"1\"", result.Text, StringComparison.Ordinal);
            Assert.Contains("<blockquote>", result.Text, StringComparison.Ordinal);
            Assert.Contains("&lt;script&gt;literal code&lt;/script&gt;", result.Text, StringComparison.Ordinal);
            Assert.Contains("table_column_widths_simplified", result.WarningCodes);
        }
        else
        {
            Assert.Contains("- [x] Done", result.Text, StringComparison.Ordinal);
            Assert.Contains("- [ ] Todo", result.Text, StringComparison.Ordinal);
            Assert.Contains("````C#\nline1\n```\n<script>literal code</script>\n````", result.Text, StringComparison.Ordinal);
            Assert.Contains("2 × 1", result.Text, StringComparison.Ordinal);
            Assert.Contains("table_layout_simplified", result.WarningCodes);
        }
        Assert.Equal(original, page.ContentJson);
    }

    /// <summary>Saved answers always export, independent of the editor's transient folded view, and real node relationships are explicit.</summary>
    [Theory]
    [InlineData(DocumentExportFormat.Markdown)]
    [InlineData(DocumentExportFormat.StandaloneHtml)]
    public void QuestionAnswerAndGuidedDiagramIncludeBothAnswersAndActualRelationships(DocumentExportFormat format)
    {
        string root = new('a', 32), child = new('b', 32);
        var page = ExportFixtures.Page(ExportFixtures.Document(
            new { type = "questionAnswer", attrs = new { question = "Saved question Ω", answer = "Saved answer 🩺\nSecond answer line" } },
            new
            {
                type = "guidedDiagram",
                attrs = new
                {
                    kind = "hierarchy",
                    elements = new object[]
            {
                new { id = child, label = "Child written by user", parentId = root },
                new { id = root, label = "Root written by user", parentId = (string?)null },
            }
                }
            }));
        DocumentExportResult result = DocumentExporter.Export(page, format, new DocumentExportOptions { Language = "en", IncludeSourceNotes = true });
        string readable = WebUtility.HtmlDecode(result.Text);
        Assert.Contains("Saved question Ω", readable, StringComparison.Ordinal);
        Assert.Contains("Saved answer 🩺", readable, StringComparison.Ordinal);
        Assert.Contains("Second answer line", readable, StringComparison.Ordinal);
        Assert.Contains(root + " → " + child, readable, StringComparison.Ordinal);
        Assert.Contains("Child written by user", readable, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<details", result.Text, StringComparison.Ordinal);
        Assert.Contains("diagram_layout_simplified", result.WarningCodes);
    }

    /// <summary>Cycle closure and canonical note references are retained as inert readable relationships, without manufactured navigation.</summary>
    [Fact]
    public void CycleClosureAndRealNoteLinkRemainExplicitAndInert()
    {
        string first = new('a', 32), second = new('b', 32);
        Guid target = Guid.NewGuid();
        var page = ExportFixtures.Page(ExportFixtures.Document(
            ExportFixtures.Paragraph(ExportFixtures.Text("Target note label", new { type = "noteLink", attrs = new { pageId = target.ToString("D") } })),
            new
            {
                type = "guidedDiagram",
                attrs = new
                {
                    kind = "cycle",
                    elements = new[]
            {
                new { id = first, label = "First", parentId = (string?)null }, new { id = second, label = "Second", parentId = (string?)null },
            }
                }
            }));
        DocumentExportResult result = DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml, new DocumentExportOptions { Language = "en", IncludeSourceNotes = true });
        string readable = WebUtility.HtmlDecode(result.Text);
        Assert.Contains(first + " → " + second, readable, StringComparison.Ordinal);
        Assert.Contains(second + " → " + first, readable, StringComparison.Ordinal);
        Assert.Contains(target.ToString("D"), readable, StringComparison.Ordinal);
        Assert.Contains("Target note label", readable, StringComparison.Ordinal);
        Assert.DoesNotContain("href=", result.Text, StringComparison.Ordinal);
        Assert.Contains("internal_links_inert", result.WarningCodes);
    }

    /// <summary>All supported source fields export while owner-private progress stays out until explicitly enabled.</summary>
    [Fact]
    public void SourcesAreCompleteAndProgressRequiresExplicitOptIn()
    {
        PageSourceDto source = new()
        {
            Id = Guid.NewGuid(),
            Kind = "article",
            Title = "Source title Ω",
            Authors = "Author sentinel",
            Publisher = "Publisher sentinel",
            PublicationYear = 2020,
            Url = "https://example.invalid/source?a=1&b=2",
            Doi = "10.1234/example",
            Pages = "12–14",
            AccessedOn = new DateOnly(2020, 3, 1),
            Notes = "Source note sentinel\nSecond source note <tag>",
        };
        PageStudyDataDto study = new()
        {
            Sources = new[] { source },
            Progress = new StudyProgressDto { Status = "in_progress", Percent = 35, NextReviewDate = new DateOnly(2027, 4, 2), LastReviewedAt = DateTimeOffset.Parse("2026-11-01T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture) },
        };
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("User-authored body")))) with { StudyDataJson = StudyDataCodec.Serialize(study) };
        string originalStudy = page.StudyDataJson;
        DocumentExportResult normal = DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml, new DocumentExportOptions { Language = "en", IncludeSourceNotes = true });
        string readable = WebUtility.HtmlDecode(normal.Text);
        foreach (string text in new[] { source.Id.ToString("D"), "Article", source.Title, source.Authors, source.Publisher, "2020", source.Url, source.Doi, source.Pages, "2020-03-01", source.Notes })
        {
            Assert.Contains(text, readable, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("2027-04-02", normal.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Study progress", normal.Text, StringComparison.Ordinal);
        Assert.Contains("progress_omitted", normal.WarningCodes);
        DocumentExportResult optedIn = DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml, new DocumentExportOptions { Language = "en", IncludeProgress = true });
        Assert.Contains("Study progress", optedIn.Text, StringComparison.Ordinal);
        Assert.Contains("2027-04-02", optedIn.Text, StringComparison.Ordinal);
        Assert.Contains("35%", optedIn.Text, StringComparison.Ordinal);
        Assert.Contains("In progress", optedIn.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("progress_omitted", optedIn.WarningCodes);
        DocumentExportResult omitted = DocumentExporter.Export(page, DocumentExportFormat.Markdown, new DocumentExportOptions { IncludeSources = false });
        Assert.Contains("sources_omitted", omitted.WarningCodes);
        Assert.DoesNotContain("Source title", omitted.Text, StringComparison.Ordinal);
        Assert.Equal(originalStudy, page.StudyDataJson);
    }

    /// <summary>Equivalent valid JSON number spellings and ordinary HTML image dimension strings remain supported without copying arbitrary CSS.</summary>
    [Fact]
    public void NativeNumericSpellingsAndImageDimensionsAreHandledExplicitly()
    {
        const string json = "{\"type\":\"doc\",\"content\":[{\"type\":\"heading\",\"attrs\":{\"level\":2e0},\"content\":[{\"type\":\"text\",\"text\":\"Numeric heading\"}]},{\"type\":\"image\",\"attrs\":{\"src\":\"data:image/png;base64,iVBORw0KGgo=\",\"width\":\"120px\",\"height\":\"50%\"}}]}";
        DocumentExportResult result = DocumentExporter.Export(ExportFixtures.Page(json), DocumentExportFormat.StandaloneHtml);
        Assert.Contains("<h2>Numeric heading</h2>", result.Text, StringComparison.Ordinal);
        Assert.Contains("image_dimensions_simplified", result.WarningCodes);
        Assert.DoesNotContain("width=\"120px\"", result.Text, StringComparison.Ordinal);
    }
    /// <summary>Only generated labels change language; user content stays identical and trash exports are explicit.</summary>
    [Fact]
    public void GeneratedLabelsAreBilingualAndTrashIsNeverSilentlyHidden()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(new { type = "questionAnswer", attrs = new { question = "Question written by user", answer = "Answer written by user" } })) with { IsTrashed = true };
        DocumentExportResult italian = DocumentExporter.Export(page, DocumentExportFormat.Markdown);
        DocumentExportResult english = DocumentExporter.Export(page, DocumentExportFormat.Markdown, new DocumentExportOptions { Language = "en" });
        Assert.Contains("**Domanda**", italian.Text, StringComparison.Ordinal);
        Assert.Contains("**Question**", english.Text, StringComparison.Ordinal);
        Assert.Contains("Question written by user", italian.Text, StringComparison.Ordinal);
        Assert.Contains("Question written by user", english.Text, StringComparison.Ordinal);
        Assert.Contains("cestino", italian.Text, StringComparison.Ordinal);
        Assert.Contains("trash", english.Text, StringComparison.Ordinal);
        Assert.Contains("trashed_page", italian.WarningCodes);
        Assert.Contains("trashed_page", english.WarningCodes);
    }
}
