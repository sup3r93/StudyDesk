using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudyDesk.Launcher;
using Xunit;

namespace StudyDesk.Packaging.Tests;

/// <summary>Exercises actual loader validation and child-process planning without launching WPF or Chromium.</summary>
public sealed class LauncherPathTests
{
    /// <summary>Verifies the child executable, directory and empty argument list derive only from the validated package.</summary>
    [Fact]
    public void ValidPackageProducesOnlyTheFixedAbsoluteChild()
    {
        using var files = new PackageFiles();
        LaunchPlan plan = LaunchPlan.Create(files.Root);
        var start = plan.CreateStartInfo();
        Assert.Equal(Path.Combine(files.App, "StudyDesk.exe"), start.FileName);
        Assert.Equal(files.App, start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
        Assert.Empty(start.ArgumentList);
        Assert.Equal("0.1.0", plan.Version);
        Assert.Equal("development", plan.Profile);
        Assert.True(plan.FilesChecked > 30);
        Assert.True(plan.BytesHashed > 0);
        Assert.True(Path.IsPathFullyQualified(start.FileName));
    }

    /// <summary>Verifies the complete package inventory is actually hashed again by the C# loader.</summary>
    [Fact]
    public void ChangedLibraryCannotProduceALaunchPlan()
    {
        using var files = new PackageFiles();
        File.AppendAllText(Path.Combine(files.App, "libcef.dll"), "Changed fixture.");
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }

    /// <summary>Verifies currently required native resources and notices cannot be omitted from a new inventory.</summary>
    [Theory]
    [InlineData("libcef.dll")]
    [InlineData("editor/index.html")]
    [InlineData("locales/en-US.pak")]
    [InlineData("locales/it.pak")]
    [InlineData("ThirdParty/SQLite.NOTICES.txt")]
    [InlineData("ThirdParty/Chromium.NOTICES.html")]
    public void MissingRequiredAssetCannotBeHiddenByNewHashes(string name)
    {
        using var files = new PackageFiles();
        File.Delete(Path.Combine(files.App, name));
        files.Refresh();
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }

    /// <summary>Verifies manifest paths cannot select absolute paths, parent directories, streams or Windows device names.</summary>
    [Theory]
    [InlineData("../outside.exe")]
    [InlineData("C:/outside.exe")]
    [InlineData("runtime/state/file:stream")]
    [InlineData("runtime/app/0.1.0/CON.txt")]
    [InlineData("runtime/app/0.1.0/trailing.")]
    [InlineData("runtime/app/0.1.0/ending ")]
    [InlineData("runtime\\app\\0.1.0\\StudyDesk.exe")]
    public void UnsafeInventoryPathsAreRejected(string path)
    {
        using var files = new PackageFiles();
        files.Entries.Add(new Dictionary<string, string> { ["path"] = path, ["sha256"] = new string('0', 64) });
        files.WriteManifest();
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }

    /// <summary>Verifies an inventory cannot silently omit one installed file.</summary>
    [Fact]
    public void InventoryMustCoverEveryInstalledFile()
    {
        using var files = new PackageFiles();
        files.Entries.RemoveAt(0);
        files.WriteManifest();
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }

    /// <summary>Verifies unsafe active versions cannot redirect the fixed executable derivation.</summary>
    [Theory]
    [InlineData("../elsewhere")]
    [InlineData("0.1.0/other")]
    [InlineData("0.1.0:stream")]
    public void ActiveVersionIsOneSafeSegment(string version)
    {
        using var files = new PackageFiles();
        files.Version = version;
        files.WriteManifest();
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }

    /// <summary>Verifies duplicate schema fields cannot override an earlier active version.</summary>
    [Fact]
    public void DuplicateManifestFieldsAreRejected()
    {
        using var files = new PackageFiles();
        string json = File.ReadAllText(files.Manifest);
        File.WriteAllText(files.Manifest, json.Replace("\"formatVersion\":1", "\"formatVersion\":1,\"formatVersion\":1", StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }

    /// <summary>Verifies root clutter, source build configuration and forbidden Windows FXC do not reach launch.</summary>
    [Theory]
    [InlineData("extra.dll")]
    [InlineData("runtime/app/0.1.0/StudyDesk.runtimeconfig.dev.json")]
    [InlineData("runtime/app/0.1.0/d3dcompiler_47.dll")]
    [InlineData("runtime/app/0.1.0/.env")]
    public void UnapprovedFilesAreRejected(string relative)
    {
        using var files = new PackageFiles();
        File.WriteAllText(Path.Combine(files.Root, relative), "Inert extra marker.");
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
    }

    /// <summary>Verifies actual symbolic links are refused without reading or modifying their external target.</summary>
    [Fact]
    public void ReparseFilesAreRejected()
    {
        using var files = new PackageFiles();
        string outside = Path.Combine(files.Owner, "outside.txt");
        File.WriteAllText(outside, "Outside marker.");
        File.CreateSymbolicLink(Path.Combine(files.App, "editor", "assets", "linked.css"), outside);
        Assert.Throws<InvalidDataException>(() => LaunchPlan.Create(files.Root));
        Assert.Equal("Outside marker.", File.ReadAllText(outside));
    }

    /// <summary>Verifies startup hooks, profiler settings and runtime redirects are removed from the planned child only.</summary>
    [Fact]
    public void ChildEnvironmentRemovesInjectionWhileKeepingApplicationSettings()
    {
        using var files = new PackageFiles();
        string[] names = ["DOTNET_ROOT_X64", "DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "DOTNET_SHARED_STORE",
            "CORECLR_ENABLE_PROFILING", "COR_PROFILER", "COMPlus_ReadyToRun", "COREHOST_TRACEFILE", "STUDYDESK_DESKTOP_LANGUAGE"];
        Dictionary<string, string?> original = names.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        try
        {
            foreach (string name in names) { Environment.SetEnvironmentVariable(name, "Synthetic-marker"); }
            var start = LaunchPlan.Create(files.Root).CreateStartInfo();
            foreach (string name in names.Where(name => name != "STUDYDESK_DESKTOP_LANGUAGE")) { Assert.False(start.Environment.ContainsKey(name)); }
            Assert.Equal("Synthetic-marker", start.Environment["STUDYDESK_DESKTOP_LANGUAGE"]);
            Assert.Equal("Synthetic-marker", Environment.GetEnvironmentVariable("DOTNET_STARTUP_HOOKS"));
        }
        finally
        {
            foreach ((string key, string? value) in original) { Environment.SetEnvironmentVariable(key, value); }
        }
    }

    /// <summary>Verifies cancellation is honored before files are read and never starts a child process.</summary>
    [Fact]
    public void CanceledValidationCannotProduceALaunchPlan()
    {
        using var files = new PackageFiles();
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => LaunchPlan.Create(files.Root, cancellation.Token));
    }

    /// <summary>Verifies content and modification timestamps remain unchanged by native launch planning.</summary>
    [Fact]
    public void PlanValidationDoesNotWriteIntoThePackage()
    {
        using var files = new PackageFiles();
        Dictionary<string, (string Hash, DateTime Time)> before = Directory.EnumerateFiles(files.Root, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, path => (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), File.GetLastWriteTimeUtc(path)));
        LaunchPlan.Create(files.Root);
        Assert.All(before, item =>
        {
            Assert.Equal(item.Value.Hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(item.Key))));
            Assert.Equal(item.Value.Time, File.GetLastWriteTimeUtc(item.Key));
        });
    }

    /// <summary>Supplies inert files and a real manifest for loader tests; executable headers are never executed.</summary>
    private sealed class PackageFiles : IDisposable
    {
        private static readonly string[] AppNames =
        [
            "StudyDesk.exe", "StudyDesk.dll", "StudyDesk.deps.json", "StudyDesk.runtimeconfig.json",
            "StudyDesk.Desktop.Core.dll", "StudyDesk.Personal.Core.dll", "StudyDesk.Backup.Core.dll", "StudyDesk.Maintenance.Core.dll", "StudyDesk.Contracts.dll", "StudyDesk.Installation.Core.dll", "Microsoft.Data.Sqlite.dll",
            "SQLitePCLRaw.batteries_v2.dll", "SQLitePCLRaw.core.dll", "SQLitePCLRaw.provider.e_sqlite3.dll", "e_sqlite3.dll",
            "CefSharp.dll", "CefSharp.Core.dll", "CefSharp.Core.Runtime.dll", "CefSharp.Wpf.dll",
            "CefSharp.BrowserSubprocess.Core.dll", "CefSharp.BrowserSubprocess.dll", "CefSharp.BrowserSubprocess.exe",
            "CefSharp.BrowserSubprocess.runtimeconfig.json", "Ijwhost.dll", "libcef.dll", "chrome_elf.dll",
            "dxcompiler.dll", "chrome_100_percent.pak", "chrome_200_percent.pak", "resources.pak", "icudtl.dat",
            "v8_context_snapshot.bin", "vk_swiftshader.dll", "vk_swiftshader_icd.json", "vulkan-1.dll",
            "ThirdParty/CEF.LICENSE.txt", "ThirdParty/CefSharp.LICENSE.txt", "ThirdParty/Chromium.NOTICES.html",
            "ThirdParty/Chromium.NOTICES.provenance.txt", "ThirdParty/Editor.NOTICES.txt", "ThirdParty/Runtime.NOTICES.txt",
            "ThirdParty/SQLite.NOTICES.txt", "ThirdParty/SQLitePCLRaw.LICENSE.txt", "locales/en-US.pak", "locales/it.pak",
            "editor/assets/index-fixture.js", "editor/assets/index-fixture.css",
        ];

        /// <summary>Creates an exclusively owned test installation with no real application binary.</summary>
        internal PackageFiles()
        {
            Owner = Path.Combine(Path.GetTempPath(), "StudyDesk.Launcher.Tests", Guid.NewGuid().ToString("N"));
            Root = Path.Combine(Owner, "StudyDesk");
            App = Path.Combine(Root, "runtime", "app", "0.1.0");
            Manifest = Path.Combine(Root, "runtime", "state", "install-manifest.json");
            Directory.CreateDirectory(App);
            Directory.CreateDirectory(Path.GetDirectoryName(Manifest)!);
            File.WriteAllBytes(Path.Combine(Root, "runtime", "state", "installation.lock"), []);
            File.WriteAllText(Path.Combine(Root, "README.md"), "## English\nSynthetic fixture.\n## Italiano\nFixture sintetica.\n");
            File.WriteAllBytes(Path.Combine(Root, "StudyDesk.exe"), Pe());
            foreach (string name in AppNames)
            {
                string target = Path.Combine(App, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, name.EndsWith(".exe", StringComparison.Ordinal) ? Pe() : Encoding.UTF8.GetBytes("Inert package fixture."));
            }
            File.WriteAllText(Path.Combine(App, "editor", "index.html"),
                "<script src=\"./assets/index-fixture.js\"></script><link rel=\"stylesheet\" href=\"./assets/index-fixture.css\">");
            Refresh();
        }

        /// <summary>Gets the owned cleanup boundary.</summary>
        internal string Owner { get; }
        /// <summary>Gets the synthetic installation directory.</summary>
        internal string Root { get; }
        /// <summary>Gets the complete versioned synthetic application directory.</summary>
        internal string App { get; }
        /// <summary>Gets the manifest file whose content can be deliberately invalidated.</summary>
        internal string Manifest { get; }
        /// <summary>Gets or changes the declared version for path rejection tests.</summary>
        internal string Version { get; set; } = "0.1.0";
        /// <summary>Gets the explicit file inventory used by the current test.</summary>
        internal List<Dictionary<string, string>> Entries { get; private set; } = [];

        /// <summary>Recomputes fixture inventory independently of production hash helpers.</summary>
        internal void Refresh()
        {
            Entries = Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Where(path => path != Manifest)
                .Select(path => new Dictionary<string, string>
                {
                    ["path"] = Path.GetRelativePath(Root, path).Replace('\\', '/'),
                    ["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),
                }).ToList();
            WriteManifest();
        }

        /// <summary>Writes only the owned synthetic installation metadata.</summary>
        internal void WriteManifest() => File.WriteAllText(Manifest, JsonSerializer.Serialize(new
        {
            formatVersion = 1,
            applicationId = "StudyDesk",
            installationId = "00000000-0000-0000-0000-000000000001",
            profile = "development",
            activeVersion = Version,
            files = Entries,
        }));

        /// <summary>Creates a basic x64 PE header that deliberately contains no executable implementation.</summary>
        private static byte[] Pe()
        {
            byte[] bytes = new byte[256];
            "MZ"u8.CopyTo(bytes);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(60), 128);
            new byte[] { 80, 69, 0, 0, 100, 134 }.CopyTo(bytes, 128);
            return bytes;
        }

        /// <summary>Deletes only this uniquely owned temporary fixture, never an installed app or external target.</summary>
        public void Dispose()
        {
            string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StudyDesk.Launcher.Tests"));
            if (!Path.GetFullPath(Owner).StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The fixture cleanup path escaped its owner.");
            }
            Directory.Delete(Owner, recursive: true);
        }
    }
}
