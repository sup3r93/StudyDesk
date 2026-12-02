using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StudyDesk.Launcher;

/// <summary>Reads the exact version-one installation schema without selecting arbitrary executable paths.</summary>
internal sealed record InstallManifest(Guid InstallationId, string Profile, string ActiveVersion, IReadOnlyDictionary<string, string> Files)
{
    /// <summary>Reads bounded JSON, rejects unknown/duplicate fields and validates inventory paths before use.</summary>
    internal static InstallManifest Read(string path) => Parse(ReadBytes(path, 2 * 1024 * 1024));

    /// <summary>Parses already bounded and verified bytes without reopening a reusable file path.</summary>
    internal static InstallManifest Parse(byte[] bytes)
    {
        if (bytes.Length > 2 * 1024 * 1024) { throw new InvalidDataException("A package resource exceeds its size limit."); }
        using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12 });
        JsonElement root = document.RootElement;
        RequireFields(root, ["formatVersion", "applicationId", "installationId", "profile", "activeVersion", "files"]);
        if (root.GetProperty("formatVersion").ValueKind != JsonValueKind.Number
            || !root.GetProperty("formatVersion").TryGetInt32(out int formatVersion) || formatVersion != 1
            || Text(root, "applicationId") != "StudyDesk")
        {
            throw new InvalidDataException("The installation manifest version or application identity is unsupported.");
        }
        string identityText = Text(root, "installationId");
        if (!Guid.TryParseExact(identityText, "D", out Guid identity) || identity == Guid.Empty || identity.ToString("D") != identityText)
        {
            throw new InvalidDataException("The installation identity must be a nonzero canonical UUID.");
        }
        string profile = Text(root, "profile");
        if (profile is not ("development" or "final")) { throw new InvalidDataException("The installation profile is unsupported."); }
        string version = Text(root, "activeVersion");
        if (!PackageLayout.IsVersion(version)) { throw new InvalidDataException("The active version is not a safe version segment."); }
        JsonElement entries = root.GetProperty("files");
        if (entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() is < 1 or > 10000)
        {
            throw new InvalidDataException("The installation inventory is empty or exceeds its limit.");
        }
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        HashSet<string> aliases = new(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement entry in entries.EnumerateArray())
        {
            RequireFields(entry, ["path", "sha256"]);
            string relative = Text(entry, "path");
            string[] parts = PackageLayout.ValidateRelativePath(relative);
            if (relative == PackageLayout.ManifestPath || !PackageLayout.IsAllowedFile(parts, profile) || !aliases.Add(relative))
            {
                throw new InvalidDataException("An installation inventory path is disallowed, repeated or self-referential.");
            }
            string digest = Text(entry, "sha256");
            if (!Regex.IsMatch(digest, "\\A[0-9a-fA-F]{64}\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking))
            {
                throw new InvalidDataException("An installation inventory digest is invalid.");
            }
            files.Add(relative, digest.ToUpperInvariant());
        }
        return new InstallManifest(identity, profile, version, new ReadOnlyDictionary<string, string>(files));
    }

    /// <summary>Reads a bounded regular package resource and refuses overgrowth instead of allocating unbounded buffers.</summary>
    internal static byte[] ReadBytes(string path, int maximum)
    {
        using FileStream stream = File.OpenRead(path);
        NativeFileChecks.RequireSingleLink(stream.SafeFileHandle);
        if (stream.Length > maximum) { throw new InvalidDataException("A package resource exceeds its size limit."); }
        using MemoryStream data = new();
        byte[] buffer = new byte[16384];
        int count;
        while ((count = stream.Read(buffer)) != 0)
        {
            if (data.Length + count > maximum) { throw new InvalidDataException("A package resource exceeds its size limit."); }
            data.Write(buffer, 0, count);
        }
        return data.ToArray();
    }

    /// <summary>Decodes an inert package text resource with strict UTF-8 validation.</summary>
    internal static string ReadText(string path, int maximum) => new UTF8Encoding(false, true).GetString(ReadBytes(path, maximum));

    /// <summary>Reads only actual JSON strings rather than coercing other JSON types.</summary>
    private static string Text(JsonElement element, string name)
    {
        JsonElement value = element.GetProperty(name);
        return value.ValueKind == JsonValueKind.String ? value.GetString()!
            : throw new InvalidDataException("An installation manifest string field has an invalid type.");
    }

    /// <summary>Rejects missing, additional and duplicate fields in each exact schema object.</summary>
    private static void RequireFields(JsonElement element, string[] expected)
    {
        if (element.ValueKind != JsonValueKind.Object) { throw new InvalidDataException("An installation schema value is not an object."); }
        HashSet<string> actual = new(StringComparer.Ordinal);
        foreach (JsonProperty field in element.EnumerateObject())
        {
            if (!actual.Add(field.Name)) { throw new InvalidDataException("The installation manifest contains duplicate fields."); }
        }
        if (!actual.SetEquals(expected)) { throw new InvalidDataException("The installation manifest has unexpected or missing fields."); }
    }
}
