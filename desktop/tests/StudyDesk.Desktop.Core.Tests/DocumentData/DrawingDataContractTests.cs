using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.DocumentData;

/// <summary>Qualifies the inert drawing contract against shared TypeScript fixtures and strict raw JSON boundaries.</summary>
public sealed class DrawingDataContractTests
{
    /// <summary>Returns the shared normative fixture rows without retaining a JsonDocument lifetime.</summary>
    public static IEnumerable<object[]> Cases()
    {
        using Stream stream = typeof(DrawingDataContractTests).Assembly.GetManifestResourceStream("RichObjects.drawings.json")!;
        using JsonDocument document = JsonDocument.Parse(stream);
        foreach (JsonElement value in document.RootElement.EnumerateArray()) { yield return [value.GetProperty("id").GetString()!, value.GetRawText()]; }
    }

    /// <summary>Checks the declared data contract without a renderer, application or external service.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void SharedTsFixturePreservesLiteralTextPaintAndPhysicalValues(string id, string json)
    {
        Assert.False(string.IsNullOrEmpty(id));
        using JsonDocument fixture = JsonDocument.Parse(json);
        JsonElement row = fixture.RootElement, value = row.GetProperty("value");
        bool box = row.GetProperty("type").GetString() == "textBox";
        if (!row.GetProperty("valid").GetBoolean())
        {
            if (box) { Assert.Throws<InvalidDataException>(() => DrawingDataContract.ReadTextBoxLayout(value)); }
            else { Assert.Throws<InvalidDataException>(() => DrawingDataContract.Read(value)); }
            return;
        }
        string serialized;
        if (box)
        {
            TextBoxLayout actual = DrawingDataContract.ReadTextBoxLayout(value);
            serialized = DrawingDataContract.SerializeTextBoxLayout(actual);
            Assert.Equal(actual, DrawingDataContract.ReadTextBoxLayout(serialized));
            DrawingDataContract.ValidateTextBoxLayout(value);
        }
        else
        {
            DrawingData actual = DrawingDataContract.Read(value);
            Assert.Equal(row.GetProperty("text").GetString(), DrawingDataContract.ToText(actual));
            serialized = DrawingDataContract.Serialize(actual);
            Assert.Equal(actual, DrawingDataContract.Read(serialized));
            DrawingDataContract.Validate(value);
        }
        using JsonDocument encoded = JsonDocument.Parse(serialized);
        Assert.True(JsonElement.DeepEquals(value, encoded.RootElement));
    }

    /// <summary>Checks the declared data contract without a renderer, application or external service.</summary>
    [Theory]
    [InlineData("strokeColor", "\"#123456\"")]
    [InlineData("WidthUm", "10000")]
    [InlineData("onclick", "\"javascript:alert(1)\"")]
    [InlineData("", "0")]
    public void RawDuplicateUnknownAndCaseAliasesAreContentFreeFailures(string name, string value)
    {
        string valid = DrawingDataContract.Serialize(new DrawingData(DrawingKind.Rectangle, DrawingAlignment.Left, 10000, 10000, new DrawingPaint(0, "#123456", null), "literal"));
        string raw = valid[..^1] + "," + JsonSerializer.Serialize(name) + ":" + value + "}";
        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => DrawingDataContract.Read(raw));
        Assert.Equal("The drawing data is malformed or unsupported.", failure.Message);
    }

    /// <summary>Checks the declared data contract without a renderer, application or external service.</summary>
    [Fact]
    public void ParsedIeee754IntegersMatchTsButFractionsAndOverflowReject()
    {
        string raw = "{\"kind\":\"line\",\"alignment\":\"left\",\"widthUm\":1e4,\"heightUm\":10000.0,\"strokeWidthUm\":1.0,\"strokeColor\":\"#ABCdef\",\"fillColor\":null,\"text\":\"\"}";
        Assert.Equal(10000, DrawingDataContract.Read(raw).WidthUm);
        Assert.Throws<InvalidDataException>(() => DrawingDataContract.Read(raw.Replace("1e4", "10000.5", StringComparison.Ordinal)));
        Assert.Throws<InvalidDataException>(() => DrawingDataContract.Read(raw.Replace("1e4", "1e400", StringComparison.Ordinal)));
    }

    /// <summary>Checks the declared data contract without a renderer, application or external service.</summary>
    [Fact]
    public void TypedRecordsCannotBypassPaintScalarsEnumsOrMinimumFrameChecks()
    {
        DrawingData original = new(DrawingKind.Rectangle, DrawingAlignment.Left, 20000, 20000, new DrawingPaint(1001, "#aBcDeF", "#012345"), "\r\n🩺 <literal>\t");
        Assert.Equal(original.Text, DrawingDataContract.ToText(original));
        Assert.Throws<InvalidDataException>(() => DrawingDataContract.Serialize(original with { Text = "\ud800" }));
        Assert.Throws<InvalidDataException>(() => DrawingDataContract.Serialize(original with { Kind = (DrawingKind)99 }));
        Assert.Throws<InvalidDataException>(() => DrawingDataContract.Serialize(original with { Alignment = (DrawingAlignment)99 }));
        Assert.Throws<InvalidDataException>(() => DrawingDataContract.Serialize(original with { Paint = original.Paint with { StrokeColor = "url(file)" } }));
        Assert.Throws<InvalidDataException>(() => DrawingDataContract.SerializeTextBoxLayout(new TextBoxLayout(DrawingAlignment.Left, 10000, 10000, new DrawingPaint(4001, "#000000", null), 0)));
        Assert.Equal("#aBcDeF", DrawingDataContract.Read(DrawingDataContract.Serialize(original)).Paint.StrokeColor);
    }

    /// <summary>Both raw string APIs accept the exact envelope byte boundary and reject one further JSON whitespace byte.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RawEnvelopeBoundaryCountsAllJsonWhitespace(bool textBox)
    {
        string valid = ValidRaw(textBox);
        object expected = ReadRaw(textBox, valid);
        string exact = valid + new string(' ', 32768 - Encoding.UTF8.GetByteCount(valid));
        Assert.Equal(32768, Encoding.UTF8.GetByteCount(exact));
        Assert.Equal(expected, ReadRaw(textBox, exact));
        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => ReadRaw(textBox, exact + " "));
        Assert.Equal("The drawing data is malformed or unsupported.", failure.Message);
    }

    /// <summary>A semantically valid multibyte drawing exercises the byte guard independently of the early UTF-16 length guard.</summary>
    [Fact]
    public void RawEnvelopeBoundaryCountsUtf8ExpansionBeforeParsing()
    {
        string valid = ValidRaw(false).Replace("literal", new string('Ω', 2000), StringComparison.Ordinal);
        string exact = valid + new string(' ', 32768 - Encoding.UTF8.GetByteCount(valid));
        Assert.True(exact.Length < 32768);
        Assert.Equal(32768, Encoding.UTF8.GetByteCount(exact));
        Assert.Equal(new string('Ω', 2000), DrawingDataContract.Read(exact).Text);
        string oversized = exact + " ";
        Assert.True(oversized.Length < 32768);
        Assert.Equal(32769, Encoding.UTF8.GetByteCount(oversized));
        Assert.Throws<InvalidDataException>(() => DrawingDataContract.Read(oversized));
    }

    /// <summary>Both raw APIs reject actual unpaired UTF-16 before an encoder can replace it.</summary>
    [Theory]
    [InlineData(false, 0xd800)]
    [InlineData(false, 0xdc00)]
    [InlineData(true, 0xd800)]
    [InlineData(true, 0xdc00)]
    public void RawEnvelopeRejectsUnpairedUtf16ContentFree(bool textBox, int codeUnit)
    {
        string raw = ValidRaw(textBox) + new string((char)codeUnit, 1);
        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => ReadRaw(textBox, raw));
        Assert.Equal("The drawing data is malformed or unsupported.", failure.Message);
    }

    /// <summary>The conservative envelope bound accommodates all 2000 permitted astral scalars even when every scalar is escaped.</summary>
    [Fact]
    public void FullyEscapedMaximumScalarPayloadStillFitsRawEnvelope()
    {
        string escaped = string.Concat(Enumerable.Repeat("\\uD83E\\uDE7A", 2000));
        string raw = ValidRaw(false).Replace("literal", escaped, StringComparison.Ordinal);
        Assert.InRange(Encoding.UTF8.GetByteCount(raw), 24000, 32768);
        Assert.Equal(string.Concat(Enumerable.Repeat("🩺", 2000)), DrawingDataContract.Read(raw).Text);
    }

    private static string ValidRaw(bool textBox) => textBox
        ? DrawingDataContract.SerializeTextBoxLayout(new TextBoxLayout(DrawingAlignment.Left, 20000, 20000, new DrawingPaint(1001, "#aBcDeF", null), 1000))
        : DrawingDataContract.Serialize(new DrawingData(DrawingKind.Rectangle, DrawingAlignment.Left, 20000, 20000, new DrawingPaint(1001, "#aBcDeF", null), "literal"));

    private static object ReadRaw(bool textBox, string raw) => textBox ? DrawingDataContract.ReadTextBoxLayout(raw) : (object)DrawingDataContract.Read(raw);
}
