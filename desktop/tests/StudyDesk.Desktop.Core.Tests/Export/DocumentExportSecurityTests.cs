using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using StudyDesk.Desktop.Core.Export;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Export;

/// <summary>Checks readable Unicode output and active-content boundaries without opening a browser or creating files.</summary>
public sealed partial class DocumentExportSecurityTests
{
    /// <summary>HTML encodes user markup in text and attributes while retaining Unicode, and only the generated CSS hash is permitted.</summary>
    [Fact]
    public void HtmlEscapesUserTextAndAttributesAndBindsCspToGeneratedCss()
    {
        string malicious = "Ω 🩺 <script>alert('x')</script> & \"quoted\"";
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text(malicious,
            new { type = "link", attrs = new { href = "https://example.invalid/path?a=1&b=2", title = "\" onmouseover=\"unsafe" } },
            new { type = "textStyle", attrs = new { color = "#123ABC", fontFamily = "Georgia", fontSize = 18 } }))));
        string original = page.ContentJson;
        DocumentExportResult result = DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml);
        Assert.DoesNotContain("<script>", result.Text, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", result.Text, StringComparison.Ordinal);
        Assert.Contains("title=\"&quot; onmouseover=&quot;unsafe\"", result.Text, StringComparison.Ordinal);
        Assert.Contains(malicious, WebUtility.HtmlDecode(result.Text), StringComparison.Ordinal);
        Assert.DoesNotContain(" style=", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("@import", result.Text, StringComparison.Ordinal);
        string css = StyleElement().Match(result.Text).Groups[1].Value;
        string policy = WebUtility.HtmlDecode(Csp().Match(result.Text).Groups[1].Value);
        Assert.Contains("style-src 'sha256-" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(css))) + "'", policy, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", policy, StringComparison.Ordinal);
        Assert.Contains("connect-src 'none'", policy, StringComparison.Ordinal);
        Assert.Contains("img-src data:", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", policy, StringComparison.Ordinal);
        Assert.Equal(original, page.ContentJson);
        Assert.Equal(".html", result.Extension);
        Assert.Equal("text/html; charset=utf-8", result.MediaType);
        byte[] bytes = result.GetUtf8Bytes();
        Assert.Equal(result.Text, new UTF8Encoding(false, true).GetString(bytes));
        bytes[0] ^= 1;
        Assert.Equal((byte)'<', result.GetUtf8Bytes()[0]);
    }

    /// <summary>Every active or ambiguous stored URL is rejected rather than sanitized into an unexpectedly active link.</summary>
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html;base64,PHNjcmlwdD4=")]
    [InlineData("file:///C:/private.txt")]
    [InlineData("https://user:password@example.invalid/")]
    [InlineData("https://example.invalid/path\nunsafe")]
    [InlineData("https:\\example.invalid\\path")]
    public void ActiveOrCredentialedLinksAreRejected(string uri)
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("Link",
            new { type = "link", attrs = new { href = uri } }))));
        Assert.Equal("unsafe_uri", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml)).Code);
        Assert.Equal("unsafe_uri", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(page, DocumentExportFormat.Markdown)).Code);
    }

    /// <summary>Markdown escapes literal HTML and manufactured link syntax while keeping complete non-BMP text.</summary>
    [Fact]
    public void MarkdownHasNoRawHtmlFromUserTextAndPreservesUnicode()
    {
        var page = ExportFixtures.Page(ExportFixtures.Document(ExportFixtures.Paragraph(ExportFixtures.Text("🩺 Ω <iframe src=x> [click](javascript:run) **text**"))));
        DocumentExportResult result = DocumentExporter.Export(page, DocumentExportFormat.Markdown);
        Assert.Contains("🩺 Ω", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<iframe", result.Text, StringComparison.Ordinal);
        Assert.Contains("&lt;iframe", result.Text, StringComparison.Ordinal);
        Assert.Contains("\\[click\\]\\(javascript:run\\)", result.Text, StringComparison.Ordinal);
        Assert.Contains("\\*\\*text\\*\\*", result.Text, StringComparison.Ordinal);
        Assert.Equal(".md", result.Extension);
        Assert.Equal("text/markdown; charset=utf-8", result.MediaType);
        Assert.Contains("document_exchange_only", result.WarningCodes);
    }

    /// <summary>Images use only the existing bounded embedded PNG/JPEG signature contract and never point at a remote resource.</summary>
    [Fact]
    public void EmbeddedImageIsRetainedButRemoteAndExecutableImagesAreRejected()
    {
        const string png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jh4kAAAAASUVORK5CYII=";
        var valid = ExportFixtures.Page(ExportFixtures.Document(new { type = "image", attrs = new { src = png, alt = "\" onerror=\"payload", title = "Figura Ω" } }));
        DocumentExportResult html = DocumentExporter.Export(valid, DocumentExportFormat.StandaloneHtml);
        Assert.Contains("src=\"" + png + "\"", html.Text, StringComparison.Ordinal);
        Assert.Contains("alt=\"&quot; onerror=&quot;payload\"", html.Text, StringComparison.Ordinal);
        Assert.Contains("markdown_data_images", DocumentExporter.Export(valid, DocumentExportFormat.Markdown).WarningCodes);
        foreach (string source in new[] { "https://example.invalid/photo.png", "data:image/svg+xml;base64,PHN2Zy8+", "data:image/png;base64,AAAAAAAAAAAA" })
        {
            var invalid = ExportFixtures.Page(ExportFixtures.Document(new { type = "image", attrs = new { src = source } }));
            Assert.Equal("invalid_image", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(invalid, DocumentExportFormat.StandaloneHtml)).Code);
        }
    }

    /// <summary>Arbitrary CSS and future event attributes are never copied into a style block or element.</summary>
    [Theory]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"attrs\":{\"onclick\":\"run()\"}}]}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"attrs\":{\"style\":\"background:url(https://example.invalid)\"}}]}")]
    [InlineData("{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"x\",\"marks\":[{\"type\":\"textStyle\",\"attrs\":{\"color\":\"red;position:fixed\"}}]}]}]}")]
    public void UntrustedStylesOrAttributesAreRejected(string json)
    {
        Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(ExportFixtures.Page(json), DocumentExportFormat.StandaloneHtml));
    }

    [GeneratedRegex("<style>(.*?)</style>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex StyleElement();
    [GeneratedRegex("http-equiv=\"Content-Security-Policy\" content=\"([^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex Csp();
}
