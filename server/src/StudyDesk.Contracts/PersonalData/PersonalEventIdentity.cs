using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using StudyDesk.Personal.Core;

namespace StudyDesk.Contracts;

/// <summary>Derives stable event identities from original facts, never from a receiving database's allocated CAS version.</summary>
/// <remarks>Each field, including the domain, is strict UTF-8 with a UInt32 little-endian byte-length prefix.
/// Enum fields use invariant underlying integers. UTC fields use invariant round-trip spelling; raw JSON is hashed without normalization.</remarks>
public static class PersonalEventIdentity
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Identifies the same preexisting revision in independently cloned v1 databases.</summary>
    public static string LegacyRevision(Guid itemId, PersonalItemKind kind, long sourceVersion, DateTimeOffset recordedUtc, string rawSnapshotJson)
    {
        ValidateKind(kind);
        return Hash("studydesk/personal/revision/legacy/v1", Identity(itemId), Number((int)kind), Version(sourceVersion),
            Instant(recordedUtc), SnapshotHash(rawSnapshotJson));
    }

    /// <summary>Identifies the original legacy completion or reopening without inventing an originating device.</summary>
    public static string LegacyTransition(Guid taskId, long sourceVersion, TaskTransitionKind kind, DateTimeOffset occurredUtc, string revisionId)
    {
        ValidateTransition(kind);
        return Hash("studydesk/personal/transition/legacy/v1", Identity(taskId), Version(sourceVersion), Number((int)kind),
            Instant(occurredUtc), Revision(revisionId));
    }

    /// <summary>Identifies one authored revision using its separately persisted random nonce and originating replica.</summary>
    public static string NativeRevision(Guid nonceGuid, Guid replicaGuid, Guid itemId, PersonalItemKind kind, long sourceVersion,
        DateTimeOffset recordedUtc, string rawSnapshotJson)
    {
        ValidateKind(kind);
        return Hash("studydesk/personal/revision/native/v1", Identity(nonceGuid), Identity(replicaGuid), Identity(itemId),
            Number((int)kind), Version(sourceVersion), Instant(recordedUtc), SnapshotHash(rawSnapshotJson));
    }

    /// <summary>Identifies one actual task action independently of later head resolution or replication.</summary>
    public static string NativeTransition(Guid nonceGuid, Guid taskId, long sourceVersion, TaskTransitionKind kind,
        DateTimeOffset occurredUtc, string revisionId)
    {
        ValidateTransition(kind);
        return Hash("studydesk/personal/transition/native/v1", Identity(nonceGuid), Identity(taskId), Version(sourceVersion),
            Number((int)kind), Instant(occurredUtc), Revision(revisionId));
    }

    private static string Hash(string domain, params string[] fields)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, domain);
        foreach (string field in fields) { Append(hash, field); }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void Append(IncrementalHash hash, string field)
    {
        byte[] bytes = Utf8.GetBytes(field);
        Span<byte> length = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(length, checked((uint)bytes.Length));
        hash.AppendData(length);
        hash.AppendData(bytes);
    }

    private static string SnapshotHash(string rawSnapshotJson)
    {
        ArgumentNullException.ThrowIfNull(rawSnapshotJson);
        if (Utf8.GetByteCount(rawSnapshotJson) > PersonalSnapshotCodec.MaximumUtf8Bytes)
        { throw new ArgumentException("The original snapshot exceeds its logical byte limit.", nameof(rawSnapshotJson)); }
        return Convert.ToHexStringLower(SHA256.HashData(Utf8.GetBytes(rawSnapshotJson)));
    }

    private static string Identity(Guid id) => id == Guid.Empty
        ? throw new ArgumentException("A nonempty event identity is required.", nameof(id)) : id.ToString("D");
    private static string Version(long value) => value <= 0
        ? throw new ArgumentOutOfRangeException(nameof(value), "An original positive source version is required.") : Number(value);
    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Instant(DateTimeOffset value) => value.Offset != TimeSpan.Zero
        ? throw new ArgumentException("An original UTC instant is required.", nameof(value)) : value.ToString("O", CultureInfo.InvariantCulture);
    private static string Revision(string value) => value is { Length: 64 }
        && value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f') ? value
        : throw new ArgumentException("A lowercase full SHA-256 revision identity is required.", nameof(value));
    private static void ValidateKind(PersonalItemKind kind)
    { if (!Enum.IsDefined(kind)) { throw new ArgumentOutOfRangeException(nameof(kind)); } }
    private static void ValidateTransition(TaskTransitionKind kind)
    { if (!Enum.IsDefined(kind)) { throw new ArgumentOutOfRangeException(nameof(kind)); } }
}
