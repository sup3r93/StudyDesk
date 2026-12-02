using System.IO;
using StudyDesk.Desktop.Editor;
using StudyDesk.Desktop.Study;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks actual byte-limited image reads without opening native pickers or trusting a reported file length.</summary>
public sealed class BoundedImageReaderTests
{
    /// <summary>Allowed signatures at the exact limit pass the existing document policy; the caller keeps its stream.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExactLimitUsesActualReadsAndLeavesBorrowedStreamOpen(bool png)
    {
        using PartialReadStream input = new(ImageBytes(BoundedImageReader.MaximumBytes, png));
        string source = await BoundedImageReader.ReadDataUrlAsync(input);
        Assert.True(DocumentPolicy.IsAllowedImage(source));
        Assert.Equal(BoundedImageReader.MaximumBytes, input.BytesRead);
        Assert.True(input.CanRead);
        Assert.StartsWith(png ? "data:image/png;base64," : "data:image/jpeg;base64,", source, StringComparison.Ordinal);
    }

    /// <summary>An oversized stream consumes no more than the byte limit plus one sentinel byte.</summary>
    [Fact]
    public async Task OversizedInputStopsAfterOneSentinelByte()
    {
        using PartialReadStream input = new(ImageBytes(BoundedImageReader.MaximumBytes + 50000, true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => BoundedImageReader.ReadDataUrlAsync(input));
        Assert.Equal(BoundedImageReader.MaximumBytes + 1, input.BytesRead);
    }

    /// <summary>Extensions and executable formats cannot substitute for the actual permitted raster signature.</summary>
    [Theory]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'/>")]
    [InlineData("<html><script>invalid</script></html>")]
    [InlineData("GIF89a12345")]
    public async Task NonRasterSignaturesAreRejected(string text)
    {
        using PartialReadStream input = new(System.Text.Encoding.UTF8.GetBytes(text));
        await Assert.ThrowsAsync<InvalidOperationException>(() => BoundedImageReader.ReadDataUrlAsync(input));
    }

    /// <summary>Short signatures cannot become a permitted image.</summary>
    [Fact]
    public async Task TruncatedImageIsRejected()
    {
        using PartialReadStream input = new([255, 216, 255]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => BoundedImageReader.ReadDataUrlAsync(input));
    }

    /// <summary>A canceled operation cannot continue consuming image bytes.</summary>
    [Fact]
    public async Task CancellationStopsTheRead()
    {
        using PartialReadStream input = new(ImageBytes(1024, true));
        using CancellationTokenSource request = new();
        request.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BoundedImageReader.ReadDataUrlAsync(input, request.Token));
        Assert.Equal(0, input.BytesRead);
    }

    /// <summary>Creates inert signature fixtures, without claiming full raster decoding.</summary>
    private static byte[] ImageBytes(int size, bool png)
    {
        byte[] value = new byte[size];
        byte[] prefix = png ? [137, 80, 78, 71, 13, 10, 26, 10] : [255, 216, 255];
        prefix.CopyTo(value, 0);
        return value;
    }

    /// <summary>Provides partial reads while deliberately refusing metadata-based length checks.</summary>
    private sealed class PartialReadStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        internal int BytesRead { get; private set; }
        public override long Length => throw new NotSupportedException("Length is intentionally unavailable.");

        /// <summary>Simulates a stream that produces at most 137 bytes per asynchronous read.</summary>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int count = await base.ReadAsync(buffer[..Math.Min(137, buffer.Length)], cancellationToken);
            BytesRead += count;
            return count;
        }
    }
}
