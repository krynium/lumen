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
    // ---- layers ----
    // The control paints in three stacked layers so animation never forces the text to be laid out again:
    //   this control   : background color, picture/video, and effects that sit behind the text
    //   _text          : cell colors, text, images, cursor, scrollbar and overlays (repaints only when content changes)
    //   _above         : effects that sit above the text
    // The text is turned into a PreparedFrame once per content change and shared by all three.

    private sealed class DrawLayer : Control
    {
        private readonly Action<DrawingContext> _draw;
        public DrawLayer(Action<DrawingContext> draw) { _draw = draw; IsHitTestVisible = false; }
        public override void Render(DrawingContext ctx) => _draw(ctx);
    }

    private sealed record PreparedFrame(List<StyledRun> Runs, List<(Rect Rect, Color Color)> Fills, int Version, Size Size);

    private readonly DrawLayer _text;
    private readonly DrawLayer _above;
    private PreparedFrame? _prepared;
    private bool _frameDirty = true;
    private int _frameVersion;
    private bool _backUsesText, _aboveUsesText, _backAnimated, _aboveAnimated;

    /// <summary>Content changed (output, selection, cursor, scroll...): repaint the text, and any effect layer that reads the text.</summary>
    private void Repaint()
    {
        _frameDirty = true;
        _text.InvalidateVisual();
        if (_backUsesText) InvalidateVisual();
        if (_aboveUsesText) _above.InvalidateVisual();
    }

    /// <summary>Everything changed (colors, font, size): repaint all layers.</summary>
    private void RepaintAll()
    {
        _frameDirty = true;
        _text.InvalidateVisual();
        _above.InvalidateVisual();
        InvalidateVisual();
    }

    /// <summary>Repaints every open terminal (used by the frame-timing overlay).</summary>
    public static void RepaintEverything()
    {
        lock (Live)
            foreach (var weak in Live)
                if (weak.TryGetTarget(out var t)) t.RepaintAll();
    }

    private void ClassifyEffects()
    {
        bool Behind(IRenderEffect e) => e.Stage == RenderStage.BehindText;
        _backUsesText = _effects.Any(e => Behind(e) && e.DependsOnText);
        _aboveUsesText = _effects.Any(e => !Behind(e) && e.DependsOnText);
        _backAnimated = _effects.Any(e => Behind(e) && RenderEffects.Interval(e) is not null);
        _aboveAnimated = _effects.Any(e => !Behind(e) && RenderEffects.Interval(e) is not null);
        _above.IsVisible = _effects.Any(e => !Behind(e));
    }

    private int _backdropPending;

    /// <summary>A new video frame: only the background layer needs to repaint.</summary>
    private void RequestBackdrop()
    {
        if (System.Threading.Interlocked.Exchange(ref _backdropPending, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            System.Threading.Interlocked.Exchange(ref _backdropPending, 0);
            InvalidateVisual();
        }, DispatcherPriority.Render);
    }

    /// <summary>The background layer (this control): color, picture/video, then effects behind the text.</summary>
    public override void Render(DrawingContext ctx)
    {
        var t0 = FrameStats.Begin();
        try { RenderBackdrop(ctx); } finally { FrameStats.End(t0); }
    }

    private void RenderBackdrop(DrawingContext ctx)
    {
        var bounds = new Rect(Bounds.Size);
        ctx.FillRectangle(BrushFor(_defaultBg), bounds);       // also what makes the whole control hit-testable
        _layer.Draw(ctx, bounds);                               // picture / video sits between the background color and the text
        if (_effects.Count == 0 || EnsureFrame() is not { } prepared) return;
        var frame = MakeFrame(prepared);
        foreach (var fx in _effects) if (fx.Stage == RenderStage.BehindText) fx.Draw(ctx, frame);
    }

    private void RenderAbove(DrawingContext ctx)
    {
        var t0 = FrameStats.Begin();
        try { DrawAbove(ctx); } finally { FrameStats.End(t0); }
    }

    private void DrawAbove(DrawingContext ctx)
    {
        if (EnsureFrame() is not { } prepared) return;
        var frame = MakeFrame(prepared);
        foreach (var fx in _effects) if (fx.Stage == RenderStage.AboveText) fx.Draw(ctx, frame);
    }

    private RenderFrame MakeFrame(PreparedFrame prepared) => new()
    {
        Bounds = new Rect(Bounds.Size), CellW = _cellW, CellH = _cellH,
        Background = _defaultBg, Foreground = _defaultFg, CursorColor = _cursorColor, HasMedia = _layer.HasMedia,
        Runs = prepared.Runs, Version = prepared.Version, DrawRun = DrawRun, Time = _clock.Elapsed.TotalSeconds,
    };

    /// <summary>The text layer: cell colors, text, then everything that belongs to the terminal itself.</summary>
    private void RenderText(DrawingContext ctx)
    {
        var t0 = FrameStats.Begin();
        try { DrawText(ctx); } finally { FrameStats.End(t0); }
        if (FrameStats.Enabled) DrawStats(ctx);
    }

    private void DrawStats(DrawingContext ctx)
    {
        var text = Format(FrameStats.Summary(), TypefaceFor(false, false), BrushFor(Color.Parse("#FFE07A")));
        var box = new Rect(Bounds.Width - text.Width - 14, 6, text.Width + 8, text.Height + 4);
        ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), box);
        ctx.DrawText(text, new Point(box.X + 4, box.Y + 2));
    }

    private void DrawText(DrawingContext ctx)
    {
        var emu = _session?.Emulator ?? _preview;
        if (emu is null)
        {
            if (_startError is not null)
                ctx.DrawText(Format(_startError, TypefaceFor(false, false), BrushFor(Color.Parse("#F14C4C"))), new Point(16, 16));
            return;
        }

        if (EnsureFrame() is not { } prepared) return;
        foreach (var (rect, color) in prepared.Fills) ctx.FillRectangle(BrushFor(color), rect);
        var frame = MakeFrame(prepared);
        var recolor = _effects.OfType<ITextRecolor>().FirstOrDefault();
        frame.DrawRuns(ctx, run => recolor?.Recolor(run, frame) ?? run.Fg, default);

        DrawImages(ctx, emu);
        DrawScrollbar(ctx, emu);
        DrawCursorShape(ctx, emu);
        if (_dimmed) ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), new Rect(Bounds.Size));
        if (DateTime.UtcNow < _bellUntil)
            ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), new Rect(Bounds.Size));
        DrawScrollIndicator(ctx, emu);

        if (_layer.Problem is { } problem)
        {
            var note = Format(problem, TypefaceFor(false, false), BrushFor(Color.FromArgb(0xE0, 0xF1, 0x4C, 0x4C)));
            ctx.DrawText(note, new Point(8, Math.Max(0, Bounds.Height - note.Height - 6)));
        }
    }

    /// <summary>Turns the visible screen into positioned text runs and cell fills. Done once per content change, then shared.</summary>
    private PreparedFrame? EnsureFrame()
    {
        if (!_frameDirty && _prepared is { } cached && cached.Size == Bounds.Size) return cached;
        var emu = _session?.Emulator ?? _preview;
        if (emu is null) return null;

        var runs = new List<StyledRun>();
        var fills = new List<(Rect, Color)>();
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            var sb = _preview is null ? buf.ScrollbackCount : 0;
            if (buf.IsAlternate) _viewOffset = 0;
            else if (_viewOffset > 0) _viewOffset = Math.Clamp(_viewOffset + (sb - _lastSb), 0, sb);   // stay on the same text as output arrives
            _lastSb = sb;
            var focused = _preview is not null || IsFocused;
            var blinkOn = _preview is not null || !emu.CursorBlink || _cursorOn;
            var cursorShown = emu.CursorVisible && _viewOffset == 0;
            var showCursor = cursorShown && focused && blinkOn && emu.CursorShape == CursorShape.Block;   // block cursor = inverted cell
            var rows = _preview is null ? Math.Min(buf.Rows, _rows + 1) : buf.Rows;
            var cols = buf.Cols;
            var top = sb - _viewOffset;                                       // history line shown on screen row 0

            for (var r = 0; r < rows; r++)
            {
                var line = top + r;
                var y = PadY + r * _cellH;
                var c = 0;
                while (c < cols)
                {
                    var start = c;
                    var (fg, bg, attrs) = Style(buf, line, sb, c, showCursor);
                    var text = new System.Text.StringBuilder();
                    var cellTexts = new List<string>();
                    while (c < cols && Style(buf, line, sb, c, showCursor) == (fg, bg, attrs))
                    {
                        var cellHere = buf.CellAtLine(line, c);
                        var ch = cellHere.Attrs.HasFlag(CellAttrs.Continuation) ? "" : cellHere.Char.ToString();
                        text.Append(ch);
                        cellTexts.Add(ch);
                        c++;
                    }

                    var x = PadX + start * _cellW;
                    var width = (c - start) * _cellW;
                    if (bg != _defaultBg) fills.Add((new Rect(x, y, width + 0.5, _cellH + 0.5), bg));

                    var s = text.ToString();
                    if (s.AsSpan().Trim(' ').IsEmpty && !attrs.HasFlag(CellAttrs.Underline)) continue;

                    runs.Add(new StyledRun(s, cellTexts, x, y, width, fg, attrs, r, start));
                }
            }
        }

        _frameDirty = false;
        return _prepared = new PreparedFrame(runs, fills, ++_frameVersion, Bounds.Size);
    }

    /// <summary>Paints one text run in <paramref name="color"/>, shifted by <paramref name="offset"/>.</summary>
    private void DrawRun(DrawingContext ctx, StyledRun run, Color color, Vector offset)
    {
        var attrs = run.Attrs;
        var brush = attrs.HasFlag(CellAttrs.Dim) ? BrushFor(Color.FromArgb((byte)(color.A * 0x99 / 0xFF), color.R, color.G, color.B)) : BrushFor(color);
        var tf = TypefaceFor(_profile.BoldIntenseText && attrs.HasFlag(CellAttrs.Bold), attrs.HasFlag(CellAttrs.Italic));
        var decorations = new TextDecorationCollection();
        if (attrs.HasFlag(CellAttrs.Underline)) decorations.AddRange(TextDecorations.Underline);
        if (attrs.HasFlag(CellAttrs.Strikethrough)) decorations.AddRange(TextDecorations.Strikethrough);

        var origin = new Point(run.X + offset.X, run.Y + offset.Y);
        var ft = Format(run.Text, tf, brush);
        // If the font's glyph width differs from our pixel-snapped cell, a run would drift off the grid
        // (and jump when a selection splits it), so such runs are drawn one cell at a time.
        var perCell = run.Cells.Count > 1 && Math.Abs(ft.WidthIncludingTrailingWhitespace - run.Width) > 0.2;
        var halo = _layer.HasMedia && color.A == 0xFF ? BrushFor(Color.FromArgb(0xB0, 0, 0, 0)) : null;   // keeps text readable over bright media
        if (!perCell)
        {
            if (decorations.Count > 0) ft.SetTextDecorations(decorations);
            if (halo is not null) ctx.DrawText(Format(run.Text, tf, halo), origin + new Vector(1, 1));
            ctx.DrawText(ft, origin);
        }
        else
        {
            for (var i = 0; i < run.Cells.Count; i++)
            {
                if (run.Cells[i] == " " && decorations.Count == 0) continue;
                var cell = origin + new Vector(i * _cellW, 0);
                if (halo is not null) ctx.DrawText(Format(run.Cells[i], tf, halo), cell + new Vector(1, 1));
                var one = Format(run.Cells[i], tf, brush);
                if (decorations.Count > 0) one.SetTextDecorations(decorations);
                ctx.DrawText(one, cell);
            }
        }
    }

    /// <summary>Resolves a cell's final colors, applying inverse video and the (block) cursor.</summary>
    private (Color Fg, Color Bg, CellAttrs Attrs) Style(ScreenBuffer buf, int line, int sb, int c, bool showCursor)
    {
        var cell = buf.CellAtLine(line, c);
        if (IsSelected(line, c))
            return (Colors.White, SelectionColor, cell.Attrs & ~CellAttrs.Inverse);
        if (_matchesByLine is not null && _matchesByLine.TryGetValue(line, out var hits))
            foreach (var (col, len) in hits)
                if (c >= col && c < col + len)
                {
                    var current = _matchIndex >= 0 && _matchList[_matchIndex] == (line, col, len);
                    return (Colors.Black, current ? Color.FromRgb(0xFF, 0x96, 0x32) : Color.FromRgb(0xE6, 0xD1, 0x4A), cell.Attrs & ~CellAttrs.Inverse);
                }
        var fg = TerminalPalette.Resolve(cell.Fg, _defaultFg, _ansi);
        var bg = TerminalPalette.Resolve(cell.Bg, _defaultBg, _ansi);
        var inverse = cell.Attrs.HasFlag(CellAttrs.Inverse);
        var isCursor = showCursor && line == sb + buf.CursorRow && c == buf.CursorCol;
        if (isCursor && _cursorColor is { } cursor)
        {
            // A custom cursor is a solid block of that color with text in whichever of black/white reads best.
            var luma = 0.299 * cursor.R + 0.587 * cursor.G + 0.114 * cursor.B;
            return (luma > 140 ? Colors.Black : Colors.White, cursor, cell.Attrs & ~CellAttrs.Inverse);
        }
        if (isCursor) inverse = !inverse;
        if (inverse) (fg, bg) = (bg, fg);
        return (fg, bg, cell.Attrs & ~CellAttrs.Inverse);
    }

    /// <summary>Typing or pasting jumps back to the live screen and drops any selection.</summary>
    private void ResetView()
    {
        RestartBlink();
        if (_viewOffset == 0 && _selStart is null) return;
        _viewOffset = 0;
        _selStart = _selEnd = null;
        Repaint();
    }

    /// <summary>Underline and bar cursors, plus the hollow outline a block cursor shows when the terminal is not focused.</summary>
    private void DrawCursorShape(DrawingContext ctx, TerminalEmulator emu)
    {
        if (!emu.CursorVisible || _viewOffset != 0) return;
        var focused = _preview is not null || IsFocused;
        var blinkOn = _preview is not null || !emu.CursorBlink || _cursorOn;
        int sb, row, col;
        lock (emu.SyncRoot) { sb = _preview is null ? emu.Buffer.ScrollbackCount : 0; row = emu.Buffer.CursorRow; col = emu.Buffer.CursorCol; }
        _ = sb;
        var color = _cursorColor ?? _defaultFg;
        var x = PadX + col * _cellW;
        var y = PadY + row * _cellH;
        var brush = BrushFor(color);
        if (focused && emu.CursorShape == CursorShape.Block) return;      // already drawn as an inverted cell
        if (!focused)
            ctx.DrawRectangle(null, new Pen(brush, 1), new Rect(x + 0.5, y + 0.5, _cellW - 1, _cellH - 1));
        else if (blinkOn && emu.CursorShape == CursorShape.Underline)
            ctx.FillRectangle(brush, new Rect(x, y + _cellH - 2, _cellW, 2));
        else if (blinkOn)
            ctx.FillRectangle(brush, new Rect(x, y, 2, _cellH));
    }

    private void DrawScrollIndicator(DrawingContext ctx, TerminalEmulator emu)
    {
        if (_viewOffset <= 0 || _preview is not null) return;
        int sb, rows;
        lock (emu.SyncRoot) { sb = emu.Buffer.ScrollbackCount; rows = emu.Buffer.Rows; }
        var total = (double)(sb + rows);
        var h = Math.Max(24, Bounds.Height * rows / total);
        var y = (Bounds.Height - h) * (sb - _viewOffset) / Math.Max(1, sb);
        ctx.DrawRectangle(BrushFor(Color.FromArgb(0x90, 0xC8, 0xC8, 0xC8)), null,
            new Rect(Bounds.Width - 6, y, 4, h), 2, 2);
    }
}
