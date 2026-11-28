using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MyConsole;
using MyConsole.Profiles;
using MyConsole.Sessions;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--restart", var application]) { RestartCheck.Run(application); return; }
        if (args is ["--restart-worker"]) { RestartCheck.Worker(); return; }
        if (args is ["--session-host"]) { BrokerServer.Run(ProfileStore.DefaultPath); return; }
        if (args is ["--restart-window"])
        {
            RestartCheck.StartWindow();
            return;
        }
        if (args is ["--accessibility"]) { AccessibilityChecks.Run(); return; }
        if (args is ["--uia-client", var handle, var phase]) { AccessibilityChecks.Read(nint.Parse(handle), phase); return; }
        if (args is ["--noise"]) { LatencyBenchmark.Noise(); return; }
        if (args is ["--echo"]) { LatencyBenchmark.Echo(); return; }
        if (args is [var mode, var report, ..] && mode is "--latency" or "--window-latency")
        {
            var effects = args switch { [_, _] => null, [_, _, "--effects", var ids] => ids,
                _ => throw new ArgumentException("Use --effects followed by comma-separated effect IDs.") };
            LatencyBenchmark.Run(report, mode == "--window-latency", effects);
            return;
        }
        var output = Directory.CreateDirectory(args[0]);
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        using var sessions = new SessionHost();
        var temp = Directory.CreateTempSubdirectory("lumen-ui-");
        var path = Path.Combine(temp.FullName, "profiles.json");
        var shell = new Profile("Development and integration tests", Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/q"]);
        File.WriteAllText(path, ProfileFile.Serialize(new ProfileSet([shell], shell.Name)));
        var window = new MainWindow(sessions, false, path) { Width = 640, Height = 420, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            Capture("one-tab");
            var add = window.FindControl<Button>("NewTabButton")!;
            for (int i = 1; i < 5; i++) add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.Width = 420;
            window.Height = 240;
            Capture("crowded-restored");
            if (!window.FindControl<Button>("TabListButton")!.IsVisible)
                throw new InvalidOperationException("The compact tab list is inaccessible.");
            window.FindControl<Button>("SettingsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Capture("compact-settings");
        }
        finally { window.Close(); sessions.Dispose(); temp.Delete(true); }

        void Capture(string name)
        {
            using var tick = new CancellationTokenSource(400);
            Dispatcher.UIThread.MainLoop(tick.Token);
            var hwnd = window.TryGetPlatformHandle()!.Handle;
            var gear = window.FindControl<Button>("SettingsButton")!;
            var right = gear.PointToScreen(new Avalonia.Point(gear.Bounds.Width, 0)).X;
            if (!GetWindowRect(hwnd, out var bounds)) throw new InvalidOperationException("Missing window bounds.");
            if (DwmGetWindowAttribute(hwnd, 5, out var caption, 16) == 0 && caption.Right > caption.Left && right > bounds.Left + caption.Left)
                throw new InvalidOperationException("The tab actions overlap the Windows caption buttons.");
            using var bitmap = new Bitmap(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                var dc = graphics.GetHdc();
                try { if (!PrintWindow(hwnd, dc, 2)) throw new InvalidOperationException("Could not capture native chrome."); }
                finally { graphics.ReleaseHdc(dc); }
            }
            bitmap.Save(Path.Combine(output.FullName, name + ".png"), ImageFormat.Png);
            Console.WriteLine($"{name} passed at {window.RenderScaling:P0} display scaling");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out NativeRect rect, int size);
    [DllImport("user32")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
}
