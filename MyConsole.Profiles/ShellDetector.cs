namespace MyConsole.Profiles;

/// <summary>Everything shell detection needs from the machine, so it can be faked in tests.</summary>
public sealed record ShellEnvironment(
    bool IsWindows,
    string? UserShell,
    IReadOnlyList<string> EtcShells,
    IReadOnlyList<string> SearchDirs,
    Func<string, bool> FileExists,
    Func<string, string?> GetEnv)
{
    public static ShellEnvironment Current()
    {
        var windows = OperatingSystem.IsWindows();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        // A GUI-launched app often has a minimal PATH, so also look where shells usually live.
        string[] common = windows ? [] : ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin", Path.Combine(home, ".dotnet", "tools")];
        string[] etc = [];
        if (!windows && File.Exists("/etc/shells"))
            etc = [.. File.ReadAllLines("/etc/shells").Select(l => l.Trim()).Where(l => l.StartsWith('/'))];

        return new ShellEnvironment(windows, Environment.GetEnvironmentVariable("SHELL"), etc,
            [.. path.Concat(common).Distinct()], File.Exists, Environment.GetEnvironmentVariable);
    }
}

/// <summary>Builds the first-run profile list from the shells actually installed.</summary>
public static class ShellDetector
{
    private sealed record Known(string Exe, string Name, string[] Args, string Accent);

    private static readonly Known[] UnixShells =
    [
        new("zsh", "zsh", ["-l"], "#5FD38D"),
        new("bash", "bash", ["-l"], "#F0A04B"),
        new("pwsh", "PowerShell", ["-NoLogo"], "#4A9EFF"),
        new("fish", "fish", ["-l"], "#FF6AC1"),
        new("nu", "Nushell", [], "#C3E88D"),
        new("sh", "sh", [], "#8E9AAF"),
    ];

    public static ProfileSet Detect(ShellEnvironment env) => env.IsWindows ? DetectWindows(env) : DetectUnix(env);

    private static ProfileSet DetectUnix(ShellEnvironment env)
    {
        var profiles = new List<Profile>();
        string? defaultName = null;

        // The user's login shell always comes first and is the default, even if it is unusual.
        if (!string.IsNullOrEmpty(env.UserShell) && env.FileExists(env.UserShell))
        {
            var exe = Path.GetFileName(env.UserShell);
            var known = UnixShells.FirstOrDefault(k => k.Exe == exe);
            var profile = known is null
                ? new Profile(exe, env.UserShell, [])
                : new Profile(known.Name, env.UserShell, known.Args, Accent: known.Accent);
            profiles.Add(profile);
            defaultName = profile.Name;
        }

        foreach (var k in UnixShells)
        {
            if (profiles.Any(p => p.Name == k.Name)) continue;
            if (FindUnix(env, k.Exe) is { } path)
                profiles.Add(new Profile(k.Name, path, k.Args, Accent: k.Accent));
        }

        if (profiles.Count == 0) profiles.Add(new Profile("sh", "/bin/sh", [], Accent: "#8E9AAF"));
        return new ProfileSet(profiles, defaultName ?? profiles[0].Name);
    }

    private static string? FindUnix(ShellEnvironment env, string exe)
    {
        var listed = env.EtcShells.FirstOrDefault(s => Path.GetFileName(s) == exe && env.FileExists(s));
        if (listed is not null) return listed;
        return env.SearchDirs.Select(d => d.TrimEnd('/') + "/" + exe).FirstOrDefault(env.FileExists);
    }

    private static ProfileSet DetectWindows(ShellEnvironment env)
    {
        var programFiles = env.GetEnv("ProgramFiles") ?? @"C:\Program Files";
        var systemRoot = env.GetEnv("SystemRoot") ?? @"C:\Windows";
        var profiles = new List<Profile>();

        var pwsh = new[] { programFiles + @"\PowerShell\7\pwsh.exe" }
            .Concat(env.SearchDirs.Select(d => d.TrimEnd('\\') + @"\pwsh.exe"))
            .FirstOrDefault(env.FileExists);
        if (pwsh is not null) profiles.Add(new Profile("PowerShell", pwsh, ["-NoLogo"], Accent: "#4A9EFF"));

        var winPs = systemRoot + @"\System32\WindowsPowerShell\v1.0\powershell.exe";
        if (env.FileExists(winPs)) profiles.Add(new Profile("Windows PowerShell", winPs, ["-NoLogo"], Accent: "#3D7BD9"));

        var cmd = systemRoot + @"\System32\cmd.exe";
        if (env.FileExists(cmd)) profiles.Add(new Profile("Command Prompt", cmd, [], Accent: "#8E9AAF"));

        if (profiles.Count == 0) profiles.Add(new Profile("Command Prompt", "cmd.exe", [], Accent: "#8E9AAF"));
        return new ProfileSet(profiles, profiles[0].Name);
    }
}
