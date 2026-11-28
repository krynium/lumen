using System.Diagnostics;
using System.IO.Pipes;
using System.Threading.Channels;

namespace MyConsole.Sessions;

/// <summary>The shell-owning process has no Avalonia objects or dependency on a window lifetime.</summary>
public static class BrokerServer
{
    public static void Run(string config)
    {
        var name = BrokerClient.PipeName(config);
        using var singleton = new Mutex(false, name + "-owner");
        try { if (!singleton.WaitOne(0)) return; } catch (AbandonedMutexException) { }
        try { Serve(name, config).GetAwaiter().GetResult(); }
        finally { singleton.ReleaseMutex(); }
    }

    private static async Task Serve(string name, string config)
    {
        using var host = new SessionHost(Path.GetDirectoryName(config), retainDetachedExits: true);
        var lastActivity = Stopwatch.GetTimestamp();
        int clients = 0;
        using var idle = new CancellationTokenSource();
        using var timer = new Timer(_ =>
        {
            host.PruneCompleted();
            if (host.Count != 0 || Volatile.Read(ref clients) != 0) Interlocked.Exchange(ref lastActivity, Stopwatch.GetTimestamp());
            else if (Stopwatch.GetElapsedTime(Interlocked.Read(ref lastActivity)).TotalSeconds > 30) idle.Cancel();
        }, null, 1000, 1000);
        while (!idle.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 65536, 65536);
            try { await pipe.WaitForConnectionAsync(idle.Token); }
            catch (OperationCanceledException) { pipe.Dispose(); break; }
            Interlocked.Increment(ref clients);
            _ = Task.Run(() =>
            {
                using (pipe)
                try { Handle(host, pipe); }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    try { BrokerFrame.Json(BrokerOp.Error, e.GetBaseException().Message).Write(pipe); }
                    catch (Exception io) when (io is IOException or ObjectDisposedException or InvalidOperationException) { }
                }
                finally { Interlocked.Exchange(ref lastActivity, Stopwatch.GetTimestamp()); Interlocked.Decrement(ref clients); }
            });
        }
    }

    private static void Handle(SessionHost host, NamedPipeServerStream pipe)
    {
        var request = BrokerFrame.Read(pipe);
        switch (request.Op)
        {
            case BrokerOp.List:
                BrokerFrame.Json(BrokerOp.List, host.Sessions.Select(s => new SessionInfo(s.Id, s.Profile, s.Task)).ToArray()).Write(pipe); return;
            case BrokerOp.Forget:
                host.ForgetCompleted(request.Value<Guid>()); new BrokerFrame(BrokerOp.Ready, []).Write(pipe); return;
            case BrokerOp.History: BrokerFrame.Json(BrokerOp.History, host.History.Recent).Write(pipe); return;
            case BrokerOp.Retention:
                host.ApplyRetention(request.Value<Guid[]>().ToHashSet()); new BrokerFrame(BrokerOp.Ready, []).Write(pipe); return;
            case BrokerOp.Create:
            case BrokerOp.Attach: Attach(host, pipe, request); return;
            default: throw new InvalidDataException("Unknown session request.");
        }
    }

    private static void ValidateSize(int[] size)
    {
        if (size.Length != 2 || size.Any(n => n < 1 || n > 8192) || (long)size[0] * size[1] > 4000000)
            throw new InvalidDataException("Invalid terminal size.");
    }

    private static void Attach(SessionHost host, NamedPipeServerStream pipe, BrokerFrame request)
    {
        var queue = Channel.CreateBounded<BrokerFrame>(256);
        void Publish(BrokerFrame frame)
        {
            // A dead or stalled view cannot block the PTY reader. A fresh attachment gets a full checkpoint.
            if (!queue.Writer.TryWrite(frame) && queue.Writer.TryComplete()) pipe.Dispose();
        }

        byte[]? snapshot = null;
        void Observe(TerminalSession session)
        {
            lock (session.StreamGate)
            {
                snapshot = session.Emulator.Checkpoint();
                session.Frame += Publish;
            }
        }

        SessionAttachment? owner;
        if (request.Op == BrokerOp.Create)
        {
            var launch = request.Value<Launch>();
            ValidateSize([launch.Columns, launch.Rows]);
            owner = host.Create(launch.Profile, launch.Columns, launch.Rows, Observe, launch.Task);
        }
        else
        {
            owner = host.TryAttach(request.Value<Guid>());
            if (owner is null) { new BrokerFrame(BrokerOp.End, []).Write(pipe); return; }
            Observe(owner.Session);
        }

        using (owner)
        {
            var session = owner.Session;
            try
            {
                BrokerFrame.Json(BrokerOp.Ready, new SessionInfo(session.Id, session.Profile, session.Task,
                    request.Op == BrokerOp.Attach && session.Completion.IsCompletedSuccessfully ? session.Completion.Result : null)).Write(pipe);
                new BrokerFrame(BrokerOp.Ready, snapshot!).Write(pipe);
                using var listening = new CancellationTokenSource();
                _ = session.Completion.ContinueWith(t =>
                {
                    Publish(BrokerFrame.Json(BrokerOp.End, t.Result)); queue.Writer.TryComplete();
                }, listening.Token, TaskContinuationOptions.None, TaskScheduler.Default);
                var sender = Task.Run(async () =>
                {
                    try { await foreach (var frame in queue.Reader.ReadAllAsync()) frame.Write(pipe); }
                    catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
                    finally { pipe.Dispose(); }
                });
                try
                {
                    while (true)
                    {
                        var frame = BrokerFrame.Read(pipe);
                        switch (frame.Op)
                        {
                            case BrokerOp.Input: owner.Send(frame.Payload); break;
                            case BrokerOp.Resize:
                                var size = frame.Value<int[]>();
                                ValidateSize(size);
                                owner.Resize(size[0], size[1]); break;
                            case BrokerOp.Terminate:
                                owner.Terminate();
                                sender.GetAwaiter().GetResult();
                                return;
                            case BrokerOp.Clear: owner.ClearScrollback(); break;
                            case BrokerOp.CellSize:
                                var pixels = frame.Value<int[]>();
                                if (pixels.Length == 2 && pixels.All(n => n is > 0 and <= 4096))
                                    owner.SetCellPixels(pixels[0], pixels[1]);
                                break;
                            default: throw new InvalidDataException("Unexpected client operation.");
                        }
                    }
                }
                catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                finally { listening.Cancel(); queue.Writer.TryComplete(); pipe.Dispose(); sender.GetAwaiter().GetResult(); }
            }
            finally { lock (session.StreamGate) session.Frame -= Publish; }
        }
    }
}
