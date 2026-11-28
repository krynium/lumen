using System.Text;

namespace MyConsole.Terminal;

/// <summary>Receives the actions the parser recognises. Implemented by <see cref="TerminalEmulator"/>.</summary>
public interface ITerminalHandler
{
    void Print(Rune rune);
    void Execute(byte control);
    /// <param name="args">Numeric parameters; -1 marks an omitted parameter.</param>
    void Csi(char final, string prefix, string intermediates, IReadOnlyList<int> args);
    void Esc(string intermediates, char final);
    void Osc(string data);
}

/// <summary>
/// Byte-at-a-time VT escape sequence state machine, modelled on Paul Williams' DEC-compatible parser
/// (vt100.net/emu/dec_ansi_parser). State is kept between <see cref="Feed"/> calls, so sequences and UTF-8
/// characters may be split across reads.
/// </summary>
public sealed partial class VtParser(ITerminalHandler handler)
{
    private enum State { Ground, Escape, EscapeIntermediate, CsiEntry, CsiParam, CsiIntermediate, CsiIgnore, Osc, StringIgnore }

    private const int MaxParams = 32;
    private const int MaxParamValue = 65535;
    private const int MaxOscBytes = 4096;
    private const int MaxImageOscBytes = 14_000_000;               // inline images (OSC 1337;File=) carry their data in the string
    private static readonly byte[] ImagePrefix = "1337;File="u8.ToArray();
    private static readonly byte[] CommandPrefix = "133;C;cmd64="u8.ToArray();
    private int _oscLimit;

    private State _state = State.Ground;
    private readonly StringBuilder _intermediates = new();
    private readonly List<int> _args = [];
    private readonly List<byte> _osc = [];
    private int _current = -1;
    private char _prefix;

    private int _utf8Need;
    private int _utf8Code;

    public void Feed(ReadOnlySpan<byte> data)
    {
        foreach (var b in data) Step(b);
    }

    private void Step(byte b)
    {
        // Strings (OSC / DCS / APC ...) swallow everything until BEL, ST, or ESC.
        if (_state is State.Osc or State.StringIgnore)
        {
            switch (b)
            {
                case 0x18 or 0x1A: _state = State.Ground; return;
                case 0x1B: EndString(); _state = State.Escape; ClearSequence(); return;
                case 0x07 when _state == State.Osc: EndString(); _state = State.Ground; return;
                default:
                    if (_state == State.Osc && _osc.Count < _oscLimit)
                    {
                        _osc.Add(b);
                        if (_osc.Count == ImagePrefix.Length && _osc.SequenceEqual(ImagePrefix)) _oscLimit = MaxImageOscBytes;
                        if (_osc.Count == CommandPrefix.Length && _osc.SequenceEqual(CommandPrefix)) _oscLimit = 65536;
                    }
                    return;
            }
        }

        if (_utf8Need > 0)
        {
            if (b is >= 0x80 and <= 0xBF)
            {
                _utf8Code = (_utf8Code << 6) | (b & 0x3F);
                if (--_utf8Need == 0) EmitCodePoint(_utf8Code);
                return;
            }
            _utf8Need = 0;                 // truncated sequence
            EmitCodePoint(0xFFFD);
        }

        if (b is 0x18 or 0x1A) { _state = State.Ground; return; }
        if (b == 0x1B) { _state = State.Escape; ClearSequence(); return; }

        switch (_state)
        {
            case State.Ground: Ground(b); break;
            case State.Escape: EscapeState(b); break;
            case State.EscapeIntermediate: EscapeIntermediateState(b); break;
            case State.CsiEntry or State.CsiParam: CsiParamState(b); break;
            case State.CsiIntermediate: CsiIntermediateState(b); break;
            case State.CsiIgnore: CsiIgnoreState(b); break;
        }
    }

    private void Ground(byte b)
    {
        if (b < 0x20) handler.Execute(b);
        else if (b < 0x7F) handler.Print(new Rune(b));
        else if (b == 0x7F) { }
        else if (b is >= 0xC2 and <= 0xDF) { _utf8Need = 1; _utf8Code = b & 0x1F; }
        else if (b is >= 0xE0 and <= 0xEF) { _utf8Need = 2; _utf8Code = b & 0x0F; }
        else if (b is >= 0xF0 and <= 0xF4) { _utf8Need = 3; _utf8Code = b & 0x07; }
        else EmitCodePoint(0xFFFD);
    }

    private void EmitCodePoint(int cp) =>
        handler.Print(Rune.TryCreate(cp, out var r) ? r : Rune.ReplacementChar);

    private void EscapeState(byte b)
    {
        if (b < 0x20) handler.Execute(b);
        else if (b <= 0x2F) { _intermediates.Append((char)b); _state = State.EscapeIntermediate; }
        else if (b == '[') { _state = State.CsiEntry; }
        else if (b == ']') { _osc.Clear(); _oscLimit = MaxOscBytes; _state = State.Osc; }
        else if (b is (byte)'P' or (byte)'X' or (byte)'^' or (byte)'_') { _state = State.StringIgnore; }
        else if (b <= 0x7E) { handler.Esc("", (char)b); _state = State.Ground; }
    }

    private void EscapeIntermediateState(byte b)
    {
        if (b < 0x20) handler.Execute(b);
        else if (b <= 0x2F) _intermediates.Append((char)b);
        else if (b <= 0x7E) { handler.Esc(_intermediates.ToString(), (char)b); _state = State.Ground; }
    }

    private void CsiParamState(byte b)
    {
        if (b < 0x20) { handler.Execute(b); return; }
        if (b is >= (byte)'0' and <= (byte)'9')
        {
            _state = State.CsiParam;
            _current = Math.Min(MaxParamValue, (_current < 0 ? 0 : _current) * 10 + (b - '0'));
        }
        else if (b is (byte)';' or (byte)':')
        {
            _state = State.CsiParam;
            PushParam();
        }
        else if (b is >= 0x3C and <= 0x3F)
        {
            if (_state == State.CsiEntry) { _prefix = (char)b; _state = State.CsiParam; }
            else _state = State.CsiIgnore;
        }
        else if (b <= 0x2F) { _intermediates.Append((char)b); _state = State.CsiIntermediate; }
        else if (b <= 0x7E) DispatchCsi((char)b);
    }

    private void CsiIntermediateState(byte b)
    {
        if (b < 0x20) handler.Execute(b);
        else if (b <= 0x2F) _intermediates.Append((char)b);
        else if (b <= 0x3F) _state = State.CsiIgnore;
        else if (b <= 0x7E) DispatchCsi((char)b);
    }

    private void CsiIgnoreState(byte b)
    {
        if (b < 0x20) handler.Execute(b);
        else if (b is >= 0x40 and <= 0x7E) _state = State.Ground;
    }

    private void PushParam()
    {
        if (_args.Count < MaxParams) _args.Add(_current);
        _current = -1;
    }

    private void DispatchCsi(char final)
    {
        if (_current >= 0 || _args.Count > 0) PushParam();
        handler.Csi(final, _prefix == '\0' ? "" : _prefix.ToString(), _intermediates.ToString(), _args);
        _state = State.Ground;
    }

    private void EndString()
    {
        if (_state == State.Osc) handler.Osc(Encoding.UTF8.GetString(_osc.ToArray()));
        _osc.Clear();
    }

    private void ClearSequence()
    {
        _intermediates.Clear();
        _args.Clear();
        _current = -1;
        _prefix = '\0';
    }
}
