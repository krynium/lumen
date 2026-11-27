using Avalonia.Input.Platform;
using MyConsole.Rendering;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using MyConsole.Profiles;
using MyConsole.Terminal;

namespace MyConsole;

public sealed partial class TerminalControl
{
    // ---- find ----

    private static string LineText(ScreenBuffer buf, int line)
    {
        var chars = new char[buf.Cols];
        for (var c = 0; c < buf.Cols; c++)
        {
            var cell = buf.CellAtLine(line, c);
            var r = cell.Attrs.HasFlag(CellAttrs.Continuation) ? ' ' : cell.Char.Value;
            chars[c] = r is > 0 and < 0x10000 ? (char)r : '?';      // one char per cell keeps columns and indexes aligned
        }
        return new string(chars);
    }

    /// <summary>Searches the whole history (case-insensitive) and jumps to a match. Returns the number of matches and the current one.</summary>
    public (int Count, int Current) Find(string query, bool forward, bool restart, bool matchCase = false, bool regex = false, bool preserveCurrent = false)
    {
        var emu = _session?.Emulator;
        if (emu is null || query.Length == 0) { ClearFind(); return (0, 0); }

        if (restart)
        {
            var list = new List<(int Line, int Col, int Len)>();
            Regex? pattern = null;
            if (regex)
            {
                try { pattern = new Regex(query, matchCase ? RegexOptions.None : RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200)); }
                catch (ArgumentException) { }                       // half-typed pattern: no matches until it is valid
            }
            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            lock (emu.SyncRoot)
            {
                var buf = emu.Buffer;
                for (var line = 0; line < buf.ScrollbackCount + buf.Rows && (!regex || pattern is not null); line++)
                {
                    var text = LineText(buf, line);
                    if (pattern is not null)
                    {
                        try
                        {
                            foreach (Match m in pattern.Matches(text))
                                if (m.Length > 0) list.Add((line, m.Index, m.Length));
                        }
                        catch (RegexMatchTimeoutException) { break; }
                        continue;
                    }
                    for (var i = text.IndexOf(query, comparison); i >= 0; i = text.IndexOf(query, i + query.Length, comparison))
                        list.Add((line, i, query.Length));
                }
            }
            var previous = preserveCurrent && _matchIndex >= 0 && _matchIndex < _matchList.Count ? list.IndexOf(_matchList[_matchIndex]) : -1;
            _matchList = list;
            _matchesByLine = list.GroupBy(m => m.Line).ToDictionary(g => g.Key, g => g.Select(m => (m.Col, m.Len)).ToList());
            _matchIndex = previous >= 0 ? previous : list.Count - 1;                       // start from the newest match, like most terminals
        }
        else if (_matchList.Count > 0)
        {
            _matchIndex = (_matchIndex + (forward ? 1 : -1) + _matchList.Count) % _matchList.Count;
        }

        if (!preserveCurrent && _matchIndex >= 0 && _matchIndex < _matchList.Count) RevealLine(emu, _matchList[_matchIndex].Line);
        Repaint();
        return (_matchList.Count, _matchList.Count == 0 ? 0 : _matchIndex + 1);
    }

    public void ClearFind()
    {
        if (_matchesByLine is null && _matchList.Count == 0) return;
        _matchesByLine = null;
        _matchList = [];
        _matchIndex = -1;
        Repaint();
    }

    private void RevealLine(TerminalEmulator emu, int line)
    {
        int sb, rows;
        lock (emu.SyncRoot) { sb = emu.Buffer.ScrollbackCount; rows = emu.Buffer.Rows; }
        var top = sb - _viewOffset;
        if (line >= top && line < top + rows) return;           // already on screen
        _viewOffset = Math.Clamp(sb - line + rows / 2, 0, sb);
    }
}
