using System.Collections.ObjectModel;
using System.IO;

namespace StudyDesk.Desktop.Export;

/// <summary>Owns one bounded rendered export for the common native warning-review and new-file pipeline.</summary>
internal sealed class PreparedDocumentExport
{
    private readonly byte[] bytes;
    internal PreparedDocumentExport(string expectedExtension, string actualExtension, byte[] content, IReadOnlyList<string> warnings)
    {
        if (actualExtension != expectedExtension) { throw new InvalidDataException("The export extension does not match its format."); }
        if (content.Length > DocumentExportFileWriter.MaximumBytes) { throw new InvalidDataException("The rendered export exceeds its native file limit."); }
        Extension = actualExtension;
        bytes = (byte[])content.Clone();
        WarningCodes = new ReadOnlyCollection<string>(warnings.ToArray());
    }
    internal string Extension { get; }
    internal IReadOnlyList<string> WarningCodes { get; }
    internal byte[] GetBytes() => (byte[])bytes.Clone();
}
