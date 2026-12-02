using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudyDesk.Launcher;

namespace StudyDesk.Maintenance.Tests;

/// <summary>Owns an inert temporary installation and separate data sentinels; no fixture binary is executable.</summary>
internal sealed class InstallationFiles : IDisposable
{
    /// <summary>Creates only new private temporary files with a complete, inventoried installation.</summary>
    internal InstallationFiles()
    {
        Owner = Path.Combine(Path.GetTempPath(), "StudyDesk.Maintenance.Tests", Guid.NewGuid().ToString("N"));
        Root = Path.Combine(Owner, "StudyDesk");
        App = Path.Combine(Root, "runtime", "app", "0.1.0");
        ManifestPath = Path.Combine(Root, "runtime", "state", "install-manifest.json");
        Directory.CreateDirectory(App);
        Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);
        File.WriteAllText(Path.Combine(Root, "README.md"), "## English\nInert fixture.\n## Italiano\nFixture inerte.\n");
        foreach (string name in PackageLayout.RootFiles("final").Where(name => name.EndsWith(".exe", StringComparison.Ordinal)))
        {
            File.WriteAllBytes(Path.Combine(Root, name), Pe());
        }
        foreach (string name in PackageLayout.AppFiles.Concat(PackageLayout.Notices.Select(name => "ThirdParty/" + name))
            .Concat(["locales/en-US.pak", "locales/it.pak", "editor/assets/index-fixture.js", "editor/assets/index-fixture.css"]))
        {
            string target = Path.Combine(App, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, name.EndsWith(".exe", StringComparison.Ordinal) ? Pe() : Encoding.UTF8.GetBytes("Inert program fixture."));
        }
        File.WriteAllText(Path.Combine(App, "editor", "index.html"),
            "<script src=\"./assets/index-fixture.js\"></script><link rel=\"stylesheet\" href=\"./assets/index-fixture.css\">");
        File.WriteAllBytes(LockPath, []);
        Directory.CreateDirectory(Path.Combine(Owner, "PrivateData"));
        File.WriteAllText(Path.Combine(Owner, "PrivateData", "workspace.sqlite3"), "External data sentinel.");
        Refresh();
    }

    /// <summary>Gets the exclusively owned test cleanup boundary.</summary>
    internal string Owner { get; }
    /// <summary>Gets the synthetic program installation.</summary>
    internal string Root { get; }
    /// <summary>Gets its initial versioned application tree.</summary>
    internal string App { get; }
    /// <summary>Gets the fixed installation manifest path.</summary>
    internal string ManifestPath { get; }
    /// <summary>Gets the exact empty inventoried lock file.</summary>
    internal string LockPath => Path.Combine(Root, "runtime", "state", "installation.lock");
    /// <summary>Gets the nonzero test installation identity.</summary>
    internal Guid InstallationId { get; } = Guid.NewGuid();
    /// <summary>Gets or updates the declared version for controlled fixture tests.</summary>
    internal string Version { get; set; } = "0.1.0";
    /// <summary>Gets the current independently hashed fixture inventory.</summary>
    internal List<Dictionary<string, string>> Entries { get; private set; } = [];

    /// <summary>Refreshes complete fixture inventory without production hash helpers.</summary>
    internal void Refresh()
    {
        Entries = Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Where(path => path != ManifestPath)
            .Select(path => new Dictionary<string, string>
            {
                ["path"] = Path.GetRelativePath(Root, path).Replace('\\', '/'),
                ["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),
            }).ToList();
        WriteManifest();
    }

    /// <summary>Writes the exact current fixture installation schema.</summary>
    internal void WriteManifest() => File.WriteAllText(ManifestPath, JsonSerializer.Serialize(new
    {
        formatVersion = 1,
        applicationId = "StudyDesk",
        installationId = InstallationId.ToString("D"),
        profile = "final",
        activeVersion = Version,
        files = Entries,
    }));

    /// <summary>Builds only a basic x64 PE identity with no executable implementation.</summary>
    internal static byte[] Pe()
    {
        byte[] bytes = new byte[256];
        "MZ"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(60), 128);
        new byte[] { 80, 69, 0, 0, 100, 134 }.CopyTo(bytes, 128);
        return bytes;
    }

    /// <summary>Asserts the outside-data marker is still byte-for-byte present.</summary>
    internal bool DataSentinelUnchanged() => File.ReadAllText(Path.Combine(Owner, "PrivateData", "workspace.sqlite3")) == "External data sentinel.";

    /// <summary>Removes only the checked uniquely owned fixture, never a user's installation or data directory.</summary>
    public void Dispose()
    {
        string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StudyDesk.Maintenance.Tests"));
        if (!Path.GetFullPath(Owner).StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The fixture cleanup path escaped its owner.");
        }
        Directory.Delete(Owner, recursive: true);
    }
}
