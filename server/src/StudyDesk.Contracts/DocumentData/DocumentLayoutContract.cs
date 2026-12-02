using System.IO;
using System.Text.Json;

namespace StudyDesk.Contracts;

/// <summary>Contains validated physical page dimensions and independent margins, in integer micrometres.</summary>
public sealed record DocumentPageLayout(int WidthUm, int HeightUm, int MarginTopUm, int MarginRightUm, int MarginBottomUm, int MarginLeftUm);

/// <summary>Interprets only the known page-layout contract; opaque stores must retain unsupported document versions without calling this reader.</summary>
public static class DocumentLayoutContract
{
    /// <summary>Identifies servers that retain version-two rich-document page layout.</summary>
    public const string Capability = "rich-document-layout-v2";

    /// <summary>Returns null for an unversioned legacy document, or validated version-two/three geometry without changing its raw JSON.</summary>
    /// <remarks>Legacy pageFormat/pageOrientation/pageMarginMm remain validated in versions two and three but do not determine their geometry. Numbers follow parsed IEEE754 integer-value semantics, matching the renderer.</remarks>
    /// <exception cref="InvalidDataException">The document contains an unsupported version or malformed layout fields.</exception>
    public static DocumentPageLayout? ReadLayout(JsonElement document)
    {
        RequireFields(document, "|type|attrs|content|marks|text|");
        if (!document.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String || type.GetString() != "doc") { throw Invalid(); }
        if (!document.TryGetProperty("attrs", out JsonElement attributes)) { return null; }
        RequireFields(attributes, "|pageFormat|pageOrientation|pageMarginMm|documentFormatVersion|layout|");
        ValidateLegacy(attributes);
        bool hasLayout = attributes.TryGetProperty("layout", out JsonElement layout);
        if (!attributes.TryGetProperty("documentFormatVersion", out JsonElement version))
        {
            if (hasLayout) { throw Invalid(); }
            return null;
        }
        if (Integer(version, 2, 3) is not (2 or 3) || !hasLayout) { throw Invalid(); }
        RequireFields(layout, "|widthUm|heightUm|marginTopUm|marginRightUm|marginBottomUm|marginLeftUm|", 6);
        int width = RequiredInteger(layout, "widthUm", 50000, 600000);
        int height = RequiredInteger(layout, "heightUm", 50000, 600000);
        int top = RequiredInteger(layout, "marginTopUm", 0, 100000);
        int right = RequiredInteger(layout, "marginRightUm", 0, 100000);
        int bottom = RequiredInteger(layout, "marginBottomUm", 0, 100000);
        int left = RequiredInteger(layout, "marginLeftUm", 0, 100000);
        if (width - left - right < 20000 || height - top - bottom < 20000) { throw Invalid(); }
        return new DocumentPageLayout(width, height, top, right, bottom, left);
    }

    private static void ValidateLegacy(JsonElement attributes)
    {
        if (attributes.TryGetProperty("pageFormat", out JsonElement format)
            && (format.ValueKind != JsonValueKind.String || format.GetString() is not ("a4" or "letter"))) { throw Invalid(); }
        if (attributes.TryGetProperty("pageOrientation", out JsonElement orientation)
            && (orientation.ValueKind != JsonValueKind.String || orientation.GetString() is not ("portrait" or "landscape"))) { throw Invalid(); }
        if (attributes.TryGetProperty("pageMarginMm", out JsonElement margin) && Integer(margin, 15, 25) is not (15 or 20 or 25)) { throw Invalid(); }
    }

    private static int RequiredInteger(JsonElement value, string name, int minimum, int maximum) => value.TryGetProperty(name, out JsonElement number)
        ? Integer(number, minimum, maximum) : throw Invalid();

    private static int Integer(JsonElement value, int minimum, int maximum)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number) || !double.IsFinite(number)
            || Math.Truncate(number) != number || number < minimum || number > maximum) { throw Invalid(); }
        return checked((int)number);
    }

    private static void RequireFields(JsonElement value, string allowed, int? requiredCount = null)
    {
        if (value.ValueKind != JsonValueKind.Object) { throw Invalid(); }
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (!names.Add(property.Name) || property.Name.Contains('|') || !allowed.Contains("|" + property.Name + "|", StringComparison.Ordinal)) { throw Invalid(); }
        }
        if (requiredCount is int count && names.Count != count) { throw Invalid(); }
    }

    private static InvalidDataException Invalid() => new("The rich-document page layout is malformed or unsupported.");
}
