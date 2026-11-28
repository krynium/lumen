using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using MyConsole.Media;
using MyConsole.Rendering;
using System.Text.Json;
using MyConsole.Profiles;

namespace MyConsole;

public sealed partial class SettingsView
{
    private static IBrush Brush(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));
    private static readonly IBrush Canvas = Brush("#1B1B1D"), Surface = Brush("#262628"), Line = Brush("#3B3A3C");
    private static readonly IBrush Ink = Brush("#F2EFEB"), Muted = Brush("#B5B2AF"), Accent = Brush("#E6B980");
    private static readonly FontFamily Mono = new("Cascadia Mono, Menlo, Consolas, monospace");
    private readonly ListBox _rail = new() { Name = "SettingsPages" }, _sub = new() { Name = "ProfileSections" };
    private readonly Button _scheme = new() { Name = "ChooseColorScheme", Classes = { "scheme" } };
    private readonly Dictionary<string, MenuItem> _themeItems = new(StringComparer.OrdinalIgnoreCase);
    private Control Build()
    {
        Background = Canvas;
        Foreground = Ink;
        _font.ItemsSource = FontManager.Current.SystemFonts.Select(f => f.Name)
            .Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var content = Pages(_rail, "pages", ("Profiles", BuildProfilesPage()), ("General", BuildGeneralPage()),
            ("Shortcuts", BuildShortcutsPage()), ("About", BuildAboutPage()));
        Wire();

        var mark = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(8), Background = Brush("#373028"),
            Child = Icon("M1,4 H7 M12,4 H19 M1,10 H12 M17,10 H19 M1,16 H4 M9,16 H19 M9.5,1.5 V6.5 M14.5,7.5 V12.5 M6.5,13.5 V18.5", Accent, 18)
        };
        var title = new TextBlock { Text = "Settings", FontSize = 24, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var close = IconButton("Close settings", "M2,2 L14,14 M14,2 L2,14", 11);
        close.Background = Brushes.Transparent;
        close.BorderThickness = new Thickness(0);
        close.Click += (_, _) => CloseRequested?.Invoke();
        var head = Columns("Auto,*,Auto", 10, mark, title, close);
        head.Margin = new Thickness(18, 15, 12, 7);
        _rail.Margin = new Thickness(10, 0);
        var root = new DockPanel();
        AtTop(root, head);
        AtTop(root, _rail);
        AtTop(root, Rule());
        root.Children.Add(content);
        return root;
    }

    private static Control Pages(ListBox nav, string kind, params (string Title, Control Page)[] items)
    {
        nav.Classes.Add("navigation");
        nav.Classes.Add(kind);
        AutomationProperties.SetName(nav, kind == "pages" ? "Settings pages" : "Profile sections");
        nav.ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid { Rows = 1 });
        nav.ItemsSource = items.Select(item => item.Title).ToArray();
        var host = new Panel();
        foreach (var item in items) { item.Page.IsVisible = false; host.Children.Add(item.Page); }
        void Show() { for (int i = 0; i < items.Length; i++) items[i].Page.IsVisible = i == nav.SelectedIndex; }
        nav.SelectionChanged += (_, _) => Show();
        nav.SelectedIndex = 0;
        Show();
        return host;
    }

    private static Border Rule() => new() { Height = 1, Background = Line };

    private static void AtTop(DockPanel dock, Control child)
    {
        DockPanel.SetDock(child, Dock.Top);
        dock.Children.Add(child);
    }

    internal static Grid Columns(string widths, double spacing, params Control[] children)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(widths), ColumnSpacing = spacing };
        for (int i = 0; i < children.Length; i++) { Grid.SetColumn(children[i], i); grid.Children.Add(children[i]); }
        return grid;
    }

    private static Avalonia.Controls.Shapes.Path Icon(string data, IBrush color, double size) => new()
    {
        Data = Geometry.Parse(data), Stroke = color, StrokeThickness = 1.6, Stretch = Stretch.Uniform,
        Width = size, MaxHeight = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private static Button IconButton(string label, string data, double size)
    {
        var button = new Button { Classes = { "tool" }, Width = 34, Height = 34, HorizontalContentAlignment = HorizontalAlignment.Center, Content = Icon(data, Ink, size) };
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static TextBlock Caption(string text) => new()
    {
        Text = text, FontFamily = Mono, FontSize = 11, LetterSpacing = 1.1, Foreground = Muted
    };

    private static TextBlock Description(string text) => new()
    {
        Text = text, FontSize = 12, Foreground = Muted, TextWrapping = TextWrapping.Wrap, LineHeight = 17
    };

    private static Border Card(string title, string? subtitle, params Control[] children)
    {
        var heading = new StackPanel { Spacing = 3 };
        heading.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold });
        if (subtitle is not null) heading.Children.Add(Description(subtitle));
        var stack = new StackPanel { Spacing = 12 };
        stack.Children.Add(heading);
        foreach (var child in children) stack.Children.Add(child);
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 18), Child = stack };
    }

    private static Control SettingRow(string title, string? description, Control control)
    {
        var labels = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap });
        if (description is not null) labels.Children.Add(Description(description));
        AutomationProperties.SetName(control, title);
        control.VerticalAlignment = VerticalAlignment.Center;
        return Columns("*,Auto", 12, labels, control);
    }

    private static Control Row(string label, Control field, string? hint = null)
    {
        AutomationProperties.SetName(field, label);
        var stack = new StackPanel { Spacing = 5 };
        stack.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.Medium });
        stack.Children.Add(field);
        if (hint is not null) stack.Children.Add(Description(hint));
        return stack;
    }

    private static StackPanel PageStack() => new() { Spacing = 18, Margin = new Thickness(18, 17, 18, 22) };
    private static ScrollViewer Scroll(Control content) => new() { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private static ToggleSwitch Switch(bool on) => new() { IsChecked = on, OnContent = "", OffContent = "", MinWidth = 0, Padding = new Thickness(0) };

    private Control BuildProfilesPage()
    {
        _list.ItemTemplate = new FuncDataTemplate<Profile>((profile, _) => BuildListRow(profile));
        AutomationProperties.SetName(_list, "Editing profile");
        _list.SelectionChanged += (_, _) => { if (!_loading && _list.SelectedIndex >= 0) Select(_list.SelectedIndex); };
        var add = IconButton("New profile", "M8,1 V15 M1,8 H15", 13);
        add.Click += (_, _) => AddProfile(null);
        var more = IconButton("Profile actions", "M1,6 h0.8 v0.8 h-0.8 Z M7,6 h0.8 v0.8 h-0.8 Z M13,6 h0.8 v0.8 h-0.8 Z", 15);
        var duplicate = new MenuItem { Header = "Duplicate profile" };
        var actions = new MenuFlyout();
        foreach (var item in new Control[] { _makeDefault, duplicate, _up, _down, new Separator(), _delete }) actions.Items.Add(item);
        more.Flyout = actions;
        duplicate.Click += (_, _) => { if (_index >= 0) AddProfile(_profiles[_index]); };
        _delete.Click += (_, _) => DeleteProfile();
        _makeDefault.Click += (_, _) => { if (_index >= 0) { _defaultName = _profiles[_index].Name; RefreshList(_index); QueueSave(); } };
        _up.Click += (_, _) => Move(-1);
        _down.Click += (_, _) => Move(1);

        _command.FontFamily = _args.FontFamily = _cwd.FontFamily = Mono;
        var shell = new StackPanel { Spacing = 17, Children =
        {
            Card("Profile identity", null, Row("Name", _name), SettingRow("Tab color", null, _accent)),
            Card("Launch", null, Row("Command", _command), Row("Arguments", _args, "Enter one argument per line."),
                Row("Starting folder", _cwd, "Leave empty to start in your home folder.")),
            Card("Command history", null, SettingRow("Keep history after restart", "Save this profile’s commands and output on this computer.", _retainHistory))
        } };

        var menu = new MenuFlyout();
        foreach (var theme in Themes.All)
        {
            var swatches = PaletteStrip(theme, 6, 56);
            var header = Columns("148,Auto", 8, new TextBlock { Text = theme.Name, FontSize = 13 }, swatches);
            var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.Radio };
            AutomationProperties.SetName(item, theme.Name);
            item.Click += (_, _) => ApplyTheme(theme);
            menu.Items.Add(item);
            _themeItems.Add(theme.Name, item);
        }
        _scheme.Flyout = menu;
        AutomationProperties.SetName(_scheme, "Choose color scheme");
        var appearance = new StackPanel { Spacing = 18, Children =
        {
            _scheme,
            BuildEffectGroup(),
            Card("Typography", null, Row("Font family", _font, "Separate fallback fonts with commas."),
                SettingRow("Font size", "Pixels at 100% display scale", _size),
                SettingRow("Bold intense text", "Use bold for bright terminal text.", _boldIntenseText)),
            Card("Color overrides", "Override individual colors from the scheme.",
                SettingRow("Text", null, _fg), SettingRow("Background", null, _bg), SettingRow("Cursor", null, _cursor))
        } };
        _video.IsEnabled = VideoPlayer.IsSupported;
        var media = new StackPanel { Spacing = 18, Children = { Card("Background image", null, _image),
            Card("Background video", VideoPlayer.IsSupported ? "Loops silently while the tab is visible." : "Video playback is available on macOS.", _video) } };

        var body = Pages(_sub, "sections", ("Appearance", appearance), ("Shell", shell), ("Background", media));
        var page = PageStack();
        page.Children.Add(new StackPanel { Spacing = 6, Children = { Caption("EDITING PROFILE"), Columns("*,Auto,Auto", 6, _list, add, more) } });
        page.Children.Add(new Border { Background = Brush("#242426"), Padding = new Thickness(3), CornerRadius = new CornerRadius(7), Child = _sub });
        page.Children.Add(body);
        var dock = new DockPanel();
        var footer = new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 8), Child = _status };
        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(footer);
        dock.Children.Add(Scroll(page));
        return dock;
    }

    private Border BuildEffectGroup()
    {
        AutomationProperties.SetName(_effect, "Visual effect");
        _effect.Background = Surface;
        _effect.BorderThickness = new Thickness(0);
        _effect.CornerRadius = new CornerRadius(0);
        _effect.Padding = new Thickness(13, 8);
        _effect.HorizontalContentAlignment = HorizontalAlignment.Stretch;

        _effectEditor.BorderBrush = Line;
        _effectEditor.BorderThickness = new Thickness(0, 1, 0, 0);
        _effectEditor.Padding = new Thickness(13, 10, 13, 12);
        return new Border
        {
            Background = Brush("#222224"), BorderBrush = Brush("#484649"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Child = new StackPanel { Children = { _effect, _effectEditor, _stackEditors, LayerActions() } }
        };
    }

    private void ShowEffectHeader(bool fromTheme, EffectInfo? resolved)
    {
        var caption = fromTheme ? "VISUAL EFFECT · FROM THEME" : "VISUAL EFFECT";
        var name = fromTheme ? resolved?.Name ?? "None" : _effect.SelectedItem?.ToString();
        AutomationProperties.SetHelpText(_effect, fromTheme ? $"The theme selects {name}." : string.Empty);
        _effect.SelectionBoxItemTemplate = new FuncDataTemplate<object>((_, _) => new StackPanel
        {
            Spacing = 2, Children =
            {
                Caption(caption),
                new TextBlock { Text = name, FontSize = 17, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        });
    }

    private static Control PaletteStrip(TerminalTheme theme, double height, double? width = null)
    {
        var strip = new UniformGrid { Rows = 1, Height = height };
        if (width is { } w) strip.Width = w;
        foreach (var color in theme.AnsiColors.Take(8)) strip.Children.Add(new Border { Background = new SolidColorBrush(color) });
        return strip;
    }

    private void UpdateThemePreview()
    {
        var profile = _profiles[_index];
        var theme = Themes.Find(profile.Theme) ?? Themes.Default;
        foreach (var item in _themeItems) item.Value.IsChecked = Same(item.Key, theme.Name);
        var fg = Brush(theme.Foreground);
        var name = new TextBlock { Text = theme.Name, Foreground = fg, FontSize = 19, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var top = Columns("*,Auto", 8, name, Icon("M1,3 L6,8 L11,3", fg, 11));
        var sample = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        void Token(string value, IBrush brush) => sample.Children.Add(new TextBlock { Text = value, Foreground = brush, FontFamily = Mono, FontSize = 15 });
        Token("❯", new SolidColorBrush(theme.AnsiColors[2]));
        Token("echo", fg);
        Token("\"Lumen\"", new SolidColorBrush(theme.AnsiColors[3]));
        var label = Caption("COLOR SCHEME");
        label.Foreground = fg;
        label.Opacity = 0.78;
        var details = new StackPanel { Margin = new Thickness(15, 11, 15, 12), Spacing = 5, Children = { label, top, sample } };
        var card = new StackPanel { Children = { details, PaletteStrip(theme, 7) } };
        _scheme.Content = new Border { Background = Brush(theme.Background), BorderBrush = Brush("#555256"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = card };
        AutomationProperties.SetName(_scheme, $"Change color scheme, {theme.Name}");
    }

    private static Control EffectField(EffectProperty property, EffectValues values, Action<string, JsonElement> save)
    {
        if (property is EffectRange range)
            return EffectSlider(range.Label, range.Min, range.Max, range.Step, range.Read(values), range.Unit,
                value => save(range.Key, JsonSerializer.SerializeToElement(value)));
        var toggle = (EffectToggle)property;
        var control = Switch(toggle.Read(values));
        control.IsCheckedChanged += (_, _) => save(toggle.Key, JsonSerializer.SerializeToElement(control.IsChecked == true));
        return SettingRow(toggle.Label, null, control);
    }

    private static Control EffectSlider(string title, double min, double max, double step, double value, string unit, Action<double> save)
    {
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, SmallChange = step, LargeChange = step * 5,
            IsSnapToTickEnabled = true, Value = value };
        AutomationProperties.SetName(slider, title);
        var readout = new TextBlock { Text = $"{value:0.##}{unit}", Foreground = Muted, FontFamily = Mono, FontSize = 12 };
        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;
            readout.Text = $"{slider.Value:0.##}{unit}";
            save(slider.Value);
        };
        return new StackPanel { Children = { Columns("*,Auto", 8,
            new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeight.Medium }, readout), slider } };
    }

    private Control BuildListRow(Profile? profile)
    {
        if (profile is null) return new Panel();
        var swatch = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.TryParse(profile.Accent, out var c) ? c : Color.Parse(Profile.DefaultAccent)) };
        var title = new TextBlock { Text = profile.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        swatch.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(swatch, Dock.Left);
        row.Children.Add(swatch);
        if (Same(profile.Name, _defaultName))
        {
            var tag = new TextBlock { Text = "Default", FontSize = 11, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(tag, Dock.Right);
            row.Children.Add(tag);
        }
        row.Children.Add(title);
        return row;
    }
}
