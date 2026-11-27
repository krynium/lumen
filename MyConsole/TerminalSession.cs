using System;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using MyConsole.Profiles;
using MyConsole.Pty;
using MyConsole.Terminal;

namespace MyConsole;

/// <summary>A shell running in a PTY, wired to a <see cref="TerminalEmulator"/> by a background read loop.</summary>
public sealed class TerminalSession : IDisposable
{
    private readonly IPty _pty;
    private readonly object _writeLock = new();
    private readonly Thread _reader;
    private bool _disposed;

    public TerminalEmulator Emulator { get; }

    /// <summary>Raised on the read thread after output has been applied to the screen.</summary>
    public event Action? Changed;

    /// <summary>Raised once, on a background thread, when the shell exits.</summary>
    public event Action<int>? Exited;

    public TerminalSession(int cols, int rows, Profile profile) : this(cols, rows, profile, startReading: true) { }

    internal TerminalSession(int cols, int rows, Profile profile, bool startReading)
    {
        Emulator = new TerminalEmulator(cols, rows);
        Emulator.Response += Send;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cwd = ExpandHome(profile.Cwd, home);
        if (cwd is null || !Directory.Exists(cwd)) cwd = home;

        var (args, env) = ShellIntegration.Prepare(profile.Command, profile.Args, profile.Env, Path.GetDirectoryName(ProfileStore.DefaultPath) ?? home);
        _pty = IPty.Start(new PtyOptions(profile.Command, args, cols, rows, env, cwd));

        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "terminal-read" };
        if (startReading) StartReading();
    }

    internal void StartReading()
    {
        _reader.Start();
        _ = _pty.ExitCode.ContinueWith(t => Exited?.Invoke(t.IsCompletedSuccessfully ? t.Result : -1),
            TaskScheduler.Default);
    }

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
        catch (System.IO.IOException) { }
    }

    public void Send(byte[] data)
    {
        if (_disposed) return;
        lock (_writeLock)
        {
            try { _pty.Input.Write(data, 0, data.Length); }
            catch (System.IO.IOException) { }
            catch (ObjectDisposedException) { }
        }
    }

    public void Resize(int cols, int rows)
    {
        if (_disposed) return;
        Emulator.Resize(cols, rows);
        _pty.Resize(cols, rows);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pty.Dispose();
    }
}
