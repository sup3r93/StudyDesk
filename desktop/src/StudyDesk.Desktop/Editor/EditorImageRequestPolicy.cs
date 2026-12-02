using System.Text.Json;

namespace StudyDesk.Desktop.Editor;

/// <summary>Accepts only a content-free image-picker request for the current native page session.</summary>
public static class EditorImageRequestPolicy
{
    private const long MaximumSafeJavascriptInteger = 9007199254740991;

    /// <summary>Rejects unknown fields, duplicate aliases, stale identities and replayed request counters.</summary>
    public static bool TryRead(JsonElement message, string channel, Guid expectedPageId,
        string expectedSessionId, long lastRequestSequence, out long requestSequence)
    {
        requestSequence = 0;
        if (message.ValueKind != JsonValueKind.Object || expectedPageId == Guid.Empty
            || string.IsNullOrEmpty(channel) || string.IsNullOrEmpty(expectedSessionId))
        {
            return false;
        }
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (JsonProperty property in message.EnumerateObject())
        {
            if (property.Name is not ("type" or "channel" or "pageId" or "sessionId" or "requestSequence")
                || !names.Add(property.Name))
            {
                return false;
            }
        }
        if (names.Count != 5 || message.GetProperty("type").ValueKind != JsonValueKind.String
            || message.GetProperty("type").GetString() != "requestImage"
            || !EditorProtocol.IsMatchingChannel(message, channel)
            || message.GetProperty("pageId").ValueKind != JsonValueKind.String
            || !message.GetProperty("pageId").TryGetGuid(out Guid pageId) || pageId != expectedPageId
            || message.GetProperty("sessionId").ValueKind != JsonValueKind.String
            || !string.Equals(message.GetProperty("sessionId").GetString(), expectedSessionId, StringComparison.Ordinal)
            || message.GetProperty("requestSequence").ValueKind != JsonValueKind.Number
            || !message.GetProperty("requestSequence").TryGetInt64(out long value)
            || value <= lastRequestSequence || value <= 0 || value > MaximumSafeJavascriptInteger)
        {
            return false;
        }
        requestSequence = value;
        return true;
    }
}
