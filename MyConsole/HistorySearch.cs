using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using MyConsole.Terminal;

namespace MyConsole;

internal sealed class HistorySearch(string query, bool matchCase, bool regex)
{
    internal readonly record struct Segment(int Row, int Column, int Length);
    internal sealed record Result(List<Segment[]> Matches, string? Error);
    private sealed record CachedLine(ReadOnlyMemory<Cell> Last, List<Segment[]> Hits);

    // Only immutable scrollback rows are reused by the next snapshot. Resizing replaces their identities.
    private readonly Dictionary<ReadOnlyMemory<Cell>, CachedLine> _cache = new();
    public bool IsQuery(string text, bool exactCase, bool useRegex) => text == query && exactCase == matchCase && useRegex == regex;

    public Result Search(ScreenBuffer.SnapshotRow[] rows, CancellationToken token)
    {
        var matches = new List<Segment[]>();
        Regex? pattern = null;
        try
        {
            if (regex) pattern = new Regex(query, matchCase ? RegexOptions.None : RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200));
            var retained = new Dictionary<ReadOnlyMemory<Cell>, CachedLine>();
            for (var first = 0; first < rows.Length;)
            {
                token.ThrowIfCancellationRequested();
                int last = first;
                while (last + 1 < rows.Length && rows[last].WrapLength >= 0) last++;
                if (!_cache.TryGetValue(rows[first].Cells, out var line) || !line.Last.Equals(rows[last].Cells))
                    line = new CachedLine(rows[last].Cells, MatchLine(first, last));
                retained.Add(rows[first].Cells, line);
                foreach (var hit in line.Hits)
                    matches.Add(Array.ConvertAll(hit, s => s with { Row = s.Row + first }));
                first = last + 1;
            }
            _cache.Clear();
            foreach (var pair in retained) _cache.Add(pair.Key, pair.Value);
        }
        catch (ArgumentException e) { return new([], e.Message); }
        catch (RegexMatchTimeoutException) { return new([], "The expression took too long to evaluate."); }
        return new(matches, null);

        List<Segment[]> MatchLine(int first, int last)
        {
            var text = new StringBuilder();
            var positions = new List<Segment>();
            for (int r = first; r <= last; r++)
            {
                token.ThrowIfCancellationRequested();
                var cells = rows[r].TextCells;
                for (int c = 0; c < cells.Length; c++)
                {
                    var cell = cells[c];
                    if ((cell.Attrs & CellAttrs.Continuation) != 0) continue;
                    int start = text.Length;
                    if (cell.Grapheme is null && cell.Char.IsBmp) text.Append((char)cell.Char.Value);
                    else text.Append(cell.Text);
                    var cellPosition = new Segment(r - first, c, (cell.Attrs & CellAttrs.Wide) != 0 ? 2 : 1);
                    for (int i = start; i < text.Length; i++) positions.Add(cellPosition);
                }
            }
            var hits = new List<Segment[]>();
            string content = text.ToString();
            if (pattern is null)
            {
                var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                for (int i = content.IndexOf(query, comparison); i >= 0; i = content.IndexOf(query, i + query.Length, comparison))
                    Add(i, query.Length);
            }
            else foreach (Match match in pattern.Matches(content)) if (match.Length > 0) Add(match.Index, match.Length);
            return hits;

            void Add(int index, int count)
            {
                var segments = new List<Segment>();
                for (int i = index; i < index + count; i++)
                {
                    var current = positions[i];
                    if (segments.Count > 0 && segments[^1].Row == current.Row)
                    {
                        var start = segments[^1];
                        segments[^1] = start with { Length = current.Column + current.Length - start.Column };
                    }
                    else segments.Add(current);
                }
                hits.Add(segments.ToArray());
            }
        }
    }
}
