using Avalonia.Media;
using MyConsole.Terminal;

namespace MyConsole;

/// <summary>Maps terminal colors (default / palette index / RGB) to Avalonia colors.</summary>
public static class TerminalPalette
{
    public static readonly Color DefaultForeground = Color.FromRgb(0xD4, 0xD4, 0xD4);
    public static readonly Color DefaultBackground = Color.FromRgb(0x1E, 0x1E, 0x1E);

    private static readonly Color[] Ansi =
    [
        Color.FromRgb(0x00, 0x00, 0x00), Color.FromRgb(0xCD, 0x31, 0x31), Color.FromRgb(0x0D, 0xBC, 0x79), Color.FromRgb(0xE5, 0xE5, 0x10),
        Color.FromRgb(0x24, 0x72, 0xC8), Color.FromRgb(0xBC, 0x3F, 0xBC), Color.FromRgb(0x11, 0xA8, 0xCD), Color.FromRgb(0xE5, 0xE5, 0xE5),
        Color.FromRgb(0x66, 0x66, 0x66), Color.FromRgb(0xF1, 0x4C, 0x4C), Color.FromRgb(0x23, 0xD1, 0x8B), Color.FromRgb(0xF5, 0xF5, 0x43),
        Color.FromRgb(0x3B, 0x8E, 0xEA), Color.FromRgb(0xD6, 0x70, 0xD6), Color.FromRgb(0x29, 0xB8, 0xDB), Color.FromRgb(0xFF, 0xFF, 0xFF),
    ];

    public static Color Resolve(TermColor c, Color fallback, Color[]? ansi = null) => c.Kind switch
    {
        ColorKind.Indexed => Indexed(c.Index, ansi ?? Ansi),
        ColorKind.Rgb => Color.FromRgb(c.RgbValue.R, c.RgbValue.G, c.RgbValue.B),
        _ => fallback,
    };

    private static Color Indexed(int i, Color[] ansi)
    {
        if (i < 16) return ansi[i];
        if (i < 232)
        {
            i -= 16;
            static byte Level(int v) => (byte)(v == 0 ? 0 : 55 + v * 40);
            return Color.FromRgb(Level(i / 36), Level(i / 6 % 6), Level(i % 6));
        }
        var gray = (byte)(8 + (i - 232) * 10);
        return Color.FromRgb(gray, gray, gray);
    }
}
