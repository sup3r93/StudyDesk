using System.IO.Compression;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudyDesk.Launcher;
using StudyDesk.Maintenance;

namespace StudyDesk.PackageTool;

/// <summary>Builds a new offline update from an independently approved, quiescent final package without relabeling its binaries.</summary>
public static class PackageBuilder
{
    /// <summary>Names the only process environment variable from which the CLI obtains its private-key path.</summary>
    public const string SigningKeyEnvironmentVariable = "STUDYDESK_RELEASE_SIGNING_KEY_FILE";
    private const int MaximumManifestBytes = 2 * 1024 * 1024;
    private const long MaximumArchiveBytes = MaintenanceFileSystem.MaximumTotalBytes + 16 * 1024 * 1024;

    /// <summary>Approves and validates the source before invoking the signing-key provider, then verifies a durable ZIP before publication.</summary>
    /// <remarks>The independent manifest digest expresses build approval. It does not authenticate an otherwise untrusted producer.</remarks>
    public static PackageBuildResult Build(PackageBuildRequest request, Func<string?>? signingKeyPathProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            return BuildCore(request, signingKeyPathProvider ?? (() => Environment.GetEnvironmentVariable(
                SigningKeyEnvironmentVariable, EnvironmentVariableTarget.Process)), cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (PackageBuildException) { throw; }
        catch (InstallationBusyException) { throw new PackageBuildException("source_busy"); }
        catch (Exception error) when (IsExpected(error))
        {
            throw new PackageBuildException("build_failed");
        }
    }

    /// <summary>Shares explicit validation categories without ever emitting raw filesystem or cryptographic exception messages.</summary>
    internal static bool IsExpected(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException
        or ArgumentException or InvalidOperationException or CryptographicException or JsonException or SecurityException
        or NotSupportedException or OverflowException;

    /// <summary>Requires an ordinary local absolute path and rejects device, UNC, ADS and ambiguous final filename forms.</summary>
    internal static string AbsoluteLocalPath(string path, bool file)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith("\\\\", StringComparison.Ordinal))
        {
            throw new PackageBuildException("path_invalid");
        }
        string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetPathRoot(normalized) is not { Length: 3 }) { throw new PackageBuildException("path_invalid"); }
        if (file) { PackageLayout.ValidateRelativePath(Path.GetFileName(normalized)); }
        return normalized;
    }

    private static PackageBuildResult BuildCore(PackageBuildRequest request, Func<string?> keyProvider, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string source = AbsoluteLocalPath(request.SourceDirectory, file: false);
        string output = AbsoluteLocalPath(request.OutputPath, file: true);
        string? publicOutput = request.PublicKeyOutputPath is null ? null : AbsoluteLocalPath(request.PublicKeyOutputPath, file: true);
        if (request.ApprovedManifestSha256 is not { Length: 64 } || !request.ApprovedManifestSha256.All(char.IsAsciiHexDigit))
        {
            throw new PackageBuildException("approval_invalid");
        }
        string approval = request.ApprovedManifestSha256.ToUpperInvariant();
        if (publicOutput is not null && output.Equals(publicOutput, StringComparison.OrdinalIgnoreCase))
        {
            throw new PackageBuildException("output_invalid");
        }
        RequireAbsent(output);
        if (publicOutput is not null) { RequireAbsent(publicOutput); }
        string outputDirectory = Path.GetDirectoryName(output)!;
        string? publicDirectory = publicOutput is null ? null : Path.GetDirectoryName(publicOutput)!;
        using IDisposable outputParents = MaintenanceFileSystem.GuardParents(output);
        using IDisposable? publicParents = publicOutput is null ? null : MaintenanceFileSystem.GuardParents(publicOutput);
        using IDisposable sourceParents = MaintenanceFileSystem.GuardParents(Path.Combine(source, "producer-root-guard"));
        string canonicalSource = MaintenanceFileSystem.CanonicalDirectoryPath(source);
        RequireOutsideSource(canonicalSource, MaintenanceFileSystem.CanonicalDirectoryPath(outputDirectory));
        if (publicDirectory is not null) { RequireOutsideSource(canonicalSource, MaintenanceFileSystem.CanonicalDirectoryPath(publicDirectory)); }

        using InstallationLease lease = InstallationLease.AcquireApplication(source);
        string manifestPath = MaintenanceFileSystem.PathInRoot(source, PackageLayout.ManifestPath);
        using IDisposable manifestParents = MaintenanceFileSystem.GuardParents(manifestPath);
        using FileStream manifestInput = MaintenanceFileSystem.OpenChecked(manifestPath);
        byte[] approvedManifest = ReadBounded(manifestInput, MaximumManifestBytes, cancellationToken);
        string actualApproval = Convert.ToHexString(SHA256.HashData(approvedManifest));
        if (actualApproval != approval) { throw new PackageBuildException("approval_mismatch"); }
        InstallManifest installation = InstallManifest.Parse(approvedManifest);
        LaunchPlan sourcePlan = LaunchPlan.Create(source, lease, cancellationToken);
        if (sourcePlan.Profile != "final" || sourcePlan.Version != installation.ActiveVersion)
        {
            throw new PackageBuildException("source_invalid");
        }
        string prefix = "runtime/app/" + sourcePlan.Version + "/";
        List<PayloadFile> payload = [];
        long totalBytes = 0;
        foreach ((string path, string digest) in installation.Files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!path.StartsWith(prefix, StringComparison.Ordinal)) { continue; }
            VerifiedFile file = MaintenanceFileSystem.ReadFile(source, path, cancellationToken);
            if (file.Length is < 1 or > MaintenanceFileSystem.MaximumFileBytes || file.Sha256 != digest
                || payload.Count >= 10000 || (totalBytes += file.Length) > MaintenanceFileSystem.MaximumTotalBytes)
            {
                throw new PackageBuildException("source_changed");
            }
            payload.Add(new PayloadFile(path[prefix.Length..], file));
        }
        if (payload.Count == 0) { throw new PackageBuildException("source_invalid"); }
        Guid bundleId = Guid.NewGuid();
        byte[] manifest = CreateManifest(bundleId, sourcePlan.Version, payload);

        // The provider is deliberately unreachable until both the external approval pin and every source hash pass.
        string fingerprint;
        byte[] publicPem;
        byte[] signature;
        using (RSA signingKey = ReleaseSigningKey.Load(keyProvider, canonicalSource, cancellationToken))
        {
            fingerprint = Convert.ToHexString(SHA256.HashData(signingKey.ExportSubjectPublicKeyInfo()));
            publicPem = Encoding.ASCII.GetBytes(signingKey.ExportSubjectPublicKeyInfoPem());
            signature = signingKey.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        }
        cancellationToken.ThrowIfCancellationRequested();
        string staging = Path.Combine(outputDirectory, ".studydesk-package-" + Guid.NewGuid().ToString("N"));
        PrivatePathSecurity.CreateDirectory(staging);
        using IDisposable stagingParents = MaintenanceFileSystem.GuardParents(Path.Combine(staging, "staging-guard"));
        PrivatePathSecurity.RequirePrivateDirectory(staging);
        string publicName = "release-public.pem";
        string bundleName = "bundle.partial";
        VerifiedFile stagedPublic = WriteOwned(staging, publicName, stream => stream.Write(publicPem), cancellationToken);
        VerifiedFile stagedBundle = WriteOwned(staging, bundleName, stream =>
        {
            using BoundedWriteStream bounded = new(stream, MaximumArchiveBytes);
            using ZipArchive archive = new(bounded, ZipArchiveMode.Create, leaveOpen: true);
            WriteEntry(archive, "update-manifest.json", manifest);
            WriteEntry(archive, "update-manifest.sig", signature);
            foreach (PayloadFile file in payload) { CopyPayload(archive, source, file, cancellationToken); }
        }, cancellationToken);
        string stagedPath = Path.Combine(staging, bundleName);
        VerifiedUpdatePackage verified;
        try
        {
            verified = UpdatePackageVerifier.Verify(stagedPath, Path.Combine(staging, publicName), fingerprint, cancellationToken);
        }
        catch (Exception error) when (IsExpected(error)) { throw new PackageBuildException("verification_failed"); }
        if (verified.BundleId != bundleId || verified.TargetVersion != sourcePlan.Version || verified.Files.Count != payload.Count
            || verified.TotalBytes != totalBytes || verified.KeyFingerprint != fingerprint)
        {
            throw new PackageBuildException("verification_failed");
        }
        cancellationToken.ThrowIfCancellationRequested();
        LaunchPlan finalSource = LaunchPlan.Create(source, lease, cancellationToken);
        if (finalSource.Version != sourcePlan.Version || finalSource.InstallationId != sourcePlan.InstallationId)
        {
            throw new PackageBuildException("source_changed");
        }
        RequireUnchanged(staging, stagedBundle, cancellationToken);
        RequireUnchanged(staging, stagedPublic, cancellationToken);
        RequireAbsent(output);
        if (publicOutput is not null)
        {
            RequireAbsent(publicOutput);
            MaintenanceFileSystem.WriteNew(publicDirectory!, Path.GetFileName(publicOutput), stream => stream.Write(publicPem));
        }
        cancellationToken.ThrowIfCancellationRequested();
        // A new sibling on the same volume is published atomically, with overwrite disabled.
        PackagePublicationTestHooks.AtBeforeMove(stagedPath);
        File.Move(stagedPath, output, overwrite: false);
        try
        {
            // The published handle must identify the exact bytes and file object accepted before the move.
            RequireUnchanged(outputDirectory, stagedBundle with { RelativePath = Path.GetFileName(output) }, CancellationToken.None);
        }
        catch (Exception error) when (IsExpected(error))
        {
            // Never remove or report success for an output whose post-publication identity cannot be established.
            throw new PackageBuildException("publication_uncertain");
        }
        // Retain the public verifier key in owned staging without post-commit cleanup.
        return new PackageBuildResult(bundleId, sourcePlan.Version, approval, stagedBundle.Sha256, fingerprint,
            payload.Count, totalBytes, output, publicOutput, staging);
    }

    private static void RequireAbsent(string path)
    {
        if (Path.Exists(path)) { throw new PackageBuildException("output_exists"); }
    }

    private static void RequireOutsideSource(string canonicalSource, string canonicalOutputParent)
    {
        if (canonicalOutputParent.Equals(canonicalSource, StringComparison.OrdinalIgnoreCase)
            || canonicalOutputParent.StartsWith(canonicalSource + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new PackageBuildException("output_overlaps_source");
        }
    }

    private static byte[] ReadBounded(Stream input, int maximum, CancellationToken cancellationToken)
    {
        if (input.Length is < 1 || input.Length > maximum) { throw new PackageBuildException("source_invalid"); }
        using MemoryStream result = new();
        byte[] buffer = new byte[16384];
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Length + count > maximum) { throw new PackageBuildException("source_invalid"); }
            result.Write(buffer, 0, count);
        }
        return result.ToArray();
    }

    private static byte[] CreateManifest(Guid bundleId, string version, List<PayloadFile> files)
    {
        using MemoryStream bytes = new();
        using Utf8JsonWriter writer = new(bytes);
        writer.WriteStartObject();
        writer.WriteNumber("formatVersion", 1);
        writer.WriteString("applicationId", "StudyDesk");
        writer.WriteString("bundleId", bundleId.ToString("D"));
        writer.WriteString("targetVersion", version);
        writer.WriteNumber("dataCompatibilityVersion", 1);
        writer.WriteStartArray("files");
        foreach (PayloadFile file in files)
        {
            writer.WriteStartObject();
            writer.WriteString("path", file.RelativePath);
            writer.WriteNumber("length", file.Source.Length);
            writer.WriteString("sha256", file.Source.Sha256);
            writer.WriteEndObject();
            writer.Flush();
            if (bytes.Length > MaximumManifestBytes) { throw new PackageBuildException("manifest_limit_exceeded"); }
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        if (bytes.Length > MaximumManifestBytes) { throw new PackageBuildException("manifest_limit_exceeded"); }
        return bytes.ToArray();
    }

    private static VerifiedFile WriteOwned(string directory, string relative, Action<FileStream> writer, CancellationToken cancellationToken)
    {
        FileIdentity identity = default;
        string digest = string.Empty;
        long length = 0;
        MaintenanceFileSystem.WriteNew(directory, relative, (stream, createdIdentity) =>
        {
            identity = createdIdentity;
            writer(stream);
            stream.Flush(flushToDisk: true);
            (digest, length) = MaintenanceFileSystem.Hash(stream, MaximumArchiveBytes, cancellationToken);
        });
        return new VerifiedFile(relative, length, digest, identity);
    }

    private static void RequireUnchanged(string root, VerifiedFile expected, CancellationToken cancellationToken)
    {
        string path = MaintenanceFileSystem.PathInRoot(root, expected.RelativePath);
        using IDisposable parents = MaintenanceFileSystem.GuardParents(path);
        using FileStream stream = MaintenanceFileSystem.OpenChecked(path);
        if (MaintenanceFileSystem.ReadIdentity(stream.SafeFileHandle) != expected.Identity) { throw new PackageBuildException("staging_changed"); }
        (string digest, long length) = MaintenanceFileSystem.Hash(stream, MaximumArchiveBytes, cancellationToken);
        if (digest != expected.Sha256 || length != expected.Length) { throw new PackageBuildException("staging_changed"); }
    }

    private static void WriteEntry(ZipArchive archive, string path, byte[] bytes)
    {
        ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        entry.ExternalAttributes = 0;
        using Stream output = entry.Open();
        output.Write(bytes);
    }

    private static void CopyPayload(ZipArchive archive, string source, PayloadFile file, CancellationToken cancellationToken)
    {
        string path = MaintenanceFileSystem.PathInRoot(source, file.Source.RelativePath);
        using IDisposable parents = MaintenanceFileSystem.GuardParents(path);
        using FileStream input = MaintenanceFileSystem.OpenChecked(path);
        if (MaintenanceFileSystem.ReadIdentity(input.SafeFileHandle) != file.Source.Identity || input.Length != file.Source.Length)
        {
            throw new PackageBuildException("source_changed");
        }
        ZipArchiveEntry entry = archive.CreateEntry("app/" + file.RelativePath, CompressionLevel.Optimal);
        entry.ExternalAttributes = 0;
        using Stream output = entry.Open();
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[1024 * 1024];
        long length = 0;
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((length += count) > file.Source.Length) { throw new PackageBuildException("source_changed"); }
            hash.AppendData(buffer, 0, count);
            output.Write(buffer, 0, count);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (length != file.Source.Length || Convert.ToHexString(hash.GetHashAndReset()) != file.Source.Sha256
            || MaintenanceFileSystem.ReadIdentity(input.SafeFileHandle) != file.Source.Identity)
        {
            throw new PackageBuildException("source_changed");
        }
    }

    private sealed record PayloadFile(string RelativePath, VerifiedFile Source);
}
