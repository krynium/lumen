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
    internal string? FindError { get; private set; }

    private static string LineText(ScreenBuffer buf, int line, List<int>? columns = null)
    {
        var text = new System.Text.StringBuilder(buf.Cols);
        columns?.Clear();
        for (var c = 0; c < buf.Cols; c++)
        {
            var cell = buf.CellAtLine(line, c);
            if (cell.Attrs.HasFlag(CellAttrs.Continuation)) continue;
            var start = text.Length;
            if (cell.Grapheme is null && cell.Char.IsBmp) text.Append((char)cell.Char.Value);
            else text.Append(cell.Text);
            if (columns is not null) for (var i = start; i < text.Length; i++) columns.Add(c);
        }
        return text.ToString();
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
            FindError = null;
            if (regex)
            {
                try { pattern = new Regex(query, matchCase ? RegexOptions.None : RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200)); }
                catch (ArgumentException e) { FindError = e.Message; }
            }
            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            lock (emu.SyncRoot)
            {
                var buf = emu.Buffer;
                var columns = new List<int>(buf.Cols);
                for (var line = 0; line < buf.ScrollbackCount + buf.Rows && (!regex || pattern is not null); line++)
                {
                    var text = LineText(buf, line, columns);
                    void AddMatch(int index, int length)
                    {
                        var first = columns[index];
                        var last = columns[index + length - 1];
                        var width = buf.CellAtLine(line, last).Attrs.HasFlag(CellAttrs.Wide) ? 2 : 1;
                        list.Add((line, first, last + width - first));
                    }
                    if (pattern is not null)
                    {
                        try
                        {
                            foreach (Match m in pattern.Matches(text))
                                if (m.Length > 0) AddMatch(m.Index, m.Length);
                        }
                        catch (RegexMatchTimeoutException) { list.Clear(); FindError = "The expression took too long to evaluate."; break; }
                        continue;
                    }
                    for (var i = text.IndexOf(query, comparison); i >= 0; i = text.IndexOf(query, i + query.Length, comparison))
                        AddMatch(i, query.Length);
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
        FindError = null;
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
