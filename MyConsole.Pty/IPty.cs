namespace MyConsole.Pty;

/// <summary>A pseudoterminal with a child process attached to its slave side.</summary>
public interface IPty : IDisposable
{
    /// <summary>Bytes produced by the child (what the terminal should render). Read returns 0 at EOF.</summary>
    Stream Output { get; }

    /// <summary>Bytes sent to the child (keystrokes).</summary>
    Stream Input { get; }

    /// <summary>Completes with the child's exit code (128 + signal if it was killed by a signal).</summary>
    Task<int> ExitCode { get; }

    void Resize(int cols, int rows);

    static IPty Start(PtyOptions options)
    {
        if (OperatingSystem.IsMacOS())
            return Unix.UnixPty.Start(options);
        if (OperatingSystem.IsWindows())
            return Windows.WindowsConPty.Start(options);
        throw new PlatformNotSupportedException("No PTY backend for this platform yet (Linux is not implemented).");
    }
}
