using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace StudyDesk.Maintenance;

/// <summary>Reads actual bounded DEFLATE output rather than accepting ZipArchiveEntry's metadata-length truncation.</summary>
internal sealed class RawZipPayloads
{
    private sealed record Entry(string Name, ushort Flags, ushort Method, uint Crc, long CompressedLength, long Length, long Offset, long DataOffset, long EndOffset, bool UnsupportedStoredExtra);
    private readonly FileStream _source;
    private readonly IReadOnlyDictionary<string, Entry> _entries;
    private RawZipPayloads(FileStream source, IReadOnlyDictionary<string, Entry> entries) { _source = source; _entries = entries; }

    /// <summary>Accepts a single-disk bounded ZIP with stored or DEFLATE file records and no unaccounted local data.</summary>
    internal static RawZipPayloads Read(FileStream source, ZipArchive archive)
    {
        int tailLength = (int)Math.Min(source.Length, 65557);
        byte[] tail = new byte[tailLength];
        source.Position = source.Length - tailLength;
        source.ReadExactly(tail);
        int end = -1;
        for (int offset = tail.Length - 22; offset >= 0; offset--)
        {
            if (U32(tail, offset) == 0x06054b50 && offset + 22 + U16(tail, offset + 20) == tail.Length) { end = offset; break; }
        }
        if (end < 0 || U16(tail, end + 4) != 0 || U16(tail, end + 6) != 0
            || U16(tail, end + 8) != U16(tail, end + 10) || U16(tail, end + 10) != archive.Entries.Count) { throw Invalid(); }
        long centralSize = U32(tail, end + 12);
        long centralOffset = U32(tail, end + 16);
        long endOffset = source.Length - tailLength + end;
        if (centralSize > 16 * 1024 * 1024 || centralOffset + centralSize != endOffset) { throw Invalid(); }
        source.Position = centralOffset;
        byte[] central = new byte[(int)centralSize];
        source.ReadExactly(central);
        List<Entry> entries = [];
        int cursor = 0;
        foreach (ZipArchiveEntry declared in archive.Entries)
        {
            if (cursor + 46 > central.Length || U32(central, cursor) != 0x02014b50) { throw Invalid(); }
            ushort flags = U16(central, cursor + 8);
            ushort method = U16(central, cursor + 10);
            uint crc = U32(central, cursor + 16);
            long compressed = U32(central, cursor + 20);
            long length = U32(central, cursor + 24);
            int nameLength = U16(central, cursor + 28);
            int extraLength = U16(central, cursor + 30);
            int commentLength = U16(central, cursor + 32);
            long localOffset = U32(central, cursor + 42);
            int recordLength = 46 + nameLength + extraLength + commentLength;
            if (cursor + recordLength > central.Length || U16(central, cursor + 34) != 0 || (flags & ~0x080e) != 0
                || method is not (0 or 8) || compressed > MaintenanceFileSystem.MaximumFileBytes + 1024 * 1024
                || length != declared.Length || compressed != declared.CompressedLength || localOffset >= centralOffset
                || length is < 1 or > MaintenanceFileSystem.MaximumFileBytes) { throw Invalid(); }
            string name = new UTF8Encoding(false, true).GetString(central, cursor + 46, nameLength);
            if (name != declared.FullName) { throw Invalid(); }
            entries.Add(new Entry(name, flags, method, crc, compressed, length, localOffset, 0, 0, HasZip64OrMalformedExtra(central.AsSpan(cursor + 46 + nameLength, extraLength))));
            cursor += recordLength;
        }
        if (cursor != central.Length) { throw Invalid(); }
        Dictionary<string, Entry> result = new(StringComparer.Ordinal);
        long expectedOffset = 0;
        long metadataBytes = centralSize + tailLength;
        foreach (Entry entry in entries.OrderBy(entry => entry.Offset))
        {
            if (entry.Offset != expectedOffset || entry.Offset + 30 > centralOffset) { throw Invalid(); }
            source.Position = entry.Offset;
            byte[] header = new byte[30];
            source.ReadExactly(header);
            int nameLength = U16(header, 26);
            int extraLength = U16(header, 28);
            long dataOffset = entry.Offset + 30 + nameLength + extraLength;
            long dataEnd = dataOffset + entry.CompressedLength;
            if (U32(header, 0) != 0x04034b50 || U16(header, 6) != entry.Flags || U16(header, 8) != entry.Method
                || dataEnd > centralOffset || nameLength is < 1 or > 512) { throw Invalid(); }
            byte[] name = new byte[nameLength];
            source.ReadExactly(name);
            if (new UTF8Encoding(false, true).GetString(name) != entry.Name) { throw Invalid(); }
            byte[] localExtra = new byte[extraLength];
            source.ReadExactly(localExtra);
            bool unsupportedStoredExtra = entry.UnsupportedStoredExtra || HasZip64OrMalformedExtra(localExtra);
            if ((entry.Flags & 8) == 0)
            {
                if (U32(header, 14) != entry.Crc || U32(header, 18) != entry.CompressedLength || U32(header, 22) != entry.Length) { throw Invalid(); }
            }
            else
            {
                source.Position = dataEnd;
                byte[] descriptor = new byte[16];
                if (dataEnd + 12 > centralOffset) { throw Invalid(); }
                source.ReadExactly(descriptor.AsSpan(0, (int)Math.Min(16, centralOffset - dataEnd)));
                int start = U32(descriptor, 0) == 0x08074b50 ? 4 : 0;
                if (dataEnd + 12 + start > centralOffset || U32(descriptor, start) != entry.Crc
                    || U32(descriptor, start + 4) != entry.CompressedLength || U32(descriptor, start + 8) != entry.Length) { throw Invalid(); }
                dataEnd += 12 + start;
            }
            if (entry.Method == 0 && entry.Length != entry.CompressedLength) { throw Invalid(); }
            if ((metadataBytes += 30 + nameLength + extraLength + ((entry.Flags & 8) != 0 ? 16 : 0)) > 16 * 1024 * 1024) { throw Invalid(); }
            expectedOffset = dataEnd;
            result.Add(entry.Name, entry with { DataOffset = dataOffset, EndOffset = dataEnd, UnsupportedStoredExtra = unsupportedStoredExtra });
        }
        if (expectedOffset != centralOffset) { throw Invalid(); }
        return new RawZipPayloads(source, result);
    }

    /// <summary>Requires actual STORED methods and rejects ZIP64 or malformed extra metadata for the backup profile only.</summary>
    internal void RequireStored()
    {
        if (_entries.Values.Any(entry => entry.Method != 0 || entry.UnsupportedStoredExtra)) { throw Invalid(); }
    }

    /// <summary>Returns the central checksum already cross-checked against the local header or descriptor.</summary>
    internal uint Crc32(string name) => _entries[name].Crc;

    /// <summary>Recognizes ZIP64 or malformed extra metadata without changing the updater's existing extra-field policy.</summary>
    private static bool HasZip64OrMalformedExtra(ReadOnlySpan<byte> extra)
    {
        int offset = 0;
        while (offset < extra.Length)
        {
            if (extra.Length - offset < 4) { return true; }
            ushort kind = BinaryPrimitives.ReadUInt16LittleEndian(extra[offset..]);
            int length = BinaryPrimitives.ReadUInt16LittleEndian(extra[(offset + 2)..]);
            if (kind == 1 || length > extra.Length - offset - 4) { return true; }
            offset += 4 + length;
        }
        return false;
    }

    /// <summary>Exposes all actual decoded bytes within the central-directory compressed boundary without metadata-length truncation.</summary>
    internal Stream Open(string name)
    {
        Entry entry = _entries[name];
        _source.Position = entry.DataOffset;
        Stream bounded = new CompressedSlice(_source, entry.CompressedLength);
        return entry.Method == 8 ? new DeflateStream(bounded, CompressionMode.Decompress, leaveOpen: false) : bounded;
    }

    private static ushort U16(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));
    private static uint U32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
    private static MaintenanceException Invalid() => new("bundle_invalid", "The ZIP record structure is unsupported or inconsistent.");

    /// <summary>Restricts decoder input to one authenticated archive entry while leaving the owned bundle handle open.</summary>
    private sealed class CompressedSlice(FileStream source, long remaining) : Stream
    {
        private long _remaining = remaining;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (_remaining == 0) { return 0; }
            int count = source.Read(buffer[..(int)Math.Min(buffer.Length, _remaining)]);
            if (count == 0) { throw new InvalidDataException("A compressed ZIP entry ended prematurely."); }
            _remaining -= count;
            return count;
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
