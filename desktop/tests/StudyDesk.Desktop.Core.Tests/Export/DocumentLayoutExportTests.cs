using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using StudyDesk.Desktop.Core.Export;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Export;

/// <summary>Inspects real static export output for version-two geometry and legacy compatibility without a consumer process.</summary>
public sealed class DocumentLayoutExportTests
{
    private const string Layout = "{\"widthUm\":254000,\"heightUm\":304800,\"marginTopUm\":12700,\"marginRightUm\":25400,\"marginBottomUm\":38100,\"marginLeftUm\":50800}";
    private static string Document(string layout, string legacyOrientation = "landscape") => "{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":2,\"layout\":" + layout + ",\"pageFormat\":\"letter\",\"pageOrientation\":\"" + legacyOrientation + "\",\"pageMarginMm\":15},\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"Kept Ω 界 é 🩺\"}]}]}";

    /// <summary>DOCX receives independent fixed physical sizes/margins, ignoring legacy geometry while retaining all text.</summary>
    [Fact]
    public void DocxUsesVersionTwoGeometryAndEveryMargin()
    {
        var page = ExportFixtures.Page(Document(Layout));
        BinaryDocumentExportResult result = DocxExporter.Export(page);
        XDocument document = DocxInspection.Document(result);
        XNamespace w = DocxInspection.Word;
        XElement section = Assert.Single(document.Descendants(w + "sectPr"));
        XElement size = section.Element(w + "pgSz")!;
        Assert.Equal("14400", size.Attribute(w + "w")!.Value);
        Assert.Equal("17280", size.Attribute(w + "h")!.Value);
        Assert.Null(size.Attribute(w + "orient"));
        XElement margins = section.Element(w + "pgMar")!;
        Assert.Equal("720", margins.Attribute(w + "top")!.Value);
        Assert.Equal("1440", margins.Attribute(w + "right")!.Value);
        Assert.Equal("2160", margins.Attribute(w + "bottom")!.Value);
        Assert.Equal("2880", margins.Attribute(w + "left")!.Value);
        Assert.Contains("Kept Ω 界 é 🩺", DocxInspection.Readable(document), StringComparison.Ordinal);
        Assert.Contains("docx_layout_simplified", result.WarningCodes);
        Assert.Equal(Document(Layout), page.ContentJson);
    }

    /// <summary>Landscape orientation comes from version-two dimensions rather than stale legacy attributes.</summary>
    [Fact]
    public void VersionTwoLandscapeComesFromPhysicalDimensions()
    {
        string layout = Layout.Replace("304800", "203200", StringComparison.Ordinal);
        XNamespace w = DocxInspection.Word;
        XElement size = DocxInspection.Document(DocxExporter.Export(ExportFixtures.Page(Document(layout, "portrait"))))
            .Descendants(w + "pgSz").Single();
        Assert.Equal("14400", size.Attribute(w + "w")!.Value);
        Assert.Equal("11520", size.Attribute(w + "h")!.Value);
        Assert.Equal("landscape", size.Attribute(w + "orient")!.Value);
    }

    /// <summary>HTML page CSS uses only typed values and remains covered by its actual CSP hash.</summary>
    [Fact]
    public void HtmlUsesValidatedGeometryWithinHashedStaticCss()
    {
        DocumentExportResult result = DocumentExporter.Export(ExportFixtures.Page(Document(Layout)), DocumentExportFormat.StandaloneHtml);
        Assert.Contains("@page{size:254mm 304.8mm;margin:12.7mm 25.4mm 38.1mm 50.8mm}", result.Text, StringComparison.Ordinal);
        Assert.Contains("width:254mm;padding:12.7mm 25.4mm 38.1mm 50.8mm", result.Text, StringComparison.Ordinal);
        int start = result.Text.IndexOf("<style>", StringComparison.Ordinal) + "<style>".Length;
        int end = result.Text.IndexOf("</style>", start, StringComparison.Ordinal);
        string hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(result.Text[start..end])));
        Assert.Contains("style-src 'sha256-" + hash + "'", WebUtility.HtmlDecode(result.Text), StringComparison.Ordinal);
        Assert.Contains("Kept Ω 界 é 🩺", WebUtility.HtmlDecode(result.Text), StringComparison.Ordinal);
        Assert.Contains("print_layout_simplified", result.WarningCodes);
    }

    /// <summary>Markdown remains a complete readable text projection and explicitly reports simplified physical layout.</summary>
    [Fact]
    public void MarkdownPreservesTextWithAnExistingLayoutWarning()
    {
        DocumentExportResult result = DocumentExporter.Export(ExportFixtures.Page(Document(Layout)), DocumentExportFormat.Markdown);
        Assert.Contains("Kept Ω 界 é 🩺", result.Text, StringComparison.Ordinal);
        Assert.Contains("print_layout_simplified", result.WarningCodes);
    }

    /// <summary>Existing unversioned Letter landscape geometry and uniform margins keep their original representation.</summary>
    [Fact]
    public void LegacyPaperGeometryIsUnchanged()
    {
        string json = "{\"type\":\"doc\",\"attrs\":{\"pageFormat\":\"letter\",\"pageOrientation\":\"landscape\",\"pageMarginMm\":15},\"content\":[]}";
        XNamespace w = DocxInspection.Word;
        XElement section = DocxInspection.Document(DocxExporter.Export(ExportFixtures.Page(json))).Descendants(w + "sectPr").Single();
        Assert.Equal("15840", section.Element(w + "pgSz")!.Attribute(w + "w")!.Value);
        Assert.Equal("12240", section.Element(w + "pgSz")!.Attribute(w + "h")!.Value);
        Assert.All(section.Element(w + "pgMar")!.Attributes().Where(attribute => attribute.Name.LocalName is "top" or "right" or "bottom" or "left"), attribute => Assert.Equal("850", attribute.Value));
    }

    /// <summary>Malformed version-two input is refused by every exporter before any output object is returned.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"widthUm\":1}")]
    public void MalformedCustomLayoutCannotProduceAnExport(string layout)
    {
        var page = ExportFixtures.Page(Document(layout));
        Assert.Throws<DocumentExportException>(() => DocxExporter.Export(page));
        Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, DocumentExportFormat.Markdown));
        Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml));
    }
}
