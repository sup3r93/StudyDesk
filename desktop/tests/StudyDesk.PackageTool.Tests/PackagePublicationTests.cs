using System.Security.Cryptography;
using StudyDesk.Maintenance;
using Xunit;

namespace StudyDesk.PackageTool.Tests;

/// <summary>Injects deterministic changes after staging verification and proves the published artifact is never reported as a clean success.</summary>
public sealed class PackagePublicationTests
{
    /// <summary>Changed bytes or an identical-byte replacement with a new file identity remain available for manual review with an uncertain result.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedStagingImmediatelyBeforeMoveReportsUncertainPublication(bool replaceWithIdenticalBytes)
    {
        using PackageFixture fixture = new();
        string expectedHash = string.Empty;
        bool boundaryReached = false;
        PackagePublicationTestHooks.BeforeMove = path =>
        {
            boundaryReached = true;
            byte[] bytes = File.ReadAllBytes(path);
            expectedHash = Convert.ToHexString(SHA256.HashData(bytes));
            if (replaceWithIdenticalBytes)
            {
                // Keeping the original file alive at another name prevents Windows from reusing its file ID.
                File.Move(path, Path.Combine(Path.GetDirectoryName(path)!, "verified-original.partial"), overwrite: false);
                File.WriteAllBytes(path, bytes);
            }
            else
            {
                bytes[0] ^= 1;
                File.WriteAllBytes(path, bytes);
            }
        };
        PackageBuildException error;
        try { error = Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () => fixture.PrivateKeyPath)); }
        finally { PackagePublicationTestHooks.BeforeMove = null; }
        Assert.True(boundaryReached);
        Assert.Equal("publication_uncertain", error.Code);
        Assert.Null(error.InnerException);
        Assert.True(File.Exists(fixture.OutputPath));
        string actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fixture.OutputPath)));
        if (replaceWithIdenticalBytes)
        {
            Assert.Equal(expectedHash, actualHash);
            Assert.Equal(fixture.Version, UpdatePackageVerifier.Verify(fixture.OutputPath, fixture.PublicKeyPath, fixture.Fingerprint).TargetVersion);
        }
        else { Assert.NotEqual(expectedHash, actualHash); }
        Assert.DoesNotContain(fixture.PrivateKeyPath, error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>A destination created at the final publication boundary is preserved and never overwritten by the move.</summary>
    [Fact]
    public void ConcurrentDestinationAtMoveBoundaryIsNeverOverwritten()
    {
        using PackageFixture fixture = new();
        PackagePublicationTestHooks.BeforeMove = _ => File.WriteAllText(fixture.OutputPath, "Concurrent user output sentinel.");
        try { Assert.Throws<PackageBuildException>(() => PackageBuilder.Build(fixture.Request, () => fixture.PrivateKeyPath)); }
        finally { PackagePublicationTestHooks.BeforeMove = null; }
        Assert.Equal("Concurrent user output sentinel.", File.ReadAllText(fixture.OutputPath));
    }
}
