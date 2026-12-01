using System.IO;

namespace StudyDesk.Desktop.Export;

/// <summary>Reports an unsuccessful export without deleting a newly created partial file or confusing it with an existing user file.</summary>
internal sealed class DocumentExportWriteException(bool fileCreated, Exception inner)
    : IOException("The new export file was not written and flushed successfully.", inner)
{
    internal bool FileCreated { get; } = fileCreated;
}

/// <summary>Creates only new bounded files; never replaces, moves, renames or deletes any existing path.</summary>
internal static class DocumentExportFileWriter
{
    internal const int MaximumBytes = 8 * 1024 * 1024;

    /// <summary>Writes the renderer's independent text or binary bytes and awaits both asynchronous and durable flush completion.</summary>
    internal static async Task WriteNewAsync(string destination, string extension, byte[] bytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using MemoryStream content = new(bytes, writable: false);
        await WriteNewAsync(destination, extension, content, bytes.LongLength, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Copies exactly the declared bounded content, preserving an owned partial file if reading, writing or flushing fails.</summary>
    internal static async Task WriteNewAsync(string destination, string extension, Stream content, long length, CancellationToken cancellationToken = default)
    {
        string path = ValidateDestination(destination, extension);
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanRead || length < 0 || length > MaximumBytes || (content.CanSeek && content.Length - content.Position != length))
        { throw new ArgumentException("The export content length is invalid or exceeds 8 MiB.", nameof(length)); }
        cancellationToken.ThrowIfCancellationRequested();
        bool created = false;
        try
        {
            await using FileStream target = new(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                BufferSize = 64 * 1024,
                Options = FileOptions.Asynchronous | FileOptions.WriteThrough,
            });
            created = true;
            byte[] buffer = new byte[64 * 1024];
            long written = 0;
            while (written < length)
            {
                int read = await content.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length - written)), cancellationToken).ConfigureAwait(false);
                if (read == 0) { throw new EndOfStreamException("The export source ended before its declared length."); }
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                written += read;
            }
            if (await content.ReadAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false) != 0)
            { throw new InvalidDataException("The export source exceeds its declared length."); }
            await target.FlushAsync(cancellationToken).ConfigureAwait(false);
            target.Flush(flushToDisk: true);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
        { throw new DocumentExportWriteException(created, error); }
    }

    /// <summary>Rejects alternate streams, devices and mismatched extensions before creating any output.</summary>
    internal static string ValidateDestination(string destination, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        if (extension is not (".md" or ".html" or ".docx")) { throw new ArgumentException("The export extension is unsupported.", nameof(extension)); }
        if (!Path.IsPathFullyQualified(destination)) { throw new ArgumentException("The export destination must be absolute.", nameof(destination)); }
        string path = Path.GetFullPath(destination);
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) { throw new ArgumentException("The export destination must be an ordinary local path.", nameof(destination)); }
        string root = Path.GetPathRoot(path)!;
        string relative = path[root.Length..];
        string name = Path.GetFileName(path);
        if (relative.Contains(':', StringComparison.Ordinal) || name.Length == 0 || name.EndsWith(' ') || name.EndsWith('.')
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || DocumentExportPolicy.IsDeviceName(name)
            || !string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase))
        { throw new ArgumentException("The destination must be an ordinary new file with the exact requested extension.", nameof(destination)); }
        return path;
    }
}
