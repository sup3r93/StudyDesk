using System.Text.Json;
using System.Xml.Linq;
using StudyDesk.Desktop.Core.Export;
using Xunit;
using static StudyDesk.Desktop.Core.Tests.Export.DocxInspection;

namespace StudyDesk.Desktop.Core.Tests.Export;

/// <summary>Checks the actual OPC graph, well-formed namespaced XML and semantic content of static DOCX exchange documents.</summary>
public sealed class DocxExportPackageTests
{
    private static readonly string[] PackagePartNames = ["[Content_Types].xml", "_rels/.rels", "word/_rels/document.xml.rels", "word/document.xml", "word/numbering.xml", "word/styles.xml"];
    /// <summary>The package is a non-macro document with a closed internal relationship graph and independently owned bytes.</summary>
    [Fact]
    public void PackageContainsOnlyDeclaredStaticPartsAndOwnedBytes()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("Package Ω 🩺"))));
        var original = page with { };
        BinaryDocumentExportResult result = DocxExporter.Export(page);
        Assert.Equal(".docx", result.Extension);
        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", result.MediaType);
        byte[] callerBytes = result.GetBytes(); callerBytes[0] = 0;
        Assert.Equal((byte)'P', result.GetBytes()[0]);
        Dictionary<string, XDocument> parts = Parts(result);
        Assert.Equal(PackagePartNames, parts.Keys.Order(StringComparer.Ordinal));
        XNamespace content = "http://schemas.openxmlformats.org/package/2006/content-types";
        XElement types = parts["[Content_Types].xml"].Root!;
        Assert.Equal(content + "Types", types.Name);
        Assert.Contains(types.Elements(content + "Override"), element => (string?)element.Attribute("PartName") == "/word/document.xml"
            && (string?)element.Attribute("ContentType") == "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml");
        foreach (XElement part in types.Elements(content + "Override")) { Assert.Contains(part.Attribute("PartName")!.Value[1..], parts.Keys); }
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XElement rootRelation = Assert.Single(parts["_rels/.rels"].Root!.Elements(rel + "Relationship"));
        Assert.Equal("word/document.xml", rootRelation.Attribute("Target")!.Value);
        Assert.EndsWith("/officeDocument", rootRelation.Attribute("Type")!.Value, StringComparison.Ordinal);
        foreach (string relPart in new[] { "_rels/.rels", "word/_rels/document.xml.rels" })
        {
            foreach (XElement relation in parts[relPart].Root!.Elements(rel + "Relationship"))
            {
                Assert.Null(relation.Attribute("TargetMode"));
                string target = relation.Attribute("Target")!.Value;
                Assert.DoesNotContain(":", target, StringComparison.Ordinal);
                Assert.Contains((relPart.StartsWith("word/", StringComparison.Ordinal) ? "word/" : "") + target, parts.Keys);
            }
        }
        foreach (string name in new[] { "word/document.xml", "word/styles.xml", "word/numbering.xml" })
        {
            Assert.All(parts[name].Root!.DescendantsAndSelf(), element => Assert.Equal(Word, element.Name.Namespace));
            Assert.Null(parts[name].DocumentType);
        }
        Assert.Equal(Word + "document", parts["word/document.xml"].Root!.Name);
        Assert.Contains("Package Ω 🩺", Readable(parts["word/document.xml"]), StringComparison.Ordinal);
        Assert.Equal(original, page);
        Assert.Contains("document_exchange_only", result.WarningCodes);
        Assert.Contains("docx_layout_simplified", result.WarningCodes);
        Assert.Equal(result.WarningCodes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal), result.WarningCodes);
    }

    /// <summary>Unicode, literal markup and field-looking text remain text, while allowed marks, whitespace and headings become semantic XML.</summary>
    [Fact]
    public void EscapingWhitespaceAndRichTextAreRepresentedWithoutExecutableMarkup()
    {
        const string content = " A <script>&\"' Ω 🩺\nNext\tline { INCLUDEPICTURE https://example.invalid/x } ";
        object styled = ExportFixtures.Text(content, new { type = "bold" }, new { type = "italic" }, new { type = "strike" }, new { type = "underline" },
            new { type = "subscript" }, new { type = "textStyle", attrs = new { fontFamily = "Georgia", fontSize = 18, color = "#A1B2C3", backgroundColor = "#E1E2E3" } });
        string json = ExportFixtures.Document(new { type = "heading", attrs = new { level = 2, textAlign = "center", lineHeight = 1.5 }, content = new[] { styled } },
            ExportFixtures.Paragraph(ExportFixtures.Text("Super", new { type = "superscript" }), ExportFixtures.Text("code", new { type = "code" })));
        XDocument document = Document(DocxExporter.Export(ExportFixtures.Page(json)));
        Assert.Contains(content, Readable(document), StringComparison.Ordinal);
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName is "script" or "fldSimple" or "instrText" or "object" or "hyperlink");
        XElement paragraph = document.Descendants(Word + "p").First(element => element.Descendants(Word + "t").Any(text => text.Value.StartsWith(" A <script>", StringComparison.Ordinal)));
        Assert.Equal("Heading2", paragraph.Element(Word + "pPr")!.Element(Word + "pStyle")!.Attribute(Word + "val")!.Value);
        Assert.Equal("center", paragraph.Element(Word + "pPr")!.Element(Word + "jc")!.Attribute(Word + "val")!.Value);
        Assert.Equal("360", paragraph.Element(Word + "pPr")!.Element(Word + "spacing")!.Attribute(Word + "line")!.Value);
        XElement properties = paragraph.Element(Word + "r")!.Element(Word + "rPr")!;
        foreach (string mark in new[] { "b", "i", "strike", "u" }) { Assert.NotNull(properties.Element(Word + mark)); }
        Assert.Equal("A1B2C3", properties.Element(Word + "color")!.Attribute(Word + "val")!.Value);
        Assert.Equal("E1E2E3", properties.Element(Word + "shd")!.Attribute(Word + "fill")!.Value);
        Assert.Equal("36", properties.Element(Word + "sz")!.Attribute(Word + "val")!.Value);
        Assert.Equal("Georgia", properties.Element(Word + "rFonts")!.Attribute(Word + "ascii")!.Value);
        Assert.Contains(document.Descendants(Word + "vertAlign"), element => (string?)element.Attribute(Word + "val") == "superscript");
        Assert.All(paragraph.Descendants(Word + "t"), element => Assert.Equal("preserve", element.Attribute(XNamespace.Xml + "space")!.Value));
    }

    /// <summary>Independent numbered lists restart correctly, nested lists retain indentation and checklist states remain visible without active controls.</summary>
    [Fact]
    public void ListsUseResolvedNumberingAndVisibleChecklistStates()
    {
        object nested = new { type = "bulletList", content = new[] { new { type = "listItem", content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Nested bullet")) } } } };
        object ordered = new { type = "orderedList", attrs = new { start = 4, type = "A" }, content = new[] { new { type = "listItem", content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Fourth item")), nested } } } };
        object restart = new { type = "orderedList", attrs = new { start = 9 }, content = new[] { new { type = "listItem", content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Independent ninth")) } } } };
        object tasks = new
        {
            type = "taskList",
            content = new[]
        {
            new { type = "taskItem", attrs = new { @checked = true }, content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Done task")) } },
            new { type = "taskItem", attrs = new { @checked = false }, content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text("Pending task")) } },
        }
        };
        BinaryDocumentExportResult result = DocxExporter.Export(ExportFixtures.Page(ExportFixtures.Document(ordered, restart, tasks)));
        Dictionary<string, XDocument> parts = Parts(result);
        XDocument document = parts["word/document.xml"], numbering = parts["word/numbering.xml"];
        Assert.Equal(3, numbering.Descendants(Word + "num").Count());
        foreach (XElement id in document.Descendants(Word + "numId"))
        {
            XElement instance = numbering.Descendants(Word + "num").Single(element => (string?)element.Attribute(Word + "numId") == (string?)id.Attribute(Word + "val"));
            string abstractId = instance.Element(Word + "abstractNumId")!.Attribute(Word + "val")!.Value;
            Assert.Contains(numbering.Descendants(Word + "abstractNum"), element => (string?)element.Attribute(Word + "abstractNumId") == abstractId);
        }
        Assert.Contains(numbering.Descendants(Word + "abstractNum"), element => (string?)element.Descendants(Word + "start").Single().Attribute(Word + "val") == "4"
            && (string?)element.Descendants(Word + "numFmt").Single().Attribute(Word + "val") == "upperLetter");
        Assert.Contains(numbering.Descendants(Word + "start"), element => (string?)element.Attribute(Word + "val") == "9");
        XElement nestedParagraph = document.Descendants(Word + "p").Single(element => element.Value.Contains("Nested bullet", StringComparison.Ordinal));
        Assert.Equal("720", nestedParagraph.Element(Word + "pPr")!.Element(Word + "ind")!.Attribute(Word + "left")!.Value);
        Assert.Contains("[x] Done task", Readable(document), StringComparison.Ordinal);
        Assert.Contains("[ ] Pending task", Readable(document), StringComparison.Ordinal);
        Assert.Empty(document.Descendants(Word + "sdt"));
        Assert.Contains("list_style_simplified", result.WarningCodes);
    }

    /// <summary>Rectangular tables preserve headers and column spans; complex row spans become explicit text with every cell retained.</summary>
    [Fact]
    public void TablesAndSeparatorsPreserveContentAndDeclareUnsupportedGeometry()
    {
        object Cell(string type, string text, int columns = 1, int rows = 1) => new { type, attrs = new { colspan = columns, rowspan = rows, colwidth = new[] { 120 }, align = "right" }, content = new[] { ExportFixtures.Paragraph(ExportFixtures.Text(text)) } };
        object native = new
        {
            type = "table",
            content = new[]
        {
            new { type = "tableRow", content = new[] { Cell("tableHeader", "Spanning header", 2) } },
            new { type = "tableRow", content = new[] { Cell("tableCell", "Left cell"), Cell("tableCell", "Right cell") } },
        }
        };
        object fallback = new { type = "table", content = new[] { new { type = "tableRow", content = new[] { Cell("tableCell", "Vertical content", rows: 2) } } } };
        BinaryDocumentExportResult result = DocxExporter.Export(ExportFixtures.Page(ExportFixtures.Document(native, fallback,
            new { type = "horizontalRule" }, new { type = "pageBreak" })));
        XDocument document = Document(result);
        XElement table = Assert.Single(document.Descendants(Word + "tbl"));
        Assert.Equal(2, table.Element(Word + "tblGrid")!.Elements(Word + "gridCol").Count());
        Assert.Equal("2", table.Descendants(Word + "gridSpan").First().Attribute(Word + "val")!.Value);
        Assert.Single(table.Descendants(Word + "tblHeader"));
        Assert.All(table.Descendants(Word + "tc"), cell => Assert.Equal(Word + "p", cell.Elements().Last().Name));
        foreach (string text in new[] { "Spanning header", "Left cell", "Right cell", "Vertical content", "1 × 2" }) { Assert.Contains(text, Readable(document), StringComparison.Ordinal); }
        Assert.Contains("table_layout_simplified", result.WarningCodes);
        Assert.Contains("table_column_widths_simplified", result.WarningCodes);
        Assert.NotEmpty(document.Descendants(Word + "pBdr"));
        Assert.Contains(document.Descendants(Word + "br"), element => (string?)element.Attribute(Word + "type") == "page");
        Assert.Equal(Word + "sectPr", document.Root!.Element(Word + "body")!.Elements().Last().Name);
    }
}
