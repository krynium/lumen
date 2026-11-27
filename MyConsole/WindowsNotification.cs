using System;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace MyConsole;

/// <summary>A temporary notification-area icon owned by this window, including for unpackaged builds.</summary>
internal sealed class WindowsNotification : IDisposable
{
    private readonly DispatcherTimer _expiry = new() { Interval = TimeSpan.FromSeconds(45) };
    private nint _owner;

    internal WindowsNotification() => _expiry.Tick += (_, _) => Dispose();

    internal bool Show(nint owner, string title, string body)
    {
        if (owner == 0) return false;
        var data = new IconData { Size = (uint)Marshal.SizeOf<IconData>(), Window = owner, Id = 1,
            Flags = 2 | 4, Icon = SendMessage(owner, 0x007F, 1, 0), Tip = AppInfo.Name };
        if (data.Icon == 0) data.Icon = LoadIcon(0, 32512); // shared application icon
        if (_owner != owner)
        {
            Dispose();
            if (!Shell_NotifyIcon(0, ref data)) return false;
            _owner = owner;
        }
        data.Flags = 0x10; // NIF_INFO
        data.InfoTitle = Fit(title, 63);
        data.Info = Fit(string.IsNullOrWhiteSpace(body) ? AppInfo.Name : body, 255);
        data.InfoFlags = 1 | 0x10 | 0x80; // information, silent, respect quiet time
        if (!Shell_NotifyIcon(1, ref data))
        {
            Dispose();
            return false;
        }
        _expiry.Stop();
        _expiry.Start();
        return true;
    }

    private static string Fit(string value, int limit)
    {
        if (value.Length <= limit) return value;
        int end = char.IsHighSurrogate(value[limit - 2]) ? limit - 2 : limit - 1;
        return value[..end] + "…";
    }

    public void Dispose()
    {
        _expiry.Stop();
        if (_owner == 0) return;
        var data = new IconData { Size = (uint)Marshal.SizeOf<IconData>(), Window = _owner, Id = 1 };
        Shell_NotifyIcon(2, ref data);
        _owner = 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint message, ref IconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadIcon(nint instance, nint resource);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, uint message, nuint wParam, nint lParam);
}
