using System.Text;

namespace StudyDesk.Contracts;

/// <summary>Decodes measured SQLite TEXT bytes without converting databases or weakening logical UTF-8 limits.</summary>
public sealed class SqliteTextEncoding
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly Encoding decoder;
    private readonly int asciiWidth;

    private SqliteTextEncoding(string name, Encoding decoder, int asciiWidth)
    {
        Name = name;
        this.decoder = decoder;
        this.asciiWidth = asciiWidth;
    }

    /// <summary>Gets the exact supported name returned by PRAGMA encoding.</summary>
    public string Name { get; }

    /// <summary>Accepts only SQLite's explicit UTF-8, UTF-16le or UTF-16be database encoding names.</summary>
    public static SqliteTextEncoding FromName(string name) => name switch
    {
        "UTF-8" => new(name, StrictUtf8, 1),
        "UTF-16le" => new(name, new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true), 2),
        "UTF-16be" => new(name, new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true), 2),
        _ => throw Invalid(),
    };

    /// <summary>Bounds physical bytes before allocation while preserving a later logical UTF-8 byte check.</summary>
    public int MaximumPhysicalBytes(int maximumUtf8Bytes)
    {
        if (maximumUtf8Bytes < 0) { throw Invalid(); }
        try { return checked(asciiWidth * maximumUtf8Bytes); }
        catch (OverflowException) { throw Invalid(); }
    }

    /// <summary>Returns the exact physical byte length of a fixed number of ASCII characters.</summary>
    public int AsciiPhysicalBytes(int characters) => MaximumPhysicalBytes(characters);

    /// <summary>Checks physical size, decodes strictly without stripping BOMs, then enforces the logical UTF-8 byte limit.</summary>
    public string Decode(ReadOnlySpan<byte> bytes, int maximumUtf8Bytes)
    {
        if (bytes.Length > MaximumPhysicalBytes(maximumUtf8Bytes)) { throw Invalid(); }
        try
        {
            string text = decoder.GetString(bytes);
            if (StrictUtf8.GetByteCount(text) > maximumUtf8Bytes) { throw Invalid(); }
            return text;
        }
        catch (DecoderFallbackException) { throw Invalid(); }
        catch (EncoderFallbackException) { throw Invalid(); }
    }

    private static InvalidDataException Invalid() => new("SQLite text encoding or byte bounds are invalid.");
}
