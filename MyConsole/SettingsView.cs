using Avalonia.Input.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Styling;
using Avalonia.Input;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MyConsole.Media;
using MyConsole.Profiles;

namespace MyConsole;

/// <summary>
/// The settings page: a profile list on the left, an editor with a live preview on the right.
/// Edits are applied to the preview immediately and saved to profiles.json shortly after.
/// </summary>
public sealed class SettingsView : UserControl
{
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#8A8A8A"));
    private static readonly IBrush Bad = new SolidColorBrush(Color.Parse("#F14C4C"));

    private readonly ProfileStore _store;
    private readonly List<Profile> _profiles = [];
    private string _defaultName = "";
    private int _index = -1;
    private bool _loading;
    private bool _dirty;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private readonly ComboBox _list = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 34, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.Parse("#1C1C1E")), BorderBrush = new SolidColorBrush(Color.Parse("#3A3A3E")) };
    private readonly Button _delete = new() { Content = "Delete" };
    private readonly Button _makeDefault = new() { Content = "Make default" };
    private readonly Button _up = new() { Content = "↑", Width = 38 };
    private readonly Button _down = new() { Content = "↓", Width = 38 };
    private readonly TextBlock _status = new() { FontSize = 11.5, Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    private readonly Border _editor = new();

    private readonly TextBox _name = new() { MinHeight = 30 };
    private readonly TextBox _command = new() { MinHeight = 30 };
    private readonly TextBox _args = new() { AcceptsReturn = true, MinHeight = 34, MaxHeight = 90, PlaceholderText = "one argument per line" };
    private readonly TextBox _cwd = new() { MinHeight = 30, PlaceholderText = "home folder" };
    private readonly ColorField _accent = new(Color.Parse(Profile.DefaultAccent));
    private readonly AutoCompleteBox _font = new() { MinHeight = 30, MinWidth = 260, PlaceholderText = OperatingSystem.IsWindows() ? "Default (Cascadia Mono / Consolas)" : "Default terminal font", FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 0 };
    private readonly NumericUpDown _size = new() { HorizontalAlignment = HorizontalAlignment.Left, Minimum = (decimal)Profile.MinFontSize, Maximum = (decimal)Profile.MaxFontSize, Increment = 1, FormatString = "0.#", Width = 130 };
    private readonly ToggleSwitch _boldIntenseText = Switch(true);
    private readonly ColorField _fg = new(TerminalPalette.DefaultForeground);
    private readonly ColorField _bg = new(TerminalPalette.DefaultBackground);
    private readonly ColorField _cursor = new(Colors.White);
    private readonly ComboBox _effect = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Slider _glow = new() { Minimum = 0, Maximum = 100, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly MediaField _image = new("Choose a background image", "Images", ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp"]);
    private readonly MediaField _video = new("Choose a background video", "Videos", ["*.mp4", "*.m4v", "*.mov"]);

    /// <summary>Raised after the profile list has been written to disk.</summary>
    public event Action? Saved;

    /// <summary>Raised by the close button; the window hides the panel.</summary>
    public event Action? CloseRequested;

    /// <summary>Shows the named profile (used when you switch tabs while the panel is open).</summary>
    public void SelectProfile(string name)
    {
        var i = _profiles.FindIndex(p => Same(p.Name, name));
        if (i < 0 || i == _index) return;
        _loading = true;
        try { _list.SelectedIndex = i; }
        finally { _loading = false; }
        Select(i);
    }

    private readonly AppSettings _app;

    public SettingsView(ProfileStore store, AppSettings app)
    {
        _store = store;
        _app = app;
        ApplyStyles();
        Content = Build();
        Reload();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Flush(); };
        DetachedFromVisualTree += (_, _) => Flush();
    }

    // ---- loading / external changes ----

    /// <summary>Re-reads the profile list from the store (used when profiles.json changes on disk).</summary>
    public void Reload()
    {
        if (_dirty) return;                          // never overwrite edits that have not been saved yet
        var selectedName = _index >= 0 && _index < _profiles.Count ? _profiles[_index].Name : null;
        _profiles.Clear();
        _profiles.AddRange(_store.Current.Profiles);
        _defaultName = _store.Current.Default.Name;
        var i = selectedName is null ? 0 : _profiles.FindIndex(p => Same(p.Name, selectedName));
        RefreshList(Math.Max(0, i));
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---- layout ----

    private void ApplyStyles()
    {
        static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
        // inputs: dark fill, soft border, rounded
        foreach (var type in new[] { typeof(TextBox), typeof(NumericUpDown), typeof(AutoCompleteBox) })
        {
            var selector = type == typeof(TextBox) ? (Func<Selector?, Selector>)(x => x.OfType<TextBox>()) : type == typeof(NumericUpDown) ? x => x.OfType<NumericUpDown>() : x => x.OfType<AutoCompleteBox>();
            Styles.Add(new Style(x => selector(x))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, B("#1C1C1E")), new Setter(BorderBrushProperty, B("#3A3A3E")),
                    new Setter(BorderThicknessProperty, new Thickness(1)), new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(8)),
                    new Setter(MinHeightProperty, 34.0),
                },
            });
        }
        // buttons: flat tiles
        Styles.Add(new Style(x => x.OfType<Button>())
        {
            Setters =
            {
                new Setter(BackgroundProperty, B("#303034")), new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(8)), new Setter(PaddingProperty, new Thickness(14, 7)),
            },
        });
        Styles.Add(new Style(x => x.OfType<Button>().Class(":pointerover").Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, B("#3A3A3F")) },
        });
        // list selection: a soft pill instead of Fluent's saturated blue
        Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(9)), new Setter(MarginProperty, new Thickness(0, 1)) },
        });
        foreach (var state in new[] { ":selected", ":selected:pointerover", ":selected:focus" })
            Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(state).Template().OfType<ContentPresenter>())
            {
                Setters = { new Setter(ContentPresenter.BackgroundProperty, B("#35353A")), new Setter(ContentPresenter.ForegroundProperty, Brushes.White) },
            });
        Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":pointerover").Not(y => y.Class(":selected")).Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, B("#2B2B2F")) },
        });
    }

    private readonly WrapPanel _themeGallery = new();
    private ListBox? _rail;
    private static readonly IBrush CardBrush = new SolidColorBrush(Color.Parse("#262628"));
    private static readonly IBrush CardBorder = new SolidColorBrush(Color.Parse("#343437"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#5B9DFF"));

    private Control Build()
    {
        var fonts = Avalonia.Media.FontManager.Current.SystemFonts.Select(f => f.Name).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        _font.ItemsSource = fonts;

        var pages = new (string Title, Control Page)[]
        {
            ("Profiles", BuildProfilesPage()),
            ("General", BuildGeneralPage()),
            ("Shortcuts", BuildShortcutsPage()),
            ("About", BuildAboutPage()),
        };

        var rail = _rail = new ListBox
        {
            Background = Brushes.Transparent, ItemsSource = pages.Select(x => x.Title).ToList(), SelectedIndex = 0,
            ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 }),
        };
        StyleTabs(rail, 13.5, new Thickness(12, 8));
        var content = new Panel();
        foreach (var (_, page) in pages) content.Children.Add(page);
        void Show(int i) { for (var k = 0; k < pages.Length; k++) pages[k].Page.IsVisible = k == i; }
        rail.SelectionChanged += (_, _) => Show(Math.Max(0, rail.SelectedIndex));
        Show(0);

        Wire();

        var close = new Button { Content = "✕", Background = Brushes.Transparent, Foreground = Muted, Padding = new Thickness(8, 4), FontSize = 13 };
        ToolTip.SetTip(close, "Close (Esc)");
        close.Click += (_, _) => CloseRequested?.Invoke();
        var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        titleRow.Children.Add(new TextBlock { Text = "Settings", FontSize = 17, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(close, 1);
        titleRow.Children.Add(close);
        var head = new StackPanel
        {
            Margin = new Thickness(16, 14, 16, 0),
            Children =
            {
                titleRow,
                rail,
                new Border { Height = 1, Background = CardBorder, Margin = new Thickness(0, -1, 0, 0) },
            },
        };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        content.Margin = new Thickness(16, 14, 8, 0);
        root.Children.Add(content);
        return root;
    }

    /// <summary>Text tabs with an accent underline on the selected one.</summary>
    private static void StyleTabs(ListBox box, double fontSize, Thickness padding)
    {
        box.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(PaddingProperty, padding), new Setter(FontSizeProperty, fontSize), new Setter(MarginProperty, new Thickness(0)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0)), new Setter(ForegroundProperty, Muted),
            },
        });
        foreach (var state in new[] { ":selected", ":selected:pointerover", ":selected:focus" })
            box.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(state).Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent), new Setter(ContentPresenter.ForegroundProperty, Brushes.White),
                    new Setter(ContentPresenter.BorderBrushProperty, Accent), new Setter(ContentPresenter.BorderThicknessProperty, new Thickness(0, 0, 0, 2)),
                },
            });
    }

    // ---- building blocks ----

    private static Border Card(string title, string? subtitle, params Control[] children)
    {
        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeight.SemiBold },
                subtitle is null ? new Panel() : new TextBlock { Text = subtitle, FontSize = 12, Foreground = Muted, TextWrapping = TextWrapping.Wrap },
            },
        });
        foreach (var c in children) stack.Children.Add(c);
        return new Border
        {
            Background = CardBrush, BorderBrush = CardBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 16), Child = stack,
        };
    }

    /// <summary>A label with a description on the left and a control (usually a switch) on the right.</summary>
    private static Control SettingRow(string title, string? description, Control control)
    {
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 13.5 });
        if (description is not null) text.Children.Add(new TextBlock { Text = description, FontSize = 11.5, Foreground = Muted, TextWrapping = TextWrapping.Wrap });
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(text);
        grid.Children.Add(control);
        return grid;
    }

    private static ScrollViewer Scroll(Control content) => new()
    {
        Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
    };

    private static ToggleSwitch Switch(bool on) => new() { IsChecked = on, OnContent = "", OffContent = "", MinWidth = 0 };

    // ---- pages ----

    private readonly ListBox _sub = new() { Background = Brushes.Transparent };

    private Control BuildProfilesPage()
    {
        var add = new Button { Content = "＋ New", Background = Accent, Foreground = Brushes.White };
        var duplicate = new Button { Content = "Duplicate" };
        _delete.Foreground = Bad;
        foreach (var b in new[] { add, duplicate, _makeDefault, _up, _down, _delete })
        {
            b.Padding = new Thickness(10, 5); b.FontSize = 12; b.MinHeight = 0;
        }
        _up.Width = double.NaN; _down.Width = double.NaN; _up.MinWidth = 32; _down.MinWidth = 32;
        _up.Content = "↑"; _down.Content = "↓";
        ToolTip.SetTip(_up, "Move up"); ToolTip.SetTip(_down, "Move down");

        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Profile>((p, _) => BuildListRow(p), supportsRecycling: false);
        _list.SelectionChanged += (_, _) => { if (!_loading && _list.SelectedIndex >= 0) Select(_list.SelectedIndex); };
        add.Click += (_, _) => AddProfile(duplicateOf: null);
        duplicate.Click += (_, _) => { if (_index >= 0) AddProfile(_profiles[_index]); };
        _delete.Click += (_, _) => DeleteProfile();
        _makeDefault.Click += (_, _) => { if (_index >= 0) { _defaultName = _profiles[_index].Name; RefreshList(_index); QueueSave(); } };
        _up.Click += (_, _) => Move(-1);
        _down.Click += (_, _) => Move(1);

        // ---- top: which profile, and what you can do with it (the real terminal is the preview) ----
        var pickRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 10) };
        pickRow.Children.Add(_list);
        Grid.SetColumn(add, 1);
        pickRow.Children.Add(add);
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var b in new Control[] { _makeDefault, duplicate, _up, _down, _delete }) { b.Margin = new Thickness(0, 0, 6, 6); tools.Children.Add(b); }
        _status.Margin = new Thickness(2, 0, 0, 6);
        _status.IsVisible = false;

        // ---- themes: a gallery of little swatches ----
        foreach (var theme in Themes.All) _themeGallery.Children.Add(ThemeTile(theme));

        var shell = Card("Shell", "What runs when you open a tab with this profile.",
            new UniformGrid { Columns = 2, ColumnSpacing = 16, Children = { Row("Name", _name), Row("Tab color", _accent) } },
            Row("Command", _command, "The program to run, e.g. /bin/zsh or pwsh"),
            new UniformGrid { Columns = 2, ColumnSpacing = 16, Children =
            {
                Row("Arguments", _args, "One per line."),
                Row("Start folder", _cwd, "Empty means your home folder. ~ is allowed."),
            } });
        var theming = Card("Color theme", "Sets text, background and cursor colors and the 16 terminal colors.", _themeGallery);
        var text = Card("Text", "Colors below override the theme when you set them.",
            Row("Font", _font, "Type a name or pick one. Several names separated by commas work as fallbacks."),
            new UniformGrid { Columns = 2, RowSpacing = 14, ColumnSpacing = 16, Children =
            {
                Row("Size", new StackPanel { Children = { _size } }),
                Row("Text", _fg),
                Row("Background", _bg),
                Row("Cursor", _cursor),
                Row("Bold for intense text", _boldIntenseText),
            } });
        var effects = Card("Effect", "A visual effect around the text. It works with any theme; a theme can suggest one.",
            new UniformGrid { Columns = 2, ColumnSpacing = 16, Children = { Row("Effect", _effect), Row("Strength", _glow) } });
        var media = Card("Background", VideoPlayer.IsSupported
                ? "A picture or a muted, looping video behind the text. Video pauses while its tab is hidden."
                : "Background video is only available on macOS for now.",
            new TextBlock { Text = "Picture", Foreground = Muted, FontSize = 12 }, _image,
            new TextBlock { Text = "Video", Foreground = Muted, FontSize = 12 }, _video);

        Control Pane(params Control[] cards)
        {
            var stack = new StackPanel { Spacing = 14, Margin = new Thickness(0, 0, 8, 28) };
            foreach (var c in cards) stack.Children.Add(c);
            return Scroll(stack);
        }
        var panes = new[] { Pane(shell), Pane(theming, effects, text), Pane(media) };
        var subPanel = new Panel();
        foreach (var p in panes) subPanel.Children.Add(p);
        void ShowSub(int i) { for (var k = 0; k < panes.Length; k++) panes[k].IsVisible = k == i; }
        _sub.ItemsSource = new[] { "Shell", "Appearance", "Background" };
        _sub.ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 });
        StyleTabs(_sub, 13.0, new Thickness(12, 7));
        _sub.SelectedIndex = 0;
        _sub.SelectionChanged += (_, _) => ShowSub(Math.Max(0, _sub.SelectedIndex));
        ShowSub(0);
        _sub.Margin = new Thickness(0, 6, 0, 12);

        var editor = new DockPanel();
        DockPanel.SetDock(_sub, Dock.Top);
        editor.Children.Add(_sub);
        editor.Children.Add(subPanel);
        _editor.Child = editor;

        var page = new DockPanel();
        foreach (var (c, d) in new (Control, Dock)[] { (pickRow, Dock.Top), (tools, Dock.Top), (_status, Dock.Top) }) { DockPanel.SetDock(c, d); page.Children.Add(c); }
        page.Children.Add(_editor);
        return page;
    }

    private Control ThemeTile(TerminalTheme theme)
    {
        var bg = Color.Parse(theme.Background);
        var fg = Color.Parse(theme.Foreground);
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var i in new[] { 1, 2, 3, 4, 5, 6 })
            swatches.Children.Add(new Border { Width = 11, Height = 5, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(theme.AnsiColors[i]) });
        var tile = new Border
        {
            Width = 134, Height = 74, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(bg), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Tag = theme.Name,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "Aa  ~/code $", FontFamily = new FontFamily("Menlo, Consolas, monospace"), FontSize = 11, Foreground = new SolidColorBrush(fg) },
                    swatches,
                    new TextBlock { Text = theme.Name, FontSize = 11, Margin = new Thickness(0, 6, 0, 0), Foreground = new SolidColorBrush(fg), Opacity = 0.85, TextTrimming = TextTrimming.CharacterEllipsis },
                },
            },
        };
        tile.PointerReleased += (_, _) => ApplyTheme(theme);
        return tile;
    }

    private void ApplyTheme(TerminalTheme theme)
    {
        if (_index < 0) return;
        Edit(p => p with { Theme = theme.Name, Effect = null, EffectStrength = null, Foreground = theme.Foreground, Background = theme.Background, CursorColor = theme.Cursor });
        _loading = true;
        try { _fg.SetValue(theme.Foreground); _bg.SetValue(theme.Background); _cursor.SetValue(theme.Cursor); ShowEffect(null, null, theme.Name); }
        finally { _loading = false; }
        HighlightTheme();
    }

    private void HighlightTheme()
    {
        var current = _index >= 0 && _index < _profiles.Count ? _profiles[_index].Theme : null;
        foreach (var tile in _themeGallery.Children.OfType<Border>())
            tile.BorderBrush = string.Equals(tile.Tag as string, current, StringComparison.OrdinalIgnoreCase) ? Accent : Brushes.Transparent;
    }

    private Control BuildGeneralPage()
    {
        var notify = Switch(_app.Notifications);
        var preview = Switch(_app.NotificationPreview);
        var confirm = Switch(_app.ConfirmMultilinePaste);
        var restore = Switch(_app.RestoreSession);
        var padding = new NumericUpDown { Minimum = 0, Maximum = 40, Increment = 1, FormatString = "0", Width = 120, Value = _app.TerminalPadding };
        var after = new NumericUpDown { Minimum = 0, Maximum = 600, Increment = 1, FormatString = "0", Width = 120, Value = _app.NotifyAfterSeconds };
        void SaveApp()
        {
            _app.Notifications = notify.IsChecked == true;
            _app.NotificationPreview = preview.IsChecked == true;
            _app.ConfirmMultilinePaste = confirm.IsChecked == true;
            _app.RestoreSession = restore.IsChecked == true;
            _app.NotifyAfterSeconds = (int)(after.Value ?? 8);
            _app.TerminalPadding = (int)(padding.Value ?? 8);
            TerminalControl.Padding = _app.TerminalPadding;
            _app.Save(_store.FilePath);
        }
        notify.IsCheckedChanged += (_, _) => SaveApp();
        preview.IsCheckedChanged += (_, _) => SaveApp();
        confirm.IsCheckedChanged += (_, _) => SaveApp();
        restore.IsCheckedChanged += (_, _) => SaveApp();
        after.ValueChanged += (_, _) => SaveApp();
        padding.ValueChanged += (_, _) =>
        {
            SaveApp();
            if (this.VisualRoot is Window w)
                foreach (var t in w.GetVisualDescendants().OfType<TerminalControl>()) { t.InvalidateMeasure(); t.InvalidateArrange(); t.InvalidateVisual(); }
        };

        var page = new StackPanel { Spacing = 14, Margin = new Thickness(0, 0, 8, 28) };
        page.Children.Add(Card("Attention", "For when an AI agent or a long command runs in a tab you are not looking at.",
            SettingRow("Notify me", "When a background tab finishes or is waiting for an answer.", notify),
            SettingRow("Show the last lines of output", "Put the end of the tab's output in the notification, so you can tell whether it succeeded or is asking something. Turn off if the output may be private.", preview),
            SettingRow("Report “finished” after", "Only commands that ran at least this many seconds trigger a notification.", after)));
        page.Children.Add(Card("Terminal", null,
            SettingRow("Text padding", "Space between the text and the edge of the pane, in pixels.", padding),
            SettingRow("Confirm multi-line paste", "Ask first when pasting several lines into a shell that cannot tell a paste from typing.", confirm)));
        page.Children.Add(Card("Startup", null,
            SettingRow("Reopen my tabs", "Bring back the tabs and folders from last time when the app starts.", restore)));
        return Scroll(page);
    }

    private static Control BuildShortcutsPage()
    {
        var mac = OperatingSystem.IsMacOS();
        (string Action, string Mac, string Other)[] keys =
        [
            ("Command palette", "⌘⇧P", "Ctrl+Shift+P"),
            ("New tab", "⌘T", "Ctrl+Shift+T"),
            ("Choose profile", "⌘O", "Ctrl+Shift+O"),
            ("Close pane or tab", "⌘W", "Ctrl+Shift+W"),
            ("Reopen closed tab", "⌘⇧T", "Ctrl+Shift+Alt+T"),
            ("Split right / down", "⌘D / ⌘⇧D", "Ctrl+Shift+D / E"),
            ("Zoom the current pane", "⌘⇧Enter", "Ctrl+Shift+Enter"),
            ("Move between panes", "⌘⌥ + arrows", "—"),
            ("Find", "⌘F", "Ctrl+Shift+F"),
            ("Previous / next prompt", "⌘↑ / ⌘↓", "Ctrl+Shift+↑ / ↓"),
            ("Clear screen and history", "⌘K", "Ctrl+Shift+K"),
            ("Zoom text", "⌘+ / ⌘− / ⌘0", "Ctrl+ + / − / 0"),
            ("Open link or file", "⌘-click", "Ctrl+click"),
            ("Settings", "⌘,", "Ctrl+,"),
        ];
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowSpacing = 10 };
        for (var i = 0; i < keys.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = keys[i].Action };
            var key = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#333337")), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4),
                Child = new TextBlock { Text = mac ? keys[i].Mac : keys[i].Other, FontFamily = new FontFamily("Menlo, Consolas, monospace"), FontSize = 12 },
            };
            key.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(label, i); Grid.SetRow(key, i); Grid.SetColumn(key, 1);
            grid.Children.Add(label); grid.Children.Add(key);
        }
        var page = new StackPanel { Spacing = 14, Margin = new Thickness(0, 0, 8, 28) };
        page.Children.Add(Card("Keyboard", "Everything is also in the command palette.", grid));
        return Scroll(page);
    }

    private Control BuildAboutPage()
    {
        var dir = System.IO.Path.GetDirectoryName(_store.FilePath) ?? "";
        var open = new Button { Content = "Show config folder" };
        open.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : OperatingSystem.IsWindows() ? "explorer" : "xdg-open", dir) { UseShellExecute = false }); }
            catch (Exception) { }
        };
        var page = new StackPanel { Spacing = 14, Margin = new Thickness(0, 0, 8, 28) };
        page.Children.Add(Card(AppInfo.Name, "A terminal built for working with AI agents: attention alerts, prompt marks, panes, workspaces and a command palette.",
            new TextBlock { Text = dir, FontFamily = new FontFamily("Menlo, Consolas, monospace"), FontSize = 11.5, Foreground = Muted, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = "profiles.json, settings.json, snippets.json, workspaces.json and session.json live here.", FontSize = 12, Foreground = Muted },
            open));
        return Scroll(page);
    }

    /// <summary>A small label above a full-width field, with an optional hint underneath.</summary>
    private static Control Row(string label, Control field, string? hint = null)
    {
        field.HorizontalAlignment = HorizontalAlignment.Stretch;
        var stack = new StackPanel { Spacing = 5 };
        stack.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Muted });
        stack.Children.Add(field);
        if (hint is not null) stack.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = Muted, TextWrapping = TextWrapping.Wrap });
        return stack;
    }

    private Control BuildListRow(Profile? p)
    {
        if (p is null) return new Panel();
        var accent = Color.TryParse(p.Accent, out var a) ? a : Color.Parse(Profile.DefaultAccent);
        var row = new DockPanel { Margin = new Thickness(2, 2) };
        var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        if (Same(p.Name, _defaultName))
        {
            var tag = new TextBlock { Text = "default", FontSize = 10.5, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(tag, Dock.Right);
            row.Children.Add(tag);
        }
        row.Children.Add(new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        return row;
    }

    // ---- list operations ----

    private void RefreshList(int select)
    {
        _loading = true;
        try
        {
            _list.ItemsSource = null;
            _list.ItemsSource = _profiles.ToList();
            _list.SelectedIndex = select;
        }
        finally { _loading = false; }
        Select(select);
    }

    /// <summary>Shows the effect a profile ends up with (own choice, or the theme's) in the picker and slider.</summary>
    private void ShowEffect(string? effect, double? strength, string? theme)
    {
        var was = _loading;
        _loading = true;
        try
        {
            var resolved = MyConsole.Rendering.RenderEffects.Resolve(new Profile("", "", [], Theme: theme, Effect: effect, EffectStrength: strength));
            _effect.SelectedIndex = effect is null ? 0 : string.Equals(effect, MyConsole.Rendering.RenderEffects.None, StringComparison.OrdinalIgnoreCase) ? 1
                : Math.Max(0, MyConsole.Rendering.RenderEffects.All.ToList().FindIndex(e => string.Equals(e.Id, effect, StringComparison.OrdinalIgnoreCase)) + 2);
            _glow.Value = (resolved?.Strength ?? 0) * 100;
            _glow.IsEnabled = resolved is not null;
        }
        finally { _loading = was; }
    }

    private void Select(int index)
    {
        if (index < 0 || index >= _profiles.Count) return;
        _index = index;
        var p = _profiles[index];
        _loading = true;
        try
        {
            _name.Text = p.Name;
            _command.Text = p.Command;
            _args.Text = string.Join("\n", p.Args);
            _cwd.Text = p.Cwd ?? "";
            _accent.SetValue(p.Accent);
            _font.Text = p.FontFamily ?? "";
            _size.Value = (decimal)p.FontSize;
            _boldIntenseText.IsChecked = p.BoldIntenseText;
            _fg.SetValue(p.Foreground);
            _bg.SetValue(p.Background);
            _cursor.SetValue(p.CursorColor);
            ShowEffect(p.Effect, p.EffectStrength, p.Theme);
            _image.SetValue(p.Image);
            _video.SetValue(p.Video);
        }
        finally { _loading = false; }
        HighlightTheme();


        _delete.IsEnabled = _profiles.Count > 1;
        _makeDefault.IsEnabled = !Same(p.Name, _defaultName);
        _up.IsEnabled = index > 0;
        _down.IsEnabled = index < _profiles.Count - 1;
        ShowStatus(null);
    }

    private void AddProfile(Profile? duplicateOf)
    {
        var basis = duplicateOf ?? _store.Current.Default;
        var name = UniqueName(duplicateOf is null ? "New Profile" : $"{duplicateOf.Name} copy");
        _profiles.Add(basis with { Name = name });
        RefreshList(_profiles.Count - 1);
        QueueSave();
    }

    private string UniqueName(string wanted)
    {
        var name = wanted;
        for (var n = 2; _profiles.Any(p => Same(p.Name, name)); n++) name = $"{wanted} {n}";
        return name;
    }

    private void DeleteProfile()
    {
        if (_index < 0 || _profiles.Count < 2) return;
        var removed = _profiles[_index];
        _profiles.RemoveAt(_index);
        if (Same(removed.Name, _defaultName)) _defaultName = _profiles[0].Name;
        RefreshList(Math.Min(_index, _profiles.Count - 1));
        QueueSave();
    }

    private void Move(int delta)
    {
        var to = _index + delta;
        if (_index < 0 || to < 0 || to >= _profiles.Count) return;
        (_profiles[_index], _profiles[to]) = (_profiles[to], _profiles[_index]);
        RefreshList(to);
        QueueSave();
    }

    // ---- editing ----

    private void Wire()
    {
        _name.TextChanged += (_, _) => Edit(p => p with { Name = (_name.Text ?? "").Trim() }, renamed: true);
        _command.TextChanged += (_, _) => Edit(p => p with { Command = (_command.Text ?? "").Trim() });
        _args.TextChanged += (_, _) => Edit(p => p with
        {
            Args = (_args.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        });
        _cwd.TextChanged += (_, _) => Edit(p => p with { Cwd = string.IsNullOrWhiteSpace(_cwd.Text) ? null : _cwd.Text.Trim() });
        _accent.ValueChanged += v => Edit(p => p with { Accent = v ?? Profile.DefaultAccent }, refreshRow: true);
        _font.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutoCompleteBox.TextProperty)
                Edit(p => p with { FontFamily = string.IsNullOrWhiteSpace(_font.Text) ? null : _font.Text.Trim() });
        };
        _boldIntenseText.IsCheckedChanged += (_, _) => Edit(p => p with { BoldIntenseText = _boldIntenseText.IsChecked == true });
        _size.ValueChanged += (_, e) =>
        {
            if (e.NewValue is { } v) Edit(p => p with { FontSize = Math.Clamp((double)v, Profile.MinFontSize, Profile.MaxFontSize) });
        };
        _fg.ValueChanged += v => Edit(p => p with { Foreground = v });
        _bg.ValueChanged += v => Edit(p => p with { Background = v });
        _effect.Items.Add("Follow the theme");
        _effect.Items.Add("None");
        foreach (var fx in MyConsole.Rendering.RenderEffects.All) _effect.Items.Add(fx.Name);
        _effect.SelectionChanged += (_, _) =>
        {
            if (_loading || _effect.SelectedIndex < 0) return;
            var id = _effect.SelectedIndex switch { 0 => null, 1 => MyConsole.Rendering.RenderEffects.None, var i => MyConsole.Rendering.RenderEffects.All[i - 2].Id };
            Edit(p => p with { Effect = id, EffectStrength = null });
            ShowEffect(id, null, _profiles[_index].Theme);
        };
        _cursor.ValueChanged += v => Edit(p => p with { CursorColor = v });
        _glow.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty && !_loading) Edit(p => p with { EffectStrength = _glow.Value / 100 });
        };
        _image.ValueChanged += v => Edit(p => p with { Image = v });
        _video.ValueChanged += v => Edit(p => p with { Video = v });
    }

    private void Edit(Func<Profile, Profile> change, bool renamed = false, bool refreshRow = false)
    {
        if (_loading || _index < 0) return;
        var old = _profiles[_index];
        var updated = change(old);
        if (updated == old) return;

        if (renamed)
        {
            if (updated.Name.Length == 0) { ShowStatus("A profile needs a name — not saved yet.", error: true); return; }
            if (_profiles.Where((_, i) => i != _index).Any(p => Same(p.Name, updated.Name)))
            { ShowStatus($"There is already a profile named \"{updated.Name}\" — not saved yet.", error: true); return; }
            if (Same(old.Name, _defaultName)) _defaultName = updated.Name;
        }
        ShowStatus(null);

        _profiles[_index] = updated;
        if (renamed || refreshRow) UpdateListRow();
        QueueSave();
    }

    private void UpdateListRow()
    {
        _loading = true;
        try
        {
            var i = _index;
            _list.ItemsSource = _profiles.ToList();
            _list.SelectedIndex = i;
        }
        finally { _loading = false; }
    }

    private void ShowStatus(string? text, bool error = false)
    {
        _status.Text = text ?? "";
        _status.IsVisible = !string.IsNullOrEmpty(text);
        _status.Foreground = error ? Bad : Muted;
    }

    // ---- saving ----

    private void QueueSave()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void Flush()
    {
        if (!_dirty) return;
        try
        {
            _store.Save(new ProfileSet(_profiles.ToList(), _defaultName));
            _dirty = false;
            Saved?.Invoke();
        }
        catch (Exception e)
        {
            ShowStatus($"Could not save profiles: {e.Message}", error: true);
        }
    }
}
