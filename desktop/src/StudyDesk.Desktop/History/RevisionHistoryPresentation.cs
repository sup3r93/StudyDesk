using System.Buffers;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using StudyDesk.Desktop.Core.Export;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Desktop.Export;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop.History;

/// <summary>Contains selectable plain text only, with immutable warning keys and explicit redaction/truncation flags.</summary>
internal sealed class RevisionHistoryPreview
{
    private RevisionHistoryPreview(bool available, string title, string text, bool imagesOmitted, bool abbreviated, IReadOnlyList<string> warningKeys)
    {
        IsAvailable = available; Title = title; Text = text; ImagesOmitted = imagesOmitted; Abbreviated = abbreviated;
        WarningKeys = new ReadOnlyCollection<string>(warningKeys.ToArray());
    }
    internal bool IsAvailable { get; }
    internal string Title { get; }
    internal string Text { get; }
    internal bool ImagesOmitted { get; }
    internal bool Abbreviated { get; }
    internal IReadOnlyList<string> WarningKeys { get; }
    internal static RevisionHistoryPreview Unavailable(IReadOnlyList<string>? warnings = null) => new(false, "", "", false, false, warnings ?? Array.Empty<string>());
    internal static RevisionHistoryPreview Available(string title, string text, bool imagesOmitted, bool abbreviated, IReadOnlyList<string> warnings)
        => new(true, title, text, imagesOmitted, abbreviated, warnings);
}

/// <summary>Reuses the reviewed Markdown exporter without interpreting markup, opening links or accessing files/network.</summary>
internal static class RevisionHistoryPresentation
{
    internal const int MaximumPreviewBytes = 128 * 1024;
    private const int MaximumMarkdownCharacters = 8 * 1024 * 1024;
    private static readonly HashSet<string> PreviewWarningOverrides = new(StringComparer.Ordinal)
    {
        "progress_omitted", "sources_omitted", "source_notes_omitted", "trashed_page", "diagram_layout_simplified", "markdown_data_images", "study_data_omitted", "document_exchange_only",
    };
    private const string PngPrefix = "data:image/png;base64,";
    private const string JpegPrefix = "data:image/jpeg;base64,";
    internal static string FormatLocalTimestamp(DateTimeOffset localTimestamp, CultureInfo culture)
        => localTimestamp.ToString("g", culture) + " " + localTimestamp.ToString("zzz", culture);
    internal static string ItemLabel(PageRevisionSummary summary, LocalizationService text)
        => text.Format("history.revisionItem", summary.Version.ToString("N0", text.Culture), FormatLocalTimestamp(summary.RecordedAtUtc.ToLocalTime(), text.Culture));

    internal static RevisionHistoryPreview Create(PageRevisionDetail detail, Guid expectedPageId, long expectedVersion, string language,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(detail);
        cancellationToken.ThrowIfCancellationRequested();
        if (detail.Page.Id != expectedPageId || detail.Revision.Version != expectedVersion || detail.Page.Version != expectedVersion) { return RevisionHistoryPreview.Unavailable(); }
        try
        {
            LocalizationService text = new(language);
            DocumentExportResult result = DocumentExporter.Export(detail.Page, DocumentExportFormat.Markdown,
                new DocumentExportOptions { Language = language, IncludeSources = false, IncludeSourceNotes = false, IncludeProgress = false }, cancellationToken);
            IReadOnlyList<string> warnings = PreviewWarningKeys(result.WarningCodes, text);
            if (result.WarningCodes.Contains("study_data_omitted", StringComparer.Ordinal)) { return RevisionHistoryPreview.Unavailable(warnings); }
            (string plain, bool images, bool abbreviated) = RedactAndLimit(result.Text, "[" + text["history.imagePlaceholder"] + "]", cancellationToken);
            return RevisionHistoryPreview.Available(detail.Page.Title, plain, images, abbreviated, warnings);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or InvalidDataException)
        { return RevisionHistoryPreview.Unavailable(); }
    }

    internal static IReadOnlyList<string> PreviewWarningKeys(IReadOnlyList<string> codes, LocalizationService text)
    {
        string[] keys = DocumentExportPolicy.WarningKeys(codes, includeProgress: false)
            .Select(key => PreviewWarningOverrides.Contains(key["documentExport.warning.".Length..]) ? "history.warning." + key["documentExport.warning.".Length..] : key).ToArray();
        if (keys.Any(key => !text.Translations.ContainsKey(key))) { throw new InvalidDataException("The preview warning is not supported by this client."); }
        return new ReadOnlyCollection<string>(keys);
    }

    /// <summary>Scans bounded Markdown once, removes only PNG/JPEG base64 data URIs, then caps actual UTF-8 bytes at complete Unicode scalars.</summary>
    internal static (string Text, bool ImagesOmitted, bool Abbreviated) RedactAndLimit(string markdown, string imageMarker, CancellationToken cancellationToken = default)
    {
        if (markdown.Length > MaximumMarkdownCharacters) { throw new InvalidDataException("The preview input exceeds its bounded render limit."); }
        StringBuilder output = new();
        int position = 0, bytes = 0, nextCancellationCheck = 0;
        bool images = false, abbreviated = false;
        while (position < markdown.Length)
        {
            if (position >= nextCancellationCheck) { cancellationToken.ThrowIfCancellationRequested(); nextCancellationCheck = position + 1024; }
            ReadOnlySpan<char> remaining = markdown.AsSpan(position);
            int prefix = remaining.StartsWith(PngPrefix, StringComparison.Ordinal) ? PngPrefix.Length
                : remaining.StartsWith(JpegPrefix, StringComparison.Ordinal) ? JpegPrefix.Length : 0;
            if (prefix != 0 && position + prefix < markdown.Length && IsBase64(markdown[position + prefix]))
            {
                int end = position + prefix;
                while (end < markdown.Length && IsBase64(markdown[end]))
                { if ((end & 1023) == 0) { cancellationToken.ThrowIfCancellationRequested(); } end++; }
                images = true;
                foreach (Rune rune in imageMarker.EnumerateRunes())
                { if (!Append(rune)) { abbreviated = true; break; } }
                position = end;
                if (abbreviated) { break; }
                continue;
            }
            if (Rune.DecodeFromUtf16(remaining, out Rune value, out int consumed) != OperationStatus.Done)
            { throw new InvalidDataException("The preview contains invalid Unicode."); }
            if (!Append(value)) { abbreviated = true; break; }
            position += consumed;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return (output.ToString(), images, abbreviated);
        bool Append(Rune rune)
        {
            if (rune.Utf8SequenceLength > MaximumPreviewBytes - bytes) { return false; }
            bytes += rune.Utf8SequenceLength; output.Append(rune.ToString()); return true;
        }
    }
    private static bool IsBase64(char value) => char.IsAsciiLetterOrDigit(value) || value is '+' or '/' or '=';
}
