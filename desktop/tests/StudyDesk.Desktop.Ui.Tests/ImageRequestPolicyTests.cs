using System.Text.Json;
using StudyDesk.Desktop.Editor;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Exercises image-request identities and replay protection without opening a native picker.</summary>
public sealed class ImageRequestPolicyTests
{
    private static readonly Guid PageId = Guid.NewGuid();
    private const string Channel = "synthetic-channel";
    private const string Session = "synthetic-session";

    /// <summary>A fresh dedicated request counter is accepted without using the document-change sequence.</summary>
    [Fact]
    public void FreshRequestIsAcceptedAndReplayIsRejected()
    {
        JsonElement request = Request();
        Assert.True(EditorImageRequestPolicy.TryRead(request, Channel, PageId, Session, 0, out long sequence));
        Assert.Equal(1, sequence);
        Assert.False(EditorImageRequestPolicy.TryRead(request, Channel, PageId, Session, sequence, out _));
    }

    /// <summary>A message cannot select another page, startup channel or previously open editor session.</summary>
    [Fact]
    public void StaleIdentitiesAreRejected()
    {
        JsonElement request = Request();
        Assert.False(EditorImageRequestPolicy.TryRead(request, "other", PageId, Session, 0, out _));
        Assert.False(EditorImageRequestPolicy.TryRead(request, Channel, Guid.NewGuid(), Session, 0, out _));
        Assert.False(EditorImageRequestPolicy.TryRead(request, Channel, PageId, "other", 0, out _));
        Assert.False(EditorImageRequestPolicy.TryRead(request, Channel, Guid.Empty, Session, 0, out _));
    }

    /// <summary>The renderer cannot provide filesystem paths, URLs, document content or ambiguous aliases.</summary>
    [Theory]
    [InlineData("path")]
    [InlineData("url")]
    [InlineData("content")]
    [InlineData("sequence")]
    [InlineData("Channel")]
    public void ExtraFieldsAreRejected(string field)
    {
        string json = JsonSerializer.Serialize(Request());
        json = json[..^1] + ",\"" + field + "\":\"untrusted\"}";
        Assert.False(EditorImageRequestPolicy.TryRead(JsonElement.Parse(json), Channel, PageId, Session, 0, out _));
    }

    /// <summary>JSON property duplication cannot bypass the exact request envelope.</summary>
    [Fact]
    public void DuplicateFieldIsRejected()
    {
        string json = JsonSerializer.Serialize(Request());
        json = json[..^1] + ",\"requestSequence\":2}";
        Assert.False(EditorImageRequestPolicy.TryRead(JsonElement.Parse(json), Channel, PageId, Session, 0, out _));
    }

    /// <summary>Only positive exact counters representable by both JavaScript and the native protocol are accepted.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("9007199254740992")]
    [InlineData("\"1\"")]
    [InlineData("null")]
    public void InvalidCountersAreRejected(string counter)
    {
        string json = JsonSerializer.Serialize(Request()).Replace("\"requestSequence\":1", "\"requestSequence\":" + counter, StringComparison.Ordinal);
        Assert.False(EditorImageRequestPolicy.TryRead(JsonElement.Parse(json), Channel, PageId, Session, 0, out _));
    }

    private static JsonElement Request() => JsonSerializer.SerializeToElement(new
    {
        type = "requestImage",
        channel = Channel,
        pageId = PageId,
        sessionId = Session,
        requestSequence = 1,
    });
}
