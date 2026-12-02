using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Recovery;

/// <summary>Records original local text and structure without pretending an unsaved draft is a committed page.</summary>
internal sealed record EditorDraftBaseline(Guid SpaceId, Guid? ParentId, string Title, string ContentJson,
    string ItemKind, bool IsTrashed, long Version)
{
    internal static EditorDraftBaseline From(PageDto page) =>
        new(page.SpaceId, page.ParentId, page.Title, page.ContentJson, page.ItemKind, page.IsTrashed, page.Version);
}

/// <summary>Preserves raw native input and opaque metadata separately from the loaded text baseline.</summary>
internal sealed record EditorDraftRecoveryData(Guid PageId, EditorDraftBaseline Baseline, string RawTitle,
    string ContentJson, string? StudyDataJson, string StudyBaseJson, string RawNextReviewText, string Culture,
    long Revision, long SavedRevision, long StudyRevision, long SavedStudyRevision);

/// <summary>Serializes a closed inert recovery format without parsing or normalizing raw draft fields.</summary>
internal static class EditorDraftRecoveryEnvelope
{
    internal const int MaximumBytes = 4 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private const int StringSegmentCharacters = 256;

    /// <summary>Rejects oversized or unrepresentable input before allocating JSON, then bounds every output write.</summary>
    internal static byte[] Serialize(EditorDraftRecoveryData draft, DateTimeOffset capturedAt)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.PageId == Guid.Empty || draft.Baseline is null || draft.Baseline.SpaceId == Guid.Empty)
        { throw new ArgumentException("The recovery draft requires its original page and space identities.", nameof(draft)); }
        ValidateInputStrings(draft);
        using BoundedRecoveryBuffer output = new();
        using (Utf8JsonWriter writer = new(output))
        {
            writer.WriteStartObject();
            writer.WriteString("format", "studydesk-editor-draft-recovery");
            writer.WriteNumber("formatVersion", 1);
            WriteText(writer, "capturedAtUtc", capturedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            writer.WriteStartObject("draft");
            writer.WriteString("pageId", draft.PageId);
            writer.WriteStartObject("baseline");
            writer.WriteString("spaceId", draft.Baseline.SpaceId);
            if (draft.Baseline.ParentId is Guid parentId) { writer.WriteString("parentId", parentId); }
            else { writer.WriteNull("parentId"); }
            WriteText(writer, "title", draft.Baseline.Title);
            WriteText(writer, "contentJson", draft.Baseline.ContentJson);
            WriteText(writer, "itemKind", draft.Baseline.ItemKind);
            writer.WriteBoolean("isTrashed", draft.Baseline.IsTrashed);
            writer.WriteNumber("version", draft.Baseline.Version);
            writer.WriteEndObject();
            WriteText(writer, "rawTitle", draft.RawTitle);
            WriteText(writer, "contentJson", draft.ContentJson);
            WriteText(writer, "studyDataJson", draft.StudyDataJson);
            WriteText(writer, "studyBaseJson", draft.StudyBaseJson);
            WriteText(writer, "rawNextReviewText", draft.RawNextReviewText);
            WriteText(writer, "culture", draft.Culture);
            writer.WriteNumber("revision", draft.Revision);
            writer.WriteNumber("savedRevision", draft.SavedRevision);
            writer.WriteNumber("studyRevision", draft.StudyRevision);
            writer.WriteNumber("savedStudyRevision", draft.SavedStudyRevision);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.Flush();
        }
        return output.ToArray();
    }

    /// <summary>Counts strict UTF-8 without allocating encoded strings; the aggregate is a lower bound on JSON output.</summary>
    private static void ValidateInputStrings(EditorDraftRecoveryData draft)
    {
        string?[] values = [draft.Baseline.Title, draft.Baseline.ContentJson, draft.Baseline.ItemKind,
            draft.RawTitle, draft.ContentJson, draft.StudyDataJson, draft.StudyBaseJson,
            draft.RawNextReviewText, draft.Culture];
        long aggregateBytes = 0;
        foreach (string? value in values)
        {
            if (value is null) { continue; }
            if (value.Length > MaximumBytes) { throw new InvalidDataException("The exact recovery draft exceeds 4 MiB."); }
            try { aggregateBytes += StrictUtf8.GetByteCount(value); }
            catch (EncoderFallbackException)
            { throw new InvalidDataException("The recovery draft contains unrepresentable Unicode."); }
            if (aggregateBytes > MaximumBytes) { throw new InvalidDataException("The exact recovery draft exceeds 4 MiB."); }
        }
    }

    /// <summary>Flushes bounded string segments so the JSON writer cannot buffer one arbitrarily large escaped token.</summary>
    private static void WriteText(Utf8JsonWriter writer, string name, string? value)
    {
        writer.WritePropertyName(name);
        if (value is null) { writer.WriteNullValue(); return; }
        if (value.Length == 0) { writer.WriteStringValue(string.Empty); return; }
        int position = 0;
        while (position < value.Length)
        {
            int length = Math.Min(StringSegmentCharacters, value.Length - position);
            if (position + length < value.Length && char.IsHighSurrogate(value[position + length - 1])) { length--; }
            writer.WriteStringValueSegment(value.AsSpan(position, length), position + length == value.Length);
            writer.Flush();
            position += length;
        }
    }
}
