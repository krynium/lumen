using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using MyConsole;
using MyConsole.Profiles;

public class SessionTests
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Fact]
    public async Task Closing_nested_panes_preserves_the_surviving_shell()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(SessionTests));
        await ui.Dispatch(() =>
        {
            var windows = OperatingSystem.IsWindows();
            var profile = windows
                ? new Profile("test", Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/q"])
                : new Profile("test", "/bin/sh", ["-i"]);
            var panes = new PaneContainer(profile);
            var window = new Window { Content = panes, Width = 800, Height = 500 };
            var emptied = 0;
            panes.Emptied += () => emptied++;
            try
            {
                window.Show();
                panes.AnnounceFirstPane();
                var survivor = panes.Active;
                var manual = panes.Split(true, profile);
                var natural = panes.Split(false, profile);
                natural.SendText("exit", enter: true);
                Until(() => panes.Terminals.Count == 2);
                panes.ClosePane(natural);
                panes.ClosePane(manual);
                panes.ClosePane(manual);
                Assert.Same(survivor, Assert.Single(panes.Terminals));
                window.Content = null;
                Dispatcher.UIThread.RunJobs();
                window.Content = panes;
                survivor.SendText(windows ? "set answer=alive" : "answer=alive", enter: true);
                survivor.SendText(windows ? "echo reply-%answer%" : "echo reply-$answer", enter: true);
                Until(() => survivor.TailText(20).Contains("reply-alive"));
                Assert.Equal(0, emptied);
                survivor.SendText("exit", enter: true);
                Until(() => emptied == 1);
                panes.ClosePane(survivor);
                Assert.Equal(1, emptied);
            }
            finally { panes.CloseAll(); window.Close(); }
        }, CancellationToken.None);
    }

    private static void Until(Func<bool> predicate)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (!predicate() && timer.Elapsed < TimeSpan.FromSeconds(6))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }
        Assert.True(predicate());
    }

    [Fact]
    public void Quiet_and_waiting_belong_to_the_pane_that_produced_output()
    {
        var agent = new PaneActivity();
        var build = new PaneActivity();
        var start = DateTime.UnixEpoch;
        for (int i = 0; i <= 8; i++)
        {
            agent.Output(start.AddSeconds(i));
            build.Output(start.AddSeconds(i));
        }
        var now = start.AddSeconds(11);
        Assert.Equal("may be waiting for your answer", agent.OnQuiet(now, 8, () => "Proceed?"));
        Assert.Equal("has gone quiet", build.OnQuiet(now, 8, () => "compiling"));
        Assert.Null(build.OnQuiet(now.AddMinutes(1), 8, () => "compiling"));
        agent.Output(now);
        agent.EndBurst();
        Assert.Null(agent.OnQuiet(now.AddSeconds(10), 8, () => "finished"));
    }

    [Fact]
    public void Explicit_links_and_source_references_have_distinct_launch_targets()
    {
        Assert.Null(TerminalLink.Web("file:///local/example.txt"));
        Assert.Null(TerminalLink.Web("example-tool:action"));
        Assert.Null(TerminalLink.Web("sample.exe"));
        var web = TerminalLink.Web("https://example.org/test")!.StartInfo()!;
        Assert.Equal("https://example.org/test", web.FileName);
        var file = Path.GetTempFileName();
        try
        {
            var editor = TerminalLink.LocalReference(Path.GetFileName(file) + ":12:3", 2, Path.GetDirectoryName(file))!.StartInfo()!;
            Assert.False(editor.UseShellExecute);
            Assert.NotEqual(file, editor.FileName);
            Assert.Contains(editor.ArgumentList, arg => arg == file || arg == file + ":12:3");
        }
        finally { File.Delete(file); }
    }
}
