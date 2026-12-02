using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudyDesk.Contracts.PersonalSync;

/// <summary>Owns the bounded strict wire grammar and device/archive-bound immutable operation digest.</summary>
public static class PersonalSyncWire
{
    /// <summary>Gets the capability, including explicit whole-head decisions with exact remote revision CAS.</summary>
    public const string Capability = "personal-owner-sync-v1";
    /// <summary>Gets the maximum number of intents in one transaction.</summary>
    public const int MaximumOperations = 8;
    /// <summary>Gets the maximum request or response size in UTF-8 bytes.</summary>
    public const int MaximumMessageBytes = 8 * 1024 * 1024;
    /// <summary>Gets the maximum serialized size of one operation.</summary>
    public const int MaximumOperationBytes = 1024 * 1024;
    /// <summary>Gets the maximum entries in one bounded page.</summary>
    public const int MaximumPageEntries = 64;
    /// <summary>Gets limits which clients must enforce before staging or applying a complete snapshot.</summary>
    public static PersonalLimits Limits { get; } = new(MaximumOperations, MaximumMessageBytes, 128 * 1024,
        MaximumPageEntries, MaximumMessageBytes, 100_000, 512L * 1024 * 1024);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        MaxDepth = 32,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false), new CanonicalGuidConverter() },
    };

    /// <summary>Serializes a bounded message with the canonical strict wire spelling.</summary>
    public static byte[] Serialize<T>(T value)
    {
        using LimitedMemoryStream bytes = new();
        JsonSerializer.Serialize(bytes, value, Options);
        return bytes.ToArray();
    }

    /// <summary>Reads one strict bounded UTF-8 message, rejecting unknown members, duplicate properties and noncanonical identifiers.</summary>
    public static T Deserialize<T>(ReadOnlySpan<byte> bytes) where T : class
    {
        if (bytes.Length > MaximumMessageBytes) { throw new InvalidDataException("The personal sync message exceeds its byte limit."); }
        try { return JsonSerializer.Deserialize<T>(bytes, Options) ?? throw new InvalidDataException("The personal sync message is empty."); }
        catch (Exception error) when (error is JsonException or ArgumentException or NullReferenceException) { throw new InvalidDataException("The personal sync message is invalid.", error); }
    }

    /// <summary>Hashes exact snapshot text and all intent fields, scoped to the full binding and credential device.</summary>
    public static string OperationSha256(PersonalBinding binding, Guid deviceId, PersonalOperation operation)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(operation);
        byte[] bytes = Serialize(new DigestEnvelope("studydesk-personal-operation-v1", binding, deviceId,
            operation with { OperationDigest = "" }));
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>Hashes original strict UTF-8 snapshot bytes without reserializing the stored facts.</summary>
    public static string SnapshotSha256(string snapshotJson) => Convert.ToHexStringLower(
        SHA256.HashData(new UTF8Encoding(false, true).GetBytes(snapshotJson)));

    /// <summary>Recognizes immutable lowercase SHA-256 identifiers without culture-dependent conversions.</summary>
    public static bool IsSha256(string? value) => value is { Length: 64 } && value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private sealed class LimitedMemoryStream : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) { Bound(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Bound(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Bound(1); base.WriteByte(value); }
        private void Bound(int count)
        { if (Length + count > MaximumMessageBytes) { throw new InvalidDataException("The personal sync message exceeds its byte limit."); } }
    }
    private sealed record DigestEnvelope(string Domain, PersonalBinding Binding, Guid DeviceId, PersonalOperation Operation);
    private sealed class CanonicalGuidConverter : JsonConverter<Guid>
    {
        public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            string? value = reader.GetString();
            return Guid.TryParseExact(value, "D", out Guid result) && value == result.ToString("D")
                ? result : throw new JsonException("A canonical identifier is required.");
        }
        public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString("D"));
    }
}
