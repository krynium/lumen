using MyConsole.Terminal;
using Xunit;

namespace MyConsole.Terminal.Tests;

public class InlineImageTests
{
    // 1x1 transparent PNG
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private static TerminalEmulator Feed(string text)
    {
        var emu = new TerminalEmulator(40, 10);
        emu.Feed(System.Text.Encoding.UTF8.GetBytes(text));
        return emu;
    }

    [Fact]
    public void ImageSizeIsReadFromPng()
    {
        Assert.True(ImageInfo.TryGetSize(Convert.FromBase64String(Png), out var w, out var h));
        Assert.Equal((1, 1), (w, h));
    }

    [Fact]
    public void InlineImageReservesRowsAndMovesCursorBelow()
    {
        var emu = Feed($"\e]1337;File=inline=1;height=3:{Png}\a");
        var image = Assert.Single(emu.Images);
        Assert.Equal(3, image.Rows);
        Assert.Equal(0, image.Line);
        Assert.Equal(3, emu.Buffer.CursorRow);
    }

    [Fact]
    public void NonInlineFilesAreIgnored()
    {
        var emu = Feed($"\e]1337;File=name=a.png:{Png}\a");
        Assert.Empty(emu.Images);
    }

    [Fact]
    public void BadBase64IsIgnored()
    {
        var emu = Feed("\e]1337;File=inline=1:!!!notbase64\a");
        Assert.Empty(emu.Images);
    }
}

public class EraseMarksTests
{
    [Fact]
    public void ClearingTheScreenForgetsCommandMarks()
    {
        var emu = new TerminalEmulator(20, 5);
        emu.Feed(System.Text.Encoding.UTF8.GetBytes("\e]133;A\a$ ls\r\n\e]133;C\a\e]133;D;0\a\e]133;A\a"));
        Assert.True(emu.HasShellIntegration);
        emu.Feed(System.Text.Encoding.UTF8.GetBytes("\e[H\e[2J\e[3J"));
        Assert.False(emu.HasShellIntegration);
    }
}
