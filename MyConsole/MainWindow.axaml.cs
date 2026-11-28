using Avalonia.Input.Platform;
using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Path = System.IO.Path;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MyConsole.Profiles;
using MyConsole.Sessions;
using MyConsole.Rendering;

namespace MyConsole;

public partial class MainWindow : Window
{
    private static readonly IBrush HoverTabBrush = new ImmutableSolidColorBrush(Color.Parse("#2A2A2A"));
    private static readonly IBrush ActiveTextBrush = new ImmutableSolidColorBrush(Color.Parse("#F0F0F0"));
    private static readonly IBrush InactiveTextBrush = new ImmutableSolidColorBrush(Color.Parse("#9A9A9A"));

    private const double TabMinWidth = 128, TabMaxWidth = 220;

    private sealed class TabItem
    {
        public Profile? Profile { get; set; }                    // null for the settings tab
        public required Color Accent { get; set; }
        public required Control Content { get; init; }
        public PaneContainer? Panes { get; init; }               // null for the settings tab
        public TerminalControl? Terminal => Panes?.Active;
        public SettingsView? Settings { get; init; }
        public required Ellipse Dot { get; init; }
        public required Border Header { get; init; }
        public required TextBlock Label { get; init; }
        public required Button Close { get; init; }
        public string Title { get; set; } = "";
    }

    private readonly SessionHost _sessions;
    private WindowsNotification? _windowsNotification;
    private bool _broadcastInput;
    private readonly ProfileStore _store;
    private readonly List<TabItem> _tabs = [];
    private readonly List<string> _recent = [];                 // profile names, most recently opened first
    private readonly Stack<(Profile Profile, PaneLayout? Layout)> _closedTabs = new();
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(7) };
    private TabItem? _active;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _activityTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _pulse;
    private NativeMenuItem? _reopenItem, _nextTabItem, _prevTabItem;
    private NativeMenu? _profilesMenu;
    private readonly CommandPalette _palette = new();
    private string SnippetsFile => Library.SnippetsPath(_store.FilePath);
    private string WorkspacesFile => Library.WorkspacesPath(_store.FilePath);

    private ProfileSet Profiles => _store.Current;

    public MainWindow() : this(new SessionHost()) { }

    internal MainWindow(SessionHost sessions, bool restore = true, string? profilesPath = null)
    {
        _sessions = sessions;
        InitializeComponent();
        if (OperatingSystem.IsWindows())
            Avalonia.Controls.Chrome.WindowDrawnDecorations.SetTitleBarDecorations(this,
                Avalonia.Controls.Chrome.TitleBarDecorations.All & ~Avalonia.Controls.Chrome.TitleBarDecorations.Title);

        _store = new ProfileStore(profilesPath ?? ProfileStore.DefaultPath, () => ShellDetector.Detect(ShellEnvironment.Current()));
        _settings = AppSettings.Load(_store.FilePath);
        _activityTimer.Tick += (_, _) => ActivityTick();
        _activityTimer.Start();
        _sessions.ProfileRenamed += OnProfileRenamed;
        Activated += (_, _) => { _active?.Terminal?.Activity.Acknowledge(); RefreshTabChrome(); };
        _store.Changed += () => Dispatcher.UIThread.Post(OnProfilesChanged);
        Closed += (_, _) =>
        {
            _sessions.ProfileRenamed -= OnProfileRenamed;
            _windowsNotification?.Dispose();
            _activityTimer.Stop();
            _noticeTimer.Stop();
            _findRefresh.Stop();
            foreach (var tab in _tabs) tab.Panes?.CloseAll(closingWindow: true);
            _store.Dispose();
        };

        // Leave room for the macOS traffic-light buttons that sit over the title bar.
        TabBarContent.Margin = new Thickness(OperatingSystem.IsMacOS() ? 78 : 8, 0, 12, 0);
        ProfilesButton.SetValue(ToolTip.TipProperty, $"Choose a profile ({ShortcutName("O", secondary: false)})");
        NewTabButton.SetValue(ToolTip.TipProperty, $"New tab ({ShortcutName("T", secondary: false)})");

        RestoreWindowState();
        Closing += (_, _) => { SaveWindowState(); SaveSession(); };
        SetUpFindBar();

        TabListButton.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            foreach (var tab in _tabs)
            {
                var item = new MenuItem { Header = tab.Title, ToggleType = MenuItemToggleType.Radio, IsChecked = tab == _active };
                item.Click += (_, _) => Activate(tab);
                menu.Items.Add(item);
            }
            menu.ShowAt(TabListButton);
        };
        NewTabButton.Click += (_, _) => NewTab();
        StopBroadcast.Click += (_, _) => ToggleBroadcast();
        SettingsButton.Click += (_, _) => OpenSettings();
        ProfilesButton.Click += (_, _) => OpenLauncher();
        TabBar.PointerPressed += OnTabBarPointerPressed;
        if (OperatingSystem.IsWindows())
        {
            Opened += (_, _) => ScheduleCaptionLayout();
            ScalingChanged += (_, _) => ScheduleCaptionLayout();
            SizeChanged += (_, _) => ScheduleCaptionLayout();
            PropertyChanged += (_, e) =>
            {
                if (e.Property == WindowStateProperty || e.Property == WindowDecorationsThemeProperty) ScheduleCaptionLayout();
            };
        }
        TabStripArea.SizeChanged += (_, _) => UpdateTabWidths();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);

        SetUpLauncher();
        Root.Children.Add(_palette);
        _palette.Closed += () => _active?.Terminal?.Focus();
        TerminalControl.Padding = _settings.TerminalPadding;
        Library.SeedSnippets(SnippetsFile);
        _noticeTimer.Tick += (_, _) => { _noticeTimer.Stop(); Notice.IsVisible = false; };

        if (OperatingSystem.IsMacOS())
        {
            BuildNativeMenus();
            Activated += (_, _) => BuildAppMenu();
        }

        if (!restore) NewTab();
        else if (!RestoreSession())
        {
            var detached = _sessions.Detached.FirstOrDefault();
            if (detached is null || !OpenDetached(detached)) NewTab();
        }
        if (_store.Messages.Count > 0)
            Dispatcher.UIThread.Post(() => ShowNotice(string.Join("\n", _store.Messages), error: true));
    }

    // ---- tabs ----

    private Profile ResolveShell(ShellPane shell)
    {
        var profile = Profiles.Find(shell.ProfileId, shell.Profile) ?? Profiles.Default;
        return Directory.Exists(shell.Cwd) ? profile with { Cwd = shell.Cwd } : profile;
    }

    private bool OpenDetached(TerminalSession session)
    {
        if (_sessions.TryAttach(session.Id) is not { } attachment) return false;
        NewTab(Profiles.Find(session.Profile.Id, session.Profile.Name) ?? session.Profile, attachment: attachment);
        return true;
    }

    private TabItem NewTab(Profile? profile = null, PaneLayout? layout = null, bool reconnect = false, SessionAttachment? attachment = null)
    {
        profile ??= Profiles.Default;
        MarkUsed(profile);

        var accent = Color.TryParse(profile.Accent, out var a) ? a : Color.Parse(Profile.DefaultAccent);
        var panes = layout is null
            ? new PaneContainer(_sessions, new ShellPane(profile.Name, KeepRunning: attachment is not null, ProfileId: profile.Id), _ => profile, false)
            : new PaneContainer(_sessions, layout, ResolveShell, reconnect);
        var tab = AddTab(profile.Name, accent, panes, profile, panes, null);
        panes.Emptied += () => CloseTab(tab);
        panes.PaneCreated += terminal => AttachPane(tab, panes, terminal);
        panes.ActiveChanged += terminal =>
        {
            tab.Profile = terminal.Profile;
            if (tab == _active && FindBar.IsVisible) RunFind(true, true);
            tab.Title = string.IsNullOrWhiteSpace(terminal.LastTitle) ? terminal.Profile.Name : terminal.LastTitle;
            tab.Label.Text = tab.Title;
            if (tab == _active && IsActive) terminal.Activity.Acknowledge();
            if (tab == _active) Title = tab.Title;
            RefreshTabChrome();
        };
        panes.StartPanes(attachment);
        UpdateMenuState();
        return tab;
    }

    /// <summary>Connects one terminal pane to its tab: title, exit, and the busy / attention tracking.</summary>
    private void AttachPane(TabItem tab, PaneContainer panes, TerminalControl terminal)
    {
        terminal.ConfirmMultilinePaste = ConfirmPasteAsync;
        terminal.InputSent += data =>
        {
            if (!_broadcastInput) return;
            foreach (var tabItem in _tabs)
                if (tabItem.Panes is { } group)
                    foreach (var other in group.Terminals)
                        if (other != terminal) other.SendBytes(data);
        };
        terminal.TitleChanged += title =>
        {
            if (terminal != panes.Active) return;
            tab.Title = string.IsNullOrWhiteSpace(title) ? tab.Profile?.Name ?? "" : title;
            tab.Label.Text = tab.Title;
            if (tab == _active) Title = tab.Title;
            RefreshTabChrome();
        };
        terminal.GridResized += () =>
        {
            QueueFindRefresh(terminal);
            if (terminal == ActiveTerminal && SettingsDock.IsVisible) FitSettingsDock();
        };
        terminal.OutputReceived += () =>
        {
            if (terminal.IsClosed) return;
            QueueFindRefresh(terminal);
            terminal.Activity.Output(DateTime.UtcNow);
            if (!IsPaneInView(tab, terminal) && !terminal.Activity.Unread)
            {
                terminal.Activity.Unread = true;
                RefreshTabChrome();
            }
        };
        terminal.BellRang += () => RaiseAttention(tab, terminal, "rang the bell", alert: !IsActive);
        terminal.NotificationRequested += (title, body) =>
        {
            terminal.Activity.EndBurst();
            RaiseAttention(tab, terminal, body.Length > 0 ? body : title, alert: true, title: title, explicitNotice: true);
        };
        terminal.CommandFinished += (exit, duration) =>
        {
            terminal.Activity.EndBurst();
            if (duration.TotalSeconds >= _settings.NotifyAfterSeconds)
                RaiseAttention(tab, terminal, exit == 0 ? "command finished" : $"command failed (exit {exit})", alert: !IsActive);
        };
        terminal.SetShown(tab == _active);
    }

    /// <summary>Builds a tab header, registers the tab and activates it. Used for terminals and for the settings page.</summary>
    private TabItem AddTab(string title, Color accent, Control content, Profile? profile, PaneContainer? panes, SettingsView? settings)
    {
        var dot = new Ellipse
        {
            Width = 8, Height = 8,
            Fill = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        var label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false,
        };
        var close = new Button
        {
            Classes = { "chrome" },
            Content = "×",
            FontSize = 15,
            Width = 22, Height = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
        };
        ToolTip.SetTip(close, "Close tab");

        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(dot, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(dot);
        row.Children.Add(close);
        row.Children.Add(label);

        var header = new Border
        {
            Child = row,
            Height = 34,
            CornerRadius = new CornerRadius(8, 8, 0, 0),
            BorderThickness = new Thickness(0, 2, 0, 0),    // the accent line shows here on the active tab
            BorderBrush = Brushes.Transparent,
            Padding = new Thickness(12, 0, 6, 0),
            Margin = new Thickness(0, 0, 2, 0),
            Background = Brushes.Transparent,
        };

        var tab = new TabItem
        {
            Profile = profile, Accent = accent, Content = content, Panes = panes, Settings = settings, Dot = dot,
            Header = header, Label = label, Close = close, Title = title,
        };
        label.Text = tab.Title;

        header.PointerEntered += (_, _) => { if (tab != _active) header.Background = HoverTabBrush; };
        header.PointerExited += (_, _) => { if (tab != _active) header.Background = Brushes.Transparent; };
        header.PointerPressed += (_, e) =>
        {
            var props = e.GetCurrentPoint(header).Properties;
            if (props.IsMiddleButtonPressed) CloseTab(tab);
            else if (props.IsLeftButtonPressed) Activate(tab);
            e.Handled = true;       // don't start a window drag from a tab
        };
        close.Click += (_, e) => { CloseTab(tab); e.Handled = true; };

        header.ContextMenu = BuildTabMenu(tab);
        DragTabs(tab);

        content.IsVisible = false;
        _tabs.Add(tab);
        Tabs.Children.Add(header);
        TerminalHost.Children.Add(content);
        UpdateTabWidths();
        Activate(tab);
        return tab;
    }

    private void Activate(TabItem tab)
    {
        if (_active != tab) CloseFind();
        _active = tab;
        RevealActiveTab();
        foreach (var t in _tabs)
        {
            t.Content.IsVisible = t == tab;
            if (t.Panes is not null) foreach (var term in t.Panes.Terminals) term.SetShown(t == tab);
        }
        if (IsActive) tab.Terminal?.Activity.Acknowledge();
        RefreshTabChrome();
        Title = tab.Title;
        if (SettingsDock.IsVisible && tab.Profile is { } shown) _settingsView?.SelectProfile(shown.Name);
        if (tab.Terminal is { } terminal)
            Dispatcher.UIThread.Post(() => terminal.Focus(), DispatcherPriority.Input);
    }

    private ContextMenu BuildTabMenu(TabItem tab)
    {
        var duplicate = new MenuItem { Header = "Duplicate Tab", IsEnabled = tab.Terminal is not null };
        duplicate.Click += (_, _) =>
        {
            if (tab.Profile is null) return;
            var cwd = tab.Terminal?.WorkingDirectory;
            NewTab(cwd is null ? tab.Profile : tab.Profile with { Cwd = cwd });
        };
        var close = new MenuItem { Header = "Close Tab" };
        close.Click += (_, _) => CloseTab(tab);
        var others = new MenuItem { Header = "Close Other Tabs" };
        others.Click += (_, _) => { foreach (var t in _tabs.Where(t => t != tab).ToList()) CloseTab(t); };
        var right = new MenuItem { Header = "Close Tabs to the Right" };
        right.Click += (_, _) => { foreach (var t in _tabs.Skip(_tabs.IndexOf(tab) + 1).ToList()) CloseTab(t); };
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            others.IsEnabled = _tabs.Count > 1;
            right.IsEnabled = _tabs.IndexOf(tab) < _tabs.Count - 1;
        };
        menu.Items.Add(duplicate);
        menu.Items.Add(new Separator());
        menu.Items.Add(close);
        menu.Items.Add(others);
        menu.Items.Add(right);
        return menu;
    }

    /// <summary>Lets a tab be dragged sideways to reorder it.</summary>
    private void DragTabs(TabItem tab)
    {
        var dragging = false;
        double startX = 0;
        // handledEventsToo: the header's own press handler marks the event handled.
        tab.Header.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(tab.Header).Properties.IsLeftButtonPressed) return;
            if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null) return;   // the × button
            startX = e.GetPosition(Tabs).X;
            dragging = false;
            e.Pointer.Capture(tab.Header);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        tab.Header.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(e.Pointer.Captured, tab.Header)) return;
            var x = e.GetPosition(Tabs).X;
            if (!dragging && Math.Abs(x - startX) < 8) return;
            dragging = true;
            var width = tab.Header.Bounds.Width + 2;
            var target = Math.Clamp((int)(x / Math.Max(1, width)), 0, _tabs.Count - 1);
            var from = _tabs.IndexOf(tab);
            if (target == from) return;
            _tabs.RemoveAt(from);
            _tabs.Insert(target, tab);
            Tabs.Children.Move(from, target);
        };
        tab.Header.PointerReleased += (_, e) =>
        {
            if (ReferenceEquals(e.Pointer.Captured, tab.Header)) e.Pointer.Capture(null);
            dragging = false;
        };
    }

    private void RefreshTabChrome()
    {
        foreach (var t in _tabs)
        {
            var on = t == _active;
            // The active tab takes the screen's own background so it flows into the content below it.
            var bg = t.Terminal?.DefaultBackground ?? SettingsBackground;
            t.Header.Background = on ? new SolidColorBrush(bg) : Brushes.Transparent;
            t.Header.BorderBrush = on ? new SolidColorBrush(t.Accent) : Brushes.Transparent;
            var terminals = t.Panes?.Terminals ?? [];
            var busy = terminals.Any(p => p.Activity.IsBusy(DateTime.UtcNow));
            var unread = terminals.Any(p => p.Activity.Unread);
            var notices = terminals.Where(p => p.Activity.Attention is not null).Select(p => p.Activity.Attention).ToArray();
            t.Dot.Fill = new SolidColorBrush(notices.Length > 0 ? Color.Parse("#FFB454") : t.Accent);
            t.Dot.Opacity = busy && !_pulse ? 0.3 : 1;
            t.Dot.Width = t.Dot.Height = notices.Length > 0 ? 10 : 8;
            t.Label.FontWeight = notices.Length > 0 || unread ? FontWeight.SemiBold : FontWeight.Normal;
            ToolTip.SetTip(t.Header, notices.Length > 0 ? string.Join("\n", notices) : unread ? $"{t.Title} — new output" : t.Title);
            // Pick the higher-contrast foreground against the selected profile's background.
            static double Linear(byte channel) => channel <= 10 ? channel / 3294.6 : Math.Pow((channel / 255.0 + 0.055) / 1.055, 2.4);
            var luminance = 0.2126 * Linear(bg.R) + 0.7152 * Linear(bg.G) + 0.0722 * Linear(bg.B);
            var ink = on ? luminance > 0.16 ? Brushes.Black : ActiveTextBrush : InactiveTextBrush;
            t.Label.Foreground = t.Close.Foreground = ink;
        }
    }

    private static readonly Color SettingsBackground = Color.Parse("#1E1E1E");

    // ---- settings tab ----

    private SettingsView? _settingsView;
    private bool _draggingDock;
    private bool _captionLayoutPending;
    private void ScheduleCaptionLayout()
    {
        if (_captionLayoutPending) return;
        _captionLayoutPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _captionLayoutPending = false;
            var right = Bounds.Width;
            if (WindowState != WindowState.FullScreen && this.GetVisualParent() is { } host)
            {
                // The chrome lives beside the Window in Avalonia's top-level host.
                foreach (var button in host.GetVisualChildren().Where(layer => layer != this)
                             .SelectMany(layer => layer.GetVisualDescendants()).OfType<Button>())
                {
                    var role = Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(button);
                    if (role is not (WindowDecorationsElementRole.CloseButton or WindowDecorationsElementRole.MinimizeButton
                        or WindowDecorationsElementRole.MaximizeButton or WindowDecorationsElementRole.FullScreenButton)) continue;
                    if (button.IsEffectivelyVisible && button.Bounds.Width > 0 && button.TranslatePoint(default, this) is { } p)
                        right = Math.Min(right, p.X);
                }
            }
            TabStripArea.Margin = new Thickness(0, 0, Math.Max(0, Bounds.Width - right), 0);
        }, DispatcherPriority.Loaded);
    }

    private double _preferredDockWidth = 440, _preferredDockHeight = 420;
    private Size TerminalMinimum => ActiveTerminal?.MinimumPreviewSize ?? new Size(300, 64);
    private bool StackSettings => BodyGrid.Bounds.Width < SettingsDock.MinWidth + TerminalMinimum.Width;

    private void FitSettingsDock()
    {
        var size = BodyGrid.Bounds.Size;
        var stacked = StackSettings;
        Grid.SetColumn(SettingsDock, stacked ? 0 : 1);
        Grid.SetRow(SettingsDock, stacked ? 1 : 0);
        SettingsDock.Width = stacked ? double.NaN : Math.Clamp(_preferredDockWidth, SettingsDock.MinWidth, Math.Max(SettingsDock.MinWidth, size.Width - TerminalMinimum.Width));
        var previewHeight = Math.Max(TerminalMinimum.Height, FindBar.IsVisible ? FindBar.DesiredSize.Height : 0);
        SettingsDock.Height = stacked ? Math.Min(_preferredDockHeight, Math.Max(SettingsDock.MinHeight, size.Height - previewHeight)) : double.NaN;
        SettingsDock.BorderThickness = stacked ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
        DockGrip.HorizontalAlignment = stacked ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        DockGrip.VerticalAlignment = stacked ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        DockGrip.Width = stacked ? double.NaN : 6;
        DockGrip.Height = stacked ? 6 : double.NaN;
        DockGrip.Margin = stacked ? new Thickness(0, -3, 0, 0) : new Thickness(-3, 0, 0, 0);
        DockGrip.Cursor = new Cursor(stacked ? StandardCursorType.SizeNorthSouth : StandardCursorType.SizeWestEast);
    }

    /// <summary>Toggles the settings panel that docks beside the terminal.</summary>
    private void OpenSettings()
    {
        if (SettingsDock.IsVisible) { CloseSettings(); return; }
        if (_settingsView is null)
        {
            _settingsView = new SettingsView(_store, _settings);
            _settingsView.Saved += OnSettingsSaved;
            _settingsView.ProfileRenamed += _sessions.RenameProfile;
            _settingsView.CloseRequested += CloseSettings;
            SettingsHost.Content = _settingsView;
            BodyGrid.SizeChanged += (_, _) => { if (SettingsDock.IsVisible) FitSettingsDock(); };
            DockGrip.PointerPressed += (_, e) => { _draggingDock = true; e.Pointer.Capture(DockGrip); };
            DockGrip.PointerReleased += (_, e) => { _draggingDock = false; e.Pointer.Capture(null); };
            DockGrip.PointerMoved += (_, e) =>
            {
                if (!_draggingDock) return;
                var point = e.GetPosition(BodyGrid);
                if (StackSettings) _preferredDockHeight = Math.Max(160, BodyGrid.Bounds.Height - point.Y);
                else _preferredDockWidth = Math.Max(SettingsDock.MinWidth, BodyGrid.Bounds.Width - point.X);
                FitSettingsDock();
            };
        }
        FitSettingsDock();
        SettingsDock.IsVisible = true;
        if (_active?.Profile is { } profile) _settingsView.SelectProfile(profile.Name);
        Dispatcher.UIThread.Post(() => { if (SettingsDock.IsVisible) _settingsView.FocusNavigation(); }, DispatcherPriority.Loaded);
    }

    private void CloseSettings()
    {
        if (!SettingsDock.IsVisible) return;
        SettingsDock.IsVisible = false;
        _active?.Terminal?.Focus();
    }

    private void OnProfileRenamed(string oldName, Profile profile)
    {
        foreach (var tab in _tabs)
        {
            if (tab.Panes is not { } panes) continue;
            foreach (var pane in panes.Terminals.Where(p => p.Profile.Id == profile.Id))
                pane.ApplyProfile(profile);
            tab.Profile = panes.Active.Profile;
            if (tab.Profile.Name == profile.Name && string.IsNullOrWhiteSpace(panes.Active.LastTitle))
            {
                tab.Label.Text = tab.Title = profile.Name;
                if (tab == _active) Title = tab.Title;
            }
        }
        RefreshTabChrome();
    }

    private void OnSettingsSaved()
    {
        RebuildProfilesMenu();
        if (ProfileLauncher.IsVisible) RefreshLauncher();
        ApplyProfilesToTabs();
    }

    /// <summary>Open terminals pick up changed looks (matched by ID); their shells keep running.</summary>
    private void ApplyProfilesToTabs()
    {
        foreach (var t in _tabs)
        {
            if (t.Panes is null || t.Profile is null) continue;
            foreach (var pane in t.Panes.Terminals)
            {
                var fresh = Profiles.Find(pane.Profile.Id, pane.Profile.Name);
                if (fresh is not null && fresh != pane.Profile) pane.ApplyProfile(fresh);
            }
            t.Profile = t.Panes.Active.Profile;
            t.Accent = Color.TryParse(t.Profile.Accent, out var a) ? a : Color.Parse(Profile.DefaultAccent);
        }
        RefreshTabChrome();
    }

    private void CloseTab(TabItem tab)
    {
        var index = _tabs.IndexOf(tab);
        if (index < 0) return;                      // already closed (e.g. exit raced with the × button)

        if (tab.Profile is not null)
            _closedTabs.Push((tab.Profile, tab.Panes is { Child: not null } panes ? panes.Capture(false) : null));
        _tabs.RemoveAt(index);
        Tabs.Children.Remove(tab.Header);
        tab.Panes?.CloseAll();
        TerminalHost.Children.Remove(tab.Content);

        if (_tabs.Count == 0) { Close(); return; }
        UpdateTabWidths();
        if (tab == _active) Activate(_tabs[Math.Min(index, _tabs.Count - 1)]);
        UpdateMenuState();
    }

    private void SplitActive(bool sideBySide)
    {
        if (_active?.Panes is not { } panes) return;
        var current = panes.Active;
        var cwd = current.WorkingDirectory;
        panes.Split(sideBySide, cwd is null ? current.Profile : current.Profile with { Cwd = cwd });
    }

    /// <summary>Cmd+W: closes the active pane, or the tab when it has only one.</summary>
    private void CloseActive()
    {
        if (_active is null) return;
        if (_active.Panes is { } panes) panes.ClosePane(panes.Active);
        else CloseTab(_active);
    }

    private void FocusPane(int dx, int dy) => _active?.Panes?.FocusNeighbor(dx, dy);

    private void ReopenClosedTab()
    {
        if (_closedTabs.TryPop(out var closed)) NewTab(Profiles.Find(closed.Profile.Id, closed.Profile.Name) ?? closed.Profile, closed.Layout);
        UpdateMenuState();
    }

    private void SwitchBy(int delta)
    {
        if (_active is null || _tabs.Count < 2) return;
        var i = (_tabs.IndexOf(_active) + delta + _tabs.Count) % _tabs.Count;
        Activate(_tabs[i]);
    }

    /// <summary>Tabs share the available width (like Windows Terminal), within a min/max.</summary>
    private void UpdateTabWidths()
    {
        if (_tabs.Count == 0) return;
        var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
        double available = TabStripArea.Bounds.Width - TabBarContent.Margin.Left - TabBarContent.Margin.Right;
        foreach (var button in TabBarContent.Children.OfType<Button>().Where(b => b != TabListButton && b.IsVisible))
        {
            button.Measure(unbounded);
            available -= button.DesiredSize.Width;
        }
        TabListButton.IsVisible = available < _tabs.Count * TabMinWidth && _tabs.Count > 1;
        if (TabListButton.IsVisible)
        {
            TabListButton.Measure(unbounded);
            available -= TabListButton.DesiredSize.Width;
        }
        available = Math.Max(1, available);
        TabViewport.MaxWidth = available;
        var width = Math.Clamp(available / _tabs.Count, Math.Min(available, TabMinWidth), TabMaxWidth);
        foreach (var t in _tabs) t.Header.Width = Math.Max(0, width - 2);
        RevealActiveTab();
    }

    private void RevealActiveTab()
    {
        Dispatcher.UIThread.Post(() => _active?.Header.BringIntoView(), DispatcherPriority.Loaded);
    }

    private void MarkUsed(Profile p)
    {
        _recent.Remove(p.Name);
        _recent.Insert(0, p.Name);
    }

    // ---- busy / needs-attention tracking ----

    private bool IsPaneInView(TabItem tab, TerminalControl pane) =>
        IsActive && tab == _active && pane == tab.Terminal;

    private void RaiseAttention(TabItem tab, TerminalControl pane, string reason, bool alert, string? title = null, bool explicitNotice = false)
    {
        if (pane.IsClosed || IsPaneInView(tab, pane)) return;
        var body = reason;
        if (!explicitNotice && _settings.NotificationPreview)
        {
            var tail = NotificationText.Tail(pane.TailText(12));
            if (tail.Length > 0) body = $"{reason}: {tail}";
        }
        var label = string.IsNullOrWhiteSpace(pane.LastTitle) ? pane.Profile.Name : pane.LastTitle;
        if (tab.Panes is { HasSplits: true } panes)
            label = $"{label} · pane {panes.Terminals.ToList().IndexOf(pane) + 1}";
        pane.Activity.Attention = $"{label} — {body}";
        RefreshTabChrome();
        if (alert && _settings.Notifications)
        {
            var heading = string.IsNullOrEmpty(title) ? label : $"{label} — {title}";
            if (OperatingSystem.IsWindows())
                (_windowsNotification ??= new WindowsNotification()).Show(TryGetPlatformHandle()?.Handle ?? 0, heading, body);
            else Notifier.Show(heading, body);
        }
    }

    private void ActivityTick()
    {
        var now = DateTime.UtcNow;
        _pulse = !_pulse;
        var busy = false;
        foreach (var tab in _tabs)
        {
            if (tab.Panes is null) continue;
            foreach (var pane in tab.Panes.Terminals)
            {
                busy |= pane.Activity.IsBusy(now);
                if (pane.Activity.OnQuiet(now, _settings.NotifyAfterSeconds, () => pane.TailText(8)) is { } reason)
                    RaiseAttention(tab, pane, reason, alert: !IsActive || reason.StartsWith("may"));
            }
        }
        if (busy || _wasBusy) RefreshTabChrome();
        _wasBusy = busy;
    }

    private bool _wasBusy;

    // ---- profile launcher ----

    private void SetUpLauncher()
    {
        LauncherList.ItemTemplate = new FuncDataTemplate<Profile>((p, _) => BuildLauncherRow(p), supportsRecycling: false);

        LauncherSearch.TextChanged += (_, _) => RefreshLauncher();
        LauncherSearch.AddHandler(KeyDownEvent, OnLauncherKey, RoutingStrategies.Tunnel);
        LauncherBackdrop.PointerPressed += (_, _) => CloseLauncher();
        LauncherList.PointerReleased += (_, e) =>
        {
            var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
            if (item?.DataContext is Profile p) Launch(p);
        };
    }

    private Control BuildLauncherRow(Profile? p)
    {
        if (p is null) return new Panel();
        var accent = Color.TryParse(p.Accent, out var a) ? a : Color.Parse(Profile.DefaultAccent);

        var badge = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(accent),
            Child = new TextBlock
            {
                Text = p.Name[..1].ToUpperInvariant(),
                FontWeight = FontWeight.Bold, FontSize = 14,
                Foreground = new SolidColorBrush(Color.Parse("#141414")),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        text.Children.Add(new TextBlock { Text = p.Name, FontSize = 13.5, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
        ToolTip.SetTip(text, $"{p.Name}\n{p.Command}");
        text.Children.Add(new TextBlock
        {
            Text = p.Command, FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#8A8A8A")),
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 330,
        });

        var row = new DockPanel();
        if (p == Profiles.Default)
        {
            var tag = new Border
            {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2),
                Background = new SolidColorBrush(Color.Parse("#333337")),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "default", FontSize = 10.5, Foreground = new SolidColorBrush(Color.Parse("#B0B0B0")) },
            };
            DockPanel.SetDock(tag, Dock.Right);
            row.Children.Add(tag);
        }
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);
        row.Children.Add(text);
        return row;
    }

    private void OpenLauncher()
    {
        CloseFind();
        _palette.Close();
        LauncherSearch.Text = "";
        RefreshLauncher();
        ProfileLauncher.IsVisible = true;
        Dispatcher.UIThread.Post(() => LauncherSearch.Focus(), DispatcherPriority.Input);
    }

    private void CloseLauncher()
    {
        if (!ProfileLauncher.IsVisible) return;
        ProfileLauncher.IsVisible = false;
        _active?.Terminal?.Focus();
    }

    private void Launch(Profile profile)
    {
        CloseLauncher();
        NewTab(profile);
    }

    private void RefreshLauncher()
    {
        var items = FilterProfiles(LauncherSearch.Text ?? "");
        LauncherList.ItemsSource = items;
        LauncherList.SelectedIndex = items.Count > 0 ? 0 : -1;
        LauncherHint.Text = items.Count == 0 ? "No matching profiles · Esc to close" : "↑ ↓ to move   ·   Enter to open   ·   Esc to close";
    }

    private List<Profile> FilterProfiles(string query)
    {
        // Recently opened profiles first; otherwise the order they have in the file.
        var ordered = Profiles.Profiles
            .Select((p, i) => (p, rank: _recent.IndexOf(p.Name) is var r and >= 0 ? r : int.MaxValue, i))
            .OrderBy(x => x.rank).ThenBy(x => x.i)
            .Select(x => x.p).ToList();
        query = query.Trim();
        if (query.Length == 0) return ordered;

        return ordered
            .Select(p => (p, score: Math.Max(Score(query, p.Name) ?? -1, (Score(query, p.Command) / 2 ?? -1))))
            .Where(x => x.score >= 0)
            .OrderByDescending(x => x.score)                // stable: ties keep the recent/file order
            .Select(x => x.p).ToList();
    }

    /// <summary>Subsequence match ("pwsh" finds PowerShell); contiguous letters and a matching start score higher.</summary>
    private static int? Score(string query, string text)
    {
        int qi = 0, score = 0, last = -2;
        for (var i = 0; i < text.Length && qi < query.Length; i++)
        {
            if (char.ToLowerInvariant(text[i]) != char.ToLowerInvariant(query[qi])) continue;
            score += i == last + 1 ? 5 : 1;
            if (i == 0) score += 3;
            last = i;
            qi++;
        }
        return qi == query.Length ? score : null;
    }

    private void OnLauncherKey(object? sender, KeyEventArgs e)
    {
        var count = (LauncherList.ItemsSource as List<Profile>)?.Count ?? 0;
        switch (e.Key)
        {
            case Key.Down when count > 0:
                LauncherList.SelectedIndex = (LauncherList.SelectedIndex + 1) % count;
                LauncherList.ScrollIntoView(LauncherList.SelectedIndex);
                break;
            case Key.Up when count > 0:
                LauncherList.SelectedIndex = (LauncherList.SelectedIndex - 1 + count) % count;
                LauncherList.ScrollIntoView(LauncherList.SelectedIndex);
                break;
            case Key.Enter:
                if (LauncherList.SelectedItem is Profile p) Launch(p);
                break;
            case Key.Escape:
                CloseLauncher();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // ---- command palette, snippets, workspaces ----

    private TerminalControl? ActiveTerminal => _active?.Terminal;

    /// <summary>Terminal-aware actions for the Commands menu; the palette lists these too.</summary>
    private List<(string Title, Action Run)> CommandActions() =>
    [
        ("Previous Prompt", () => ActiveTerminal?.JumpToPrompt(false)),
        ("Next Prompt", () => ActiveTerminal?.JumpToPrompt(true)),
        ("Select Last Command Output", () => ActiveTerminal?.SelectLastOutput()),
        (ActiveTerminal?.LastCommand()?.Command is null ? "Copy Last Output as Markdown" : "Copy Last Command as Markdown", () => _ = CopyThenNotify(ActiveTerminal?.CopyLastCommandAsMarkdownAsync(), "Copied as Markdown")),
        ("Copy Selection as Markdown", () => _ = CopyThenNotify(ActiveTerminal?.CopySelectionAsMarkdownAsync(), "Copied selection as Markdown")),
        ("Save Transcript…", SaveTranscript),
        ("Zoom Pane (toggle)", () => _active?.Panes?.ToggleZoom()),
        ("Toggle Broadcast Input to All Panes", ToggleBroadcast),
        ("Detach Session", () => { if (_active?.Panes is { } panes && panes.Active.SessionId.HasValue) panes.ClosePane(panes.Active, detach: true); }),
        ("Toggle Keep Session Running After Window Closes", () =>
        {
            if (ActiveTerminal is not { SessionId: not null } pane) return;
            pane.KeepRunning = !pane.KeepRunning;
            ShowNotice(pane.KeepRunning ? "This session will keep running when the window closes." : "Closing the window will end this session.", false);
        }),
        ("Save Workspace…", () => _palette.Ask("Name this workspace", SaveWorkspace)),
        ("Save Snippet from Clipboard…", () => _palette.Ask("Name this snippet (saves what is on the clipboard)", name => _ = SaveSnippetAsync(name))),
        ("Open Snippets File", () => RunOpen("-t", SnippetsFile)),
        ("Open Workspaces File", () => { if (!System.IO.File.Exists(WorkspacesFile)) Library.Save(WorkspacesFile, new List<Workspace>()); RunOpen("-t", WorkspacesFile); }),
    ];

    private async Task CopyThenNotify(Task<bool>? task, string message)
    {
        if (task is null) return;
        ShowNotice(await task ? message : "Nothing to copy (shell integration marks are needed for command output)", error: false);
    }

    private void SaveTranscript()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_store.FilePath) ?? ".", "logs");
        var path = ActiveTerminal?.SaveTranscript(dir);
        ShowNotice(path is null ? "Nothing to save" : $"Transcript saved to {path}", error: path is null);
    }

    private void ToggleBroadcast()
    {
        _broadcastInput = !_broadcastInput;
        BroadcastBanner.IsVisible = _broadcastInput;
    }

    private async Task SaveSnippetAsync(string name)
    {
        var text = await (Clipboard?.TryGetTextAsync() ?? Task.FromResult<string?>(null));
        if (string.IsNullOrWhiteSpace(text)) { ShowNotice("The clipboard has no text to save", error: true); return; }
        Library.Upsert(SnippetsFile, new Snippet(name, text), s => s.Name);
        ShowNotice($"Saved snippet “{name}”", error: false);
    }

    private List<WorkspaceTab> CaptureTabs(bool includeSessionIds) =>
        _tabs.Where(t => t.Panes?.Terminals.Count > 0)
            .Select(t => new WorkspaceTab(t.Terminal!.Profile.Name, t.Terminal.WorkingDirectory ?? t.Terminal.Profile.Cwd,
                Layout: t.Panes!.Capture(includeSessionIds), Selected: t == _active, ProfileId: t.Terminal.Profile.Id)).ToList();

    private void SaveWorkspace(string name)
    {
        var tabs = CaptureTabs(includeSessionIds: false);
        if (tabs.Count == 0) return;
        Library.Upsert(WorkspacesFile, new Workspace(name, tabs), w => w.Name);
        ShowNotice($"Saved workspace “{name}” ({tabs.Count} tabs). Add \"Command\" entries in workspaces.json to auto-start tools.", error: false);
    }

    private void OpenWorkspace(Workspace ws, bool reconnect = false)
    {
        TabItem? selected = null;
        foreach (var wt in ws.Tabs)
        {
            if (wt is null) continue;
            var profile = ResolveShell(new ShellPane(wt.Profile, wt.Cwd, ProfileId: wt.ProfileId));
            var tab = NewTab(profile, wt.Layout, reconnect);
            if (wt.Selected) selected = tab;
            var target = tab.Terminal!;
            if (!reconnect && !string.IsNullOrWhiteSpace(wt.Command))
            {
                var command = wt.Command;
                // send once the shell shows its first prompt; shells without integration get it after 2.5 s
                var waited = 0;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                timer.Tick += (_, _) =>
                {
                    waited += 100;
                    if (target.IsClosed) timer.Stop();
                    else if (target.HasPrompt || waited >= 2500) { timer.Stop(); target.SendText(command, enter: true); }
                };
                timer.Start();
            }
        }
        if (selected is not null) Activate(selected);
    }

    /// <summary>Shows or hides the draw-time overlay on every terminal and keeps it refreshing while shown.</summary>
    private void ToggleFrameTiming()
    {
        FrameStats.Enabled = !FrameStats.Enabled;
        TerminalControl.RepaintEverything();
        if (!FrameStats.Enabled) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            if (!FrameStats.Enabled) { timer.Stop(); return; }
            TerminalControl.RepaintEverything();
        };
        timer.Start();
    }

    private void OpenPalette()
    {
        CloseFind();
        CloseLauncher();
        var items = new List<PaletteItem>
        {
            new("New Tab", ShortcutName("T", false), () => NewTab()),
            new("Split Pane Right", ShortcutName("D", false), () => SplitActive(true)),
            new("Split Pane Down", OperatingSystem.IsMacOS() ? ShortcutName("D", true) : ShortcutName("E", false), () => SplitActive(false)),
            new("Close Pane or Tab", ShortcutName("W", false), CloseActive),
            new("Reopen Closed Tab", ShortcutName("T", true), ReopenClosedTab),
            new("Find…", ShortcutName("F", false), OpenFind),
            new("Clear Screen and History", ShortcutName("K", false), () => ActiveTerminal?.ClearScreenAndHistory()),
            new("Zoom In", ZoomName("+"), () => ActiveTerminal?.Zoom(1)),
            new("Zoom Out", ZoomName("−"), () => ActiveTerminal?.Zoom(-1)),
            new("Actual Size", ZoomName("0"), () => ActiveTerminal?.ResetZoom()),
            new("Toggle Full Screen", "", ToggleFullScreen),
            new("Settings", "", OpenSettings),
            new("Reload Profiles", "", () => _store.ReloadNow()),
            new("Toggle Frame Timing", "debug", ToggleFrameTiming),
        };
        foreach (var session in _sessions.Detached)
        {
            var label = $"Attach Session: {session.Profile.Name} ({session.Id.ToString("N")[..8]})";
            items.Add(new PaletteItem(label, session.Emulator.Cwd ?? session.Profile.Cwd ?? "", () =>
            {
                if (!OpenDetached(session)) ShowNotice("This session has ended or is already attached.", false);
            }));
        }
        foreach (var (title, run) in CommandActions()) items.Add(new PaletteItem(title, "command", run));
        foreach (var p in Profiles.Profiles) items.Add(new PaletteItem($"New Tab: {p.Name}", "profile", () => NewTab(p)));
        foreach (var s in Library.Load<Snippet>(SnippetsFile))
        {
            var text = s.Text;
            items.Add(new PaletteItem($"Snippet: {s.Name}", "paste", () => ActiveTerminal?.SendText(text)));
        }
        foreach (var w in Library.Load<Workspace>(WorkspacesFile))
        {
            var ws = w;
            items.Add(new PaletteItem($"Workspace: {w.Name}", $"{w.Tabs.Count} tabs", () => OpenWorkspace(ws)));
        }
        _palette.Open(items);
    }

    private async Task<bool> ConfirmPasteAsync(string text)
    {
        if (!_settings.ConfirmMultilinePaste) return true;
        var lines = text.Split('\n');
        var preview = text.Replace("\r\n", "\n");

        var dialog = new Window
        {
            Title = "Paste multiple lines?", Width = 560, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(Color.Parse("#252526")),
        };
        var paste = new Button { Content = "Paste", IsDefault = true, Padding = new Thickness(18, 6) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(18, 6) };
        paste.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 12,
            Children =
            {
                new TextBlock { Text = $"This shell cannot tell a paste from typing, so each of the {lines.Length} lines will run as you paste it.", TextWrapping = TextWrapping.Wrap },
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#1E1E1E")), Padding = new Thickness(10), CornerRadius = new CornerRadius(8),
                    Child = new ScrollViewer { MaxHeight = 220, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                        Content = new SelectableTextBlock { Text = preview, TextWrapping = TextWrapping.Wrap,
                            FontFamily = new FontFamily("Cascadia Mono, Menlo, Consolas, monospace"), FontSize = 12,
                            Foreground = new SolidColorBrush(Color.Parse("#D4D4D4")) } },
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, paste } },
            },
        };
        return await dialog.ShowDialog<bool>(this);
    }

    // ---- macOS menu bar ----

    private void BuildAppMenu()
    {
        // App menu (the app name): Settings and reload. Quit and Hide are supplied by macOS/Avalonia.
        var settings = new NativeMenuItem("Settings…") { Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta) };
        settings.Click += (_, _) => OpenSettings();
        var reload = new NativeMenuItem("Reload Profiles");
        reload.Click += (_, _) => _store.ReloadNow();
        var about = new NativeMenuItem($"About {AppInfo.Name}");
        about.Click += (_, _) => _ = new AboutDialog().ShowDialog(this);
        // Avalonia may already have installed its default menu ("About Avalonia"); reuse and empty it so the
        // native exporter, which watches that instance, picks up our items instead.
        var app = Application.Current;
        var appMenu = app is null ? new NativeMenu() : NativeMenu.GetMenu(app) ?? new NativeMenu();
        appMenu.Items.Clear();
        appMenu.Items.Add(about);
        appMenu.Items.Add(new NativeMenuItemSeparator());
        appMenu.Items.Add(settings);
        appMenu.Items.Add(reload);
        appMenu.Items.Add(new NativeMenuItemSeparator());
        if (app is not null && NativeMenu.GetMenu(app) != appMenu) NativeMenu.SetMenu(app, appMenu);

    }

    private void BuildNativeMenus()
    {
        // Shell menu.
        var newTab = new NativeMenuItem("New Tab") { Gesture = new KeyGesture(Key.T, KeyModifiers.Meta) };
        newTab.Click += (_, _) => NewTab();
        var closeTab = new NativeMenuItem("Close Pane or Tab") { Gesture = new KeyGesture(Key.W, KeyModifiers.Meta) };
        closeTab.Click += (_, _) => CloseActive();
        _reopenItem = new NativeMenuItem("Reopen Closed Tab") { Gesture = new KeyGesture(Key.T, KeyModifiers.Meta | KeyModifiers.Shift) };
        _reopenItem.Click += (_, _) => ReopenClosedTab();
        _nextTabItem = new NativeMenuItem("Next Tab");
        _nextTabItem.Click += (_, _) => SwitchBy(1);
        _prevTabItem = new NativeMenuItem("Previous Tab");
        _prevTabItem.Click += (_, _) => SwitchBy(-1);

        var splitRight = new NativeMenuItem("Split Pane Right") { Gesture = new KeyGesture(Key.D, KeyModifiers.Meta) };
        splitRight.Click += (_, _) => SplitActive(true);
        var splitDown = new NativeMenuItem("Split Pane Down") { Gesture = new KeyGesture(Key.D, KeyModifiers.Meta | KeyModifiers.Shift) };
        splitDown.Click += (_, _) => SplitActive(false);
        var zoomPane = new NativeMenuItem("Zoom Pane") { Gesture = new KeyGesture(Key.Enter, KeyModifiers.Meta | KeyModifiers.Shift) };
        zoomPane.Click += (_, _) => _active?.Panes?.ToggleZoom();
        NativeMenuItem Focus(string name, Key key, int dx, int dy)
        {
            var item = new NativeMenuItem(name) { Gesture = new KeyGesture(key, KeyModifiers.Meta | KeyModifiers.Alt) };
            item.Click += (_, _) => FocusPane(dx, dy);
            return item;
        }

        var shell = new NativeMenu();
        shell.Items.Add(newTab);
        shell.Items.Add(splitRight);
        shell.Items.Add(splitDown);
        shell.Items.Add(zoomPane);
        shell.Items.Add(Focus("Focus Pane Left", Key.Left, -1, 0));
        shell.Items.Add(Focus("Focus Pane Right", Key.Right, 1, 0));
        shell.Items.Add(Focus("Focus Pane Up", Key.Up, 0, -1));
        shell.Items.Add(Focus("Focus Pane Down", Key.Down, 0, 1));
        shell.Items.Add(new NativeMenuItemSeparator());
        shell.Items.Add(closeTab);
        shell.Items.Add(_reopenItem);
        shell.Items.Add(new NativeMenuItemSeparator());
        shell.Items.Add(_nextTabItem);
        shell.Items.Add(_prevTabItem);

        _profilesMenu = new NativeMenu();
        RebuildProfilesMenu();

        var zoomIn = new NativeMenuItem("Zoom In") { Gesture = new KeyGesture(Key.OemPlus, KeyModifiers.Meta) };
        zoomIn.Click += (_, _) => _active?.Terminal?.Zoom(1);
        var zoomOut = new NativeMenuItem("Zoom Out") { Gesture = new KeyGesture(Key.OemMinus, KeyModifiers.Meta) };
        zoomOut.Click += (_, _) => _active?.Terminal?.Zoom(-1);
        var zoomReset = new NativeMenuItem("Actual Size") { Gesture = new KeyGesture(Key.D0, KeyModifiers.Meta) };
        zoomReset.Click += (_, _) => _active?.Terminal?.ResetZoom();
        var find = new NativeMenuItem("Find…") { Gesture = new KeyGesture(Key.F, KeyModifiers.Meta) };
        find.Click += (_, _) => OpenFind();
        var clear = new NativeMenuItem("Clear Screen and History") { Gesture = new KeyGesture(Key.K, KeyModifiers.Meta) };
        clear.Click += (_, _) => _active?.Terminal?.ClearScreenAndHistory();
        var fullScreen = new NativeMenuItem("Toggle Full Screen") { Gesture = new KeyGesture(Key.F, KeyModifiers.Meta | KeyModifiers.Control) };
        fullScreen.Click += (_, _) => ToggleFullScreen();
        var palette = new NativeMenuItem("Command Palette…") { Gesture = new KeyGesture(Key.P, KeyModifiers.Meta | KeyModifiers.Shift) };
        palette.Click += (_, _) => OpenPalette();
        var view = new NativeMenu();
        view.Items.Add(palette);
        view.Items.Add(new NativeMenuItemSeparator());
        view.Items.Add(find);
        view.Items.Add(clear);
        view.Items.Add(new NativeMenuItemSeparator());
        view.Items.Add(zoomIn);
        view.Items.Add(zoomOut);
        view.Items.Add(zoomReset);
        view.Items.Add(new NativeMenuItemSeparator());
        view.Items.Add(fullScreen);

        var commands = new NativeMenu();
        foreach (var (title, run) in CommandActions())
        {
            var item = new NativeMenuItem(title);
            item.Click += (_, _) => run();
            commands.Items.Add(item);
        }

        var bar = new NativeMenu();
        bar.Items.Add(new NativeMenuItem("Shell") { Menu = shell });
        bar.Items.Add(new NativeMenuItem("Commands") { Menu = commands });
        bar.Items.Add(new NativeMenuItem("View") { Menu = view });
        bar.Items.Add(new NativeMenuItem("Profiles") { Menu = _profilesMenu });
        NativeMenu.SetMenu(this, bar);
        UpdateMenuState();
    }

    /// <summary>Rebuilt whenever profiles.json changes, so the menu always matches the file.</summary>
    private void RebuildProfilesMenu()
    {
        if (_profilesMenu is null) return;
        _profilesMenu.Items.Clear();

        var choose = new NativeMenuItem("Choose Profile…") { Gesture = new KeyGesture(Key.O, KeyModifiers.Meta) };
        choose.Click += (_, _) => OpenLauncher();
        _profilesMenu.Items.Add(choose);
        _profilesMenu.Items.Add(new NativeMenuItemSeparator());

        foreach (var profile in Profiles.Profiles)
        {
            var item = new NativeMenuItem(profile == Profiles.Default ? $"{profile.Name} (default)" : profile.Name);
            item.Click += (_, _) => NewTab(profile);
            _profilesMenu.Items.Add(item);
        }

        _profilesMenu.Items.Add(new NativeMenuItemSeparator());
        var openSettings = new NativeMenuItem("Settings…");
        openSettings.Click += (_, _) => OpenSettings();
        _profilesMenu.Items.Add(openSettings);
        var open = new NativeMenuItem("Open profiles.json");
        open.Click += (_, _) => OpenProfilesFile();
        var reveal = new NativeMenuItem("Show in Finder");
        reveal.Click += (_, _) => RunOpen("-R", _store.FilePath);
        _profilesMenu.Items.Add(open);
        _profilesMenu.Items.Add(reveal);
    }

    private void UpdateMenuState()
    {
        if (_reopenItem is not null) _reopenItem.IsEnabled = _closedTabs.Count > 0;
        if (_nextTabItem is not null) _nextTabItem.IsEnabled = _tabs.Count > 1;
        if (_prevTabItem is not null) _prevTabItem.IsEnabled = _tabs.Count > 1;
    }

    private void OpenProfilesFile() => RunOpen("-t", _store.FilePath);   // -t: the default text editor

    /// <summary>Opens a file in the default editor ("-t") or reveals it in the file manager ("-R"), on any OS.</summary>
    private void RunOpen(string flag, string path)
    {
        try
        {
            ProcessStartInfo psi;
            if (OperatingSystem.IsMacOS()) { psi = new ProcessStartInfo("open") { UseShellExecute = false }; psi.ArgumentList.Add(flag); psi.ArgumentList.Add(path); }
            else if (OperatingSystem.IsWindows())
            {
                if (flag == "-R") { psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false }; psi.ArgumentList.Add("/select,"); psi.ArgumentList.Add(path); }
                else psi = new ProcessStartInfo(path) { UseShellExecute = true };
            }
            else { psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false }; psi.ArgumentList.Add(flag == "-R" ? System.IO.Path.GetDirectoryName(path) ?? path : path); }
            Process.Start(psi);
        }
        catch (Exception e)
        {
            ShowNotice($"Could not open {path}: {e.Message}", error: true);
        }
    }

    // ---- notices ----

    private void OnProfilesChanged()
    {
        RebuildProfilesMenu();
        if (ProfileLauncher.IsVisible) RefreshLauncher();
        _settingsView?.Reload();
        ApplyProfilesToTabs();
        if (_store.Messages.Count > 0) ShowNotice(string.Join("\n", _store.Messages), error: true);
        else ShowNotice("Profiles reloaded", error: false);
    }

    private void ShowNotice(string text, bool error)
    {
        NoticeText.Text = text;
        Notice.BorderBrush = new SolidColorBrush(Color.Parse(error ? "#C74E4E" : "#4A4A4A"));
        Notice.IsVisible = true;
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    // ---- window chrome and shortcuts ----

    private void OnTabBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // The empty part of the tab bar drags the window, like a title bar.
        if (!e.GetCurrentPoint(TabBar).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2) ToggleMaximize();
        else BeginMoveDrag(e);
    }

    private void ToggleMaximize()
    {
        if (WindowState == WindowState.FullScreen) return;
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private WindowState _beforeFullScreen;

    private void ToggleFullScreen()
    {
        if (WindowState == WindowState.FullScreen) WindowState = _beforeFullScreen;
        else
        {
            _beforeFullScreen = WindowState;
            WindowState = WindowState.FullScreen;
        }
    }

    // ---- remembered window size and position ----

    private sealed record SavedWindow(double Width, double Height, int X, int Y, bool Maximized);

    private string WindowStatePath => Path.Combine(Path.GetDirectoryName(_store.FilePath) ?? ".", "window.json");

    private string SessionFile => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_store.FilePath) ?? ".", "session.json");

    /// <summary>Remembers which tabs were open (profile and folder) so the next start can bring them back.</summary>
    private void SaveSession()
    {
        var tabs = CaptureTabs(includeSessionIds: true);
        Library.Save(SessionFile, tabs);
    }

    private bool RestoreSession()
    {
        if (!_settings.RestoreSession) return false;
        var tabs = Library.Load<WorkspaceTab>(SessionFile);
        if (tabs.Count == 0) return false;
        OpenWorkspace(new Workspace("last session", tabs), reconnect: true);
        return _tabs.Count > 0;
    }

    private void SaveWindowState()
    {
        try
        {
            // While maximized or full screen, keep the last normal size instead of the screen size.
            var previous = LoadWindowState();
            var normal = WindowState == WindowState.Normal;
            var state = new SavedWindow(
                normal ? Width : previous?.Width ?? Width, normal ? Height : previous?.Height ?? Height,
                normal ? Position.X : previous?.X ?? Position.X, normal ? Position.Y : previous?.Y ?? Position.Y,
                WindowState == WindowState.Maximized);
            Directory.CreateDirectory(Path.GetDirectoryName(WindowStatePath)!);
            File.WriteAllText(WindowStatePath, JsonSerializer.Serialize(state));
        }
        catch (Exception) { /* remembering the window is a nicety; never block closing */ }
    }

    private SavedWindow? LoadWindowState()
    {
        try { return JsonSerializer.Deserialize<SavedWindow>(File.ReadAllText(WindowStatePath)); }
        catch (Exception) { return null; }
    }

    private void RestoreWindowState()
    {
        if (LoadWindowState() is not { } w || w.Width < MinWidth || w.Height < MinHeight || w.Width > 10000 || w.Height > 10000) return;
        Width = w.Width;
        Height = w.Height;
        // Only restore the position if it is still on a connected screen (monitors come and go).
        var spot = new PixelPoint(w.X + 60, w.Y + 20);
        if (Screens.All.Any(s => s.WorkingArea.Contains(spot)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(w.X, w.Y);
        }
        if (w.Maximized) WindowState = WindowState.Maximized;
    }

    // ---- find bar ----

    private TerminalControl? _findTarget;
    private readonly DispatcherTimer _findRefresh = new() { Interval = TimeSpan.FromMilliseconds(180) };

    private void QueueFindRefresh(TerminalControl pane)
    {
        if (FindBar.IsVisible && pane == ActiveTerminal && !_findRefresh.IsEnabled && !string.IsNullOrEmpty(FindBox.Text))
            _findRefresh.Start();
    }

    private void SetUpFindBar()
    {
        _findRefresh.Tick += (_, _) =>
        {
            _findRefresh.Stop();
            if (FindBar.IsVisible) RunFind(true, true, preserveCurrent: true);
        };
        void FitFind()
        {
            var width = Math.Clamp(TerminalArea.Bounds.Width - 24, 1, 480);
            FindBar.Width = width;
            var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
            double toolsWidth = 0;
            foreach (var tool in FindTools.Children)
            {
                tool.Measure(unbounded);
                toolsWidth += tool.DesiredSize.Width;
            }
            bool stacked = width < FindBar.Padding.Left + FindBar.Padding.Right + FindBar.BorderThickness.Left
                + FindBar.BorderThickness.Right + FindBox.MinWidth + toolsWidth;
            Grid.SetColumnSpan(FindBox, stacked ? 2 : 1);
            Grid.SetColumn(FindTools, stacked ? 0 : 1);
            Grid.SetColumnSpan(FindTools, stacked ? 2 : 1);
            Grid.SetRow(FindTools, stacked ? 1 : 0);
        }
        FindBar.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && FindBar.IsVisible) FitFind();
        };
        FindBar.SizeChanged += (_, _) => { if (SettingsDock.IsVisible && StackSettings) FitSettingsDock(); };
        TerminalArea.SizeChanged += (_, _) => FitFind();
        FitFind();
        FindBox.TextChanged += (_, _) => RunFind(forward: true, restart: true);
        FindCase.IsCheckedChanged += (_, _) => RunFind(forward: true, restart: true);
        FindRegex.IsCheckedChanged += (_, _) => RunFind(forward: true, restart: true);
        FindNext.Click += (_, _) => RunFind(forward: true, restart: false);
        FindPrev.Click += (_, _) => RunFind(forward: false, restart: false);
        FindClose.Click += (_, _) => CloseFind();
        FindBar.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) { CloseFind(); e.Handled = true; }
            else if (e.Key == Key.Enter && FindBox.IsKeyboardFocusWithin) { RunFind(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift), restart: false); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
    }

    private void OpenFind()
    {
        if (_active?.Terminal is null) return;
        CloseLauncher();
        _palette.Close();
        FindBar.IsVisible = true;
        FindBox.Focus();
        FindBox.SelectAll();
        RunFind(forward: true, restart: true);
    }

    private void CloseFind()
    {
        if (!FindBar.IsVisible) return;
        FindBar.IsVisible = false;
        _findRefresh.Stop();
        _findTarget?.ClearFind();
        _findTarget = null;
        _active?.Terminal?.Focus();
    }

    private int _findRequest;

    private async void RunFind(bool forward, bool restart, bool preserveCurrent = false)
    {
        if (_active?.Terminal is not { } terminal) return;
        if (_findTarget != terminal)
        {
            _findTarget?.ClearFind();
            _findTarget = terminal;
            restart = true;
        }
        var query = FindBox.Text ?? "";
        if (preserveCurrent && terminal.IsFinding) { QueueFindRefresh(terminal); return; }
        var request = ++_findRequest;
        var (count, current) = await terminal.FindAsync(query, forward, restart, FindCase.IsChecked == true, FindRegex.IsChecked == true, preserveCurrent);
        if (request != _findRequest || _findTarget != terminal || !FindBar.IsVisible) return;
        FindCount.Text = terminal.FindError is not null ? "Regex error" : query.Length == 0 ? "" : count == 0 ? "No matches" : $"{current} of {count}";
        ToolTip.SetTip(FindCount, terminal.FindError);
        Avalonia.Automation.AutomationProperties.SetHelpText(FindBox, terminal.FindError ?? "");
    }

    private static string ZoomName(string key) => OperatingSystem.IsMacOS() ? "⌘" + key : "Ctrl+" + key;

    private static string ShortcutName(string key, bool secondary) => OperatingSystem.IsMacOS()
        ? $"⌘{(secondary ? "⇧" : "")}{(key == "P" ? "⇧" : "")}{key}"
        : $"Ctrl+Shift+{(secondary ? "Alt+" : "")}{key}";

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        // Esc closes the settings panel, but only when the keyboard is inside it (terminal apps need their Esc).
        if (e.Key == Key.Escape && SettingsDock.IsVisible
            && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual focused && SettingsDock.IsVisualAncestorOf(focused))
        {
            CloseSettings();
            e.Handled = true;
            return;
        }

        var m = e.KeyModifiers;
        var shift = m.HasFlag(KeyModifiers.Shift);

        // Ctrl+Tab / Ctrl+Shift+Tab work everywhere.
        if (e.Key == Key.Tab && m.HasFlag(KeyModifiers.Control))
        {
            SwitchBy(shift ? -1 : 1);
            e.Handled = true;
            return;
        }

        if (!OperatingSystem.IsMacOS() && m == KeyModifiers.Alt && !SettingsDock.IsKeyboardFocusWithin &&
            !_palette.IsVisible && !ProfileLauncher.IsVisible && !FindBar.IsKeyboardFocusWithin &&
            e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            FocusPane(e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F11) { ToggleFullScreen(); e.Handled = true; return; }
        if (!OperatingSystem.IsMacOS() && m == KeyModifiers.Control && _active?.Terminal is { } term)
        {
            switch (e.Key)
            {
                case Key.OemPlus or Key.Add: term.Zoom(1); e.Handled = true; return;
                case Key.OemMinus or Key.Subtract: term.Zoom(-1); e.Handled = true; return;
                case Key.D0 or Key.NumPad0: term.ResetZoom(); e.Handled = true; return;
            }
        }
        if (!OperatingSystem.IsMacOS() && m == (KeyModifiers.Control | KeyModifiers.Shift) && _active?.Terminal is { } term2)
        {
            if (e.Key == Key.F) { OpenFind(); e.Handled = true; return; }
            if (e.Key == Key.K) { term2.ClearScreenAndHistory(); e.Handled = true; return; }
        }

        // Ctrl+, opens settings on Windows/Linux (Cmd+, is the menu item on macOS).
        if (!OperatingSystem.IsMacOS() && e.Key == Key.OemComma && m == KeyModifiers.Control)
        {
            OpenSettings();
            e.Handled = true;
            return;
        }

        // macOS: Cmd+key, with Shift as the "second" variant.
        // Windows/Linux: Ctrl+Shift+key, with Alt as the "second" variant (plain Ctrl+T/W belong to the shell).
        var mac = OperatingSystem.IsMacOS();
        var primary = mac ? m.HasFlag(KeyModifiers.Meta) : m.HasFlag(KeyModifiers.Control) && shift;
        if (!primary) return;
        var secondary = mac ? shift : m.HasFlag(KeyModifiers.Alt);

        switch (e.Key)
        {
            // On macOS these four are menu-bar items (the menu owns the key equivalents).
            case Key.T when !mac && secondary: ReopenClosedTab(); break;
            case Key.T when !mac: NewTab(); break;
            case Key.P when !mac: OpenPalette(); break;
            case Key.O when !mac: OpenLauncher(); break;
            case Key.W when !mac: CloseActive(); break;
            case Key.Enter when !mac: _active?.Panes?.ToggleZoom(); break;
            case Key.D when !mac: SplitActive(true); break;
            case Key.E when !mac: SplitActive(false); break;
            case Key.OemOpenBrackets when mac && shift: SwitchBy(-1); break;
            case Key.OemCloseBrackets when mac && shift: SwitchBy(1); break;
            case >= Key.D1 and <= Key.D9:
                var n = e.Key - Key.D1;
                if (secondary) { if (n < Profiles.Profiles.Count) NewTab(Profiles.Profiles[n]); }
                else if (n < _tabs.Count) Activate(_tabs[n]);
                break;
            default: return;
        }
        e.Handled = true;
    }
}
