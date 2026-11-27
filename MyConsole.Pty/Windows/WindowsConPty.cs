using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MyConsole.Pty.Windows;

/// <summary>
/// PTY backed by the Windows pseudoconsole (ConPTY), following
/// https://learn.microsoft.com/windows/console/creating-a-pseudoconsole-session.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsConPty : IPty
{
    private readonly IntPtr _hPC;
    private readonly IntPtr _hProcess;
    private readonly FileStream _output;   // read end of the pipe the pseudoconsole writes to
    private readonly FileStream _input;    // write end of the pipe the pseudoconsole reads from
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _consoleGate = new();
    private bool _closed;

    private WindowsConPty(IntPtr hPC, IntPtr hProcess, FileStream output, FileStream input)
    {
        _hPC = hPC;
        _hProcess = hProcess;
        _output = output;
        _input = input;
        new Thread(WatchChild) { IsBackground = true, Name = "conpty-wait" }.Start();
    }

    public Stream Output => _output;
    public Stream Input => _input;
    public Task<int> ExitCode => _exit.Task;

    public void Resize(int cols, int rows)
    {
        lock (_consoleGate)
        {
            if (_closed) return;
            var hr = Native.ResizePseudoConsole(_hPC, new Native.COORD(cols, rows));
            if (hr != 0) throw new PtyException("ResizePseudoConsole failed", hr);
        }
    }

    public static WindowsConPty Start(PtyOptions o)
    {
        // Two pipes: we write keystrokes into one and the pseudoconsole reads them;
        // the pseudoconsole writes rendered output into the other and we read it.
        if (!Native.CreatePipe(out var inRead, out var inWrite, IntPtr.Zero, 0))
            throw new PtyException("CreatePipe (input) failed", Marshal.GetLastWin32Error());
        if (!Native.CreatePipe(out var outRead, out var outWrite, IntPtr.Zero, 0))
            throw new PtyException("CreatePipe (output) failed", Marshal.GetLastWin32Error());

        var hr = Native.CreatePseudoConsole(new Native.COORD(o.Cols, o.Rows), inRead, outWrite, 0, out var hPC);
        // The pseudoconsole holds its own references to its ends of the pipes.
        inRead.Dispose();
        outWrite.Dispose();
        if (hr != 0)
        {
            inWrite.Dispose();
            outRead.Dispose();
            throw new PtyException("CreatePseudoConsole failed", hr);
        }

        var attrList = IntPtr.Zero;
        var env = IntPtr.Zero;
        try
        {
            attrList = BuildAttributeList(hPC);
            var startup = new Native.STARTUPINFOEX
            {
                // Null standard handles let ConPTY provide the child's console handles even
                // when our own stdin/stdout have been redirected by a parent or test runner.
                StartupInfo = new Native.STARTUPINFO
                {
                    cb = Marshal.SizeOf<Native.STARTUPINFOEX>(),
                    dwFlags = Native.STARTF_USESTDHANDLES,
                },
                lpAttributeList = attrList,
            };

            var flags = Native.EXTENDED_STARTUPINFO_PRESENT;
            if (o.Env is { Count: > 0 })
            {
                env = BuildEnvironmentBlock(o.Env);
                flags |= Native.CREATE_UNICODE_ENVIRONMENT;
            }

            if (!Native.CreateProcessW(null, BuildCommandLine(o), IntPtr.Zero, IntPtr.Zero, false, flags, env, o.Cwd,
                    ref startup, out var pi))
                throw new PtyException($"CreateProcess('{o.Command}') failed", Marshal.GetLastWin32Error());

            Native.CloseHandle(pi.hThread);
            return new WindowsConPty(hPC, pi.hProcess,
                new FileStream(outRead, FileAccess.Read, 1, isAsync: false),
                new FileStream(inWrite, FileAccess.Write, 1, isAsync: false));
        }
        catch
        {
            Native.ClosePseudoConsole(hPC);
            inWrite.Dispose();
            outRead.Dispose();
            throw;
        }
        finally
        {
            if (attrList != IntPtr.Zero)
            {
                Native.DeleteProcThreadAttributeList(attrList);
                Marshal.FreeHGlobal(attrList);
            }
            if (env != IntPtr.Zero) Marshal.FreeHGlobal(env);
        }
    }

    private static IntPtr BuildAttributeList(IntPtr hPC)
    {
        var size = IntPtr.Zero;
        Native.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);   // fails on purpose: reports the size
        var list = Marshal.AllocHGlobal(size);
        if (!Native.InitializeProcThreadAttributeList(list, 1, 0, ref size))
        {
            Marshal.FreeHGlobal(list);
            throw new PtyException("InitializeProcThreadAttributeList failed", Marshal.GetLastWin32Error());
        }
        if (!Native.UpdateProcThreadAttribute(list, 0, Native.PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, hPC,
                (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
        {
            var err = Marshal.GetLastWin32Error();
            Native.DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            throw new PtyException("UpdateProcThreadAttribute failed", err);
        }
        return list;
    }

    private static string BuildCommandLine(PtyOptions o) =>
        string.Join(' ', new[] { o.Command }.Concat(o.Args).Select(Quote));

    private static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0) return arg;
        var sb = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var ch in arg)
        {
            if (ch == '\\') { backslashes++; continue; }
            if (ch == '"') sb.Append('\\', backslashes * 2 + 1).Append('"');
            else sb.Append('\\', backslashes).Append(ch);
            backslashes = 0;
        }
        return sb.Append('\\', backslashes * 2).Append('"').ToString();
    }

    /// <summary>A UTF-16 "KEY=VALUE\0...\0\0" block: the current environment plus overrides.</summary>
    private static IntPtr BuildEnvironmentBlock(IReadOnlyDictionary<string, string> overrides)
    {
        var env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string?)e.Value ?? "";
        foreach (var (k, v) in overrides) env[k] = v;

        var sb = new StringBuilder();
        foreach (var (k, v) in env) sb.Append(k).Append('=').Append(v).Append('\0');
        sb.Append('\0');
        return Marshal.StringToHGlobalUni(sb.ToString());
    }

    private void WatchChild()
    {
        Native.WaitForSingleObject(_hProcess, Native.INFINITE);
        Native.GetExitCodeProcess(_hProcess, out var code);
        // Closing the pseudoconsole is what ends the output pipe; the reader keeps draining meanwhile.
        ClosePseudoConsoleOnce();
        _exit.TrySetResult((int)code);
    }

    private void ClosePseudoConsoleOnce()
    {
        lock (_consoleGate)
        {
            if (_closed) return;
            _closed = true;
        }
        Native.ClosePseudoConsole(_hPC);
    }

    public void Dispose()
    {
        if (!_exit.Task.IsCompleted) Native.TerminateProcess(_hProcess, 1);
        // ClosePseudoConsole can block until output is drained on older Windows; do it off this thread.
        Task.Run(ClosePseudoConsoleOnce);
        _exit.Task.Wait(1000);
        _input.Dispose();
        _output.Dispose();
        Native.CloseHandle(_hProcess);
    }
}
