using System.Text;

namespace MyConsole.Terminal;

[Flags]
public enum CellAttrs : byte
{
    None = 0,
    Bold = 1,
    Dim = 2,
    Italic = 4,
    Underline = 8,
    Inverse = 16,
    Strikethrough = 32,
    /// <summary>First column of a double-width character.</summary>
    Wide = 64,
    /// <summary>Second column of a double-width character; the glyph is drawn from the first.</summary>
    Continuation = 128,
}

public enum ColorKind : byte { Default = 0, Indexed = 1, Rgb = 2 }

/// <summary>A terminal color: the default, a palette index (0-255), or a 24-bit RGB value. Packed in one uint.</summary>
public readonly record struct TermColor(uint Packed)
{
    public static readonly TermColor Default = new(0);
    public static TermColor Indexed(int index) => new(((uint)ColorKind.Indexed << 24) | (uint)(index & 0xFF));
    public static TermColor Rgb(int r, int g, int b) =>
        new(((uint)ColorKind.Rgb << 24) | (uint)((r & 0xFF) << 16 | (g & 0xFF) << 8 | (b & 0xFF)));

    public ColorKind Kind => (ColorKind)(Packed >> 24);
    public int Index => (int)(Packed & 0xFF);
    public (byte R, byte G, byte B) RgbValue => ((byte)(Packed >> 16), (byte)(Packed >> 8), (byte)Packed);
}

public struct Cell
{
    public Rune Char;
    public string? Grapheme;
    public readonly string Text => Grapheme ?? Char.ToString();
    internal bool Written;  // includes explicitly printed spaces
    public TermColor Fg;
    public TermColor Bg;
    public CellAttrs Attrs;
    /// <summary>Hyperlink id from OSC 8 (index into the emulator's link table), or 0.</summary>
    public int Link;

    public static Cell Blank(TermColor bg = default) => new() { Char = new Rune(' '), Bg = bg };
}
