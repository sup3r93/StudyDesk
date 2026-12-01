using System.IO;

namespace StudyDesk.Desktop.Recovery;

/// <summary>Stores at most the configured bytes, checking actual capacity growth before every write.</summary>
internal sealed class BoundedRecoveryBuffer : Stream
{
    private readonly int maximumBytes;
    private byte[] storage;
    private int written;
    private bool disposed;

    internal BoundedRecoveryBuffer(int maximumBytes = EditorDraftRecoveryEnvelope.MaximumBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumBytes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumBytes, EditorDraftRecoveryEnvelope.MaximumBytes);
        this.maximumBytes = maximumBytes;
        storage = new byte[Math.Min(256, maximumBytes)];
    }

    internal int Capacity => storage.Length;
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => !disposed;
    public override long Length => written;
    public override long Position { get => written; set => throw new NotSupportedException(); }

    internal byte[] ToArray()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return storage.AsSpan(0, written).ToArray();
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (buffer.Length > maximumBytes - written)
        { throw new InvalidDataException("The exact recovery draft exceeds its byte limit."); }
        int required = written + buffer.Length;
        if (required > storage.Length)
        {
            int capacity = (int)Math.Min(maximumBytes, Math.Max((long)required, storage.Length * 2L));
            Array.Resize(ref storage, capacity);
        }
        buffer.CopyTo(storage.AsSpan(written));
        written = required;
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }
    public override void Flush() => ObjectDisposedException.ThrowIf(disposed, this);
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    protected override void Dispose(bool disposing)
    {
        if (disposing) { disposed = true; storage = []; }
        base.Dispose(disposing);
    }
}
