using System.Collections.ObjectModel;

namespace StudyDesk.Maintenance;

/// <summary>Describes a complete verified local update against the caller's independently pinned public key.</summary>
/// <param name="BundleId">Authenticated nonzero bundle identity.</param>
/// <param name="TargetVersion">Authenticated binary version.</param>
/// <param name="KeyFingerprint">Matched public SPKI SHA-256 fingerprint.</param>
/// <param name="Files">Immutable app-relative authenticated inventory.</param>
/// <param name="TotalBytes">Bounded actual uncompressed program bytes.</param>
public sealed record VerifiedUpdatePackage(Guid BundleId, string TargetVersion, string KeyFingerprint,
    IReadOnlyList<MaintenanceFile> Files, long TotalBytes);

/// <summary>Shares the exact runtime verifier with a local publisher without introducing additional trust decisions.</summary>
public static class UpdatePackageVerifier
{
    /// <summary>Verifies exact manifest bytes, RSA-PSS signature, pinned public SPKI and every bounded ZIP payload without mutation.</summary>
    public static VerifiedUpdatePackage Verify(string bundlePath, string keyPath, string expectedFingerprint,
        CancellationToken cancellationToken = default)
    {
        SignedUpdateBundle bundle = SignedUpdateBundle.Read(bundlePath, keyPath, expectedFingerprint, cancellationToken);
        return new VerifiedUpdatePackage(bundle.BundleId, bundle.TargetVersion, bundle.KeyFingerprint,
            new ReadOnlyCollection<MaintenanceFile>(bundle.Files.Select(file => new MaintenanceFile(file.RelativePath, file.Length, file.Sha256)).ToList()), bundle.TotalBytes);
    }
}
