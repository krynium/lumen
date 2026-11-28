using System;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using MyConsole.Profiles;
using MyConsole.Pty;
using MyConsole.Terminal;

namespace MyConsole.Sessions;

/// <summary>A shell running in a PTY, wired to a <see cref="TerminalEmulator"/> by a background read loop.</summary>
public sealed class TerminalSession
{
    private readonly IPty? _pty;
    private readonly BrokerLink? _remote;
    internal object StreamGate { get; } = new();
    internal event Action<BrokerFrame>? Frame;
    internal TerminalSession(BrokerLink remote)
    {
        RecoveredExit = remote.Info.Exit.HasValue;
        _remote = remote; Id = remote.Info.Id; Profile = remote.Info.Profile; Task = remote.Info.Task; Emulator = remote.Emulator;
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "session-client" };
    }
    private readonly object _writeLock = new();
    private readonly Thread _reader;
    private int _disposed;
    private readonly TaskCompletionSource<int> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Guid Id { get; } = Guid.NewGuid();
    public bool RecoveredExit { get; internal set; }
    public PaneTask? Task { get; }
    public Profile Profile { get; internal set; }
    public Task<int> Completion => _completion.Task;

    public TerminalEmulator Emulator { get; }

    /// <summary>Raised on the read thread after output has been applied to the screen.</summary>
    public event Action? Changed;
    public event Action? Exited;

    internal TerminalSession(int cols, int rows, Profile profile, PaneTask? task)
    {
        Profile = profile;
        Task = task;
        Emulator = new TerminalEmulator(cols, rows);
        Emulator.Response += Send;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cwd = ExpandHome(task?.Cwd ?? profile.Cwd, home);
        if (task?.Cwd is { Length: > 0 } && !Directory.Exists(cwd)) throw new DirectoryNotFoundException(cwd);
        if (cwd is null || !Directory.Exists(cwd)) cwd = home;

        var (args, env) = task is null
            ? ShellIntegration.Prepare(profile.Command, profile.Args, profile.Env, Path.GetDirectoryName(ProfileStore.DefaultPath) ?? home)
            : (task.Args ?? [], profile.Env);
        _pty = IPty.Start(new PtyOptions(task?.Executable ?? profile.Command, args, cols, rows, env, cwd));

        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "terminal-read" };
    }

    internal void StartReading() => _reader.Start();

    private static string? ExpandHome(string? path, string home) =>
        path is null ? null
        : path == "~" ? home
        : path.StartsWith("~/") || path.StartsWith("~\\") ? Path.Combine(home, path[2..])
        : path;

    private void ReadLoop()
    {
        if (_remote is not null)
        {
            var code = -1;
            try { code = _remote.Read(bytes => { Emulator.Feed(bytes); Changed?.Invoke(); }); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            _completion.TrySetResult(code);
            Exited?.Invoke();
            return;
        }
        var buf = new byte[16 * 1024];
        try
        {
            int n;
            while ((n = _pty!.Output.Read(buf, 0, buf.Length)) > 0)
            {
                lock (StreamGate)
                {
                    Emulator.Feed(buf.AsSpan(0, n));
                    Frame?.Invoke(new(BrokerOp.Output, buf.AsSpan(0, n).ToArray()));
                }
                Changed?.Invoke();
            }
        }
        catch (ObjectDisposedException) { }
        catch (IOException) { }
        // The child and the output pipe finish independently. Publish completion only after both.
        _completion.TrySetResult(_pty!.ExitCode.GetAwaiter().GetResult());
        Exited?.Invoke();
    }

    internal void Send(byte[] data)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (_remote is not null) { _remote.Send(new(BrokerOp.Input, data)); return; }
        lock (_writeLock)
        {
            try { _pty!.Input.Write(data, 0, data.Length); }
            catch (System.IO.IOException) { }
            catch (ObjectDisposedException) { }
        }
    }

    internal void Resize(int cols, int rows, (int Line, int Col)[]? anchors)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (_remote is not null) { _remote.Resize(cols, rows, anchors); return; }
        lock (StreamGate)
        {
            Emulator.Resize(cols, rows, anchors);
            _pty!.Resize(cols, rows);
            Frame?.Invoke(BrokerFrame.Json(BrokerOp.Resize, new[] { cols, rows }));
        }
    }

    internal void ClearScrollback()
    {
        if (_remote is not null) { _remote.Send(new(BrokerOp.Clear, [])); return; }
        lock (StreamGate)
        {
            lock (Emulator.SyncRoot) Emulator.EraseDisplay(3);
            Frame?.Invoke(new(BrokerOp.Clear, []));
        }
    }

    internal void SetCellPixels(int width, int height)
    {
        lock (Emulator.SyncRoot) Emulator.CellPixels = (width, height);
        _remote?.Send(BrokerFrame.Json(BrokerOp.CellSize, new[] { width, height }));
    }

    internal void Disconnect() => _remote?.Dispose();

    internal void Stop()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_remote is not null)
        {
            if (!Completion.IsCompleted)
            {
                _remote.Send(new(BrokerOp.Terminate, []));
                Completion.Wait(TimeSpan.FromSeconds(5));
            }
            _remote.Dispose();
        }
        else _pty!.Dispose();
    }
}
