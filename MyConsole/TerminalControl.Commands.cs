using Avalonia.Input.Platform;
using MyConsole.Rendering;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using MyConsole.Profiles;
using MyConsole.Terminal;

namespace MyConsole;

public sealed partial class TerminalControl
{
    // ---- zoom, clear, working directory ----

    public string? WorkingDirectory => _session?.Emulator.Cwd;

    public void Zoom(double delta)
    {
        var target = Math.Clamp(_profile.FontSize + _zoom + delta, Profile.MinFontSize, Profile.MaxFontSize);
        _zoom = target - _profile.FontSize;
        ApplyZoom();
    }

    public void ResetZoom()
    {
        _zoom = 0;
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        _fontSize = Math.Clamp(_profile.FontSize + _zoom, Profile.MinFontSize, Profile.MaxFontSize);
        _typefaces.Clear();
        MeasureCell();
        InvalidateMeasure();
        InvalidateArrange();      // fewer or more columns now fit, so the shell is resized
        Repaint();
    }

    /// <summary>Clears the screen and the scrollback, then asks the shell to redraw its prompt.</summary>
    public void ClearScreenAndHistory()
    {
        var session = _session;
        if (session is null) return;
        lock (session.Emulator.SyncRoot) session.Emulator.EraseDisplay(3);
        _viewOffset = 0;
        _selStart = _selEnd = null;
        ClearFind();
        session.Send([0x0C]);                       // Ctrl+L
        Repaint();
    }

    // ---- commands (shell integration) ----

    private PromptMark? MarkAt(ScreenBuffer buf, IReadOnlyList<PromptMark> marks, int historyLine)
    {
        var abs = buf.AbsoluteOfHistoryLine(historyLine);
        return marks.LastOrDefault(m => m.PromptLine <= abs);
    }

    /// <summary>Scrolls to the previous (<paramref name="forward"/> false) or next command prompt.</summary>
    public bool JumpToPrompt(bool forward)
    {
        var emu = _session?.Emulator;
        if (emu is null || !emu.HasShellIntegration) return false;
        int sb, rows, target = -1;
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            sb = buf.ScrollbackCount; rows = buf.Rows;
            var viewTop = sb - _viewOffset;
            var lines = emu.Marks.Select(m => buf.HistoryLine(m.PromptLine)).Where(l => l >= 0).Distinct().OrderBy(l => l).ToList();
            target = forward ? lines.FirstOrDefault(l => l > viewTop, -1) : lines.LastOrDefault(l => l < viewTop, -1);
        }
        if (target < 0)
        {
            if (forward) { _viewOffset = 0; Repaint(); }       // past the last prompt: back to the live screen
            return forward;
        }
        _viewOffset = Math.Clamp(sb - target, 0, sb);
        Repaint();
        return true;
    }

    /// <summary>The most recent finished command's text, output and exit status, or null if shell integration has not reported one.</summary>
    public (string Command, string Output, int Exit)? LastCommand()
    {
        var emu = _session?.Emulator;
        if (emu is null) return null;
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            var mark = emu.Marks.LastOrDefault(m => m.IsFinished && m.OutputStartLine is not null && m.EndLine is not null);
            if (mark is null) return null;
            var from = buf.HistoryLine(mark.OutputStartLine!.Value);
            var to = buf.HistoryLine(mark.EndLine!.Value - 1);
            var promptLine = buf.HistoryLine(mark.PromptLine);
            if (from < 0 || to < from) return null;
            return (CommandText(buf, promptLine, from), Lines(buf, from, to), mark.ExitCode ?? 0);
        }
    }

    private static string Lines(ScreenBuffer buf, int from, int to) =>
        string.Join("\n", Enumerable.Range(from, to - from + 1).Select(l => LineText(buf, l).TrimEnd())).TrimEnd();

    /// <summary>The typed command: the prompt line(s) with the prompt itself cut off at its last common marker.</summary>
    private static string CommandText(ScreenBuffer buf, int promptLine, int outputStart)
    {
        if (promptLine < 0) return "";
        var text = Lines(buf, promptLine, Math.Max(promptLine, outputStart - 1));
        // Prompts end in a symbol followed by a space; the command is what comes after the last one.
        var idx = text.LastIndexOfAny(['❯', '$', '%', '>', '#', '➜', '»']);
        return (idx >= 0 && idx + 1 < text.Length ? text[(idx + 1)..] : text).Trim();
    }

    /// <summary>Selects the output of the command under the view (or the last one) so it can be copied.</summary>
    public bool SelectLastOutput()
    {
        var emu = _session?.Emulator;
        if (emu is null) return false;
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            var mark = emu.Marks.LastOrDefault(m => m.IsFinished && m.OutputStartLine is not null && m.EndLine is not null);
            if (mark is null) return false;
            var from = buf.HistoryLine(mark.OutputStartLine!.Value);
            var to = buf.HistoryLine(mark.EndLine!.Value - 1);
            if (from < 0 || to < from) return false;
            _selStart = (from, 0);
            _selEnd = (to, buf.Cols - 1);
        }
        Repaint();
        return true;
    }

    /// <summary>Copies the last command as a Markdown block — ready to paste into an AI chat. Returns false if there is none.</summary>
    public async System.Threading.Tasks.Task<bool> CopyLastCommandAsMarkdownAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null || LastCommand() is not { } cmd) return false;
        var fence = new string('`', Math.Max(3, LongestBacktickRun(cmd.Output) + 1));
        var status = cmd.Exit == 0 ? "" : $"\n(exit status {cmd.Exit})";
        await clipboard.SetTextAsync($"{fence}console\n$ {cmd.Command}\n{cmd.Output}{status}\n{fence}\n");
        return true;
    }

    /// <summary>Copies the current selection (or the whole screen when nothing is selected) as a fenced Markdown block.</summary>
    public async System.Threading.Tasks.Task<bool> CopySelectionAsMarkdownAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        var text = HasSelection ? SelectedText() : ScreenText();
        if (clipboard is null || text.Length == 0) return false;
        var fence = new string('`', Math.Max(3, LongestBacktickRun(text) + 1));
        await clipboard.SetTextAsync($"{fence}\n{text}\n{fence}\n");
        return true;
    }

    private static int LongestBacktickRun(string text)
    {
        int best = 0, run = 0;
        foreach (var ch in text) { run = ch == '`' ? run + 1 : 0; best = Math.Max(best, run); }
        return best;
    }

    private string ScreenText()
    {
        var emu = _session?.Emulator;
        if (emu is null) return "";
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            return Lines(buf, buf.ScrollbackCount, buf.ScrollbackCount + buf.Rows - 1);
        }
    }

    /// <summary>Saves everything in the scrollback and on screen to a text file. Returns the path.</summary>
    public string? SaveTranscript(string directory)
    {
        var emu = _session?.Emulator;
        if (emu is null) return null;
        string text;
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            text = Lines(buf, 0, buf.ScrollbackCount + buf.Rows - 1);
        }
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, $"{_profile.Name}-{DateTime.Now:yyyyMMdd-HHmmss}.txt".Replace('/', '_'));
        File.WriteAllText(path, text + "\n");
        return path;
    }
}
