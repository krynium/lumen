using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MyConsole.Pty.Unix;

/// <summary>Blocking stream over a pty master fd. EIO (child side closed) is reported as end of stream.</summary>
internal sealed unsafe class FdStream(SafeFileHandle handle) : Stream
{
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (buffer.Length == 0) return 0;
        fixed (byte* p = buffer)
        {
            while (true)
            {
                nint n;
                try { n = Native.read(handle, p, buffer.Length); }
                catch (ObjectDisposedException) { return 0; }
                if (n >= 0) return (int)n;
                var errno = Marshal.GetLastPInvokeError();
                if (errno == Native.EINTR) continue;
                if (errno == Native.EIO) return 0;
                throw new IOException("read failed", errno);
            }
        }
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        fixed (byte* p = buffer)
        {
            var done = 0;
            while (done < buffer.Length)
            {
                var n = Native.write(handle, p + done, buffer.Length - done);
                if (n < 0)
                {
                    var errno = Marshal.GetLastPInvokeError();
                    if (errno == Native.EINTR) continue;
                    throw new IOException("write failed", errno);
                }
                done += (int)n;
            }
        }
    }
}
