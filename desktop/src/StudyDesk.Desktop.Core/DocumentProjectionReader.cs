using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core;

/// <summary>Reads a bounded raw envelope for readonly projections; it never rewrites a stored document.</summary>
internal static class DocumentProjectionReader
{
    private const int MaximumLegacyBytes = 2 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static JsonDocument Open(string json, CancellationToken cancellationToken, out bool objects)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(json) || json.Length > MaximumLegacyBytes) { throw InvalidDocument(); }
        try
        {
            int bytes = StrictUtf8.GetByteCount(json);
            if (bytes > MaximumLegacyBytes) { throw InvalidDocument(); }
            int version = ReadDocumentHeader(json, cancellationToken);
            objects = version == 3;
            if (objects && bytes > DocumentObjectContract.MaximumDocumentBytes) { throw InvalidDocument(); }
            JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = objects ? 128 : 64 });
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (objects) { DocumentObjectContract.Validate(document.RootElement); }
                cancellationToken.ThrowIfCancellationRequested();
                return document;
            }
            catch { document.Dispose(); throw; }
        }
        catch (EncoderFallbackException) { throw InvalidDocument(); }
    }

    private static int ReadDocumentHeader(string json, CancellationToken cancellationToken)
    {
        byte[] bytes = StrictUtf8.GetBytes(json);
        Utf8JsonReader reader = new(bytes, new JsonReaderOptions { MaxDepth = 128 });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) { throw InvalidDocument(); }
        bool attrsFound = false, versionFound = false, layoutFound = false;
        int version = 1;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.TokenType != JsonTokenType.PropertyName) { throw InvalidDocument(); }
            string name = reader.GetString()!;
            if (!reader.Read()) { throw InvalidDocument(); }
            if (string.Equals(name, "attrs", StringComparison.OrdinalIgnoreCase))
            {
                if (attrsFound) { throw InvalidDocument(); }
                attrsFound = true;
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (reader.TokenType != JsonTokenType.PropertyName) { throw InvalidDocument(); }
                        string attribute = reader.GetString()!;
                        if (!reader.Read()) { throw InvalidDocument(); }
                        if (string.Equals(attribute, "documentFormatVersion", StringComparison.OrdinalIgnoreCase))
                        {
                            if (versionFound || reader.TokenType != JsonTokenType.Number || !reader.TryGetDouble(out double number) || number is not (2 or 3)) { throw InvalidDocument(); }
                            versionFound = true; version = (int)number;
                        }
                        else if (string.Equals(attribute, "layout", StringComparison.OrdinalIgnoreCase))
                        {
                            if (layoutFound) { throw InvalidDocument(); }
                            layoutFound = true;
                        }
                        reader.Skip();
                    }
                }
                else { reader.Skip(); }
            }
            else { reader.Skip(); }
        }
        if (reader.TokenType != JsonTokenType.EndObject || reader.CurrentDepth != 0 || reader.Read() || (layoutFound && !versionFound)) { throw InvalidDocument(); }
        return version;
    }
    private static JsonException InvalidDocument() => new("The projection document is malformed or unsupported.");
}
