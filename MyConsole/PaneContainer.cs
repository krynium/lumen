using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MyConsole.Profiles;

namespace MyConsole;

/// <summary>
/// The content of one terminal tab: one or more terminals arranged in nested splits.
/// Keeps track of which pane is active and which panes are dimmed.
/// </summary>
public sealed class PaneContainer : Border
{
    private const double SplitterSize = 5;
    private TerminalControl _active;
    private readonly HashSet<TerminalControl> _owned = [];

    /// <summary>Raised for every terminal that gets created here (the first one included) so the owner can wire its events.</summary>
    public event Action<TerminalControl>? PaneCreated;

    /// <summary>Raised when the active pane changes.</summary>
    public event Action<TerminalControl>? ActiveChanged;
    public event Action? Emptied;

    public PaneContainer(Profile profile)
    {
        _active = new TerminalControl(profile);
        Child = _active;
        Hook(_active);
    }

    /// <summary>Call after subscribing to <see cref="PaneCreated"/> so the first pane is announced too.</summary>
    public void AnnounceFirstPane()
    {
        PaneCreated?.Invoke(_active);
        _active.StartSession();
    }

    public TerminalControl Active => _active;

    public IReadOnlyList<TerminalControl> Terminals => Collect(Child).ToList();

    public bool HasSplits => Child is not TerminalControl;

    private static IEnumerable<TerminalControl> Collect(Control? node) => node switch
    {
        TerminalControl t => [t],
        Grid g => g.Children.OfType<Control>().SelectMany(Collect),
        _ => [],
    };

    private void Hook(TerminalControl t)
    {
        _owned.Add(t);
        t.ShellExited += () => ClosePane(t);
        t.GotFocus += (_, _) => SetActive(t);
        t.PointerPressed += (_, _) => SetActive(t);
    }

    private void SetActive(TerminalControl t)
    {
        if (_active == t || !_owned.Contains(t)) return;
        _active = t;
        UpdateDimming();
        ActiveChanged?.Invoke(t);
    }

    private void UpdateDimming()
    {
        var multiple = HasSplits;
        foreach (var t in Terminals) t.Dimmed = multiple && t != _active;
    }

    /// <summary>Splits the active pane. <paramref name="sideBySide"/> puts the new pane to its right, otherwise below it.</summary>
    public TerminalControl Split(bool sideBySide, Profile profile)
    {
        Unzoom();
        var existing = _active;
        var fresh = new TerminalControl(profile);
        Hook(fresh);

        var grid = new Grid();
        if (sideBySide)
        {
            grid.ColumnDefinitions = new ColumnDefinitions($"*,{SplitterSize},*");
        }
        else
        {
            grid.RowDefinitions = new RowDefinitions($"*,{SplitterSize},*");
        }
        var splitter = new GridSplitter
        {
            Background = new SolidColorBrush(Color.Parse("#2A2A2C")),
            ResizeDirection = sideBySide ? GridResizeDirection.Columns : GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Cursor = new Cursor(sideBySide ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth),
        };

        Replace(existing, grid);                                   // the grid takes the old pane's slot
        Place(existing, grid, sideBySide, 0);
        Place(splitter, grid, sideBySide, 1);
        Place(fresh, grid, sideBySide, 2);

        PaneCreated?.Invoke(fresh);
        fresh.StartSession();
        _active = fresh;
        UpdateDimming();
        ActiveChanged?.Invoke(fresh);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => fresh.Focus(), Avalonia.Threading.DispatcherPriority.Input);
        return fresh;
    }

    private static void Place(Control c, Grid g, bool sideBySide, int index)
    {
        if (sideBySide) Grid.SetColumn(c, index); else Grid.SetRow(c, index);
        g.Children.Add(c);
    }

    /// <summary>Puts <paramref name="replacement"/> where <paramref name="old"/> is in the layout (and takes it out of its old parent).</summary>
    private void Replace(Control old, Control replacement)
    {
        if (old.Parent is Grid parent)
        {
            var row = Grid.GetRow(old);
            var col = Grid.GetColumn(old);
            var index = parent.Children.IndexOf(old);
            parent.Children.RemoveAt(index);
            Grid.SetRow(replacement, row);
            Grid.SetColumn(replacement, col);
            parent.Children.Insert(index, replacement);
        }
        else if (ReferenceEquals(Child, old))
        {
            Child = null;
            Child = replacement;
        }
    }

    public void CloseAll()
    {
        foreach (var pane in _owned) pane.CloseSession();
        _owned.Clear();
        Child = null;
    }

    public void ClosePane(TerminalControl pane)
    {
        if (!_owned.Remove(pane)) return;
        Unzoom();
        pane.CloseSession();
        if (_owned.Count == 0)
        {
            Child = null;
            Emptied?.Invoke();
            return;
        }
        var parent = (Grid)pane.Parent!;
        var sibling = parent.Children.OfType<Control>().First(c => c != pane && c is not GridSplitter);
        parent.Children.Clear();
        Replace(parent, sibling);

        if (_active == pane)
        {
            _active = Collect(sibling).First();
            ActiveChanged?.Invoke(_active);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _active.Focus(), Avalonia.Threading.DispatcherPriority.Input);
        }
        UpdateDimming();
    }

    // ---- zoom ----

    private readonly List<(Grid Grid, string? Columns, string? Rows, List<Control> Hidden, Control Node, int Column, int Row)> _zoomUndo = [];

    public bool IsZoomed => _zoomUndo.Count > 0;

    /// <summary>Makes the active pane fill the tab, or puts the layout back.</summary>
    public void ToggleZoom()
    {
        if (IsZoomed) { Unzoom(); return; }
        if (!HasSplits) return;
        Control node = _active;
        while (node.Parent is Grid grid)
        {
            var hidden = grid.Children.OfType<Control>().Where(c => c != node && c.IsVisible).ToList();
            _zoomUndo.Add((grid, grid.ColumnDefinitions.Count > 0 ? grid.ColumnDefinitions.ToString() : null,
                           grid.RowDefinitions.Count > 0 ? grid.RowDefinitions.ToString() : null, hidden,
                           node, Grid.GetColumn(node), Grid.GetRow(node)));
            foreach (var c in hidden) c.IsVisible = false;
            grid.ColumnDefinitions = new ColumnDefinitions("*");
            grid.RowDefinitions = new RowDefinitions("*");
            Grid.SetColumn(node, 0);
            Grid.SetRow(node, 0);
            node = grid;
        }
        foreach (var t in Terminals) t.Dimmed = false;
        _active.Focus();
    }

    public void Unzoom()
    {
        if (!IsZoomed) return;
        foreach (var (grid, columns, rows, hidden, node, column, row) in _zoomUndo)
        {
            Grid.SetColumn(node, column);
            Grid.SetRow(node, row);
            foreach (var c in hidden) c.IsVisible = true;
            grid.ColumnDefinitions = columns is null ? new ColumnDefinitions() : ColumnDefinitions.Parse(columns);
            grid.RowDefinitions = rows is null ? new RowDefinitions() : RowDefinitions.Parse(rows);
        }
        _zoomUndo.Clear();
        UpdateDimming();
    }

    /// <summary>Moves focus to the nearest pane in the given direction (dx/dy are -1, 0 or 1).</summary>
    public void FocusNeighbor(int dx, int dy)
    {
        var from = Center(_active);
        TerminalControl? best = null;
        var bestScore = double.MaxValue;
        foreach (var t in Terminals.Where(t => t != _active))
        {
            var c = Center(t);
            var ahead = (c.X - from.X) * dx + (c.Y - from.Y) * dy;     // distance in the wanted direction
            if (ahead <= 1) continue;
            var across = Math.Abs((c.X - from.X) * dy) + Math.Abs((c.Y - from.Y) * dx);
            var score = ahead + across * 2;
            if (score < bestScore) { best = t; bestScore = score; }
        }
        best?.Focus();
    }

    private Point Center(Control c) =>
        c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), this) ?? default;
}
