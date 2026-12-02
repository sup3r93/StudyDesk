using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudyDesk.Launcher;
using Xunit;

namespace StudyDesk.Maintenance.Tests;

/// <summary>Exercises hostile metadata and actual Windows file identities without starting or terminating applications.</summary>
public sealed partial class MaintenanceEngineTests
{
    /// <summary>Verifies Restart Manager detects the already running test host without stopping any process.</summary>
    [Fact]
    public void RestartManagerRejectsAnActuallyRunningExecutable()
    {
        Assert.Throws<InstallationBusyException>(() => InstallationInUse.EnsureUnused([Environment.ProcessPath!]));
        Assert.False(Process.GetCurrentProcess().HasExited);
    }

    /// <summary>Verifies final-component symbolic links cannot redirect inventory reads toward private data.</summary>
    [Fact]
    public void LinkedProgramFileCannotRedirectRemovalToExternalData()
    {
        using var files = new InstallationFiles();
        string target = Path.Combine(files.Owner, "PrivateData", "workspace.sqlite3");
        string program = Path.Combine(files.App, "libcef.dll");
        File.Delete(program);
        File.CreateSymbolicLink(program, target);
        Assert.Throws<InvalidDataException>(() => UninstallPlan.Create(files.Root));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies single-link checks reject a shared file even when the inventoried digest remains identical.</summary>
    [Fact]
    public void HardLinkedProgramFileIsRejectedBeforeRemoval()
    {
        using var files = new InstallationFiles();
        string target = Path.Combine(files.Owner, "shared-program.bin");
        string program = Path.Combine(files.App, "libcef.dll");
        byte[] original = File.ReadAllBytes(program);
        File.WriteAllBytes(target, original);
        File.Delete(program);
        Assert.True(CreateHardLink(program, target, nint.Zero));
        Assert.Throws<InvalidDataException>(() => UninstallPlan.Create(files.Root));
        Assert.Equal(original, File.ReadAllBytes(target));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies identical bytes at a substituted file identity invalidate a reviewed preview.</summary>
    [Fact]
    public async Task SameBytesAtDifferentFileIdentityInvalidateThePlan()
    {
        using var files = new InstallationFiles();
        UninstallPlan plan = UninstallPlan.Create(files.Root);
        string path = Path.Combine(files.App, "libcef.dll");
        byte[] original = File.ReadAllBytes(path);
        string replacement = Path.Combine(files.Owner, "replacement.bin");
        File.WriteAllBytes(replacement, original);
        File.Delete(path);
        File.Move(replacement, path);
        MaintenanceException error = await Assert.ThrowsAsync<MaintenanceException>(() => plan.ApplyAsync());
        Assert.Equal("plan_stale", error.Code);
        Assert.True(File.Exists(files.ManifestPath));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies exact manifest bytes remain authenticated even when a change is only JSON whitespace.</summary>
    [Fact]
    public void ManifestWhitespaceTamperingBreaksTheExactByteSignature()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        using (ZipArchive archive = ZipFile.Open(bundle.BundlePath, ZipArchiveMode.Update))
        {
            ZipArchiveEntry entry = archive.GetEntry("update-manifest.json")!;
            byte[] bytes;
            using (Stream stream = entry.Open()) { using MemoryStream copy = new(); stream.CopyTo(copy); bytes = copy.ToArray(); }
            entry.Delete();
            SignedBundleFiles.Write(archive, "update-manifest.json", bytes.Concat(" "u8.ToArray()).ToArray());
        }
        MaintenanceException error = Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
        Assert.Equal("signature_invalid", error.Code);
    }

    /// <summary>Verifies unchanged entry length does not allow modified payload bytes to pass signed digest verification.</summary>
    [Fact]
    public void SameLengthPayloadTamperingIsRejected()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        using (ZipArchive archive = ZipFile.Open(bundle.BundlePath, ZipArchiveMode.Update))
        {
            ZipArchiveEntry entry = archive.GetEntry("app/libcef.dll")!;
            byte[] bytes;
            using (Stream stream = entry.Open()) { using MemoryStream copy = new(); stream.CopyTo(copy); bytes = copy.ToArray(); }
            entry.Delete();
            bytes[0] ^= 1;
            SignedBundleFiles.Write(archive, "app/libcef.dll", bytes);
        }
        Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
    }

    /// <summary>Verifies authenticated duplicate schema fields remain invalid despite a valid signature.</summary>
    [Fact]
    public void SignedDuplicateManifestFieldsAreRejected()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files, transformManifest: bytes => Encoding.UTF8.GetBytes(
            Encoding.UTF8.GetString(bytes).Replace("\"formatVersion\":1,", "\"formatVersion\":1,\"formatVersion\":1,", StringComparison.Ordinal)));
        Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
    }

    /// <summary>Verifies ZIP symlink metadata is forbidden even when regular payload bytes and signature are otherwise valid.</summary>
    [Fact]
    public void ZipSymbolicLinkAttributesAreRejected()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        using (ZipArchive archive = ZipFile.Open(bundle.BundlePath, ZipArchiveMode.Update))
        {
            archive.GetEntry("app/libcef.dll")!.ExternalAttributes = unchecked((int)0xa1ff0000);
        }
        Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
    }

    /// <summary>Verifies a metadata entry-count bomb is refused before payload extraction.</summary>
    [Fact]
    public void ExcessiveZipEntryCountIsRejected()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files, addEntries: archive =>
        {
            for (int index = 0; index < 10003; index++) { SignedBundleFiles.Write(archive, "app/editor/assets/extra-" + index + ".js", [1]); }
        });
        Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
    }

    /// <summary>Verifies actual decompressed bytes remain bounded when malicious central metadata claims a shorter entry.</summary>
    [Fact]
    public void ActualExpandedBytesAreCheckedWhenZipMetadataLies()
    {
        using var files = new InstallationFiles();
        const string payload = "editor/assets/bomb.js";
        using var bundle = new SignedBundleFiles(files,
            modifyFiles: contents => contents[payload] = new byte[2 * 1024 * 1024],
            modifyManifest: manifest => manifest["files"] = JsonSerializer.SerializeToElement(manifest["files"]).EnumerateArray()
                .Select(entry => new
                {
                    path = entry.GetProperty("path").GetString()!,
                    length = entry.GetProperty("path").GetString() == payload ? 1 : entry.GetProperty("length").GetInt64(),
                    sha256 = entry.GetProperty("path").GetString() == payload ? Convert.ToHexString(SHA256.HashData(new byte[1])) : entry.GetProperty("sha256").GetString()!,
                }).ToArray());
        byte[] zip = File.ReadAllBytes(bundle.BundlePath);
        bool patched = false;
        for (int offset = 0; offset + 46 < zip.Length; offset++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(offset)) != 0x02014b50) { continue; }
            int length = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(offset + 28));
            if (offset + 46 + length > zip.Length || Encoding.UTF8.GetString(zip, offset + 46, length) != "app/" + payload) { continue; }
            BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(offset + 24), 1);
            int localOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(offset + 42));
            BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(localOffset + 22), 1);
            patched = true;
            break;
        }
        Assert.True(patched);
        File.WriteAllBytes(bundle.BundlePath, zip);
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint));
        Assert.Contains("byte limit", error.Message, StringComparison.Ordinal);
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies an update cancelled after durable staging remains recoverable without selecting the new version.</summary>
    [Fact]
    public async Task CancelledStagedUpdateKeepsThePreviousVersionAndRequiresRecovery()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        using CancellationTokenSource cancellation = new();
        UpdatePlan plan = UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        MaintenanceTestHooks.Boundary = boundary => { if (boundary == "update_staged") { cancellation.Cancel(); } };
        UpdateResult result;
        try { result = await plan.ApplyAsync(cancellation.Token); }
        finally { MaintenanceTestHooks.Boundary = null; }
        Assert.False(result.Committed);
        Assert.True(result.RecoveryRequired);
        Assert.Equal("0.1.0", result.ActiveVersion);
        Assert.Equal(RecoveryOutcome.UpdateRolledBackBeforeCommit, (await MaintenanceRecovery.RecoverAsync(files.Root)).Outcome);
        Assert.Equal("0.1.0", LaunchPlan.Create(files.Root).Version);
    }

    /// <summary>Verifies null and duplicate fields in hostile journals produce a pending fail-closed result.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("duplicate")]
    [InlineData("path")]
    public async Task HostileJournalFieldsNeverDeleteFilesOrEscapeRecovery(string mutation)
    {
        using var files = new InstallationFiles();
        UninstallPlan plan = UninstallPlan.Create(files.Root);
        MaintenanceTestHooks.Boundary = boundary => { if (boundary == "uninstall_prepared") { throw new IOException("Synthetic crash."); } };
        try { Assert.True((await plan.ApplyAsync()).RecoveryRequired); }
        finally { MaintenanceTestHooks.Boundary = null; }
        string path = Path.Combine(files.Root, MaintenanceJournal.JournalPath);
        string text = File.ReadAllText(path);
        text = mutation switch
        {
            "null" => text.Replace("\"fromVersion\":\"0.1.0\"", "\"fromVersion\":null", StringComparison.Ordinal),
            "duplicate" => text.Replace("\"formatVersion\":1,", "\"formatVersion\":1,\"formatVersion\":1,", StringComparison.Ordinal),
            _ => text.Replace("\"path\":\"README.md\"", "\"path\":\"../PrivateData/workspace.sqlite3\"", StringComparison.Ordinal),
        };
        File.WriteAllText(path, text);
        RecoveryResult recovery = await MaintenanceRecovery.RecoverAsync(files.Root);
        Assert.Equal(RecoveryOutcome.ManualInterventionRequired, recovery.Outcome);
        Assert.True(recovery.HasPendingWork);
        Assert.True(File.Exists(Path.Combine(files.Root, "README.md")));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies the public producer wrapper returns immutable app-relative metadata from the exact runtime verifier.</summary>
    [Fact]
    public void PublicPackageVerifierReturnsTheAuthenticatedAppRelativeInventory()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        VerifiedUpdatePackage verified = UpdatePackageVerifier.Verify(bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        Assert.NotEqual(Guid.Empty, verified.BundleId);
        Assert.Equal("0.2.0", verified.TargetVersion);
        Assert.Equal(bundle.Fingerprint, verified.KeyFingerprint);
        Assert.Equal(verified.Files.Sum(file => file.Length), verified.TotalBytes);
        Assert.Contains(verified.Files, file => file.RelativePath == "libcef.dll");
        Assert.All(verified.Files, file => Assert.DoesNotContain("runtime/", file.RelativePath, StringComparison.Ordinal));
        Assert.Throws<NotSupportedException>(() => ((IList<MaintenanceFile>)verified.Files).Clear());
    }

    /// <summary>Verifies canonical volume paths retain physical containment beneath ordinary source directories.</summary>
    [Fact]
    public void CanonicalDirectoryNamesUseStablePhysicalVolumeIdentity()
    {
        using var files = new InstallationFiles();
        string root = MaintenanceFileSystem.CanonicalDirectoryPath(files.Root);
        string child = MaintenanceFileSystem.CanonicalDirectoryPath(files.App);
        Assert.StartsWith("\\\\?\\Volume{", root, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(root + "\\", child, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Verifies canonical comparisons reject symbolic directory aliases rather than following them.</summary>
    [Fact]
    public void CanonicalDirectoryNamesRejectReparseAliases()
    {
        using var files = new InstallationFiles();
        string alias = Path.Combine(files.Owner, "linked-root");
        Directory.CreateSymbolicLink(alias, files.Root);
        Assert.Throws<InvalidDataException>(() => MaintenanceFileSystem.CanonicalDirectoryPath(alias));
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Verifies tampering with a durable next manifest cannot select different bytes during atomic commit.</summary>
    [Fact]
    public async Task ChangedNextManifestCannotCommitAfterStaging()
    {
        using var files = new InstallationFiles();
        using var bundle = new SignedBundleFiles(files);
        UpdatePlan plan = UpdatePlan.Create(files.Root, bundle.BundlePath, bundle.KeyPath, bundle.Fingerprint);
        MaintenanceTestHooks.Boundary = boundary =>
        {
            if (boundary == "update_staged") { File.AppendAllText(Path.Combine(files.Root, MaintenanceJournal.NextPath), " "); }
        };
        UpdateResult result;
        try { result = await plan.ApplyAsync(); }
        finally { MaintenanceTestHooks.Boundary = null; }
        Assert.False(result.Committed);
        Assert.True(result.RecoveryRequired);
        Assert.Equal("0.1.0", InstallManifest.Read(files.ManifestPath).ActiveVersion);
        Assert.Equal(RecoveryOutcome.ManualInterventionRequired, (await MaintenanceRecovery.RecoverAsync(files.Root)).Outcome);
        Assert.True(files.DataSentinelUnchanged());
    }

    /// <summary>Creates only a test-owned hard link through the Windows system library.</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string newPath, string existingPath, nint security);
}
