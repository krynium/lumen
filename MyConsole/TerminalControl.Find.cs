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

    private HistorySearch? _historySearch;
    private System.Threading.CancellationTokenSource? _findCancellation;
    internal bool IsFinding => _findCancellation is not null;
    private long _matchBase;

    public (int Count, int Current) Find(string query, bool forward, bool restart, bool matchCase = false, bool regex = false, bool preserveCurrent = false)
    {
        if (_session?.Emulator is not { } emu || query.Length == 0) { ClearFind(); return default; }
        if (!restart) return Navigate(emu, forward);
        CancelSearch();
        var search = IndexFor(query, matchCase, regex);
        var scan = Scan(emu, search, default);
        return ApplyMatches(emu, scan.Result, scan.FirstLine, preserveCurrent);
    }

    internal async System.Threading.Tasks.Task<(int Count, int Current)> FindAsync(string query, bool forward, bool restart,
        bool matchCase, bool regex, bool preserveCurrent)
    {
        if (_session?.Emulator is not { } emu || query.Length == 0) { ClearFind(); return default; }
        if (!restart && !IsFinding) return Navigate(emu, forward);
        CancelSearch();
        using var pending = new System.Threading.CancellationTokenSource();
        _findCancellation = pending;
        var search = IndexFor(query, matchCase, regex);
        try
        {
            var scan = await System.Threading.Tasks.Task.Run(() => Scan(emu, search, pending.Token), pending.Token);
            if (pending.IsCancellationRequested || IsClosed) return default;
            var result = ApplyMatches(emu, scan.Result, scan.FirstLine, preserveCurrent);
            return restart ? result : Navigate(emu, forward);
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { return default; }
        finally { if (_findCancellation == pending) _findCancellation = null; }
    }

    private void CancelSearch()
    {
        _findCancellation?.Cancel();
        _findCancellation = null;
    }

    private HistorySearch IndexFor(string query, bool matchCase, bool regex)
    {
        if (_historySearch?.IsQuery(query, matchCase, regex) != true) _historySearch = new(query, matchCase, regex);
        return _historySearch;
    }

    private static (HistorySearch.Result Result, long FirstLine) Scan(TerminalEmulator emu, HistorySearch search, System.Threading.CancellationToken token)
    {
        lock (search)
        {
            token.ThrowIfCancellationRequested();
            ScreenBuffer.SnapshotRow[] rows;
            long first;
            lock (emu.SyncRoot) { rows = emu.Buffer.SnapshotRows(); first = emu.Buffer.Trimmed; }
            return (search.Search(rows, token), first);
        }
    }

    private (int Count, int Current) ApplyMatches(TerminalEmulator emu, HistorySearch.Result result, long firstLine, bool preserve)
    {
        var previous = _matchIndex >= 0 && _matchIndex < _matchList.Count ? _matchList[_matchIndex] : default;
        var oldBase = _matchBase;
        lock (emu.SyncRoot) _matchBase = emu.Buffer.Trimmed;
        var dropped = (int)Math.Clamp(_matchBase - firstLine, 0, int.MaxValue);
        _matchList = [];
        _matchesByLine = [];
        _matchIndex = -1;
        FindError = result.Error;
        foreach (var match in result.Matches)
        {
            var start = match[0];
            if (start.Row < dropped) continue;
            int index = _matchList.Count;
            _matchList.Add((start.Row - dropped, start.Column, start.Length));
            if (preserve && oldBase + previous.Line == firstLine + start.Row && previous.Col == start.Column && previous.Len == start.Length)
                _matchIndex = index;
            foreach (var segment in match)
            {
                var row = segment.Row - dropped;
                if (!_matchesByLine.TryGetValue(row, out var hits)) _matchesByLine[row] = hits = [];
                hits.Add((segment.Column, segment.Length, index));
            }
        }
        if (_matchIndex < 0) _matchIndex = _matchList.Count - 1;
        if (!preserve && _matchIndex >= 0) RevealLine(emu, _matchList[_matchIndex].Line);
        Repaint();
        return (_matchList.Count, _matchIndex + 1);
    }

    private (int Count, int Current) Navigate(TerminalEmulator emu, bool forward)
    {
        if (_matchList.Count == 0) return default;
        _matchIndex = (_matchIndex + (forward ? 1 : -1) + _matchList.Count) % _matchList.Count;
        RevealLine(emu, _matchList[_matchIndex].Line);
        Repaint();
        return (_matchList.Count, _matchIndex + 1);
    }

    public void ClearFind()
    {
        CancelSearch();
        _historySearch = null;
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
