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
    // The control paints in stacked layers so animation never forces the text to be laid out again:
    //   this control   : background color, picture/video, and effects that sit behind the text
    //   _animation     : a composited backdrop that can advance independently of terminal output
    //   _text          : cell colors, text, images, cursor, scrollbar and overlays (repaints only when content changes)
    //   _above         : effects that sit above the text
    // The text is turned into a PreparedFrame once per content change and shared by all three.

    private sealed class DrawLayer : Control
    {
        private readonly Action<DrawingContext> _draw;
        public DrawLayer(Action<DrawingContext> draw) { _draw = draw; IsHitTestVisible = false; }
        public override void Render(DrawingContext ctx) => _draw(ctx);
    }

    private static readonly string[] AsciiCells = Enumerable.Range(0, 128).Select(c => ((char)c).ToString()).ToArray();

    private readonly record struct VisibleCell(System.Text.Rune Char, Color Fg, Color Bg, CellAttrs Attrs);

    private sealed class PreparedRow(int columns)
    {
        public readonly VisibleCell[] Cells = new VisibleCell[columns];
        public readonly List<StyledRun> Runs = [];
        public readonly List<(Rect, Color)> Fills = [];
    }

    private PreparedRow[] _rowCache = [];
    private (double X, double Y, double Width, double Height, int Cols) _rowGeometry;

    private sealed record PreparedFrame(List<StyledRun> Runs, List<(Rect Rect, Color Color)> Fills, int Version, Size Size);

    private readonly AnimatedBackdrop _animation = new();
    private readonly DrawLayer _text;
    private readonly DrawLayer _above;
    private PreparedFrame? _prepared;
    private bool _frameDirty = true;
    private int _frameVersion;
    private bool _backUsesText, _aboveUsesText, _backAnimated, _aboveAnimated;

    /// <summary>Content changed (output, selection, cursor, scroll...): repaint the text, and any effect layer that reads the text.</summary>
    internal void Repaint()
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
        RenderFrame? frame = null;
        foreach (var fx in _effects)
        {
            if (fx.Stage != RenderStage.BehindText || fx == _animation.ComposedEffect) continue;
            frame ??= FrameForEffects(_backUsesText);
            if (frame is not null) fx.Draw(ctx, frame);
        }
    }

    private void RenderAbove(DrawingContext ctx)
    {
        var t0 = FrameStats.Begin();
        try { DrawAbove(ctx); } finally { FrameStats.End(t0); }
    }

    private void DrawAbove(DrawingContext ctx)
    {
        if (FrameForEffects(_aboveUsesText) is not { } frame) return;
        foreach (var fx in _effects) if (fx.Stage == RenderStage.AboveText) fx.Draw(ctx, frame);
    }

    private RenderFrame? FrameForEffects(bool readsText)
    {
        if (_session is null && _preview is null) return null;
        return MakeFrame(readsText ? EnsureFrame() : null);
    }

    private RenderFrame MakeFrame(PreparedFrame? prepared) => new()
    {
        Bounds = new Rect(Bounds.Size), CellW = _cellW, CellH = _cellH,
        Background = _defaultBg, Foreground = _defaultFg, CursorColor = _cursorColor, HasMedia = _layer.HasMedia,
        Runs = prepared is null ? [] : prepared.Runs,
        Version = prepared?.Version ?? 0, DrawRun = DrawRun, Time = _clock.Elapsed.TotalSeconds,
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

            var geometry = (PadX, PadY, _cellW, _cellH, cols);
            var newGrid = _rowGeometry != geometry || _rowCache.Length != rows;
            if (newGrid)
            {
                _rowGeometry = geometry;
                _rowCache = new PreparedRow[rows];
            }
            for (var r = 0; r < rows; r++)
            {
                var row = _rowCache[r] ??= new PreparedRow(cols);
                var changed = newGrid;
                var line = top + r;
                var cursorCol = showCursor && line == sb + buf.CursorRow ? buf.CursorCol : -1;
                for (var c = 0; c < cols; c++)
                {
                    var cell = buf.CellAtLine(line, c);
                    var (fg, bg, attrs) = Style(cell, line, c, c == cursorCol);
                    var visible = new VisibleCell(cell.Char, fg, bg, attrs);
                    if (row.Cells[c] == visible) continue;
                    row.Cells[c] = visible;
                    changed = true;
                }
                if (changed) PrepareRow(row, r);
                runs.AddRange(row.Runs);
                fills.AddRange(row.Fills);
            }
        }

        _frameDirty = false;
        return _prepared = new PreparedFrame(runs, fills, ++_frameVersion, Bounds.Size);
    }

    private void PrepareRow(PreparedRow row, int r)
    {
        row.Runs.Clear();
        row.Fills.Clear();
        var y = PadY + r * _cellH;
        for (int c = 0; c < row.Cells.Length;)
        {
            int start = c;
            var first = row.Cells[c];
            bool continuation = first.Attrs.HasFlag(CellAttrs.Continuation);
            bool hasInk = false;
            do
            {
                hasInk |= row.Cells[c].Char.Value != ' ';
                c++;
            }
            while (c < row.Cells.Length && row.Cells[c].Fg == first.Fg &&
                row.Cells[c].Bg == first.Bg && row.Cells[c].Attrs == first.Attrs);

            var x = PadX + start * _cellW;
            var width = (c - start) * _cellW;
            if (first.Bg != _defaultBg) row.Fills.Add((new Rect(x, y, width + 0.5, _cellH + 0.5), first.Bg));
            if (continuation || !hasInk && !first.Attrs.HasFlag(CellAttrs.Underline)) continue;
            var cells = new string[c - start];
            for (int i = 0; i < cells.Length; i++)
            {
                var ch = row.Cells[start + i].Char;
                cells[i] = ch.IsAscii ? AsciiCells[ch.Value] : ch.ToString();
            }
            row.Runs.Add(new StyledRun(string.Concat(cells), cells, x, y, width, first.Fg, first.Attrs, r, start));
        }
    }

    /// <summary>Paints one text run in <paramref name="color"/>, shifted by <paramref name="offset"/>.</summary>
    private void DrawRun(DrawingContext ctx, StyledRun run, Color color, Vector offset)
    {
        var attrs = run.Attrs;
        var brush = attrs.HasFlag(CellAttrs.Dim) ? BrushFor(Color.FromArgb((byte)(color.A * 0x99 / 0xFF), color.R, color.G, color.B)) : BrushFor(color);
        var tf = TypefaceFor(_profile.BoldIntenseText && attrs.HasFlag(CellAttrs.Bold), attrs.HasFlag(CellAttrs.Italic));
        var origin = new Point(run.X + offset.X, run.Y + offset.Y);
        var shaped = _textCache.Get(run.Text, tf, brush, attrs);
        var layout = shaped.Layout;
        // Use the shaped line when its advances fit. Otherwise keep each glyph at its terminal column.
        var perCell = run.Cells.Count > 1 && Math.Abs(layout.WidthIncludingTrailingWhitespace - run.Width) > 0.2;
        var halo = _layer.HasMedia && color.A == 0xFF ? BrushFor(Color.FromArgb(0xB0, 0, 0, 0)) : null;
        if (!perCell)
        {
            if (halo is not null) _textCache.Get(run.Text, tf, halo, CellAttrs.None).Layout.Draw(ctx, origin + new Vector(1, 1));
            layout.Draw(ctx, origin);
            return;
        }
        if ((attrs & (CellAttrs.Underline | CellAttrs.Strikethrough)) == 0 && run.Text.Length == run.Cells.Count &&
            _textCache.GetGrid(shaped, run.Text, tf) is { } grid)
        {
            if (halo is not null)
                using (ctx.PushTransform(Matrix.CreateTranslation(origin.X + 1, origin.Y + 1))) ctx.DrawGlyphRun(halo, grid);
            using (ctx.PushTransform(Matrix.CreateTranslation(origin))) ctx.DrawGlyphRun(brush, grid);
            return;
        }
        for (var i = 0; i < run.Cells.Count; i++)
        {
            var text = run.Cells[i];
            if (text.Length == 0 || text == " " && (attrs & (CellAttrs.Underline | CellAttrs.Strikethrough)) == 0) continue;
            var cell = origin + new Vector(i * _cellW, 0);
            if (halo is not null) _textCache.Get(text, tf, halo, CellAttrs.None).Layout.Draw(ctx, cell + new Vector(1, 1));
            _textCache.Get(text, tf, brush, attrs).Layout.Draw(ctx, cell);
        }
    }

    /// <summary>Resolves a cell's final colors, applying inverse video and the (block) cursor.</summary>
    private (Color Fg, Color Bg, CellAttrs Attrs) Style(Cell cell, int line, int c, bool isCursor)
    {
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
