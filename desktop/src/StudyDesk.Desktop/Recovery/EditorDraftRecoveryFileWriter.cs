using System.IO;
using StudyDesk.Desktop.Configuration;

namespace StudyDesk.Desktop.Recovery;

/// <summary>Reports a failed copy without deleting or confusing a partial new file with an existing file.</summary>
internal sealed class EditorDraftRecoveryWriteException(string path, bool fileCreated, Exception inner)
    : IOException("The private editor draft was not written and flushed successfully.", inner)
{
    internal string RecoveryPath { get; } = path;
    internal bool FileCreated { get; } = fileCreated;
}

/// <summary>Writes only new private recovery files and awaits durable completion before allowing a reload.</summary>
internal static class EditorDraftRecoveryFileWriter
{
    internal static async Task<string> WriteNewAsync(string dataDirectory, Guid pageId, byte[] bytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using MemoryStream source = new(bytes, writable: false);
        return await WriteNewAsync(dataDirectory, pageId, Guid.NewGuid(), source, bytes.LongLength, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Copies exactly the declared bounded bytes; a failed partial copy remains explicitly unsuccessful.</summary>
    internal static async Task<string> WriteNewAsync(string dataDirectory, Guid pageId, Guid recoveryId,
        Stream source, long length, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(source);
        if (!Path.IsPathFullyQualified(dataDirectory) || pageId == Guid.Empty || recoveryId == Guid.Empty)
        { throw new ArgumentException("The recovery directory and identities must be explicit."); }
        if (!source.CanRead || length < 1 || length > EditorDraftRecoveryEnvelope.MaximumBytes
            || (source.CanSeek && source.Length - source.Position != length))
        { throw new ArgumentException("The exact recovery payload length must be within 4 MiB.", nameof(length)); }
        cancellationToken.ThrowIfCancellationRequested();
        string directory = Path.Combine(Path.GetFullPath(dataDirectory), "recovery");
        string path = Path.Combine(directory, pageId.ToString("N") + "-" + recoveryId.ToString("N") + ".json");
        bool created = false;
        try
        {
            PrivateDirectoryPolicy.Ensure(directory);
            await using FileStream target = new(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.WriteThrough,
                BufferSize = 64 * 1024,
            });
            created = true;
            byte[] buffer = new byte[64 * 1024];
            long written = 0;
            while (written < length)
            {
                int read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length - written)), cancellationToken).ConfigureAwait(false);
                if (read == 0) { throw new EndOfStreamException("The recovery source ended before its declared length."); }
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                written += read;
            }
            if (await source.ReadAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false) != 0)
            { throw new InvalidDataException("The recovery source exceeds its declared length."); }
            await target.FlushAsync(cancellationToken).ConfigureAwait(false);
            target.Flush(flushToDisk: true);
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or InvalidOperationException or OperationCanceledException)
        { throw new EditorDraftRecoveryWriteException(path, created, error); }
    }
}
