using System.IO;
using StudyDesk.Desktop.Editor;

namespace StudyDesk.Desktop.Study;

/// <summary>Reads only bounded inert raster data, never trusting a file's reported length.</summary>
internal static class BoundedImageReader
{
    internal const int MaximumBytes = 256 * 1024;

    /// <summary>Opens a user-selected file and returns only its validated data URL.</summary>
    internal static async Task<string> ReadDataUrlAsync(string path, CancellationToken cancellationToken = default)
    {
        await using FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await ReadDataUrlAsync(input, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads at most the allowed limit plus one sentinel byte; the caller retains ownership of the stream.</summary>
    internal static async Task<string> ReadDataUrlAsync(Stream input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        byte[] buffer = new byte[MaximumBytes + 1];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await input.ReadAsync(buffer.AsMemory(length, buffer.Length - length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            length += read;
        }
        if (length is < 8 or > MaximumBytes)
        {
            throw new InvalidOperationException("Choose an image no larger than 256 KiB.");
        }

        string mime = buffer.AsSpan(0, length).StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? "image/png"
            : buffer.AsSpan(0, length).StartsWith(new byte[] { 255, 216, 255 }) ? "image/jpeg"
            : throw new InvalidOperationException("Choose an inert PNG or JPEG image.");
        string source = "data:" + mime + ";base64," + Convert.ToBase64String(buffer, 0, length);
        if (!DocumentPolicy.IsAllowedImage(source))
        {
            throw new InvalidOperationException("The selected image is not supported.");
        }

        return source;
    }
}
