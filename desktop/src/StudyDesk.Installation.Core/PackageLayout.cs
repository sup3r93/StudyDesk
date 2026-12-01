using System.Buffers.Binary;
using System.Net;
using System.Text.RegularExpressions;

namespace StudyDesk.Launcher;

/// <summary>Defines the deliberately narrow layout for the pinned Windows WPF/CEF distribution.</summary>
internal static class PackageLayout
{
    internal const string ManifestPath = "runtime/state/install-manifest.json";
    internal static readonly HashSet<string> AppFiles = new(StringComparer.Ordinal)
    {
        "CefSharp.BrowserSubprocess.Core.dll",
        "CefSharp.BrowserSubprocess.dll",
        "CefSharp.BrowserSubprocess.exe",
        "CefSharp.BrowserSubprocess.runtimeconfig.json",
        "CefSharp.Core.Runtime.dll",
        "CefSharp.Core.dll",
        "CefSharp.Wpf.dll",
        "CefSharp.dll",
        "Ijwhost.dll",
        "Microsoft.Data.Sqlite.dll",
        "SQLitePCLRaw.batteries_v2.dll",
        "SQLitePCLRaw.core.dll",
        "SQLitePCLRaw.provider.e_sqlite3.dll",
        "StudyDesk.Contracts.dll",
        "StudyDesk.Desktop.Core.dll",
        "StudyDesk.Installation.Core.dll",
        "StudyDesk.Personal.Core.dll",
        "StudyDesk.Backup.Core.dll",
        "StudyDesk.Maintenance.Core.dll",
        "StudyDesk.deps.json",
        "StudyDesk.dll",
        "StudyDesk.exe",
        "StudyDesk.runtimeconfig.json",
        "chrome_100_percent.pak",
        "chrome_200_percent.pak",
        "chrome_elf.dll",
        "dxcompiler.dll",
        "e_sqlite3.dll",
        "icudtl.dat",
        "libcef.dll",
        "resources.pak",
        "v8_context_snapshot.bin",
        "vk_swiftshader.dll",
        "vk_swiftshader_icd.json",
        "vulkan-1.dll",
    };
    internal static readonly HashSet<string> Notices = new(StringComparer.Ordinal)
    {
        "CEF.LICENSE.txt",
        "CefSharp.LICENSE.txt",
        "Chromium.NOTICES.html",
        "Chromium.NOTICES.provenance.txt",
        "Editor.NOTICES.txt",
        "Runtime.NOTICES.txt",
        "SQLite.NOTICES.txt",
        "SQLitePCLRaw.LICENSE.txt",
    };
    private static readonly string[] OptionalAssemblyNames = ["StudyDesk", "StudyDesk.Desktop.Core", "StudyDesk.Personal.Core", "StudyDesk.Backup.Core", "StudyDesk.Maintenance.Core", "StudyDesk.Contracts", "StudyDesk.Installation.Core"];
    private static readonly Regex VersionPattern = new("\\A[0-9]+\\.[0-9]+\\.[0-9]+(?:-[A-Za-z0-9]+(?:\\.[A-Za-z0-9]+)*)?\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex AssetPattern = new("\\A[A-Za-z0-9_-][A-Za-z0-9._-]*\\.(?:js|css|png|jpe?g|webp|woff2?|ttf)\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex LocalePattern = new("\\A[A-Za-z0-9_-]+\\.pak\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>Recognizes a bounded version folder without allowing separators, alternate streams or traversal.</summary>
    internal static bool IsVersion(string value) => value.Length <= 64 && VersionPattern.IsMatch(value);

    /// <summary>Rejects noncanonical and Windows-ambiguous relative paths before disk access.</summary>
    internal static string[] ValidateRelativePath(string value)
    {
        if (value.Length is < 1 or > 512 || value.Contains('\\') || value.StartsWith('/'))
        {
            throw new InvalidDataException("A package path must be a bounded relative POSIX path.");
        }
        string[] parts = value.Split('/');
        foreach (string part in parts)
        {
            if (part.Length is < 1 or > 255 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ')
                || part.Any(character => char.IsControl(character) || "<>:\"|?*".Contains(character)))
            {
                throw new InvalidDataException("A package path contains an unsafe segment.");
            }
            string device = part.Split('.')[0].ToUpperInvariant();
            if (device is "CON" or "PRN" or "AUX" or "NUL"
                || (device.Length == 4 && (device.StartsWith("COM", StringComparison.Ordinal) || device.StartsWith("LPT", StringComparison.Ordinal))
                    && "123456789¹²³".Contains(device[3])))
            {
                throw new InvalidDataException("A package path contains a reserved Windows device name.");
            }
        }
        return parts;
    }

    /// <summary>Returns the only visible files for the chosen temporary or final distribution profile.</summary>
    internal static string[] RootFiles(string profile) => profile == "final"
        ? ["README.md", "StudyDesk.exe", "Updater.exe", "Uninstaller.exe"] : ["README.md", "StudyDesk.exe"];

    /// <summary>Allows only pinned app filenames and explicitly bounded asset/locale patterns.</summary>
    internal static bool IsAllowedFile(string[] parts, string profile)
    {
        if (parts.Length == 1) { return RootFiles(profile).Contains(parts[0], StringComparer.Ordinal); }
        if (string.Join('/', parts) is ManifestPath or InstallationLease.RelativeLockPath) { return true; }
        if (parts.Length < 4 || parts[0] != "runtime" || parts[1] != "app" || !IsVersion(parts[2])) { return false; }
        if (parts.Length == 4)
        {
            string name = parts[3];
            return AppFiles.Contains(name) || OptionalAssemblyNames.Any(prefix => name == prefix + ".pdb" || name == prefix + ".xml");
        }
        if (parts.Length == 5 && parts[3] == "editor" && parts[4] == "index.html") { return true; }
        if (parts.Length == 6 && parts[3] == "editor" && parts[4] == "assets") { return AssetPattern.IsMatch(parts[5]); }
        if (parts.Length == 5 && parts[3] == "locales") { return LocalePattern.IsMatch(parts[4]); }
        return parts.Length == 5 && parts[3] == "ThirdParty" && Notices.Contains(parts[4]);
    }

    /// <summary>Allows only reviewed directory structures, with tools reserved but empty for this milestone.</summary>
    internal static bool IsAllowedDirectory(string[] parts)
    {
        if (parts.Length == 1) { return parts[0] == "runtime"; }
        if (parts.Length == 2) { return parts[0] == "runtime" && parts[1] is "app" or "state" or "tools"; }
        if (parts.Length < 3 || parts[0] != "runtime" || parts[1] != "app" || !IsVersion(parts[2])) { return false; }
        return parts.Length == 3 || (parts.Length == 4 && parts[3] is "editor" or "locales" or "ThirdParty")
            || (parts.Length == 5 && parts[3] == "editor" && parts[4] == "assets");
    }

    /// <summary>Checks basic x64 PE identity without loading the binary or qualifying its behavior.</summary>
    internal static void CheckExecutable(string path)
    {
        using FileStream stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[64];
        stream.ReadExactly(header);
        if (!header[..2].SequenceEqual("MZ"u8)) { throw new InvalidDataException("A packaged executable has an invalid basic PE header."); }
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(header[60..]);
        if (offset < 64 || offset > Math.Min(stream.Length - 6, 1024 * 1024))
        {
            throw new InvalidDataException("A packaged executable has an invalid PE offset.");
        }
        stream.Position = offset;
        Span<byte> identity = stackalloc byte[6];
        stream.ReadExactly(identity);
        if (!identity.SequenceEqual(new byte[] { 80, 69, 0, 0, 100, 134 }))
        {
            throw new InvalidDataException("A packaged executable is not an x64 PE image.");
        }
    }

    /// <summary>Checks local script/stylesheet references in the inert bundled entry page.</summary>
    internal static void CheckEditor(string prefix, IReadOnlyDictionary<string, string> files)
    {
        string html = InstallManifest.ReadText(files[prefix + "editor/index.html"], 1024 * 1024);
        int scripts = 0;
        int styles = 0;
        foreach (Match tag in Regex.Matches(html, """<(?<tag>script|link)\b(?<attributes>[^<>]*)>""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking))
        {
            Dictionary<string, string> attributes = new(StringComparer.OrdinalIgnoreCase);
            foreach (Match attribute in Regex.Matches(tag.Groups["attributes"].Value, """(?<name>[A-Za-z_:][-A-Za-z0-9_:.]*)\s*=\s*["'](?<value>[^"']*)["']""", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking))
            {
                if (!attributes.TryAdd(attribute.Groups["name"].Value, WebUtility.HtmlDecode(attribute.Groups["value"].Value)))
                {
                    throw new InvalidDataException("The bundled editor contains repeated resource attributes.");
                }
            }
            bool script = tag.Groups["tag"].Value.Equals("script", StringComparison.OrdinalIgnoreCase);
            if (!script && (!attributes.TryGetValue("rel", out string? rel) || !rel.Equals("stylesheet", StringComparison.OrdinalIgnoreCase))) { continue; }
            if (!attributes.TryGetValue(script ? "src" : "href", out string? reference) || !reference.StartsWith("./assets/", StringComparison.Ordinal))
            {
                throw new InvalidDataException("The bundled editor requires explicit local resource paths.");
            }
            string[] parts = ValidateRelativePath(reference[2..]);
            if (parts.Length != 2 || parts[0] != "assets" || !AssetPattern.IsMatch(parts[1]) || !files.ContainsKey(prefix + "editor/" + reference[2..]))
            {
                throw new InvalidDataException("The bundled editor references an invalid or missing local asset.");
            }
            if (script) { scripts++; } else { styles++; }
        }
        if (scripts == 0 || styles == 0) { throw new InvalidDataException("The bundled editor requires scripts and stylesheets."); }
    }
}
