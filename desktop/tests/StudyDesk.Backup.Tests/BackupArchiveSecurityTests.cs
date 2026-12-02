using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace StudyDesk.Backup.Tests;

/// <summary>Verifies hostile ZIP metadata and integrity-consistent corrupt SQLite never become an activated profile.</summary>
public sealed partial class BackupEngineTests
{
    /// <summary>Verifies forbidden paths and case aliases cannot create files outside the inert allowlist.</summary>
    [Theory]
    [InlineData("../outside-sentinel.txt")]
    [InlineData("snapshots/../workspace.sqlite3")]
    [InlineData("snapshots/workspace.snapshot.sqlite3:stream")]
    [InlineData("snapshots/WORKSPACE.snapshot.sqlite3")]
    public async Task ArchiveTraversalAdsAndAliasesAreRejected(string path)
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        RewriteArchive(fixture.Archive, files => files.Add(path, "Unexpected inert payload."u8.ToArray()));
        Assert.Throws<BackupException>(() => RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction));
        Assert.False(Directory.Exists(fixture.Extraction));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies a validly checksummed archive with an unsupported manifest is still refused.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FutureAndDuplicateManifestFieldsAreRejected(bool duplicate)
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        RewriteArchive(fixture.Archive, files =>
        {
            string json = Encoding.UTF8.GetString(files[BackupLimits.ManifestName]);
            files[BackupLimits.ManifestName] = Encoding.UTF8.GetBytes(json.Replace("\"formatVersion\":1,",
                duplicate ? "\"formatVersion\":1,\"formatVersion\":1," : "\"formatVersion\":2,", StringComparison.Ordinal));
        });
        Assert.Throws<BackupException>(() => BackupArchive.Verify(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies recomputed ZIP checksums cannot hide payload bytes that differ from the manifest SHA.</summary>
    [Fact]
    public async Task PayloadDigestTamperingIsRejectedBeforeExtractionPublication()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        RewriteArchive(fixture.Archive, files => files[fixture.RecoveryRelative][^2] ^= 1);
        Assert.Throws<BackupException>(() => RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction));
        Assert.False(Directory.Exists(fixture.Extraction));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies even a forged matching SHA and CRC do not make a corrupt database pass closed-copy SQLite validation.</summary>
    [Fact]
    public async Task MatchingIntegrityMetadataDoesNotAuthorizeCorruptSqlite()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        RewriteArchive(fixture.Archive, files =>
        {
            files[BackupLimits.Workspace] = "Corrupt SQLite with recomputed public integrity checksums."u8.ToArray();
            JsonNode manifest = JsonNode.Parse(files[BackupLimits.ManifestName])!;
            foreach (JsonNode? entry in manifest["files"]!.AsArray())
            {
                if (entry!["path"]!.GetValue<string>() != BackupLimits.Workspace) { continue; }
                entry["length"] = files[BackupLimits.Workspace].LongLength;
                entry["sha256"] = Convert.ToHexString(SHA256.HashData(files[BackupLimits.Workspace]));
            }
            files[BackupLimits.ManifestName] = Encoding.UTF8.GetBytes(manifest.ToJsonString());
        });
        BackupException error = Assert.Throws<BackupException>(() => RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction));
        Assert.Equal("sqlite_invalid", error.Code);
        Assert.False(Directory.Exists(fixture.Extraction));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies the actual CRC is checked even when local and central headers agree on the same wrong value.</summary>
    [Fact]
    public async Task IncorrectZipCrcIsRejectedIndependentlyOfManifestSha()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        byte[] zip = File.ReadAllBytes(fixture.Archive);
        int central = CentralRecords(zip).Single(offset => EntryName(zip, offset) == BackupLimits.ManifestName);
        int local = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(central + 42));
        uint wrong = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(central + 16)) ^ 1;
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(central + 16), wrong);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(local + 14), wrong);
        File.WriteAllBytes(fixture.Archive, zip);
        Assert.Throws<BackupException>(() => BackupArchive.Verify(fixture.Archive));
    }

    /// <summary>Verifies DEFLATE is rejected based on the stored method even if declared compressed and expanded lengths are equal.</summary>
    [Fact]
    public async Task DeflateWithEqualMetadataLengthsIsNeverAcceptedAsStored()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        RewriteArchive(fixture.Archive, _ => { }, deflatedEntry: BackupLimits.ManifestName);
        byte[] zip = File.ReadAllBytes(fixture.Archive);
        int central = CentralRecords(zip).Single(offset => EntryName(zip, offset) == BackupLimits.ManifestName);
        int local = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(central + 42));
        uint compressed = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(central + 20));
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(central + 24), compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(local + 22), compressed);
        File.WriteAllBytes(fixture.Archive, zip);
        using (ZipArchive metadata = ZipFile.OpenRead(fixture.Archive))
        { Assert.Equal(metadata.GetEntry(BackupLimits.ManifestName)!.Length, metadata.GetEntry(BackupLimits.ManifestName)!.CompressedLength); }
        AssertRejected(() => BackupArchive.Verify(fixture.Archive));
    }

    /// <summary>Verifies unnecessary ZIP64 extra fields are refused in local and central headers while 32-bit sizes remain ordinary.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Zip64ExtraMetadataIsRejectedInEitherLocation(bool local)
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        byte[] zip = File.ReadAllBytes(fixture.Archive);
        List<int> records = CentralRecords(zip);
        int central = records[^1];
        int end = EndRecord(zip);
        int localOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(central + 42));
        int insert = local ? localOffset + 30 + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(localOffset + 26))
            : central + 46 + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(central + 28));
        byte[] patched = new byte[zip.Length + 4];
        zip.AsSpan(0, insert).CopyTo(patched);
        new byte[] { 1, 0, 0, 0 }.CopyTo(patched, insert);
        zip.AsSpan(insert).CopyTo(patched.AsSpan(insert + 4));
        if (local)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(localOffset + 28), 4);
            uint original = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end + 16));
            BinaryPrimitives.WriteUInt32LittleEndian(patched.AsSpan(end + 4 + 16), original + 4);
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(central + 30), 4);
            uint original = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end + 12));
            BinaryPrimitives.WriteUInt32LittleEndian(patched.AsSpan(end + 4 + 12), original + 4);
        }
        File.WriteAllBytes(fixture.Archive, patched);
        AssertRejected(() => BackupArchive.Verify(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies an archive symlink attribute cannot introduce a link into the inert extraction.</summary>
    [Fact]
    public async Task ArchiveSymlinkAttributesAreRejected()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        using (ZipArchive archive = ZipFile.Open(fixture.Archive, ZipArchiveMode.Update))
        { archive.GetEntry(BackupLimits.Workspace)!.ExternalAttributes = unchecked((int)0xa1ff0000); }
        Assert.Throws<BackupException>(() => BackupArchive.Verify(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies oversized advertised database bytes fail before allocation or extraction, with a tiny actual ZIP.</summary>
    [Fact]
    public async Task AdvertisedDatabaseOversizeIsRejectedWithoutGigabyteFixture()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        byte[] zip = File.ReadAllBytes(fixture.Archive);
        int central = CentralRecords(zip).Single(offset => EntryName(zip, offset) == BackupLimits.Workspace);
        int local = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(central + 42));
        uint size = (uint)(BackupLimits.Database + 1);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(central + 24), size);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(local + 22), size);
        File.WriteAllBytes(fixture.Archive, zip);
        Assert.Throws<BackupException>(() => BackupArchive.Verify(fixture.Archive));
        Assert.True(new FileInfo(fixture.Archive).Length < 1024 * 1024);
    }

    /// <summary>Verifies the format's entry-count cap is enforced before metadata can expand a recovery inventory.</summary>
    [Fact]
    public void ExcessiveEntryCountIsRejected()
    {
        using var fixture = new BackupFixture();
        using (ZipArchive archive = ZipFile.Open(fixture.Archive, ZipArchiveMode.Create))
        {
            for (int index = 0; index <= BackupLimits.Entries; index++)
            { using Stream output = archive.CreateEntry("entry-" + index, CompressionLevel.NoCompression).Open(); output.WriteByte(1); }
        }
        Assert.Throws<BackupException>(() => BackupArchive.Verify(fixture.Archive));
        fixture.AssertSentinel();
    }

    private static void RewriteArchive(string path, Action<Dictionary<string, byte[]>> modify, string? deflatedEntry = null)
    {
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        using (ZipArchive archive = ZipFile.OpenRead(path))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                using Stream input = entry.Open();
                using MemoryStream bytes = new();
                input.CopyTo(bytes);
                files.Add(entry.FullName, bytes.ToArray());
            }
        }
        modify(files);
        string temporary = path + ".fixture";
        using (ZipArchive archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
        {
            foreach ((string name, byte[] bytes) in files)
            { using Stream output = archive.CreateEntry(name, name == deflatedEntry ? CompressionLevel.Optimal : CompressionLevel.NoCompression).Open(); output.Write(bytes); }
        }
        File.Move(temporary, path, overwrite: true);
    }

    private static List<int> CentralRecords(byte[] zip)
    {
        int end = EndRecord(zip);
        int cursor = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end + 16));
        List<int> records = [];
        while (cursor < end)
        {
            Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(cursor)));
            records.Add(cursor);
            cursor += 46 + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(cursor + 28))
                + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(cursor + 30)) + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(cursor + 32));
        }
        return records;
    }
    private static int EndRecord(byte[] zip)
    {
        for (int offset = zip.Length - 22; offset >= 0; offset--)
        { if (BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(offset)) == 0x06054b50) { return offset; } }
        throw new InvalidDataException("The synthetic archive has no end record.");
    }
    private static string EntryName(byte[] zip, int central) => Encoding.UTF8.GetString(zip, central + 46,
        BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(central + 28)));
    private static void AssertRejected(Action action)
    {
        Exception? error = Record.Exception(action);
        Assert.True(error is BackupException or StudyDesk.Maintenance.MaintenanceException or InvalidDataException);
    }
}
