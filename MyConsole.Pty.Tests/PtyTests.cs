using System.Text;
using MyConsole.Pty;

namespace MyConsole.Pty.Tests;

public class PtyTests
{
    private static string ReadAll(IPty pty, int timeoutMs = 5000)
    {
        var sb = new StringBuilder();
        var task = Task.Run(() =>
        {
            var buf = new byte[4096];
            int n;
            while ((n = pty.Output.Read(buf, 0, buf.Length)) > 0)
                sb.Append(Encoding.UTF8.GetString(buf, 0, n));
        });
        Assert.True(task.Wait(timeoutMs), "timed out reading PTY output; got: " + sb);
        return sb.ToString();
    }

    private static bool Windows => OperatingSystem.IsWindows();

    private static IPty Shell(string unix, string windows, int cols = 80, int rows = 24, IReadOnlyDictionary<string, string>? env = null) =>
        IPty.Start(Windows
            ? new PtyOptions(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", windows], cols, rows, env)
            : new PtyOptions("/bin/sh", ["-c", unix], cols, rows, env));

    [Fact]
    public void Output_arrives()
    {
        using var pty = Shell("echo hello", "[Console]::WriteLine('hello')");
        Assert.Contains("hello", ReadAll(pty));
    }

    [Fact]
    public void Short_lived_child_preserves_output_for_a_late_reader()
    {
        var ready = Path.Combine(Path.GetTempPath(), $"lumen-pty-{Guid.NewGuid():N}");
        try
        {
            using var pty = Shell(
                "printf final-output; : > \"$LUMEN_PTY_READY\"",
                "[Console]::Write('final-output'); [IO.File]::WriteAllText($env:LUMEN_PTY_READY, '')",
                env: new Dictionary<string, string> { ["LUMEN_PTY_READY"] = ready });
            // Start reading only after the final write. A terminal driver can keep a child in
            // exit until output drains, so process exit cannot be the synchronization signal.
            Assert.True(SpinWait.SpinUntil(() => File.Exists(ready), 5000));
            Assert.Contains("final-output", ReadAll(pty));
            Assert.True(pty.ExitCode.Wait(5000));
        }
        finally { File.Delete(ready); }
    }

    [Fact]
    public void Reports_exit_code()
    {
        using var pty = Shell("exit 7", "exit 7");
        ReadAll(pty);
        Assert.True(pty.ExitCode.Wait(5000));
        Assert.Equal(7, pty.ExitCode.Result);
    }

    private const string Size = "[Console]::WriteLine(('{0} {1}' -f [Console]::WindowHeight, [Console]::WindowWidth))";

    [Fact]
    public void Initial_size_is_applied()
    {
        using var pty = Shell("stty size", Size, 100, 30);
        Assert.Contains("30 100", ReadAll(pty));
    }

    [Fact]
    public void Resize_is_seen_by_child()
    {
        using var pty = Shell("read ready; stty size", "[Console]::ReadLine() | Out-Null; " + Size);
        pty.Resize(120, 40);
        pty.Input.Write(Encoding.UTF8.GetBytes(Windows ? "ready\r" : "ready\n"));
        Assert.Contains("40 120", ReadAll(pty));
    }

    [Fact]
    public void Child_has_a_controlling_terminal()
    {
        using var pty = Shell("tty", "[Console]::WriteLine([Console]::IsOutputRedirected)");
        Assert.Contains(Windows ? "False" : "/dev/ttys", ReadAll(pty));
    }

    [Fact]
    public void Input_reaches_child()
    {
        using var pty = Shell("read line; echo received-$line", "[Console]::WriteLine('received-' + [Console]::ReadLine())");
        pty.Input.Write(Encoding.UTF8.GetBytes(Windows ? "ping\r" : "ping\n"));
        Assert.Contains("received-ping", ReadAll(pty));
    }

    [Fact]
    public async Task Redirected_parent_uses_pty_for_child_io()
    {
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(typeof(PtyTests).Assembly.Location);
        using var process = System.Diagnostics.Process.Start(start)!;
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(process.ExitCode == 0, await stderr);
        Assert.Equal("", await stdout);
    }

    // Entry point of the isolated, redirected parent used by the test above.
    public static int Main()
    {
        using var pty = Shell("read line; echo got-$line; exit 7", "[Console]::WriteLine('got-' + [Console]::ReadLine()); exit 7");
        pty.Input.Write(Encoding.UTF8.GetBytes(Windows ? "marker\r" : "marker\n"));
        return ReadAll(pty).Contains("got-marker") && pty.ExitCode.Wait(5000) && pty.ExitCode.Result == 7 ? 0 : 1;
    }

    [Fact]
    public void Dispose_kills_running_child()
    {
        var pty = Shell("exec sleep 60", "Start-Sleep 60");
        var exit = pty.ExitCode;
        pty.Dispose();
        Assert.True(exit.Wait(5000));
        Assert.Equal(Windows ? 1 : 128 + 9, exit.Result);
    }
}
