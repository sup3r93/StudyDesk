namespace StudyDesk.PackageTool;

/// <summary>Contains only public build inputs; the signing-key path is obtained separately after source approval.</summary>
/// <param name="SourceDirectory">Existing approved final package root.</param>
/// <param name="ApprovedManifestSha256">Independent approval digest of the exact source installation manifest.</param>
/// <param name="OutputPath">New ZIP outside the physical source tree, with an existing ordinary parent directory.</param>
/// <param name="PublicKeyOutputPath">Optional new public SPKI PEM outside the physical source tree.</param>
public sealed record PackageBuildRequest(string SourceDirectory, string ApprovedManifestSha256, string OutputPath,
    string? PublicKeyOutputPath = null);

/// <summary>Reports public publication metadata without exposing the private signing-key path or PEM.</summary>
/// <param name="BundleId">Fresh signed bundle identity.</param>
/// <param name="TargetVersion">Unchanged active version of the approved source package.</param>
/// <param name="SourceManifestSha256">Independently approved source-manifest digest.</param>
/// <param name="BundleSha256">Digest of the complete verified output ZIP.</param>
/// <param name="PublicKeyFingerprint">SPKI SHA-256 fingerprint to deliver through an independent trusted channel.</param>
/// <param name="Files">Number of authenticated application-tree files.</param>
/// <param name="TotalBytes">Total uncompressed payload bytes.</param>
/// <param name="OutputPath">Newly published ZIP.</param>
/// <param name="PublicKeyOutputPath">Newly published public key, if explicitly requested.</param>
/// <param name="StagingDirectory">Owned private staging directory retained for conservative cleanup or inspection.</param>
public sealed record PackageBuildResult(Guid BundleId, string TargetVersion, string SourceManifestSha256,
    string BundleSha256, string PublicKeyFingerprint, int Files, long TotalBytes, string OutputPath,
    string? PublicKeyOutputPath, string StagingDirectory);

/// <summary>Provides a stable content-free error suitable for JSON output without sensitive exception details.</summary>
public sealed class PackageBuildException : IOException
{
    /// <summary>Creates a coded generic failure without retaining a potentially sensitive inner exception.</summary>
    public PackageBuildException(string code) : base("The release package could not be created safely.") => Code = code;

    /// <summary>Gets the stable nonsecret failure code.</summary>
    public string Code { get; }
}
