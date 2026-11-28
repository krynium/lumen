using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using MyConsole.Profiles;
using MyConsole.Rendering;
using System.Text.Json;

namespace MyConsole;

/// <summary>
/// The docked settings editor follows the active profile. The adjacent terminal previews its appearance.
/// Edits are applied to the preview immediately and saved to profiles.json shortly after.
/// </summary>
public sealed partial class SettingsView : UserControl
{
    private static readonly IBrush Bad = new ImmutableSolidColorBrush(Color.Parse("#F2A39A"));

    private readonly ProfileStore _store;
    private readonly List<Profile> _profiles = [];
    private string _defaultName = "";
    private int _index = -1;
    private bool _loading;
    private bool _dirty;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private readonly ComboBox _list = new() { Name = "ProfilePicker", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly MenuItem _delete = new() { Header = "Delete profile" };
    private readonly MenuItem _makeDefault = new() { Header = "Make default" };
    private readonly MenuItem _up = new() { Header = "Move up" };
    private readonly MenuItem _down = new() { Header = "Move down" };
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };

    private readonly TextBox _name = new() { MinHeight = 30 };
    private readonly TextBox _command = new() { MinHeight = 30 };
    private readonly TextBox _args = new() { AcceptsReturn = true, MinHeight = 34, MaxHeight = 90, PlaceholderText = "one argument per line" };
    private readonly TextBox _cwd = new() { MinHeight = 30, PlaceholderText = "home folder" };
    private readonly ColorField _accent = new(Color.Parse(Profile.DefaultAccent));
    private readonly AutoCompleteBox _font = new() { MinHeight = 30, PlaceholderText = OperatingSystem.IsWindows() ? "System default (Cascadia Mono)" : "Default terminal font", FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 0 };
    private readonly NumericUpDown _size = new() { HorizontalAlignment = HorizontalAlignment.Left, Minimum = (decimal)Profile.MinFontSize, Maximum = (decimal)Profile.MaxFontSize, Increment = 1, FormatString = "0.#", Width = 130 };
    private readonly ToggleSwitch _boldIntenseText = Switch(true);
    private readonly ColorField _fg = new(TerminalPalette.DefaultForeground);
    private readonly ColorField _bg = new(TerminalPalette.DefaultBackground);
    private readonly ColorField _cursor = new(Colors.White);
    private readonly ComboBox _effect = new() { Name = "ProfileEffect", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Border _effectEditor = new();
    private readonly EffectCatalog _catalog;
    private int _editorRevision;
    private readonly MediaField _image = new("Choose a background image", "Images", ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp"]);
    private readonly MediaField _video = new("Choose a background video", "Videos", ["*.mp4", "*.m4v", "*.mov"]);

    /// <summary>Raised after the profile list has been written to disk.</summary>
    public event Action? Saved;
    internal event Action<string, Profile>? ProfileRenamed;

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

    internal void FocusNavigation() => (_rail.ContainerFromIndex(_rail.SelectedIndex) ?? (Control)_rail).Focus();

    private readonly AppSettings _app;

    public SettingsView(ProfileStore store, AppSettings app, EffectCatalog? catalog = null)
    {
        _store = store;
        _app = app;
        _catalog = catalog ?? RenderEffects.Catalog;
        var styles = new Uri("avares://MyConsole/SettingsStyles.axaml");
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(styles) { Source = styles });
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
        if (Same(_defaultName, _store.Current.Default.Name) && _profiles.SequenceEqual(_store.Current.Profiles)) return;
        var selectedName = _index >= 0 && _index < _profiles.Count ? _profiles[_index].Name : null;
        _profiles.Clear();
        _profiles.AddRange(_store.Current.Profiles);
        _defaultName = _store.Current.Default.Name;
        var i = selectedName is null ? 0 : _profiles.FindIndex(p => Same(p.Name, selectedName));
        RefreshList(Math.Max(0, i));
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void ApplyTheme(TerminalTheme theme)
    {
        if (_index < 0) return;
        Edit(p => RememberStrength(p) with { Theme = theme.Name, Effect = null, EffectStrength = null, Foreground = theme.Foreground, Background = theme.Background, CursorColor = theme.Cursor });
        _loading = true;
        try { ShowColors(_profiles[_index]); ShowEffect(_profiles[_index]); }
        finally { _loading = false; }
        UpdateThemePreview();
    }

    private void ShowColors(Profile profile)
    {
        var theme = Themes.Find(profile.Theme) ?? Themes.Default;
        _fg.SetValue(profile.Foreground, Color.Parse(theme.Foreground));
        _bg.SetValue(profile.Background, Color.Parse(theme.Background));
        _cursor.SetValue(profile.CursorColor, Color.Parse(theme.Cursor));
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

        var page = PageStack();
        page.Children.Add(Card("Notifications", null,
            SettingRow("Background activity", "Notify when a background tab finishes or needs input.", notify),
            SettingRow("Include output", "Show the last lines of terminal output in the notification.", preview),
            SettingRow("Minimum duration", "Seconds a command must run before a completion alert.", after)));
        page.Children.Add(Card("Terminal", null,
            SettingRow("Text padding", "Space around the terminal text in pixels.", padding),
            SettingRow("Confirm multiline paste", "Ask before pasting multiple lines into shells without paste protection.", confirm)));
        page.Children.Add(Card("Startup", null,
            SettingRow("Restore tabs", "Reopen the tabs and folders from your last session.", restore)));
        return Scroll(page);
    }

    private static Control BuildShortcutsPage()
    {
        Control Group(string title, params (string Action, string Mac, string Other)[] shortcuts)
        {
            var rows = new StackPanel { Spacing = 8 };
            foreach (var shortcut in shortcuts)
            {
                var key = new Border
                {
                    Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(7, 3), Child = new TextBlock
                    {
                        Text = OperatingSystem.IsMacOS() ? shortcut.Mac : shortcut.Other, FontFamily = Mono, FontSize = 12
                    }
                };
                var label = new TextBlock { Text = shortcut.Action, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                rows.Children.Add(Columns("*,Auto", 8, label, key));
            }
            return Card(title, null, rows);
        }

        var page = PageStack();
        page.Children.Add(Group("Tabs and panes",
            ("New tab", "⌘T", "Ctrl+Shift+T"),
            ("Choose profile", "⌘O", "Ctrl+Shift+O"),
            ("Close pane or tab", "⌘W", "Ctrl+Shift+W"),
            ("Reopen closed tab", "⌘⇧T", "Ctrl+Shift+Alt+T"),
            ("Split right", "⌘D", "Ctrl+Shift+D"),
            ("Split down", "⌘⇧D", "Ctrl+Shift+E"),
            ("Zoom pane", "⌘⇧Enter", "Ctrl+Shift+Enter"),
            ("Move between panes", "⌘⌥ + arrows", "Alt + arrows")));
        page.Children.Add(Group("Terminal",
            ("Find", "⌘F", "Ctrl+Shift+F"),
            ("Previous / next prompt", "⌘↑ / ⌘↓", "Ctrl+Shift+↑ / ↓"),
            ("Clear screen and history", "⌘K", "Ctrl+Shift+K"),
            ("Zoom text", "⌘ + / − / 0", "Ctrl + / − / 0"),
            ("Open link or file", "⌘ + click", "Ctrl + click")));
        page.Children.Add(Group("Application",
            ("Command palette", "⌘⇧P", "Ctrl+Shift+P"),
            ("Settings", "⌘,", "Ctrl+,")));
        return Scroll(page);
    }

    private Control BuildAboutPage()
    {
        var dir = System.IO.Path.GetDirectoryName(_store.FilePath) ?? "";
        Button FolderButton(string label, string path)
        {
            var button = new Button { Content = label };
            button.Click += (_, _) =>
            {
                var command = OperatingSystem.IsMacOS() ? "open" : OperatingSystem.IsWindows() ? "explorer" : "xdg-open";
                try
                {
                    System.IO.Directory.CreateDirectory(path);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(command) { ArgumentList = { path } });
                }
                catch (Exception e) { button.Content = "Could not open folder"; ToolTip.SetTip(button, e.Message); }
            };
            return button;
        }
        using var source = Avalonia.Platform.AssetLoader.Open(new Uri("avares://MyConsole/Assets/icon.png"));
        var icon = new Image { Source = new Avalonia.Media.Imaging.Bitmap(source), Width = 52, Height = 52 };
        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children =
        {
            new TextBlock { Text = AppInfo.Name, FontSize = 23, FontWeight = FontWeight.SemiBold },
            Description($"Version {AppInfo.Version}")
        } };
        var page = PageStack();
        page.Children.Add(Columns("Auto,*", 12, icon, title));
        page.Children.Add(Description(AppInfo.Tagline));
        page.Children.Add(Rule());
        page.Children.Add(Card("Configuration", "Profiles, settings, snippets, workspaces and your last session are stored here.",
            new SelectableTextBlock { Text = dir, FontFamily = Mono, FontSize = 13, TextWrapping = TextWrapping.Wrap }, FolderButton("Open configuration folder", dir)));
        page.Children.Add(Card("Effect plugins", "Place an effect package in this folder and restart Lumen to load it.",
            FolderButton("Open plugins folder", RenderEffects.PluginDirectory)));
        foreach (var message in _catalog.Messages) page.Children.Add(Description(message));
        return Scroll(page);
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

    private Profile RememberStrength(Profile profile) =>
        profile.EffectStrength is { } strength && RenderEffects.Settings(profile, _catalog) is { } current
            ? profile.WithEffectSetting(current.Info.Id, RenderEffects.StrengthKey, JsonSerializer.SerializeToElement(strength))
            : profile;

    private void ShowEffect(Profile profile)
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            var revision = ++_editorRevision;
            var count = 2 + _catalog.All.Count;
            if (_effect.Items.Count > count) _effect.Items.RemoveAt(count);
            if (profile.Effect is null) _effect.SelectedIndex = 0;
            else if (Same(profile.Effect, RenderEffects.None)) _effect.SelectedIndex = 1;
            else if (_catalog.Find(profile.Effect) is { } selected) _effect.SelectedItem = selected;
            else
            {
                _effect.Items.Add($"Unavailable · {profile.Effect}");
                _effect.SelectedIndex = count;
            }
            _effectEditor.Child = null;
            var settings = RenderEffects.Settings(profile, _catalog);
            ShowEffectHeader(profile.Effect is null, settings?.Info);
            _effectEditor.IsVisible = settings.HasValue;
            if (settings is not { } current) return;

            var id = current.Info.Id;
            void Save(string key, JsonElement value)
            {
                if (revision == _editorRevision) Edit(p => p.WithEffectSetting(id, key, value));
            }
            void SetStrength(double value)
            {
                if (revision != _editorRevision || !double.IsFinite(value)) return;
                var bounded = JsonSerializer.SerializeToElement(Math.Clamp(value, 0, 1));
                Edit(p => p.WithEffectSetting(id, RenderEffects.StrengthKey, bounded) with { EffectStrength = null });
            }
            Control Strength() => EffectSlider("Strength", 0, 100, 1, current.Strength * 100, "%", v => SetStrength(v / 100));
            Control Field(EffectProperty property) => EffectField(property, current.Values, Save);
            var context = new EffectEditorContext(current.Values, current.Info.Properties, current.Strength, SetStrength, Strength, Field, Save);
            try { _effectEditor.Child = current.Info.CreateEditor(context); }
            catch (Exception e) { _effectEditor.Child = Description($"Could not open the editor for {current.Info.Name}. {e.GetBaseException().Message}"); }
        }
        finally { _loading = wasLoading; }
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
            ShowColors(p);
            ShowEffect(p);
            _image.SetValue(p.Image);
            _video.SetValue(p.Video);
        }
        finally { _loading = false; }
        UpdateThemePreview();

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
        _profiles.Add(basis with { Name = name, Id = Guid.NewGuid() });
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
        foreach (var fx in _catalog.All) _effect.Items.Add(fx);
        _effect.SelectionChanged += (_, _) =>
        {
            if (_loading || _effect.SelectedIndex < 0 || _effect.SelectedIndex >= _catalog.All.Count + 2) return;
            var id = _effect.SelectedItem is EffectInfo fx ? fx.Id : _effect.SelectedIndex == 1 ? RenderEffects.None : null;
            Edit(p => RememberStrength(p) with { Effect = id, EffectStrength = null });
            ShowEffect(_profiles[_index]);
        };
        _cursor.ValueChanged += v => Edit(p => p with { CursorColor = v });
        _image.ValueChanged += v => Edit(p => p with { Image = v });
        _video.ValueChanged += v => Edit(p => p with { Video = v });
    }

    private bool _nameValidationError;

    private void Edit(Func<Profile, Profile> change, bool renamed = false, bool refreshRow = false)
    {
        if (_loading || _index < 0) return;
        var old = _profiles[_index];
        var updated = change(old);
        if (updated == old)
        {
            if (renamed && _nameValidationError) { _nameValidationError = false; ShowStatus(null); }
            return;
        }

        if (renamed)
        {
            _nameValidationError = true;
            if (updated.Name.Length == 0) { ShowStatus("A profile needs a name — not saved yet.", error: true); return; }
            if (_profiles.Where((_, i) => i != _index).Any(p => Same(p.Name, updated.Name)))
            { ShowStatus($"There is already a profile named \"{updated.Name}\" — not saved yet.", error: true); return; }
            _nameValidationError = false;
            if (Same(old.Name, _defaultName)) _defaultName = updated.Name;
        }
        ShowStatus(null);

        _profiles[_index] = updated;
        if (renamed) ProfileRenamed?.Invoke(old.Name, updated);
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
        _status.Text = text ?? "Profile changes save automatically";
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
            if (_store.Messages.Count > 0) { ShowStatus(_store.Messages[0], error: true); return; }
            _dirty = false;
            Saved?.Invoke();
        }
        catch (Exception e)
        {
            ShowStatus($"Could not save profiles: {e.Message}", error: true);
        }
    }
}
