using System.Text;
using MyConsole.Terminal;

namespace MyConsole.Terminal.Tests;

public class HistoryTests
{
    private static void Feed(TerminalEmulator emu, string text) => emu.Feed(Encoding.UTF8.GetBytes(text));
    private static string History(ScreenBuffer b) => b.ReadText(0, b.ScrollbackCount + b.Rows - 1).TrimEnd('\n');

    [Theory]
    [InlineData("hello world")]
    [InlineData("before 界🚀 after")]
    [InlineData("1234界1234界")]
    [InlineData("word    word  ")]
    [InlineData("first\r\n\r\nsecond line with wrapping\r\nlast")]
    public void Reflow_preserves_text_spaces_and_hard_breaks(string text)
    {
        var emu = new TerminalEmulator(12, 3);
        Feed(emu, text);
        var expected = text.Replace("\r\n", "\n");
        foreach (var width in new[] { 5, 19, 1, 4, 12 })
        {
            emu.Resize(width, 3);
            Assert.Equal(expected, History(emu.Buffer));
        }
        Feed(emu, "!");
        Assert.Equal(expected + "!", History(emu.Buffer));
    }

    [Fact]
    public void Narrowing_full_scrollback_retains_every_existing_line()
    {
        var emu = new TerminalEmulator(12, 3);
        var text = string.Join("\r\n", Enumerable.Range(0, ScreenBuffer.MaxScrollback + 3).Select(i => $"{i:D5}-record"));
        Feed(emu, text);
        var expected = History(emu.Buffer);
        emu.Resize(3, 3);
        emu.Resize(12, 3);
        Assert.Equal(expected, History(emu.Buffer));
    }

    [Fact]
    public void Alternate_screen_resize_preserves_primary_history_and_insertion_point()
    {
        var emu = new TerminalEmulator(15, 4);
        Feed(emu, "original text\e[?1049h\e[2J\e[Heditor");
        emu.Resize(5, 3);
        Feed(emu, "\e[?1049l!");
        Assert.Equal("original text!", History(emu.Buffer));
    }

    [Theory]
    [InlineData("echo $HOME")]
    [InlineData("echo x > file")]
    [InlineData("printf '%s' 'one\ntwo'")]
    public void Command_and_output_survive_reflow_and_redraw(string command)
    {
        var emu = new TerminalEmulator(14, 4);
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(command));
        Feed(emu, $"\e]133;A\a$ {command}\r\n\e]133;C;cmd64={encoded};\aabcdef");
        emu.Resize(4, 4);
        Feed(emu, "ghijk\r\n\e]133;D;7\a\e]133;A\a$ ");
        var result = emu.LastCompletedCommand!.Value;
        Assert.Equal(command, result.Command);
        Assert.Equal("abcdefghijk", result.Output);
        Assert.Equal(7, result.Exit);
        Feed(emu, "\e[2J");
        Assert.Equal(result, emu.LastCompletedCommand);
    }

    [Fact]
    public void Plain_command_marks_export_output_without_guessing_a_command()
    {
        var emu = new TerminalEmulator(40, 4);
        Feed(emu, "\e]133;A\a$ echo $HOME\r\n\e]133;C\a/somewhere\r\n\e]133;D;0\a");
        var result = emu.LastCompletedCommand!.Value;
        Assert.Null(result.Command);
        Assert.Equal("/somewhere", result.Output);
    }
}
