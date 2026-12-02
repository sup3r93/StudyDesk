using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace StudyDesk.Contracts;

/// <summary>Inert closed drawing kind.</summary>
public enum DrawingKind
{
    /// <summary>A closed rectangle.</summary>
    Rectangle,
    /// <summary>A closed ellipse.</summary>
    Ellipse,
    /// <summary>An upward closed triangle.</summary>
    Triangle,
    /// <summary>A horizontal line.</summary>
    Line,
    /// <summary>A left-to-right arrow.</summary>
    Arrow,
}
/// <summary>Ordinary-flow placement, never a floating anchor.</summary>
public enum DrawingAlignment
{
    /// <summary>Aligns at the left of ordinary flow.</summary>
    Left,
    /// <summary>Centers in ordinary flow.</summary>
    Center,
    /// <summary>Aligns at the right of ordinary flow.</summary>
    Right,
}
/// <summary>Restricted literal paint, with no arbitrary style or resource reference.</summary>
public sealed record DrawingPaint(int StrokeWidthUm, string StrokeColor, string? FillColor);
/// <summary>Standalone drawing data. Text is semantic literal text and must not be clipped or rasterized.</summary>
public sealed record DrawingData(DrawingKind Kind, DrawingAlignment Alignment, int WidthUm, int HeightUm, DrawingPaint Paint, string Text);
/// <summary>A minimum-height frame only. Ordinary rich content belongs in a future document node, not these attributes.</summary>
public sealed record TextBoxLayout(DrawingAlignment Alignment, int WidthUm, int MinHeightUm, DrawingPaint Paint, int PaddingUm);

/// <summary>Reads inert future object data only; no document format, renderer or capability is activated.</summary>
public static class DrawingDataContract
{
    /// <summary>Maximum semantic text length in Unicode scalars.</summary>
    public const int MaximumTextScalars = 2000;
    /// <summary>Maximum strict UTF-8 bytes in a raw drawing or minimum-frame JSON envelope, before parsing.</summary>
    public const int MaximumRawJsonBytes = 32768;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Reads a byte-bounded raw drawing JSON envelope. The caller retains its raw JSON separately if required.</summary>
    /// <remarks>The envelope limit includes whitespace and escapes; the future whole-document limit remains the caller's responsibility.</remarks>
    public static DrawingData Read(string json) => Parse(json, Read);
    /// <summary>Reads a strict eight-field drawing object without coercion or text/color normalization.</summary>
    public static DrawingData Read(JsonElement value)
    {
        try
        {
            Fields(value, "kind|alignment|widthUm|heightUm|strokeWidthUm|strokeColor|fillColor|text", 8);
            DrawingKind kind = Text(value.GetProperty("kind")) switch
            {
                "rectangle" => DrawingKind.Rectangle,
                "ellipse" => DrawingKind.Ellipse,
                "triangle" => DrawingKind.Triangle,
                "line" => DrawingKind.Line,
                "arrow" => DrawingKind.Arrow,
                _ => throw Invalid(),
            };
            DrawingAlignment alignment = Alignment(value.GetProperty("alignment"));
            int width = Integer(value.GetProperty("widthUm"), 10000, 300000), height = Integer(value.GetProperty("heightUm"), 10000, 300000);
            DrawingPaint paint = Paint(value);
            if (kind is DrawingKind.Line or DrawingKind.Arrow && (paint.StrokeWidthUm == 0 || paint.FillColor is not null)) { throw Invalid(); }
            string text = Text(value.GetProperty("text"));
            Literal(text);
            return new DrawingData(kind, alignment, width, height, paint, text);
        }
        catch (InvalidOperationException) { throw Invalid(); }
    }

    /// <summary>Reads a byte-bounded raw minimum-frame JSON envelope without interpreting ordinary document content.</summary>
    /// <remarks>The envelope limit includes whitespace and escapes; the future whole-document limit remains the caller's responsibility.</remarks>
    public static TextBoxLayout ReadTextBoxLayout(string json) => Parse(json, ReadTextBoxLayout);
    /// <summary>Reads the seven exact minimum-frame fields and verifies residual content dimensions.</summary>
    public static TextBoxLayout ReadTextBoxLayout(JsonElement value)
    {
        try
        {
            Fields(value, "alignment|widthUm|minHeightUm|strokeWidthUm|strokeColor|fillColor|paddingUm", 7);
            DrawingAlignment alignment = Alignment(value.GetProperty("alignment"));
            int width = Integer(value.GetProperty("widthUm"), 10000, 300000), height = Integer(value.GetProperty("minHeightUm"), 10000, 300000);
            DrawingPaint paint = Paint(value);
            int padding = Integer(value.GetProperty("paddingUm"), 0, 10000);
            int inset = 2 * ((paint.StrokeWidthUm + 1) / 2) + padding;
            if (width - 2 * inset < 2000 || height - 2 * inset < 2000) { throw Invalid(); }
            return new TextBoxLayout(alignment, width, height, paint, padding);
        }
        catch (InvalidOperationException) { throw Invalid(); }
    }

    /// <summary>Validates an already parsed drawing without modifying it.</summary>
    public static void Validate(JsonElement value) => _ = Read(value);
    /// <summary>Validates only minimum-frame attributes; it does not validate rich child content.</summary>
    public static void ValidateTextBoxLayout(JsonElement value) => _ = ReadTextBoxLayout(value);

    /// <summary>Serializes the exact flat drawing grammar, retaining literal text and hex spelling.</summary>
    public static string Serialize(DrawingData value)
    {
        if (value is null || value.Paint is null) { throw Invalid(); }
        Literal(value.Text);
        CheckPaint(value.Paint);
        string result = Write(writer =>
        {
            writer.WriteString("kind", KindName(value.Kind)); writer.WriteString("alignment", AlignmentName(value.Alignment));
            writer.WriteNumber("widthUm", value.WidthUm); writer.WriteNumber("heightUm", value.HeightUm);
            WritePaint(writer, value.Paint); writer.WriteString("text", value.Text);
        });
        _ = Read(result);
        return result;
    }

    /// <summary>Serializes exact flat frame attributes without adding content or a crop height.</summary>
    public static string SerializeTextBoxLayout(TextBoxLayout value)
    {
        if (value is null || value.Paint is null) { throw Invalid(); }
        CheckPaint(value.Paint);
        string result = Write(writer =>
        {
            writer.WriteString("alignment", AlignmentName(value.Alignment)); writer.WriteNumber("widthUm", value.WidthUm); writer.WriteNumber("minHeightUm", value.MinHeightUm);
            WritePaint(writer, value.Paint); writer.WriteNumber("paddingUm", value.PaddingUm);
        });
        _ = ReadTextBoxLayout(result);
        return result;
    }

    /// <summary>Returns all validated semantic text verbatim, never markup or generated geometry labels.</summary>
    public static string ToText(DrawingData value) => Read(Serialize(value)).Text;

    private static T Parse<T>(string json, Func<JsonElement, T> read)
    {
        // Bound the raw envelope before materializing JSON; this does not replace the owner's whole-document limit.
        if (json is null || json.Length > MaximumRawJsonBytes) { throw Invalid(); }
        try
        {
            if (Utf8.GetByteCount(json) > MaximumRawJsonBytes) { throw Invalid(); }
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            return read(document.RootElement);
        }
        catch (EncoderFallbackException) { throw Invalid(); }
        catch (JsonException) { throw Invalid(); }
    }
    private static DrawingPaint Paint(JsonElement value)
    {
        int stroke = Integer(value.GetProperty("strokeWidthUm"), 0, 5000);
        string color = Color(value.GetProperty("strokeColor"));
        JsonElement fill = value.GetProperty("fillColor");
        return new DrawingPaint(stroke, color, fill.ValueKind == JsonValueKind.Null ? null : Color(fill));
    }
    private static void CheckPaint(DrawingPaint value)
    {
        if (value.StrokeWidthUm is < 0 or > 5000 || !IsColor(value.StrokeColor) || (value.FillColor is not null && !IsColor(value.FillColor))) { throw Invalid(); }
    }
    private static string Color(JsonElement value) { string result = Text(value); return IsColor(result) ? result : throw Invalid(); }
    private static bool IsColor(string value)
    {
        if (value is null || value.Length != 7 || value[0] != '#') { return false; }
        foreach (char c in value.AsSpan(1)) { if (c is not (>= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')) { return false; } }
        return true;
    }
    private static DrawingAlignment Alignment(JsonElement value) => Text(value) switch { "left" => DrawingAlignment.Left, "center" => DrawingAlignment.Center, "right" => DrawingAlignment.Right, _ => throw Invalid() };
    private static string AlignmentName(DrawingAlignment value) => value switch { DrawingAlignment.Left => "left", DrawingAlignment.Center => "center", DrawingAlignment.Right => "right", _ => throw Invalid() };
    private static string KindName(DrawingKind value) => value switch { DrawingKind.Rectangle => "rectangle", DrawingKind.Ellipse => "ellipse", DrawingKind.Triangle => "triangle", DrawingKind.Line => "line", DrawingKind.Arrow => "arrow", _ => throw Invalid() };
    private static int Integer(JsonElement value, int minimum, int maximum)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number) || !double.IsFinite(number) || Math.Truncate(number) != number || number < minimum || number > maximum) { throw Invalid(); }
        return (int)number;
    }
    private static void Literal(string value)
    {
        if (value is null || value.Length > MaximumTextScalars * 2) { throw Invalid(); }
        int count = 0;
        for (int index = 0; index < value.Length; index++)
        {
            char c = value[index];
            if (++count > MaximumTextScalars || c == 0x7f || (c < 0x20 && c is not ('\t' or '\r' or '\n'))) { throw Invalid(); }
            if (char.IsHighSurrogate(c)) { if (++index >= value.Length || !char.IsLowSurrogate(value[index])) { throw Invalid(); } }
            else if (char.IsLowSurrogate(c)) { throw Invalid(); }
        }
    }
    private static string Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Invalid();
    private static void Fields(JsonElement value, string allowed, int count)
    {
        if (value.ValueKind != JsonValueKind.Object) { throw Invalid(); }
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (property.Name.Contains('|') || !names.Add(property.Name) || !("|" + allowed + "|").Contains("|" + property.Name + "|", StringComparison.Ordinal)) { throw Invalid(); }
        }
        if (names.Count != count) { throw Invalid(); }
    }
    private static void WritePaint(Utf8JsonWriter writer, DrawingPaint paint)
    {
        writer.WriteNumber("strokeWidthUm", paint.StrokeWidthUm); writer.WriteString("strokeColor", paint.StrokeColor); writer.WriteString("fillColor", paint.FillColor);
    }
    private static string Write(Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) { writer.WriteStartObject(); write(writer); writer.WriteEndObject(); }
        return Utf8.GetString(stream.ToArray());
    }
    private static InvalidDataException Invalid() => new("The drawing data is malformed or unsupported.");
}
