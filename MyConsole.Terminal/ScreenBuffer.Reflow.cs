using System.Runtime.CompilerServices;
using System.Text;

namespace MyConsole.Terminal;

public sealed partial class ScreenBuffer
{
    // Rows move by reference when the screen scrolls. Their soft-wrap boundary moves with them.
    private sealed record Wrap(int Used);
    private readonly ConditionalWeakTable<Cell[], Wrap> _wraps = new();
    private (int Row, int Col, bool Pending) _primaryCursor;

    private void SetWrap(Cell[] row, int length) => _wraps.AddOrUpdate(row, new Wrap(length));

    private static int ContentLength(ReadOnlySpan<Cell> row)
    {
        var end = row.Length;
        while (end > 0)
        {
            var c = row[end - 1];
            if (c.Written || c.Char.Value != ' ' || c.Bg != TermColor.Default || c.Attrs != CellAttrs.None) break;
            end--;
        }
        return end;
    }

    public readonly record struct SnapshotRow(ReadOnlyMemory<Cell> Cells, int WrapLength)
    {
        public ReadOnlySpan<Cell> TextCells => Cells.Span[..(WrapLength >= 0 ? WrapLength : ContentLength(Cells.Span))];
    }

    // Call under the emulator lock. Scrollback rows have left the mutable grid and can be shared.
    public SnapshotRow[] SnapshotRows()
    {
        var rows = new SnapshotRow[_scrollback.Count + Rows];
        for (int i = 0; i < rows.Length; i++)
        {
            bool history = i < _scrollback.Count;
            var row = history ? _scrollback[i] : _grid[i - _scrollback.Count];
            var wrap = _wraps.TryGetValue(row, out var boundary) ? boundary.Used : -1;
            rows[i] = new SnapshotRow(history ? row : (Cell[])row.Clone(), wrap);
        }
        return rows;
    }

    public string ReadCursorLine()
    {
        bool Wraps(int line) => _wraps.TryGetValue(line < _scrollback.Count ? _scrollback[line] : _grid[line - _scrollback.Count], out _);
        int first = _scrollback.Count + CursorRow, last = first;
        while (first > 0 && Wraps(first - 1)) first--;
        while (last + 1 < _scrollback.Count + Rows && Wraps(last)) last++;
        return ReadText(first, last);
    }

    public string ReadText(int first, int last, int firstCol = 0, int lastCol = int.MaxValue)
    {
        var text = new StringBuilder();
        for (var line = first; line <= last; line++)
        {
            var row = line < _scrollback.Count ? _scrollback[line] : _grid[line - _scrollback.Count];
            var wraps = _wraps.TryGetValue(row, out var wrap);
            var end = wraps ? wrap!.Used : ContentLength(row);
            if (line == last && lastCol < end) end = lastCol + 1;
            for (var c = line == first ? firstCol : 0; c < end; c++)
                if (!row[c].Attrs.HasFlag(CellAttrs.Continuation)) text.Append(row[c].Text);
            if (!wraps && line < last) text.Append('\n');
        }
        return text.ToString();
    }

    public void Resize(int cols, int rows) => Resize(cols, rows, null);

    // Maps old physical row boundaries for prompt marks and images while rebuilding the primary grid.
    internal void Resize(int cols, int rows, Action<Func<long, long>, Func<long, long>>? remap,
        (int Line, int Col)[]? anchors = null)
    {
        cols = Math.Max(1, cols);
        rows = Math.Max(1, rows);
        if (cols == Cols && rows == Rows) return;
        var oldBase = Trimmed;
        var oldHistory = _scrollback.Count;
        var source = _scrollback.Concat(_primary).ToArray();
        var primary = IsAlternate ? _primaryCursor : (Row: CursorRow, Col: CursorCol, Pending: _wrapPending);
        var savedPrimary = IsAlternate ? _primarySaved : _saved;
        var cursorLine = oldHistory + primary.Row;
        var savedLine = oldHistory + savedPrimary.Row;
        var cursorOffset = primary.Col + (primary.Pending ? 1 : 0);
        var savedOffset = savedPrimary.Col + (savedPrimary.Wrap ? 1 : 0);
        var firstRow = new int[source.Length];
        var lastRow = new int[source.Length];
        var output = new List<Cell[]>();
        var col = 0;
        var cursor = (Row: 0, Col: 0, Pending: false);
        var saved = cursor;

        void NewLine()
        {
            output.Add(NewRow(cols, default));
            col = 0;
        }
        void ContinueLine()
        {
            SetWrap(output[^1], col);
            NewLine();
        }
        (int, int, bool) Position() => (output.Count - 1, Math.Min(col, cols - 1), col == cols);

        var oldAnchors = anchors?.ToArray() ?? [];
        void MapCell(int line, int column, bool end = false)
        {
            for (int a = 0; a < oldAnchors.Length; a++)
            {
                var old = oldAnchors[a];
                if (old.Line == line && (old.Col == column || end && old.Col >= column))
                    anchors![a] = (output.Count - 1, Math.Min(cols - 1, col + old.Col - column));
            }
        }

        var continued = false;
        var usedRows = 0;
        for (var i = 0; i < source.Length; i++)
        {
            var row = source[i];
            if (!continued) NewLine();
            else if (col == cols) ContinueLine();
            firstRow[i] = output.Count - 1;
            continued = _wraps.TryGetValue(row, out var wrap);
            var length = continued ? wrap!.Used : ContentLength(row);
            if (i == cursorLine) length = Math.Max(length, cursorOffset);
            if (i == savedLine) length = Math.Max(length, savedOffset);
            for (var c = 0; c < length; c++)
            {
                var cell = row[c];
                var wide = cell.Attrs.HasFlag(CellAttrs.Wide);
                if (col == cols || (wide && col == cols - 1 && cols > 1)) ContinueLine();
                if (oldAnchors.Length > 0) MapCell(i, c);
                if (c == 0) firstRow[i] = output.Count - 1;
                if (i == cursorLine && c == cursorOffset) cursor = Position();
                if (i == savedLine && c == savedOffset) saved = Position();
                output[^1][col++] = cell;
                if (wide)
                {
                    var continuation = Cell.Blank(cell.Bg);
                    continuation.Attrs = cell.Attrs & ~CellAttrs.Wide | CellAttrs.Continuation;
                    continuation.Fg = cell.Fg;
                    continuation.Link = cell.Link;
                    if (c + 1 < length && row[c + 1].Attrs.HasFlag(CellAttrs.Continuation))
                    {
                        c++;
                        if (oldAnchors.Length > 0) MapCell(i, c);
                        if (i == cursorLine && c == cursorOffset) cursor = Position();
                        if (i == savedLine && c == savedOffset) saved = Position();
                    }
                    if (cols > 1) output[^1][col++] = continuation;
                }
            }
            if (i == cursorLine && length == cursorOffset) cursor = Position();
            if (i == savedLine && length == savedOffset) saved = Position();
            if (oldAnchors.Length > 0) MapCell(i, length, end: true);
            lastRow[i] = output.Count - 1;
            if (i <= cursorLine || i < oldHistory || length > 0 || continued) usedRows = output.Count;
        }
        var top = Math.Max(0, usedRows - rows);
        _scrollback.Clear();
        _scrollback.AddRange(output.GetRange(0, top));
        _primary = new Cell[rows][];
        for (var r = 0; r < rows; r++)
            _primary[r] = top + r < output.Count ? output[top + r] : NewRow(cols, default);
        PushedTotal = oldBase + top;
        long Map(long absolute, int[] mapped)
        {
            var index = absolute - oldBase;
            return index < 0 ? absolute : oldBase + (index < mapped.Length ? mapped[index] : output.Count);
        }
        remap?.Invoke(line => Map(line, firstRow), line => Map(line, lastRow));

        var altDrop = IsAlternate ? Math.Max(0, CursorRow - rows + 1) : 0;
        if (IsAlternate)
            for (int a = 0; a < oldAnchors.Length; a++)
                anchors![a] = (top + Math.Clamp(oldAnchors[a].Line - oldHistory - altDrop, 0, rows - 1), Math.Clamp(oldAnchors[a].Col, 0, cols - 1));
        _alternate = Reshape(_alternate, altDrop, cols, rows);
        _grid = IsAlternate ? _alternate : _primary;
        _primaryCursor = (Math.Clamp(cursor.Row - top, 0, rows - 1), cursor.Col, cursor.Pending);
        savedPrimary.Row = Math.Clamp(saved.Row - top, 0, rows - 1);
        savedPrimary.Col = saved.Col;
        savedPrimary.Wrap = saved.Pending;
        if (IsAlternate) _primarySaved = savedPrimary;
        else _saved = savedPrimary;
        Cols = cols; Rows = rows;
        ScrollTop = 0; ScrollBottom = rows - 1;
        if (IsAlternate) SetCursor(CursorRow - altDrop, CursorCol);
        else (CursorRow, CursorCol, _wrapPending) = _primaryCursor;
    }
}
