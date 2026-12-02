using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using StudyDesk.Desktop.Core.Export;

namespace StudyDesk.Desktop.Core.Tests.Export;

/// <summary>Inspects actual generated ZIP/XML in memory without Office, storage, network or a fake renderer.</summary>
internal static class DocxInspection
{
    internal static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    internal static Dictionary<string, XDocument> Parts(BinaryDocumentExportResult result)
    {
        using MemoryStream bytes = new(result.GetBytes());
        using ZipArchive archive = new(bytes, ZipArchiveMode.Read);
        Dictionary<string, XDocument> parts = new(StringComparer.Ordinal);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            using Stream input = entry.Open();
            using XmlReader xml = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 8 * 1024 * 1024,
            });
            parts.Add(entry.FullName, XDocument.Load(xml, LoadOptions.PreserveWhitespace));
        }
        return parts;
    }
    internal static XDocument Document(BinaryDocumentExportResult result) => Parts(result)["word/document.xml"];
    internal static string Readable(XDocument document) => string.Join("\n", document.Descendants(Word + "p").Select(paragraph =>
        string.Concat(paragraph.Descendants().Select(element => element.Name == Word + "t" ? element.Value
            : element.Name == Word + "tab" ? "\t" : element.Name == Word + "br" ? "\n" : ""))));
}
