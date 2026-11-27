using System.Text;
using MyConsole;
using MyConsole.Terminal;

public class HistorySearchTests
{
    [Theory]
    [InlineData("界cd", false)]
    [InlineData("界c.", true)]
    public void Match_can_span_a_soft_wrap_and_highlights_both_rows(string query, bool regex)
    {
        var emu = new TerminalEmulator(4, 3);
        emu.Feed(Encoding.UTF8.GetBytes("ab界cd\r\n界\r\ncd"));
        var search = new HistorySearch(query, true, regex);
        var result = search.Search(emu.Buffer.SnapshotRows(), default);
        var hit = Assert.Single(result.Matches);
        Assert.Equal(new HistorySearch.Segment(0, 2, 2), hit[0]);
        Assert.Equal(new HistorySearch.Segment(1, 0, 2), hit[1]);

        emu.Resize(12, 3);
        var resized = Assert.Single(search.Search(emu.Buffer.SnapshotRows(), default).Matches);
        Assert.Equal(new HistorySearch.Segment(0, 2, 4), Assert.Single(resized));
    }

    [Fact]
    public void Refresh_reuses_history_and_replaces_matches_in_edited_live_rows()
    {
        var emu = new TerminalEmulator(16, 2);
        emu.Feed("marker\r\nmiddle\r\nmarker"u8);
        var search = new HistorySearch("marker", true, false);
        var prior = emu.Buffer.SnapshotRows();
        Assert.Equal(2, search.Search(prior, default).Matches.Count);
        emu.Feed("\r\e[2Kgone"u8);
        var next = emu.Buffer.SnapshotRows();
        Assert.Equal(prior[0].Cells, next[0].Cells);
        Assert.Single(search.Search(next, default).Matches);
    }
}
