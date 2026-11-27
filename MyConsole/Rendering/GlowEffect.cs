using System;
using Avalonia.Media;

namespace MyConsole.Rendering;

/// <summary>Soft glow: a blurred copy of the text in its own colors behind the crisp glyphs. <c>Strength</c> is 0..1.</summary>
public sealed class GlowEffect(double strength) : IRenderEffect
{
    public RenderStage Stage => RenderStage.BehindText;
    public bool DependsOnText => true;
    public double Strength { get; } = Math.Clamp(strength, 0, 1);

    private readonly BlurLayer _halo = new();
    private readonly BlurLayer _haze = new();

    public void Draw(DrawingContext ctx, RenderFrame frame)
    {
        if (Strength <= 0 || frame.Runs.Count == 0) return;
        Color? Own(StyledRun run) => Glows(run, frame) ? run.Fg : null;
        _haze.Draw(ctx, frame, Own, 5 + 7 * Strength, 0.40 + 0.45 * Strength);
        _halo.Draw(ctx, frame, Own, 1.2 + 1.8 * Strength, 0.65 + 0.35 * Strength);
    }

    /// <summary>Only text that stands out from the background glows; near-background text would just smudge.</summary>
    internal static bool Glows(StyledRun run, RenderFrame frame) =>
        !string.IsNullOrWhiteSpace(run.Text) && Math.Abs(Luma(run.Fg) - Luma(frame.Background)) > 40;

    internal static double Luma(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
}
