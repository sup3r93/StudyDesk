using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core.Export;

/// <summary>Exports one already authorized page as a readable offline document, without touching storage, processes, network or the supplied records.</summary>
public static class DocumentExporter
{
    /// <summary>Validates the complete known schema and renders immutable UTF-8 exchange text with explicit fidelity and privacy warnings.</summary>
    /// <remarks>Native JSON remains the format for complete fidelity. This operation is not a backup, importer or authorization filter.</remarks>
    public static DocumentExportResult Export(PageDto page, DocumentExportFormat format, DocumentExportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new DocumentExportOptions();
        if (options.Language is not ("it" or "en")) { throw new DocumentExportException("invalid_options"); }
        if (format is not (DocumentExportFormat.Markdown or DocumentExportFormat.StandaloneHtml)) { throw new DocumentExportException("unsupported_format"); }
        return Prepare(page, options, (document, study, settings, warnings) =>
        {
            string text = new DocumentExportRenderer(format == DocumentExportFormat.StandaloneHtml, new ExportLabels(settings.Language), warnings, cancellationToken)
                .Render(page, document, study, settings);
            return new DocumentExportResult(text, format, warnings);
        }, cancellationToken);
    }

    // The JsonDocument remains alive throughout rendering. Both text and binary exporters use this one schema/privacy boundary.
    internal static TResult Prepare<TResult>(PageDto page, DocumentExportOptions? options,
        Func<ExportNode, PageStudyDataDto?, DocumentExportOptions, HashSet<string>, TResult> render, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new DocumentExportOptions();
        if (options.Language is not ("it" or "en")) { throw new DocumentExportException("invalid_options"); }
        if (page.ItemKind == PageItemKinds.Folder) { throw new DocumentExportException("not_document"); }
        if (!PageItemKinds.IsKnown(page.ItemKind)) { throw new DocumentExportException("unsupported_schema"); }
        HashSet<string> warnings = new(StringComparer.Ordinal) { "document_exchange_only" };
        if (page.IsTrashed) { warnings.Add("trashed_page"); }
        try
        {
            if (page.Title is null || page.ContentJson is null) { throw new DocumentExportException("invalid_document"); }
            ExportText.Plain(page.Title, 1000, multiline: false);
            if (page.ContentJson.Length > ExportText.MaximumDocumentBytes
                || ExportText.StrictUtf8.GetByteCount(page.ContentJson) > ExportText.MaximumDocumentBytes)
            {
                throw new DocumentExportException("limit_exceeded");
            }
            using JsonDocument json = JsonDocument.Parse(page.ContentJson, new JsonDocumentOptions { MaxDepth = 128 });
            ExportNode document = new DocumentExportReader(cancellationToken).Read(json.RootElement);
            PageStudyDataDto? study = StudyData(page.StudyDataJson, options, warnings, cancellationToken);
            TResult result = render(document, study, options, warnings);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (DocumentExportException) { throw; }
        catch (JsonException) { throw new DocumentExportException("invalid_document"); }
        catch (ArgumentException) { throw new DocumentExportException("invalid_document"); }
        catch (InvalidOperationException) { throw new DocumentExportException("invalid_document"); }
    }

    private static PageStudyDataDto? StudyData(string json, DocumentExportOptions options, HashSet<string> warnings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PageStudyDataDto study;
        try
        {
            if (json is null || ExportText.StrictUtf8.GetByteCount(json) > StudyDataCodec.MaximumUtf8Bytes) { throw new JsonException(); }
            study = StudyDataCodec.Deserialize(json);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
        {
            if (options.IncludeSources || options.IncludeProgress) { throw new DocumentExportException("unsupported_study_data"); }
            try { StudyDataCodec.ValidateEnvelope(json); }
            catch (Exception envelopeError) when (envelopeError is JsonException or ArgumentException or InvalidOperationException)
            {
                throw new DocumentExportException("unsupported_study_data");
            }
            warnings.Add("study_data_omitted");
            return null;
        }
        foreach (PageSourceDto source in study.Sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (string value in new[] { source.Title, source.Authors, source.Publisher, source.Url, source.Doi, source.Pages, source.Notes })
            {
                ExportText.Plain(value, 2048);
            }
        }
        if (options.IncludeSources && !options.IncludeSourceNotes && study.Sources.Any(source => source.Notes.Length != 0)) { warnings.Add("source_notes_omitted"); }
        if (!options.IncludeSources && study.Sources.Count != 0) { warnings.Add("sources_omitted"); }
        if (!options.IncludeProgress && study.Progress != new StudyProgressDto()) { warnings.Add("progress_omitted"); }
        return study;
    }
}
