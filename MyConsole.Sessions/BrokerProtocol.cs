using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;
using MyConsole.Profiles;

namespace MyConsole.Sessions;

internal enum BrokerOp : byte { List, Create, Attach, History, Retention, Ready, Error, Output, Input, Resize, End, Terminate, Disconnect, Forget, CellSize, Clear }
internal sealed record Launch(Profile Profile, int Columns, int Rows, PaneTask? Task);
internal sealed record SessionInfo(Guid Id, Profile Profile, PaneTask? Task, int? Exit = null);
internal sealed record BrokerFrame(BrokerOp Op, byte[] Payload)
{
    public static BrokerFrame Json<T>(BrokerOp op, T value) => new(op, JsonSerializer.SerializeToUtf8Bytes(value));
    public T Value<T>() => JsonSerializer.Deserialize<T>(Payload) ?? throw new InvalidDataException("Missing session message.");

    public static BrokerFrame Read(Stream stream)
    {
        Span<byte> header = stackalloc byte[5];
        stream.ReadExactly(header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header[1..]);
        if (length is < 0 or > 256 * 1024 * 1024) throw new InvalidDataException("Invalid session message length.");
        var bytes = new byte[length];
        stream.ReadExactly(bytes);
        return new((BrokerOp)header[0], bytes);
    }

    public void Write(Stream stream)
    {
        Span<byte> header = stackalloc byte[5];
        header[0] = (byte)Op;
        BinaryPrimitives.WriteInt32LittleEndian(header[1..], Payload.Length);
        stream.Write(header);
        if (Payload.Length != 0) stream.Write(Payload);
    }

    public void Check()
    {
        if (Op == BrokerOp.Error) throw new IOException(Value<string>());
    }
}

/// <summary>A current-user pipe carries one exclusive attachment. Closing the pipe releases its shell.</summary>
internal sealed class BrokerLink(NamedPipeClientStream pipe, SessionInfo info, Terminal.TerminalEmulator emulator) : IDisposable
{
    public SessionInfo Info => info;
    public Terminal.TerminalEmulator Emulator => emulator;
    private readonly object _write = new(), _resize = new();
    private TaskCompletionSource? _resized;
    private (int Line, int Col)[]? _anchors;
    private volatile bool _closed;

    public void Send(BrokerFrame frame)
    {
        lock (_write)
        {
            if (_closed) return;
            try { frame.Write(pipe); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { Dispose(); }
        }
    }

    public int Read(Action<byte[]> output)
    {
        try
        {
            while (true)
            {
                var frame = BrokerFrame.Read(pipe);
                switch (frame.Op)
                {
                    case BrokerOp.Output: output(frame.Payload); break;
                    case BrokerOp.Resize:
                        var size = frame.Value<int[]>();
                        Emulator.Resize(size[0], size[1], _anchors);
                        _resized?.TrySetResult();
                        break;
                    case BrokerOp.Clear:
                        lock (Emulator.SyncRoot) Emulator.EraseDisplay(3);
                        output([]);
                        break;
                    case BrokerOp.End: return frame.Value<int>();
                    default: throw new InvalidDataException("Unexpected session event.");
                }
            }
        }
        finally { Dispose(); }
    }

    public void Resize(int cols, int rows, (int Line, int Col)[]? anchors)
    {
        lock (_resize)
        {
            if (_closed) return;
            _anchors = anchors;
            _resized = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Send(BrokerFrame.Json(BrokerOp.Resize, new[] { cols, rows }));
            // Before returning, the local grid and any selection anchors must reflect the acknowledged size.
            if (!_closed && !_resized.Task.Wait(TimeSpan.FromSeconds(5))) Dispose();
            _anchors = null;
        }
    }

    public void Dispose()
    {
        _closed = true; pipe.Dispose();
        _resized?.TrySetResult();
    }
}
