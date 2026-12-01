using System.Buffers.Binary;
using System.IO.Compression;
using Xunit;

namespace StudyDesk.Maintenance.Tests;

/// <summary>Checks the backup-specific profile without weakening the updater's existing ZIP policy.</summary>
public sealed class BackupHelperRegressionTests
{
    /// <summary>Verifies the new profile accepts an actual stored method.</summary>
    [Fact]
    public void StoredProfileAcceptsStoredPayloads()
    {
        using var files = new InstallationFiles();
        string path = CreateZip(files, CompressionLevel.NoCompression);
        using FileStream input = File.OpenRead(path);
        using ZipArchive archive = new(input, ZipArchiveMode.Read, leaveOpen: true);
        RawZipPayloads raw = RawZipPayloads.Read(input, archive);
        raw.RequireStored();
        using Stream content = raw.Open("payload.bin");
        using MemoryStream bytes = new();
        content.CopyTo(bytes);
        Assert.Equal("Synthetic helper payload."u8.ToArray(), bytes.ToArray());
    }

    /// <summary>Verifies equal compressed and declared lengths cannot disguise DEFLATE as a stored method.</summary>
    [Fact]
    public void StoredProfileRejectsDeflateEvenWhenDeclaredLengthsAreEqual()
    {
        using var files = new InstallationFiles();
        string path = CreateZip(files, CompressionLevel.Optimal);
        byte[] zip = File.ReadAllBytes(path);
        int central = Find(zip, 0x02014b50);
        uint compressed = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(central + 20));
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(central + 24), compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(22), compressed);
        File.WriteAllBytes(path, zip);
        using FileStream input = File.OpenRead(path);
        using ZipArchive archive = new(input, ZipArchiveMode.Read, leaveOpen: true);
        Assert.Equal(archive.Entries[0].Length, archive.Entries[0].CompressedLength);
        RawZipPayloads raw = RawZipPayloads.Read(input, archive);
        Assert.Throws<MaintenanceException>(raw.RequireStored);
    }

    /// <summary>Verifies ZIP64 extra fields are rejected even with ordinary 32-bit sizes, in either header location.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StoredProfileRejectsZip64ExtraWithoutChangingGenericReaderPolicy(bool local)
    {
        using var files = new InstallationFiles();
        string path = CreateZip(files, CompressionLevel.NoCompression);
        byte[] zip = File.ReadAllBytes(path);
        int central = Find(zip, 0x02014b50);
        int end = Find(zip, 0x06054b50);
        int insert = local ? 30 + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(26))
            : central + 46 + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(central + 28));
        byte[] patched = new byte[zip.Length + 4];
        zip.AsSpan(0, insert).CopyTo(patched);
        new byte[] { 1, 0, 0, 0 }.CopyTo(patched, insert);
        zip.AsSpan(insert).CopyTo(patched.AsSpan(insert + 4));
        if (local)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(28), 4);
            BinaryPrimitives.WriteUInt32LittleEndian(patched.AsSpan(end + 4 + 16), (uint)(central + 4));
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(central + 30), 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(patched.AsSpan(end + 4 + 12));
            BinaryPrimitives.WriteUInt32LittleEndian(patched.AsSpan(end + 4 + 12), size + 4);
        }
        File.WriteAllBytes(path, patched);
        using FileStream input = File.OpenRead(path);
        using ZipArchive archive = new(input, ZipArchiveMode.Read, leaveOpen: true);
        RawZipPayloads raw = RawZipPayloads.Read(input, archive);
        Assert.Throws<MaintenanceException>(raw.RequireStored);
    }

    /// <summary>Verifies a small explicit cleanup hash cap fails without deletion and a sufficient bounded cap removes only the owned file.</summary>
    [Fact]
    public void ExplicitCleanupLimitIsEnforcedBeforeOwnedRemoval()
    {
        using var files = new InstallationFiles();
        const string relative = "owned-backup-fixture.bin";
        File.WriteAllBytes(Path.Combine(files.Root, relative), new byte[32]);
        VerifiedFile file = MaintenanceFileSystem.ReadFile(files.Root, relative, CancellationToken.None);
        Assert.Throws<InvalidDataException>(() => MaintenanceFileSystem.DeleteVerified(files.Root, file, 8, CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(files.Root, relative)));
        MaintenanceFileSystem.DeleteVerified(files.Root, file, 32, CancellationToken.None);
        Assert.False(File.Exists(Path.Combine(files.Root, relative)));
        Assert.True(files.DataSentinelUnchanged());
    }

    private static string CreateZip(InstallationFiles files, CompressionLevel compression)
    {
        string path = Path.Combine(files.Owner, "helper.zip");
        using ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using Stream output = archive.CreateEntry("payload.bin", compression).Open();
        output.Write("Synthetic helper payload."u8);
        return path;
    }
    private static int Find(byte[] bytes, uint signature)
    {
        for (int offset = 0; offset <= bytes.Length - 4; offset++)
        { if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset)) == signature) { return offset; } }
        throw new InvalidDataException("The inert ZIP fixture is missing its expected record.");
    }
}
