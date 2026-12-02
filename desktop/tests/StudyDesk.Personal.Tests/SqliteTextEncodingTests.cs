using System.Text;
using StudyDesk.Contracts;
using Xunit;

namespace StudyDesk.Personal.Tests;

/// <summary>Checks the shared BCL text policy independently of SQLite, including logical limits and strict malformed-byte rejection.</summary>
public sealed class SqliteTextEncodingTests
{
    /// <summary>Supported names preserve Unicode scalars and expose exact physical ASCII widths.</summary>
    [Theory]
    [InlineData("UTF-8", 1)]
    [InlineData("UTF-16le", 2)]
    [InlineData("UTF-16be", 2)]
    public void SupportedEncodingPreservesAstralTextAndPhysicalBounds(string name, int width)
    {
        SqliteTextEncoding policy = SqliteTextEncoding.FromName(name);
        const string text = "AéΩ🩺";
        byte[] bytes = Encoder(name).GetBytes(text);
        Assert.Equal(name, policy.Name);
        Assert.Equal(36 * width, policy.AsciiPhysicalBytes(36));
        Assert.Equal(33 * width, policy.AsciiPhysicalBytes(33));
        Assert.Equal(128 * 1024 * width, policy.MaximumPhysicalBytes(128 * 1024));
        Assert.Equal(text, policy.Decode(bytes, Encoding.UTF8.GetByteCount(text)));
        Assert.Equal("", policy.Decode([], 0));
    }

    /// <summary>A BOM remains actual decoded data and consumes its UTF-8 byte budget rather than being stripped.</summary>
    [Theory]
    [InlineData("UTF-8")]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public void BomIsNeverSilentlyRemoved(string name)
    {
        SqliteTextEncoding policy = SqliteTextEncoding.FromName(name);
        byte[] bytes = Encoder(name).GetBytes("\uFEFFA");
        Assert.Equal("\uFEFFA", policy.Decode(bytes, 4));
        Assert.Throws<InvalidDataException>(() => policy.Decode(bytes, 3));
    }

    /// <summary>Physical headroom for UTF-16 cannot authorize text above the unchanged logical UTF-8 byte limit.</summary>
    [Theory]
    [InlineData("UTF-8")]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public void LogicalUtf8LimitRemainsMandatoryAfterStrictDecoding(string name)
    {
        SqliteTextEncoding policy = SqliteTextEncoding.FromName(name);
        byte[] bytes = Encoder(name).GetBytes("éé");
        Assert.Equal("éé", policy.Decode(bytes, 4));
        Assert.Throws<InvalidDataException>(() => policy.Decode(bytes, 3));
        Assert.Throws<InvalidDataException>(() => policy.Decode(new byte[policy.MaximumPhysicalBytes(2) + 1], 2));
    }

    /// <summary>Malformed UTF-8, unpaired UTF-16 surrogates and odd UTF-16 byte counts have no replacement fallback.</summary>
    [Theory]
    [InlineData("UTF-8", "FF")]
    [InlineData("UTF-8", "C0AF")]
    [InlineData("UTF-16le", "00D8")]
    [InlineData("UTF-16le", "00DC")]
    [InlineData("UTF-16le", "41")]
    [InlineData("UTF-16be", "D800")]
    [InlineData("UTF-16be", "DC00")]
    [InlineData("UTF-16be", "41")]
    public void InvalidBytesFailWithContentFreeError(string name, string hex)
    {
        SqliteTextEncoding policy = SqliteTextEncoding.FromName(name);
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => policy.Decode(Convert.FromHexString(hex), 128));
        Assert.Equal("SQLite text encoding or byte bounds are invalid.", error.Message);
        Assert.Null(error.InnerException);
    }

    /// <summary>Unsupported or ambiguous encoding names are not guessed from bytes or machine defaults.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("utf-8")]
    [InlineData("UTF-16")]
    [InlineData("UTF-32")]
    [InlineData("Synthetic private encoding")]
    public void UnsupportedNamesAreRejected(string? name)
    {
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SqliteTextEncoding.FromName(name!));
        Assert.Equal("SQLite text encoding or byte bounds are invalid.", error.Message);
    }

    /// <summary>Negative and overflowing bounds fail closed without allocating huge buffers.</summary>
    [Fact]
    public void BoundsOverflowIsCheckedWithoutLargeAllocation()
    {
        SqliteTextEncoding utf8 = SqliteTextEncoding.FromName("UTF-8");
        SqliteTextEncoding utf16 = SqliteTextEncoding.FromName("UTF-16le");
        Assert.Equal(int.MaxValue, utf8.MaximumPhysicalBytes(int.MaxValue));
        Assert.Throws<InvalidDataException>(() => utf8.MaximumPhysicalBytes(-1));
        Assert.Throws<InvalidDataException>(() => utf16.MaximumPhysicalBytes(int.MaxValue));
        Assert.Throws<InvalidDataException>(() => utf16.AsciiPhysicalBytes(int.MaxValue));
        Assert.Throws<InvalidDataException>(() => utf16.Decode([], -1));
    }

    private static Encoding Encoder(string name) => name switch
    {
        "UTF-8" => new UTF8Encoding(false, true),
        "UTF-16le" => new UnicodeEncoding(false, false, true),
        "UTF-16be" => new UnicodeEncoding(true, false, true),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };
}
