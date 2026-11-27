using System;
using Avalonia.Media;

namespace MyConsole.Rendering;

/// <summary>
/// Neon tube look. Three things a plain blur lacks: the glyph itself becomes a white-hot core, the light around it
/// is the fully saturated version of the color, and the glow layers are additive so they add up like real light
/// (overlapping letters and tight spots burn brighter). <c>Strength</c> is 0..1.
/// </summary>
public class NeonTubeEffect(double strength, double core, double spread) : IRenderEffect, ITextRecolor
{
    public RenderStage Stage => RenderStage.BehindText;
    public bool DependsOnText => true;
    public double Strength { get; } = Math.Clamp(strength, 0, 1);

    private readonly BlurLayer _wide = new(), _mid = new(), _tight = new();

    public void Draw(DrawingContext ctx, RenderFrame frame)
    {
        if (Strength <= 0 || frame.Runs.Count == 0) return;
        var on = Brightness(frame.Time);
        Color? Vivid(StyledRun run) => GlowMask.Includes(run, frame) ? Saturate(run.Fg) : null;
        _wide.Draw(ctx, frame, Vivid, (8 + 10 * Strength) * spread, (0.22 + 0.30 * Strength) * on, additive: true);
        _mid.Draw(ctx, frame, Vivid, (3 + 3 * Strength) * spread, (0.30 + 0.30 * Strength) * on, additive: true);
        _tight.Draw(ctx, frame, Vivid, (1 + Strength) * spread, (0.35 + 0.30 * Strength) * on, additive: true);
    }

    protected virtual double Brightness(double time) => 1;

    /// <summary>The glyphs themselves: the tube's hot center is nearly white, tinted by its color.</summary>
    public Color Recolor(StyledRun run, RenderFrame frame)
    {
        if (!GlowMask.Includes(run, frame)) return run.Fg;
        var mix = Math.Clamp((0.25 + 0.35 * Strength) * core, 0, 1);     // steady on purpose: the text layer must not repaint on every flicker frame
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
