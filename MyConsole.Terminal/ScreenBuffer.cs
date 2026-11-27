using System.Text;

namespace MyConsole.Terminal;

/// <summary>
/// The character grid, cursor, scroll region and "pen" (current SGR state). It knows nothing about escape
/// sequences: <see cref="TerminalEmulator"/> translates sequences into calls on this class.
/// Not thread-safe; callers synchronise (see <see cref="TerminalEmulator.SyncRoot"/>).
/// </summary>
public sealed partial class ScreenBuffer
{
    public const int MaxScrollback = 5000;

    private Cell[][] _primary;
    private Cell[][] _alternate;
    private Cell[][] _grid;
    private readonly List<Cell[]> _scrollback = new();
    private bool _wrapPending;
    private (int Row, int Col, TermColor Fg, TermColor Bg, CellAttrs Attrs, bool Wrap) _saved, _primarySaved;

    public int Cols { get; private set; }
    public int Rows { get; private set; }
    public int CursorRow { get; private set; }
    public int CursorCol { get; private set; }
    public int ScrollTop { get; private set; }
    public int ScrollBottom { get; private set; }
    public bool IsAlternate { get; private set; }
    public bool AutoWrap { get; set; } = true;
    public int ScrollbackCount => _scrollback.Count;

    // The pen: attributes applied to newly printed cells (and used as background for erased cells).
    public TermColor PenFg { get; set; }
    public TermColor PenBg { get; set; }
    public CellAttrs PenAttrs { get; set; }
    public int PenLink { get; set; }

    /// <summary>Absolute line at the top of the primary grid in its current layout.</summary>
    public long PushedTotal { get; private set; }

    /// <summary>Lines discarded from the start of scrollback (cap reached or history cleared).</summary>
    public long Trimmed { get; private set; }

    /// <summary>A line number that does not change as the screen scrolls: lines pushed so far plus the grid row.</summary>
    public long AbsoluteLine(int gridRow) => PushedTotal + gridRow;

    /// <summary>The history line (see <see cref="CellAtLine"/>) for an absolute line, or -1 if it is gone.</summary>
    public int HistoryLine(long absolute)
    {
        var line = absolute < PushedTotal ? absolute - Trimmed : _scrollback.Count + (absolute - PushedTotal);
        return line < 0 || line >= _scrollback.Count + Rows ? -1 : (int)line;
    }

    public long AbsoluteOfHistoryLine(int line) => line < _scrollback.Count ? line + Trimmed : PushedTotal + (line - _scrollback.Count);

    public ScreenBuffer(int cols, int rows)
    {
        Cols = Math.Max(1, cols);
        Rows = Math.Max(1, rows);
        _primary = NewGrid(Cols, Rows);
        _alternate = NewGrid(Cols, Rows);
        _grid = _primary;
        ScrollBottom = Rows - 1;
    }

    public Cell this[int row, int col] => _grid[row][col];

    public IReadOnlyList<Cell[]> Scrollback => _scrollback;

    /// <summary>
    /// A cell of the whole history viewed as one tall screen: line 0 is the oldest scrollback line and the last
    /// <see cref="Rows"/> lines are the live grid. Lines saved at a different width are padded with blanks.
    /// </summary>
    public Cell CellAtLine(int line, int col)
    {
        if (line < _scrollback.Count)
        {
            var row = _scrollback[line];
            return col < row.Length ? row[col] : Cell.Blank();
        }
        var r = line - _scrollback.Count;
        return r < Rows && col < Cols ? _grid[r][col] : Cell.Blank();
    }

    private static Cell[][] NewGrid(int cols, int rows)
    {
        var g = new Cell[rows][];
        for (var r = 0; r < rows; r++) g[r] = NewRow(cols, default);
        return g;
    }

    private static Cell[] NewRow(int cols, TermColor bg)
    {
        var row = new Cell[cols];
        Array.Fill(row, Cell.Blank(bg));
        return row;
    }

    private Cell[] BlankRow() => NewRow(Cols, PenBg);
    private Cell BlankCell() => Cell.Blank(PenBg);

    // ---- printing ----

    public void Print(Rune r)
    {
        var width = CharWidth.Of(r);
        if (!r.IsAscii && TryExtendGrapheme(r, width)) return;
        if (width == 0) return;
        PutCell(new Cell { Char = r, Written = true, Fg = PenFg, Bg = PenBg, Attrs = PenAttrs, Link = PenLink }, width);
    }

    private bool TryExtendGrapheme(Rune rune, int width)
    {
        var row = _grid[CursorRow];
        int at = _wrapPending ? CursorCol : CursorCol - 1;
        if (at >= 0 && row[at].Attrs.HasFlag(CellAttrs.Continuation)) at--;
        if (at < 0 || !row[at].Written) return false;
        var cell = row[at];
        if (width != 0 && cell.Char.IsAscii && cell.Grapheme is null &&
            Rune.GetUnicodeCategory(rune) != System.Globalization.UnicodeCategory.SpacingCombiningMark) return false;
        var combined = cell.Text + rune.ToString();
        if (System.Globalization.StringInfo.GetNextTextElementLength(combined) != combined.Length) return false;
        // Keep a pathological stream of combining marks from growing a single cell without bound.
        if (combined.Length > 256) return true;
        cell.Grapheme = combined;
        bool expands = !cell.Attrs.HasFlag(CellAttrs.Wide) && (width == 2 || rune.Value is 0xFE0F or 0x20E3 || rune.Value is >= 0x1F1E6 and <= 0x1F1FF);
        if (expands && (AutoWrap || at < Cols - 1))
        {
            CursorCol = at;
            _wrapPending = false;
            PutCell(cell, 2);
        }
        else row[at] = cell;
        return true;
    }

    private void PutCell(Cell cell, int width)
    {
        if (_wrapPending)
        {
            WrapLine(Cols);
        }
        if (width == 2 && Cols > 1 && CursorCol == Cols - 1)
        {
            // A wide character does not fit in the last column: pad it and continue on the next line.
            if (!AutoWrap) return;
            _grid[CursorRow][CursorCol] = BlankCell();
            WrapLine(Cols - 1);
        }

        var row = _grid[CursorRow];
        ClearWideHalves(row, CursorCol, width);
        if (width == 2) cell.Attrs |= CellAttrs.Wide;
        row[CursorCol] = cell;
        if (width == 2 && Cols > 1)
            row[CursorCol + 1] = new Cell { Char = new Rune(' '), Fg = cell.Fg, Bg = cell.Bg, Attrs = cell.Attrs & ~CellAttrs.Wide | CellAttrs.Continuation, Link = cell.Link };

        var next = CursorCol + width;
        if (next < Cols) CursorCol = next;
        else
        {
            CursorCol = Cols - 1;
            if (AutoWrap) _wrapPending = true;
        }
    }

    /// <summary>Overwriting one half of a wide character must not leave the other half behind.</summary>
    private void ClearWideHalves(Cell[] row, int col, int width)
    {
        for (var c = col; c < col + width && c < row.Length; c++)
        {
            if (row[c].Attrs.HasFlag(CellAttrs.Continuation) && c > 0) row[c - 1] = BlankCell();
            if (row[c].Attrs.HasFlag(CellAttrs.Wide) && c + 1 < row.Length) row[c + 1] = BlankCell();
        }
    }

    // ---- cursor ----

    public void SetCursor(int row, int col)
    {
        CursorRow = Math.Clamp(row, 0, Rows - 1);
        CursorCol = Math.Clamp(col, 0, Cols - 1);
        _wrapPending = false;
    }

    public void MoveCursor(int dRow, int dCol) => SetCursor(CursorRow + dRow, CursorCol + dCol);

    public void CarriageReturn() { CursorCol = 0; _wrapPending = false; }

    public void Backspace()
    {
        if (CursorCol > 0) CursorCol--;
        _wrapPending = false;
    }

    public void Tab()
    {
        var next = (CursorCol / 8 + 1) * 8;
        SetCursor(CursorRow, Math.Min(next, Cols - 1));
    }

    private void WrapLine(int length)
    {
        SetWrap(_grid[CursorRow], length);
        CursorCol = 0;
        AdvanceRow();
    }

    public void LineFeed()
    {
        _wraps.Remove(_grid[CursorRow]);
        AdvanceRow();
    }

    private void AdvanceRow()
    {
        if (CursorRow == ScrollBottom) ScrollUp(1);
        else if (CursorRow < Rows - 1) CursorRow++;
        _wrapPending = false;
    }

    public void ReverseIndex()
    {
        if (CursorRow == ScrollTop) ScrollDown(1);
        else if (CursorRow > 0) CursorRow--;
        _wrapPending = false;
    }

    public void SaveCursor() => _saved = (CursorRow, CursorCol, PenFg, PenBg, PenAttrs, _wrapPending);

    public void RestoreCursor()
    {
        SetCursor(_saved.Row, _saved.Col);
        PenFg = _saved.Fg; PenBg = _saved.Bg; PenAttrs = _saved.Attrs;
        _wrapPending = _saved.Wrap;
    }

    // ---- scrolling ----

    public void SetScrollRegion(int top, int bottom)
    {
        if (top < 0 || bottom >= Rows || top >= bottom) { top = 0; bottom = Rows - 1; }
        ScrollTop = top;
        ScrollBottom = bottom;
        SetCursor(0, 0);
    }

    public void ScrollUp(int n)
    {
        n = Math.Clamp(n, 1, ScrollBottom - ScrollTop + 1);
        for (var i = 0; i < n; i++)
        {
            var removed = _grid[ScrollTop];
            // Only lines leaving the top of the full primary screen become scrollback.
            if (!IsAlternate && ScrollTop == 0) PushScrollback(removed);
            Array.Copy(_grid, ScrollTop + 1, _grid, ScrollTop, ScrollBottom - ScrollTop);
            _grid[ScrollBottom] = BlankRow();
        }
    }

    public void ScrollDown(int n)
    {
        n = Math.Clamp(n, 1, ScrollBottom - ScrollTop + 1);
        for (var i = 0; i < n; i++)
        {
            Array.Copy(_grid, ScrollTop, _grid, ScrollTop + 1, ScrollBottom - ScrollTop);
            _grid[ScrollTop] = BlankRow();
        }
    }

    private void PushScrollback(Cell[] row)
    {
        _scrollback.Add(row);
        PushedTotal++;
        if (_scrollback.Count > MaxScrollback)
        {
            // Narrowing a pane may rewrap retained text into more than MaxScrollback rows.
            // Retire one old row per new row; resizing alone must never erase that text.
            _scrollback.RemoveAt(0);
            Trimmed++;
        }
    }

    // ---- erase / insert / delete ----

    public void EraseInDisplay(int mode)
    {
        switch (mode)
        {
            case 0:
                EraseCells(CursorRow, CursorCol, Cols);
                for (var r = CursorRow + 1; r < Rows; r++) _grid[r] = BlankRow();
                break;
            case 1:
                for (var r = 0; r < CursorRow; r++) _grid[r] = BlankRow();
                EraseCells(CursorRow, 0, CursorCol + 1);
                break;
            case 2:
                for (var r = 0; r < Rows; r++) _grid[r] = BlankRow();
                break;
            case 3:
                _scrollback.Clear();
                Trimmed = PushedTotal;
                break;
        }
    }

    public void EraseInLine(int mode)
    {
        switch (mode)
        {
            case 0: EraseCells(CursorRow, CursorCol, Cols); break;
            case 1: EraseCells(CursorRow, 0, CursorCol + 1); break;
            case 2: EraseCells(CursorRow, 0, Cols); break;
        }
    }

    public void EraseChars(int n) => EraseCells(CursorRow, CursorCol, CursorCol + n);

    private void EraseCells(int row, int from, int to)
    {
        to = Math.Min(to, Cols);
        if (to == Cols) _wraps.Remove(_grid[row]);
        for (var c = Math.Max(from, 0); c < to; c++) _grid[row][c] = BlankCell();
    }

    public void InsertChars(int n)
    {
        var row = _grid[CursorRow];
        n = Math.Clamp(n, 1, Cols - CursorCol);
        Array.Copy(row, CursorCol, row, CursorCol + n, Cols - CursorCol - n);
        EraseCells(CursorRow, CursorCol, CursorCol + n);
        _wrapPending = false;
    }

    public void DeleteChars(int n)
    {
        var row = _grid[CursorRow];
        n = Math.Clamp(n, 1, Cols - CursorCol);
        Array.Copy(row, CursorCol + n, row, CursorCol, Cols - CursorCol - n);
        EraseCells(CursorRow, Cols - n, Cols);
        _wrapPending = false;
    }

    public void InsertLines(int n)
    {
        if (CursorRow < ScrollTop || CursorRow > ScrollBottom) return;
        n = Math.Clamp(n, 1, ScrollBottom - CursorRow + 1);
        Array.Copy(_grid, CursorRow, _grid, CursorRow + n, ScrollBottom - CursorRow + 1 - n);
        for (var i = 0; i < n; i++) _grid[CursorRow + i] = BlankRow();
        CursorCol = 0; _wrapPending = false;
    }

    public void DeleteLines(int n)
    {
        if (CursorRow < ScrollTop || CursorRow > ScrollBottom) return;
        n = Math.Clamp(n, 1, ScrollBottom - CursorRow + 1);
        Array.Copy(_grid, CursorRow + n, _grid, CursorRow, ScrollBottom - CursorRow + 1 - n);
        for (var i = 0; i < n; i++) _grid[ScrollBottom - i] = BlankRow();
        CursorCol = 0; _wrapPending = false;
    }

    // ---- alternate screen ----

    public void EnterAlternate(bool saveCursor)
    {
        if (IsAlternate) return;
        if (saveCursor) SaveCursor();
        _primarySaved = _saved;
        _primaryCursor = (CursorRow, CursorCol, _wrapPending);
        IsAlternate = true;
        _alternate = NewGrid(Cols, Rows);
        _grid = _alternate;
        ScrollTop = 0; ScrollBottom = Rows - 1;
    }

    public void ExitAlternate(bool restoreCursor)
    {
        if (!IsAlternate) return;
        IsAlternate = false;
        _grid = _primary;
        ScrollTop = 0; ScrollBottom = Rows - 1;
        _saved = _primarySaved;
        if (restoreCursor) RestoreCursor();
    }

    // ---- resize / reset ----

    private Cell[][] Reshape(Cell[][] old, int skipTop, int cols, int rows)
    {
        var g = new Cell[rows][];
        for (var r = 0; r < rows; r++)
        {
            var row = NewRow(cols, default);
            var src = r + skipTop;
            if (src < old.Length) Array.Copy(old[src], row, Math.Min(old[src].Length, cols));
            g[r] = row;
        }
        return g;
    }

    public void Reset()
    {
        _primary = NewGrid(Cols, Rows);
        _alternate = NewGrid(Cols, Rows);
        _grid = _primary;
        IsAlternate = false;
        _scrollback.Clear();
        Trimmed = PushedTotal;
        ScrollTop = 0; ScrollBottom = Rows - 1;
        PenFg = PenBg = default; PenAttrs = CellAttrs.None;
        AutoWrap = true;
        _saved = default;
        SetCursor(0, 0);
    }
}
