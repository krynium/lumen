using System.Diagnostics;
using System.Text;
using Xunit;
using Xunit.Abstractions;
namespace MyConsole.Terminal.Tests;

public class ThroughputProbe(ITestOutputHelper output)
{
    [Fact]
    public void SeqFloodParsesQuickly()
    {
        var sb = new StringBuilder();
        for (var i = 1; i <= 200000; i++) sb.Append(i).Append("\r\n");
        var bytes = Encoding.ASCII.GetBytes(sb.ToString());
        var emu = new TerminalEmulator(120, 40);
        var sw = Stopwatch.StartNew();
        for (var o = 0; o < bytes.Length; o += 4096) emu.Feed(bytes.AsSpan(o, Math.Min(4096, bytes.Length - o)));
        sw.Stop();
        output.WriteLine($"parsed {bytes.Length / 1024} KB in {sw.ElapsedMilliseconds} ms");
        Assert.True(sw.ElapsedMilliseconds < 5000);
    }
}
