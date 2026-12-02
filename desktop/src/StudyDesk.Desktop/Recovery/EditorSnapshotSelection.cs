using System.Text.Json;
using StudyDesk.Desktop.Editor;

namespace StudyDesk.Desktop.Recovery;

/// <summary>Checks the exact native editor selection before accepting a renderer snapshot.</summary>
internal static class EditorSnapshotSelection
{
    /// <summary>Returns false for stale channels, pages, sessions, counters and malformed envelopes.</summary>
    internal static bool TryRead(JsonElement snapshot, string channel, Guid pageId, string sessionId,
        long minimumSequence, out long sequence, out string contentJson)
    {
        sequence = 0;
        contentJson = string.Empty;
        if (!EditorProtocol.IsMatchingChannel(snapshot, channel)
            || !snapshot.TryGetProperty("pageId", out JsonElement page) || page.ValueKind != JsonValueKind.String
            || !Guid.TryParse(page.GetString(), out Guid parsedPage) || parsedPage != pageId
            || !snapshot.TryGetProperty("sessionId", out JsonElement session) || session.ValueKind != JsonValueKind.String
            || !string.Equals(session.GetString(), sessionId, StringComparison.Ordinal)
            || !snapshot.TryGetProperty("sequence", out JsonElement counter) || counter.ValueKind != JsonValueKind.Number
            || !counter.TryGetInt64(out long next) || next < minimumSequence
            || !snapshot.TryGetProperty("content", out JsonElement content) || content.ValueKind != JsonValueKind.Object
            || !content.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String || type.GetString() != "doc")
        { return false; }
        sequence = next;
        contentJson = content.GetRawText();
        return true;
    }
}
