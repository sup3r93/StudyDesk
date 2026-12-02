using System.IO;
using System.Text;
using System.Text.Json;

namespace StudyDesk.Contracts;

/// <summary>Validates opt-in rich objects and their aggregate budgets; no document format is activated by referencing this contract.</summary>
public static class DocumentObjectContract
{
    /// <summary>Identifies peers that preserve and interpret the version-three object grammar.</summary>
    public const string Capability = "rich-document-objects-v3";
    /// <summary>Maximum strict UTF-8 bytes in the document envelope.</summary>
    public const int MaximumDocumentBytes = 1024 * 1024;
    /// <summary>Maximum version-three document nodes plus equation AST occurrences.</summary>
    public const int MaximumNodes = 10000;
    /// <summary>Maximum document hierarchy depth, counting the root as depth zero.</summary>
    public const int MaximumDepth = 48;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Returns the interpreted version only after validating the exact root/layout contract.</summary>
    public static int ReadVersion(JsonElement document)
    {
        _ = DocumentLayoutContract.ReadLayout(document);
        if (!document.TryGetProperty("attrs", out JsonElement attrs) || !attrs.TryGetProperty("documentFormatVersion", out JsonElement version)) { return 1; }
        return checked((int)version.GetDouble());
    }

    /// <summary>Bounds strict UTF-8 before parsing, then validates versioned objects without changing the saved JSON.</summary>
    public static void Validate(string document)
    {
        if (document is null || document.Length > MaximumDocumentBytes) { throw Invalid(); }
        try
        {
            if (Utf8.GetByteCount(document) > MaximumDocumentBytes) { throw Invalid(); }
            using JsonDocument json = JsonDocument.Parse(document, new JsonDocumentOptions { MaxDepth = 128 });
            Validate(json.RootElement);
        }
        catch (EncoderFallbackException) { throw Invalid(); }
        catch (JsonException) { throw Invalid(); }
    }

    /// <summary>Validates already parsed semantics/layout/aggregates; the caller must already have bounded the original raw strict UTF-8 envelope.</summary>
    /// <remarks>Legacy versions keep their existing native node-count behavior. Ordinary node/mark semantics remain the native/export reader's responsibility.</remarks>
    public static void Validate(JsonElement document)
    {
        try
        {
            int version = ReadVersion(document), count = 0;
            Visit(document, version, 0, false, ref count);
        }
        catch (InvalidOperationException) { throw Invalid(); }
    }

    private static void Visit(JsonElement node, int version, int depth, bool insideTextBox, ref int count)
    {
        if (depth > MaximumDepth || node.ValueKind != JsonValueKind.Object || !node.TryGetProperty("type", out JsonElement rawType) || rawType.ValueKind != JsonValueKind.String) { throw Invalid(); }
        string type = rawType.GetString()!;
        if (version == 3)
        {
            AddNode(ref count);
            Fields(node, "|type|attrs|content|marks|text|");
            if (!KnownNode(type)) { throw Invalid(); }
        }
        if (depth == 0 ? type != "doc" : type == "doc") { throw Invalid(); }
        bool objectNode = type is "equation" or "drawing" or "textBox";
        if (objectNode && version != 3) { throw Invalid(); }
        if (insideTextBox && type is "textBox" or "guidedDiagram" or "questionAnswer" or "pageBreak") { throw Invalid(); }
        if (objectNode)
        {
            if (!node.TryGetProperty("attrs", out JsonElement attrs) || node.TryGetProperty("marks", out _) || node.TryGetProperty("text", out _)) { throw Invalid(); }
            string field = type == "equation" ? "equation" : type == "drawing" ? "drawing" : "layout";
            Fields(attrs, "|" + field + "|", 1);
            if (!attrs.TryGetProperty(field, out JsonElement payload)) { throw Invalid(); }
            if (type == "equation")
            {
                _ = EquationDataContract.Read(payload);
                CountExpression(payload.GetProperty("expression"), ref count);
            }
            else if (type == "drawing") { _ = DrawingDataContract.Read(payload); }
            else { _ = DrawingDataContract.ReadTextBoxLayout(payload); }
            if (type != "textBox" && node.TryGetProperty("content", out _)) { throw Invalid(); }
        }
        bool hasContent = node.TryGetProperty("content", out JsonElement children);
        if (type == "textBox" && (!hasContent || children.ValueKind != JsonValueKind.Array || children.GetArrayLength() == 0)) { throw Invalid(); }
        if (!hasContent) { return; }
        if (children.ValueKind != JsonValueKind.Array) { throw Invalid(); }
        foreach (JsonElement child in children.EnumerateArray())
        {
            if (type == "textBox" && (!child.TryGetProperty("type", out JsonElement childType) || childType.ValueKind != JsonValueKind.String || !TextBoxBlock(childType.GetString()!))) { throw Invalid(); }
            Visit(child, version, depth + 1, insideTextBox || type == "textBox", ref count);
        }
    }
    private static bool KnownNode(string type) => type is "doc" or "text" or "hardBreak" or "paragraph" or "heading" or "codeBlock" or "blockquote" or "bulletList" or "orderedList" or "taskList" or "listItem" or "taskItem" or "table" or "tableRow" or "tableCell" or "tableHeader" or "horizontalRule" or "pageBreak" or "image" or "studyCallout" or "guidedDiagram" or "questionAnswer" or "equation" or "drawing" or "textBox";
    private static bool TextBoxBlock(string type) => type is "paragraph" or "heading" or "codeBlock" or "blockquote" or "bulletList" or "orderedList" or "taskList" or "table" or "horizontalRule" or "image" or "studyCallout" or "equation" or "drawing";
    private static void CountExpression(JsonElement expression, ref int count)
    {
        AddNode(ref count);
        foreach (JsonProperty property in expression.EnumerateObject()) { if (property.Value.ValueKind == JsonValueKind.Object) { CountExpression(property.Value, ref count); } }
    }
    private static void AddNode(ref int count) { if (++count > MaximumNodes) { throw Invalid(); } }
    private static void Fields(JsonElement value, string allowed, int? required = null)
    {
        if (value.ValueKind != JsonValueKind.Object) { throw Invalid(); }
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (!names.Add(property.Name) || property.Name.Length == 0 || property.Name.Contains('|') || !allowed.Contains("|" + property.Name + "|", StringComparison.Ordinal)) { throw Invalid(); }
        }
        if (required.HasValue && names.Count != required.Value) { throw Invalid(); }
    }
    private static InvalidDataException Invalid() => new("The rich-document objects are malformed or unsupported.");
}
