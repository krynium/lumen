using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MyConsole.Pty.Unix;

public sealed unsafe class UnixPty : IPty
{
    private static readonly object PtsnameLock = new();

    private readonly int _masterFd;
    private readonly SafeFileHandle _master;
    private readonly int _pid;
    private readonly int _slaveFd;
    private readonly FdStream _stream;
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _disposed;

    private UnixPty(int masterFd, int slaveFd, int pid)
    {
        _masterFd = masterFd;
        _master = new SafeFileHandle(masterFd, ownsHandle: true);
        _pid = pid;
        _slaveFd = slaveFd;
        _stream = new FdStream(_master);
        new Thread(WatchChild) { IsBackground = true, Name = "pty-waitpid" }.Start();
    }

    public Stream Output => _stream;
    public Stream Input => _stream;
    public Task<int> ExitCode => _exit.Task;

    public void Resize(int cols, int rows)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Native.SetWinSize(_masterFd, cols, rows) != 0)
            throw new PtyException("TIOCSWINSZ failed", Marshal.GetLastPInvokeError());
    }

    public static UnixPty Start(PtyOptions o)
    {
        var master = Native.posix_openpt(Native.O_RDWR | Native.O_NOCTTY);
        if (master < 0) throw new PtyException("posix_openpt failed", Marshal.GetLastPInvokeError());

        string slavePath;
        try
        {
            if (Native.grantpt(master) != 0) throw new PtyException("grantpt failed", Marshal.GetLastPInvokeError());
            if (Native.unlockpt(master) != 0) throw new PtyException("unlockpt failed", Marshal.GetLastPInvokeError());
            lock (PtsnameLock)
            {
                var p = Native.ptsname(master);
                if (p == IntPtr.Zero) throw new PtyException("ptsname failed", Marshal.GetLastPInvokeError());
                slavePath = Marshal.PtrToStringUTF8(p)!;
            }

            // Hold a slave reference from before setting the initial size until final output drains.
            // Otherwise a short-lived child's last close can discard output before the first master read.
            var slave = Native.open(slavePath, Native.O_RDWR | Native.O_NOCTTY);
            if (slave < 0) throw new PtyException("open slave failed", Marshal.GetLastPInvokeError());
            try
            {
                if (Native.SetWinSize(master, o.Cols, o.Rows) != 0)
                    throw new PtyException("TIOCSWINSZ failed", Marshal.GetLastPInvokeError());
                var pid = Spawn(o, slavePath);
                return new UnixPty(master, slave, pid);
            }
            catch
            {
                Native.close(slave);
                throw;
            }
        }
        catch
        {
            Native.close(master);
            throw;
        }
    }

    private static int Spawn(PtyOptions o, string slavePath)
    {
        var fa = IntPtr.Zero;
        var attr = IntPtr.Zero;
        var allocated = new List<IntPtr>();
        try
        {
            Check(Native.posix_spawn_file_actions_init(out fa), "file_actions_init");
            // Opening the slave in a new session without O_NOCTTY makes it the child's controlling terminal.
            Check(Native.posix_spawn_file_actions_addopen(ref fa, 0, slavePath, Native.O_RDWR, 0), "addopen");
            Check(Native.posix_spawn_file_actions_adddup2(ref fa, 0, 1), "dup2 stdout");
            Check(Native.posix_spawn_file_actions_adddup2(ref fa, 0, 2), "dup2 stderr");
            if (o.Cwd is not null)
                Check(Native.posix_spawn_file_actions_addchdir_np(ref fa, o.Cwd), "addchdir");

            Check(Native.posix_spawnattr_init(out attr), "attr_init");
            uint allSignals = 0xFFFFFFFF, noSignals = 0;
            Check(Native.posix_spawnattr_setsigdefault(ref attr, ref allSignals), "setsigdefault");
            Check(Native.posix_spawnattr_setsigmask(ref attr, ref noSignals), "setsigmask");
            Check(Native.posix_spawnattr_setflags(ref attr,
                (short)(Native.POSIX_SPAWN_SETSID | Native.POSIX_SPAWN_SETSIGDEF |
                        Native.POSIX_SPAWN_SETSIGMASK | Native.POSIX_SPAWN_CLOEXEC_DEFAULT)), "setflags");

            var argv = MakeVector([o.Command, .. o.Args], allocated);
            var envp = MakeVector(BuildEnvironment(o), allocated);
            fixed (IntPtr* pArgv = argv)
            fixed (IntPtr* pEnvp = envp)
            {
                var rc = Native.posix_spawnp(out var pid, o.Command, ref fa, ref attr, pArgv, pEnvp);
                if (rc != 0) throw new PtyException($"posix_spawnp('{o.Command}') failed", rc);
                return pid;
            }
        }
        finally
        {
            foreach (var p in allocated) Marshal.FreeCoTaskMem(p);
            if (attr != IntPtr.Zero) Native.posix_spawnattr_destroy(ref attr);
            if (fa != IntPtr.Zero) Native.posix_spawn_file_actions_destroy(ref fa);
        }
    }

    private static IEnumerable<string> BuildEnvironment(PtyOptions o)
    {
        var env = new Dictionary<string, string>();
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string?)e.Value ?? "";
        env["TERM"] = "xterm-256color";
        env["COLORTERM"] = "truecolor";
        // A GUI-launched process often has no locale; without UTF-8 the shell and curses apps fall back to ASCII.
        if (!env.TryGetValue("LANG", out var lang) || !lang.Contains("UTF-8", StringComparison.OrdinalIgnoreCase))
            env["LANG"] = "en_US.UTF-8";
        if (o.Env is not null)
            foreach (var (k, v) in o.Env) env[k] = v;
        return env.Select(kv => $"{kv.Key}={kv.Value}");
    }

    private static IntPtr[] MakeVector(IEnumerable<string> items, List<IntPtr> allocated)
    {
        var list = items.ToList();
        var vec = new IntPtr[list.Count + 1];
        for (var i = 0; i < list.Count; i++)
        {
            vec[i] = Marshal.StringToCoTaskMemUTF8(list[i]);
            allocated.Add(vec[i]);
        }
        return vec; // last element stays null
    }

    private static void Check(int rc, string what)
    {
        if (rc != 0) throw new PtyException($"{what} failed", rc);
    }

    private void WatchChild()
    {
        try
        {
            int status;
            while (Native.waitpid(_pid, out status, 0) < 0)
            {
                if (Marshal.GetLastPInvokeError() == Native.EINTR) continue;
                _exit.TrySetResult(-1);
                return;
            }
            var sig = status & 0x7f;
            _exit.TrySetResult(sig == 0 ? (status >> 8) & 0xff : 128 + sig);
            // ExitCode is independent of reading. The reader gets EOF after all queued bytes.
            while (Native.tcdrain(_slaveFd) < 0 && Marshal.GetLastPInvokeError() == Native.EINTR) { }
        }
        finally { Native.close(_slaveFd); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_exit.Task.IsCompleted) Native.kill(_pid, Native.SIGKILL);
        _exit.Task.Wait(1000);
        _master.Dispose();
    }
}
