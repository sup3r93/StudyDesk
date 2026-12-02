using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Export;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Export;

/// <summary>Qualifies private version-three boundaries and generated output without activating the repository.</summary>
public sealed class DocumentObjectExportTests
{
    private const string Layout = "{\"widthUm\":210000,\"heightUm\":297000,\"marginTopUm\":20000,\"marginRightUm\":20000,\"marginBottomUm\":20000,\"marginLeftUm\":20000}";
    private const string Text = " \tΩ 🩺 <literal> & \\";
    private static readonly DrawingData Shape = new(DrawingKind.Rectangle, DrawingAlignment.Center, 40001, 30001, new DrawingPaint(1001, "#AbC123", "#eF4567"), Text);
    private static readonly TextBoxLayout Frame = new(DrawingAlignment.Right, 60000, 30000, new DrawingPaint(1001, "#AabbCC", null), 1234);
    private static readonly string[] SvgTags = ["svg", "rect", "ellipse", "polygon", "line"];
    private static readonly string[] MathAttributes = ["display", "encoding"];
    private static readonly string[] MathTags = ["math", "semantics", "annotation", "mrow", "mo", "mn", "mi", "mfrac", "msqrt", "msubsup", "msub", "msup"];
    private static readonly string[] OmmlTags = ["oMathPara", "oMath", "r", "t", "f", "num", "den", "rad", "radPr", "degHide", "deg", "e", "sSubSup", "sSub", "sSup", "sub", "sup"];
    private static string Document(string content, int version = 3) => "{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":" + version.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"layout\":" + Layout + "},\"content\":[" + content + "]}";
    private static string Equation(string source) => "{\"type\":\"equation\",\"attrs\":{\"equation\":" + EquationDataContract.Serialize(EquationDataContract.Parse(source)) + "}}";
    private static string Drawing(DrawingData? value = null) => "{\"type\":\"drawing\",\"attrs\":{\"drawing\":" + DrawingDataContract.Serialize(value ?? Shape) + "}}";
    private static string Box(string content) => "{\"type\":\"textBox\",\"attrs\":{\"layout\":" + DrawingDataContract.SerializeTextBoxLayout(Frame) + "},\"content\":[" + content + "]}";
    private static string Paragraph(string text) => "{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":" + JsonSerializer.Serialize(text) + "}]}";
    private static XElement Fragment(string html, string tag)
    {
        int start = html.IndexOf("<" + tag + " ", StringComparison.Ordinal), end = html.IndexOf("</" + tag + ">", start, StringComparison.Ordinal);
        return XElement.Parse(html[start..(end + tag.Length + 3)]);
    }

    /// <summary>Returns every accepted standalone TS equation fixture, including all symbols and the exact AST node boundary.</summary>
    public static IEnumerable<object[]> Equations()
    {
        using Stream stream = typeof(DocumentObjectExportTests).Assembly.GetManifestResourceStream("RichObjects.equations.json")!;
        using JsonDocument document = JsonDocument.Parse(stream);
        foreach (JsonElement row in document.RootElement.EnumerateArray())
        {
            if (row.GetProperty("valid").GetBoolean()) { yield return [row.GetProperty("id").GetString()!, row.GetProperty("value").GetProperty("source").GetString()!, row.GetProperty("text").GetString()!]; }
        }
    }

    /// <summary>Every equation AST projects through safe MathML and OMML and retains complete original source and text.</summary>
    [Theory]
    [MemberData(nameof(Equations))]
    public void EquationFixturesExportThroughBothWhitelists(string id, string source, string plain)
    {
        Assert.False(string.IsNullOrEmpty(id));
        var page = ExportFixtures.Page(Document(Equation(source)));
        string original = page.ContentJson;
        DocumentObjectContract.Validate(original);
        DocumentExportResult html = DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml);
        XElement math = Fragment(html.Text, "math");
        Assert.All(math.DescendantsAndSelf(), element => Assert.Contains(element.Name.LocalName, MathTags));
        Assert.All(math.DescendantsAndSelf().Attributes().Where(a => !a.IsNamespaceDeclaration), attribute => Assert.Contains(attribute.Name.LocalName, MathAttributes));
        Assert.Equal(source, math.Descendants().Single(element => element.Name.LocalName == "annotation").Value);
        Assert.Contains(plain, WebUtility.HtmlDecode(html.Text), StringComparison.Ordinal);
        DocumentExportResult markdown = DocumentExporter.Export(page, DocumentExportFormat.Markdown);
        Assert.Contains(source, markdown.Text, StringComparison.Ordinal);
        Assert.Contains(plain, markdown.Text, StringComparison.Ordinal);
        Assert.Contains("equation_layout_simplified", markdown.WarningCodes);
        BinaryDocumentExportResult docx = DocxExporter.Export(page);
        XDocument xml = DocxInspection.Document(docx);
        XNamespace m = "http://schemas.openxmlformats.org/officeDocument/2006/math";
        Assert.All(xml.Descendants().Where(element => element.Name.Namespace == m), element => Assert.Contains(element.Name.LocalName, OmmlTags));
        Assert.NotEmpty(xml.Descendants(m + "oMath"));
        string readable = DocxInspection.Readable(xml);
        Assert.Contains(plain, readable, StringComparison.Ordinal);
        // DOCX represents source line breaks/tabs as explicit WordprocessingML; the source characters remain present in document order.
        Assert.Contains(source.Replace("\r\n", "\n", StringComparison.Ordinal), readable, StringComparison.Ordinal);
        Assert.Contains("equation_layout_simplified", docx.WarningCodes);
        Assert.Equal(original, page.ContentJson);
    }

    /// <summary>Only fixed numeric primitives are generated for the five drawing kinds and the complete caption remains literal.</summary>
    [Theory]
    [InlineData(DrawingKind.Rectangle)]
    [InlineData(DrawingKind.Ellipse)]
    [InlineData(DrawingKind.Triangle)]
    [InlineData(DrawingKind.Line)]
    [InlineData(DrawingKind.Arrow)]
    public void DrawingSvgIsControlledAndCaptionNeverTruncated(DrawingKind kind)
    {
        DrawingData shape = Shape with { Kind = kind, Paint = Shape.Paint with { FillColor = kind is DrawingKind.Line or DrawingKind.Arrow ? null : "#eF4567" }, Text = string.Concat(Enumerable.Repeat("🩺", 2000)) + "" };
        var page = ExportFixtures.Page(Document(Drawing(shape)));
        DocumentExportResult html = DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml);
        XElement svg = Fragment(html.Text, "svg");
        Assert.All(svg.DescendantsAndSelf(), element => Assert.Contains(element.Name.LocalName, SvgTags));
        Assert.Equal(kind == DrawingKind.Arrow ? 2 : 1, svg.Elements().Count());
        Assert.DoesNotContain("url(", svg.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href", svg.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(shape.Text, WebUtility.HtmlDecode(html.Text), StringComparison.Ordinal);
        Assert.Contains(shape.Text, DocxInspection.Readable(DocxInspection.Document(DocxExporter.Export(page))), StringComparison.Ordinal);
        Assert.Contains(shape.Text, DocumentExporter.Export(page, DocumentExportFormat.Markdown).Text, StringComparison.Ordinal);
    }

    /// <summary>HTML objects are covered by the actual CSP style hash and never interpolate active markup or URLs.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void StaticHtmlPreservesChildrenAndEscapesLiteralTextUnderCsp(string language)
    {
        const string hostile = "</svg><script>alert(1)</script><img src=https://example.invalid onerror=alert(1)>";
        var page = ExportFixtures.Page(Document(Box(Paragraph("first Ω 🩺") + "," + Equation("a<script") + "," + Drawing(Shape with { Text = hostile }) + "," + Paragraph("last é"))));
        var result = DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml, new DocumentExportOptions { Language = language });
        Assert.Contains("first Ω 🩺", WebUtility.HtmlDecode(result.Text), StringComparison.Ordinal);
        Assert.Contains("last é", WebUtility.HtmlDecode(result.Text), StringComparison.Ordinal);
        Assert.Contains(hostile, WebUtility.HtmlDecode(result.Text), StringComparison.Ordinal);
        Assert.DoesNotContain("<script", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img src=https:", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" style=", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("overflow:hidden", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("min-height:30mm", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("max-height:", result.Text, StringComparison.OrdinalIgnoreCase);
        int cssStart = result.Text.IndexOf("<style>", StringComparison.Ordinal) + 7, cssEnd = result.Text.IndexOf("</style>", cssStart, StringComparison.Ordinal);
        string hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(result.Text[cssStart..cssEnd])));
        Assert.Contains("style-src 'sha256-" + hash + "'", WebUtility.HtmlDecode(result.Text), StringComparison.Ordinal);
        Assert.Contains("default-src 'none'; script-src 'none'", WebUtility.HtmlDecode(result.Text), StringComparison.Ordinal);
        Assert.Contains(language == "it" ? "sorgente e il testo completi" : "complete source and text", WebUtility.HtmlDecode(result.Text), StringComparison.Ordinal);
    }

    /// <summary>DOCX fallback retains the full ordinary content structure, math objects and semantic shape text in document order.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void DocxTextBoxFallbackKeepsAllChildrenAndReportsLoss(string language)
    {
        string list = "{\"type\":\"bulletList\",\"content\":[{\"type\":\"listItem\",\"content\":[" + Paragraph("list Ω") + "]}]}";
        string table = "{\"type\":\"table\",\"content\":[{\"type\":\"tableRow\",\"content\":[{\"type\":\"tableCell\",\"content\":[" + Paragraph("cell 🩺") + "]}]}]}";
        var page = ExportFixtures.Page(Document(Box(Paragraph("first") + "," + list + "," + table + "," + Equation("\\frac{x_1^2}{\\sqrt{a}}") + "," + Drawing() + "," + Paragraph("last"))));
        BinaryDocumentExportResult result = DocxExporter.Export(page, new DocumentExportOptions { Language = language });
        XDocument xml = DocxInspection.Document(result);
        string text = DocxInspection.Readable(xml);
        foreach (string expected in new[] { "first", "list Ω", "cell 🩺", Text, "last" }) { Assert.Contains(expected, text, StringComparison.Ordinal); }
        Assert.Contains("text_box_layout_simplified", result.WarningCodes);
        Assert.Contains("drawing_layout_simplified", result.WarningCodes);
        Assert.Contains("equation_layout_simplified", result.WarningCodes);
        Assert.NotEmpty(xml.Descendants(DocxInspection.Word + "tbl"));
        Assert.NotEmpty(xml.Descendants(DocxInspection.Word + "numPr"));
        Assert.Empty(xml.Descendants(DocxInspection.Word + "instrText"));
        Assert.Contains(language == "it" ? "tutto il contenuto è conservato" : "all content is retained", text, StringComparison.Ordinal);
    }

    /// <summary>New atoms and containers cannot masquerade as legacy documents.</summary>
    [Theory]
    [InlineData(1, "equation")]
    [InlineData(1, "drawing")]
    [InlineData(1, "textBox")]
    [InlineData(2, "equation")]
    [InlineData(2, "drawing")]
    [InlineData(2, "textBox")]
    public void LegacyVersionsRefuseEveryNewNode(int version, string kind)
    {
        string node = kind == "equation" ? Equation("x") : kind == "drawing" ? Drawing() : Box(Paragraph("text"));
        string raw = version == 1 ? "{\"type\":\"doc\",\"content\":[" + node + "]}" : Document(node, version);
        Assert.Throws<InvalidDataException>(() => DocumentObjectContract.Validate(raw));
        AssertAllExportsReject(raw);
    }

    /// <summary>Text-box bans are recursive while equation/drawing children remain legal.</summary>
    [Theory]
    [InlineData("textBox")]
    [InlineData("guidedDiagram")]
    [InlineData("questionAnswer")]
    [InlineData("pageBreak")]
    public void TextBoxRejectsBannedDescendantEvenBelowOrdinaryContainer(string kind)
    {
        string banned = kind == "textBox" ? Box(Paragraph("nested")) : "{\"type\":\"" + kind + "\"}";
        string raw = Document(Box("{\"type\":\"blockquote\",\"content\":[" + banned + "]}"));
        Assert.Throws<InvalidDataException>(() => DocumentObjectContract.Validate(raw));
        AssertAllExportsReject(raw);
    }

    /// <summary>Malformed envelopes, aliases and ordinary rich-text violations cannot produce partial export results.</summary>
    [Theory]
    [InlineData("{\"type\":\"equation\",\"attrs\":{},\"content\":[]}")]
    [InlineData("{\"type\":\"drawing\",\"attrs\":{\"drawing\":null}}")]
    [InlineData("{\"type\":\"textBox\",\"attrs\":{},\"content\":[]}")]
    [InlineData("{\"type\":\"futureObject\"}")]
    [InlineData("{\"type\":\"paragraph\",\"attrs\":{\"onclick\":\"active\"}}")]
    [InlineData("{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"kept\",\"marks\":[{\"type\":\"link\",\"attrs\":{\"href\":\"javascript:alert(1)\"}}]}]}")]
    public void InvalidObjectsAndOrdinaryRichTextCannotExport(string content) => AssertAllExportsReject(Document(content));

    /// <summary>The source/raw JSON boundary counts exact UTF-8 bytes without re-escaping astral scalars.</summary>
    [Fact]
    public void RawByteBoundaryAcceptsAstralAndWhitespaceExactlyWithoutReserialization()
    {
        string raw = Document(Paragraph("literal")).Replace("literal", "🩺", StringComparison.Ordinal);
        string exact = raw + new string(' ', 1024 * 1024 - Encoding.UTF8.GetByteCount(raw));
        Assert.True(exact.Length < 1024 * 1024);
        DocumentObjectContract.Validate(exact);
        Assert.Throws<InvalidDataException>(() => DocumentObjectContract.Validate(exact + " "));
        Assert.Throws<InvalidDataException>(() => DocumentObjectContract.Validate(raw + new string((char)0xd800, 1)));
    }

    /// <summary>The shared aggregate fixture counts equation AST occurrences and enforces the exact version-three boundary.</summary>
    [Fact]
    public void AggregateBoundaryUsesTheSameExactAndOverflowFixturesAsTs()
    {
        using Stream exact = typeof(DocumentObjectExportTests).Assembly.GetManifestResourceStream("Objects.aggregate-exact.json")!;
        using StreamReader exactReader = new(exact, Encoding.UTF8);
        DocumentObjectContract.Validate(exactReader.ReadToEnd());
        using Stream over = typeof(DocumentObjectExportTests).Assembly.GetManifestResourceStream("Objects.aggregate-over.json")!;
        using StreamReader overReader = new(over, Encoding.UTF8);
        Assert.Throws<InvalidDataException>(() => DocumentObjectContract.Validate(overReader.ReadToEnd()));
    }

    /// <summary>Legacy native validation gains no new node-count rejection; export keeps its existing bound.</summary>
    [Fact]
    public void LegacyNodeCountBehaviorRemainsSeparateFromVersionThree()
    {
        using Stream stream = typeof(DocumentObjectExportTests).Assembly.GetManifestResourceStream("Objects.legacy-many.json")!;
        using StreamReader reader = new(stream, Encoding.UTF8);
        string raw = reader.ReadToEnd();
        DocumentObjectContract.Validate(raw);
        Assert.Equal("limit_exceeded", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(ExportFixtures.Page(raw), DocumentExportFormat.Markdown)).Code);
    }


    /// <summary>Version three requires the same exact physical layout and never accepts future versions or explicit legacy version one.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(2147483647)]
    public void ExplicitUnsupportedVersionCannotProduceAnyExport(int version)
    {
        string raw = Document(Paragraph("preserved"), version);
        Assert.Throws<InvalidDataException>(() => DocumentObjectContract.Validate(raw));
        AssertAllExportsReject(raw);
    }

    /// <summary>Version-three layout is mandatory and its closed dimensions retain their original bounds.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"widthUm\":1}")]
    public void MissingOrIncompleteLayoutThreeCannotExport(string layout)
    {
        string raw = Document(Paragraph("preserved")).Replace(Layout, layout, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => DocumentObjectContract.Validate(raw));
        AssertAllExportsReject(raw);
    }

    /// <summary>Atom envelopes have no hidden content/marks, and their wrapper attributes are exact even when the payload is otherwise valid.</summary>
    [Theory]
    [InlineData("content", "[]")]
    [InlineData("marks", "[]")]
    [InlineData("text", "\"hidden\"")]
    [InlineData("onclick", "\"active\"")]
    public void ValidEquationPayloadCannotSmuggleExtraNodeFields(string field, string value)
    {
        string node = Equation("x");
        string raw = Document(node[..^1] + "," + JsonSerializer.Serialize(field) + ":" + value + "}");
        Assert.Throws<InvalidDataException>(() => DocumentObjectContract.Validate(raw));
        AssertAllExportsReject(raw);
    }

    private static void AssertAllExportsReject(string raw)
    {
        var page = ExportFixtures.Page(raw);
        Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml));
        Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, DocumentExportFormat.Markdown));
        Assert.Throws<DocumentExportException>(() => DocxExporter.Export(page));
        Assert.Equal(raw, page.ContentJson);
    }
}
