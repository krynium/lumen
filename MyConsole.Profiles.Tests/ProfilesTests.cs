using MyConsole.Profiles;

namespace MyConsole.Profiles.Tests;

public class ProfileFileTests
{
    [Fact]
    public void Saved_and_legacy_workspace_references_follow_a_renamed_profile()
    {
        var original = ProfileFile.Parse(Good).Set!;
        var old = original.Profiles[0];
        var changed = old with { Name = "Build shell" };
        var replacement = new Profile(old.Name, "different-shell", []);
        var file = ProfileFile.Serialize(new ProfileSet([original.Default, changed, replacement], original.Default.Name));
        var reopened = ProfileFile.Parse(file).Set!;
        Assert.Equal(changed.Id, reopened.Find(old.Id, old.Name)!.Id);
        Assert.Equal(changed.Id, reopened.Find(null, old.Name)!.Id);
        Assert.Equal(replacement.Id, reopened.Find(replacement.Id, old.Name)!.Id);
    }

    private const string Good = """
        {
          "defaultProfile": "PowerShell",
          // comments and trailing commas are allowed
          "profiles": [
            { "name": "zsh", "command": "/bin/zsh", "args": ["-l"], "accent": "#5FD38D" },
            { "name": "PowerShell", "command": "/usr/local/bin/pwsh", "background": "#012456", },
          ]
        }
        """;

    [Fact]
    public void Parses_a_good_file()
    {
        var r = ProfileFile.Parse(Good);
        Assert.NotNull(r.Set);
        Assert.Empty(r.Messages);
        Assert.Equal(["zsh", "PowerShell"], r.Set.Profiles.Select(p => p.Name));
        Assert.Equal("PowerShell", r.Set.Default.Name);
        Assert.Equal(["-l"], r.Set.Profiles[0].Args);
        Assert.Equal("#012456", r.Set.Profiles[1].Background);
        Assert.Equal(Profile.DefaultAccent, r.Set.Profiles[1].Accent);
    }

    [Fact]
    public void Invalid_json_is_reported_with_a_line()
    {
        var r = ProfileFile.Parse("{\n  \"profiles\": [ {,\n}");
        Assert.Null(r.Set);
        Assert.Contains("Invalid JSON", r.Messages.Single());
        Assert.Contains("line", r.Messages.Single());
    }

    [Fact]
    public void Missing_profiles_list_is_reported() =>
        Assert.Contains("profiles", ProfileFile.Parse("{}").Messages.Single());

    [Fact]
    public void Bad_entries_are_skipped_but_good_ones_survive()
    {
        var r = ProfileFile.Parse("""
            { "profiles": [
              { "name": "a", "command": "/bin/a" },
              { "name": "", "command": "/bin/x" },
              { "name": "noCommand" },
              { "name": "A", "command": "/bin/dup" },
              { "name": "b", "command": "/bin/b", "accent": "red" }
            ] }
            """);
        Assert.NotNull(r.Set);
        Assert.Equal(["a", "b"], r.Set.Profiles.Select(p => p.Name));
        Assert.Equal(4, r.Messages.Count);
        Assert.Contains(r.Messages, m => m.Contains("duplicate"));
        Assert.Contains(r.Messages, m => m.Contains("#RRGGBB"));
        Assert.Equal(Profile.DefaultAccent, r.Set.Profiles[1].Accent);
    }

    [Fact]
    public void No_valid_profiles_gives_no_set()
    {
        var r = ProfileFile.Parse("""{ "profiles": [ { "name": "x" } ] }""");
        Assert.Null(r.Set);
        Assert.Contains(r.Messages, m => m.Contains("No valid profiles"));
    }

    [Fact]
    public void Unknown_default_falls_back_to_first_with_a_message()
    {
        var r = ProfileFile.Parse("""{ "defaultProfile": "nope", "profiles": [ { "name": "a", "command": "/bin/a" } ] }""");
        Assert.Equal("a", r.Set!.Default.Name);
        Assert.Contains(r.Messages, m => m.Contains("nope"));
    }

    [Fact]
    public void Round_trips()
    {
        var set = ProfileFile.Parse(Good).Set!;
        var again = ProfileFile.Parse(ProfileFile.Serialize(set)).Set!;
        Assert.Equal(set.Profiles.Select(p => (p.Name, p.Command, p.Accent, p.Background)),
                     again.Profiles.Select(p => (p.Name, p.Command, p.Accent, p.Background)));
        Assert.Equal(set.Default.Name, again.Default.Name);
    }
}

public class ProfileAppearanceTests
{
    [Fact]
    public void Parses_font_cursor_image_and_video()
    {
        var r = ProfileFile.Parse("""
            { "profiles": [ {
                "name": "a", "command": "/bin/a",
                "fontFamily": "JetBrains Mono", "fontSize": 16.5, "cursorColor": "#FF00AA",
                "image": { "path": "/pics/bg.png", "opacity": 0.5, "fit": "contain" },
                "video": { "path": "/vids/loop.mp4" }
            } ] }
            """);
        Assert.Empty(r.Messages);
        var p = r.Set!.Profiles[0];
        Assert.Equal("JetBrains Mono", p.FontFamily);
        Assert.Equal(16.5, p.FontSize);
        Assert.Equal("#FF00AA", p.CursorColor);
        Assert.Equal(new BackgroundMedia("/pics/bg.png", 0.5, MediaFit.Contain), p.Image);
        Assert.Equal(new BackgroundMedia("/vids/loop.mp4", 0.35, MediaFit.Cover), p.Video);
    }

    [Fact]
    public void Defaults_apply_when_appearance_is_absent()
    {
        var p = ProfileFile.Parse("""{ "profiles": [ { "name": "a", "command": "/bin/a" } ] }""").Set!.Profiles[0];
        Assert.Null(p.FontFamily);
        Assert.True(p.BoldIntenseText);
        Assert.Equal(Profile.DefaultFontSize, p.FontSize);
        Assert.Null(p.Image);
        Assert.Null(p.Video);
    }

    [Fact]
    public void Explicit_font_sizes_roam_even_when_they_match_the_local_default()
    {
        var automatic = new Profile("auto", "shell", []);
        var chosen = automatic with { Name = "chosen", FontSize = Profile.DefaultFontSize };
        var json = ProfileFile.Serialize(new ProfileSet([automatic, chosen], automatic.Name));
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var profiles = doc.RootElement.GetProperty("profiles");
        Assert.False(profiles[0].TryGetProperty("fontSize", out _));
        Assert.Equal(Profile.DefaultFontSize, profiles[1].GetProperty("fontSize").GetDouble());
    }

    [Fact]
    public void Bad_appearance_values_are_fixed_with_messages()
    {
        var r = ProfileFile.Parse("""
            { "profiles": [ {
                "name": "a", "command": "/bin/a", "fontSize": 500, "cursorColor": "pink",
                "image": { "opacity": 0.5 },
                "video": { "path": "/v.mp4", "opacity": 3, "fit": "sideways" }
            } ] }
            """);
        var p = r.Set!.Profiles[0];
        Assert.Equal(Profile.DefaultFontSize, p.FontSize);
        Assert.Null(p.CursorColor);
        Assert.Null(p.Image);
        Assert.Equal(0.35, p.Video!.Opacity);
        Assert.Equal(MediaFit.Cover, p.Video.Fit);
        Assert.Equal(5, r.Messages.Count);
    }

    [Fact]
    public void Appearance_round_trips()
    {
        var set = new ProfileSet([new Profile("a", "/bin/a", [], FontFamily: "Menlo", FontSize: 18, CursorColor: "#112233",
            Image: new BackgroundMedia("/i.png", 0.2, MediaFit.Center), Video: new BackgroundMedia("/v.mp4", 0.6, MediaFit.Stretch), BoldIntenseText: false)], "a");
        var again = ProfileFile.Parse(ProfileFile.Serialize(set)).Set!.Profiles[0];
        Assert.Equal("Menlo", again.FontFamily);
        Assert.False(again.BoldIntenseText);
        Assert.Equal(18, again.FontSize);
        Assert.Equal("#112233", again.CursorColor);
        Assert.Equal(new BackgroundMedia("/i.png", 0.2, MediaFit.Center), again.Image);
        Assert.Equal(new BackgroundMedia("/v.mp4", 0.6, MediaFit.Stretch), again.Video);
    }
}

public class ShellDetectorTests
{
    private static ShellEnvironment Mac(string? userShell, string[] existing, string[]? etc = null) => new(
        IsWindows: false, UserShell: userShell,
        EtcShells: etc ?? ["/bin/bash", "/bin/csh", "/bin/dash", "/bin/ksh", "/bin/sh", "/bin/tcsh", "/bin/zsh", "/usr/local/bin/pwsh"],
        SearchDirs: ["/usr/local/bin", "/usr/bin", "/opt/homebrew/bin"],
        FileExists: existing.Contains, GetEnv: _ => null);

    private static readonly string[] AllMac = ["/bin/bash", "/bin/sh", "/bin/zsh", "/usr/local/bin/pwsh"];

    [Fact]
    public void Mac_lists_common_shells_with_login_shell_first_and_default()
    {
        var set = ShellDetector.Detect(Mac("/bin/zsh", AllMac));
        Assert.Equal(["zsh", "bash", "PowerShell", "sh"], set.Profiles.Select(p => p.Name));
        Assert.Equal("zsh", set.Default.Name);
        Assert.Equal(["-l"], set.Profiles[0].Args);
        Assert.Equal(["-NoLogo"], set.Profiles.Single(p => p.Name == "PowerShell").Args);
    }

    [Fact]
    public void Login_shell_is_default_even_when_not_zsh()
    {
        var set = ShellDetector.Detect(Mac("/bin/bash", AllMac));
        Assert.Equal("bash", set.Profiles[0].Name);
        Assert.Equal("bash", set.Default.Name);
        Assert.Single(set.Profiles, p => p.Name == "bash");
    }

    [Fact]
    public void Unusual_login_shell_still_appears_first()
    {
        var set = ShellDetector.Detect(Mac("/opt/x/xonsh", [.. AllMac, "/opt/x/xonsh"]));
        Assert.Equal("xonsh", set.Profiles[0].Name);
        Assert.Equal("xonsh", set.Default.Name);
    }

    [Fact]
    public void Missing_shells_are_left_out_and_path_search_finds_fish()
    {
        var set = ShellDetector.Detect(Mac("/bin/zsh", ["/bin/zsh", "/opt/homebrew/bin/fish"], etc: ["/bin/zsh"]));
        Assert.Equal(["zsh", "fish"], set.Profiles.Select(p => p.Name));
        Assert.Equal("/opt/homebrew/bin/fish", set.Profiles[1].Command);
    }

    [Fact]
    public void Always_returns_something_usable()
    {
        var set = ShellDetector.Detect(Mac(null, [], etc: []));
        Assert.Equal("/bin/sh", set.Default.Command);
    }

    [Fact]
    public void Windows_prefers_powershell_7_then_legacy_then_cmd()
    {
        string[] existing =
        [
            @"C:\Program Files\PowerShell\7\pwsh.exe",
            @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
            @"C:\Windows\System32\cmd.exe",
        ];
        var env = new ShellEnvironment(true, null, [], [], existing.Contains,
            k => k switch { "ProgramFiles" => @"C:\Program Files", "SystemRoot" => @"C:\Windows", _ => null });
        var set = ShellDetector.Detect(env);
        Assert.Equal(["PowerShell", "Windows PowerShell", "Command Prompt"], set.Profiles.Select(p => p.Name));
        Assert.Equal("PowerShell", set.Default.Name);
    }
}

public class ProfileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "myconsole-tests-" + Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_dir, "profiles.json");

    private static ProfileSet Detected() => new([new Profile("detected", "/bin/sh", [])], "detected");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static bool WaitFor(Func<bool> condition, int ms = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { if (condition()) return true; Thread.Sleep(50); }
        return condition();
    }

    [Fact]
    public void First_run_writes_the_detected_profiles()
    {
        using var store = new ProfileStore(File_, Detected);
        Assert.Equal("detected", store.Current.Default.Name);
        Assert.True(File.Exists(File_));
        Assert.Equal("detected", ProfileFile.Parse(File.ReadAllText(File_)).Set!.Default.Name);
    }

    [Fact]
    public void Existing_file_is_used_and_not_overwritten()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File_, """{ "profiles": [ { "name": "mine", "command": "/bin/mine" } ] }""");
        using var store = new ProfileStore(File_, Detected);
        Assert.Equal("mine", store.Current.Default.Name);
    }

    [Fact]
    public void Broken_file_at_startup_falls_back_to_detected_with_a_message()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File_, "not json");
        using var store = new ProfileStore(File_, Detected);
        Assert.Equal("detected", store.Current.Default.Name);
        Assert.NotEmpty(store.Messages);
    }

    [Fact]
    public void Save_updates_current_writes_the_file_and_is_not_echoed_back_by_the_watcher()
    {
        using var store = new ProfileStore(File_, Detected);
        var changed = 0;
        store.Changed += () => Interlocked.Increment(ref changed);

        store.Save(new ProfileSet([new Profile("saved", "/bin/s", [], FontSize: 20)], "saved"));
        Assert.Equal("saved", store.Current.Default.Name);
        Assert.Equal(20, ProfileFile.Parse(File.ReadAllText(File_)).Set!.Profiles[0].FontSize);
        Assert.Equal(1, Volatile.Read(ref changed));

        Thread.Sleep(1200);                                   // give the watcher time to (wrongly) echo
        Assert.Equal(1, Volatile.Read(ref changed));
    }

    [Fact]
    public void Edits_are_picked_up_and_a_broken_edit_keeps_the_last_good_list()
    {
        using var store = new ProfileStore(File_, Detected);
        var changed = 0;
        store.Changed += () => Interlocked.Increment(ref changed);

        File.WriteAllText(File_, """{ "profiles": [ { "name": "edited", "command": "/bin/e" } ] }""");
        Assert.True(WaitFor(() => store.Current.Default.Name == "edited"), "edit not picked up");

        var before = Volatile.Read(ref changed);
        File.WriteAllText(File_, "{ broken");
        Assert.True(WaitFor(() => Volatile.Read(ref changed) > before && store.Messages.Count > 0), "broken edit not reported");
        Assert.Equal("edited", store.Current.Default.Name);
    }
}
