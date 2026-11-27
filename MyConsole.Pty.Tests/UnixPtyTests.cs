using System.Text;
using MyConsole.Pty;

namespace MyConsole.Pty.Tests;

public class UnixPtyTests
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

    private static IPty Sh(string script, int cols = 80, int rows = 24) =>
        IPty.Start(new PtyOptions("/bin/sh", ["-c", script], cols, rows));

    [Fact]
    public void Echo_output_arrives()
    {
        using var pty = Sh("echo hi");
        Assert.Contains("hi", ReadAll(pty));
    }

    [Fact]
    public void Reports_exit_code()
    {
        using var pty = Sh("exit 7");
        Assert.True(pty.ExitCode.Wait(5000));
        Assert.Equal(7, pty.ExitCode.Result);
    }

    [Fact]
    public void Initial_size_is_applied()
    {
        using var pty = Sh("stty size", cols: 100, rows: 30);
        Assert.Contains("30 100", ReadAll(pty));
    }

    [Fact]
    public void Resize_is_seen_by_child()
    {
        using var pty = Sh("sleep 1; stty size");
        pty.Resize(120, 40);
        Assert.Contains("40 120", ReadAll(pty));
    }

    [Fact]
    public void Child_has_a_controlling_terminal()
    {
        using var pty = Sh("tty");
        Assert.Contains("/dev/ttys", ReadAll(pty));
    }

    [Fact]
    public void Input_reaches_child()
    {
        using var pty = IPty.Start(new PtyOptions("/bin/cat", [], 80, 24));
        var bytes = Encoding.UTF8.GetBytes("ping\n");
        pty.Input.Write(bytes, 0, bytes.Length);
        var buf = new byte[256];
        var n = Task.Run(() => pty.Output.Read(buf, 0, buf.Length));
        Assert.True(n.Wait(5000));
        Assert.Contains("ping", Encoding.UTF8.GetString(buf, 0, n.Result));
    }

    [Fact]
    public void Dispose_kills_running_child()
    {
        var pty = Sh("sleep 60");
        var exit = pty.ExitCode;
        pty.Dispose();
        Assert.True(exit.Wait(5000));
        Assert.Equal(128 + 9, exit.Result);
    }
}
