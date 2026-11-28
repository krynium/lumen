using System.Text;

namespace MyConsole.Terminal;

/// <summary>
/// Glue between the byte stream and the screen: feeds bytes to a <see cref="VtParser"/> and turns the
/// recognised sequences into <see cref="ScreenBuffer"/> operations and mode changes.
/// </summary>
/// <summary>How the text cursor is drawn.</summary>
public enum CursorShape { Block, Underline, Bar }

public sealed partial class TerminalEmulator : ITerminalHandler
{
    private const string DecGraphics = "◆▒␉␌␍␊°±␤␋┘┐┌└┼⎺⎻─⎼⎽├┤┴┬│≤≥π≠£·"; // maps 0x60..0x7E

    private readonly VtParser _parser;
    private readonly List<byte[]> _pendingResponses = [];
    private bool _g0Graphics, _g1Graphics, _shiftOut;

    public TerminalEmulator(int cols, int rows)
    {
        Buffer = new ScreenBuffer(cols, rows);
        _parser = new VtParser(this);
    }

    public ScreenBuffer Buffer { get; }

    /// <summary>Guards <see cref="Buffer"/>: hold it while reading cells from another thread.</summary>
    public object SyncRoot { get; } = new();

    public string Title { get; private set; } = "";
    public bool CursorVisible { get; private set; } = true;
    public bool AppCursorKeys { get; private set; }
    public bool BracketedPaste { get; private set; }

    /// <summary>Mouse reporting requested by the program: 0 off, 1000 clicks, 1002 drags, 1003 all motion.</summary>
    public int MouseMode { get; private set; }

    /// <summary>True when the program asked for SGR (1006) mouse encoding, which has no coordinate limit.</summary>
    public bool MouseSgr { get; private set; }

    /// <summary>Bytes the terminal wants to send back to the application (cursor position reports etc.).</summary>
    public event Action<byte[]>? Response;
    public event Action? TitleChanged;

    /// <summary>The program rang the bell (BEL). Raised on the thread that feeds the emulator.</summary>
    public event Action? Bell;

    /// <summary>Working directory the shell reported through OSC 7, or null if it never did.</summary>
    public string? Cwd { get; private set; }

    // ---- modern-terminal features that AI command-line tools rely on ----

    private readonly List<int> _kittyStack = [];
    private int _kittyFlags;
    private readonly List<string> _links = [];
    private readonly Dictionary<string, int> _linkIds = new();
    private readonly List<PromptMark> _marks = [];
    private DateTime _syncStart;

    /// <summary>Kitty keyboard protocol flags currently requested by the program (0 = legacy keys).</summary>
    public int KittyFlags => _kittyFlags;

    /// <summary>The program wants focus-in/out reports (mode 1004).</summary>
    public bool FocusReporting { get; private set; }

    /// <summary>
    /// The program is drawing a frame in one go (mode 2026): the screen should not be repainted until it ends.
    /// Ends by itself after a short time so a program that forgets cannot freeze the display.
    /// </summary>
    public bool SynchronizedOutput => _syncStart != default && DateTime.UtcNow - _syncStart < TimeSpan.FromMilliseconds(200);

    /// <summary>Shell-integration marks (OSC 133), oldest first. Read under <see cref="SyncRoot"/>.</summary>
    public IReadOnlyList<PromptMark> Marks => _marks;

    /// <summary>Whether the shell has ever reported a prompt, i.e. shell integration is working.</summary>
    public bool HasShellIntegration => _marks.Count > 0;

    /// <summary>The URL behind an OSC 8 hyperlink id, or null.</summary>
    public string? LinkUrl(int id) => id > 0 && id <= _links.Count ? _links[id - 1] : null;

    /// <summary>A program asked to put text on the clipboard (OSC 52). Raised on the feeding thread.</summary>
    public event Action<string>? ClipboardWrite;

    /// <summary>A program asked for a desktop notification (OSC 9 / OSC 777). Raised on the feeding thread.</summary>
    public event Action<string, string>? Notification;

    /// <summary>A command finished (OSC 133;D). Raised on the feeding thread.</summary>
    public event Action<PromptMark>? CommandFinished;

    // Keep only the latest export. A new prompt or a full-screen program can overwrite the grid.
    public (string? Command, string Output, int? Exit)? LastCompletedCommand { get; private set; }

    public CursorShape CursorShape { get; private set; } = CursorShape.Block;
    public bool CursorBlink { get; private set; } = true;

    public void Feed(ReadOnlySpan<byte> data)
    {
        lock (SyncRoot) _parser.Feed(data);
        FlushResponses();
    }

    public void Resize(int cols, int rows, (int Line, int Col)[]? anchors = null)
    {
        lock (SyncRoot) Buffer.Resize(cols, rows, (first, last) =>
        {
            foreach (var mark in _marks)
            {
                mark.PromptLine = first(mark.PromptLine);
                if (mark.EndLine is { } end)
                    mark.EndLine = end == mark.OutputStartLine ? first(end) : last(end - 1) + 1;
                if (mark.OutputStartLine is { } start) mark.OutputStartLine = first(start);
            }
            for (var i = 0; i < _images.Count; i++) _images[i] = _images[i] with { Line = first(_images[i].Line) };
        }, anchors);
    }

    private void FlushResponses()
    {
        byte[][] toSend;
        lock (SyncRoot)
        {
            if (_pendingResponses.Count == 0) return;
            toSend = [.. _pendingResponses];
            _pendingResponses.Clear();
        }
        foreach (var r in toSend) Response?.Invoke(r);
    }

    private void Reply(string s) => _pendingResponses.Add(Encoding.ASCII.GetBytes(s));

    // ---- ITerminalHandler ----

    public void Print(Rune rune)
    {
        var graphics = _shiftOut ? _g1Graphics : _g0Graphics;
        if (graphics && rune.Value is >= 0x60 and <= 0x7E)
            rune = new Rune(DecGraphics[rune.Value - 0x60]);
        Buffer.Print(rune);
    }

    public void Execute(byte c)
    {
        switch (c)
        {
            case 0x07: Bell?.Invoke(); break;
            case 0x08: Buffer.Backspace(); break;
            case 0x09: Buffer.Tab(); break;
            case 0x0A or 0x0B or 0x0C: Buffer.LineFeed(); break;
            case 0x0D: Buffer.CarriageReturn(); break;
            case 0x0E: _shiftOut = true; break;
            case 0x0F: _shiftOut = false; break;
        }
    }

    public void Esc(string intermediates, char final)
    {
        switch (intermediates)
        {
            case "":
                switch (final)
                {
                    case '7': Buffer.SaveCursor(); break;
                    case '8': Buffer.RestoreCursor(); break;
                    case 'D': Buffer.LineFeed(); break;
                    case 'E': Buffer.CarriageReturn(); Buffer.LineFeed(); break;
                    case 'M': Buffer.ReverseIndex(); break;
                    case 'c': FullReset(); break;
                }
                break;
            case "(": _g0Graphics = final == '0'; break;
            case ")": _g1Graphics = final == '0'; break;
        }
    }

    public void Osc(string data)
    {
        var sep = data.IndexOf(';');
        if (sep < 0) return;
        var kind = data[..sep];
        var rest = data[(sep + 1)..];
        if (OscExtended(kind, rest)) return;
        if (kind is "0" or "2")
        {
            Title = data[(sep + 1)..];
            TitleChanged?.Invoke();
        }
        else if (kind == "7" && Uri.TryCreate(data[(sep + 1)..], UriKind.Absolute, out var uri) && uri.IsFile)
        {
            var path = Uri.UnescapeDataString(uri.AbsolutePath);       // file://host/path, percent-decoded
            Cwd = path.Length > 2 && path[0] == '/' && path[2] == ':' ? path[1..] : path;   // "/C:/x" -> "C:/x" on Windows
        }
    }

    /// <summary>OSC 8 hyperlinks, 52 clipboard, 9/777 notifications and 133 shell integration.</summary>
    private bool OscExtended(string kind, string rest)
    {
        switch (kind)
        {
            case "8":
            {
                var uriStart = rest.IndexOf(';');
                var uri = uriStart < 0 ? "" : rest[(uriStart + 1)..];
                if (uri.Length == 0 || uri.Length > 2048) { Buffer.PenLink = 0; return true; }
                if (!_linkIds.TryGetValue(uri, out var id))
                {
                    if (_links.Count >= 20000) { Buffer.PenLink = 0; return true; }
                    _links.Add(uri);
                    _linkIds[uri] = id = _links.Count;
                }
                Buffer.PenLink = id;
                return true;
            }
            case "52":
            {
                // "c;BASE64" sets the clipboard. Reading it back ("?") is refused: a program must not be able to spy on it.
                var payloadStart = rest.IndexOf(';');
                var payload = payloadStart < 0 ? rest : rest[(payloadStart + 1)..];
                if (payload == "?" || payload.Length == 0 || payload.Length > 1_400_000) return true;
                try { ClipboardWrite?.Invoke(Encoding.UTF8.GetString(Convert.FromBase64String(payload))); }
                catch (FormatException) { }
                return true;
            }
            case "9":
                if (!rest.StartsWith("4;")) Notification?.Invoke("", rest);     // "9;4;..." is a progress report, not a message
                return true;
            case "777":
            {
                var parts = rest.Split(';', 3);
                if (parts.Length >= 2 && parts[0] == "notify") Notification?.Invoke(parts[1], parts.Length > 2 ? parts[2] : "");
                return true;
            }
            case "133":
                ShellMark(rest);
                return true;
            case "1337":
                if (rest.StartsWith("File=", StringComparison.Ordinal)) InlineImageSequence(rest[5..]);
                return true;
        }
        return false;
    }

    // ---- inline images (iTerm2 protocol: OSC 1337 ; File=key=value;...:BASE64) ----

    private readonly List<InlineImage> _images = [];
    public IReadOnlyList<InlineImage> Images => _images;

    /// <summary>Pixel size of one cell; the window sets it so an image gets the right number of rows.</summary>
    public (int Width, int Height) CellPixels { get; set; } = (8, 16);

    public void ClearImages() => _images.Clear();

    /// <summary>ED: erases, and forgets the command marks and images that sat on what was erased.</summary>
    public void EraseDisplay(int mode)
    {
        Buffer.EraseInDisplay(mode);
        if (Buffer.IsAlternate) return;
        if (mode == 3) { _marks.Clear(); _images.Clear(); LastCompletedCommand = null; }
        else if (mode == 2)
        {
            var firstVisible = Buffer.PushedTotal;
            _marks.RemoveAll(m => m.PromptLine >= firstVisible);
            _images.RemoveAll(i => i.Line >= firstVisible);
        }
    }

    private void InlineImageSequence(string body)
    {
        var colon = body.IndexOf(':');
        if (colon < 0 || Buffer.IsAlternate) return;
        string? widthArg = null, heightArg = null;
        var inline = false;
        foreach (var pair in body[..colon].Split(';'))
        {
            var eq = pair.IndexOf('=');
            if (eq < 0) continue;
            var key = pair[..eq];
            var value = pair[(eq + 1)..];
            if (key == "inline") inline = value == "1";
            else if (key == "width") widthArg = value;
            else if (key == "height") heightArg = value;
        }
        if (!inline) return;

        byte[] data;
        try { data = Convert.FromBase64String(body[(colon + 1)..]); }
        catch (FormatException) { return; }
        if (!ImageInfo.TryGetSize(data, out var pxW, out var pxH)) return;

        var (cellW, cellH) = CellPixels;
        var cols = Math.Clamp(CellCount(widthArg, cellW, Buffer.Cols) ?? (int)Math.Ceiling(pxW / (double)cellW), 1, Buffer.Cols);
        var rows = CellCount(heightArg, cellH, 200);
        rows = rows ?? Math.Max(1, (int)Math.Ceiling(pxH * (cols * cellW / (double)pxW) / cellH));   // keep the aspect ratio
        rows = Math.Clamp(rows.Value, 1, Math.Max(1, Buffer.Rows - 1));

        _images.Add(new InlineImage(Buffer.AbsoluteLine(Buffer.CursorRow), data, cols, rows.Value));
        if (_images.Count > 40) _images.RemoveAt(0);
        for (var i = 0; i < rows; i++) { Buffer.CarriageReturn(); Buffer.LineFeed(); }
    }

    /// <summary>"12" is cells, "200px" pixels, "50%" of the terminal; "auto" or empty is null.</summary>
    private static int? CellCount(string? arg, int cellPixels, int total)
    {
        if (string.IsNullOrEmpty(arg) || arg == "auto") return null;
        if (arg.EndsWith("px", StringComparison.Ordinal) && int.TryParse(arg[..^2], out var px)) return (int)Math.Ceiling(px / (double)cellPixels);
        if (arg.EndsWith('%') && int.TryParse(arg[..^1], out var pct)) return Math.Max(1, total * pct / 100);
        return int.TryParse(arg, out var cells) ? cells : null;
    }

    private void ShellMark(string rest)
    {
        if (Buffer.IsAlternate || rest.Length == 0) return;
        var line = Buffer.AbsoluteLine(Buffer.CursorRow);
        switch (rest[0])
        {
            case 'A':
                _marks.Add(new PromptMark { PromptLine = line, StartedAt = DateTime.UtcNow });
                if (_marks.Count > 2000) _marks.RemoveRange(0, _marks.Count - 2000);
                break;
            case 'C' when _marks.Count > 0:
                _marks[^1].Command = null;
                const string prefix = "C;cmd64=";
                if (rest.StartsWith(prefix, StringComparison.Ordinal) && rest.EndsWith(';'))
                {
                    try { _marks[^1].Command = Encoding.UTF8.GetString(Convert.FromBase64String(rest[prefix.Length..^1])); }
                    catch (FormatException) { }
                }
                _marks[^1].WorkingDirectory = Cwd;
                _marks[^1].OutputStartLine = line;
                _marks[^1].StartedAt = DateTime.UtcNow;
                break;
            case 'D' when _marks.Count > 0 && _marks[^1].OutputStartLine is not null && !_marks[^1].IsFinished:
            {
                var mark = _marks[^1];
                // Output ends where the next prompt starts; a line left unfinished (no trailing newline) still counts.
                mark.EndLine = Buffer.CursorCol == 0 ? line : line + 1;
                mark.FinishedAt = DateTime.UtcNow;
                var codeText = rest.Length > 2 ? rest[2..] : "";
                mark.ExitCode = int.TryParse(codeText.Split(';')[0], out var code) ? code : null;
                var start = Buffer.HistoryLine(mark.OutputStartLine!.Value);
                var last = Buffer.HistoryLine(mark.EndLine.Value - 1);
                LastCompletedCommand = mark.OutputStartLine == mark.EndLine
                    ? (mark.Command, "", mark.ExitCode)
                    : start >= 0 && last >= start
                        ? (mark.Command, Buffer.ReadText(start, last), mark.ExitCode)
                        : null;
                CommandFinished?.Invoke(mark);
                break;
            }
        }
    }

    public void Csi(char final, string prefix, string intermediates, IReadOnlyList<int> args)
    {
        if (final == 'u' && prefix is "?" or ">" or "<" or "=" && intermediates.Length == 0) { KittyKeyboard(prefix, args); return; }
        if (final == 'p' && prefix == "?" && intermediates == "$")      // DECRQM: is this mode on?
        {
            var mode = args.Count > 0 ? args[0] : 0;
            Reply($"\e[?{mode};{ModeState(mode)}$y");
            return;
        }
        if (final == 'q' && prefix == ">" && intermediates.Length == 0) { Reply("\eP>|MyConsole 1.0\e\\"); return; }       // XTVERSION
        if (final == 'c' && prefix == ">" && intermediates.Length == 0) { Reply("\e[>1;10;0c"); return; }                 // secondary DA
        if (intermediates == " " && final == 'q' && prefix == "")      // DECSCUSR: cursor shape and blink
        {
            var style = args.Count > 0 ? args[0] : 0;
            CursorShape = style switch { 3 or 4 => CursorShape.Underline, 5 or 6 => CursorShape.Bar, _ => CursorShape.Block };
            CursorBlink = style is 0 or 1 or 3 or 5;
            return;
        }
        if (intermediates.Length > 0) return;
        if (prefix == "?") { PrivateCsi(final, args); return; }
        if (prefix != "") return;                      // '>' '<' '=' sequences: ignored

        var b = Buffer;
        switch (final)
        {
            case 'A': b.MoveCursor(-Count(args, 0), 0); break;
            case 'B': b.MoveCursor(Count(args, 0), 0); break;
            case 'C': b.MoveCursor(0, Count(args, 0)); break;
            case 'D': b.MoveCursor(0, -Count(args, 0)); break;
            case 'E': b.SetCursor(b.CursorRow + Count(args, 0), 0); break;
            case 'F': b.SetCursor(b.CursorRow - Count(args, 0), 0); break;
            case 'G' or '`': b.SetCursor(b.CursorRow, Count(args, 0) - 1); break;
            case 'd': b.SetCursor(Count(args, 0) - 1, b.CursorCol); break;
            case 'H' or 'f': b.SetCursor(Count(args, 0) - 1, Count(args, 1) - 1); break;
            case 'J': EraseDisplay(Get(args, 0, 0)); break;
            case 'K': b.EraseInLine(Get(args, 0, 0)); break;
            case 'L': b.InsertLines(Count(args, 0)); break;
            case 'M': b.DeleteLines(Count(args, 0)); break;
            case '@': b.InsertChars(Count(args, 0)); break;
            case 'P': b.DeleteChars(Count(args, 0)); break;
            case 'X': b.EraseChars(Count(args, 0)); break;
            case 'S': b.ScrollUp(Count(args, 0)); break;
            case 'T': b.ScrollDown(Count(args, 0)); break;
            case 'm': Sgr(args); break;
            case 'r': b.SetScrollRegion(Count(args, 0) - 1, Get(args, 1, b.Rows) - 1); break;
            case 's': b.SaveCursor(); break;
            case 'u': b.RestoreCursor(); break;
            case 'n': DeviceStatus(Get(args, 0, 0)); break;
            case 'c' when Get(args, 0, 0) == 0: Reply("\e[?1;2c"); break;
        }
    }

    private void KittyKeyboard(string prefix, IReadOnlyList<int> args)
    {
        var n = args.Count > 0 && args[0] >= 0 ? args[0] : 0;
        switch (prefix)
        {
            case "?": Reply($"\e[?{_kittyFlags}u"); break;
            case ">":
                if (_kittyStack.Count >= 32) _kittyStack.RemoveAt(0);
                _kittyStack.Add(_kittyFlags);
                _kittyFlags = n;
                break;
            case "<":
                var pops = Math.Max(1, args.Count > 0 ? args[0] : 1);
                for (; pops > 0 && _kittyStack.Count > 0; pops--)
                {
                    _kittyFlags = _kittyStack[^1];
                    _kittyStack.RemoveAt(_kittyStack.Count - 1);
                }
                if (pops > 0) _kittyFlags = 0;          // popped more than was pushed: back to legacy keys
                break;
            case "=":
                var mode = args.Count > 1 ? args[1] : 1;
                _kittyFlags = mode switch { 2 => _kittyFlags | n, 3 => _kittyFlags & ~n, _ => n };
                break;
        }
    }

    /// <summary>DECRQM answer: 0 unknown, 1 set, 2 reset.</summary>
    private int ModeState(int mode) => mode switch
    {
        1 => AppCursorKeys ? 1 : 2,
        7 => Buffer.AutoWrap ? 1 : 2,
        25 => CursorVisible ? 1 : 2,
        1004 => FocusReporting ? 1 : 2,
        1000 or 1002 or 1003 => MouseMode == mode ? 1 : 2,
        1006 => MouseSgr ? 1 : 2,
        1049 or 47 or 1047 => Buffer.IsAlternate ? 1 : 2,
        2004 => BracketedPaste ? 1 : 2,
        2026 => SynchronizedOutput ? 1 : 2,
        _ => 0,
    };

    private void PrivateCsi(char final, IReadOnlyList<int> args)
    {
        if (final is not ('h' or 'l')) return;
        var on = final == 'h';
        foreach (var mode in args)
        {
            switch (mode)
            {
                case 1: AppCursorKeys = on; break;
                case 7: Buffer.AutoWrap = on; break;
                case 25: CursorVisible = on; break;
                case 47 or 1047:
                    if (on) Buffer.EnterAlternate(saveCursor: false); else Buffer.ExitAlternate(restoreCursor: false);
                    break;
                case 1048:
                    if (on) Buffer.SaveCursor(); else Buffer.RestoreCursor();
                    break;
                case 1049:
                    if (on) Buffer.EnterAlternate(saveCursor: true); else Buffer.ExitAlternate(restoreCursor: true);
                    break;
                case 1000 or 1002 or 1003:
                    if (on) MouseMode = mode; else if (MouseMode == mode) MouseMode = 0;
                    break;
                case 1006: MouseSgr = on; break;
                case 1004: FocusReporting = on; break;
                case 2026: _syncStart = on ? DateTime.UtcNow : default; break;
                case 2004: BracketedPaste = on; break;
            }
        }
    }

    private void DeviceStatus(int kind)
    {
        if (kind == 5) Reply("\e[0n");
        else if (kind == 6) Reply($"\e[{Buffer.CursorRow + 1};{Buffer.CursorCol + 1}R");
    }

    private void Sgr(IReadOnlyList<int> args)
    {
        var b = Buffer;
        if (args.Count == 0) { ResetPen(); return; }
        for (var i = 0; i < args.Count; i++)
        {
            var p = Math.Max(args[i], 0);
            switch (p)
            {
                case 0: ResetPen(); break;
                case 1: b.PenAttrs |= CellAttrs.Bold; break;
                case 2: b.PenAttrs |= CellAttrs.Dim; break;
                case 3: b.PenAttrs |= CellAttrs.Italic; break;
                case 4: b.PenAttrs |= CellAttrs.Underline; break;
                case 7: b.PenAttrs |= CellAttrs.Inverse; break;
                case 9: b.PenAttrs |= CellAttrs.Strikethrough; break;
                case 22: b.PenAttrs &= ~(CellAttrs.Bold | CellAttrs.Dim); break;
                case 23: b.PenAttrs &= ~CellAttrs.Italic; break;
                case 24: b.PenAttrs &= ~CellAttrs.Underline; break;
                case 27: b.PenAttrs &= ~CellAttrs.Inverse; break;
                case 29: b.PenAttrs &= ~CellAttrs.Strikethrough; break;
                case >= 30 and <= 37: b.PenFg = TermColor.Indexed(p - 30); break;
                case 39: b.PenFg = TermColor.Default; break;
                case >= 40 and <= 47: b.PenBg = TermColor.Indexed(p - 40); break;
                case 49: b.PenBg = TermColor.Default; break;
                case >= 90 and <= 97: b.PenFg = TermColor.Indexed(p - 90 + 8); break;
                case >= 100 and <= 107: b.PenBg = TermColor.Indexed(p - 100 + 8); break;
                case 38 or 48:
                    if (ExtendedColor(args, ref i) is { } color)
                    {
                        if (p == 38) b.PenFg = color; else b.PenBg = color;
                    }
                    break;
            }
        }
    }

    /// <summary>Parses "5;n" or "2;r;g;b" following a 38/48; advances <paramref name="i"/> past what it used.</summary>
    private static TermColor? ExtendedColor(IReadOnlyList<int> args, ref int i)
    {
        var mode = i + 1 < args.Count ? args[i + 1] : -1;
        if (mode == 5 && i + 2 < args.Count)
        {
            var idx = Math.Max(args[i + 2], 0);
            i += 2;
            return TermColor.Indexed(idx);
        }
        if (mode == 2 && i + 4 < args.Count)
        {
            var color = TermColor.Rgb(Math.Max(args[i + 2], 0), Math.Max(args[i + 3], 0), Math.Max(args[i + 4], 0));
            i += 4;
            return color;
        }
        i = args.Count;                                // malformed: consume the rest
        return null;
    }

    private void ResetPen()
    {
        Buffer.PenFg = Buffer.PenBg = TermColor.Default;
        Buffer.PenAttrs = CellAttrs.None;
    }

    private void FullReset()
    {
        _images.Clear();
        LastCompletedCommand = null;
        Buffer.Reset();
        CursorVisible = true;
        AppCursorKeys = BracketedPaste = MouseSgr = false;
        CursorShape = CursorShape.Block;
        CursorBlink = true;
        MouseMode = 0;
        FocusReporting = false;
        _kittyFlags = 0;
        _kittyStack.Clear();
        _syncStart = default;
        _g0Graphics = _g1Graphics = _shiftOut = false;
    }

    /// <summary>Parameter value, or <paramref name="def"/> when omitted.</summary>
    private static int Get(IReadOnlyList<int> args, int i, int def) =>
        i < args.Count && args[i] >= 0 ? args[i] : def;

    /// <summary>A repeat/position count: omitted or 0 both mean 1.</summary>
    private static int Count(IReadOnlyList<int> args, int i) => Math.Max(1, Get(args, i, 1));
}
