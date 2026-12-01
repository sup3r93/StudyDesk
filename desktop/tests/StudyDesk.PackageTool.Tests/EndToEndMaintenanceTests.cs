using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudyDesk.Launcher;
using StudyDesk.Maintenance;
using Xunit;

namespace StudyDesk.PackageTool.Tests;

/// <summary>Exercises the real producer and maintenance backend only on private inert Temp fixtures, without launching any payload.</summary>
public sealed class EndToEndMaintenanceTests
{
    /// <summary>Publishes a genuine signed ZIP, commits it in Temp, validates both binary versions and preserves personal/self/gate residues on removal.</summary>
    [Fact]
    public async Task ProducedBundleUpdatesAndUninstallsOnlyInertTempProgramFiles()
    {
        using PackageFixture release = new("1.1.0");
        using PackageFixture installed = new("1.0.0");
        File.WriteAllText(Path.Combine(release.App, "libcef.dll"), "New inert program fixture revision 1.1.0.");
        release.RefreshManifest();
        Dictionary<string, string> approvedSource = release.SourceSnapshot();
        Dictionary<string, string> initialInstallation = installed.SourceSnapshot();
        Dictionary<string, string> rootFiles = Directory.EnumerateFiles(installed.Source)
            .ToDictionary(path => Path.GetFileName(path)!, FileHash, StringComparer.Ordinal);
        LaunchPlan initialLaunch = LaunchPlan.Create(installed.Source);
        string oldExecutable = Path.Combine(installed.App, "StudyDesk.exe");
        string oldExecutableHash = FileHash(oldExecutable);
        string oldLibraryHash = FileHash(Path.Combine(installed.App, "libcef.dll"));
        string externalPersonal = Path.Combine(installed.Owner, "personal-workspace.sqlite3");
        byte[] externalBytes = Encoding.UTF8.GetBytes("Inert external personal data sentinel.");
        File.WriteAllBytes(externalPersonal, externalBytes);

        PackageBuildResult built = PackageBuilder.Build(release.Request, () => release.PrivateKeyPath);
        VerifiedUpdatePackage verified = UpdatePackageVerifier.Verify(built.OutputPath, release.PublicKeyPath, release.Fingerprint);
        Assert.Equal(release.Version, verified.TargetVersion);
        Assert.Contains(verified.Files, file => file.RelativePath == "StudyDesk.Personal.Core.dll");
        Assert.Contains(verified.Files, file => file.RelativePath == "StudyDesk.Backup.Core.dll");
        Assert.Contains(verified.Files, file => file.RelativePath == "StudyDesk.Maintenance.Core.dll");
        UpdatePlan update = UpdatePlan.Create(installed.Source, built.OutputPath, release.PublicKeyPath, release.Fingerprint);
        Assert.Equal(initialLaunch.InstallationId, update.InstallationId);
        Assert.Equal(installed.Version, update.CurrentVersion);
        Assert.Equal(release.Version, update.TargetVersion);
        Assert.Equal(verified.Files.Count, update.Files.Count);
        Assert.All(update.Files, file => Assert.StartsWith("runtime/app/1.1.0/", file.RelativePath, StringComparison.Ordinal));
        Assert.Equal(initialInstallation.OrderBy(pair => pair.Key, StringComparer.Ordinal), installed.SourceSnapshot().OrderBy(pair => pair.Key, StringComparer.Ordinal));

        UpdateResult committed = await update.ApplyAsync();
        Assert.True(committed.Committed);
        Assert.False(committed.RecoveryRequired);
        Assert.Equal(installed.Version, committed.PreviousVersion);
        Assert.Equal(release.Version, committed.ActiveVersion);
        Assert.Equal(verified.Files.Count, committed.FilesWritten);
        Assert.Equal(verified.TotalBytes, committed.BytesWritten);
        LaunchPlan active = LaunchPlan.Create(installed.Source);
        Assert.Equal(release.Version, active.Version);
        Assert.Equal(initialLaunch.InstallationId, active.InstallationId);
        Assert.Equal(Path.Combine(installed.Source, "runtime", "app", release.Version, "StudyDesk.exe"), active.ExecutablePath);
        using (JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(installed.ManifestPath)))
        {
            Assert.Equal(release.Version, manifest.RootElement.GetProperty("activeVersion").GetString());
        }
        foreach (MaintenanceFile file in verified.Files)
        {
            Assert.Equal(file.Sha256, FileHash(Path.Combine(active.AppDirectory, file.RelativePath)));
        }
        Assert.Equal(oldExecutableHash, FileHash(oldExecutable));
        Assert.Equal(oldLibraryHash, FileHash(Path.Combine(installed.App, "libcef.dll")));
        Assert.NotEqual(oldLibraryHash, FileHash(Path.Combine(active.AppDirectory, "libcef.dll")));
        foreach ((string name, string hash) in rootFiles) { Assert.Equal(hash, FileHash(Path.Combine(installed.Source, name))); }
        Assert.Equal(externalBytes, File.ReadAllBytes(externalPersonal));

        string personalNote = Path.Combine(installed.Source, "personal-notes.txt");
        string personalDirectory = Path.Combine(installed.Source, "MyStudyData");
        Directory.CreateDirectory(personalDirectory);
        string personalDatabase = Path.Combine(personalDirectory, "workspace.sqlite3");
        byte[] noteBytes = Encoding.UTF8.GetBytes("Inert personal note sentinel.");
        byte[] databaseBytes = Encoding.UTF8.GetBytes("Inert nested personal database sentinel.");
        File.WriteAllBytes(personalNote, noteBytes);
        File.WriteAllBytes(personalDatabase, databaseBytes);
        UninstallPlan removal = UninstallPlan.Create(installed.Source);
        Assert.Contains("personal-notes.txt", removal.PreservedUnknownFiles);
        Assert.Contains("MyStudyData/", removal.PreservedUnknownFiles);
        Assert.Contains("Uninstaller.exe", removal.ProtectedSelfFiles);
        Assert.Contains(InstallationLease.RelativeLockPath, removal.ProtectedSelfFiles);
        Assert.DoesNotContain(removal.FilesToDelete, file => removal.ProtectedSelfFiles.Contains(file.RelativePath, StringComparer.Ordinal)
            || file.RelativePath == "personal-notes.txt" || file.RelativePath.StartsWith("MyStudyData/", StringComparison.Ordinal));
        UninstallResult removed = await removal.ApplyAsync();
        Assert.False(removed.RecoveryRequired);
        Assert.False(removed.CancellationRequested);
        Assert.Equal(removal.FilesToDelete.Count, removed.DeletedFiles);
        Assert.Equal(removal.ProtectedSelfFiles.Concat(removal.PreservedUnknownFiles).Order(StringComparer.Ordinal), removed.RemainingFiles.Order(StringComparer.Ordinal));
        Assert.Equal(noteBytes, File.ReadAllBytes(personalNote));
        Assert.Equal(databaseBytes, File.ReadAllBytes(personalDatabase));
        Assert.Equal(externalBytes, File.ReadAllBytes(externalPersonal));
        Assert.Equal(rootFiles["Uninstaller.exe"], FileHash(Path.Combine(installed.Source, "Uninstaller.exe")));
        Assert.Equal(0, new FileInfo(Path.Combine(installed.Source, InstallationLease.RelativeLockPath)).Length);
        Assert.False(File.Exists(installed.ManifestPath));
        Assert.False(Directory.Exists(installed.App));
        Assert.False(Directory.Exists(active.AppDirectory));
        Assert.Equal(built.BundleSha256, FileHash(built.OutputPath));
        Assert.Equal(approvedSource.OrderBy(pair => pair.Key, StringComparer.Ordinal), release.SourceSnapshot().OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    /// <summary>A genuine producer ZIP retains its source version and is rejected by the updater when that version is already installed.</summary>
    [Fact]
    public void ProducedSameVersionBundleIsVerifiedButCannotCreateUpdatePlan()
    {
        using PackageFixture release = new("1.0.0");
        using PackageFixture installed = new("1.0.0");
        Dictionary<string, string> before = installed.SourceSnapshot();
        PackageBuildResult built = PackageBuilder.Build(release.Request, () => release.PrivateKeyPath);
        Assert.Equal(release.Version, UpdatePackageVerifier.Verify(built.OutputPath, release.PublicKeyPath, release.Fingerprint).TargetVersion);
        MaintenanceException error = Assert.Throws<MaintenanceException>(() => UpdatePlan.Create(installed.Source,
            built.OutputPath, release.PublicKeyPath, release.Fingerprint));
        Assert.Equal("bundle_invalid", error.Code);
        Assert.Equal(before.OrderBy(pair => pair.Key, StringComparer.Ordinal), installed.SourceSnapshot().OrderBy(pair => pair.Key, StringComparer.Ordinal));
        Assert.Equal(installed.Version, LaunchPlan.Create(installed.Source).Version);
    }

    private static string FileHash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
