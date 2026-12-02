namespace StudyDesk.PackageTool;

/// <summary>Bounds ZIP bytes independently of compression ratios, metadata claims and the available disk size.</summary>
internal sealed class BoundedWriteStream(FileStream inner, long maximum) : Stream
{
    public override bool CanRead => false;
    public override bool CanSeek => true;
    public override bool CanWrite => true;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set { RequireRange(value); inner.Position = value; } }
    public override void Flush() => inner.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin)
    {
        long basis = origin switch { SeekOrigin.Begin => 0, SeekOrigin.Current => inner.Position, SeekOrigin.End => inner.Length, _ => throw new ArgumentOutOfRangeException(nameof(origin)) };
        long position = checked(basis + offset);
        RequireRange(position);
        return inner.Seek(position, SeekOrigin.Begin);
    }
    public override void SetLength(long value) { RequireRange(value); inner.SetLength(value); }
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        RequireRange(checked(inner.Position + buffer.Length));
        inner.Write(buffer);
    }
    public override void WriteByte(byte value)
    {
        RequireRange(checked(inner.Position + 1));
        inner.WriteByte(value);
    }
    private void RequireRange(long length)
    {
        if (length < 0 || length > maximum) { throw new PackageBuildException("bundle_limit_exceeded"); }
    }
}
