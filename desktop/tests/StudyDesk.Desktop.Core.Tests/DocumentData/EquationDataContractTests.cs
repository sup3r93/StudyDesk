using System.Text.Json;
using StudyDesk.Contracts;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.DocumentData;

/// <summary>Qualifies the inert equation contract against shared TypeScript fixtures and strict raw JSON boundaries.</summary>
public sealed class EquationDataContractTests
{
    /// <summary>Returns the shared normative fixture rows without retaining a JsonDocument lifetime.</summary>
    public static IEnumerable<object[]> Cases()
    {
        using Stream stream = typeof(EquationDataContractTests).Assembly.GetManifestResourceStream("RichObjects.equations.json")!;
        using JsonDocument document = JsonDocument.Parse(stream);
        foreach (JsonElement value in document.RootElement.EnumerateArray()) { yield return [value.GetProperty("id").GetString()!, value.GetRawText()]; }
    }

    /// <summary>Checks the declared data contract without a renderer, application or external service.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void SharedTsFixtureHasIdenticalMeaningAndOriginalSource(string id, string json)
    {
        Assert.False(string.IsNullOrEmpty(id));
        using JsonDocument fixture = JsonDocument.Parse(json);
        JsonElement row = fixture.RootElement;
        if (!row.GetProperty("valid").GetBoolean())
        {
            if (row.TryGetProperty("source", out JsonElement source))
            {
                string? decoded;
                try { decoded = source.GetString(); }
                catch (InvalidOperationException)
                {
                    Assert.Throws<InvalidDataException>(() => EquationDataContract.Read("{\"formatVersion\":1,\"source\":" + source.GetRawText() + ",\"expression\":{\"kind\":\"identifier\",\"value\":\"x\"}}"));
                    return;
                }
                Assert.Throws<InvalidDataException>(() => EquationDataContract.Parse(decoded!));
            }
            else { Assert.Throws<InvalidDataException>(() => EquationDataContract.Read(row.GetProperty("value"))); }
            return;
        }
        JsonElement expected = row.GetProperty("value");
        EquationData actual = EquationDataContract.Read(expected);
        Assert.Equal(expected.GetProperty("source").GetString(), EquationDataContract.ToSource(actual));
        Assert.Equal(row.GetProperty("text").GetString(), EquationDataContract.ToText(actual));
        Assert.Equal(actual, EquationDataContract.Parse(actual.Source));
        string encoded = EquationDataContract.Serialize(actual);
        using JsonDocument serialized = JsonDocument.Parse(encoded);
        Assert.True(JsonElement.DeepEquals(expected, serialized.RootElement));
        Assert.Equal(actual, EquationDataContract.Read(encoded));
        EquationDataContract.Validate(expected);
    }

    /// <summary>Checks the declared data contract without a renderer, application or external service.</summary>
    [Theory]
    [InlineData("{\"formatVersion\":1,\"formatVersion\":1,\"source\":\"x\",\"expression\":{\"kind\":\"identifier\",\"value\":\"x\"}}")]
    [InlineData("{\"formatVersion\":1,\"Source\":\"x\",\"expression\":{\"kind\":\"identifier\",\"value\":\"x\"}}")]
    [InlineData("{\"formatVersion\":1,\"source\":\"x\",\"expression\":{\"kind\":\"identifier\",\"value\":\"x\",\"value\":\"x\"}}")]
    [InlineData("{\"formatVersion\":1,\"source\":\"x\",\"expression\":{\"kind\":\"identifier\",\"value\":\"x\"},\"\":0}")]
    [InlineData("null")]
    [InlineData("{")]
    public void RawDuplicateAliasesAndMalformedJsonRejectWithoutPayloadInError(string raw)
    {
        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => EquationDataContract.Read(raw));
        Assert.Equal("The equation data is malformed or unsupported.", failure.Message);
    }

    /// <summary>Checks the declared data contract without a renderer, application or external service.</summary>
    [Theory]
    [InlineData("\ud800")]
    [InlineData("\udc00")]
    [InlineData("a+\ud800x")]
    public void TypedSourceRejectsUnpairedUtf16WithoutReplacement(string source) => Assert.Throws<InvalidDataException>(() => EquationDataContract.Parse(source));

    /// <summary>Checks the declared data contract without a renderer, application or external service.</summary>
    [Fact]
    public void TypedSerializerCannotBypassSourceTreeOrResourceChecks()
    {
        EquationData valid = EquationDataContract.Parse("x_1^2");
        Assert.Throws<InvalidDataException>(() => EquationDataContract.Serialize(valid with { Source = "y_1^2" }));
        Assert.Throws<InvalidDataException>(() => EquationDataContract.Serialize(valid with { Expression = new EquationScript(new EquationIdentifier("x"), null, null) }));
        Assert.Throws<InvalidDataException>(() => EquationDataContract.Serialize(valid with { Expression = new EquationIdentifier(new string('a', 10000)) }));
        Assert.Throws<InvalidDataException>(() => EquationDataContract.Serialize(valid with { Expression = new EquationUnary("*", new EquationIdentifier("x")) }));
        Assert.Throws<InvalidDataException>(() => EquationDataContract.Serialize(valid with { FormatVersion = 2 }));
        Assert.Equal("x_1^2", EquationDataContract.ToSource(valid));
        Assert.Throws<InvalidDataException>(() => EquationDataContract.Read(new string(' ', EquationDataContract.MaximumSerializedBytes + 1)));
    }
}
