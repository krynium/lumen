using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Automation;
using Avalonia;
using MyConsole;
using MyConsole.Profiles;

internal static class RestartCheck
{
    public static void StartWindow()
    {
        var folder = Path.GetDirectoryName(ProfileStore.DefaultPath)!;
        using var end = new Timer(_ =>
        {
            // Simulate an abrupt desktop exit without invoking any Avalonia Closing or Exit callbacks.
            if (File.Exists(Path.Combine(folder, "disconnect"))) Environment.Exit(0);
        }, null, 50, 50);
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime([]);
    }

    public static void Worker()
    {
        File.AppendAllLines("starts.txt", [Environment.ProcessId.ToString()]);
        Console.WriteLine($"before-restart-{Environment.ProcessId}");
        for (int i = 1; i <= 100; i++) Console.WriteLine($"scrollback-line-{i}");
        while (!File.Exists("proceed")) Thread.Sleep(80);
        Console.WriteLine($"command-completed-{Environment.ProcessId}");
        if (File.Exists("exit-offline")) { Environment.ExitCode = 7; return; }
        while (!File.Exists("finish")) Thread.Sleep(80);
    }

    public static void Run(string application)
    {
        Run(application, false);
        Run(application, true);
    }

    private static void Run(string application, bool exitOffline)
    {
        var dir = Directory.CreateTempSubdirectory("lumen-restart-");
        var profile = new Profile("Reconnect test", Environment.ProcessPath!, ["--restart-worker"], dir.FullName);
        File.WriteAllText(Path.Combine(dir.FullName, "profiles.json"), ProfileFile.Serialize(new ProfileSet([profile], profile.Name)));
        Process Start(string executable, params string[] args)
        {
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
            start.Environment["LUMEN_CONFIG_DIR"] = dir.FullName;
            foreach (var arg in args) start.ArgumentList.Add(arg);
            return Process.Start(start)!;
        }
        void Signal(string name) => File.WriteAllText(Path.Combine(dir.FullName, name), "");
        try
        {
            using var first = Start(Environment.ProcessPath!, "--restart-window");
            WaitForText(first, "scrollback-line-100");
            var pid = File.ReadAllText(Path.Combine(dir.FullName, "starts.txt")).Trim();
            Signal("disconnect");
            if (!first.WaitForExit(10000)) throw new TimeoutException("First window is still running.");
            if (exitOffline) Signal("exit-offline");
            using var child = Process.GetProcessById(int.Parse(pid));
            Signal("proceed");
            if (exitOffline && !child.WaitForExit(5000)) throw new TimeoutException("Worker did not finish offline.");
            using var reopened = Start(Path.GetFullPath(application));
            try
            {
                var transcript = WaitForText(reopened, "command-completed-" + pid);
                if (!transcript.Contains("before-restart-" + pid) || File.ReadAllLines(Path.Combine(dir.FullName, "starts.txt")).Length != 1)
                    throw new InvalidOperationException("Restored window lost scrollback or launched a second shell.");
                if (exitOffline)
                {
                    var wait = Stopwatch.StartNew();
                    while (!reopened.MainWindowTitle.Contains("exit 7") && wait.Elapsed.TotalSeconds < 5)
                    { Thread.Sleep(50); reopened.Refresh(); }
                    if (!reopened.MainWindowTitle.Contains("exit 7")) throw new InvalidOperationException("Restored exit status missing.");
                }
                Console.WriteLine($"Desktop restarted. PID {pid}, scrollback and completion verified through UI Automation. Exited while offline: {exitOffline}.");
            }
            finally { Signal("finish"); reopened.CloseMainWindow(); reopened.WaitForExit(5000); }
        }
        finally
        {
            Signal("disconnect"); Signal("proceed"); Signal("finish");
        }
        using (var client = new MyConsole.Sessions.SessionHost(new MyConsole.Sessions.BrokerClient(
            Path.Combine(dir.FullName, "profiles.json"), () => throw new IOException("Test broker exited unexpectedly."))))
            foreach (var session in client.Detached) client.TryAttach(session.Id)?.Terminate();
        dir.Delete(true);
    }

    private static string WaitForText(Process process, string expected)
    {
        var elapsed = Stopwatch.StartNew();
        string last = "";
        while (elapsed.Elapsed < TimeSpan.FromSeconds(20))
        {
            process.Refresh();
            if (process.HasExited) throw new InvalidOperationException($"Desktop exited with code {process.ExitCode}.");
            var roots = AutomationElement.RootElement.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id));
            foreach (AutomationElement root in roots)
            {
                var pane = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
                if (pane?.GetCurrentPattern(ValuePattern.Pattern) is ValuePattern value)
                {
                    last = value.Current.Value;
                    if (last.Contains(expected)) return last;
                }
            }
            if (roots.Count == 0) last = $"No top-level windows for {process.Id}, handle {process.MainWindowHandle}";
            Thread.Sleep(100);
        }
        throw new TimeoutException($"Desktop transcript did not contain {expected}. Last transcript: {last}");
    }
}
