using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace MyConsole.Terminal;

/// <summary>A broker attachment starts with an exact checkpoint, then consumes ordered output and resize events.</summary>
public sealed partial class TerminalEmulator
{
    public byte[] Checkpoint()
    {
        lock (SyncRoot)
        {
            using var bytes = new MemoryStream();
            using (var zip = new DeflateStream(bytes, CompressionLevel.Fastest, true))
            using (var w = new BinaryWriter(zip))
            {
                w.Write(1); w.Write(Buffer.Cols); w.Write(Buffer.Rows);
                Buffer.Save(w); _parser.Save(w);
                w.Write(Title); w.Write(Cwd ?? ""); w.Write(CursorVisible); w.Write(AppCursorKeys);
                w.Write(BracketedPaste); w.Write(MouseMode); w.Write(MouseSgr); w.Write(FocusReporting);
                w.Write((int)CursorShape); w.Write(CursorBlink); w.Write(_kittyFlags);
                w.Write(_g0Graphics); w.Write(_g1Graphics); w.Write(_shiftOut); w.Write(_syncStart.ToBinary());
                w.Write(CellPixels.Width); w.Write(CellPixels.Height);
                w.Write(JsonSerializer.Serialize(_kittyStack)); w.Write(JsonSerializer.Serialize(_links));
                w.Write(JsonSerializer.Serialize(_marks));
                w.Write(_images.Count);
                foreach (var image in _images)
                {
                    w.Write(image.Line); w.Write(image.Cols); w.Write(image.Rows); w.Write(image.Data.Length); w.Write(image.Data);
                }
                w.Write(LastCompletedCommand.HasValue);
                if (LastCompletedCommand is { } command)
                {
                    w.Write(command.Command is not null);
                    if (command.Command is not null) w.Write(command.Command);
                    w.Write(command.Output); w.Write(command.Exit.HasValue);
                    if (command.Exit.HasValue) w.Write(command.Exit.Value);
                }
            }
            return bytes.ToArray();
        }
    }

    public static TerminalEmulator FromCheckpoint(byte[] bytes)
    {
        using var zip = new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var r = new BinaryReader(zip);
        if (r.ReadInt32() != 1) throw new InvalidDataException("Unknown terminal checkpoint.");
        var e = new TerminalEmulator(r.ReadInt32(), r.ReadInt32());
        e.Buffer.Load(r); e._parser.Load(r);
        e.Title = r.ReadString(); var cwd = r.ReadString(); e.Cwd = cwd.Length == 0 ? null : cwd;
        e.CursorVisible = r.ReadBoolean(); e.AppCursorKeys = r.ReadBoolean(); e.BracketedPaste = r.ReadBoolean();
        e.MouseMode = r.ReadInt32(); e.MouseSgr = r.ReadBoolean(); e.FocusReporting = r.ReadBoolean();
        e.CursorShape = (CursorShape)r.ReadInt32(); e.CursorBlink = r.ReadBoolean(); e._kittyFlags = r.ReadInt32();
        e._g0Graphics = r.ReadBoolean(); e._g1Graphics = r.ReadBoolean(); e._shiftOut = r.ReadBoolean();
        e._syncStart = DateTime.FromBinary(r.ReadInt64()); e.CellPixels = (r.ReadInt32(), r.ReadInt32());
        e._kittyStack.AddRange(JsonSerializer.Deserialize<int[]>(r.ReadString())!);
        e._links.AddRange(JsonSerializer.Deserialize<string[]>(r.ReadString())!);
        for (int i = 0; i < e._links.Count; i++) e._linkIds[e._links[i]] = i + 1;
        e._marks.AddRange(JsonSerializer.Deserialize<PromptMark[]>(r.ReadString())!);
        var images = r.ReadInt32();
        for (int i = 0; i < images; i++)
        {
            var line = r.ReadInt64(); var cols = r.ReadInt32(); var rows = r.ReadInt32();
            e._images.Add(new(line, r.ReadBytes(r.ReadInt32()), cols, rows));
        }
        if (r.ReadBoolean()) e.LastCompletedCommand = (r.ReadBoolean() ? r.ReadString() : null, r.ReadString(), r.ReadBoolean() ? r.ReadInt32() : null);
        return e;
    }
}

public sealed partial class VtParser
{
    internal void Save(BinaryWriter w)
    {
        w.Write((int)_state); w.Write(_current); w.Write((int)_prefix); w.Write(_utf8Need); w.Write(_utf8Code);
        w.Write(_intermediates.ToString()); w.Write(_args.Count);
        foreach (var arg in _args) w.Write(arg);
        w.Write(_oscLimit); w.Write(_osc.Count); w.Write(_osc.ToArray());
    }

    internal void Load(BinaryReader r)
    {
        _state = (State)r.ReadInt32(); _current = r.ReadInt32(); _prefix = (char)r.ReadInt32();
        _utf8Need = r.ReadInt32(); _utf8Code = r.ReadInt32(); _intermediates.Append(r.ReadString());
        int count = r.ReadInt32();
        for (int i = 0; i < count; i++) _args.Add(r.ReadInt32());
        _oscLimit = r.ReadInt32(); _osc.AddRange(r.ReadBytes(r.ReadInt32()));
    }
}

public sealed partial class ScreenBuffer
{
    internal void Save(BinaryWriter w)
    {
        w.Write(CursorRow); w.Write(CursorCol); w.Write(ScrollTop); w.Write(ScrollBottom);
        w.Write(IsAlternate); w.Write(AutoWrap); w.Write(_wrapPending); w.Write(PushedTotal); w.Write(Trimmed);
        w.Write(PenFg.Packed); w.Write(PenBg.Packed); w.Write((byte)PenAttrs); w.Write(PenLink);
        w.Write(_primaryCursor.Row); w.Write(_primaryCursor.Col); w.Write(_primaryCursor.Pending);
        foreach (var saved in new[] { _saved, _primarySaved })
        {
            w.Write(saved.Row); w.Write(saved.Col); w.Write(saved.Fg.Packed); w.Write(saved.Bg.Packed);
            w.Write((byte)saved.Attrs); w.Write(saved.Wrap);
        }
        w.Write(_scrollback.Count);
        foreach (var row in _scrollback.Concat(_primary).Concat(_alternate))
        {
            w.Write(row.Length); w.Write(_wraps.TryGetValue(row, out var wrap) ? wrap.Used : -1);
            foreach (var c in row)
            {
                w.Write7BitEncodedInt(c.Char.Value); w.Write(c.Grapheme ?? ""); w.Write(c.Written);
                w.Write(c.Fg.Packed); w.Write(c.Bg.Packed); w.Write((byte)c.Attrs); w.Write7BitEncodedInt(c.Link);
            }
        }
    }

    internal void Load(BinaryReader r)
    {
        CursorRow = r.ReadInt32(); CursorCol = r.ReadInt32(); ScrollTop = r.ReadInt32(); ScrollBottom = r.ReadInt32();
        IsAlternate = r.ReadBoolean(); AutoWrap = r.ReadBoolean(); _wrapPending = r.ReadBoolean();
        PushedTotal = r.ReadInt64(); Trimmed = r.ReadInt64();
        PenFg = new(r.ReadUInt32()); PenBg = new(r.ReadUInt32()); PenAttrs = (CellAttrs)r.ReadByte(); PenLink = r.ReadInt32();
        _primaryCursor = (r.ReadInt32(), r.ReadInt32(), r.ReadBoolean());
        (int, int, TermColor, TermColor, CellAttrs, bool) Saved() =>
            (r.ReadInt32(), r.ReadInt32(), new(r.ReadUInt32()), new(r.ReadUInt32()), (CellAttrs)r.ReadByte(), r.ReadBoolean());
        _saved = Saved(); _primarySaved = Saved();
        Cell[] Row()
        {
            var row = new Cell[r.ReadInt32()]; var wrap = r.ReadInt32();
            if (wrap >= 0) SetWrap(row, wrap);
            for (int i = 0; i < row.Length; i++)
            {
                var rune = new Rune(r.Read7BitEncodedInt()); var grapheme = r.ReadString();
                row[i] = new Cell { Char = rune, Grapheme = grapheme.Length == 0 ? null : grapheme, Written = r.ReadBoolean(),
                    Fg = new(r.ReadUInt32()), Bg = new(r.ReadUInt32()), Attrs = (CellAttrs)r.ReadByte(), Link = r.Read7BitEncodedInt() };
            }
            return row;
        }
        int count = r.ReadInt32();
        for (int i = 0; i < count; i++) _scrollback.Add(Row());
        for (int i = 0; i < Rows; i++) _primary[i] = Row();
        for (int i = 0; i < Rows; i++) _alternate[i] = Row();
        _grid = IsAlternate ? _alternate : _primary;
    }
}
