using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance;

/// <summary>Describes one authenticated app-tree file; root executables and workspace paths are never payload targets.</summary>
internal sealed record BundleFile(string RelativePath, long Length, string Sha256);

/// <summary>Verifies an exact-byte RSA-PSS manifest with an independently supplied SPKI fingerprint before accepting payload bytes.</summary>
internal sealed class SignedUpdateBundle
{
    /// <summary>Retains immutable authenticated preview metadata without retaining archive handles between preview and apply.</summary>
    private SignedUpdateBundle(string path, Guid bundleId, string version, string fingerprint, string sourceHash,
        FileIdentity identity, IReadOnlyList<BundleFile> files)
    {
        Path = path;
        BundleId = bundleId;
        TargetVersion = version;
        KeyFingerprint = fingerprint;
        SourceHash = sourceHash;
        SourceIdentity = identity;
        Files = files;
        TotalBytes = files.Sum(file => file.Length);
    }

    internal string Path { get; }
    internal Guid BundleId { get; }
    internal string TargetVersion { get; }
    internal string KeyFingerprint { get; }
    internal string SourceHash { get; }
    internal FileIdentity SourceIdentity { get; }
    internal IReadOnlyList<BundleFile> Files { get; }
    internal long TotalBytes { get; }

    /// <summary>Verifies the selected key fingerprint, exact manifest signature, strict ZIP inventory and every bounded payload hash.</summary>
    internal static SignedUpdateBundle Read(string bundlePath, string keyPath, string expectedFingerprint, CancellationToken cancellationToken)
    {
        using RSA key = ReadPublicKey(keyPath, expectedFingerprint, out string fingerprint);
        using FileStream input = MaintenanceFileSystem.OpenExternal(bundlePath, MaintenanceFileSystem.MaximumTotalBytes + 16 * 1024 * 1024);
        FileIdentity identity = MaintenanceFileSystem.ReadIdentity(input.SafeFileHandle);
        (string sourceHash, _) = MaintenanceFileSystem.Hash(input, MaintenanceFileSystem.MaximumTotalBytes + 16 * 1024 * 1024, cancellationToken);
        input.Position = 0;
        using ZipArchive archive = new(input, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count is < 3 or > 10002) { throw InvalidBundle(); }
        Dictionary<string, ZipArchiveEntry> entries = new(StringComparer.Ordinal);
        HashSet<string> aliases = new(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = entry.FullName;
            PackageLayout.ValidateRelativePath(name);
            int unixType = (entry.ExternalAttributes >> 16) & 0xf000;
            if (!aliases.Add(name) || name.EndsWith('/') || (entry.ExternalAttributes & 0x410) != 0
                || unixType is not (0 or 0x8000) || entry.Length < 1 || entry.Length > MaintenanceFileSystem.MaximumFileBytes)
            {
                throw InvalidBundle();
            }
            if (name is not ("update-manifest.json" or "update-manifest.sig") && !name.StartsWith("app/", StringComparison.Ordinal))
            {
                throw InvalidBundle();
            }
            entries.Add(name, entry);
        }
        if (!entries.TryGetValue("update-manifest.json", out ZipArchiveEntry? manifestEntry)
            || !entries.TryGetValue("update-manifest.sig", out ZipArchiveEntry? signatureEntry))
        {
            throw InvalidBundle();
        }
        RawZipPayloads raw = RawZipPayloads.Read(input, archive);
        byte[] manifestBytes = ReadEntry(manifestEntry, raw.Open("update-manifest.json"), 2 * 1024 * 1024, cancellationToken);
        byte[] signature = ReadEntry(signatureEntry, raw.Open("update-manifest.sig"), 1024, cancellationToken);
        if (signature.Length != key.KeySize / 8 || !key.VerifyData(manifestBytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
        {
            throw new MaintenanceException("signature_invalid", "The exact update manifest signature is invalid.");
        }
        using JsonDocument document = JsonDocument.Parse(manifestBytes, new JsonDocumentOptions { MaxDepth = 12 });
        JsonElement manifest = document.RootElement;
        RequireFields(manifest, ["formatVersion", "applicationId", "bundleId", "targetVersion", "dataCompatibilityVersion", "files"]);
        if (Number(manifest, "formatVersion") != 1 || Text(manifest, "applicationId") != "StudyDesk"
            || Number(manifest, "dataCompatibilityVersion") != 1)
        {
            throw InvalidBundle();
        }
        string bundleIdentity = Text(manifest, "bundleId");
        if (!Guid.TryParseExact(bundleIdentity, "D", out Guid bundleId) || bundleId == Guid.Empty || bundleId.ToString("D") != bundleIdentity)
        {
            throw InvalidBundle();
        }
        string version = Text(manifest, "targetVersion");
        VersionPolicy.Compare(version, version);
        JsonElement inventory = manifest.GetProperty("files");
        if (inventory.ValueKind != JsonValueKind.Array || inventory.GetArrayLength() is < 1 or > 10000) { throw InvalidBundle(); }
        Dictionary<string, BundleFile> files = new(StringComparer.Ordinal);
        HashSet<string> fileAliases = new(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        foreach (JsonElement entry in inventory.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireFields(entry, ["path", "length", "sha256"]);
            string relative = Text(entry, "path");
            string[] parts = PackageLayout.ValidateRelativePath(relative);
            if (!PackageLayout.IsAllowedFile(["runtime", "app", version, .. parts], "final") || !fileAliases.Add(relative))
            {
                throw InvalidBundle();
            }
            long length = Number(entry, "length");
            string digest = Text(entry, "sha256").ToUpperInvariant();
            if (length is < 1 or > MaintenanceFileSystem.MaximumFileBytes || digest.Length != 64 || !digest.All(char.IsAsciiHexDigit)
                || (totalBytes += length) > MaintenanceFileSystem.MaximumTotalBytes)
            {
                throw InvalidBundle();
            }
            if (!entries.TryGetValue("app/" + relative, out ZipArchiveEntry? payload) || payload.Length != length)
            {
                throw InvalidBundle();
            }
            using Stream content = raw.Open("app/" + relative);
            (string actualHash, long actualLength) = MaintenanceFileSystem.Hash(content, length, cancellationToken);
            if (actualLength != length || actualHash != digest) { throw InvalidBundle(); }
            files.Add(relative, new BundleFile(relative, length, digest));
        }
        if (entries.Count != files.Count + 2) { throw InvalidBundle(); }
        IEnumerable<string> required = PackageLayout.AppFiles.Concat(PackageLayout.Notices.Select(name => "ThirdParty/" + name))
            .Concat(["editor/index.html", "locales/en-US.pak", "locales/it.pak"]);
        if (required.Any(name => !files.ContainsKey(name))) { throw InvalidBundle(); }
        return new SignedUpdateBundle(System.IO.Path.GetFullPath(bundlePath), bundleId, version, fingerprint, sourceHash,
            identity, new ReadOnlyCollection<BundleFile>(files.Values.OrderBy(file => file.RelativePath, StringComparer.Ordinal).ToList()));
    }

    /// <summary>Revalidates an unchanged signed source before apply, preventing substitution after preview.</summary>
    internal SignedUpdateBundle Recheck(string keyPath, CancellationToken cancellationToken)
    {
        SignedUpdateBundle current = Read(Path, keyPath, KeyFingerprint, cancellationToken);
        if (current.SourceHash != SourceHash || current.SourceIdentity != SourceIdentity || current.BundleId != BundleId)
        {
            throw new MaintenanceException("plan_stale", "The selected update changed after preview.");
        }
        return current;
    }

    /// <summary>Reads a bounded public SPKI PEM and compares the independently provided fingerprint before trusting it.</summary>
    private static RSA ReadPublicKey(string keyPath, string expectedFingerprint, out string fingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedFingerprint);
        string expected = expectedFingerprint.Trim().ToUpperInvariant();
        if (expected.Length != 64 || !expected.All(char.IsAsciiHexDigit))
        {
            throw new MaintenanceException("key_fingerprint_mismatch", "An independent 64-character SPKI SHA-256 fingerprint is required.");
        }
        using FileStream input = MaintenanceFileSystem.OpenExternal(keyPath, 16384);
        using StreamReader reader = new(input, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
        string text = reader.ReadToEnd();
        RSA key = RSA.Create();
        try
        {
            PemFields fields = PemEncoding.Find(text);
            (int start, int length) = fields.Location.GetOffsetAndLength(text.Length);
            if (!text.AsSpan()[fields.Label].SequenceEqual("PUBLIC KEY")
                || !string.IsNullOrWhiteSpace(text[..start]) || !string.IsNullOrWhiteSpace(text[(start + length)..]))
            {
                throw new CryptographicException("Only one public SPKI PEM is supported.");
            }
            key.ImportFromPem(text);
            if (key.KeySize is < 3072 or > 8192) { throw new CryptographicException("The public RSA key size is unsupported."); }
            fingerprint = Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
            if (fingerprint != expected)
            {
                throw new MaintenanceException("key_fingerprint_mismatch", "The selected public key does not match the independent fingerprint.");
            }
            return key;
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException)
        {
            key.Dispose();
            throw new MaintenanceException("key_invalid", "The selected public RSA SPKI key is invalid or unsupported.");
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    /// <summary>Reads one archive entry with actual-byte limits instead of trusting compressed metadata alone.</summary>
    private static byte[] ReadEntry(ZipArchiveEntry entry, Stream content, int maximum, CancellationToken cancellationToken)
    {
        if (entry.Length < 1 || entry.Length > maximum) { throw InvalidBundle(); }
        using Stream stream = content;
        using MemoryStream data = new();
        byte[] buffer = new byte[16384];
        int count;
        while ((count = stream.Read(buffer)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (data.Length + count > maximum) { throw InvalidBundle(); }
            data.Write(buffer, 0, count);
        }
        if (data.Length != entry.Length) { throw InvalidBundle(); }
        return data.ToArray();
    }

    /// <summary>Requires an exact object schema and rejects duplicate, unknown or missing properties.</summary>
    private static void RequireFields(JsonElement element, string[] expected)
    {
        if (element.ValueKind != JsonValueKind.Object) { throw InvalidBundle(); }
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!names.Add(property.Name)) { throw InvalidBundle(); }
        }
        if (!names.SetEquals(expected)) { throw InvalidBundle(); }
    }

    /// <summary>Accepts only a required string property without coercion.</summary>
    private static string Text(JsonElement element, string name)
    {
        JsonElement value = element.GetProperty(name);
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : throw InvalidBundle();
    }

    /// <summary>Accepts only an integral required JSON number within Int64 bounds.</summary>
    private static long Number(JsonElement element, string name)
    {
        JsonElement value = element.GetProperty(name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long result) ? result : throw InvalidBundle();
    }

    /// <summary>Creates a stable frontend failure without printing archive contents, paths or key bytes.</summary>
    private static MaintenanceException InvalidBundle() => new("bundle_invalid", "The signed update bundle is malformed, incomplete or exceeds its bounds.");
}
