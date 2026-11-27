using System.Text;

namespace MyConsole.Terminal;

public enum TermKey
{
    Up, Down, Left, Right, Home, End, PageUp, PageDown, Insert, Delete,
    Enter, Tab, Backspace, Escape,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
}

[Flags]
public enum KeyMods { None = 0, Shift = 1, Alt = 2, Ctrl = 4 }

/// <summary>Translates key presses into the byte sequences a terminal sends to the application.</summary>
public static class KeyEncoder
{
    /// <summary>Kitty keyboard protocol flag 1: keys that are ambiguous in the legacy encoding use CSI-u sequences.</summary>
    public const int KittyDisambiguate = 1;

    public static byte[] Encode(TermKey key, KeyMods mods, bool appCursor, int kittyFlags = 0)
    {
        if ((kittyFlags & KittyDisambiguate) != 0 && KittySequence(key, mods) is { } kitty)
            return Encoding.UTF8.GetBytes(kitty);

        // xterm modifier parameter: 1 + shift(1) + alt(2) + ctrl(4)
        var m = 1 + (int)mods;
        var modified = mods != KeyMods.None;

        string s = key switch
        {
            TermKey.Up => Cursor('A'),
            TermKey.Down => Cursor('B'),
            TermKey.Right => Cursor('C'),
            TermKey.Left => Cursor('D'),
            TermKey.Home => Cursor('H'),
            TermKey.End => Cursor('F'),
            TermKey.PageUp => Tilde(5),
            TermKey.PageDown => Tilde(6),
            TermKey.Insert => Tilde(2),
            TermKey.Delete => Tilde(3),
            TermKey.Enter => Alt("\r"),
            TermKey.Tab => mods.HasFlag(KeyMods.Shift) ? "\e[Z" : Alt("\t"),
            TermKey.Backspace => mods.HasFlag(KeyMods.Ctrl) ? "\x08" : Alt("\x7f"),
            TermKey.Escape => "\e",
            TermKey.F1 => Ss3('P'),
            TermKey.F2 => Ss3('Q'),
            TermKey.F3 => Ss3('R'),
            TermKey.F4 => Ss3('S'),
            TermKey.F5 => Tilde(15),
            TermKey.F6 => Tilde(17),
            TermKey.F7 => Tilde(18),
            TermKey.F8 => Tilde(19),
            TermKey.F9 => Tilde(20),
            TermKey.F10 => Tilde(21),
            TermKey.F11 => Tilde(23),
            TermKey.F12 => Tilde(24),
            _ => "",
        };
        return Encoding.UTF8.GetBytes(s);

        string Cursor(char c) => modified ? $"\e[1;{m}{c}" : appCursor ? $"\eO{c}" : $"\e[{c}";
        string Tilde(int n) => modified ? $"\e[{n};{m}~" : $"\e[{n}~";
        string Ss3(char c) => modified ? $"\e[1;{m}{c}" : $"\eO{c}";
        string Alt(string text) => mods.HasFlag(KeyMods.Alt) ? "\e" + text : text;
    }

    private static string? KittySequence(TermKey key, KeyMods mods)
    {
        var code = key switch { TermKey.Enter => 13, TermKey.Tab => 9, TermKey.Backspace => 127, TermKey.Escape => 27, _ => 0 };
        if (code == 0) return null;
        if (mods == KeyMods.None && key != TermKey.Escape) return null;      // plain Enter/Tab/Backspace stay legacy
        return mods == KeyMods.None ? $"\e[{code}u" : $"\e[{code};{1 + (int)mods}u";
    }

    /// <summary>Encodes typed text (already layout/shift-resolved by the UI toolkit).</summary>
    public static byte[] EncodeText(string text, KeyMods mods, int kittyFlags = 0)
    {
        // With the kitty protocol, Ctrl/Alt combinations are reported as "CSI codepoint ; modifiers u" so that
        // e.g. Ctrl+I and Tab can be told apart.
        if ((kittyFlags & KittyDisambiguate) != 0 && (mods.HasFlag(KeyMods.Ctrl) || mods.HasFlag(KeyMods.Alt)) && text.Length == 1)
            return Encoding.UTF8.GetBytes($"\e[{(int)char.ToLowerInvariant(text[0])};{1 + (int)mods}u");

        if (mods.HasFlag(KeyMods.Ctrl) && text.Length == 1 && ControlCode(text[0]) is { } code)
            text = ((char)code).ToString();
        if (mods.HasFlag(KeyMods.Alt)) text = "\e" + text;
        return Encoding.UTF8.GetBytes(text);
    }

    private static int? ControlCode(char c) => c switch
    {
        >= 'a' and <= 'z' => c & 0x1F,
        >= 'A' and <= 'Z' => c & 0x1F,
        ' ' or '@' => 0,
        '[' => 0x1B,
        '\\' => 0x1C,
        ']' => 0x1D,
        '^' => 0x1E,
        '_' => 0x1F,
        '?' => 0x7F,
        _ => null,
    };
}
