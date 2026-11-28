using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace MyConsole;

/// <summary>One entry in the command palette: a title, a right-aligned hint (shortcut or category) and what it does.</summary>
public sealed record PaletteItem(string Title, string Hint, Action Run, bool Enabled = true, string? SearchText = null);

/// <summary>A floating search box over a list of actions. Also doubles as a one-line prompt (<see cref="Ask"/>).</summary>
public sealed class CommandPalette : Grid
{
    private readonly TextBox _search = new() { FontSize = 14, Padding = new Thickness(10, 8) };
    private readonly ListBox _list = new() { MaxHeight = 360, Background = Brushes.Transparent };
    private readonly TextBlock _hint = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#808080")), Margin = new Thickness(4, 0, 0, 0) };
    private IReadOnlyList<PaletteItem> _items = [];
    private Action<string>? _onAnswer;

    /// <summary>Raised after the palette closes, so the window can give focus back to the terminal.</summary>
    public event Action? Closed;

    public CommandPalette()
    {
        IsVisible = false;
        var backdrop = new Border { Background = new SolidColorBrush(Color.Parse("#99000000")) };
        backdrop.PointerPressed += (_, _) => Close();
        Children.Add(backdrop);

        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<PaletteItem>((item, _) => Row(item), supportsRecycling: false);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        Grid.SetRow(_list, 1);
        Grid.SetRow(_hint, 2);
        layout.Children.Add(_search);
        layout.Children.Add(_list);
        layout.Children.Add(_hint);
        Children.Add(new Border
        {
            MaxWidth = 560, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 48, 12, 12), Padding = new Thickness(10),
            Background = new SolidColorBrush(Color.Parse("#252526")), BorderBrush = new SolidColorBrush(Color.Parse("#3C3C3C")),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), BoxShadow = BoxShadows.Parse("0 16 48 0 #B0000000"),
            Child = layout,
        });

        _search.TextChanged += (_, _) => Refresh();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _list.PointerReleased += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is PaletteItem item) Run(item);
        };
    }

    private static Control Row(PaletteItem? item)
    {
        var row = new DockPanel { Margin = new Thickness(4, 2) };
        if (item is null) return row;
        row.Opacity = item.Enabled ? 1 : 0.5;
        var hint = new TextBlock { Text = item.Hint, MaxWidth = 152, Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11.5, Foreground = new SolidColorBrush(Color.Parse("#808080")), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(hint, Dock.Right);
        row.Children.Add(hint);
        ToolTip.SetTip(row, string.IsNullOrEmpty(item.Hint) ? item.Title : $"{item.Title}\n{item.Hint}");
        row.Children.Add(new TextBlock { Text = item.Title, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    public void Open(IReadOnlyList<PaletteItem> items, string watermark = "Type a command…")
    {
        _items = items;
        _onAnswer = null;
        _search.PlaceholderText = watermark;
        _search.Text = "";
        _hint.Text = "↑ ↓ to move   ·   Enter to run   ·   Esc to close";
        _list.IsVisible = true;
        Refresh();
        Show();
    }

    /// <summary>Shows a single text prompt; Enter passes the (non-empty) text to <paramref name="done"/>.</summary>
    public void Ask(string prompt, Action<string> done, string initial = "")
    {
        _items = [];
        _onAnswer = done;
        _search.PlaceholderText = prompt;
        _search.Text = initial;
        _hint.Text = "Enter to confirm   ·   Esc to cancel";
        _list.IsVisible = false;
        Show();
    }

    internal void Append(IReadOnlyList<PaletteItem> initial, IEnumerable<PaletteItem> extra)
    {
        if (!IsVisible || !ReferenceEquals(_items, initial) || _onAnswer is not null) return;
        var selected = _list.SelectedItem;
        _items = initial.Concat(extra).ToList();
        Refresh();
        if (selected is not null && _list.Items.Contains(selected)) _list.SelectedItem = selected;
    }

    private void Show()
    {
        IsVisible = true;
        Dispatcher.UIThread.Post(() => { _search.Focus(); _search.CaretIndex = _search.Text?.Length ?? 0; }, DispatcherPriority.Input);
    }

    public void Close()
    {
        if (!IsVisible) return;
        IsVisible = false;
        Closed?.Invoke();
    }

    private void Refresh()
    {
        if (_onAnswer is not null) return;
        var shown = PaletteFilter.Apply(_items, _search.Text);
        _list.ItemsSource = shown;
        _list.SelectedIndex = shown.Count > 0 ? 0 : -1;
        _hint.Text = shown.Count == 0 ? "No matching commands · Esc to close" : "↑ ↓ to move   ·   Enter to run   ·   Esc to close";
    }

    private void Run(PaletteItem item)
    {
        if (!item.Enabled) return;
        Close();
        item.Run();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); e.Handled = true; break;
            case Key.Down when _onAnswer is null: Move(1); e.Handled = true; break;
            case Key.Up when _onAnswer is null: Move(-1); e.Handled = true; break;
            case Key.Enter:
                e.Handled = true;
                if (_onAnswer is { } done)
                {
                    var text = (_search.Text ?? "").Trim();
                    if (text.Length == 0) return;
                    Close();
                    done(text);
                }
                else if (_list.SelectedItem is PaletteItem item) Run(item);
                break;
        }
    }

    private void Move(int delta)
    {
        var count = (_list.ItemsSource as IReadOnlyCollection<PaletteItem>)?.Count ?? 0;
        if (count == 0) return;
        _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + delta, 0, count - 1);
        _list.ScrollIntoView(_list.SelectedIndex);
    }
}
