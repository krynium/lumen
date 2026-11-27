using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using MyConsole.Terminal;

namespace MyConsole.Rendering;

/// <summary>One styled stretch of text on a single row, already positioned in control coordinates.</summary>
public readonly record struct StyledRun(
    string Text, IReadOnlyList<string> Cells, double X, double Y, double Width,
    Color Fg, CellAttrs Attrs, int Row, int StartCol);

/// <summary>
/// Everything an effect needs to know about the frame being painted: the visible text runs, the cell grid and
/// the colors. Built once per paint by <see cref="TerminalControl"/>; effects only read it.
/// </summary>
public sealed class RenderFrame
{
    public required Rect Bounds { get; init; }
    public required double CellW { get; init; }
    public required double CellH { get; init; }
    public required Color Background { get; init; }
    public required Color Foreground { get; init; }
    public required Color? CursorColor { get; init; }
    public required bool HasMedia { get; init; }
    public required IReadOnlyList<StyledRun> Runs { get; init; }

    /// <summary>Seconds since the control started. Animated effects derive everything from this, so they stay stateless.</summary>
    public double Time { get; init; }

    /// <summary>Changes whenever the visible text changes. Effects can cache anything derived from the text against it.</summary>
    public int Version { get; init; }

    /// <summary>Cursor cell in control coordinates, or null when it is hidden.</summary>
    public Rect? CursorRect { get; init; }

    /// <summary>
    /// Draws the frame's text again. <paramref name="color"/> recolors each run (return null to skip it),
    /// <paramref name="offset"/> shifts it. This is how effects reuse the exact glyph layout of the real text.
    /// </summary>
    public required System.Action<DrawingContext, StyledRun, Color, Vector> DrawRun { get; init; }

    public void DrawRuns(DrawingContext ctx, System.Func<StyledRun, Color?> color, Vector offset = default)
    {
        foreach (var run in Runs)
            if (color(run) is { } c) DrawRun(ctx, run, c, offset);
    }
}

/// <summary>Where in the paint order an effect runs.</summary>
public enum RenderStage
{
    /// <summary>After the background and cell colors, before the real text (glows, shadows, trails).</summary>
    BehindText,
    /// <summary>After the text and cursor (scanlines, vignettes, tints, overlays).</summary>
    AboveText,
}

/// <summary>
/// A pluggable visual effect. Add one by implementing this and exporting it from an <see cref="IEffectPlugin"/>;
/// the terminal's own drawing code never needs to change.
/// </summary>
public interface IRenderEffect
{
    RenderStage Stage { get; }
    void Draw(DrawingContext ctx, RenderFrame frame);

    /// <summary>True if the effect reads the text runs (glow, neon). Effects that ignore them (rain) are not repainted on output.</summary>
    bool DependsOnText => false;
}

/// <summary>An effect that also changes the color of the real text (for example a neon tube's white-hot core).</summary>
public interface ITextRecolor
{
    Color Recolor(StyledRun run, RenderFrame frame);
}

/// <summary>An effect that changes over time. The control repaints at <see cref="FrameInterval"/> while it is visible.</summary>
public interface IAnimatedEffect
{
    TimeSpan FrameInterval { get; }
}

/// <summary>A background animation that can paint a frame without touching the terminal or the UI thread.</summary>
public interface ICompositorBackdrop : IRenderEffect, IAnimatedEffect
{
    Action<ImmediateDrawingContext, Rect, double> CreatePainter(Color foreground);
}
