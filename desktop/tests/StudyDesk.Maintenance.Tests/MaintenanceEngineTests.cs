using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using StudyDesk.Launcher;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace StudyDesk.Maintenance.Tests;

/// <summary>Exercises actual Windows temp-file mutations, signed ZIP verification and durable crash recovery.</summary>
public sealed partial class MaintenanceEngineTests
{
    /// <summary>Verifies signed update commits complete version and retains old binaries and root files.</summary>
    [Fact]
    public async Task SignedUpdateCommitsCompleteVersionAndRetainsOldBinariesAndRootFiles()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        Dictionary<string, byte[]> immutable = PackageLayout.RootFiles("final")
            .ToDictionary(path => path, path => File.ReadAllBytes(Path.Combine(files.Root, path)), StringComparer.Ordinal);
        UpdatePlan plan = UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        Assert.Equal(files.InstallationId, plan.InstallationId);
        Assert.All(plan.Files, file => Assert.StartsWith("runtime/app/0.2.0/", file.RelativePath, StringComparison.Ordinal));
        UpdateResult result = await plan.ApplyAsync();
        Assert.True(result.Committed);
        Assert.False(result.RecoveryRequired);
        Assert.Equal(plan.Files.Count, result.FilesWritten);
        Assert.Equal(plan.TotalBytes, result.BytesWritten);
        Assert.Equal("0.2.0", LaunchPlan.Create(files.Root).Version);
        Assert.True(Directory.Exists(files.App));
        foreach ((string path, byte[] bytes) in immutable) { Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(files.Root, path))); }
        Assert.False(Directory.Exists(Path.Combine(files.Root, "runtime", "staging")));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies crash recovery uses manifest hash rather than assuming commit from phase.</summary>
    [Theory]
    [InlineData("update_prepared", false)]
    [InlineData("update_staged", false)]
    [InlineData("update_published", false)]
    [InlineData("update_committed", true)]
    public async Task CrashRecoveryUsesManifestHashRatherThanAssumingCommitFromPhase(string boundary, bool committed)
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        UpdatePlan plan = UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        UpdateResult result;
        MaintenanceTestHooks.Boundary = value => { if (value == boundary) { throw new IOException("Synthetic process boundary."); } };
        try { result = await plan.ApplyAsync(); }
        finally { MaintenanceTestHooks.Boundary = null; }
        Assert.Equal(committed, result.Committed);
        Assert.True(result.RecoveryRequired);
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
        RecoveryResult recovery = await MaintenanceRecovery.RecoverAsync(files.Root);
        Assert.False(recovery.HasPendingWork);
        Assert.Equal(committed ? RecoveryOutcome.UpdateCompletedAfterCommit : RecoveryOutcome.UpdateRolledBackBeforeCommit, recovery.Outcome);
        Assert.Equal(committed ? "0.2.0" : "0.1.0", LaunchPlan.Create(files.Root).Version);
        Assert.Equal(committed, Directory.Exists(Path.Combine(files.Root, "runtime", "app", "0.2.0")));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies uninstall deletes only inventory and preserves unknown personal files self and data.</summary>
    [Fact]
    public async Task UninstallDeletesOnlyInventoryAndPreservesUnknownPersonalFilesSelfAndData()
    {
        using var files = new InstallationFiles();
        string personal = Path.Combine(files.Root, "personal-notes.txt");
        File.WriteAllText(personal, "Private notes sentinel.");
        Directory.CreateDirectory(Path.Combine(files.Root, "MyData"));
        File.WriteAllText(Path.Combine(files.Root, "MyData", "notes.db"), "Private database sentinel.");
        UninstallPlan plan = UninstallPlan.Create(files.Root);
        Assert.Contains("personal-notes.txt", plan.PreservedUnknownFiles);
        Assert.Contains("MyData/", plan.PreservedUnknownFiles);
        Assert.DoesNotContain(plan.FilesToDelete, file => file.RelativePath == "Uninstaller.exe");
        Assert.Contains(InstallationLease.RelativeLockPath, plan.ProtectedSelfFiles);
        UninstallResult result = await plan.ApplyAsync();
        Assert.False(result.RecoveryRequired);
        Assert.Equal(plan.FilesToDelete.Count, result.DeletedFiles);
        Assert.Equal("Private notes sentinel.", File.ReadAllText(personal));
        Assert.Equal("Private database sentinel.", File.ReadAllText(Path.Combine(files.Root, "MyData", "notes.db")));
        Assert.True(File.Exists(Path.Combine(files.Root, "Uninstaller.exe")));
        Assert.True(File.Exists(files.LockPath));
        Assert.False(File.Exists(files.ManifestPath));
        Assert.False(Directory.Exists(files.App));
        Assert.Contains("Uninstaller.exe", result.RemainingFiles);
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies interrupted uninstall requires explicit continuation and handles delete before progress write.</summary>
    [Fact]
    public async Task InterruptedUninstallRequiresExplicitContinuationAndHandlesDeleteBeforeProgressWrite()
    {
        using var files = new InstallationFiles();
        UninstallPlan plan = UninstallPlan.Create(files.Root);
        UninstallResult first;
        MaintenanceTestHooks.Boundary = boundary => { if (boundary == "uninstall_deleted") { throw new IOException("Synthetic crash before progress flush."); } };
        try { first = await plan.ApplyAsync(); }
        finally { MaintenanceTestHooks.Boundary = null; }
        Assert.True(first.RecoveryRequired);
        Assert.Equal(1, first.DeletedFiles);
        RecoveryResult recovery = await MaintenanceRecovery.RecoverAsync(files.Root);
        Assert.Equal(RecoveryOutcome.UninstallPending, recovery.Outcome);
        Assert.True(recovery.HasPendingWork);
        UninstallPlan continuation = UninstallPlan.Create(files.Root);
        UninstallResult completed = await continuation.ApplyAsync();
        Assert.False(completed.RecoveryRequired);
        Assert.Equal(plan.FilesToDelete.Count - 1, completed.DeletedFiles);
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies cancellation after one removal is honest and recoverable.</summary>
    [Fact]
    public async Task CancellationAfterOneRemovalIsHonestAndRecoverable()
    {
        using var files = new InstallationFiles();
        UninstallPlan plan = UninstallPlan.Create(files.Root);
        using CancellationTokenSource cancellation = new();
        UninstallResult result;
        MaintenanceTestHooks.Boundary = boundary => { if (boundary == "uninstall_deleted") { cancellation.Cancel(); } };
        try { result = await plan.ApplyAsync(cancellation.Token); }
        finally { MaintenanceTestHooks.Boundary = null; }
        Assert.Equal(1, result.DeletedFiles);
        Assert.True(result.RecoveryRequired);
        Assert.True(result.CancellationRequested);
        Assert.False((await UninstallPlan.Create(files.Root).ApplyAsync()).RecoveryRequired);
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies changed file after preview prevents any removal.</summary>
    [Fact]
    public async Task ChangedFileAfterPreviewPreventsAnyRemoval()
    {
        using var files = new InstallationFiles();
        UninstallPlan plan = UninstallPlan.Create(files.Root);
        File.WriteAllText(Path.Combine(files.App, "libcef.dll"), "Changed program sentinel.");
        await Assert.ThrowsAsync<InvalidDataException>(() => plan.ApplyAsync());
        Assert.True(File.Exists(Path.Combine(files.Root, "StudyDesk.exe")));
        Assert.False(File.Exists(Path.Combine(files.Root, MaintenanceJournal.JournalPath)));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies running application lease prevents both maintenance operations.</summary>
    [Fact]
    public async Task RunningApplicationLeasePreventsBothMaintenanceOperations()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        UpdatePlan update = UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        UninstallPlan removal = UninstallPlan.Create(files.Root);
        using var running = InstallationLease.AcquireApplication(files.Root);
        await Assert.ThrowsAsync<InstallationBusyException>(() => update.ApplyAsync());
        await Assert.ThrowsAsync<InstallationBusyException>(() => removal.ApplyAsync());
    }

    /// <summary>Verifies wrong independent pin is rejected.</summary>
    [Fact]
    public void WrongIndependentPinIsRejected()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        MaintenanceException error = Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, new string('0', 64)));
        Assert.Equal("key_fingerprint_mismatch", error.Code);
    }

    /// <summary>Verifies tampered signature is rejected.</summary>
    [Fact]
    public void TamperedSignatureIsRejected()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files, tamperSignature: true);
        MaintenanceException error = Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
        Assert.Equal("signature_invalid", error.Code);
    }

    /// <summary>Verifies equal older and prerelease downgrade versions are rejected.</summary>
    [Theory]
    [InlineData("0.1.0")]
    [InlineData("0.0.9")]
    [InlineData("0.1.0-preview.1")]
    public void EqualOlderAndPrereleaseDowngradeVersionsAreRejected(string version)
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files, version);
        Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
    }

    /// <summary>Verifies traversal ads aliases and extra zip files are rejected.</summary>
    [Theory]
    [InlineData("../sentinel.txt")]
    [InlineData("app/editor/assets/../escape.js")]
    [InlineData("app/editor/assets/item.js:stream")]
    [InlineData("app/StudyDesk.EXE")]
    [InlineData("extra.txt")]
    public void TraversalAdsAliasesAndExtraZipFilesAreRejected(string path)
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files, addEntries: archive => SignedBundleFiles.Write(archive, path, "Unexpected payload."u8.ToArray()));
        Exception? error = Record.Exception(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
        Assert.True(error is InvalidDataException or MaintenanceException);
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies compressed payload over authenticated length is rejected.</summary>
    [Fact]
    public void CompressedPayloadOverAuthenticatedLengthIsRejected()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files, modifyFiles: contents => contents["editor/assets/bomb.js"] = new byte[2 * 1024 * 1024],
            modifyManifest: manifest => manifest["files"] = new[] { new { path = "editor/assets/bomb.js", length = 1, sha256 = Convert.ToHexString(SHA256.HashData(new byte[1])) } });
        Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
    }

    /// <summary>Verifies incomplete and incompatible bundles are rejected.</summary>
    [Fact]
    public void IncompleteAndIncompatibleBundlesAreRejected()
    {
        using var files = new InstallationFiles();
        using var incomplete = new SignedBundleFiles(files, modifyFiles: contents => contents.Remove("libcef.dll"));
        Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, incomplete.BundlePath, incomplete.KeyPath, incomplete.Fingerprint));
        using var incompatible = new SignedBundleFiles(files, modifyManifest: manifest => manifest["dataCompatibilityVersion"] = 2);
        Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, incompatible.BundlePath, incompatible.KeyPath, incompatible.Fingerprint));
    }

    /// <summary>Verifies unknown and tampered journal states fail closed.</summary>
    [Fact]
    public async Task UnknownAndTamperedJournalStatesFailClosed()
    {
        using var files = new InstallationFiles();
        File.WriteAllText(Path.Combine(files.Root, MaintenanceJournal.JournalPath), "{\"unexpected\":true}");
        RecoveryResult recovery = await MaintenanceRecovery.RecoverAsync(files.Root);
        Assert.Equal(RecoveryOutcome.ManualInterventionRequired, recovery.Outcome);
        Assert.True(recovery.HasPendingWork);
        Assert.True(File.Exists(Path.Combine(files.Root, "StudyDesk.exe")));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies rollback preserves unexpected files and leaves pending journal for review.</summary>
    [Fact]
    public async Task RollbackPreservesUnexpectedFilesAndLeavesPendingJournalForReview()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        UpdatePlan plan = UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        MaintenanceTestHooks.Boundary = boundary => { if (boundary == "update_published") { throw new IOException("Synthetic crash."); } };
        try { Assert.True((await plan.ApplyAsync()).RecoveryRequired); }
        finally { MaintenanceTestHooks.Boundary = null; }
        string personal = Path.Combine(files.Root, "runtime", "app", "0.2.0", "personal.txt");
        File.WriteAllText(personal, "Personal sentinel.");
        RecoveryResult recovery = await MaintenanceRecovery.RecoverAsync(files.Root);
        Assert.True(recovery.HasPendingWork);
        Assert.Equal("Personal sentinel.", File.ReadAllText(personal));
        Assert.True(files.DataSentinelUnchanged());
    }
}
