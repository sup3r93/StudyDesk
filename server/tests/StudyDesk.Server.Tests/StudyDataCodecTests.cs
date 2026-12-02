using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;
using Xunit;

namespace StudyDesk.Server.Tests;

/// <summary>Tests the metadata wire boundary independently of either persistence implementation.</summary>
public sealed class StudyDataCodecTests
{
    /// <summary>Legacy empty values converge without inventing study state.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("{ }")]
    [InlineData("{\"formatVersion\":1,\"progress\":{},\"sources\":[]}")]
    public void EmptyStateHasOneCanonicalRepresentation(string json)
    {
        Assert.Equal("{}", StudyDataCodec.Canonicalize(json));
        Assert.True(StudyDataCodec.IsEmpty(json));
    }

    /// <summary>Both languages' content and calendar dates survive a native metadata round trip.</summary>
    [Fact]
    public void ReferencesAndProgressRoundTripWithoutTranslatingUserContent()
    {
        PageStudyDataDto original = new()
        {
            Progress = new() { Status = "to_review", Percent = 75, NextReviewDate = new DateOnly(2026, 12, 1), LastReviewedAt = new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero) },
            Sources = [Reference() with { Title = "Fonte sintetica — synthetic source", Authors = "Autore di prova", AccessedOn = new DateOnly(2026, 11, 28) }],
        };
        string json = StudyDataCodec.Serialize(original);
        PageStudyDataDto restored = StudyDataCodec.Deserialize(json);
        Assert.Equal(original.Progress, restored.Progress);
        Assert.Equal(original.Sources.ToArray(), restored.Sources.ToArray());
        Assert.Equal(json, StudyDataCodec.Serialize(restored));
        Assert.False(StudyDataCodec.IsEmpty(json));
    }

    /// <summary>Future data is preserved as an envelope but cannot be silently downgraded by an editor.</summary>
    [Theory]
    [InlineData("{\"formatVersion\":2,\"future\":true}")]
    [InlineData("{\"formatVersion\":1,\"future\":true}")]
    [InlineData("{\"progress\":{\"future\":true}}")]
    public void UnknownMetadataIsOpaqueInsteadOfEmpty(string raw)
    {
        StudyDataCodec.ValidateEnvelope(raw);
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.Deserialize(raw));
        Assert.False(StudyDataCodec.IsEmpty(raw));
    }

    /// <summary>Duplicate fields, invalid types and unsupported values fail closed.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"progress\":null}")]
    [InlineData("{\"sources\":null}")]
    [InlineData("{\"formatVersion\":1,\"formatVersion\":2}")]
    [InlineData("{\"progress\":{\"status\":\"completed\",\"percent\":99}}")]
    [InlineData("{\"progress\":{\"status\":\"not_started\",\"percent\":1}}")]
    [InlineData("{\"progress\":{\"percent\":101}}")]
    [InlineData("{\"progress\":{\"status\":\"verified\"}}")]
    [InlineData("{\"progress\":{\"nextReviewDate\":\"2026-02-30\"}}")]
    public void InvalidDocumentsAreRejected(string raw) => Assert.ThrowsAny<JsonException>(() => StudyDataCodec.Deserialize(raw));

    /// <summary>Untrusted addresses cannot select a shell scheme or embed credentials.</summary>
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/secret")]
    [InlineData("data:text/html,test")]
    [InlineData("https://user:password@example.invalid/")]
    [InlineData("//example.invalid/path")]
    [InlineData("https://example.invalid/\r\nnext")]
    public void UnsafeReferenceUrlsAreRejected(string url)
    {
        Assert.False(StudyDataCodec.IsSafeSourceUrl(url));
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.Serialize(new() { Sources = [Reference() with { Url = url }] }));
    }

    /// <summary>URLs remain optional and are validated without contacting their host.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("https://example.invalid/reference?q=synthetic#section")]
    [InlineData("http://example.invalid/reference")]
    public void OptionalHttpReferencesAreAccepted(string url) => Assert.True(StudyDataCodec.IsSafeSourceUrl(url));

    /// <summary>Reference identity and count limits prevent ambiguous edits or unbounded lists.</summary>
    [Fact]
    public void ReferenceLimitsAndIdentitiesAreEnforced()
    {
        PageSourceDto source = Reference();
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.Serialize(new() { Sources = [source, source] }));
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.Serialize(new() { Sources = [source with { Id = Guid.Empty }] }));
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.Serialize(new() { Sources = [source with { Title = " " }] }));
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.Serialize(new() { Sources = [source with { PublicationYear = 0 }] }));
        PageSourceDto[] sources = Enumerable.Range(0, 65).Select(_ => Reference()).ToArray();
        Assert.Equal(64, StudyDataCodec.Deserialize(StudyDataCodec.Serialize(new() { Sources = sources[..64] })).Sources.Count);
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.Serialize(new() { Sources = sources }));
    }

    /// <summary>The wire limit measures UTF-8 bytes and accepts the exact boundary, not one byte more.</summary>
    [Fact]
    public void EnvelopeLimitIsExactAndDepthIsBounded()
    {
        string prefix = "{\"future\":\"";
        string suffix = "\"}";
        string exact = prefix + new string('a', StudyDataCodec.MaximumUtf8Bytes - prefix.Length - suffix.Length) + suffix;
        Assert.Equal(StudyDataCodec.MaximumUtf8Bytes, Encoding.UTF8.GetByteCount(exact));
        StudyDataCodec.ValidateEnvelope(exact);
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.ValidateEnvelope(exact.Insert(prefix.Length, "a")));
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.ValidateEnvelope(prefix + new string('è', 32768) + suffix));
        string deep = "{\"future\":" + new string('[', 12) + "0" + new string(']', 12) + "}";
        Assert.ThrowsAny<JsonException>(() => StudyDataCodec.ValidateEnvelope(deep));
    }

    private static PageSourceDto Reference() => new() { Id = Guid.NewGuid(), Title = "Synthetic reference", Url = "https://example.invalid/source" };
}
