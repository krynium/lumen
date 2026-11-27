using System;
using System.Threading;
using Avalonia.Media;

namespace MyConsole.Rendering;

/// <summary>
/// Neon tube look. Three things a plain blur lacks: the glyph itself becomes a white-hot core, the light around it
/// is the fully saturated version of the color, and the glow layers are additive so they add up like real light
/// (overlapping letters and tight spots burn brighter). <c>Strength</c> is 0..1.
/// </summary>
public sealed class NeonEffect(double strength, bool flicker = false) : IRenderEffect, ITextRecolor, IAnimatedEffect
{
    public RenderStage Stage => RenderStage.BehindText;
    public bool DependsOnText => true;
    public double Strength { get; } = Math.Clamp(strength, 0, 1);

    public TimeSpan FrameInterval => flicker ? TimeSpan.FromMilliseconds(40) : Timeout.InfiniteTimeSpan;

    private readonly BlurLayer _wide = new(), _mid = new(), _tight = new();

    public void Draw(DrawingContext ctx, RenderFrame frame)
    {
        if (Strength <= 0 || frame.Runs.Count == 0) return;
        var on = Brightness(frame.Time);
        Color? Vivid(StyledRun run) => GlowEffect.Glows(run, frame) ? Saturate(run.Fg) : null;
        _wide.Draw(ctx, frame, Vivid, 8 + 10 * Strength, (0.22 + 0.30 * Strength) * on, additive: true);
        _mid.Draw(ctx, frame, Vivid, 3 + 3 * Strength, (0.30 + 0.30 * Strength) * on, additive: true);
        _tight.Draw(ctx, frame, Vivid, 1 + 1 * Strength, (0.35 + 0.30 * Strength) * on, additive: true);
    }

    /// <summary>
    /// 1 when steady. When flickering: a faint shimmer, plus now and then a short dip to a dim tube, decided by
    /// hashing the time slot so it is irregular but identical on every call within a frame.
    /// </summary>
    internal double Brightness(double time)
    {
        if (!flicker) return 1;
        var slot = (long)(time * 12);
        var h = (uint)(slot * 2654435761L >> 7) % 29;
        var dip = h == 0 ? 0.30 : h == 1 ? 0.60 : 1;
        return dip * (0.96 + 0.04 * Math.Sin(time * 40));
    }

    /// <summary>The glyphs themselves: the tube's hot center is nearly white, tinted by its color.</summary>
    public Color Recolor(StyledRun run, RenderFrame frame)
    {
        if (!GlowEffect.Glows(run, frame)) return run.Fg;
        var mix = 0.25 + 0.35 * Strength;     // steady on purpose: the text layer must not repaint on every flicker frame
        return Color.FromRgb(Lerp(run.Fg.R, 255, mix), Lerp(run.Fg.G, 255, mix), Lerp(run.Fg.B, 255, mix));
    }

    /// <summary>Scales the color up to full brightness so dim colors still light the air around them.</summary>
    internal static Color Saturate(Color c)
    {
        var max = Math.Max(c.R, Math.Max(c.G, c.B));
        if (max == 0) return c;
        var k = 255.0 / max;
        return Color.FromRgb((byte)Math.Min(255, c.R * k), (byte)Math.Min(255, c.G * k), (byte)Math.Min(255, c.B * k));
    }

    private static byte Lerp(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);
}
