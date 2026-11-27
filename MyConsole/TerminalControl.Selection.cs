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
    // ---- selection ----

    private bool IsSelected(int line, int col)
    {
        if (_selStart is not { } a || _selEnd is not { } b) return false;
        var (s, e) = Order(a, b);
        if (line < s.Line || line > e.Line) return false;
        if (line == s.Line && col < s.Col) return false;
        if (line == e.Line && col > e.Col) return false;
        return true;
    }

    private static ((int Line, int Col) Start, (int Line, int Col) End) Order((int Line, int Col) a, (int Line, int Col) b) =>
        a.Line < b.Line || (a.Line == b.Line && a.Col <= b.Col) ? (a, b) : (b, a);

    public bool HasSelection => _selStart is not null && _selEnd is not null && _selStart != _selEnd;

    private void ClearSelection()
    {
        if (_selStart is null && _selEnd is null) return;
        _selStart = _selEnd = null;
        Repaint();
    }

    private string SelectedText()
    {
        var emu = _session?.Emulator;
        if (emu is null || _selStart is not { } a || _selEnd is not { } b) return "";
        var (s, e) = Order(a, b);
        var sbd = new System.Text.StringBuilder();
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            var last = buf.ScrollbackCount + buf.Rows - 1;
            for (var line = Math.Max(0, s.Line); line <= Math.Min(e.Line, last); line++)
            {
                var from = line == s.Line ? s.Col : 0;
                var to = line == e.Line ? Math.Min(e.Col, buf.Cols - 1) : buf.Cols - 1;
                var row = new System.Text.StringBuilder();
                for (var c = from; c <= to; c++)
                {
                    var cell = buf.CellAtLine(line, c);
                    if (!cell.Attrs.HasFlag(CellAttrs.Continuation)) row.Append(cell.Char.ToString());
                }
                sbd.Append(row.ToString().TrimEnd(' '));
                if (line < e.Line) sbd.Append('\n');
            }
        }
        return sbd.ToString();
    }

    private async System.Threading.Tasks.Task CopyAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        var text = SelectedText();
        if (clipboard is null || text.Length == 0) return;
        await clipboard.SetTextAsync(text);
    }

    private static bool IsWordChar(int ch) => ch > ' ' && "\"'`()[]{}<>,;|".IndexOf((char)ch) < 0;

    private void SelectWordAt(TerminalEmulator emu, int line, int col)
    {
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            if (!IsWordChar(buf.CellAtLine(line, col).Char.Value)) { _selStart = _selEnd = (line, col); return; }
            int a = col, b = col;
            while (a > 0 && IsWordChar(buf.CellAtLine(line, a - 1).Char.Value)) a--;
            while (b < buf.Cols - 1 && IsWordChar(buf.CellAtLine(line, b + 1).Char.Value)) b++;
            _selStart = (line, a); _selEnd = (line, b);
        }
    }

    // ---- scrollbar (with a tick for every command prompt) ----

    private const double ScrollbarHit = 12;
    private bool _draggingScrollbar, _overScrollbar;

    private bool ScrollbarVisible(TerminalEmulator emu)
    {
        if (_preview is not null) return false;
        lock (emu.SyncRoot) return !emu.Buffer.IsAlternate && emu.Buffer.ScrollbackCount > 0;
    }

    /// <summary>Scrolls so the thumb's middle is at <paramref name="y"/>.</summary>
    private void ScrollToY(TerminalEmulator emu, double y)
    {
        int sb, rows;
        lock (emu.SyncRoot) { sb = emu.Buffer.ScrollbackCount; rows = emu.Buffer.Rows; }
        var total = sb + rows;
        var topLine = (int)Math.Round(y / Math.Max(1, Bounds.Height) * total - rows / 2.0);
        var next = Math.Clamp(sb - topLine, 0, sb);
        if (next == _viewOffset) return;
        _viewOffset = next;
        Repaint();
    }

    private void DrawScrollbar(DrawingContext ctx, TerminalEmulator emu)
    {
        if (!ScrollbarVisible(emu)) return;
        int sb, rows;
        List<(int Line, bool Ok)> ticks = [];
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            sb = buf.ScrollbackCount; rows = buf.Rows;
            foreach (var mark in emu.Marks)
            {
                var line = buf.HistoryLine(mark.PromptLine);
                if (line >= 0 && mark.ExitCode is { } code) ticks.Add((line, code == 0));
            }
        }
        var total = (double)(sb + rows);
        var h = Bounds.Height;
        var wide = _overScrollbar || _draggingScrollbar;
        var w = wide ? 8.0 : 4.0;
        var x = Bounds.Width - w - 2;

        foreach (var (line, ok) in ticks)
        {
            var y = line / total * h;
            var color = ok ? Color.FromArgb(0xB0, 0x4E, 0xC9, 0x7B) : Color.FromArgb(0xD0, 0xF1, 0x4C, 0x4C);
            ctx.FillRectangle(BrushFor(color), new Rect(x - 3, y, w + 3, 2));
        }

        var top = (sb - _viewOffset) / total * h;
        var thumbH = Math.Max(24, rows / total * h);
        var alpha = (byte)(wide ? 0x90 : _viewOffset > 0 ? 0x60 : 0x30);
        ctx.DrawRectangle(BrushFor(Color.FromArgb(alpha, 0xC8, 0xC8, 0xC8)), null,
            new Rect(x, Math.Min(top, h - thumbH), w, thumbH), w / 2, w / 2);
    }
}
