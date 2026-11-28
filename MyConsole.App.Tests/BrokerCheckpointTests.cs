using MyConsole.Terminal;

public class BrokerCheckpointTests
{
    [Fact]
    public void Reconnect_restores_both_screens_scrollback_and_an_incomplete_utf8_or_escape_sequence()
    {
        var source = new TerminalEmulator(12, 3);
        source.Feed("scroll1\r\nscroll2\r\nscroll3\r\n\e]8;;https://example.org\aurl\e]8;;\a\e[?1049h\e[Halt"u8);
        source.Feed([0xE2, 0x82]);
        var mirror = TerminalEmulator.FromCheckpoint(source.Checkpoint());
        foreach (var term in new[] { source, mirror }) term.Feed([0xAC]);
        Assert.Equal("\u20AC", mirror.Buffer[0, 3].Text);
        mirror.Feed("\e[?1049"u8);
        mirror = TerminalEmulator.FromCheckpoint(mirror.Checkpoint());
        source.Feed("\e[?1049l"u8); mirror.Feed("l"u8);
        Assert.False(mirror.Buffer.IsAlternate);
        Assert.Equal("https://example.org", mirror.LinkUrl(1));
        Assert.True(mirror.Buffer.ScrollbackCount > 0);
        Assert.Equal(source.Checkpoint(), mirror.Checkpoint());
    }
}
