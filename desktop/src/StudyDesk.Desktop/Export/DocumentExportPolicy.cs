using System.Globalization;
using System.IO;
using System.Text;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Export;

namespace StudyDesk.Desktop.Export;

/// <summary>Identifies native export choices without extending the core text-only format API.</summary>
internal enum NativeDocumentExportFormat { Markdown, StandaloneHtml, Docx }

/// <summary>Maps explicit native choices and reviewed renderer warnings without duplicating document parsing or rendering.</summary>
internal static class DocumentExportPolicy
{
    private static readonly HashSet<string> Warnings = new(StringComparer.Ordinal)
    {
        "document_exchange_only", "trashed_page", "study_data_omitted", "sources_omitted", "progress_omitted",
        "print_layout_simplified", "text_style_simplified", "line_break_marks_simplified", "markdown_whitespace_simplified",
        "markdown_code_whitespace_normalized", "internal_links_inert", "link_presentation_simplified", "list_style_simplified",
        "image_dimensions_simplified", "markdown_data_images", "table_layout_simplified", "table_column_widths_simplified", "diagram_layout_simplified",
        "equation_layout_simplified", "drawing_layout_simplified", "text_box_layout_simplified",
        "docx_layout_simplified", "docx_links_inert", "docx_images_omitted", "question_answer_layout_simplified", "source_notes_omitted",
    };

    /// <summary>Defaults to source/reference notes and excludes private study progress unless explicitly selected.</summary>
    internal static DocumentExportOptions Options(string language, bool includeSources = true, bool includeProgress = false)
    {
        if (language is not ("it" or "en")) { throw new ArgumentException("The export heading language is unsupported.", nameof(language)); }
        return new() { Language = language, IncludeSources = includeSources, IncludeSourceNotes = includeSources, IncludeProgress = includeProgress };
    }

    /// <summary>Requires a localized review for every warning; unknown warning categories cannot silently pass through an older UI.</summary>
    internal static IReadOnlyList<string> WarningKeys(IReadOnlyList<string> codes, bool includeProgress)
    {
        ArgumentNullException.ThrowIfNull(codes);
        if (codes.Any(code => !Warnings.Contains(code))) { throw new InvalidDataException("The export contains an unsupported warning category."); }
        List<string> keys = codes.Distinct(StringComparer.Ordinal).Select(code => "documentExport.warning." + code).ToList();
        if (includeProgress) { keys.Add("documentExport.privateIncluded"); }
        return keys;
    }

    /// <summary>Provides only exact supported exchange extensions.</summary>
    internal static string Extension(NativeDocumentExportFormat format) => format switch
    {
        NativeDocumentExportFormat.Markdown => ".md",
        NativeDocumentExportFormat.StandaloneHtml => ".html",
        NativeDocumentExportFormat.Docx => ".docx",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>Maps each native choice to an exact localized title and save filter; unknown choices fail before rendering.</summary>
    internal static string TitleKey(NativeDocumentExportFormat format) => format switch
    {
        NativeDocumentExportFormat.Markdown => "documentExport.markdown",
        NativeDocumentExportFormat.StandaloneHtml => "documentExport.html",
        NativeDocumentExportFormat.Docx => "documentExport.docx",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };
    internal static string FilterKey(NativeDocumentExportFormat format) => format switch
    {
        NativeDocumentExportFormat.Markdown => "documentExport.markdownFilter",
        NativeDocumentExportFormat.StandaloneHtml => "documentExport.htmlFilter",
        NativeDocumentExportFormat.Docx => "documentExport.docxFilter",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>Uses the core renderers as the sole parser/privacy boundary and returns independently owned bounded bytes.</summary>
    internal static PreparedDocumentExport Prepare(PageDto page, NativeDocumentExportFormat format, DocumentExportOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        string expectedExtension = Extension(format);
        if (format == NativeDocumentExportFormat.Docx)
        {
            BinaryDocumentExportResult result = DocxExporter.Export(page, options, cancellationToken);
            return new PreparedDocumentExport(expectedExtension, result.Extension, result.GetBytes(), result.WarningCodes);
        }
        DocumentExportFormat textFormat = format == NativeDocumentExportFormat.Markdown ? DocumentExportFormat.Markdown : DocumentExportFormat.StandaloneHtml;
        DocumentExportResult textResult = DocumentExporter.Export(page, textFormat, options, cancellationToken);
        return new PreparedDocumentExport(expectedExtension, textResult.Extension, textResult.GetUtf8Bytes(), textResult.WarningCodes);
    }

    /// <summary>Exposes only localized generic messages; neither contents nor technical exception text enter a native dialog.</summary>
    internal static string RenderErrorKey(Exception error) => error is DocumentExportException rejected ? rejected.Code switch
    {
        "unsupported_study_data" => "documentExport.studyUnsupported",
        "unsupported_xml_character" => "documentExport.xmlUnsupported",
        _ => "documentExport.renderFailed",
    } : "documentExport.renderFailed";

    /// <summary>Creates a bounded Unicode-safe filename with an invariant UTC timestamp and no device/stream syntax.</summary>
    internal static string DefaultFileName(string title, NativeDocumentExportFormat format, DateTimeOffset now, string fallback)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallback);
        HashSet<char> invalid = Path.GetInvalidFileNameChars().ToHashSet();
        StringBuilder stem = new();
        foreach (Rune rune in title.EnumerateRunes().Take(60))
        {
            if (Rune.IsControl(rune) || (rune.IsAscii && (invalid.Contains((char)rune.Value) || rune.Value is ':' or '/' or '\\')))
            { stem.Append('-'); }
            else { stem.Append(rune.ToString()); }
        }
        string clean = stem.ToString().Trim(' ', '.');
        if (clean.Length == 0) { clean = fallback; }
        if (IsDeviceName(clean)) { clean = fallback + "-" + clean; }
        return clean + "-" + now.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + Extension(format);
    }

    /// <summary>Rejects Win32 device aliases even when an ordinary extension follows them.</summary>
    internal static bool IsDeviceName(string name)
    {
        string first = name.Split('.')[0].TrimEnd(' ', '.').ToUpperInvariant();
        return first is "CON" or "PRN" or "AUX" or "NUL" || ((first.StartsWith("COM", StringComparison.Ordinal) || first.StartsWith("LPT", StringComparison.Ordinal))
            && first.Length == 4 && "123456789¹²³".Contains(first[3], StringComparison.Ordinal));
    }
}
