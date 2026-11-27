using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using MyConsole;
using MyConsole.Profiles;
using MyConsole.Sessions;

internal static class LatencyBenchmark
{
    // Echo into an opaque cell. Its desktop pixel changes only after input, PTY echo and presentation.
    private const string Green = "\e[H\e[38;2;0;255;0;48;2;0;255;0mTT\e[0m";
    private const string Magenta = "\e[H\e[38;2;255;0;255;48;2;255;0;255mSS\e[0m";
    public static void Echo()
    {
        var stdout = GetStdHandle(-11);
        if (GetConsoleMode(stdout, out var mode)) SetConsoleMode(stdout, mode | 4);
        var stdin = GetStdHandle(-10);
        if (!GetConsoleMode(stdin, out var inputMode) || !SetConsoleMode(stdin, inputMode & ~6u))
            throw new InvalidOperationException("Could not set single-character console input.");
        using var input = Console.OpenStandardInput();
        Console.Write("\e[?25l" + Green);
        while (true)
        {
            var next = input.ReadByte();
            if (next < 0) return;
            var key = (char)next;
            if (key is 'S' or 'T')
                Console.Write("\e[999;1H" + string.Concat(Enumerable.Repeat("build output\r\n", 32)));
            Console.Write(key is 't' or 'T' ? Green : Magenta);
        }
    }

    public static void Run(string report, bool windowCapture)
    {
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        using var done = new CancellationTokenSource();
        var measurement = Measure(report, windowCapture);
        _ = measurement.ContinueWith(_ => done.Cancel(), TaskScheduler.Default);
        Dispatcher.UIThread.MainLoop(done.Token);
        measurement.GetAwaiter().GetResult();
    }

    private static async Task Measure(string report, bool windowCapture)
    {
        using var host = new SessionHost();
        var profile = new Profile("Echo", Environment.ProcessPath!, ["--echo"]);
        var terminal = new TerminalControl(profile, host);
        var window = new Window { Content = terminal, Width = 640, Height = 360, Topmost = !windowCapture, ShowActivated = !windowCapture, ShowInTaskbar = false };
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(60, 70);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!);
        using var results = new StreamWriter(report) { AutoFlush = true };
        results.WriteLine("effect,workload,sample,ms");

        try
        {
            window.Show();
            terminal.StartSession();
            await Task.Delay(300);
            PixelPoint Marker() => terminal.PointToScreen(new Point(TerminalControl.Padding + 3, Math.Round(TerminalControl.Padding * 0.75) + 4));
            var hwnd = window.TryGetPlatformHandle()!.Handle;
            if (!GetClientRect(hwnd, out var clientBounds)) throw new InvalidOperationException("Missing window bounds.");
            using var probe = new DesktopPixel(windowCapture ? clientBounds.Right : 1, windowCapture ? clientBounds.Bottom : 1);

            Task<long> WaitForPixel(bool green, PixelPoint point) => Task.Run(() =>
            {
                var timer = Stopwatch.StartNew();
                uint color = 0;
                bool ownsPixel = false;
                while (timer.Elapsed < TimeSpan.FromSeconds(8))
                {
                    ownsPixel = GetAncestor(WindowFromPoint(new ScreenPoint(point.X, point.Y)), 2) == hwnd;
                    if (ownsPixel || windowCapture)
                    {
                        color = windowCapture ? probe.ReadWindow(hwnd, point.X, point.Y) : probe.Read(point.X, point.Y);
                        var red = color & 255;
                        var g = color >> 8 & 255;
                        var blue = color >> 16 & 255;
                        if (green ? g > 210 && red < 45 && blue < 45 : red > 210 && blue > 210 && g < 45) return Stopwatch.GetTimestamp();
                    }
                    Thread.Sleep(1);
                }
                throw new TimeoutException($"Desktop marker timed out at {point}, owns pixel {ownsPixel}, last RGB {color:X6}, expected {(green ? "green" : "magenta")}.");
            });

            await WaitForPixel(true, Marker());
            foreach (var effect in new[] { "none", "rain", "grass" })
            {
                terminal.ApplyProfile(profile with { Effect = effect });
                await Task.Delay(300);
                foreach (var scroll in new[] { false, true })
                {
                    var values = new List<double>();
                    var workload = scroll ? "scroll-32-lines" : "type";
                    for (int i = 0; i < 110; i++)
                    {
                        var green = (i & 1) == 1;
                        var key = green ? "t" : "s";
                        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = scroll ? key.ToUpperInvariant() : key };
                        var point = Marker();
                        var start = Stopwatch.GetTimestamp();
                        terminal.RaiseEvent(input);
                        var observed = await WaitForPixel(green, point);
                        var ms = Stopwatch.GetElapsedTime(start, observed).TotalMilliseconds;
                        if (i == 0) Console.WriteLine($"{effect} {workload} warm-up echo observed after {ms:F1} ms");
                        if (i < 10) continue;
                        values.Add(ms);
                        results.WriteLine(FormattableString.Invariant($"{effect},{workload},{i - 9},{ms:F3}"));
                    }
                    values.Sort();
                    Console.WriteLine($"{effect} {workload} median {values[49]:F1} ms, p99 {values[98]:F1} ms");
                }
            }
        }
        finally { window.Close(); }
    }

    private sealed class DesktopPixel : IDisposable
    {
        private readonly nint _desktop = GetDC(0);
        private readonly nint _memory, _bitmap, _previous;
        public DesktopPixel(int width, int height)
        {
            _memory = CreateCompatibleDC(_desktop);
            _bitmap = CreateCompatibleBitmap(_desktop, width, height);
            _previous = SelectObject(_memory, _bitmap);
        }
        public uint ReadWindow(nint hwnd, int x, int y)
        {
            var client = new ScreenPoint(x, y);
            if (!ScreenToClient(hwnd, ref client)) throw new InvalidOperationException("Missing client coordinates.");
            if (!PrintWindow(hwnd, _memory, 3)) throw new InvalidOperationException("Window readback failed.");
            return GetPixel(_memory, client.X, client.Y);
        }
        public uint Read(int x, int y)
        {
            if (!BitBlt(_memory, 0, 0, 1, 1, _desktop, x, y, 0x00CC0020)) throw new InvalidOperationException("Desktop readback failed.");
            return GetPixel(_memory, 0, 0);
        }
        public void Dispose()
        {
            SelectObject(_memory, _previous);
            DeleteObject(_bitmap);
            DeleteDC(_memory);
            ReleaseDC(0, _desktop);
        }
    }
    [DllImport("user32")] private static extern bool ScreenToClient(nint hwnd, ref ScreenPoint point);
    [DllImport("user32")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out NativeRect bounds);
    [DllImport("gdi32")] private static extern bool BitBlt(nint target, int x, int y, int w, int h, nint source, int sx, int sy, uint raster);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [StructLayout(LayoutKind.Sequential)] private readonly record struct ScreenPoint(int X, int Y);
    [DllImport("user32")] private static extern nint WindowFromPoint(ScreenPoint point);
    [DllImport("user32")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32")] private static extern uint GetPixel(nint dc, int x, int y);
    [DllImport("kernel32")] private static extern nint GetStdHandle(int handle);
    [DllImport("kernel32")] private static extern bool GetConsoleMode(nint handle, out uint mode);
    [DllImport("kernel32")] private static extern bool SetConsoleMode(nint handle, uint mode);
}
