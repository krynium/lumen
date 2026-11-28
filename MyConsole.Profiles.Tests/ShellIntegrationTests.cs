using System.Text;
using MyConsole.Profiles;
using MyConsole.Pty;
using MyConsole.Terminal;

namespace MyConsole.Profiles.Tests;

public class ShellIntegrationTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "mc-integ-" + Guid.NewGuid().ToString("N"));

    public ShellIntegrationTests() => Directory.CreateDirectory(_home);
    public void Dispose() { try { Directory.Delete(_home, true); } catch (IOException) { } }

    [Fact]
    public void Adds_term_program_and_leaves_other_shells_alone()
    {
        var env = ShellIntegration.Apply("/bin/bash", new Dictionary<string, string> { ["A"] = "1" }, _home);
        Assert.Equal("MyConsole", env!["TERM_PROGRAM"]);
        Assert.Equal("1", env["A"]);
        Assert.False(env.ContainsKey("ZDOTDIR"));
    }

    [Fact]
    public void Opt_out_variable_disables_zsh_shims()
    {
        var env = ShellIntegration.Apply("/bin/zsh", new Dictionary<string, string> { [ShellIntegration.OptOutVariable] = "1" }, _home);
        Assert.False(env!.ContainsKey("ZDOTDIR"));
    }

    [Fact]
    public void Zsh_still_loads_the_users_rc_and_emits_prompt_marks()
    {
        if (!OperatingSystem.IsMacOS()) return;
        // A throwaway HOME with its own .zshrc, so nothing of the real user's setup is touched.
        File.WriteAllText(Path.Combine(_home, ".zshrc"), "export FROM_USER_RC=yes_it_ran\nPROMPT='> '\n");
        var applied = ShellIntegration.Apply("/bin/zsh", new Dictionary<string, string> { ["HOME"] = _home }, Path.Combine(_home, "cfg"))!;

        using var pty = IPty.Start(new PtyOptions("/bin/zsh", ["-i"], 100, 30, applied, _home));
        var emulator = new TerminalEmulator(100, 30);
        var raw = new StringBuilder();
        var reader = Task.Run(() =>
        {
            var buf = new byte[4096];
            int n;
            while ((n = pty.Output.Read(buf, 0, buf.Length)) > 0)
            {
                lock (raw) raw.Append(Encoding.UTF8.GetString(buf, 0, n));
                emulator.Feed(buf.AsSpan(0, n));
            }
        });

        pty.Input.Write(Encoding.UTF8.GetBytes("echo $FROM_USER_RC; (exit 3)\nexit\n"));
        pty.Input.Flush();
        Assert.True(reader.Wait(15000), "zsh did not exit; output so far: " + raw);

        var output = raw.ToString();
        Assert.Contains("yes_it_ran", output);                  // the user's .zshrc was loaded
        Assert.Contains("\e]133;A", output);                    // prompt start
        Assert.Contains("\e]133;C", output);                    // command output start
        Assert.Contains("\e]133;D;3", output);                  // exit status of `(exit 3)`
        Assert.Contains("\e]7;file://", output);                // working folder
        Assert.Contains(emulator.Marks, m => m.ExitCode == 3 && m.Command == "echo $FROM_USER_RC; (exit 3)");
    }

    private (string Output, TerminalEmulator Emulator) RunShell(string shell, string[] args, string input, string[]? shellArgs = null)
    {
        var (finalArgs, env) = ShellIntegration.Prepare(shell, args, new Dictionary<string, string> { ["HOME"] = _home }, Path.Combine(_home, "cfg"));
        using var pty = IPty.Start(new PtyOptions(shell, finalArgs, 100, 30, env, _home));
        var emulator = new TerminalEmulator(100, 30);
        emulator.Response += bytes => { lock (pty) { pty.Input.Write(bytes); pty.Input.Flush(); } };   // PSReadLine asks where the cursor is
        var raw = new StringBuilder();
        var reader = Task.Run(() =>
        {
            var buf = new byte[4096];
            int n;
            while ((n = pty.Output.Read(buf, 0, buf.Length)) > 0)
            {
                lock (raw) raw.Append(Encoding.UTF8.GetString(buf, 0, n));
                emulator.Feed(buf.AsSpan(0, n));
            }
        });
        // Slow starters (PowerShell) drop input typed before their first prompt, so wait for it.
        var waited = 0;
        while (waited < 15000) { lock (raw) { if (raw.ToString().Contains("\e]133;A")) break; } Thread.Sleep(100); waited += 100; }
        pty.Input.Write(Encoding.UTF8.GetBytes(input));
        pty.Input.Flush();
        Assert.True(reader.Wait(20000), shell + " did not exit; output so far: " + raw);
        return (raw.ToString(), emulator);
    }

    [Fact]
    public void Bash_login_shell_loads_profile_and_emits_prompt_marks()
    {
        if (!OperatingSystem.IsMacOS()) return;
        File.WriteAllText(Path.Combine(_home, ".bash_profile"), "export FROM_USER_RC=yes_it_ran\nPS1='> '\n");
        var (output, emulator) = RunShell("/bin/bash", ["-l"], "echo $FROM_USER_RC; (exit 3)\nexit\n");
        Assert.Contains("yes_it_ran", output);
        Assert.Contains("\e]133;A", output);
        Assert.Contains("\e]133;C", output);
        Assert.Contains("\e]133;D;3", output);
        Assert.Contains(emulator.Marks, m => m.ExitCode == 3 && m.Command == "echo $FROM_USER_RC; (exit 3)");
    }

    [Fact]
    public void Pwsh_emits_prompt_marks()
    {
        var pwsh = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerShell\7\pwsh.exe"), "/usr/local/bin/pwsh", "/opt/homebrew/bin/pwsh", "/usr/bin/pwsh" }.FirstOrDefault(File.Exists);
        if (pwsh is null) return;
        var (output, emulator) = RunShell(pwsh, ["-NoLogo", "-NoProfile"],
            "Write-Output marker_ok\rWrite-Output $HOME\rWrite-Output 'x' > result.txt\rWrite-Output 'first\rsecond'\rexit\r");
        var recorded = Assert.Single(emulator.Marks, m => m.Command == "Write-Output marker_ok" && m.ExitCode == 0);
        Assert.Equal(Path.GetFullPath(_home), Path.GetFullPath(Assert.IsType<string>(recorded.WorkingDirectory)));
        Assert.Contains(emulator.Marks, m => m.Command == "Write-Output $HOME");
        Assert.Contains(emulator.Marks, m => m.Command == "Write-Output 'x' > result.txt");
        Assert.Contains(emulator.Marks, m => m.Command == "Write-Output 'first\nsecond'");
        Assert.Contains("marker_ok", output);
        Assert.Contains("\e]133;A", output);
        Assert.Contains("\e]133;D;0", output);
    }
}
