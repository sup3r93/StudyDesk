using System.Collections.ObjectModel;
using System.Text;

namespace StudyDesk.Desktop.Core.Export;

/// <summary>Identifies a readable exchange document rather than a native fidelity-preserving backup.</summary>
public enum DocumentExportFormat
{
    /// <summary>Escaped Markdown with explicit representations for features that Markdown cannot reproduce.</summary>
    Markdown,
    /// <summary>Static self-contained HTML with a restrictive content security policy.</summary>
    StandaloneHtml,
}

/// <summary>Controls explicit inclusion of private study state without changing the supplied page.</summary>
public sealed record DocumentExportOptions
{
    /// <summary>Generated labels only; user-authored content is never translated.</summary>
    public string Language { get; init; } = "it";
    /// <summary>Includes source provenance by default, with sensitive notes controlled separately.</summary>
    public bool IncludeSources { get; init; } = true;
    /// <summary>Includes sensitive source notes only when the caller explicitly opts in, and only when sources are included.</summary>
    public bool IncludeSourceNotes { get; init; }
    /// <summary>Includes owner-private progress only when the caller explicitly opts in.</summary>
    public bool IncludeProgress { get; init; }
}

/// <summary>Owns immutable Unicode text, UTF-8 serialization metadata and explicit machine-readable fidelity warnings.</summary>
public sealed class DocumentExportResult
{
    internal DocumentExportResult(string text, DocumentExportFormat format, IEnumerable<string> warnings)
    {
        Text = text;
        Extension = format == DocumentExportFormat.Markdown ? ".md" : ".html";
        MediaType = format == DocumentExportFormat.Markdown ? "text/markdown; charset=utf-8" : "text/html; charset=utf-8";
        WarningCodes = new ReadOnlyCollection<string>(warnings.Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Gets the complete readable document without a byte-order mark.</summary>
    public string Text { get; }
    /// <summary>Gets the suggested extension, including its leading dot.</summary>
    public string Extension { get; }
    /// <summary>Gets the MIME type with its explicit UTF-8 charset.</summary>
    public string MediaType { get; }
    /// <summary>Gets deduplicated warnings for the future localized caller; these are not user-content translations.</summary>
    public IReadOnlyList<string> WarningCodes { get; }
    /// <summary>Returns an independent UTF-8 byte array; mutating it cannot change this result.</summary>
    public byte[] GetUtf8Bytes() => ExportText.StrictUtf8.GetBytes(Text);
}

/// <summary>Reports a stable error code without embedding note contents, URIs or JSON in technical messages.</summary>
public sealed class DocumentExportException : InvalidOperationException
{
    /// <summary>Creates a mappable export rejection without retaining sensitive inner exception text.</summary>
    public DocumentExportException(string code) : base("The document cannot be exported safely in the requested format.") => Code = code;
    /// <summary>Gets the nonlocalized error category.</summary>
    public string Code { get; }
}

internal static class ExportText
{
    internal static readonly UTF8Encoding StrictUtf8 = new(false, true);
    internal const int MaximumDocumentBytes = 1024 * 1024;
    internal const int MaximumOutputBytes = 8 * 1024 * 1024;
    internal const int MaximumNodes = 10000;
    internal const int MaximumDepth = 48;

    internal static string Plain(string value, int maximumScalars, bool multiline = true)
    {
        if (value.Length > maximumScalars * 2) { throw new DocumentExportException("limit_exceeded"); }
        int count = 0;
        ReadOnlySpan<char> remaining = value.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out Rune rune, out int consumed) != System.Buffers.OperationStatus.Done
                || (Rune.IsControl(rune) && !(multiline && rune.Value is '\n' or '\r' or '\t')))
            {
                throw new DocumentExportException("invalid_document");
            }
            if (++count > maximumScalars) { throw new DocumentExportException("limit_exceeded"); }
            remaining = remaining[consumed..];
        }
        return value;
    }
}

/// <summary>Checks actual encoded output size before each append rather than truncating a partially rendered document.</summary>
internal sealed class ExportBuffer
{
    private readonly StringBuilder text = new();
    private int bytes;
    internal void Append(string value)
    {
        int count = ExportText.StrictUtf8.GetByteCount(value);
        if (count > ExportText.MaximumOutputBytes - bytes) { throw new DocumentExportException("limit_exceeded"); }
        bytes += count;
        text.Append(value);
    }
    public override string ToString() => text.ToString();
}
