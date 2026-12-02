using System.Globalization;
using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core.Export;

internal sealed record ExportMark(string Type, JsonElement Attributes);
internal sealed record ExportNode(string Type, string Text, JsonElement Attributes, IReadOnlyList<ExportNode> Children, IReadOnlyList<ExportMark> Marks, DocumentPageLayout? Layout = null, EquationData? Equation = null, DrawingData? Drawing = null, TextBoxLayout? TextBox = null);

/// <summary>Reads the current editor schema explicitly, refusing future fields instead of silently deleting them during export.</summary>
internal sealed class DocumentExportReader(CancellationToken cancellationToken)
{
    private int nodes;
    private int formatVersion = 1;
    private static readonly string[] Fonts = ["Segoe UI", "Arial", "Calibri", "Cambria", "Georgia", "Times New Roman", "Consolas"];

    internal ExportNode Read(JsonElement value, int depth = 0)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (depth > ExportText.MaximumDepth || ++nodes > ExportText.MaximumNodes) { throw new DocumentExportException("limit_exceeded"); }
        Fields(value, "|type|attrs|content|marks|text|");
        string type = Text(value, "type");
        string allowed = type switch
        {
            "doc" => "|pageFormat|pageOrientation|pageMarginMm|documentFormatVersion|layout|",
            "equation" when formatVersion == 3 => "|equation|",
            "drawing" when formatVersion == 3 => "|drawing|",
            "textBox" when formatVersion == 3 => "|layout|",
            "paragraph" => "|textAlign|lineHeight|",
            "heading" => "|level|textAlign|lineHeight|",
            "orderedList" => "|start|type|",
            "taskItem" => "|checked|",
            "codeBlock" => "|language|",
            "image" => "|src|alt|title|width|height|",
            "tableCell" or "tableHeader" => "|colspan|rowspan|colwidth|align|",
            "studyCallout" => "|tone|",
            "guidedDiagram" => "|kind|elements|",
            "questionAnswer" => "|question|answer|",
            "text" or "hardBreak" or "horizontalRule" or "pageBreak" or "blockquote" or "bulletList" or "listItem"
                or "taskList" or "table" or "tableRow" => "|",
            _ => throw new DocumentExportException("unsupported_schema"),
        };
        JsonElement attributes = value.TryGetProperty("attrs", out JsonElement attrs) ? attrs : default;
        if (attributes.ValueKind != JsonValueKind.Undefined) { Fields(attributes, allowed); }
        string nonNullable = type switch
        {
            "doc" => "|pageFormat|pageOrientation|pageMarginMm|documentFormatVersion|layout|",
            "heading" => "|level|",
            "taskItem" => "|checked|",
            "studyCallout" => "|tone|",
            "orderedList" => "|start|",
            "tableCell" or "tableHeader" => "|colspan|rowspan|",
            _ => "|",
        };
        if (attributes.ValueKind == JsonValueKind.Object && attributes.EnumerateObject().Any(property =>
            property.Value.ValueKind == JsonValueKind.Null && nonNullable.Contains("|" + property.Name + "|", StringComparison.Ordinal))) { throw Invalid(); }
        DocumentPageLayout? layout = null;
        if (type == "doc")
        {
            try
            {
                layout = DocumentLayoutContract.ReadLayout(value);
                formatVersion = DocumentObjectContract.ReadVersion(value);
                if (formatVersion == 3) { DocumentObjectContract.Validate(value); }
            }
            catch (System.IO.InvalidDataException) { throw Invalid(); }
        }
        ValidateAttributes(type, attributes);
        string text = type == "text" ? ExportText.Plain(Text(value, "text"), ExportText.MaximumDocumentBytes) : string.Empty;
        if (type != "text" && value.TryGetProperty("text", out _)) { throw Invalid(); }
        if (type == "text" && text.Length == 0) { throw Invalid(); }
        List<ExportMark> marks = [];
        HashSet<string> markTypes = new(StringComparer.Ordinal);
        if (value.TryGetProperty("marks", out JsonElement rawMarks))
        {
            if (rawMarks.ValueKind != JsonValueKind.Array) { throw Invalid(); }
            foreach (JsonElement mark in rawMarks.EnumerateArray())
            {
                cancellationToken.ThrowIfCancellationRequested();
                Fields(mark, "|type|attrs|");
                string markType = Text(mark, "type");
                if (!markTypes.Add(markType) || marks.Count >= 11) { throw Invalid(); }
                JsonElement markAttrs = mark.TryGetProperty("attrs", out JsonElement found) ? found : default;
                ValidateMark(markType, markAttrs);
                marks.Add(new ExportMark(markType, markAttrs));
            }
        }
        if (marks.Count != 0 && type is not ("text" or "hardBreak")) { throw Invalid(); }
        if ((markTypes.Contains("link") && markTypes.Contains("noteLink")) || (markTypes.Contains("code") && marks.Count != 1)
            || (markTypes.Contains("subscript") && markTypes.Contains("superscript"))) { throw Invalid(); }
        List<ExportNode> children = [];
        if (value.TryGetProperty("content", out JsonElement content))
        {
            if (content.ValueKind != JsonValueKind.Array) { throw Invalid(); }
            foreach (JsonElement child in content.EnumerateArray()) { children.Add(Read(child, depth + 1)); }
        }
        ValidateChildren(type, children);
        if (depth == 0 && type != "doc") { throw Invalid(); }
        if (depth != 0 && type == "doc") { throw Invalid(); }
        EquationData? equation = type == "equation" ? EquationDataContract.Read(attributes.GetProperty("equation")) : null;
        DrawingData? drawing = type == "drawing" ? DrawingDataContract.Read(attributes.GetProperty("drawing")) : null;
        TextBoxLayout? textBox = type == "textBox" ? DrawingDataContract.ReadTextBoxLayout(attributes.GetProperty("layout")) : null;
        return new ExportNode(type, text, attributes, children.AsReadOnly(), marks.AsReadOnly(), layout, equation, drawing, textBox);
    }

    internal static bool Has(JsonElement attrs, string name) => attrs.ValueKind == JsonValueKind.Object && attrs.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null;
    internal static string OptionalText(JsonElement attrs, string name, string fallback = "") => Has(attrs, name) ? Text(attrs, name) : fallback;
    internal static int Number(JsonElement attrs, string name, int fallback) => Has(attrs, name) ? checked((int)attrs.GetProperty(name).GetDouble()) : fallback;
    internal static bool Checked(JsonElement attrs) => Has(attrs, "checked") && attrs.GetProperty("checked").GetBoolean();

    private static void ValidateChildren(string type, List<ExportNode> children)
    {
        bool valid = type switch
        {
            "paragraph" or "heading" => children.All(child => child.Type is "text" or "hardBreak"),
            "codeBlock" => children.All(child => child.Type == "text" && child.Marks.Count == 0),
            "bulletList" or "orderedList" => children.Count != 0 && children.All(child => child.Type == "listItem"),
            "taskList" => children.Count != 0 && children.All(child => child.Type == "taskItem"),
            "listItem" or "taskItem" => children.Count != 0 && children[0].Type == "paragraph" && children.All(IsBlock),
            "table" => children.Count != 0 && children.All(child => child.Type == "tableRow"),
            "tableRow" => children.Count != 0 && children.All(child => child.Type is "tableCell" or "tableHeader"),
            "blockquote" or "studyCallout" or "tableCell" or "tableHeader" => children.Count != 0 && children.All(IsBlock),
            "doc" => children.All(IsBlock),
            "textBox" => children.Count != 0 && children.All(child => child.Type is "paragraph" or "heading" or "codeBlock" or "blockquote" or "bulletList" or "orderedList" or "taskList" or "table" or "horizontalRule" or "image" or "studyCallout" or "equation" or "drawing"),
            _ => children.Count == 0,
        };
        if (!valid) { throw Invalid(); }
    }

    private static bool IsBlock(ExportNode node) => node.Type is "paragraph" or "heading" or "codeBlock" or "blockquote" or "bulletList"
        or "orderedList" or "taskList" or "table" or "horizontalRule" or "pageBreak" or "image" or "studyCallout" or "guidedDiagram" or "questionAnswer" or "equation" or "drawing" or "textBox";

    private void ValidateAttributes(string type, JsonElement attrs)
    {
        foreach (string name in new[] { "textAlign", "align" })
        {
            if (Has(attrs, name) && OptionalText(attrs, name) is not ("left" or "center" or "right" or "justify")) { throw Invalid(); }
        }
        if (Has(attrs, "lineHeight") && (!attrs.GetProperty("lineHeight").TryGetDouble(out double height) || height is not (1 or 1.15 or 1.5 or 2))) { throw Invalid(); }
        switch (type)
        {
            case "heading": RequireInteger(attrs, "level", 1, 3); break;
            case "orderedList":
                RequireInteger(attrs, "start", 0, 1000000);
                if (Has(attrs, "type") && OptionalText(attrs, "type") is not ("1" or "a" or "A" or "i" or "I")) { throw Invalid(); }
                break;
            case "taskItem":
                if (Has(attrs, "checked") && attrs.GetProperty("checked").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) { throw Invalid(); }
                break;
            case "codeBlock":
                string language = OptionalText(attrs, "language");
                if (language.Length > 128 || language.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-' or '+' or '#' or '.'))) { throw Invalid(); }
                break;
            case "tableCell":
            case "tableHeader":
                RequireInteger(attrs, "colspan", 1, 100);
                RequireInteger(attrs, "rowspan", 1, 100);
                if (Has(attrs, "colwidth"))
                {
                    JsonElement widths = attrs.GetProperty("colwidth");
                    if (widths.ValueKind != JsonValueKind.Array || widths.GetArrayLength() > 100
                        || widths.EnumerateArray().Any(item => !TryInteger(item, out int width) || width is < 0 or > 10000)) { throw Invalid(); }
                }
                break;
            case "studyCallout":
                if (OptionalText(attrs, "tone", "definition") is not ("definition" or "example" or "warning")) { throw Invalid(); }
                break;
            case "questionAnswer":
                Fields(attrs, "|question|answer|", 2);
                ExportText.Plain(Text(attrs, "question"), 1000);
                ExportText.Plain(Text(attrs, "answer"), 8000);
                break;
            case "guidedDiagram": ValidateDiagram(attrs); break;
            case "image":
                ValidateImage(Text(attrs, "src"));
                ExportText.Plain(OptionalText(attrs, "alt"), 2000);
                ExportText.Plain(OptionalText(attrs, "title"), 2000);
                ValidateDimension(attrs, "width");
                ValidateDimension(attrs, "height");
                break;
        }
    }

    private static void ValidateMark(string type, JsonElement attrs)
    {
        string allowed = type switch
        {
            "bold" or "italic" or "strike" or "underline" or "code" or "subscript" or "superscript" => "|",
            "textStyle" => "|color|backgroundColor|fontFamily|fontSize|",
            "noteLink" => "|pageId|",
            "link" => "|href|target|rel|class|title|",
            _ => throw new DocumentExportException("unsupported_schema"),
        };
        if (attrs.ValueKind != JsonValueKind.Undefined) { Fields(attrs, allowed); }
        if (type == "noteLink")
        {
            Fields(attrs, "|pageId|", 1);
            string id = Text(attrs, "pageId");
            if (!Guid.TryParseExact(id, "D", out Guid parsed) || parsed == Guid.Empty || parsed.ToString("D") != id) { throw Invalid(); }
        }
        if (type == "link")
        {
            SafeUri(Text(attrs, "href"));
            foreach (string key in new[] { "target", "rel", "class", "title" }) { ExportText.Plain(OptionalText(attrs, key), 2048, multiline: false); }
        }
        if (type == "textStyle")
        {
            foreach (string key in new[] { "color", "backgroundColor" })
            {
                if (Has(attrs, key))
                {
                    string color = Text(attrs, key);
                    if (color.Length != 7 || color[0] != '#' || !color.AsSpan(1).ContainsOnlyAsciiHex()) { throw Invalid(); }
                }
            }
            if (Has(attrs, "fontFamily") && !Fonts.Contains(Text(attrs, "fontFamily"), StringComparer.Ordinal)) { throw Invalid(); }
            RequireInteger(attrs, "fontSize", 8, 72);
        }
    }

    private void ValidateDiagram(JsonElement attrs)
    {
        Fields(attrs, "|kind|elements|", 2);
        string kind = Text(attrs, "kind");
        JsonElement elements = attrs.GetProperty("elements");
        if (kind is not ("process" or "cycle" or "hierarchy" or "list") || elements.ValueKind != JsonValueKind.Array
            || elements.GetArrayLength() is < 1 or > 12) { throw Invalid(); }
        Dictionary<string, string?> parents = new(StringComparer.Ordinal);
        foreach (JsonElement element in elements.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            Fields(element, "|id|label|parentId|", 3);
            string id = Text(element, "id");
            JsonElement parent = element.GetProperty("parentId");
            string? parentId = parent.ValueKind == JsonValueKind.Null ? null : Text(element, "parentId");
            if (!DiagramId(id) || (parentId is not null && !DiagramId(parentId)) || !parents.TryAdd(id, parentId)) { throw Invalid(); }
            ExportText.Plain(Text(element, "label"), 120, multiline: false);
        }
        if (kind != "hierarchy") { if (parents.Values.Any(parent => parent is not null)) { throw Invalid(); } return; }
        if (parents.Values.Count(parent => parent is null) != 1) { throw Invalid(); }
        foreach (string id in parents.Keys)
        {
            HashSet<string> visited = new(StringComparer.Ordinal);
            string? current = id;
            while (current is not null)
            {
                if (visited.Count >= 6 || !visited.Add(current) || !parents.TryGetValue(current, out current)) { throw Invalid(); }
            }
        }
    }

    private static bool DiagramId(string id) => id.Length == 32 && id.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal static string SafeUri(string value)
    {
        if (value.Length == 0 || value.Contains('\\') || !StudyDataCodec.IsSafeSourceUrl(value)
            || !Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || !uri.IsWellFormedOriginalString())
        {
            throw new DocumentExportException("unsafe_uri");
        }
        return uri.AbsoluteUri;
    }

    private static void ValidateImage(string source)
    {
        bool png = source.StartsWith("data:image/png;base64,", StringComparison.Ordinal);
        string prefix = png ? "data:image/png;base64," : "data:image/jpeg;base64,";
        if ((!png && !source.StartsWith(prefix, StringComparison.Ordinal)) || source.Length > 350000) { throw new DocumentExportException("invalid_image"); }
        string encoded = source[prefix.Length..];
        if (encoded.Length == 0 || encoded.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('+' or '/' or '='))) { throw new DocumentExportException("invalid_image"); }
        byte[] bytes = new byte[encoded.Length / 4 * 3 + 3];
        if (!Convert.TryFromBase64String(encoded, bytes, out int length) || length is < 8 or > 262144
            || (png ? !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) : bytes[0] != 255 || bytes[1] != 216 || bytes[2] != 255))
        {
            throw new DocumentExportException("invalid_image");
        }
    }

    private static void RequireInteger(JsonElement attrs, string key, int minimum, int maximum)
    {
        if (Has(attrs, key) && (!TryInteger(attrs.GetProperty(key), out int number) || number < minimum || number > maximum)) { throw Invalid(); }
    }

    private static bool TryInteger(JsonElement value, out int result)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsInteger(number)
            && number >= int.MinValue && number <= int.MaxValue)
        {
            result = (int)number;
            return true;
        }
        result = 0;
        return false;
    }

    private static void ValidateDimension(JsonElement attrs, string name)
    {
        if (!Has(attrs, name)) { return; }
        JsonElement value = attrs.GetProperty(name);
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (!TryInteger(value, out int number) || number is < 1 or > 10000) { throw new DocumentExportException("invalid_image"); }
            return;
        }
        if (value.ValueKind != JsonValueKind.String) { throw new DocumentExportException("invalid_image"); }
        string text = value.GetString()!;
        string digits = text.EndsWith("px", StringComparison.Ordinal) ? text[..^2] : text.EndsWith('%') ? text[..^1] : text;
        if (digits.Length is < 1 or > 5 || !digits.All(char.IsAsciiDigit)
            || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int size) || size is < 1 or > 10000)
        {
            throw new DocumentExportException("invalid_image");
        }
    }
    internal static string Text(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out JsonElement found) || found.ValueKind != JsonValueKind.String) { throw Invalid(); }
        return found.GetString()!;
    }

    private static void Fields(JsonElement value, string allowed, int? requiredCount = null)
    {
        if (value.ValueKind != JsonValueKind.Object) { throw Invalid(); }
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (!names.Add(property.Name)) { throw Invalid(); }
            if (property.Name.Contains('|') || !allowed.Contains("|" + property.Name + "|", StringComparison.Ordinal)) { throw new DocumentExportException("unsupported_schema"); }
        }
        if (requiredCount is int count && names.Count != count) { throw Invalid(); }
    }
    private static DocumentExportException Invalid() => new("invalid_document");
}

internal static class ExportHex
{
    internal static bool ContainsOnlyAsciiHex(this ReadOnlySpan<char> text)
    {
        foreach (char character in text) { if (!char.IsAsciiHexDigit(character)) { return false; } }
        return true;
    }
}
