using System.Collections.ObjectModel;
using System.Globalization;
using System.IO.Compression;
using System.Xml;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core.Export;

/// <summary>Owns an offline binary exchange document; callers receive independent copies of its bytes.</summary>
public sealed class BinaryDocumentExportResult
{
    private readonly byte[] bytes;
    internal BinaryDocumentExportResult(byte[] bytes, IEnumerable<string> warnings)
    {
        this.bytes = (byte[])bytes.Clone();
        WarningCodes = new ReadOnlyCollection<string>(warnings.Order(StringComparer.Ordinal).ToArray());
    }
    /// <summary>Gets the suggested file extension.</summary>
    public string Extension { get; } = ".docx";
    /// <summary>Gets the standard non-macro WordprocessingML document media type.</summary>
    public string MediaType { get; } = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    /// <summary>Gets explicit fidelity and privacy warnings for the localized caller.</summary>
    public IReadOnlyList<string> WarningCodes { get; }
    /// <summary>Returns an independent copy; this object never exposes its owned byte array.</summary>
    public byte[] GetBytes() => (byte[])bytes.Clone();
}

/// <summary>Creates a bounded static DOCX package using BCL XML and ZIP writers, without file, network or process access.</summary>
public static class DocxExporter
{
    /// <summary>Exports readable WordprocessingML. Native JSON remains necessary for fidelity-preserving exchange or backup.</summary>
    /// <remarks>Layout depends on the consumer. Images are represented by explicit text, links are inert, and source notes require IncludeSourceNotes.</remarks>
    public static BinaryDocumentExportResult Export(PageDto page, DocumentExportOptions? options = null, CancellationToken cancellationToken = default)
        => DocumentExporter.Prepare(page, options, (document, study, settings, warnings) =>
        {
            warnings.Add("docx_layout_simplified");
            try
            {
                return new BinaryDocumentExportResult(new DocxRenderer(new ExportLabels(settings.Language), warnings, cancellationToken)
                    .Render(page, document, study, settings), warnings);
            }
            catch (XmlException) { throw new DocumentExportException("unsupported_xml_character"); }
        }, cancellationToken);
}

/// <summary>Writes only fixed package parts and relationships; no untrusted part names, external targets or active content can be supplied.</summary>
internal sealed class DocxPackage(CancellationToken cancellationToken)
{
    internal const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const string ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private readonly List<(string Name, byte[] Bytes)> parts = [];
    private int expandedBytes;

    internal void AddXml(string name, Action<XmlWriter> write)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using DocxBoundedStream buffer = new(ExportText.MaximumOutputBytes - expandedBytes, cancellationToken);
        using (XmlWriter writer = XmlWriter.Create(buffer, new XmlWriterSettings
        {
            Encoding = ExportText.StrictUtf8,
            CheckCharacters = true,
            CloseOutput = false,
            NewLineHandling = NewLineHandling.None,
        }))
        {
            writer.WriteStartDocument();
            write(writer);
            writer.WriteEndDocument();
        }
        expandedBytes += checked((int)buffer.Length);
        parts.Add((name, buffer.ToArray()));
    }

    internal byte[] Finish()
    {
        AddXml("[Content_Types].xml", writer =>
        {
            writer.WriteStartElement("Types", ContentTypes);
            Content("Default", "Extension", "rels", "application/vnd.openxmlformats-package.relationships+xml");
            Content("Default", "Extension", "xml", "application/xml");
            Content("Override", "PartName", "/word/document.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml");
            Content("Override", "PartName", "/word/styles.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml");
            Content("Override", "PartName", "/word/numbering.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml");
            writer.WriteEndElement();
            void Content(string tag, string key, string value, string type)
            {
                writer.WriteStartElement(tag, ContentTypes); writer.WriteAttributeString(key, value);
                writer.WriteAttributeString("ContentType", type); writer.WriteEndElement();
            }
        });
        AddXml("_rels/.rels", writer => Relations(writer, ("rIdDocument", "officeDocument", "word/document.xml")));
        AddXml("word/_rels/document.xml.rels", writer => Relations(writer,
            ("rIdStyles", "styles", "styles.xml"), ("rIdNumbering", "numbering", "numbering.xml")));
        using DocxBoundedStream archiveBytes = new(ExportText.MaximumOutputBytes, cancellationToken);
        using (ZipArchive archive = new(archiveBytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] bytes) in parts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using Stream output = entry.Open();
                output.Write(bytes);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return archiveBytes.ToArray();
    }

    private static void Relations(XmlWriter writer, params (string Id, string Kind, string Target)[] relationships)
    {
        writer.WriteStartElement("Relationships", Relationships);
        foreach ((string id, string kind, string target) in relationships)
        {
            writer.WriteStartElement("Relationship", Relationships); writer.WriteAttributeString("Id", id);
            writer.WriteAttributeString("Type", OfficeRelationships + kind); writer.WriteAttributeString("Target", target); writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    internal static void Start(XmlWriter writer, string name) => writer.WriteStartElement("w", name, Word);
    internal static void Attribute(XmlWriter writer, string name, string value) => writer.WriteAttributeString("w", name, Word, value);
    internal static void Value(XmlWriter writer, string name, string value)
    {
        Start(writer, name); Attribute(writer, "val", value); writer.WriteEndElement();
    }
    internal static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Bounds both expanded XML and the final ZIP, including ZIP headers and central directory, before any write grows the stream.</summary>
internal sealed class DocxBoundedStream(int limit, CancellationToken cancellationToken) : MemoryStream
{
    private void Check(int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (count < 0 || Position > limit - (long)count) { throw new DocumentExportException("limit_exceeded"); }
    }
    public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
    public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
    public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }
    public override void SetLength(long value)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (value > limit) { throw new DocumentExportException("limit_exceeded"); }
        base.SetLength(value);
    }
}
