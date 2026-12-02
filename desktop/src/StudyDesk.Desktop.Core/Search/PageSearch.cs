using System.Globalization;
using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core.Search;

/// <summary>Returns a supplied page and a bounded plain-text excerpt without copying or changing its document.</summary>
/// <param name="Page">The original page supplied by the caller.</param>
/// <param name="Snippet">A readable excerpt of at most 160 UTF-16 characters.</param>
public sealed record PageSearchHit(PageDto Page, string Snippet);

/// <summary>Searches an authorized in-memory page list without accessing storage, URLs or network resources.</summary>
public static class PageSearch
{
    private const int MaximumQueryLength = 200;
    private const int MaximumSnippetLength = 160;

    /// <summary>Finds one case- and accent-insensitive phrase in titles, editor text and supported source fields.</summary>
    /// <remarks>
    /// Whitespace is collapsed, Unicode combining marks are removed after canonical decomposition, and case
    /// uses invariant Unicode rules. Titles rank before bodies, then sources; ties retain the supplied order.
    /// An empty normalized query returns the supplied order, limited by <paramref name="limit"/>. The caller
    /// selects authorized pages and whether to include trash; this method applies no hidden visibility filter.
    /// </remarks>
    /// <param name="pages">Pages already selected and authorized by the caller.</param>
    /// <param name="query">A phrase containing at most 200 UTF-16 characters after whitespace normalization.</param>
    /// <param name="limit">Maximum result count, from 1 to 500 inclusive.</param>
    /// <param name="cancellationToken">Cancels page traversal and text normalization.</param>
    /// <returns>Stable ranked hits containing the original records and bounded readable excerpts.</returns>
    /// <exception cref="ArgumentException">The normalized query is too long or a page entry is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The result limit is outside the supported range.</exception>
    public static IReadOnlyList<PageSearchHit> Search(IReadOnlyList<PageDto> pages, string query,
        int limit = 100, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 500);
        cancellationToken.ThrowIfCancellationRequested();
        string readableQuery = MakeReadable(query, cancellationToken, MaximumQueryLength);
        string foldedQuery = Fold(readableQuery, cancellationToken);
        List<PageSearchHit> titleHits = [];
        List<PageSearchHit> bodyHits = [];
        List<PageSearchHit> sourceHits = [];
        for (int index = 0; index < pages.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PageDto page = pages[index] ?? throw new ArgumentException("The page list contains a null entry.", nameof(pages));
            cancellationToken.ThrowIfCancellationRequested();
            string title = MakeReadable(page.Title, cancellationToken);
            int titleOffset = 0;
            if (foldedQuery.Length == 0 || TryMatch(title, foldedQuery, cancellationToken, out titleOffset))
            {
                titleHits.Add(new PageSearchHit(page, Snippet(title, foldedQuery.Length == 0 ? 0 : titleOffset)));
                if (titleHits.Count == limit)
                {
                    return titleHits;
                }
                continue;
            }
            string body = ReadEditorText(page.ContentJson, cancellationToken);
            if (bodyHits.Count < limit && TryMatch(body, foldedQuery, cancellationToken, out int bodyOffset))
            {
                bodyHits.Add(new PageSearchHit(page, Snippet(body, bodyOffset)));
                continue;
            }
            if (sourceHits.Count < limit && TryFindSource(page.StudyDataJson, foldedQuery, cancellationToken, out string sourceSnippet))
            {
                sourceHits.Add(new PageSearchHit(page, sourceSnippet));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        List<PageSearchHit> results = new(Math.Min(limit, titleHits.Count + bodyHits.Count + sourceHits.Count));
        AppendHits(results, titleHits, limit, cancellationToken);
        AppendHits(results, bodyHits, limit, cancellationToken);
        AppendHits(results, sourceHits, limit, cancellationToken);
        return results;
    }

    /// <summary>Appends a ranked group without changing its original relative order.</summary>
    private static void AppendHits(List<PageSearchHit> results, List<PageSearchHit> group, int limit, CancellationToken cancellationToken)
    {
        foreach (PageSearchHit hit in group)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (results.Count == limit) { return; }
            results.Add(hit);
        }
    }

    /// <summary>Reads only editable version-one source fields and never inspects source URLs or unknown formats.</summary>
    private static bool TryFindSource(string json, string query, CancellationToken cancellationToken, out string snippet)
    {
        snippet = string.Empty;
        PageStudyDataDto data;
        try
        {
            data = StudyDataCodec.Deserialize(json);
        }
        catch (JsonException)
        {
            return false;
        }
        foreach (PageSourceDto source in data.Sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string readable = MakeReadable(string.Join(' ', source.Title, source.Authors, source.Publisher, source.Doi, source.Notes), cancellationToken);
            if (TryMatch(readable, query, cancellationToken, out int offset))
            {
                snippet = Snippet(readable, offset);
                return true;
            }
        }
        return false;
    }

    /// <summary>Extracts actual editor text and supported study text while skipping malformed documents and technical attributes.</summary>
    private static string ReadEditorText(string json, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(json))
        {
            return string.Empty;
        }
        try
        {
            using JsonDocument document = DocumentProjectionReader.Open(json, cancellationToken, out bool objects);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement type)
                || type.ValueKind != JsonValueKind.String || type.GetString() != "doc")
            {
                return string.Empty;
            }
            StringBuilder text = new();
            AppendEditorNode(root, text, objects, cancellationToken);
            return MakeReadable(text.ToString(), cancellationToken);
        }
        catch (System.IO.InvalidDataException)
        {
            return string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
        catch (InvalidOperationException)
        {
            // JsonElement.GetString also rejects syntactically escaped but incomplete UTF-16 sequences.
            return string.Empty;
        }
    }

    /// <summary>Visits the editor content tree while retaining inline runs and separating visible block boundaries.</summary>
    private static void AppendEditorNode(JsonElement node, StringBuilder text, bool objects, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty("type", out JsonElement nodeType)
            || nodeType.ValueKind != JsonValueKind.String)
        {
            throw new JsonException("An editor node has no valid type.");
        }
        string? type = nodeType.GetString();
        if (type == "text")
        {
            if (!node.TryGetProperty("text", out JsonElement value) || value.ValueKind != JsonValueKind.String)
            {
                throw new JsonException("An editor text node has no valid text.");
            }
            text.Append(value.GetString());
            return;
        }
        if (node.TryGetProperty("attrs", out JsonElement attributes) && attributes.ValueKind == JsonValueKind.Object)
        {
            if (objects && type == "equation")
            {
                EquationData equation = EquationDataContract.Read(attributes.GetProperty("equation"));
                text.Append(' ').Append(equation.Source).Append(' ').Append(EquationDataContract.ToText(equation)).Append(' ');
                cancellationToken.ThrowIfCancellationRequested();
            }
            else if (objects && type == "drawing")
            {
                DrawingData drawing = DrawingDataContract.Read(attributes.GetProperty("drawing"));
                text.Append(' ').Append(drawing.Text).Append(' ');
                cancellationToken.ThrowIfCancellationRequested();
            }
            else if (type == "questionAnswer")
            {
                AppendStudyText(attributes, "question", 2000, text);
                AppendStudyText(attributes, "answer", 16000, text);
            }
            else if (type == "guidedDiagram" && attributes.TryGetProperty("elements", out JsonElement elements)
                && elements.ValueKind == JsonValueKind.Array && elements.GetArrayLength() <= 12)
            {
                foreach (JsonElement element in elements.EnumerateArray())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (element.ValueKind == JsonValueKind.Object) { AppendStudyText(element, "label", 240, text); }
                }
            }
        }
        if (node.TryGetProperty("content", out JsonElement children))
        {
            if (children.ValueKind != JsonValueKind.Array)
            {
                throw new JsonException("Editor child nodes must be an array.");
            }
            foreach (JsonElement child in children.EnumerateArray())
            {
                AppendEditorNode(child, text, objects, cancellationToken);
            }
        }
        if (type is "paragraph" or "heading" or "codeBlock" or "hardBreak" or "horizontalRule"
            or "blockquote" or "listItem" or "taskItem" or "tableCell" or "tableHeader" or "tableRow")
        {
            text.Append(' ');
        }
    }

    /// <summary>Reads only a declared visible study-text field; identities, targets, styles and future fields remain unsearchable.</summary>
    private static void AppendStudyText(JsonElement attributes, string field, int maximum, StringBuilder text)
    {
        if (attributes.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.String)
        {
            string? visible = value.GetString();
            if (visible is not null && visible.Length <= maximum) { text.Append(' ').Append(visible).Append(' '); }
        }
    }

    /// <summary>Collapses whitespace and removes nonprinting controls without exposing the document's JSON representation.</summary>
    private static string MakeReadable(string text, CancellationToken cancellationToken, int? maximumLength = null)
    {
        StringBuilder readable = new();
        bool pendingSpace = false;
        int processed = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if ((processed++ & 255) == 0) { cancellationToken.ThrowIfCancellationRequested(); }
            if (Rune.IsWhiteSpace(rune))
            {
                pendingSpace = readable.Length != 0;
                continue;
            }
            if (Rune.IsControl(rune)) { continue; }
            if (pendingSpace) { readable.Append(' '); pendingSpace = false; }
            if (rune.IsAscii) { readable.Append((char)rune.Value); }
            else { readable.Append(rune.ToString()); }
            if (maximumLength is int maximum && readable.Length > maximum)
            {
                throw new ArgumentException("The normalized search query cannot exceed 200 characters.", nameof(text));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return readable.ToString();
    }

    /// <summary>Applies culture-independent canonical accent removal and invariant case folding to readable text.</summary>
    private static string Fold(string text, CancellationToken cancellationToken)
    {
        string decomposed = text.Normalize(NormalizationForm.FormD);
        StringBuilder folded = new(decomposed.Length);
        int processed = 0;
        foreach (Rune rune in decomposed.EnumerateRunes())
        {
            if ((processed++ & 255) == 0) { cancellationToken.ThrowIfCancellationRequested(); }
            if (IsCombiningMark(rune)) { continue; }
            Rune upper = Rune.ToUpperInvariant(rune);
            if (upper.IsAscii) { folded.Append((char)upper.Value); }
            else { folded.Append(upper.ToString()); }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return folded.ToString();
    }

    /// <summary>Recognizes all Unicode combining-mark categories removed by the documented matching rule.</summary>
    private static bool IsCombiningMark(Rune rune) => Rune.GetUnicodeCategory(rune)
        is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>Locates the normalized phrase and maps its start back to a readable-text offset for the excerpt.</summary>
    private static bool TryMatch(string readable, string query, CancellationToken cancellationToken, out int offset)
    {
        int foldedOffset = Fold(readable, cancellationToken).IndexOf(query, StringComparison.Ordinal);
        offset = 0;
        if (foldedOffset < 0) { return false; }
        int foldedPosition = 0;
        foreach (Rune rune in readable.EnumerateRunes())
        {
            if ((offset & 255) == 0) { cancellationToken.ThrowIfCancellationRequested(); }
            if (foldedPosition >= foldedOffset) { break; }
            foldedPosition += rune.IsAscii ? 1 : Fold(rune.ToString(), cancellationToken).Length;
            if (foldedPosition > foldedOffset) { break; }
            offset += rune.Utf16SequenceLength;
        }
        return true;
    }

    /// <summary>Builds a short context excerpt with ellipses, preserving surrogate pairs at both boundaries.</summary>
    private static string Snippet(string text, int matchOffset)
    {
        if (text.Length <= MaximumSnippetLength) { return text; }
        int start = Math.Max(0, matchOffset - 48);
        if (start > 0 && char.IsLowSurrogate(text[start])) { start--; }
        int prefixLength = start == 0 ? 0 : 1;
        int available = MaximumSnippetLength - prefixLength;
        bool suffix = text.Length - start > available;
        int length = Math.Min(text.Length - start, available - (suffix ? 1 : 0));
        if (start + length < text.Length && char.IsLowSurrogate(text[start + length])) { length--; }
        return string.Concat(start == 0 ? string.Empty : "…", text.AsSpan(start, length), suffix ? "…" : string.Empty);
    }
}
