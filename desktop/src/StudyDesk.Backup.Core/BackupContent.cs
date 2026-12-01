using System.Security.Cryptography;

namespace StudyDesk.Backup;

/// <summary>Checks actual bounded stream bytes and the ZIP CRC alongside the stronger manifest SHA-256 digest.</summary>
internal static class BackupContent
{
    private static readonly uint[] CrcTable = CreateTable();
    internal static (long Length, string Sha256, uint Crc32) Copy(Stream input, Stream? output, long maximum, CancellationToken cancellationToken)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[65536];
        long length = 0;
        uint crc = uint.MaxValue;
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((length += count) > maximum) { throw new BackupException("limit_exceeded", "Actual backup payload bytes exceed the format limit."); }
            hash.AppendData(buffer, 0, count);
            for (int index = 0; index < count; index++) { crc = CrcTable[(crc ^ buffer[index]) & 255] ^ (crc >> 8); }
            output?.Write(buffer, 0, count);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return (length, Convert.ToHexString(hash.GetHashAndReset()), crc ^ uint.MaxValue);
    }

    private static uint[] CreateTable()
    {
        uint[] table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            uint value = index;
            for (int bit = 0; bit < 8; bit++) { value = (value & 1) == 1 ? 0xedb88320u ^ (value >> 1) : value >> 1; }
            table[index] = value;
        }
        return table;
    }
}
