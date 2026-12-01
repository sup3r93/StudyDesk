using System.IO;
using System.Text.Json;
using StudyDesk.Contracts;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.DocumentData;

/// <summary>Qualifies exact layout fields and parsed-number semantics through the real shared contract.</summary>
public sealed class DocumentLayoutContractTests
{
    private const string Layout = "{\"widthUm\":254000,\"heightUm\":304800,\"marginTopUm\":12700,\"marginRightUm\":25400,\"marginBottomUm\":38100,\"marginLeftUm\":50800}";

    /// <summary>Legacy absence is version one and never creates a geometry projection or modifies the supplied JSON.</summary>
    [Theory]
    [InlineData("{\"type\":\"doc\"}")]
    [InlineData("{\"type\":\"doc\",\"attrs\":{}}")]
    [InlineData("{\"type\":\"doc\",\"attrs\":{\"pageFormat\":\"letter\",\"pageOrientation\":\"landscape\",\"pageMarginMm\":20.0}}")]
    public void LegacyDocumentRemainsUnversioned(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        string before = document.RootElement.GetRawText();
        Assert.Null(DocumentLayoutContract.ReadLayout(document.RootElement));
        Assert.Equal(before, document.RootElement.GetRawText());
    }

    /// <summary>Independent margins override validated legacy geometry only when version two is explicit.</summary>
    [Fact]
    public void ReadsAllSixPhysicalValuesWithoutNormalizingRawJson()
    {
        string json = "  {\"type\":\"doc\",\"attrs\":{\"pageFormat\":\"letter\",\"pageOrientation\":\"landscape\",\"pageMarginMm\":15,\"documentFormatVersion\":2,\"layout\":" + Layout + "}} ";
        using JsonDocument document = JsonDocument.Parse(json);
        string before = document.RootElement.GetRawText();
        Assert.Equal(new DocumentPageLayout(254000, 304800, 12700, 25400, 38100, 50800), DocumentLayoutContract.ReadLayout(document.RootElement));
        Assert.Equal(before, document.RootElement.GetRawText());
    }

    /// <summary>JSON numeric lexical variants follow the same parsed IEEE754 integer-value rule as JavaScript.</summary>
    [Theory]
    [InlineData("50000")]
    [InlineData("50000.0")]
    [InlineData("5e4")]
    public void ParsedIntegerValuesHaveTheSameMeaning(string width)
    {
        using JsonDocument document = JsonDocument.Parse("{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":2.0,\"layout\":{\"widthUm\":" + width + ",\"heightUm\":50000,\"marginTopUm\":0,\"marginRightUm\":0,\"marginBottomUm\":0,\"marginLeftUm\":0}}}");
        Assert.Equal(new DocumentPageLayout(50000, 50000, 0, 0, 0, 0), DocumentLayoutContract.ReadLayout(document.RootElement));
    }

    /// <summary>Exactly the minimum body and maximum paper/margin values remain supported.</summary>
    [Theory]
    [InlineData(50000, 15000)]
    [InlineData(600000, 100000)]
    public void PhysicalBoundaryValuesAreInclusive(int size, int margin)
    {
        JsonElement document = JsonSerializer.SerializeToElement(new { type = "doc", attrs = new { documentFormatVersion = 2, layout = new { widthUm = size, heightUm = size, marginTopUm = margin, marginRightUm = margin, marginBottomUm = margin, marginLeftUm = margin } } });
        Assert.Equal(size, DocumentLayoutContract.ReadLayout(document)!.WidthUm);
    }

    /// <summary>Produces malformed version, field, duplicate, type, geometry and range cases for the actual parser.</summary>
    public static IEnumerable<object[]> InvalidDocuments()
    {
        foreach (string attrs in new[]
        {
            "null", "[]", "{\"documentFormatVersion\":1}", "{\"documentFormatVersion\":null}",
            "{\"documentFormatVersion\":3,\"layout\":" + Layout + "}",
            "{\"documentFormatVersion\":2.5,\"layout\":" + Layout + "}",
            "{\"documentFormatVersion\":2}", "{\"layout\":" + Layout + "}",
            "{\"documentFormatVersion\":2,\"layout\":null}",
            "{\"documentFormatVersion\":2,\"documentFormatVersion\":2,\"layout\":" + Layout + "}",
            "{\"DocumentFormatVersion\":2,\"layout\":" + Layout + "}",
            "{\"documentFormatVersion\":2,\"layout\":" + Layout + ",\"futureFlag\":true}",
            "{\"documentFormatVersion\":2,\"layout\":" + Layout + ",\"pageFormat\":\"a3\"}",
            "{\"documentFormatVersion\":2,\"layout\":" + Layout + ",\"pageOrientation\":null}",
            "{\"documentFormatVersion\":2,\"layout\":" + Layout + ",\"pageMarginMm\":20.5}",
        }) { yield return ["{\"type\":\"doc\",\"attrs\":" + attrs + "}"]; }
        foreach (string changed in new[]
        {
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":49999", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":600001", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":254000.1", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":1e400", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":\"254000\"", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":null", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":true", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000,", "", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"WidthUm\":254000", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":254000,\"widthUm\":254000", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":254000,\"future\":0", StringComparison.Ordinal),
            Layout.Replace("\"marginTopUm\":12700", "\"marginTopUm\":-1", StringComparison.Ordinal),
            Layout.Replace("\"marginTopUm\":12700", "\"marginTopUm\":100001", StringComparison.Ordinal),
            Layout.Replace("\"widthUm\":254000", "\"widthUm\":50000", StringComparison.Ordinal),
        }) { yield return ["{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":2,\"layout\":" + changed + "}}"]; }
        yield return ["{\"type\":\"doc\",\"type\":\"doc\"}"];
        yield return ["{\"type\":\"doc\",\"attrs\":{},\"attrs\":{}}"];
        yield return ["{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":2,\"layout\":{\"widthUm\":50000,\"heightUm\":50000,\"marginTopUm\":15001,\"marginRightUm\":15000,\"marginBottomUm\":15000,\"marginLeftUm\":15000}}}"];
    }

    /// <summary>Malformed or future interpreted layouts fail without including payload contents in the error.</summary>
    [Theory]
    [MemberData(nameof(InvalidDocuments))]
    public void RejectsMalformedOrUninterpretableLayouts(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => DocumentLayoutContract.ReadLayout(document.RootElement));
        Assert.DoesNotContain(json, error.Message, StringComparison.Ordinal);
    }
}
