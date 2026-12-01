using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using StudyDesk.Personal.Core;

namespace StudyDesk.Contracts;

/// <summary>Owns the unchanged strict format-one personal snapshot codec and deterministic whole-record state comparison.</summary>
public static class PersonalSnapshotCodec
{
    /// <summary>Gets the maximum logical UTF-8 size of one persisted personal snapshot.</summary>
    public const int MaximumUtf8Bytes = 128 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        MaxDepth = 16,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    /// <summary>Validates a supported concrete snapshot and emits the same JSON representation as the original v1 store.</summary>
    public static string Encode(IPersonalItem snapshot)
    {
        Validate(snapshot);
        string json = snapshot switch
        {
            PersonalTask task => JsonSerializer.Serialize(task, JsonOptions),
            PersonalCalendarEvent calendar => JsonSerializer.Serialize(calendar, JsonOptions),
            PersonalExam exam => JsonSerializer.Serialize(exam, JsonOptions),
            _ => throw new InvalidDataException("The personal record kind is unsupported."),
        };
        if (Utf8.GetByteCount(json) > MaximumUtf8Bytes) { throw new ArgumentException("The personal snapshot exceeds its byte limit.", nameof(snapshot)); }
        return json;
    }

    /// <summary>Reads a strict bounded v1 snapshot without changing dates, resolving time zones or accepting unknown fields.</summary>
    public static IPersonalItem Decode(PersonalItemKind kind, string snapshotJson)
    {
        try
        {
            if (Utf8.GetByteCount(snapshotJson) > MaximumUtf8Bytes) { throw new InvalidDataException("The personal snapshot exceeds its byte limit."); }
            IPersonalItem snapshot = kind switch
            {
                PersonalItemKind.Task => (IPersonalItem?)JsonSerializer.Deserialize<PersonalTask>(snapshotJson, JsonOptions),
                PersonalItemKind.CalendarEvent => JsonSerializer.Deserialize<PersonalCalendarEvent>(snapshotJson, JsonOptions),
                PersonalItemKind.Exam => JsonSerializer.Deserialize<PersonalExam>(snapshotJson, JsonOptions),
                _ => throw new InvalidDataException("The stored personal revision kind is unsupported."),
            } ?? throw new InvalidDataException("The personal snapshot is empty.");
            Validate(snapshot);
            return snapshot;
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        { throw new InvalidDataException("The personal snapshot has an invalid or unsupported contract.", error); }
    }

    /// <summary>Uses the single cross-platform persisted validator; editing-time clock and registry behavior are excluded.</summary>
    public static void Validate(IPersonalItem snapshot) => PersonalSnapshotValidator.Validate(snapshot);

    /// <summary>Hashes canonical known v1 fields excluding only the root local Version; raw snapshots remain separate and unchanged.</summary>
    public static string StateSha256(PersonalItemKind kind, string snapshotJson)
    {
        string canonical = Encode(Decode(kind, snapshotJson));
        using JsonDocument document = JsonDocument.Parse(canonical);
        using MemoryStream bytes = new();
        using (Utf8JsonWriter writer = new(bytes))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (property.Name != "version") { property.WriteTo(writer); }
            }
            writer.WriteEndObject();
        }
        return Convert.ToHexStringLower(SHA256.HashData(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length))));
    }
}
