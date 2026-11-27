using Avalonia.Media;

namespace MyConsole.Rendering;

public static class GlowMask
{
    /// <summary>Only text that stands out from the background glows; near-background text would just smudge.</summary>
    public static bool Includes(StyledRun run, RenderFrame frame) =>
        !string.IsNullOrWhiteSpace(run.Text) && Math.Abs(Luma(run.Fg) - Luma(frame.Background)) > 40;

    private static double Luma(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
}
