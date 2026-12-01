using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using StudyDesk.Launcher;
using StudyDesk.Maintenance;
using Xunit;

namespace StudyDesk.PackageTool.Tests;

/// <summary>Exercises real signed output, independent Core verification and conservative publication failures with ephemeral keys.</summary>
public sealed partial class PackageBuilderTests
{
    private static readonly string[] ManifestFields = ["applicationId", "bundleId", "dataCompatibilityVersion", "files", "formatVersion", "targetVersion"];
    private static readonly string[] FileFields = ["length", "path", "sha256"];
    /// <summary>Builds without relabeling, verifies exact PSS bytes independently and leaves the approved source byte-for-byte unchanged.</summary>
    [Fact]
    public void ApprovedSourceRoundTripsThroughIndependentVerifierAndPss()
    {
        using PackageFixture fixture = new();
        Dictionary<string, string> before = fixture.SourceSnapshot();
        PackageBuildResult result = PackageBuilder.Build(fixture.Request, () => fixture.PrivateKeyPath);
        VerifiedUpdatePackage verified = UpdatePackageVerifier.Verify(result.OutputPath, fixture.PublicKeyPath, fixture.Fingerprint);
        Assert.Equal(fixture.Version, result.TargetVersion);
        Assert.Equal(fixture.Version, verified.TargetVersion);
        Assert.Equal(fixture.Fingerprint, result.PublicKeyFingerprint);
        Assert.Equal(result.BundleId, verified.BundleId);
        Assert.Equal(result.TotalBytes, verified.TotalBytes);
        Assert.Equal(fixture.Approval, result.SourceManifestSha256);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fixture.OutputPath))), result.BundleSha256);
        Assert.Equal(File.ReadAllText(fixture.PublicKeyPath), File.ReadAllText(fixture.PublicOutputPath));
        Assert.Equal(before.OrderBy(pair => pair.Key, StringComparer.Ordinal), fixture.SourceSnapshot().OrderBy(pair => pair.Key, StringComparer.Ordinal));
        using ZipArchive archive = ZipFile.OpenRead(fixture.OutputPath);
        Assert.Equal(verified.Files.Count + 2, archive.Entries.Count);
        Assert.All(archive.Entries, entry => Assert.False(entry.FullName.EndsWith('/')));
        Assert.DoesNotContain(archive.Entries, entry => entry.FullName is "README.md" or "Updater.exe" or "Uninstaller.exe" or "StudyDesk.exe");
        byte[] manifest = ReadEntry(archive, "update-manifest.json");
        byte[] signature = ReadEntry(archive, "update-manifest.sig");
        using JsonDocument document = JsonDocument.Parse(manifest);
        Assert.Equal(ManifestFields,
            document.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.All(document.RootElement.GetProperty("files").EnumerateArray(), file =>
        {
            Assert.Equal(FileFields, file.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
            Assert.False(file.GetProperty("path").GetString()!.StartsWith("runtime/", StringComparison.Ordinal));
        });
        using RSA publicKey = RSA.Create();
        publicKey.ImportFromPem(File.ReadAllText(fixture.PublicKeyPath));
        Assert.True(publicKey.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        manifest[0] ^= 1;
        Assert.False(publicKey.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
    }

    /// <summary>The independent approval pin is checked before the provider can reveal even the key path, and before any output is written.</summary>
    [Fact]
    public void WrongApprovalNeverObtainsKeyOrCreatesOutput()
    {
        using PackageFixture fixture = new();
        bool obtainedKey = false;
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(
            fixture.Request with { ApprovedManifestSha256 = new string('0', 64) }, () => { obtainedKey = true; return fixture.PrivateKeyPath; }));
        Assert.Equal("approval_mismatch", error.Code);
        Assert.False(obtainedKey);
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.OutputDirectory));
        Assert.Null(error.InnerException);
    }

    /// <summary>Existing output bytes are never overwritten, even when the source is approved.</summary>
    [Fact]
    public void ExistingOutputIsPreservedWithoutObtainingKey()
    {
        using PackageFixture fixture = new();
        File.WriteAllText(fixture.OutputPath, "Existing user output.");
        bool obtainedKey = false;
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request,
            () => { obtainedKey = true; return fixture.PrivateKeyPath; }));
        Assert.Equal("output_exists", error.Code);
        Assert.False(obtainedKey);
        Assert.Equal("Existing user output.", File.ReadAllText(fixture.OutputPath));
    }

    /// <summary>Neither output may be placed inside the approved source's physical tree.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OutputOrPublicKeyInsideSourceIsRejected(bool publicKey)
    {
        using PackageFixture fixture = new();
        PackageBuildRequest request = publicKey ? fixture.Request with { PublicKeyOutputPath = Path.Combine(fixture.App, "public.pem") }
            : fixture.Request with { OutputPath = Path.Combine(fixture.App, "release.zip") };
        Dictionary<string, string> before = fixture.SourceSnapshot();
        bool obtainedKey = false;
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(request,
            () => { obtainedKey = true; return fixture.PrivateKeyPath; }));
        Assert.Equal("output_overlaps_source", error.Code);
        Assert.False(obtainedKey);
        Assert.Equal(before.OrderBy(pair => pair.Key, StringComparer.Ordinal), fixture.SourceSnapshot().OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    /// <summary>A concurrent creator wins safely; the producer never overwrites the new output after verification.</summary>
    [Fact]
    public void OutputCreatedDuringBuildCannotBeOverwritten()
    {
        using PackageFixture fixture = new();
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () =>
        {
            File.WriteAllText(fixture.OutputPath, "Concurrent output.");
            return fixture.PrivateKeyPath;
        }));
        Assert.Equal("output_exists", error.Code);
        Assert.Equal("Concurrent output.", File.ReadAllText(fixture.OutputPath));
        Assert.False(File.Exists(fixture.PublicOutputPath));
    }

    /// <summary>An unknown source file prevents both signing-key access and publication.</summary>
    [Fact]
    public void UnknownSourceFileIsRejectedBeforeObtainingKey()
    {
        using PackageFixture fixture = new();
        File.WriteAllText(Path.Combine(fixture.Source, "personal.txt"), "Personal source sentinel.");
        bool obtainedKey = false;
        Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request,
            () => { obtainedKey = true; return fixture.PrivateKeyPath; }));
        Assert.False(obtainedKey);
        Assert.False(File.Exists(fixture.OutputPath));
        Assert.Equal("Personal source sentinel.", File.ReadAllText(Path.Combine(fixture.Source, "personal.txt")));
    }

    /// <summary>Changing approved app bytes after baseline validation is detected during actual streamed ZIP copying.</summary>
    [Fact]
    public void ChangedPayloadAfterBaselineNeverPublishes()
    {
        using PackageFixture fixture = new();
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () =>
        {
            string path = Path.Combine(fixture.App, "libcef.dll");
            byte[] bytes = File.ReadAllBytes(path);
            bytes[0] ^= 1;
            File.WriteAllBytes(path, bytes);
            return fixture.PrivateKeyPath;
        }));
        Assert.Equal("source_changed", error.Code);
        Assert.False(File.Exists(fixture.OutputPath));
        Assert.False(File.Exists(fixture.PublicOutputPath));
        Assert.DoesNotContain(Directory.EnumerateFiles(fixture.OutputDirectory, "*", SearchOption.AllDirectories), path => Path.GetFileName(path) == "bundle.partial");
    }

    /// <summary>Cancellation after source approval stops before publication and leaves source bytes intact.</summary>
    [Fact]
    public void CancellationAfterApprovalNeverPublishes()
    {
        using PackageFixture fixture = new();
        using CancellationTokenSource cancellation = new();
        Dictionary<string, string> before = fixture.SourceSnapshot();
        Assert.Throws<OperationCanceledException>(() => PackageBuilder.Build(fixture.Request, () =>
        {
            cancellation.Cancel();
            return fixture.PrivateKeyPath;
        }, cancellation.Token));
        Assert.False(File.Exists(fixture.OutputPath));
        Assert.False(File.Exists(fixture.PublicOutputPath));
        Assert.Equal(before.OrderBy(pair => pair.Key, StringComparer.Ordinal), fixture.SourceSnapshot().OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    /// <summary>A broadly readable key is rejected on its already-open handle without exposing its private path.</summary>
    [Fact]
    public void KeyGrantToAnotherPrincipalIsRejected()
    {
        using PackageFixture fixture = new();
        FileInfo key = new(fixture.PrivateKeyPath);
        FileSecurity security = key.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.ReadData, AccessControlType.Allow));
        key.SetAccessControl(security);
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () => fixture.PrivateKeyPath));
        Assert.Equal("private_acl_required", error.Code);
        Assert.DoesNotContain(fixture.PrivateKeyPath, error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(fixture.OutputPath));
    }

    /// <summary>A key whose security depends on inherited rules is rejected even if the current parent happens to be private.</summary>
    [Fact]
    public void InheritedKeyAclIsRejected()
    {
        using PackageFixture fixture = new();
        FileInfo key = new(fixture.PrivateKeyPath);
        FileSecurity security = key.GetAccessControl();
        security.SetAccessRuleProtection(false, true);
        key.SetAccessControl(security);
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () => fixture.PrivateKeyPath));
        Assert.Equal("private_acl_required", error.Code);
        Assert.False(File.Exists(fixture.OutputPath));
    }

    /// <summary>A final-component key reparse point is refused rather than following it to private bytes.</summary>
    [Fact]
    public void SymbolicPrivateKeyIsRejected()
    {
        using PackageFixture fixture = new();
        string alias = Path.Combine(fixture.TrustDirectory, "key-alias.pem");
        File.CreateSymbolicLink(alias, fixture.PrivateKeyPath);
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () => alias));
        Assert.Equal("signing_key_invalid", error.Code);
        Assert.False(File.Exists(fixture.OutputPath));
    }

    /// <summary>A redirected key ancestor is rejected before importing a PEM.</summary>
    [Fact]
    public void ReparsePrivateKeyAncestorIsRejected()
    {
        using PackageFixture fixture = new();
        string alias = Path.Combine(fixture.Owner, "trust-alias");
        Directory.CreateSymbolicLink(alias, fixture.TrustDirectory);
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request,
            () => Path.Combine(alias, Path.GetFileName(fixture.PrivateKeyPath))));
        Assert.Equal("signing_key_invalid", error.Code);
        Assert.False(File.Exists(fixture.OutputPath));
    }

    /// <summary>Hard-linked private files cannot be imported through a second alias.</summary>
    [Fact]
    public void HardLinkedPrivateKeyIsRejected()
    {
        using PackageFixture fixture = new();
        string alias = Path.Combine(fixture.TrustDirectory, "hardlink.pem");
        Assert.True(CreateHardLink(alias, fixture.PrivateKeyPath, nint.Zero));
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () => fixture.PrivateKeyPath));
        Assert.Equal("signing_key_invalid", error.Code);
        Assert.False(File.Exists(fixture.OutputPath));
    }

    /// <summary>Public-only or undersized private key material cannot authorize publication.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsupportedSigningMaterialIsRejected(bool undersized)
    {
        using PackageFixture fixture = new();
        if (undersized)
        {
            using RSA key = RSA.Create(2048);
            fixture.WritePrivateKey(key);
        }
        else { File.WriteAllText(fixture.PrivateKeyPath, File.ReadAllText(fixture.PublicKeyPath)); }
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () => fixture.PrivateKeyPath));
        Assert.Equal("signing_key_invalid", error.Code);
        Assert.DoesNotContain(fixture.PrivateKeyPath, error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(fixture.OutputPath));
    }

    /// <summary>The source manifest remains pinned and the shared installation gate excludes maintenance until publication completes.</summary>
    [Fact]
    public void ApprovalManifestAndSharedLeaseRemainHeldDuringSigning()
    {
        using PackageFixture fixture = new();
        Dictionary<string, string> before = fixture.SourceSnapshot();
        PackageBuildResult result = PackageBuilder.Build(fixture.Request with { PublicKeyOutputPath = null }, () =>
        {
            Assert.Throws<IOException>(() => File.WriteAllText(fixture.ManifestPath, "Unapproved replacement."));
            Assert.Throws<InstallationBusyException>(() => InstallationLease.AcquireMaintenance(fixture.Source));
            return fixture.PrivateKeyPath;
        });
        using (InstallationLease afterBuild = InstallationLease.AcquireMaintenance(fixture.Source)) { Assert.True(afterBuild.IsExclusive); }
        Assert.Null(result.PublicKeyOutputPath);
        Assert.False(File.Exists(fixture.PublicOutputPath));
        Assert.Equal(before.OrderBy(pair => pair.Key, StringComparer.Ordinal), fixture.SourceSnapshot().OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    /// <summary>An output directory alias cannot redirect new staging into another physical directory.</summary>
    [Fact]
    public void ReparseOutputAncestorIsRejectedBeforeKeyAccess()
    {
        using PackageFixture fixture = new();
        string alias = Path.Combine(fixture.Owner, "output-alias");
        Directory.CreateSymbolicLink(alias, fixture.OutputDirectory);
        bool obtainedKey = false;
        Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request with { OutputPath = Path.Combine(alias, "release.zip") },
            () => { obtainedKey = true; return fixture.PrivateKeyPath; }));
        Assert.False(obtainedKey);
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.OutputDirectory));
    }

    /// <summary>Oversized private material is rejected before decoding or RSA import.</summary>
    [Fact]
    public void OversizedPrivateKeyIsRejected()
    {
        using PackageFixture fixture = new();
        File.WriteAllBytes(fixture.PrivateKeyPath, new byte[65537]);
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () => fixture.PrivateKeyPath));
        Assert.Equal("signing_key_invalid", error.Code);
        Assert.False(File.Exists(fixture.OutputPath));
    }
    /// <summary>The selected private signing key can never become payload, even when disguised as an approved app DLL.</summary>
    [Fact]
    public void SigningKeyInsideApprovedSourceIsRejectedBeforePublication()
    {
        using PackageFixture fixture = new();
        string disguisedKey = Path.Combine(fixture.App, "StudyDesk.Contracts.dll");
        File.Copy(fixture.PrivateKeyPath, disguisedKey, overwrite: true);
        new FileInfo(disguisedKey).SetAccessControl(new FileInfo(fixture.PrivateKeyPath).GetAccessControl());
        fixture.RefreshManifest();
        PackageBuildException error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () => disguisedKey));
        Assert.Equal("signing_key_in_source", error.Code);
        Assert.DoesNotContain(disguisedKey, error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(fixture.OutputPath));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.OutputDirectory));
    }
    private static byte[] ReadEntry(ZipArchive archive, string name)
    {
        using Stream input = archive.GetEntry(name)!.Open();
        using MemoryStream bytes = new();
        input.CopyTo(bytes);
        return bytes.ToArray();
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string newPath, string existingPath, nint security);
}
