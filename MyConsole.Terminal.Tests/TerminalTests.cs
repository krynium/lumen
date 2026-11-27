using System.Text;
using MyConsole.Terminal;

namespace MyConsole.Terminal.Tests;

public class TerminalTests
{
    private static TerminalEmulator New(int cols = 80, int rows = 24) => new(cols, rows);

    private static void Feed(TerminalEmulator t, string s) => t.Feed(Encoding.UTF8.GetBytes(s));

    private static string Row(TerminalEmulator t, int r)
    {
        var sb = new StringBuilder();
        for (var c = 0; c < t.Buffer.Cols; c++) sb.Append(t.Buffer[r, c].Char.ToString());
        return sb.ToString().TrimEnd();
    }

    private static (int Row, int Col) Cursor(TerminalEmulator t) => (t.Buffer.CursorRow, t.Buffer.CursorCol);

    // ---- printing and basic controls ----

    [Fact]
    public void Prints_text_and_advances_cursor()
    {
        var t = New(); Feed(t, "hello");
        Assert.Equal("hello", Row(t, 0));
        Assert.Equal((0, 5), Cursor(t));
    }

    [Fact]
    public void Wraps_at_right_margin_lazily()
    {
        var t = New(5, 3); Feed(t, "abcde");
        Assert.Equal((0, 4), Cursor(t));          // wrap is pending, not yet performed
        Feed(t, "fg");
        Assert.Equal("abcde", Row(t, 0));
        Assert.Equal("fg", Row(t, 1));
    }

    [Fact]
    public void Autowrap_off_overwrites_last_column()
    {
        var t = New(5, 3); Feed(t, "\e[?7labcdefg");
        Assert.Equal("abcdg", Row(t, 0));
        Assert.Equal("", Row(t, 1));
    }

    [Fact]
    public void Carriage_return_and_line_feed()
    {
        var t = New(); Feed(t, "a\r\nb");
        Assert.Equal("a", Row(t, 0));
        Assert.Equal("b", Row(t, 1));
    }

    [Fact]
    public void Line_feed_alone_keeps_column()
    {
        var t = New(); Feed(t, "ab\nc");
        Assert.Equal("  c", Row(t, 1));
    }

    [Fact]
    public void Backspace_moves_left_and_stops_at_margin()
    {
        var t = New(); Feed(t, "ab\bX\b\b\b\b");
        Assert.Equal("aX", Row(t, 0));
        Assert.Equal((0, 0), Cursor(t));
    }

    [Fact]
    public void Tab_goes_to_next_multiple_of_eight()
    {
        var t = New(); Feed(t, "a\tb");
        Assert.Equal('b', t.Buffer[0, 8].Char.ToString()[0]);
    }

    // ---- cursor movement ----

    [Fact]
    public void Cup_is_one_based()
    {
        var t = New(); Feed(t, "\e[3;5Hx");
        Assert.Equal("x", t.Buffer[2, 4].Char.ToString());
    }

    [Fact]
    public void Relative_cursor_moves()
    {
        var t = New(); Feed(t, "\e[5;5H\e[2A\e[3C\e[1B\e[2D");
        Assert.Equal((3, 5), Cursor(t));
    }

    [Fact]
    public void Cursor_is_clamped_to_screen()
    {
        var t = New(); Feed(t, "\e[999;999H");
        Assert.Equal((23, 79), Cursor(t));
    }

    [Fact]
    public void Cha_and_vpa_set_single_axis()
    {
        var t = New(); Feed(t, "\e[4;4H\e[10G\e[2d");
        Assert.Equal((1, 9), Cursor(t));
    }

    [Fact]
    public void Save_and_restore_cursor_esc_and_csi_forms()
    {
        var t = New(); Feed(t, "\e[3;3H\e7\e[1;1H\e8");
        Assert.Equal((2, 2), Cursor(t));
        Feed(t, "\e[5;6H\e[s\e[1;1H\e[u");
        Assert.Equal((4, 5), Cursor(t));
    }

    // ---- erase / edit ----

    [Fact]
    public void Ed_2_clears_everything()
    {
        var t = New(10, 3); Feed(t, "aaa\r\nbbb\r\nccc\e[2J");
        for (var r = 0; r < 3; r++) Assert.Equal("", Row(t, r));
    }

    [Fact]
    public void Ed_0_clears_from_cursor_to_end()
    {
        var t = New(10, 3); Feed(t, "aaaa\r\nbbbb\r\ncccc\e[2;3H\e[J");
        Assert.Equal("aaaa", Row(t, 0));
        Assert.Equal("bb", Row(t, 1));
        Assert.Equal("", Row(t, 2));
    }

    [Fact]
    public void Ed_1_clears_from_start_to_cursor()
    {
        var t = New(10, 3); Feed(t, "aaaa\r\nbbbb\r\ncccc\e[2;3H\e[1J");
        Assert.Equal("", Row(t, 0));
        Assert.Equal("   b", Row(t, 1));
        Assert.Equal("cccc", Row(t, 2));
    }

    [Fact]
    public void El_variants()
    {
        var t = New(); Feed(t, "abcdef\e[3G\e[K");
        Assert.Equal("ab", Row(t, 0));
        Feed(t, "\e[1;1Habcdef\e[3G\e[1K");
        Assert.Equal("   def", Row(t, 0));
        Feed(t, "\e[2K");
        Assert.Equal("", Row(t, 0));
    }

    [Fact]
    public void Insert_delete_erase_characters()
    {
        var t = New(); Feed(t, "abcdef\e[1;3H\e[2@");
        Assert.Equal("ab  cdef", Row(t, 0));
        Feed(t, "\e[2P");
        Assert.Equal("abcdef", Row(t, 0));
        Feed(t, "\e[2X");
        Assert.Equal("ab  ef", Row(t, 0));
    }

    [Fact]
    public void Insert_and_delete_lines()
    {
        var t = New(10, 5); Feed(t, "1\r\n2\r\n3\e[2;1H\e[L");
        Assert.Equal(["1", "", "2", "3", ""], Enumerable.Range(0, 5).Select(r => Row(t, r)).ToArray());
        Feed(t, "\e[M");
        Assert.Equal(["1", "2", "3", "", ""], Enumerable.Range(0, 5).Select(r => Row(t, r)).ToArray());
    }

    // ---- scrolling ----

    [Fact]
    public void Scrolls_at_bottom_and_keeps_scrollback()
    {
        var t = New(10, 3); Feed(t, "1\r\n2\r\n3\r\n4");
        Assert.Equal(["2", "3", "4"], Enumerable.Range(0, 3).Select(r => Row(t, r)).ToArray());
        Assert.Equal(1, t.Buffer.ScrollbackCount);
    }

    [Fact]
    public void Scroll_region_confines_scrolling()
    {
        var t = New(10, 5); Feed(t, "1\r\n2\r\n3\r\n4\r\n5\e[2;4r");
        Assert.Equal((0, 0), Cursor(t));          // DECSTBM homes the cursor
        Feed(t, "\e[4;1H\n");
        Assert.Equal(["1", "3", "4", "", "5"], Enumerable.Range(0, 5).Select(r => Row(t, r)).ToArray());
        Assert.Equal(0, t.Buffer.ScrollbackCount); // region scrolls do not feed scrollback
    }

    [Fact]
    public void Reverse_index_scrolls_down_at_top()
    {
        var t = New(10, 3); Feed(t, "1\r\n2\r\n3\e[H\eM");
        Assert.Equal(["", "1", "2"], Enumerable.Range(0, 3).Select(r => Row(t, r)).ToArray());
    }

    [Fact]
    public void Su_and_sd_scroll_region()
    {
        var t = New(10, 3); Feed(t, "1\r\n2\r\n3\e[S");
        Assert.Equal(["2", "3", ""], Enumerable.Range(0, 3).Select(r => Row(t, r)).ToArray());
        Feed(t, "\e[T");
        Assert.Equal(["", "2", "3"], Enumerable.Range(0, 3).Select(r => Row(t, r)).ToArray());
    }

    // ---- SGR ----

    [Fact]
    public void Sgr_basic_colors_and_attrs()
    {
        var t = New(); Feed(t, "\e[31;1mA\e[0mB");
        var a = t.Buffer[0, 0]; var b = t.Buffer[0, 1];
        Assert.Equal(TermColor.Indexed(1), a.Fg);
        Assert.True(a.Attrs.HasFlag(CellAttrs.Bold));
        Assert.Equal(TermColor.Default, b.Fg);
        Assert.Equal(CellAttrs.None, b.Attrs);
    }

    [Fact]
    public void Sgr_bright_256_and_truecolor()
    {
        var t = New(); Feed(t, "\e[91mA\e[38;5;200mB\e[38;2;1;2;3mC\e[48;5;17mD\e[104mE");
        Assert.Equal(TermColor.Indexed(9), t.Buffer[0, 0].Fg);
        Assert.Equal(TermColor.Indexed(200), t.Buffer[0, 1].Fg);
        Assert.Equal(TermColor.Rgb(1, 2, 3), t.Buffer[0, 2].Fg);
        Assert.Equal(TermColor.Indexed(17), t.Buffer[0, 3].Bg);
        Assert.Equal(TermColor.Indexed(12), t.Buffer[0, 4].Bg);
    }

    [Fact]
    public void Sgr_attribute_toggles()
    {
        var t = New(); Feed(t, "\e[3;4;7mA\e[23;24;27mB");
        Assert.Equal(CellAttrs.Italic | CellAttrs.Underline | CellAttrs.Inverse, t.Buffer[0, 0].Attrs);
        Assert.Equal(CellAttrs.None, t.Buffer[0, 1].Attrs);
    }

    [Fact]
    public void Erase_uses_current_background()
    {
        var t = New(); Feed(t, "\e[44m\e[2J");
        Assert.Equal(TermColor.Indexed(4), t.Buffer[5, 5].Bg);
    }

    // ---- modes ----

    [Fact]
    public void Private_modes_toggle_flags()
    {
        var t = New();
        Assert.True(t.CursorVisible);
        Feed(t, "\e[?25l\e[?1h\e[?2004h");
        Assert.False(t.CursorVisible);
        Assert.True(t.AppCursorKeys);
        Assert.True(t.BracketedPaste);
        Feed(t, "\e[?25h\e[?1l\e[?2004l");
        Assert.True(t.CursorVisible);
        Assert.False(t.AppCursorKeys);
        Assert.False(t.BracketedPaste);
    }

    [Fact]
    public void Alternate_screen_saves_and_restores_main()
    {
        var t = New(); Feed(t, "main\e[?1049hALT");
        Assert.True(t.Buffer.IsAlternate);
        Assert.Equal("    ALT", Row(t, 0));   // switching screens does not move the cursor
        Feed(t, "\e[?1049l");
        Assert.False(t.Buffer.IsAlternate);
        Assert.Equal("main", Row(t, 0));
        Assert.Equal((0, 4), Cursor(t));
    }

    // ---- strings, charsets ----

    [Fact]
    public void Osc_sets_title_with_bel_and_st()
    {
        var t = New(); Feed(t, "\e]0;My Title\a");
        Assert.Equal("My Title", t.Title);
        Feed(t, "\e]2;Other\e\\");
        Assert.Equal("Other", t.Title);
        Feed(t, "x");
        Assert.Equal("x", Row(t, 0));
    }

    [Fact]
    public void Dec_special_graphics_charset()
    {
        var t = New(); Feed(t, "\e(0q\e(Bq");
        Assert.Equal("─q", Row(t, 0));
    }

    // ---- robustness ----

    [Fact]
    public void Utf8_is_decoded_even_when_split_across_feeds()
    {
        var t = New();
        t.Feed([0xC3]);
        t.Feed([0xA9]);
        Assert.Equal("é", Row(t, 0));
    }

    [Fact]
    public void Escape_sequences_may_be_split_across_feeds()
    {
        var t = New(); Feed(t, "\e[3"); Feed(t, ";5Hx");
        Assert.Equal("x", t.Buffer[2, 4].Char.ToString());
    }

    [Fact]
    public void Unknown_sequences_are_ignored()
    {
        var t = New(); Feed(t, "\e[?9999zok\e[>5;6;7yX\e_apc stuff\e\\Y");
        Assert.Equal("okXY", Row(t, 0));
    }

    [Fact]
    public void Invalid_utf8_becomes_replacement_char()
    {
        var t = New(); t.Feed([0xFF, (byte)'a']);
        Assert.Equal("�a", Row(t, 0));
    }

    [Fact]
    public void Ris_resets_everything()
    {
        var t = New(); Feed(t, "junk\e[31m\ec");
        Assert.Equal("", Row(t, 0));
        Assert.Equal((0, 0), Cursor(t));
        Feed(t, "x");
        Assert.Equal(TermColor.Default, t.Buffer[0, 0].Fg);
    }

    // ---- responses ----

    [Fact]
    public void Device_status_report_gives_cursor_position()
    {
        var t = New(); var got = new List<byte[]>(); t.Response += got.Add;
        Feed(t, "\e[5;7H\e[6n");
        Assert.Equal("\e[5;7R", Encoding.ASCII.GetString(got.Single()));
    }

    [Fact]
    public void Primary_device_attributes_respond()
    {
        var t = New(); var got = new List<byte[]>(); t.Response += got.Add;
        Feed(t, "\e[c");
        Assert.StartsWith("\e[?", Encoding.ASCII.GetString(got.Single()));
    }

    // ---- resize ----

    [Fact]
    public void Resize_keeps_content_and_clamps_cursor()
    {
        var t = New(5, 3); Feed(t, "abc\e[3;5H");
        t.Resize(10, 4);
        Assert.Equal(10, t.Buffer.Cols);
        Assert.Equal(4, t.Buffer.Rows);
        Assert.Equal("abc", Row(t, 0));
        Feed(t, "\e[1;1H");
        t.Resize(3, 2);
        Assert.Equal("abc", Row(t, 0));
        Assert.True(t.Buffer.CursorRow < 2 && t.Buffer.CursorCol < 3);
    }

    [Fact]
    public void Shrinking_with_cursor_at_bottom_pushes_top_lines_to_scrollback()
    {
        var t = New(5, 3); Feed(t, "1\r\n2\r\n3");
        t.Resize(5, 2);
        Assert.Equal(["2", "3"], Enumerable.Range(0, 2).Select(r => Row(t, r)).ToArray());
        Assert.Equal(1, t.Buffer.ScrollbackCount);
        Assert.Equal(1, t.Buffer.CursorRow);
    }

    [Fact]
    public void CellAtLine_reads_scrollback_then_live_grid()
    {
        var t = New(10, 3); Feed(t, "1\r\n2\r\n3\r\n4");
        Assert.Equal('1', t.Buffer.CellAtLine(0, 0).Char.Value);   // scrolled-off line
        Assert.Equal('2', t.Buffer.CellAtLine(1, 0).Char.Value);   // first live row
        Assert.Equal('4', t.Buffer.CellAtLine(3, 0).Char.Value);   // last live row
    }

    [Fact]
    public void Mouse_reporting_modes_toggle()
    {
        var t = New();
        Feed(t, "\e[?1002h\e[?1006h");
        Assert.Equal(1002, t.MouseMode); Assert.True(t.MouseSgr);
        Feed(t, "\e[?1002l\e[?1006l");
        Assert.Equal(0, t.MouseMode); Assert.False(t.MouseSgr);
    }

    [Fact]
    public void Wide_character_takes_two_columns()
    {
        var t = New(10, 2); Feed(t, "a\u4E2Db");
        Assert.True(t.Buffer[0, 1].Attrs.HasFlag(CellAttrs.Wide));
        Assert.True(t.Buffer[0, 2].Attrs.HasFlag(CellAttrs.Continuation));
        Assert.Equal('b', t.Buffer[0, 3].Char.Value);
        Assert.Equal((0, 4), Cursor(t));
    }

    [Fact]
    public void Wide_character_wraps_instead_of_splitting_at_the_last_column()
    {
        var t = New(5, 2); Feed(t, "abcd\u4E2D");
        Assert.Equal((1, 2), Cursor(t));
        Assert.True(t.Buffer[1, 0].Attrs.HasFlag(CellAttrs.Wide));
    }

    [Fact]
    public void Emoji_is_wide_and_combining_mark_is_dropped()
    {
        var t = New(10, 2); Feed(t, "\U0001F600e\u0301");
        Assert.True(t.Buffer[0, 0].Attrs.HasFlag(CellAttrs.Wide));
        Assert.Equal((0, 3), Cursor(t));       // emoji = 2 columns, "e" = 1, the accent adds none
    }

    [Fact]
    public void Overwriting_half_of_a_wide_character_clears_the_other_half()
    {
        var t = New(10, 2); Feed(t, "\u4E2D\r");
        Feed(t, "x");
        Assert.Equal('x', t.Buffer[0, 0].Char.Value);
        Assert.False(t.Buffer[0, 1].Attrs.HasFlag(CellAttrs.Continuation));
    }

    [Fact]
    public void Bell_event_fires_for_BEL_but_not_for_osc_terminator()
    {
        var t = New(); var rings = 0; t.Bell += () => rings++;
        Feed(t, "\a"); Assert.Equal(1, rings);
        Feed(t, "\e]0;title\a"); Assert.Equal(1, rings);
    }

    [Fact]
    public void Osc7_reports_working_directory()
    {
        var t = New(); Feed(t, "\e]7;file://host/Users/max/my%20dir\a");
        Assert.Equal("/Users/max/my dir", t.Cwd);
    }

    [Fact]
    public void Decscusr_sets_cursor_shape_and_blink()
    {
        var t = New(); Feed(t, "\e[6 q");
        Assert.Equal(CursorShape.Bar, t.CursorShape); Assert.False(t.CursorBlink);
        Feed(t, "\e[3 q");
        Assert.Equal(CursorShape.Underline, t.CursorShape); Assert.True(t.CursorBlink);
    }

    private static string Replies(TerminalEmulator t, string input)
    {
        var got = new System.Text.StringBuilder();
        t.Response += b => got.Append(Encoding.UTF8.GetString(b));
        Feed(t, input);
        return got.ToString();
    }

    [Fact]
    public void Kitty_keyboard_flags_push_query_and_pop()
    {
        var t = New();
        Assert.Equal("\e[?0u", Replies(t, "\e[?u"));
        Feed(t, "\e[>1u");
        Assert.Equal(1, t.KittyFlags);
        Assert.Equal("\e[?1u", Replies(t, "\e[?u"));
        Feed(t, "\e[<u");
        Assert.Equal(0, t.KittyFlags);
        Feed(t, "\e[<5u");                 // popping an empty stack stays at legacy
        Assert.Equal(0, t.KittyFlags);
    }

    [Fact]
    public void Decrqm_reports_synchronized_output_support()
    {
        var t = New();
        Assert.Equal("\e[?2026;2$y", Replies(t, "\e[?2026$p"));
        Feed(t, "\e[?2026h");
        Assert.True(t.SynchronizedOutput);
        Assert.Equal("\e[?2026;1$y", Replies(t, "\e[?2026$p"));
        Feed(t, "\e[?2026l");
        Assert.False(t.SynchronizedOutput);
    }

    [Fact]
    public void Osc8_hyperlinks_attach_to_cells()
    {
        var t = New(); Feed(t, "a\e]8;;https://example.com\e\\bc\e]8;;\e\\d");
        Assert.Equal(0, t.Buffer[0, 0].Link);
        Assert.Equal("https://example.com", t.LinkUrl(t.Buffer[0, 1].Link));
        Assert.Equal(t.Buffer[0, 1].Link, t.Buffer[0, 2].Link);
        Assert.Equal(0, t.Buffer[0, 3].Link);
    }

    [Fact]
    public void Osc52_sets_clipboard_but_never_reads_it()
    {
        var t = New(); string? got = null; t.ClipboardWrite += s => got = s;
        Feed(t, "\e]52;c;" + Convert.ToBase64String(Encoding.UTF8.GetBytes("hello")) + "\a");
        Assert.Equal("hello", got);
        got = null; Feed(t, "\e]52;c;?\a");
        Assert.Null(got);
    }

    [Fact]
    public void Osc9_and_osc777_raise_notifications()
    {
        var t = New(); var seen = new List<(string, string)>(); t.Notification += (a, b) => seen.Add((a, b));
        Feed(t, "\e]9;build done\a\e]777;notify;Claude;needs approval\a\e]9;4;1;50\a");
        Assert.Equal([("", "build done"), ("Claude", "needs approval")], seen);   // 9;4 is progress, not a message
    }

    [Fact]
    public void Osc133_tracks_commands_with_exit_code_and_lines()
    {
        var t = New(20, 6); PromptMark? done = null; t.CommandFinished += m => done = m;
        Feed(t, "\e]133;A\a$ ls\e]133;B\a\r\n\e]133;C\afile1\r\nfile2\r\n\e]133;D;3\a\e]133;A\a$ ");
        Assert.Equal(2, t.Marks.Count);
        Assert.NotNull(done);
        Assert.Equal(3, done!.ExitCode);
        Assert.Equal(1, done.OutputStartLine - done.PromptLine);
        Assert.Equal(2, done.EndLine - done.OutputStartLine);
    }

    [Fact]
    public void Absolute_lines_survive_scrolling()
    {
        var t = New(10, 3); Feed(t, "x");
        var line = t.Buffer.AbsoluteLine(0);
        Feed(t, "\r\n\r\n\r\n\r\n");            // scroll two lines into history
        Assert.Equal('x', t.Buffer.CellAtLine(t.Buffer.HistoryLine(line), 0).Char.Value);
    }

    [Fact]
    public void Kitty_encoding_distinguishes_shift_enter_and_escape()
    {
        Assert.Equal("\e[13;2u", Encoding.UTF8.GetString(KeyEncoder.Encode(TermKey.Enter, KeyMods.Shift, false, KeyEncoder.KittyDisambiguate)));
        Assert.Equal("\r", Encoding.UTF8.GetString(KeyEncoder.Encode(TermKey.Enter, KeyMods.None, false, KeyEncoder.KittyDisambiguate)));
        Assert.Equal("\e[27u", Encoding.UTF8.GetString(KeyEncoder.Encode(TermKey.Escape, KeyMods.None, false, KeyEncoder.KittyDisambiguate)));
        Assert.Equal("\e[105;5u", Encoding.UTF8.GetString(KeyEncoder.EncodeText("i", KeyMods.Ctrl, KeyEncoder.KittyDisambiguate)));
        Assert.Equal("\r", Encoding.UTF8.GetString(KeyEncoder.Encode(TermKey.Enter, KeyMods.Shift, false)));   // legacy unchanged
    }
}
