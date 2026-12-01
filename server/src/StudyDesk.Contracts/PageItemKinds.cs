using System.Text.Json;

namespace StudyDesk.Contracts;

/// <summary>Defines explicit container/document categories without inferring types from user-authored text.</summary>
public static class PageItemKinds
{
    /// <summary>Identifies the additive item-kind protocol extension.</summary>
    public const string Capability = "page-item-kind-v1";
    /// <summary>Identifies a study note, including every legacy page without a category.</summary>
    public const string Note = "note";
    /// <summary>Identifies a general editable document.</summary>
    public const string Page = "page";
    /// <summary>Identifies an editable procedure document.</summary>
    public const string Procedure = "procedure";
    /// <summary>Identifies an editable diagram document.</summary>
    public const string Diagram = "diagram";
    /// <summary>Identifies a noneditable container.</summary>
    public const string Folder = "folder";
    /// <summary>Provides the only body stored for a folder.</summary>
    public const string EmptyFolderContentJson = "{\"type\":\"doc\",\"content\":[]}";

    /// <summary>Recognizes the five categories that this version can create or mutate.</summary>
    public static bool IsKnown(string? value) => value is Note or Page or Procedure or Diagram or Folder;

    /// <summary>Recognizes a container without treating unknown future categories as ordinary documents.</summary>
    public static bool IsFolder(string? value) => value == Folder;

    /// <summary>Bounds a future category so it can be retained opaquely in snapshots.</summary>
    public static bool IsValidEnvelope(string? value) => value is { Length: > 0 and <= 48 }
        && value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

    /// <summary>Rejects malformed categories without interpreting or replacing future values.</summary>
    public static void ValidateEnvelope(string? value)
    {
        if (!IsValidEnvelope(value)) { throw new JsonException("The item category is malformed."); }
    }

    /// <summary>Reads the raw field before DTO defaults can hide nulls, aliases, duplicates or an omitted supported value.</summary>
    public static string ReadEnvelope(JsonElement payload, bool requireField = false)
    {
        if (payload.ValueKind != JsonValueKind.Object) { throw new JsonException("The item payload is not an object."); }
        string? result = null;
        bool found = false;
        foreach (JsonProperty property in payload.EnumerateObject())
        {
            if (!string.Equals(property.Name, "itemKind", StringComparison.OrdinalIgnoreCase)) { continue; }
            if (found || property.Name != "itemKind" || property.Value.ValueKind != JsonValueKind.String)
            { throw new JsonException("The item category is ambiguous or has an invalid type."); }
            found = true;
            result = property.Value.GetString();
        }
        if (!found && requireField) { throw new JsonException("The supported item category was omitted."); }
        if (!found) { return Note; }
        ValidateEnvelope(result);
        return result!;
    }

    /// <summary>Distinguishes an omitted legacy field from a present, validated category.</summary>
    public static bool HasField(JsonElement payload) => payload.ValueKind == JsonValueKind.Object
        && payload.EnumerateObject().Any(property => string.Equals(property.Name, "itemKind", StringComparison.OrdinalIgnoreCase));
}
