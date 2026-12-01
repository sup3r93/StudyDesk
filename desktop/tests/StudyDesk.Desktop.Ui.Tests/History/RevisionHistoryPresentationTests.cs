using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Desktop.History;
using StudyDesk.Desktop.Localization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.History;

/// <summary>Checks real Markdown generation and pure preview projection without interpreting markup, opening a file/link, or constructing any UI control.</summary>
public sealed class RevisionHistoryPresentationTests
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static object Text(string value, params object[] marks) => new { type = "text", text = value, marks };
    private static object Paragraph(params object[] children) => new { type = "paragraph", content = children };
    private static PageRevisionDetail Detail(params object[] blocks)
    {
        PageDto page = new(Guid.NewGuid(), Guid.NewGuid(), null, "Title Ω 🩺", JsonSerializer.Serialize(new { type = "doc", content = blocks }), 7, false,
            new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
        return new PageRevisionDetail(new PageRevisionSummary(7, page.UpdatedAt), page, "  {\"rawPrivateSentinel\":true,\"unknownFuture\":42}  ");
    }
    private static RevisionHistoryPreview Render(PageRevisionDetail detail, string language = "en")
        => RevisionHistoryPresentation.Create(detail, detail.Page.Id, detail.Revision.Version, language);

    /// <summary>The actual exporter produces uninterpreted Markdown and excludes source/progress data without mutating raw revision text.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void MarkdownPreviewIsInertAndPrivateMetadataIsNotIncluded(string language)
    {
        PageRevisionDetail detail = Detail(Paragraph(Text("<script>alert('x')</script> Ω 🩺"), Text("Web label", new { type = "link", attrs = new { href = "https://example.invalid/reading" } })),
            new { type = "questionAnswer", attrs = new { question = "Saved question", answer = "Saved answer" } });
        detail = detail with
        {
            Page = detail.Page with
            {
                IsTrashed = true,
                StudyDataJson = StudyDataCodec.Serialize(new PageStudyDataDto
                {
                    Sources = [new PageSourceDto { Id = Guid.NewGuid(), Title = "Private source sentinel", Notes = "Private notes sentinel" }],
                    Progress = new StudyProgressDto { Status = "in_progress", Percent = 27, NextReviewDate = new DateOnly(2032, 2, 3) },
                })
            }
        };
        PageRevisionDetail original = detail with { };
        RevisionHistoryPreview preview = Render(detail, language);
        Assert.True(preview.IsAvailable); Assert.Equal(detail.Page.Title, preview.Title);
        Assert.Contains("&lt;script&gt;", preview.Text, StringComparison.Ordinal); Assert.DoesNotContain("<script>", preview.Text, StringComparison.Ordinal);
        Assert.Contains("https://example.invalid/reading", preview.Text, StringComparison.Ordinal); Assert.Contains("Saved answer", preview.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Private source sentinel", preview.Text, StringComparison.Ordinal); Assert.DoesNotContain("Private notes sentinel", preview.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("2032-02-03", preview.Text, StringComparison.Ordinal); Assert.DoesNotContain("rawPrivateSentinel", preview.Text, StringComparison.Ordinal);
        foreach (string code in new[] { "document_exchange_only", "sources_omitted", "progress_omitted", "trashed_page" }) { Assert.Contains("history.warning." + code, preview.WarningKeys); }
        Assert.Equal(original, detail);
    }

    /// <summary>Image data is removed before the preview cap, so a large embedded payload cannot hide following readable text.</summary>
    [Fact]
    public void OnlyPngAndJpegDataAreElidedBeforeLimiting()
    {
        byte[] png = new byte[200000]; PngSignature.CopyTo(png, 0);
        string encoded = Convert.ToBase64String(png);
        PageRevisionDetail detail = Detail(new { type = "image", attrs = new { src = "data:image/png;base64," + encoded, alt = "Alt sentinel" } },
            new { type = "image", attrs = new { src = "data:image/jpeg;base64,/9j/AAECAwQ=", title = "JPEG title" } },
            Paragraph(Text("Following text sentinel data:image/svg+xml;base64,PHN2Zz4= https://example.invalid/image.png")));
        RevisionHistoryPreview preview = Render(detail);
        Assert.True(preview.IsAvailable); Assert.True(preview.ImagesOmitted); Assert.False(preview.Abbreviated);
        Assert.DoesNotContain("data:image/png;base64,", preview.Text, StringComparison.Ordinal); Assert.DoesNotContain("data:image/jpeg;base64,", preview.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(encoded, preview.Text, StringComparison.Ordinal); Assert.Contains("Alt sentinel", preview.Text, StringComparison.Ordinal); Assert.Contains("Following text sentinel", preview.Text, StringComparison.Ordinal);
        Assert.Contains("data:image/svg\\+xml;base64,PHN2Zz4=", preview.Text, StringComparison.Ordinal);
        Assert.Contains("history.warning.markdown_data_images", preview.WarningKeys);
        Assert.Contains("Embedded image omitted", preview.Text, StringComparison.Ordinal);
    }

    /// <summary>Actual UTF-8 size is bounded without splitting surrogate pairs; image omission and text abbreviation remain separate states.</summary>
    [Fact]
    public void Utf8CapRetainsWholeScalarsAndDistinguishesAbbreviation()
    {
        string exact = string.Concat(Enumerable.Repeat("🩺", RevisionHistoryPresentation.MaximumPreviewBytes / 4));
        var full = RevisionHistoryPresentation.RedactAndLimit(exact, "[image]");
        Assert.Equal(exact, full.Text); Assert.False(full.Abbreviated); Assert.False(full.ImagesOmitted);
        string original = new string('a', RevisionHistoryPresentation.MaximumPreviewBytes - 1) + "🩺tail";
        var abbreviated = RevisionHistoryPresentation.RedactAndLimit(original, "[image]");
        Assert.True(abbreviated.Abbreviated); Assert.False(abbreviated.ImagesOmitted);
        Assert.Equal(RevisionHistoryPresentation.MaximumPreviewBytes - 1, Encoding.UTF8.GetByteCount(abbreviated.Text));
        Assert.DoesNotContain('\uFFFD', abbreviated.Text); Assert.EndsWith("🩺tail", original, StringComparison.Ordinal);
    }

    /// <summary>Valid stored documents beyond the exporter's 1 MiB limit are explicitly unavailable rather than successful empty previews.</summary>
    [Fact]
    public void LargerStoredDocumentsAndUnknownMetadataCannotBecomeEmptySuccess()
    {
        PageRevisionDetail large = Detail(Paragraph(Text(new string('a', 1100000))));
        RevisionHistoryPreview tooLarge = Render(large); Assert.False(tooLarge.IsAvailable); Assert.Empty(tooLarge.Text); Assert.Empty(tooLarge.Title);
        PageRevisionDetail future = Detail(Paragraph(Text("Do not expose future body")));
        future = future with { Page = future.Page with { StudyDataJson = "{\"formatVersion\":2,\"futureState\":\"private sentinel\"}" } };
        RevisionHistoryPreview unsupported = Render(future);
        Assert.False(unsupported.IsAvailable); Assert.Empty(unsupported.Text); Assert.Empty(unsupported.Title);
        Assert.Contains("history.warning.study_data_omitted", unsupported.WarningKeys);
        Assert.Contains("futureState", future.Page.StudyDataJson, StringComparison.Ordinal);
    }

    /// <summary>Unknown category/schema and active URI marks cannot escape as raw payloads or technical exception contents.</summary>
    [Fact]
    public void UnsupportedOrUnsafeRevisionsRemainContentFree()
    {
        PageRevisionDetail futureKind = Detail(Paragraph(Text("Private sentinel")));
        futureKind = futureKind with { Page = futureKind.Page with { ItemKind = "future_kind" } };
        PageRevisionDetail futureNode = Detail(new { type = "unknownNode", attrs = new { secret = "Private sentinel" } });
        PageRevisionDetail activeLink = Detail(Paragraph(Text("Private sentinel", new { type = "link", attrs = new { href = "javascript:alert(1)" } })));
        foreach (PageRevisionDetail detail in new[] { futureKind, futureNode, activeLink })
        { RevisionHistoryPreview value = Render(detail); Assert.False(value.IsAvailable); Assert.Empty(value.Title); Assert.Empty(value.Text); }
    }

    /// <summary>Publicly constructible detail records must match both requested identities, and cancellation is never mistaken for a preview rejection.</summary>
    [Fact]
    public void IdentityVersionAndCancellationGuardsUseTheExactRequestedRevision()
    {
        PageRevisionDetail detail = Detail(Paragraph(Text("Saved sentinel")));
        Assert.False(RevisionHistoryPresentation.Create(detail, Guid.NewGuid(), 7, "en").IsAvailable);
        Assert.False(RevisionHistoryPresentation.Create(detail with { Revision = detail.Revision with { Version = 6 } }, detail.Page.Id, 7, "en").IsAvailable);
        Assert.False(RevisionHistoryPresentation.Create(detail with { Page = detail.Page with { Version = 6 } }, detail.Page.Id, 7, "en").IsAvailable);
        using CancellationTokenSource cancelled = new(); cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => RevisionHistoryPresentation.Create(detail, detail.Page.Id, 7, "en", cancelled.Token));
        Assert.Throws<OperationCanceledException>(() => RevisionHistoryPresentation.RedactAndLimit("Saved text", "[image]", cancelled.Token));
    }

    /// <summary>Every known exporter warning remains localized while unknown warning categories fail closed.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void WarningsAreCompleteLocalizedAndUsePreviewContext(string language)
    {
        LocalizationService text = new(language);
        string[] codes = ["progress_omitted", "sources_omitted", "source_notes_omitted", "trashed_page", "diagram_layout_simplified", "markdown_data_images", "study_data_omitted", "document_exchange_only", "text_style_simplified"];
        IReadOnlyList<string> warnings = RevisionHistoryPresentation.PreviewWarningKeys(codes, text);
        Assert.Equal(codes.Length, warnings.Count);
        Assert.All(warnings, key => Assert.False(text[key].StartsWith('[')));
        Assert.Contains("documentExport.warning.text_style_simplified", warnings);
        Assert.Equal(8, warnings.Count(key => key.StartsWith("history.warning.", StringComparison.Ordinal)));
        Assert.Throws<InvalidDataException>(() => RevisionHistoryPresentation.PreviewWarningKeys(["future_unknown_warning"], text));
    }

    /// <summary>Explicit offsets distinguish repeated wall-clock times without changing the stored UTC recording instant.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void LocalRecordingLabelsDisambiguateOffsetsAndResourcesHaveParity(string language)
    {
        LocalizationService text = new(language);
        DateTimeOffset first = new(2030, 10, 27, 2, 30, 0, TimeSpan.FromHours(2)), second = new(2030, 10, 27, 2, 30, 0, TimeSpan.FromHours(1));
        Assert.Equal(first.ToString("g", text.Culture), second.ToString("g", text.Culture));
        string firstLabel = RevisionHistoryPresentation.FormatLocalTimestamp(first, text.Culture), secondLabel = RevisionHistoryPresentation.FormatLocalTimestamp(second, text.Culture);
        Assert.NotEqual(firstLabel, secondLabel); Assert.EndsWith("+02:00", firstLabel, StringComparison.Ordinal); Assert.EndsWith("+01:00", secondLabel, StringComparison.Ordinal);
        PageRevisionSummary summary = new(7, first.ToUniversalTime()); DateTimeOffset original = summary.RecordedAtUtc;
        Assert.Contains(language == "it" ? "Registrata su questo dispositivo" : "Recorded on this device", RevisionHistoryPresentation.ItemLabel(summary, text), StringComparison.Ordinal);
        Assert.Equal(original, summary.RecordedAtUtc);
        var english = new LocalizationService("en").Translations.Where(pair => pair.Key.StartsWith("history.", StringComparison.Ordinal)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var italian = new LocalizationService("it").Translations.Where(pair => pair.Key.StartsWith("history.", StringComparison.Ordinal)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        Assert.True(english.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(italian.Keys)); Assert.True(english.Count >= 30);
        Assert.All(english.Values.Concat(italian.Values), value => Assert.False(string.IsNullOrWhiteSpace(value)));
    }
}
