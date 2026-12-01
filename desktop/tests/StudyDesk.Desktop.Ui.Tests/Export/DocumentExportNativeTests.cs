using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Export;
using StudyDesk.Desktop.Export;
using StudyDesk.Desktop.Localization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.Export;

/// <summary>Checks real new-file behavior and production export option/review sequencing without native dialogs or windows.</summary>
public sealed class DocumentExportNativeTests
{
    /// <summary>Existing destinations, including a source-shaped file, remain byte-identical after a refused export.</summary>
    [Fact]
    public async Task ExistingFilesCannotBeOverwrittenOrDeleted()
    {
        using ExportDirectory directory = new();
        string existing = Path.Combine(directory.PathValue, "existing.md");
        byte[] original = "Existing user content"u8.ToArray();
        await File.WriteAllBytesAsync(existing, original);
        DocumentExportWriteException failure = await Assert.ThrowsAsync<DocumentExportWriteException>(() =>
            DocumentExportSaveSequence.WriteApprovedAsync(() => true, () => true, () => existing,
                path => DocumentExportFileWriter.WriteNewAsync(path, ".md", "Replacement"u8.ToArray())));
        Assert.False(failure.FileCreated);
        Assert.Equal(original, await File.ReadAllBytesAsync(existing));
        string database = Path.Combine(directory.PathValue, "workspace.sqlite3");
        await File.WriteAllBytesAsync(database, original);
        await Assert.ThrowsAsync<ArgumentException>(() => DocumentExportFileWriter.WriteNewAsync(database, ".md", "Not a database"u8.ToArray()));
        Assert.Equal(original, await File.ReadAllBytesAsync(database));
        Assert.Equal(2, Directory.GetFiles(directory.PathValue).Length);
    }

    /// <summary>Only the exact ordinary requested extension is accepted; ADS and device aliases cannot bypass new-file semantics.</summary>
    [Theory]
    [InlineData("wrong.txt", ".md")]
    [InlineData("wrong.htm", ".html")]
    [InlineData("wrong.html.backup", ".html")]
    [InlineData("wrong.docm", ".docx")]
    [InlineData("wrong.docx.zip", ".docx")]
    [InlineData("NUL.docx", ".docx")]
    [InlineData("source.db:stream.md", ".md")]
    [InlineData("NUL.md", ".md")]
    [InlineData("COM1.md", ".md")]
    [InlineData("LPT².html", ".html")]
    public async Task InvalidDestinationsCreateNoOutput(string name, string extension)
    {
        using ExportDirectory directory = new();
        string destination = Path.Combine(directory.PathValue, name);
        await Assert.ThrowsAsync<ArgumentException>(() => DocumentExportFileWriter.WriteNewAsync(destination, extension, "Synthetic export"u8.ToArray()));
        Assert.Empty(Directory.GetFileSystemEntries(directory.PathValue));
    }

    /// <summary>The byte limit is checked before creation and valid UTF-8 content is actually written and closed before success returns.</summary>
    [Fact]
    public async Task BoundedWritesReturnOnlyAfterExactBytesAreDurableAndTheHandleIsReleased()
    {
        using ExportDirectory directory = new();
        string tooLarge = Path.Combine(directory.PathValue, "too-large.md");
        await Assert.ThrowsAsync<ArgumentException>(() => DocumentExportFileWriter.WriteNewAsync(tooLarge, ".md", new byte[DocumentExportFileWriter.MaximumBytes + 1]));
        Assert.False(File.Exists(tooLarge));
        string destination = Path.Combine(directory.PathValue, "unicode.html");
        byte[] bytes = Encoding.UTF8.GetBytes("<p>Synthetic Ω 🩺</p>");
        await DocumentExportFileWriter.WriteNewAsync(destination, ".html", bytes);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
        using FileStream exclusive = new(destination, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(bytes.Length, exclusive.Length);
        string boundary = Path.Combine(directory.PathValue, "exact-limit.md");
        await DocumentExportFileWriter.WriteNewAsync(boundary, ".md", new byte[DocumentExportFileWriter.MaximumBytes]);
        Assert.Equal(DocumentExportFileWriter.MaximumBytes, new FileInfo(boundary).Length);
    }

    /// <summary>A real partially written new file survives an injected source I/O failure and is reported as unsuccessful.</summary>
    [Theory]
    [InlineData(".md")]
    [InlineData(".docx")]
    public async Task MidCopyFailurePreservesThePartialFileAndNeverReturnsSuccess(string extension)
    {
        using ExportDirectory directory = new();
        string destination = Path.Combine(directory.PathValue, "partial" + extension);
        using FailingSource source = new();
        DocumentExportWriteException failure = await Assert.ThrowsAsync<DocumentExportWriteException>(() =>
            DocumentExportFileWriter.WriteNewAsync(destination, extension, source, 6));
        Assert.True(failure.FileCreated);
        Assert.IsAssignableFrom<IOException>(failure.InnerException);
        Assert.True(File.Exists(destination));
        Assert.Equal("abc", await File.ReadAllTextAsync(destination));
        Assert.Single(Directory.GetFiles(directory.PathValue));
    }

    /// <summary>Canceling warning review never opens the destination picker or creates an output path.</summary>
    [Fact]
    public async Task CanceledWarningsCannotChooseOrCreateAFile()
    {
        using ExportDirectory directory = new();
        string destination = Path.Combine(directory.PathValue, "canceled.md");
        bool chosen = false;
        bool written = await DocumentExportSaveSequence.WriteApprovedAsync(() => true, () => false,
            () => { chosen = true; return destination; }, path => DocumentExportFileWriter.WriteNewAsync(path, ".md", "Synthetic export"u8.ToArray()));
        Assert.False(written);
        Assert.False(chosen);
        Assert.Empty(Directory.GetFiles(directory.PathValue));
    }

    /// <summary>A lifecycle change after review prevents any file creation, and canceled writes cannot leave an unreported success.</summary>
    [Fact]
    public async Task LifecycleAndPreCanceledWritesCreateNoFile()
    {
        using ExportDirectory directory = new();
        string destination = Path.Combine(directory.PathValue, "blocked.md");
        bool alive = true;
        Assert.False(await DocumentExportSaveSequence.WriteApprovedAsync(() => alive, () => { alive = false; return true; },
            () => throw new Xunit.Sdk.XunitException("A closed owner must not choose a destination."), path => DocumentExportFileWriter.WriteNewAsync(path, ".md", [])));
        using CancellationTokenSource canceled = new();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DocumentExportFileWriter.WriteNewAsync(destination, ".md", "Synthetic export"u8.ToArray(), canceled.Token));
        Assert.False(File.Exists(destination));
    }

    /// <summary>The actual UI option policy includes source notes by default while keeping private progress out in both heading languages.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void NativeOptionsAndWarningsAreExplicitAndLocalized(string language)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        PageStudyDataDto study = new()
        {
            Sources = [new PageSourceDto { Id = Guid.NewGuid(), Title = "Synthetic source", Notes = "Reference note sentinel" }],
            Progress = new StudyProgressDto { Status = "in_progress", Percent = 37, NextReviewDate = new DateOnly(2030, 6, 12) },
        };
        PageDto page = new(Guid.NewGuid(), Guid.NewGuid(), null, "Synthetic note", "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"Synthetic body\"}]}]}", 1, true, DateTimeOffset.UtcNow)
        { StudyDataJson = StudyDataCodec.Serialize(study) };
        DocumentExportResult result = DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml, DocumentExportPolicy.Options(language));
        Assert.Contains("Reference note sentinel", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("2030-06-12", result.Text, StringComparison.Ordinal);
        IReadOnlyList<string> keys = DocumentExportPolicy.WarningKeys(result.WarningCodes, false);
        Assert.Contains("documentExport.warning.progress_omitted", keys);
        Assert.Contains("documentExport.warning.trashed_page", keys);
        LocalizationService text = new(language);
        Assert.All(keys, key => Assert.False(text[key].StartsWith('[')));
        Assert.True(DocumentExportPolicy.Options(language, includeSources: true).IncludeSourceNotes);
        Assert.False(DocumentExportPolicy.Options(language, includeSources: false).IncludeSourceNotes);
        DocumentExportOptions privateOptions = DocumentExportPolicy.Options(language, includeProgress: true);
        DocumentExportResult withPrivate = DocumentExporter.Export(page, DocumentExportFormat.StandaloneHtml, privateOptions);
        Assert.Contains("2030-06-12", withPrivate.Text, StringComparison.Ordinal);
        Assert.Contains("documentExport.privateIncluded", DocumentExportPolicy.WarningKeys(withPrivate.WarningCodes, true));
        Assert.Throws<InvalidDataException>(() => DocumentExportPolicy.WarningKeys(["future_unknown_warning"], false));
        Assert.Throws<ArgumentException>(() => DocumentExportPolicy.Options("auto"));
        Assert.Same(previous, CultureInfo.CurrentCulture);
    }

    /// <summary>Default names retain readable Unicode while rejecting dangerous filename syntax and culture-dependent timestamp formats.</summary>
    [Fact]
    public void DefaultFileNamesAreCleanBoundedAndInvariant()
    {
        DateTimeOffset at = new(2030, 1, 2, 3, 4, 5, TimeSpan.FromHours(2));
        string name = DocumentExportPolicy.DefaultFileName("CON", NativeDocumentExportFormat.Markdown, at, "note");
        Assert.StartsWith("note-CON-20300102-010405-000", name, StringComparison.Ordinal);
        Assert.EndsWith(".md", name, StringComparison.Ordinal);
        string unicode = DocumentExportPolicy.DefaultFileName(" A/B:C?* Ω 🩺 ", NativeDocumentExportFormat.StandaloneHtml, at, "note");
        Assert.DoesNotContain(':', unicode);
        Assert.DoesNotContain('/', unicode);
        Assert.Contains("Ω 🩺", unicode, StringComparison.Ordinal);
        Assert.True(unicode.Length < 200);
    }

    /// <summary>The production native worker adapter produces a real DOCX, preserves private-option choices and owns its binary output.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public async Task PreparedDocxUsesSharedPrivacyAndLocalizedWarnings(string language)
    {
        PageDto page = SyntheticDocxPage();
        PageDto original = page with { };
        PreparedDocumentExport prepared = await Task.Run(() => DocumentExportPolicy.Prepare(page, NativeDocumentExportFormat.Docx,
            DocumentExportPolicy.Options(language)));
        Assert.Equal(".docx", prepared.Extension);
        byte[] firstCopy = prepared.GetBytes(); firstCopy[0] = 0;
        Assert.Equal((byte)'P', prepared.GetBytes()[0]);
        string readable = ReadDocxText(prepared.GetBytes());
        Assert.Contains("Synthetic body Ω 🩺", readable, StringComparison.Ordinal);
        Assert.Contains("Saved answer sentinel", readable, StringComparison.Ordinal);
        Assert.Contains("Reference note sentinel", readable, StringComparison.Ordinal);
        Assert.DoesNotContain("2030-06-12", readable, StringComparison.Ordinal);
        IReadOnlyList<string> warningKeys = DocumentExportPolicy.WarningKeys(prepared.WarningCodes, false);
        foreach (string code in new[] { "docx_layout_simplified", "docx_links_inert", "docx_images_omitted", "question_answer_layout_simplified", "progress_omitted" })
        { Assert.Contains("documentExport.warning." + code, warningKeys); }
        LocalizationService text = new(language);
        Assert.All(warningKeys, key => Assert.False(text[key].StartsWith('[')));
        Assert.False(text[DocumentExportPolicy.TitleKey(NativeDocumentExportFormat.Docx)].StartsWith('['));
        Assert.Contains("*.docx", text[DocumentExportPolicy.FilterKey(NativeDocumentExportFormat.Docx)], StringComparison.Ordinal);
        string xmlError = DocumentExportPolicy.RenderErrorKey(new DocumentExportException("unsupported_xml_character"));
        Assert.Equal("documentExport.xmlUnsupported", xmlError); Assert.False(text[xmlError].StartsWith('['));
        Assert.Equal("documentExport.renderFailed", DocumentExportPolicy.RenderErrorKey(new DocumentExportException("future_error")));
        PreparedDocumentExport redacted = DocumentExportPolicy.Prepare(page, NativeDocumentExportFormat.Docx, DocumentExportPolicy.Options(language, includeSources: false));
        Assert.DoesNotContain("Synthetic source", ReadDocxText(redacted.GetBytes()), StringComparison.Ordinal);
        Assert.DoesNotContain("Reference note sentinel", ReadDocxText(redacted.GetBytes()), StringComparison.Ordinal);
        PreparedDocumentExport publicSources = DocumentExportPolicy.Prepare(page, NativeDocumentExportFormat.Docx, new DocumentExportOptions { Language = language });
        Assert.DoesNotContain("Reference note sentinel", ReadDocxText(publicSources.GetBytes()), StringComparison.Ordinal);
        Assert.All(DocumentExportPolicy.WarningKeys(publicSources.WarningCodes, false), key => Assert.False(text[key].StartsWith('[')));
        PreparedDocumentExport progress = DocumentExportPolicy.Prepare(page, NativeDocumentExportFormat.Docx, DocumentExportPolicy.Options(language, includeProgress: true));
        Assert.Contains("2030-06-12", ReadDocxText(progress.GetBytes()), StringComparison.Ordinal);
        Assert.Contains("documentExport.privateIncluded", DocumentExportPolicy.WarningKeys(progress.WarningCodes, true));
        Assert.Equal(original, page);
    }

    /// <summary>Review cancellation precedes destination selection, and an approved real DOCX is written once without overwriting the same path.</summary>
    [Fact]
    public async Task DocxReviewAndNewFileSequencePreserveExactPackageBytes()
    {
        using ExportDirectory directory = new();
        PreparedDocumentExport prepared = await Task.Run(() => DocumentExportPolicy.Prepare(SyntheticDocxPage(), NativeDocumentExportFormat.Docx,
            DocumentExportPolicy.Options("it", includeSources: false)));
        string name = DocumentExportPolicy.DefaultFileName("Synthetic Ω", NativeDocumentExportFormat.Docx,
            new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero), "note");
        string destination = Path.Combine(directory.PathValue, name);
        bool chosen = false;
        Assert.False(await DocumentExportSaveSequence.WriteApprovedAsync(() => true, () => false,
            () => { chosen = true; return destination; }, path => DocumentExportFileWriter.WriteNewAsync(path, prepared.Extension, prepared.GetBytes())));
        Assert.False(chosen); Assert.Empty(Directory.GetFileSystemEntries(directory.PathValue));
        List<string> order = [];
        Assert.True(await DocumentExportSaveSequence.WriteApprovedAsync(() => true,
            () => { order.Add("review"); Assert.NotEmpty(DocumentExportPolicy.WarningKeys(prepared.WarningCodes, false)); return true; },
            () => { order.Add("choose"); Assert.False(File.Exists(destination)); return destination; },
            path => { order.Add("write"); return DocumentExportFileWriter.WriteNewAsync(path, prepared.Extension, prepared.GetBytes()); }));
        Assert.Equal("review,choose,write", string.Join(',', order));
        byte[] written = await File.ReadAllBytesAsync(destination);
        Assert.Equal(prepared.GetBytes(), written);
        Assert.Contains("Synthetic body Ω 🩺", ReadDocxText(written), StringComparison.Ordinal);
        DocumentExportWriteException refused = await Assert.ThrowsAsync<DocumentExportWriteException>(() =>
            DocumentExportFileWriter.WriteNewAsync(destination, prepared.Extension, "Replacement"u8.ToArray()));
        Assert.False(refused.FileCreated); Assert.Equal(written, await File.ReadAllBytesAsync(destination));
        Assert.Single(Directory.GetFiles(directory.PathValue));
    }

    /// <summary>Unknown native formats and warning codes fail closed, and the binary format cannot be passed to the text-only core enum.</summary>
    [Fact]
    public void UnsupportedNativeChoicesAreRejectedBeforeAnyOutput()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentExportPolicy.Prepare(SyntheticDocxPage(), (NativeDocumentExportFormat)99,
            DocumentExportPolicy.Options("it")));
        Assert.Throws<InvalidDataException>(() => DocumentExportPolicy.WarningKeys(["unknown_docx_warning"], false));
        Assert.Equal("unsupported_format", Assert.Throws<DocumentExportException>(() => DocumentExporter.Export(SyntheticDocxPage(), (DocumentExportFormat)2)).Code);
    }

    private static PageDto SyntheticDocxPage()
    {
        string json = JsonSerializer.Serialize(new
        {
            type = "doc",
            content = new object[]
        {
            new { type = "paragraph", content = new[] { new { type = "text", text = "Synthetic body Ω 🩺", marks = new[] { new { type = "link", attrs = new { href = "https://example.invalid/reading" } } } } } },
            new { type = "questionAnswer", attrs = new { question = "Saved question sentinel", answer = "Saved answer sentinel" } },
            new { type = "image", attrs = new { src = "data:image/png;base64,iVBORw0KGgo=", alt = "Saved image alternative" } },
        }
        });
        return new PageDto(Guid.NewGuid(), Guid.NewGuid(), null, "Synthetic note", json, 1, false, DateTimeOffset.UtcNow)
        {
            StudyDataJson = StudyDataCodec.Serialize(new PageStudyDataDto
            {
                Sources = [new PageSourceDto { Id = Guid.NewGuid(), Title = "Synthetic source", Notes = "Reference note sentinel" }],
                Progress = new StudyProgressDto { Status = "in_progress", Percent = 37, NextReviewDate = new DateOnly(2030, 6, 12) },
            })
        };
    }

    private static string ReadDocxText(byte[] bytes)
    {
        using MemoryStream memory = new(bytes);
        using ZipArchive archive = new(memory, ZipArchiveMode.Read);
        using Stream document = archive.GetEntry("word/document.xml")!.Open();
        using XmlReader reader = XmlReader.Create(document, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8 * 1024 * 1024 });
        XDocument xml = XDocument.Load(reader);
        XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        return string.Join("\n", xml.Descendants(word + "t").Select(element => element.Value));
    }

    private sealed class ExportDirectory : IDisposable
    {
        private readonly string parent = Path.Combine(Path.GetTempPath(), "StudyDesk.Export.Ui.Tests");
        internal string PathValue { get; }
        internal ExportDirectory() { PathValue = Path.Combine(parent, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(PathValue); }
        public void Dispose()
        {
            string path = Path.GetFullPath(PathValue);
            if (!path.StartsWith(Path.GetFullPath(parent) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            { throw new InvalidOperationException("The synthetic export cleanup escaped its owner."); }
            Directory.Delete(path, recursive: true);
        }
    }
    private sealed class FailingSource : Stream
    {
        private bool emitted;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (emitted) { throw new IOException("Synthetic source read failure after a real partial write."); }
            "abc"u8.CopyTo(buffer.Span);
            emitted = true;
            return ValueTask.FromResult(3);
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
