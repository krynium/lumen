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
    private readonly IPty _pty;
    private readonly object _writeLock = new();
    private readonly Thread _reader;
    private int _disposed;
    private readonly TaskCompletionSource<int> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Guid Id { get; } = Guid.NewGuid();
    public Profile Profile { get; internal set; }
    public Task<int> Completion => _completion.Task;

    public TerminalEmulator Emulator { get; }

    /// <summary>Raised on the read thread after output has been applied to the screen.</summary>
    public event Action? Changed;
    public event Action? Exited;

    internal TerminalSession(int cols, int rows, Profile profile)
    {
        Profile = profile;
        Emulator = new TerminalEmulator(cols, rows);
        Emulator.Response += Send;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cwd = ExpandHome(profile.Cwd, home);
        if (cwd is null || !Directory.Exists(cwd)) cwd = home;

        var (args, env) = ShellIntegration.Prepare(profile.Command, profile.Args, profile.Env, Path.GetDirectoryName(ProfileStore.DefaultPath) ?? home);
        _pty = IPty.Start(new PtyOptions(profile.Command, args, cols, rows, env, cwd));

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
        var buf = new byte[16 * 1024];
        try
        {
            int n;
            while ((n = _pty.Output.Read(buf, 0, buf.Length)) > 0)
            {
                Emulator.Feed(buf.AsSpan(0, n));
                Changed?.Invoke();
            }
        }
        catch (ObjectDisposedException) { }
        catch (IOException) { }
        // The child and the output pipe finish independently. Publish completion only after both.
        _completion.TrySetResult(_pty.ExitCode.GetAwaiter().GetResult());
        Exited?.Invoke();
    }

    internal void Send(byte[] data)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_writeLock)
        {
            try { _pty.Input.Write(data, 0, data.Length); }
            catch (System.IO.IOException) { }
            catch (ObjectDisposedException) { }
        }
    }

    internal void Resize(int cols, int rows, (int Line, int Col)[]? anchors)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        Emulator.Resize(cols, rows, anchors);
        _pty.Resize(cols, rows);
    }

    internal void Stop()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _pty.Dispose();
    }
}
