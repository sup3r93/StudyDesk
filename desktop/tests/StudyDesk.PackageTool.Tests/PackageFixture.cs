using System.Buffers.Binary;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace StudyDesk.PackageTool.Tests;

/// <summary>Owns a private real-Temp fixture with inert PE headers and an ephemeral owner-only signing key.</summary>
internal sealed class PackageFixture : IDisposable
{
    private static readonly string[] AppFiles =
    [
        "CefSharp.BrowserSubprocess.Core.dll", "CefSharp.BrowserSubprocess.dll", "CefSharp.BrowserSubprocess.exe",
        "CefSharp.BrowserSubprocess.runtimeconfig.json", "CefSharp.Core.Runtime.dll", "CefSharp.Core.dll", "CefSharp.Wpf.dll",
        "CefSharp.dll", "Ijwhost.dll", "Microsoft.Data.Sqlite.dll", "SQLitePCLRaw.batteries_v2.dll", "SQLitePCLRaw.core.dll",
        "SQLitePCLRaw.provider.e_sqlite3.dll", "StudyDesk.Contracts.dll", "StudyDesk.Desktop.Core.dll", "StudyDesk.Installation.Core.dll", "StudyDesk.Personal.Core.dll", "StudyDesk.Backup.Core.dll", "StudyDesk.Maintenance.Core.dll",
        "StudyDesk.deps.json", "StudyDesk.dll", "StudyDesk.exe", "StudyDesk.runtimeconfig.json", "chrome_100_percent.pak",
        "chrome_200_percent.pak", "chrome_elf.dll", "dxcompiler.dll", "e_sqlite3.dll", "icudtl.dat", "libcef.dll",
        "resources.pak", "v8_context_snapshot.bin", "vk_swiftshader.dll", "vk_swiftshader_icd.json", "vulkan-1.dll",
        "ThirdParty/CEF.LICENSE.txt", "ThirdParty/CefSharp.LICENSE.txt", "ThirdParty/Chromium.NOTICES.html",
        "ThirdParty/Chromium.NOTICES.provenance.txt", "ThirdParty/Editor.NOTICES.txt", "ThirdParty/Runtime.NOTICES.txt",
        "ThirdParty/SQLite.NOTICES.txt", "ThirdParty/SQLitePCLRaw.LICENSE.txt", "locales/en-US.pak", "locales/it.pak",
        "editor/assets/index-fixture.js", "editor/assets/index-fixture.css",
    ];

    internal PackageFixture(string version = "1.2.3-beta.1")
    {
        string parent = Path.Combine(Path.GetTempPath(), "StudyDesk.PackageTool.Tests");
        Directory.CreateDirectory(parent);
        for (DirectoryInfo? ancestor = new(parent); ancestor is not null; ancestor = ancestor.Parent)
        {
            if (!ancestor.Exists || ancestor.Attributes.HasFlag(FileAttributes.ReparsePoint)) { throw new InvalidOperationException("The fixture requires ordinary Temp ancestors."); }
        }
        Owner = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        DirectorySecurity directoryAcl = new();
        directoryAcl.SetOwner(user);
        directoryAcl.SetAccessRuleProtection(true, false);
        directoryAcl.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
            InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(Owner).Create(directoryAcl);
        for (DirectoryInfo? ancestor = new(Owner); ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor.Attributes.HasFlag(FileAttributes.ReparsePoint)) { throw new InvalidOperationException("The fixture requires ordinary Temp ancestors."); }
        }
        Source = Path.Combine(Owner, "Approved package");
        App = Path.Combine(Source, "runtime", "app", version);
        OutputDirectory = Path.Combine(Owner, "Output");
        TrustDirectory = Path.Combine(Owner, "Trust");
        Directory.CreateDirectory(App);
        Directory.CreateDirectory(OutputDirectory);
        Directory.CreateDirectory(TrustDirectory);
        Version = version;
        ManifestPath = Path.Combine(Source, "runtime", "state", "install-manifest.json");
        Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);
        File.WriteAllText(Path.Combine(Source, "README.md"), "## English\nInert fixture.\n## Italiano\nFixture inerte.\n");
        foreach (string name in new[] { "StudyDesk.exe", "Updater.exe", "Uninstaller.exe" })
        {
            File.WriteAllBytes(Path.Combine(Source, name), InertPe());
        }
        foreach (string relative in AppFiles)
        {
            string path = Path.Combine(App, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, relative.EndsWith(".exe", StringComparison.Ordinal) ? InertPe() : Encoding.UTF8.GetBytes("Inert program fixture."));
        }
        File.WriteAllText(Path.Combine(App, "editor", "index.html"),
            "<script src=\"./assets/index-fixture.js\"></script><link rel=\"stylesheet\" href=\"./assets/index-fixture.css\">");
        File.WriteAllBytes(Path.Combine(Source, "runtime", "state", "installation.lock"), []);
        RefreshManifest();
        using RSA key = RSA.Create(3072);
        PrivateKeyPath = Path.Combine(TrustDirectory, "ephemeral-private.pem");
        PublicKeyPath = Path.Combine(TrustDirectory, "independent-public.pem");
        File.WriteAllText(PublicKeyPath, key.ExportSubjectPublicKeyInfoPem());
        Fingerprint = Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
        WritePrivateKey(key);
    }

    internal string Owner { get; }
    internal string Source { get; }
    internal string App { get; }
    internal string OutputDirectory { get; }
    internal string TrustDirectory { get; }
    internal string PrivateKeyPath { get; }
    internal string PublicKeyPath { get; }
    internal string ManifestPath { get; }
    internal string Version { get; }
    internal string Fingerprint { get; }
    internal string OutputPath => Path.Combine(OutputDirectory, "release.zip");
    internal string PublicOutputPath => Path.Combine(OutputDirectory, "release-public.pem");
    internal string Approval => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ManifestPath)));
    internal PackageBuildRequest Request => new(Source, Approval, OutputPath, PublicOutputPath);

    internal void WritePrivateKey(RSA key)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        FileSecurity security = new();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        using FileStream stream = new FileInfo(PrivateKeyPath).Create(FileMode.Create, FileSystemRights.FullControl,
            FileShare.None, 4096, FileOptions.None, security);
        byte[] der = key.ExportPkcs8PrivateKey();
        char[] pem = PemEncoding.Write("PRIVATE KEY", der);
        try
        {
            using StreamWriter writer = new(stream, new UTF8Encoding(false), leaveOpen: true);
            writer.Write(pem);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(der);
            Array.Clear(pem);
        }
    }

    internal void RefreshManifest()
    {
        var files = Directory.EnumerateFiles(Source, "*", SearchOption.AllDirectories).Where(path => path != ManifestPath)
            .Order(StringComparer.Ordinal).Select(path => new
            {
                path = Path.GetRelativePath(Source, path).Replace('\\', '/'),
                sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),
            }).ToArray();
        File.WriteAllText(ManifestPath, JsonSerializer.Serialize(new
        {
            formatVersion = 1,
            applicationId = "StudyDesk",
            installationId = Guid.NewGuid().ToString("D"),
            profile = "final",
            activeVersion = Version,
            files,
        }));
    }

    internal Dictionary<string, string> SourceSnapshot() => Directory.EnumerateFiles(Source, "*", SearchOption.AllDirectories)
        .ToDictionary(path => Path.GetRelativePath(Source, path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);

    private static byte[] InertPe()
    {
        byte[] bytes = new byte[256];
        "MZ"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(60), 128);
        new byte[] { 80, 69, 0, 0, 100, 134 }.CopyTo(bytes, 128);
        return bytes;
    }

    public void Dispose()
    {
        string expectedParent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StudyDesk.PackageTool.Tests"));
        string owned = Path.GetFullPath(Owner);
        if (!owned.StartsWith(expectedParent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || Directory.GetParent(owned)?.FullName != expectedParent)
        {
            throw new InvalidOperationException("The fixture cleanup escaped its unique Temp owner.");
        }
        RemoveOwnedLinks(owned);
        Directory.Delete(owned, recursive: true);
    }

    private static void RemoveOwnedLinks(string directory)
    {
        foreach (string path in Directory.EnumerateFileSystemEntries(directory))
        {
            FileAttributes attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                if (attributes.HasFlag(FileAttributes.Directory)) { Directory.Delete(path, recursive: false); }
                else { File.Delete(path); }
            }
            else if (attributes.HasFlag(FileAttributes.Directory)) { RemoveOwnedLinks(path); }
        }
    }
}
