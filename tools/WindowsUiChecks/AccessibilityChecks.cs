using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using MyConsole;
using MyConsole.Profiles;
using MyConsole.Sessions;

internal static class AccessibilityChecks
{
    // A separate UI Automation client uses the same out-of-process Windows API as a screen reader.
    internal static void Run()
    {
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        using var host = new SessionHost();
        var profile = new Profile("Left", Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/q"]);
        var panes = new PaneContainer(host, new ShellPane(profile.Name), _ => profile, false);
        var window = new Window { Title = "Lumen accessibility check", Width = 800, Height = 400, Content = panes };
        try
        {
            window.Show();
            panes.StartPanes();
            var left = panes.Active;
            var right = panes.Split(true, profile with { Name = "Right", Id = Guid.NewGuid() });
            left.SendText("for /L %i in (1,1,40) do @echo earlier-output-%i", enter: true);
            left.SendText("prompt lumen-review$G", enter: true);
            right.SendText("echo second-pane-marker", enter: true);
            PumpUntil(() => left.TailText(5).Contains("lumen-review>") && right.TailText(8).Contains("second-pane-marker"));
            window.Activate();
            left.Focus();
            PumpUntil(() => left.IsFocused);
            Check("left");
            left.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.A, KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift });
            Check("selection");
            right.Focus();
            PumpUntil(() => right.IsFocused);
            Check("right");
        }
        finally { panes.CloseAll(); window.Close(); }

        void Check(string phase)
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("--uia-client");
            start.ArgumentList.Add(window.TryGetPlatformHandle()!.Handle.ToString());
            start.ArgumentList.Add(phase);
            using var client = Process.Start(start)!;
            try { PumpUntil(() => client.HasExited); }
            finally { if (!client.HasExited) client.Kill(); }
            if (client.ExitCode != 0) throw new InvalidOperationException($"UI Automation check failed for {phase}.");
            Console.WriteLine($"Windows UI Automation passed: {phase}");
        }
    }

    private static void PumpUntil(Func<bool> ready)
    {
        var timeout = Stopwatch.StartNew();
        while (!ready() && timeout.Elapsed < TimeSpan.FromSeconds(15))
        {
            using var tick = new CancellationTokenSource(25);
            Dispatcher.UIThread.MainLoop(tick.Token);
        }
        if (!ready()) throw new TimeoutException("Windows accessibility check timed out.");
    }

    internal static void Read(nint handle, string phase)
    {
        var root = AutomationElement.FromHandle(handle);
        var expected = phase == "right" ? "Right terminal" : "Left terminal";
        var pane = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, expected))
            ?? throw new InvalidOperationException($"Windows could not discover {expected}.");
        if (phase == "left") pane.SetFocus();
        if (pane.Current.ControlType != ControlType.Document || !pane.Current.HasKeyboardFocus)
            throw new InvalidOperationException($"Windows reported {pane.Current.ControlType.ProgrammaticName} {pane.Current.ClassName}, focus {pane.Current.HasKeyboardFocus}.");
        var pattern = (ValuePattern)pane.GetCurrentPattern(ValuePattern.Pattern);
        if (!pattern.Current.IsReadOnly) throw new InvalidOperationException("Transcript must be read-only.");
        if (phase == "right")
        {
            if (!pattern.Current.Value.Contains("second-pane-marker")) throw new InvalidOperationException("Wrong focused transcript.");
            return;
        }
        if (!pattern.Current.Value.Contains("lumen-review>") || !pane.Current.ItemStatus.Contains("column"))
            throw new InvalidOperationException($"Prompt or caret missing from {expected}: {pane.Current.ItemStatus}");
        if (phase == "selection" && !pane.Current.ItemStatus.Contains("Selected text:"))
            throw new InvalidOperationException("Windows could not read the selection.");
        var history = pane.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, "earlier-output-1"));
        if (history is null || history.Current.ControlType != ControlType.Text)
            throw new InvalidOperationException("Windows could not read a line in scrollback.");
    }
}
