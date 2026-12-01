using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace StudyDesk.Maintenance.Tests;

/// <summary>Creates signed inert local fixtures; only public keys are written to disk.</summary>
internal sealed class SignedBundleFiles : IDisposable
{
    private readonly RSA _key = RSA.Create(3072);
    internal SignedBundleFiles(InstallationFiles installation, string version = "0.2.0",
        Action<Dictionary<string, byte[]>>? modifyFiles = null, Action<Dictionary<string, object>>? modifyManifest = null,
        Action<ZipArchive>? addEntries = null, bool tamperSignature = false, Func<byte[], byte[]>? transformManifest = null)
    {
        BundlePath = Path.Combine(installation.Owner, Guid.NewGuid().ToString("N") + ".zip");
        KeyPath = Path.Combine(installation.Owner, Guid.NewGuid().ToString("N") + ".pem");
        File.WriteAllText(KeyPath, _key.ExportSubjectPublicKeyInfoPem());
        Fingerprint = Convert.ToHexString(SHA256.HashData(_key.ExportSubjectPublicKeyInfo()));
        Dictionary<string, byte[]> files = Directory.EnumerateFiles(installation.App, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(installation.App, path).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal);
        modifyFiles?.Invoke(files);
        Dictionary<string, object> manifest = new()
        {
            ["formatVersion"] = 1,
            ["applicationId"] = "StudyDesk",
            ["bundleId"] = Guid.NewGuid().ToString("D"),
            ["targetVersion"] = version,
            ["dataCompatibilityVersion"] = 1,
            ["files"] = files.Select(pair => new { path = pair.Key, length = pair.Value.LongLength, sha256 = Convert.ToHexString(SHA256.HashData(pair.Value)) }).ToArray(),
        };
        modifyManifest?.Invoke(manifest);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
        if (transformManifest is not null) { bytes = transformManifest(bytes); }
        byte[] signature = _key.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        if (tamperSignature) { signature[0] ^= 1; }
        using ZipArchive archive = ZipFile.Open(BundlePath, ZipArchiveMode.Create);
        Write(archive, "update-manifest.json", bytes);
        Write(archive, "update-manifest.sig", signature);
        foreach ((string path, byte[] contents) in files) { Write(archive, "app/" + path, contents); }
        addEntries?.Invoke(archive);
    }

    internal string BundlePath { get; }
    internal string KeyPath { get; }
    internal string Fingerprint { get; }
    internal static void Write(ZipArchive archive, string name, byte[] bytes)
    {
        using Stream output = archive.CreateEntry(name, CompressionLevel.SmallestSize).Open();
        output.Write(bytes);
    }
    public void Dispose() => _key.Dispose();
}
