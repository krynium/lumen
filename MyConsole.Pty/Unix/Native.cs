using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MyConsole.Pty.Unix;

/// <summary>libc bindings (macOS values). Variadic libc functions (ioctl, fcntl, open) are avoided or special-cased,
/// because variadic arguments are passed differently from fixed ones on Apple arm64.</summary>
internal static unsafe class Native
{
    private const string Libc = "libc";

    public const int O_RDWR = 0x0002;
    public const int O_NOCTTY = 0x20000;
    public const int EINTR = 4;
    public const int EIO = 5;
    public const int SIGKILL = 9;

    public const short POSIX_SPAWN_SETSIGDEF = 0x04;
    public const short POSIX_SPAWN_SETSIGMASK = 0x08;
    public const short POSIX_SPAWN_SETSID = 0x0400;
    public const short POSIX_SPAWN_CLOEXEC_DEFAULT = 0x4000;

    public const ulong TIOCSWINSZ = 0x80087467;

    [StructLayout(LayoutKind.Sequential)]
    public struct Winsize
    {
        public ushort Row, Col, XPixel, YPixel;
    }

    [DllImport(Libc, SetLastError = true)] public static extern int posix_openpt(int flags);
    [DllImport(Libc, SetLastError = true)] public static extern int grantpt(int fd);
    [DllImport(Libc, SetLastError = true)] public static extern int unlockpt(int fd);
    [DllImport(Libc)] public static extern IntPtr ptsname(int fd);
    [DllImport(Libc, SetLastError = true)] public static extern int tcdrain(int fd);
    [DllImport(Libc, SetLastError = true)] public static extern int close(int fd);
    // open is variadic only in its optional mode argument, which we never pass (no O_CREAT), so this is safe.
    [DllImport(Libc, SetLastError = true)] public static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport(Libc, SetLastError = true)] public static extern int kill(int pid, int sig);
    [DllImport(Libc, SetLastError = true)] public static extern int waitpid(int pid, out int status, int options);

    [DllImport(Libc, SetLastError = true)] public static extern nint read(SafeFileHandle fd, byte* buf, nint count);
    [DllImport(Libc, SetLastError = true)] public static extern nint write(SafeFileHandle fd, byte* buf, nint count);

    // ioctl is variadic. On Apple arm64 the variadic argument goes on the stack, so we pad the fixed
    // register arguments (x0-x7) with six dummies; the real third argument then lands in the first stack slot.
    [DllImport(Libc, EntryPoint = "ioctl", SetLastError = true)]
    private static extern int ioctl_winsize(int fd, ulong request, long d0, long d1, long d2, long d3, long d4, long d5, Winsize* ws);

    public static int SetWinSize(int fd, int cols, int rows)
    {
        var ws = new Winsize { Row = (ushort)rows, Col = (ushort)cols };
        return ioctl_winsize(fd, TIOCSWINSZ, 0, 0, 0, 0, 0, 0, &ws);
    }

    [DllImport(Libc)] public static extern int posix_spawn_file_actions_init(out IntPtr fa);
    [DllImport(Libc)] public static extern int posix_spawn_file_actions_destroy(ref IntPtr fa);
    [DllImport(Libc)] public static extern int posix_spawn_file_actions_addopen(ref IntPtr fa, int fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int oflag, ushort mode);
    [DllImport(Libc)] public static extern int posix_spawn_file_actions_adddup2(ref IntPtr fa, int fd, int newfd);
    [DllImport(Libc)] public static extern int posix_spawn_file_actions_addchdir_np(ref IntPtr fa, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport(Libc)] public static extern int posix_spawnattr_init(out IntPtr attr);
    [DllImport(Libc)] public static extern int posix_spawnattr_destroy(ref IntPtr attr);
    [DllImport(Libc)] public static extern int posix_spawnattr_setflags(ref IntPtr attr, short flags);
    [DllImport(Libc)] public static extern int posix_spawnattr_setsigdefault(ref IntPtr attr, ref uint sigset);
    [DllImport(Libc)] public static extern int posix_spawnattr_setsigmask(ref IntPtr attr, ref uint sigset);

    [DllImport(Libc)]
    public static extern int posix_spawnp(out int pid, [MarshalAs(UnmanagedType.LPUTF8Str)] string file,
        ref IntPtr fileActions, ref IntPtr attr, IntPtr* argv, IntPtr* envp);
}
