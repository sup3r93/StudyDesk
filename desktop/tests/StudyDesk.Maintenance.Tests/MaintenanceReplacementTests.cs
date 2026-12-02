using System.Text;
using System.Text.Json;
using StudyDesk.Launcher;
using Xunit;

namespace StudyDesk.Maintenance.Tests;

/// <summary>Injects source replacement exactly after validation handles close and before the operating-system replace.</summary>
public sealed partial class MaintenanceEngineTests
{
    /// <summary>Verifies changed bytes or a substituted identity cannot produce a clean manifest commit in the audited interval.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManifestSourceSubstitutionAfterPrecheckKeepsRecoveryRequired(bool identicalBytes)
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        UpdatePlan plan = UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        bool substituted = false;
        MaintenanceTestHooks.Boundary = boundary =>
        {
            if (boundary != "replace_before_system_call:" + PackageLayout.ManifestPath) { return; }
            substituted = true;
            SubstituteStateSource(files, MaintenanceJournal.NextPath, bytes => identicalBytes ? bytes : Encoding.UTF8.GetBytes(
                Encoding.UTF8.GetString(bytes).Replace("\"activeVersion\":\"0.2.0\"", "\"activeVersion\":\"9.9.9\"", StringComparison.Ordinal)));
        };
        UpdateResult result;
        try { result = await plan.ApplyAsync(); }
        finally { MaintenanceTestHooks.Boundary = null; }
        Assert.True(substituted);
        Assert.True(result.RecoveryRequired);
        Assert.Equal(identicalBytes, result.Committed);
        Assert.Equal(identicalBytes ? "0.2.0" : "9.9.9", InstallManifest.Read(files.ManifestPath).ActiveVersion);
        Assert.True(File.Exists(Path.Combine(files.Root, MaintenanceJournal.JournalPath)));
        Assert.True(File.Exists(Path.Combine(files.Root, MaintenanceJournal.BeforePath)));
        Assert.Equal("staged", MaintenanceJournal.Read(files.Root).Phase);
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
        if (!identicalBytes)
        {
            RecoveryResult recovery = await MaintenanceRecovery.RecoverAsync(files.Root);
            Assert.Equal(RecoveryOutcome.ManualInterventionRequired, recovery.Outcome);
            Assert.True(recovery.HasPendingWork);
            Assert.True(File.Exists(Path.Combine(files.Root, MaintenanceJournal.JournalPath)));
        }
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies journal replacement before and after manifest commit leaves both actual and expected evidence on substitution.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task JournalSourceSubstitutionAfterPrecheckPreservesExpectedSibling(int replaceOrdinal, bool committed)
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        UpdatePlan plan = UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        int replacements = 0;
        bool substituted = false;
        MaintenanceTestHooks.Boundary = boundary =>
        {
            if (boundary != "replace_before_system_call:" + MaintenanceJournal.JournalPath || ++replacements != replaceOrdinal) { return; }
            substituted = true;
            SubstituteStateSource(files, MaintenanceJournal.JournalNextPath, bytes =>
            {
                using JsonDocument document = JsonDocument.Parse(bytes);
                string operationId = document.RootElement.GetProperty("operationId").GetString()!;
                return Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace(operationId, Guid.NewGuid().ToString("D"), StringComparison.Ordinal));
            });
        };
        UpdateResult result;
        try { result = await plan.ApplyAsync(); }
        finally { MaintenanceTestHooks.Boundary = null; }
        Assert.True(substituted);
        Assert.True(result.RecoveryRequired);
        Assert.Equal(committed, result.Committed);
        Assert.Equal(committed ? "0.2.0" : "0.1.0", InstallManifest.Read(files.ManifestPath).ActiveVersion);
        Assert.True(File.Exists(Path.Combine(files.Root, MaintenanceJournal.JournalPath)));
        Assert.True(File.Exists(Path.Combine(files.Root, MaintenanceJournal.JournalNextPath)));
        Assert.True(File.Exists(Path.Combine(files.Root, MaintenanceJournal.BeforePath)));
        Assert.NotEqual(MaintenanceJournal.Read(files.Root).OperationId,
            MaintenanceJournal.Read(files.Root, MaintenanceJournal.JournalNextPath).OperationId);
        RecoveryResult recovery = await MaintenanceRecovery.RecoverAsync(files.Root);
        Assert.Equal(RecoveryOutcome.ManualInterventionRequired, recovery.Outcome);
        Assert.True(recovery.HasPendingWork);
        Assert.True(File.Exists(Path.Combine(files.Root, MaintenanceJournal.JournalPath)));
        Assert.True(File.Exists(Path.Combine(files.Root, MaintenanceJournal.JournalNextPath)));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies the producer receives its creation identity before delete-pending changes the visible link count.</summary>
    [Fact]
    public void NewFileWriterReceivesTheOwnedIdentityBeforeDeletePending()
    {
        using var files = new InstallationFiles();
        const string relative = "runtime/state/owned-write.bin";
        FileIdentity captured = default;
        MaintenanceFileSystem.WriteNew(files.Root, relative, (stream, identity) =>
        {
            captured = identity;
            stream.Write("Owned creation sentinel."u8);
        });
        VerifiedFile actual = MaintenanceFileSystem.ReadFile(files.Root, relative, CancellationToken.None);
        Assert.NotEqual(default, captured);
        Assert.Equal(captured, actual.Identity);
        Assert.Equal("Owned creation sentinel.", File.ReadAllText(Path.Combine(files.Root, relative)));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Keeps the original owned file alive elsewhere so a same-byte substitution has a deterministically different identity.</summary>
    private static void SubstituteStateSource(InstallationFiles files, string relative, Func<byte[], byte[]> transform)
    {
        string source = Path.Combine(files.Root, relative.Replace('/', Path.DirectorySeparatorChar));
        VerifiedFile original = MaintenanceFileSystem.ReadFile(files.Root, relative, CancellationToken.None);
        byte[] bytes = File.ReadAllBytes(source);
        File.Move(source, Path.Combine(files.Owner, Guid.NewGuid().ToString("N") + ".state-backup"));
        File.WriteAllBytes(source, transform(bytes));
        VerifiedFile substituted = MaintenanceFileSystem.ReadFile(files.Root, relative, CancellationToken.None);
        Assert.NotEqual(original.Identity, substituted.Identity);
    }
}
