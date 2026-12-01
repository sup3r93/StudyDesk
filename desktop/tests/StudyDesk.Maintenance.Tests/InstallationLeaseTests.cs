using System.Security.Cryptography;
using StudyDesk.Launcher;
using Xunit;

namespace StudyDesk.Maintenance.Tests;

/// <summary>Exercises shared application admission and exclusive cross-process-compatible maintenance gates on real temp files.</summary>
public sealed class InstallationLeaseTests
{
    /// <summary>Verifies multiple application readers exclude maintenance until every reader has exited.</summary>
    [Fact]
    public void SharedReadersExcludeMaintenanceUntilAllAreReleased()
    {
        using var files = new InstallationFiles();
        using var first = InstallationLease.AcquireApplication(files.Root);
        using var second = InstallationLease.AcquireApplication(files.Root);
        Assert.Throws<InstallationBusyException>(() => InstallationLease.AcquireMaintenance(files.Root));
        first.Dispose();
        Assert.Throws<InstallationBusyException>(() => InstallationLease.AcquireMaintenance(files.Root));
        second.Dispose();
        using var exclusive = InstallationLease.AcquireMaintenance(files.Root);
        Assert.True(exclusive.IsExclusive);
    }

    /// <summary>Verifies exclusive ownership blocks both application startup and another maintenance operation.</summary>
    [Fact]
    public void ExclusiveLeaseBlocksAppAndOtherMaintenance()
    {
        using var files = new InstallationFiles();
        using var exclusive = InstallationLease.AcquireMaintenance(files.Root);
        Assert.Throws<InstallationBusyException>(() => InstallationLease.AcquireApplication(files.Root));
        Assert.Throws<InstallationBusyException>(() => InstallationLease.AcquireMaintenance(files.Root));
    }

    /// <summary>Verifies the full validator hashes the inventoried empty gate through its already-owned exclusive handle.</summary>
    [Fact]
    public void ExclusiveLeaseSupportsFullPackageValidation()
    {
        using var files = new InstallationFiles();
        using var exclusive = InstallationLease.AcquireMaintenance(files.Root);
        LaunchPlan plan = LaunchPlan.Create(files.Root, exclusive);
        Assert.Equal(files.InstallationId, plan.InstallationId);
        Assert.Equal(files.Entries.Count, plan.FilesChecked);
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies the shared gate remains readable by the normal compatibility API.</summary>
    [Fact]
    public void SharedLeaseKeepsCompatibilityCreateWorking()
    {
        using var files = new InstallationFiles();
        using var shared = InstallationLease.AcquireApplication(files.Root);
        Assert.Equal(files.InstallationId, LaunchPlan.Create(files.Root).InstallationId);
    }

    /// <summary>Verifies no other zero-length package file receives the gate's special allowance.</summary>
    [Fact]
    public void EmptyGateExceptionDoesNotApplyToAnyOtherFile()
    {
        using var files = new InstallationFiles();
        File.WriteAllBytes(Path.Combine(files.App, "libcef.dll"), []);
        files.Refresh();
        using var exclusive = InstallationLease.AcquireMaintenance(files.Root);
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root, exclusive));
    }

    /// <summary>Verifies the lock digest itself is still checked under exclusive ownership.</summary>
    [Fact]
    public void ExclusiveLeaseCannotBypassGateDigest()
    {
        using var files = new InstallationFiles();
        files.Entries.Single(entry => entry["path"] == InstallationLease.RelativeLockPath)["sha256"] = new string('0', 64);
        files.WriteManifest();
        using var exclusive = InstallationLease.AcquireMaintenance(files.Root);
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root, exclusive));
    }

    /// <summary>Verifies missing and nonempty gate files fail instead of silently creating a new lock.</summary>
    [Fact]
    public void GateMustAlreadyExistAndRemainEmpty()
    {
        using var files = new InstallationFiles();
        File.WriteAllText(files.LockPath, "Not an empty gate.");
        Assert.Throws<InvalidDataException>(() => InstallationLease.AcquireApplication(files.Root));
        File.Delete(files.LockPath);
        Assert.Throws<FileNotFoundException>(() => InstallationLease.AcquireApplication(files.Root));
        Assert.False(File.Exists(files.LockPath));
    }

    /// <summary>Verifies a lease cannot be reused for another installation or after disposal.</summary>
    [Fact]
    public void LeaseIdentityAndLifetimeAreEnforced()
    {
        using var first = new InstallationFiles();
        using var second = new InstallationFiles();
        using var lease = InstallationLease.AcquireMaintenance(first.Root);
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(second.Root, lease));
        lease.Dispose();
        Assert.Throws<ObjectDisposedException>(() => LaunchPlan.Create(first.Root, lease));
    }

    /// <summary>Verifies a file lease has no mutex thread affinity during asynchronous maintenance.</summary>
    [Fact]
    public async Task LeaseCanBeAcquiredAndDisposedOnDifferentThreads()
    {
        using var files = new InstallationFiles();
        var lease = await Task.Run(() => InstallationLease.AcquireMaintenance(files.Root));
        await Task.Run(lease.Dispose);
        using var shared = InstallationLease.AcquireApplication(files.Root);
        Assert.False(shared.IsExclusive);
    }

    /// <summary>Verifies a gate link cannot redirect locking to another file.</summary>
    [Fact]
    public void LinkedGateIsRejected()
    {
        using var files = new InstallationFiles();
        string outside = Path.Combine(files.Owner, "outside.lock");
        File.WriteAllBytes(outside, []);
        File.Delete(files.LockPath);
        File.CreateSymbolicLink(files.LockPath, outside);
        Assert.Throws<InvalidDataException>(() => InstallationLease.AcquireMaintenance(files.Root));
        Assert.Empty(File.ReadAllBytes(outside));
    }

    /// <summary>Verifies admitted readers and validation do not change gate bytes, timestamps or its manifest digest.</summary>
    [Fact]
    public void GateAdmissionDoesNotMutateInstallationState()
    {
        using var files = new InstallationFiles();
        string manifestHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(files.ManifestPath)));
        DateTime writeTime = File.GetLastWriteTimeUtc(files.LockPath);
        using (var lease = InstallationLease.AcquireApplication(files.Root)) { LaunchPlan.Create(files.Root, lease); }
        Assert.Equal(manifestHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(files.ManifestPath))));
        Assert.Equal(writeTime, File.GetLastWriteTimeUtc(files.LockPath));
        Assert.Empty(File.ReadAllBytes(files.LockPath));
    }
    /// <summary>Verifies the compatibility validator cannot accept an installation with no gate even when its inventory agrees.</summary>
    [Fact]
    public void CompatibilityValidationRequiresAnInventoriedGate()
    {
        using var files = new InstallationFiles();
        File.Delete(files.LockPath);
        files.Refresh();
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }

    /// <summary>Verifies direct validation enforces the gate's exact empty bytes without acquiring a lease first.</summary>
    [Fact]
    public void CompatibilityValidationRejectsANonemptyInventoriedGate()
    {
        using var files = new InstallationFiles();
        File.WriteAllText(files.LockPath, "Nonempty gate sentinel.");
        files.Refresh();
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }

    /// <summary>Verifies direct validation still hashes the empty gate against the declared inventory digest.</summary>
    [Fact]
    public void CompatibilityValidationRejectsAnIncorrectEmptyGateDigest()
    {
        using var files = new InstallationFiles();
        files.Entries.Single(entry => entry["path"] == InstallationLease.RelativeLockPath)["sha256"] = new string('0', 64);
        files.WriteManifest();
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }
}
