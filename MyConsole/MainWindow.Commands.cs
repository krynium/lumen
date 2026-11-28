using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;

namespace MyConsole;

public partial class MainWindow
{
    internal sealed record WindowCommand(string Title, string Group, KeyGesture? Windows, KeyGesture? Mac,
        Action<MainWindow> Action, Func<MainWindow, bool>? Available = null)
    {
        public bool CanRun(MainWindow window) => Available?.Invoke(window) ?? true;
        public void Run(MainWindow window) { if (CanRun(window)) Action(window); }
        public string Shortcut(bool mac)
        {
            if ((mac ? Mac : Windows) is not { } gesture) return "";
            var keys = new List<string>();
            var m = gesture.KeyModifiers;
            if (m.HasFlag(KeyModifiers.Meta)) keys.Add("⌘");
            if (m.HasFlag(KeyModifiers.Control)) keys.Add(mac ? "⌃" : "Ctrl");
            if (m.HasFlag(KeyModifiers.Shift)) keys.Add(mac ? "⇧" : "Shift");
            if (m.HasFlag(KeyModifiers.Alt)) keys.Add(mac ? "⌥" : "Alt");
            keys.Add(gesture.Key switch {
                Key.OemPlus => "+", Key.OemMinus => "−", Key.OemComma => ",", Key.D0 => "0",
                Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]", _ => gesture.Key.ToString() });
            return string.Join(mac ? "" : "+", keys);
        }
    }

    internal static class Commands
    {
        private const KeyModifiers Ctrl = KeyModifiers.Control, Shift = KeyModifiers.Shift, Meta = KeyModifiers.Meta, Alt = KeyModifiers.Alt;
        private const KeyModifiers Primary = Ctrl | Shift;
        internal static readonly WindowCommand NewTab = new("New Tab", "Tabs and panes", new(Key.T, Primary), new(Key.T, Meta),
            w => w.NewTab());
        internal static readonly WindowCommand ChooseProfile = new("Choose Profile…", "Tabs and panes", new(Key.O, Primary), new(Key.O, Meta),
            w => w.OpenLauncher());
        internal static readonly WindowCommand Close = new("Close Pane or Tab", "Tabs and panes", new(Key.W, Primary), new(Key.W, Meta),
            w => w.CloseActive(), w => w._active is not null);
        internal static readonly WindowCommand Reopen = new("Reopen Closed Tab", "Tabs and panes", new(Key.T, Primary | Alt), new(Key.T, Meta | Shift),
            w => w.ReopenClosedTab(), w => w._closedTabs.Count > 0);
        internal static readonly WindowCommand SplitRight = new("Split Pane Right", "Tabs and panes", new(Key.D, Primary), new(Key.D, Meta),
            w => w.SplitActive(true), w => w.ActiveTerminal is not null);
        internal static readonly WindowCommand SplitDown = new("Split Pane Down", "Tabs and panes", new(Key.E, Primary), new(Key.D, Meta | Shift),
            w => w.SplitActive(false), w => w.ActiveTerminal is not null);
        internal static readonly WindowCommand ZoomPane = new("Zoom Pane", "Tabs and panes", new(Key.Enter, Primary), new(Key.Enter, Meta | Shift),
            w => w._active?.Panes?.ToggleZoom(), w => w._active?.Panes?.HasSplits == true);
        internal static readonly WindowCommand FocusLeft = new("Focus Pane Left", "Tabs and panes", new(Key.Left, Alt), new(Key.Left, Meta | Alt),
            w => w.FocusPane(-1, 0), w => w._active?.Panes?.HasSplits == true);
        internal static readonly WindowCommand FocusRight = new("Focus Pane Right", "Tabs and panes", new(Key.Right, Alt), new(Key.Right, Meta | Alt),
            w => w.FocusPane(1, 0), w => w._active?.Panes?.HasSplits == true);
        internal static readonly WindowCommand FocusUp = new("Focus Pane Up", "Tabs and panes", new(Key.Up, Alt), new(Key.Up, Meta | Alt),
            w => w.FocusPane(0, -1), w => w._active?.Panes?.HasSplits == true);
        internal static readonly WindowCommand FocusDown = new("Focus Pane Down", "Tabs and panes", new(Key.Down, Alt), new(Key.Down, Meta | Alt),
            w => w.FocusPane(0, 1), w => w._active?.Panes?.HasSplits == true);
        internal static readonly WindowCommand NextTab = new("Next Tab", "Tabs and panes", new(Key.Tab, Ctrl), new(Key.OemCloseBrackets, Meta | Shift),
            w => w.SwitchBy(1), w => w._tabs.Count > 1);
        internal static readonly WindowCommand PreviousTab = new("Previous Tab", "Tabs and panes", new(Key.Tab, Ctrl | Shift), new(Key.OemOpenBrackets, Meta | Shift),
            w => w.SwitchBy(-1), w => w._tabs.Count > 1);
        internal static readonly WindowCommand Find = new("Find…", "Terminal", new(Key.F, Primary), new(Key.F, Meta),
            w => w.OpenFind(), w => w.ActiveTerminal is not null);
        internal static readonly WindowCommand Clear = new("Clear Screen and History", "Terminal", new(Key.K, Primary), new(Key.K, Meta),
            w => w.ActiveTerminal?.ClearScreenAndHistory(), w => w.ActiveTerminal is not null);
        internal static readonly WindowCommand ZoomIn = new("Zoom In", "Terminal", new(Key.OemPlus, Ctrl), new(Key.OemPlus, Meta),
            w => w.ActiveTerminal?.Zoom(1));
        internal static readonly WindowCommand ZoomOut = new("Zoom Out", "Terminal", new(Key.OemMinus, Ctrl), new(Key.OemMinus, Meta),
            w => w.ActiveTerminal?.Zoom(-1));
        internal static readonly WindowCommand ZoomReset = new("Actual Size", "Terminal", new(Key.D0, Ctrl), new(Key.D0, Meta),
            w => w.ActiveTerminal?.ResetZoom());
        internal static readonly WindowCommand Palette = new("Command Palette…", "Application", new(Key.P, Primary), new(Key.P, Meta | Shift),
            w => w.OpenPalette());
        internal static readonly WindowCommand Settings = new("Settings", "Application", new(Key.OemComma, Ctrl), new(Key.OemComma, Meta),
            w => w.OpenSettings());
        internal static readonly WindowCommand Fullscreen = new("Toggle Full Screen", "Application", new(Key.F11, KeyModifiers.None), new(Key.F, Meta | Ctrl),
            w => w.ToggleFullScreen());
        internal static readonly WindowCommand Reload = new("Reload Profiles", "Application", null, null,
            w => w._store.ReloadNow());
        internal static readonly WindowCommand Timing = new("Toggle Frame Timing", "Application", null, null,
            w => w.ToggleFrameTiming());
        internal static readonly WindowCommand[] All =
        [
            NewTab, ChooseProfile, Close, Reopen, SplitRight, SplitDown, ZoomPane, FocusLeft, FocusRight, FocusUp, FocusDown,
            NextTab, PreviousTab, Find, Clear, ZoomIn, ZoomOut, ZoomReset, Palette, Settings, Fullscreen, Reload, Timing
        ];
    }

    private NativeMenuItem MenuCommand(WindowCommand command, bool gesture = true)
    {
        var item = new NativeMenuItem(command.Title) { Gesture = gesture ? command.Mac : null, IsEnabled = command.CanRun(this) };
        item.Click += (_, _) => command.Run(this);
        return item;
    }

    private NativeMenu CommandMenu(params WindowCommand?[] commands)
    {
        var menu = new NativeMenu();
        var items = new List<(NativeMenuItem Item, WindowCommand Command)>();
        foreach (var command in commands)
        {
            if (command is null) { menu.Items.Add(new NativeMenuItemSeparator()); continue; }
            var item = MenuCommand(command);
            items.Add((item, command));
            menu.Items.Add(item);
        }
        void Refresh() { foreach (var (item, command) in items) item.IsEnabled = command.CanRun(this); }
        menu.NeedsUpdate += (_, _) => Refresh();
        _refreshMenuState += Refresh;
        return menu;
    }
}
