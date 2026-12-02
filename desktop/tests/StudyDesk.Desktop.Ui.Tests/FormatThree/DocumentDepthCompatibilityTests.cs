using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using StudyDesk.Desktop.Editor;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Separates the actual native document hierarchy limit from JSON container nesting without constructing UI.</summary>
public sealed class DocumentDepthCompatibilityTests
{
    private const string TerminalText = "Depth qualification";
    private static readonly JsonSerializerOptions DocumentJson = new() { MaxDepth = 128 };

    /// <summary>The native Host accepts valid format-three documents that a default-depth JSON reader cannot parse.</summary>
    /// <param name="blockquoteCount">The number of nested ordinary blockquotes.</param>
    /// <param name="documentDepth">The literal text-node depth, with the document root at zero.</param>
    /// <param name="jsonDepth">The independently observed JSON reader depth including objects and arrays.</param>
    [Theory]
    [InlineData(32, 34, 69)]
    [InlineData(46, 48, 97)]
    public void NativePolicyAcceptsDeepDocumentsBeyondDefaultJsonDepth(int blockquoteCount, int documentDepth, int jsonDepth)
    {
        string raw = CreateDocument(blockquoteCount);
        InspectFixture(raw, documentDepth, jsonDepth);

        Assert.ThrowsAny<JsonException>(() =>
        {
            using JsonDocument defaultDepthDocument = JsonDocument.Parse(raw);
        });

        DocumentPolicy.Validate(raw);
    }

    /// <summary>JSON128 parsing succeeds while the real native policy rejects a text node at document depth49.</summary>
    [Fact]
    public void NativePolicyRejectsDepth49EvenBelowJson128()
    {
        string raw = CreateDocument(47);
        InspectFixture(raw, 49, 99);

        Assert.Throws<InvalidDataException>(() => DocumentPolicy.Validate(raw));
    }

    private static string CreateDocument(int blockquoteCount)
    {
        JsonObject text = new() { ["type"] = "text", ["text"] = TerminalText };
        JsonObject node = new() { ["type"] = "paragraph", ["content"] = new JsonArray(text) };
        for (int index = 0; index < blockquoteCount; index++)
        {
            node = new JsonObject { ["type"] = "blockquote", ["content"] = new JsonArray(node) };
        }

        JsonObject layout = new()
        {
            ["widthUm"] = 210000,
            ["heightUm"] = 297000,
            ["marginTopUm"] = 20000,
            ["marginRightUm"] = 20000,
            ["marginBottomUm"] = 20000,
            ["marginLeftUm"] = 20000,
        };
        JsonObject document = new()
        {
            ["type"] = "doc",
            ["attrs"] = new JsonObject { ["documentFormatVersion"] = 3, ["layout"] = layout },
            ["content"] = new JsonArray(node),
        };
        return document.ToJsonString(DocumentJson);
    }

    private static void InspectFixture(string raw, int expectedDocumentDepth, int expectedJsonDepth)
    {
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(raw);
        Assert.InRange(utf8.Length, 1, 1024 * 1024);
        using JsonDocument parsed = JsonDocument.Parse(raw, new JsonDocumentOptions { MaxDepth = 128 });
        Assert.Equal(3, parsed.RootElement.GetProperty("attrs").GetProperty("documentFormatVersion").GetInt32());

        // Measure the fixture's single content path, not a second implementation of native validation.
        JsonElement node = parsed.RootElement;
        int documentDepth = 0;
        while (node.TryGetProperty("content", out JsonElement children))
        {
            Assert.Equal(1, children.GetArrayLength());
            node = children[0];
            documentDepth++;
        }
        Assert.Equal(expectedDocumentDepth, documentDepth);
        Assert.Equal("text", node.GetProperty("type").GetString());
        Assert.Equal(TerminalText, node.GetProperty("text").GetString());

        Utf8JsonReader reader = new(utf8, new JsonReaderOptions { MaxDepth = 128 });
        int jsonDepth = 0;
        while (reader.Read())
        {
            jsonDepth = Math.Max(jsonDepth, reader.CurrentDepth);
        }
        Assert.Equal(expectedJsonDepth, jsonDepth);
        Assert.InRange(jsonDepth, 65, 127);
    }
}
