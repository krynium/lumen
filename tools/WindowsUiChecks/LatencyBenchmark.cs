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
using MyConsole.Rendering;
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

    public static void Noise()
    {
        var batch = string.Concat(Enumerable.Repeat("compiling background module\r\n", 16));
        while (true) { Console.Write(batch); Thread.Sleep(16); }
    }

    public static void Run(string report, bool windowCapture, string? effectFilter = null)
    {
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        using var done = new CancellationTokenSource();
        var measurement = Measure(report, windowCapture, effectFilter);
        _ = measurement.ContinueWith(_ => done.Cancel(), TaskScheduler.Default);
        Dispatcher.UIThread.MainLoop(done.Token);
        measurement.GetAwaiter().GetResult();
    }

    private static async Task Measure(string report, bool windowCapture, string? effectFilter)
    {
        var config = Directory.CreateTempSubdirectory("lumen-latency-");
        Environment.SetEnvironmentVariable("LUMEN_CONFIG_DIR", config.FullName);
        using var host = new SessionHost(BrokerClient.ForCurrentExecutable(ProfileStore.DefaultPath, typeof(Program).Assembly.Location));
        var profile = new Profile("Echo", Environment.ProcessPath!, ["--echo"]);
        var terminal = new TerminalControl(profile, host);
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,0"), Children = { terminal } };
        var window = new Window { Content = columns, Width = 640, Height = 360, Topmost = !windowCapture, ShowActivated = !windowCapture, ShowInTaskbar = false };
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(60, 70);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!);
        using var results = new StreamWriter(report) { AutoFlush = true };
        results.WriteLine("effect,workload,sample,ms");
        using var summary = new StreamWriter(Path.ChangeExtension(report, "summary.csv")) { AutoFlush = true };
        summary.WriteLine("effect,workload,samples,p50_ms,p99_ms,capture");
        TerminalControl? neighbor = null;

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
                        var red = (int)(color & 255);
                        var g = (int)(color >> 8 & 255);
                        var blue = (int)(color >> 16 & 255);
                        // Neon brightens the marker's other channels while preserving its hue.
                        var separation = green ? g - Math.Max(red, blue) : Math.Min(red, blue) - g;
                        if (separation > 60) return Stopwatch.GetTimestamp();
                    }
                    Thread.Sleep(1);
                }
                throw new TimeoutException($"Desktop marker timed out at {point}, owns pixel {ownsPixel}, last RGB {color:X6}, expected {(green ? "green" : "magenta")}.");
            });

            await WaitForPixel(true, Marker());
            var scenarios = RenderEffects.All.Select(e => (e.Id, Profile: profile with { Effect = e.Id }))
                .OrderBy(s => s.Id, StringComparer.Ordinal)
                .Prepend(("none", profile)).Append(("glasswater-cove+rain", profile with
                { EffectStack = [new EffectLayer("glasswater-cove"), new EffectLayer("rain")] }));
            if (RenderEffects.Find("glasswater-cove") is null || RenderEffects.Find("rain") is null)
                throw new InvalidOperationException("The stacked benchmark needs the bundled cove and rain plugins.");
            if (effectFilter is not null)
            {
                var requested = effectFilter.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var unknown = requested.Except(scenarios.Select(s => s.Item1), StringComparer.OrdinalIgnoreCase).ToArray();
                if (requested.Count == 0 || unknown.Length > 0) throw new ArgumentException("Unknown or empty effect selection: " + string.Join(", ", unknown));
                scenarios = scenarios.Where(s => requested.Contains(s.Item1));
            }
            foreach (var (effect, settings) in scenarios)
            {
                terminal.ApplyProfile(settings);
                await Task.Delay(300);
                await WaitForPixel(true, Marker());
                foreach (var workload in new[] { "type", "scroll-32-lines", "split-noisy-neighbor" })
                {
                    TerminalSession? noise = null;
                    long noiseStartLine = 0;
                    var scroll = workload == "scroll-32-lines";
                    if (workload == "split-noisy-neighbor")
                    {
                        columns.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
                        neighbor = new TerminalControl(profile with { Name = "Build output", Args = ["--noise"] }, host);
                        Grid.SetColumn(neighbor, 1);
                        columns.Children.Add(neighbor);
                        neighbor.StartSession();
                        var ready = Stopwatch.StartNew();
                        while (!neighbor.TailText(12).Contains("compiling") && ready.Elapsed.TotalSeconds < 8) await Task.Delay(50);
                        if (!neighbor.TailText(12).Contains("compiling")) throw new IOException("No output from split-pane workload.");
                        noise = host.Sessions.Single(s => s.Id == neighbor.SessionId);
                        lock (noise.Emulator.SyncRoot) noiseStartLine = noise.Emulator.Buffer.PushedTotal;
                    }
                    var values = new List<double>();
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
                    if (noise is not null)
                        lock (noise.Emulator.SyncRoot)
                            if (noise.Emulator.Buffer.PushedTotal <= noiseStartLine || noise.Completion.IsCompleted)
                                throw new IOException("The split-pane workload stopped producing output.");
                    values.Sort();
                    var median = (values[49] + values[50]) / 2;
                    var p99 = values[98];
                    summary.WriteLine(FormattableString.Invariant($"{effect},{workload},{values.Count},{median:F3},{p99:F3},{(windowCapture ? "window" : "desktop")}"));
                    Console.WriteLine($"{effect} {workload} median {median:F1} ms, p99 {p99:F1} ms");
                    if (neighbor is not null)
                    {
                        neighbor.CloseSession();
                        columns.Children.Remove(neighbor);
                        neighbor = null;
                        columns.ColumnDefinitions[1].Width = new GridLength(0);
                        await Task.Delay(150);
                    }
                }
            }
        }
        finally
        {
            neighbor?.CloseSession(); terminal.CloseSession(); window.Close();
            config.Delete(true);
        }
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
