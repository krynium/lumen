using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MyConsole.Sessions;
using System.Text;
using MyConsole;
using MyConsole.Profiles;

[Collection("Avalonia")]
public class SessionTests
{
    [Fact]
    public async Task Named_workspace_runs_exact_task_arguments_and_restarts_only_that_pane()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            using var host = new SessionHost();
            using var dir = new TemporaryConfig();
            var path = Path.Combine(dir.Path, "profiles.json");
            var profile = Shell;
            File.WriteAllText(path, ProfileFile.Serialize(new ProfileSet([profile], profile.Name)));
            var script = Path.Combine(dir.Path, OperatingSystem.IsWindows() ? "task with space.ps1" : "task with space.sh");
            File.WriteAllText(script, OperatingSystem.IsWindows()
                ? "[Console]::WriteLine($args[0]); [IO.File]::AppendAllText((Join-Path $pwd runs), 'x'); exit 7"
                : "echo \"$1\"; printf x >> runs; exit 7");
            var task = OperatingSystem.IsWindows()
                ? new PaneTask("Tests", "powershell.exe", ["-NoProfile", "-File", script, "two words"], dir.Path)
                : new PaneTask("Tests", "/bin/sh", [script, "two words"], dir.Path);
            var layout = new SplitPane(true, .5, new ShellPane(profile.Name), new ShellPane(profile.Name, Active: true, Task: task));
            Library.Save(Library.WorkspacesPath(path), new List<Workspace> { new("Project", [new(profile.Name, Layout: layout)]) });
            var window = new MainWindow(host, false, path);
            try
            {
                window.Show();
                void Open()
                {
                    MainWindow.Commands.Palette.Run(window);
                    var palette = window.GetVisualDescendants().OfType<CommandPalette>().Single();
                    var item = palette.GetVisualDescendants().OfType<ListBox>().Single().Items.OfType<PaletteItem>().Single(i => i.Title == "Workspace: Project");
                    item.Run();
                    palette.Close();
                }
                Open();
                var group = window.GetVisualDescendants().OfType<PaneContainer>().Single(p => p.HasSplits);
                var neighbor = group.Terminals[0].SessionId;
                void WaitForExit()
                {
                    var elapsed = System.Diagnostics.Stopwatch.StartNew();
                    while (group.Active.TaskExitCode is null && elapsed.Elapsed.TotalSeconds < 10)
                    {
                        using var tick = new CancellationTokenSource(20);
                        Dispatcher.UIThread.MainLoop(tick.Token);
                    }
                    Assert.Equal(7, group.Active.TaskExitCode);
                    Assert.Contains("two words", group.Active.TailText(10));
                }
                WaitForExit();
                var original = group.Active.SessionId;
                Open();
                Assert.Equal(2, window.GetVisualDescendants().OfType<PaneContainer>().Count());
                Assert.Equal("x", File.ReadAllText(Path.Combine(dir.Path, "runs")));
                group.RestartTask();
                WaitForExit();
                Assert.NotEqual(original, group.Active.SessionId);
                Assert.Equal(neighbor, group.Terminals[0].SessionId);
                Assert.Equal("xx", File.ReadAllText(Path.Combine(dir.Path, "runs")));
                var saved = Assert.IsType<ShellPane>(Assert.IsType<SplitPane>(group.Capture(false)).Second);
                Assert.Equal(task.Args, saved.Task!.Args);
                Assert.Equal(dir.Path, saved.Task.Cwd);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Palette_finds_a_failed_command_from_another_pane_and_opens_its_output()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            using var host = new SessionHost();
            using var dir = new TemporaryConfig();
            var path = Path.Combine(dir.Path, "profiles.json");
            File.WriteAllText(path, ProfileFile.Serialize(new ProfileSet([Shell], Shell.Name)));
            var window = new MainWindow(host, false, path);
            try
            {
                window.Show();
                var emitter = host.Sessions.Single();
                MainWindow.Commands.SplitDown.Run(window);
                emitter.Emulator.Feed("\e]133;A\a\e]133;C;cmd64=YnVpbGQ=;\abroken widget\r\n\e]133;D;3\a"u8);
                MainWindow.Commands.Palette.Run(window);
                var palette = window.GetVisualDescendants().OfType<CommandPalette>().Single();
                palette.GetVisualDescendants().OfType<TextBox>().Single().Text = "failed widget";
                Dispatcher.UIThread.RunJobs();
                var items = palette.GetVisualDescendants().OfType<ListBox>().Single().Items.OfType<PaletteItem>();
                var hit = Assert.Single(items);
                Assert.Equal("build", hit.Title);
                hit.Run();
                var detail = Assert.Single(window.OwnedWindows);
                Assert.Contains("broken widget", detail.GetVisualDescendants().OfType<TextBox>().Single().Text);
                detail.Close();
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Find_bar_updates_a_wrapped_query_while_the_shell_keeps_writing()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            using var host = new SessionHost();
            using var dir = new TemporaryConfig();
            var profiles = Path.Combine(dir.Path, "profiles.json");
            File.WriteAllText(profiles, ProfileFile.Serialize(new ProfileSet([Shell], Shell.Name)));
            var window = new MainWindow(host, false, profiles) { Width = 420, Height = 300 };
            try
            {
                window.Show();
                var pane = window.GetVisualDescendants().OfType<PaneContainer>().Single().Active;
                var suffix = new string('x', 92);
                pane.SendText(OperatingSystem.IsWindows() ? "set suffix=" + suffix : "suffix=" + suffix, true);
                var print = OperatingSystem.IsWindows() ? "echo wrapped-%suffix%" : "echo wrapped-$suffix";
                pane.SendText(print, true);
                MainWindow.Commands.Find.Run(window);
                var box = window.FindControl<TextBox>("FindBox")!;
                var count = window.FindControl<TextBlock>("FindCount")!;
                void ExpectCount(string expected)
                {
                    var elapsed = System.Diagnostics.Stopwatch.StartNew();
                    while (count.Text != expected && elapsed.Elapsed < TimeSpan.FromSeconds(6))
                    {
                        using var tick = new CancellationTokenSource(25);
                        Dispatcher.UIThread.MainLoop(tick.Token);
                    }
                    Assert.Equal(expected, count.Text);
                }
                box.Text = "wrapped-" + suffix;
                ExpectCount("1 of 1");
                pane.SendText(print, true);
                ExpectCount("1 of 2");
                window.Width = 730;
                window.UpdateLayout();
                ExpectCount("1 of 2");
                box.Text = "[";
                window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("FindRegex")!.IsChecked = true;
                ExpectCount("Regex error");
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Split_down_shortcut_and_palette_use_the_same_action()
    {
        var commands = MainWindow.Commands.All;
        foreach (bool mac in new[] { true, false })
        {
            var shortcuts = commands.Select(c => c.Shortcut(mac)).Where(k => k.Length > 0).ToArray();
            Assert.Equal(shortcuts.Length, shortcuts.Distinct().Count());
        }
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            using var host = new SessionHost();
            using var dir = new TemporaryConfig();
            var profiles = Path.Combine(dir.Path, "profiles.json");
            File.WriteAllText(profiles, ProfileFile.Serialize(new ProfileSet([Shell], Shell.Name)));
            var window = new MainWindow(host, false, profiles);
            try
            {
                window.Show();
                var panes = window.GetVisualDescendants().OfType<PaneContainer>().Single();
                var command = MainWindow.Commands.SplitDown;
                Assert.Equal("Ctrl+Shift+E", command.Shortcut(false));
                if (OperatingSystem.IsWindows())
                    window.KeyPress(Key.E, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.E, null);
                else command.Run(window);
                Assert.False(Assert.IsType<SplitPane>(panes.Capture(false)).SideBySide);
                Assert.Equal(2, panes.Terminals.Count);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Closing_nested_panes_preserves_the_surviving_shell()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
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
                panes.StartPanes();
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

    private static Profile Shell => OperatingSystem.IsWindows()
        ? new Profile("test", Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/q"])
        : new Profile("test", "/bin/sh", ["-i"]);

    [Fact]
    public async Task Moving_a_live_terminal_between_displays_updates_the_pixel_and_character_grids()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            using var host = new SessionHost();
            var panes = new PaneContainer(host, new ShellPane("test"), _ => Shell, false);
            var window = new Window { Width = 601, Height = 347, Content = panes };
            try
            {
                window.SetRenderScaling(1);
                window.Show();
                panes.StartPanes();
                var emulator = Assert.Single(host.Sessions).Emulator;
                var initial = emulator.CellPixels;
                foreach (var scale in new[] { 1.25, 1.5, 2.0, 1.0 })
                {
                    window.SetRenderScaling(scale);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var (width, height) = emulator.CellPixels;
                    Assert.InRange(width, initial.Width * scale - 1, initial.Width * scale + 1);
                    Assert.InRange(height, initial.Height * scale - 2, initial.Height * scale + 1);
                    var padding = TerminalControl.Padding;
                    var available = panes.Active.Bounds.Size * scale;
                    var cols = ((int)Math.Round(available.Width) - 2 * (int)Math.Round(padding * scale)) / width;
                    var rows = ((int)Math.Round(available.Height) - 2 * (int)Math.Round(Math.Round(padding * 0.75) * scale)) / height;
                    Assert.Equal((cols, rows), (emulator.Buffer.Cols, emulator.Buffer.Rows));
                }
            }
            finally { panes.CloseAll(); window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public async Task Settings_keeps_the_terminal_visible_when_resizing_to_the_minimum_window(double scale)
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            using var host = new SessionHost();
            using var dir = new TemporaryConfig();
            var profiles = Path.Combine(dir.Path, "profiles.json");
            File.WriteAllText(profiles, ProfileFile.Serialize(new ProfileSet([Shell], Shell.Name)));
            var window = new MainWindow(host, restore: false, profilesPath: profiles);
            try
            {
                window.SetRenderScaling(scale);
                window.Show();
                window.FindControl<Button>("SettingsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var dock = window.FindControl<Border>("SettingsDock")!;
                var terminal = window.FindControl<Grid>("TerminalArea")!;
                if (OperatingSystem.IsWindows())
                    window.KeyPress(Key.F, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.F, null);

                foreach (var (width, height, stacked) in new[] { (710, 420, false), (420, 240, true), (980, 600, false) })
                {
                    window.Width = width;
                    window.Height = height;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Assert.True(dock.IsVisible);
                    Assert.Equal(stacked ? 1 : 0, Grid.GetRow(dock));
                    Assert.True(terminal.Bounds.Width > 0 && terminal.Bounds.Height > 0);
                    if (OperatingSystem.IsWindows())
                    {
                        var close = window.FindControl<Button>("FindClose")!;
                        Assert.True(close.IsEffectivelyVisible);
                        var point = close.TranslatePoint(default, terminal)!.Value;
                        Assert.InRange(point.X, 0, terminal.Bounds.Width - close.Bounds.Width);
                        Assert.InRange(point.Y, 0, terminal.Bounds.Height - close.Bounds.Height);
                    }
                }
                if (OperatingSystem.IsWindows())
                {
                    window.FindControl<TextBox>("FindBox")!.Focus();
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    Assert.False(window.FindControl<Border>("FindBar")!.IsVisible);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Window_restore_reconnects_a_pinned_shell_and_recreates_the_other_split()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            using var host = new SessionHost();
            using var dir = new TemporaryConfig();
            var profile = Shell with { Cwd = dir.Path };
            var profilesPath = Path.Combine(dir.Path, "profiles.json");
            File.WriteAllText(profilesPath, ProfileFile.Serialize(new ProfileSet([profile], profile.Name)));
            var sessionFile = Path.Combine(dir.Path, "session.json");
            // The legacy flat tab file remains a valid launch recipe.
            File.WriteAllText(sessionFile, """[{"Profile":"test"}]""");
            var first = new MainWindow(host, profilesPath: profilesPath);
            first.Show();
            var panes = first.GetVisualDescendants().OfType<PaneContainer>().Single();
            var left = panes.Active;
            left.KeepRunning = true;
            left.SendText(OperatingSystem.IsWindows() ? "set lumen_value=preserved" : "lumen_value=preserved", enter: true);
            panes.Split(true, profile);
            panes.Split(false, profile);
            var ids = panes.Terminals.Select(t => t.SessionId).ToArray();
            Assert.All(ids, id => Assert.NotNull(id));
            var outer = Assert.IsType<Grid>(panes.Child);
            outer.ColumnDefinitions[0].Width = new GridLength(3, GridUnitType.Star);
            outer.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
            Dispatcher.UIThread.RunJobs();
            left.Focus();
            panes.ToggleZoom();
            var recipe = Assert.IsType<SplitPane>(panes.Capture(includeSessionIds: false));
            Assert.Equal(0.75, recipe.FirstShare);
            var savedLeft = Assert.IsType<ShellPane>(recipe.First);
            Assert.True(savedLeft.Active);
            Assert.Null(savedLeft.SessionId);
            Assert.False(Assert.IsType<SplitPane>(recipe.Second).SideBySide);
            first.Close();
            Assert.Equal(ids[0], Assert.Single(host.Detached).Id);
            var stored = Assert.Single(Library.Load<WorkspaceTab>(sessionFile));
            Assert.Equal(ids[0], ((ShellPane)((SplitPane)stored.Layout!).First).SessionId);

            // Opening the same layout as a named recipe must leave the detached shell available.
            var fresh = new PaneContainer(host, stored.Layout!, _ => profile, reconnect: false);
            fresh.StartPanes();
            Assert.DoesNotContain(ids[0], fresh.Terminals.Select(t => t.SessionId));
            fresh.CloseAll();
            Assert.Equal(ids[0], Assert.Single(host.Detached).Id);

            var second = new MainWindow(host, profilesPath: profilesPath);
            second.Show();
            Dispatcher.UIThread.RunJobs();
            var restored = second.GetVisualDescendants().OfType<PaneContainer>().Single();
            Assert.Equal(3, restored.Terminals.Count);
            Assert.Equal(ids[0], restored.Active.SessionId);
            Assert.NotEqual(ids[1], restored.Terminals[1].SessionId);
            Assert.NotEqual(ids[2], restored.Terminals[2].SessionId);
            Assert.Equal(recipe, restored.Capture(includeSessionIds: false));
            restored.Active.SendText(OperatingSystem.IsWindows() ? "echo restored-%lumen_value%" : "echo restored-$lumen_value", enter: true);
            Until(() => restored.Active.TailText(20).Contains("restored-preserved"));
            restored.ClosePane(restored.Active);
            second.Close();
            Assert.Equal(0, host.Count);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Detached_session_drains_final_output_and_rejects_released_writers()
    {
        using var host = new SessionHost();
        using var first = host.Create(Shell, 80, 24);
        var session = Assert.Single(host.Sessions);
        Assert.Same(first.Session, session);
        Assert.Null(host.TryAttach(session.Id));
        first.Dispose();
        var owners = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => host.TryAttach(session.Id))));
        using var owner = Assert.Single(owners.OfType<SessionAttachment>());
        Assert.Same(session, owner.Session);
        first.Resize(43, 13);
        Assert.Equal(80, owner.Emulator.Buffer.Cols);
        first.Terminate();
        first.Send(Encoding.UTF8.GetBytes("exit 1\r"));
        owner.Send(Encoding.UTF8.GetBytes(OperatingSystem.IsWindows()
            ? "set ending=drained\recho tail-%ending%\rexit 7\r"
            : "ending=drained\recho tail-$ending\rexit 7\r"));
        owner.Dispose();
        Assert.Equal(7, await session.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(SpinWait.SpinUntil(() => host.Count == 0, TimeSpan.FromSeconds(3)));
        Assert.Null(host.TryAttach(session.Id));
        lock (session.Emulator.SyncRoot)
        {
            var b = session.Emulator.Buffer;
            var output = string.Join("\n", Enumerable.Range(0, b.Rows + b.ScrollbackCount).Select(row =>
                string.Concat(Enumerable.Range(0, b.Cols).Select(col => b.CellAtLine(row, col).Char.ToString()))));
            Assert.Contains("tail-drained", output);
        }
    }

    [Fact]
    public void Second_launch_is_acknowledged_by_the_resident_instance()
    {
        var key = Guid.NewGuid().ToString();
        var received = 0;
        using (var first = InstanceActivation.Acquire(key)!)
        {
            Assert.NotNull(first);
            first.Listen(() => { Interlocked.Increment(ref received); return Task.CompletedTask; });
            var next = Task.Run(() => InstanceActivation.Acquire(key)).GetAwaiter().GetResult();
            Assert.Null(next);
            Assert.Equal(1, received);
        }
        using var replacement = InstanceActivation.Acquire(key);
        Assert.NotNull(replacement);
    }

    private sealed class TemporaryConfig : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("lumen-workspace-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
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
