using Avalonia.Input.Platform;
using MyConsole.Rendering;
using MyConsole.Sessions;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using MyConsole.Profiles;
using MyConsole.Terminal;

namespace MyConsole;

/// <summary>Draws a <see cref="TerminalSession"/>'s screen and turns keyboard input into bytes for the shell.</summary>
public sealed partial class TerminalControl : Control
{
    private const string NerdFonts = "FiraCode Nerd Font Mono, JetBrainsMono Nerd Font Mono, MesloLGS NF";
    private static readonly string FallbackFonts = OperatingSystem.IsWindows()
        ? $"Cascadia Mono, Consolas, {NerdFonts}, monospace"
        : $"{NerdFonts}, Menlo, Consolas, DejaVu Sans Mono, monospace";

    /// <summary>Inner padding around the text grid, so glyphs and the cursor don't touch the pane edges.</summary>
    private double PadX => SnapToPixel(Padding);
    private double PadY => SnapToPixel(Math.Round(Padding * 0.75));

    /// <summary>Space between the text and the pane edge, in pixels (the vertical gap is three quarters of it). Set from Settings.</summary>
    public static double Padding { get; set; } = 8;

    private readonly TerminalTextCache _textCache = new();
    private readonly Dictionary<(bool Bold, bool Italic), Typeface> _typefaces = new();
    private readonly Dictionary<Color, SolidColorBrush> _brushes = new();
    private readonly SessionHost _host;
    private readonly Guid? _restoreId;
    private SessionAttachment? _session;
    internal Guid? SessionId => _session?.Session.Id;
    internal PaneTask? WorkspaceTask { get; private set; }
    internal bool KeepsExitTranscript => WorkspaceTask is not null || _session?.Session.RecoveredExit == true;
    internal int? TaskExitCode => KeepsExitTranscript && _session?.Session.Completion is { IsCompletedSuccessfully: true } done ? done.Result : null;
    internal bool KeepRunning { get; set; }
    private Color[]? _ansi;                        // the profile's theme colors, or null for the built-in palette
    private double _cellW = 8, _cellH = 17;
    internal Size MinimumPreviewSize => new(32 * _cellW + 2 * PadX, 3 * _cellH + 2 * PadY);
    private PixelSize _cellPixels = new(8, 17);
    private double _renderScale = 1;
    private int _cols = 80, _rows = 24;
    private int _invalidatePending;
    private Profile _profile = null!;
    private Color _defaultFg, _defaultBg;
    private Color? _cursorColor;
    private FontFamily _font = new(FallbackFonts);
    private double _fontSize = Profile.DefaultFontSize;
    private ScrollViewer? _startError;
    private readonly BackgroundLayer _layer = new();
    private int _viewOffset, _lastSb;                       // lines scrolled back from the live screen
    private double _wheelAcc;
    private (int Line, int Col)? _dragAnchor, _selStart, _selEnd;   // selection, in whole-history line numbers
    private bool _selecting;
    private int _mouseButtonDown = -1;
    private (int Row, int Col) _lastMouseCell = (-1, -1);
    private static readonly Color SelectionColor = Color.FromRgb(0x2F, 0x5F, 0xA8);
    private double _zoom;                                         // font size change from Cmd +/- (not saved)
    private bool _cursorOn = true;
    private readonly Avalonia.Threading.DispatcherTimer _blinkTimer = new() { Interval = TimeSpan.FromMilliseconds(530) };
    private DateTime _bellUntil;
    private Dictionary<int, List<(int Col, int Len, int Index)>>? _matchesByLine;
    private List<(int Line, int Col, int Len)> _matchList = [];
    private int _matchIndex = -1;
    private static readonly Regex UrlPattern = new(@"https?://[^\s<>""'`]+", RegexOptions.Compiled);
    private TerminalEmulator? _preview;      // set for settings-page previews: fixed sample text, no shell

    public event Action<string>? TitleChanged;

    /// <summary>The most recent title the program set (empty if none).</summary>
    public string LastTitle => TaskExitCode is { } code ? $"{WorkspaceTask?.Name ?? Profile.Name} · exit {code}" : WorkspaceTask?.Name ?? _session?.Emulator.Title ?? "";
    public event Action? ShellExited;
    internal bool IsClosed { get; private set; }
    internal PaneActivity Activity { get; } = new();

    /// <summary>New output arrived (coalesced, on the UI thread).</summary>
    public event Action? OutputReceived;
    internal event Action? GridResized;

    /// <summary>The program rang the bell.</summary>
    public event Action? BellRang;

    /// <summary>The program asked for a desktop notification (title may be empty).</summary>
    public event Action<string, string>? NotificationRequested;

    /// <summary>Shell integration reported that a command ended: exit code and how long it ran.</summary>
    public event Action<int?, TimeSpan>? CommandFinished;

    private int _outputPending;

    private void OnSessionOutput()
    {
        RequestRepaint();
        if (System.Threading.Interlocked.Exchange(ref _outputPending, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            System.Threading.Interlocked.Exchange(ref _outputPending, 0);
            if (!IsClosed) { _accessibility?.Changed(); OutputReceived?.Invoke(); }
        }, DispatcherPriority.Background);
    }

    /// <summary>The last few non-empty lines on screen, for spotting prompts that wait for an answer.</summary>
    public string TailText(int lines)
    {
        var emu = _session?.Emulator;
        if (emu is null) return "";
        var found = new List<string>();
        lock (emu.SyncRoot)
        {
            var buf = emu.Buffer;
            for (var r = buf.Rows - 1; r >= 0 && found.Count < lines; r--)
            {
                var text = LineText(buf, buf.ScrollbackCount + r).TrimEnd();
                if (text.Length > 0) found.Add(text);
            }
        }
        found.Reverse();
        return string.Join("\n", found);
    }

    /// <summary>True once the shell has drawn its first integrated prompt (ready to accept a command).</summary>
    public bool HasPrompt => _session?.Emulator.Marks.Count > 0;

    public bool HasShellIntegration => _session?.Emulator.HasShellIntegration ?? false;

    public Profile Profile => _profile;

    private bool _dimmed;

    /// <summary>True for panes that are not the active one in a split tab: drawn slightly darker.</summary>
    public bool Dimmed
    {
        get => _dimmed;
        set { if (_dimmed == value) return; _dimmed = value; Repaint(); }
    }

    /// <summary>The terminal's background; the tab uses it so the active tab blends into the screen.</summary>
    public Color DefaultBackground => _defaultBg;

    public TerminalControl(Profile profile) : this(profile, new SessionHost()) { }

    internal TerminalControl(Profile profile, SessionHost host, Guid? restoreId = null, PaneTask? task = null)
    {
        _host = host;
        _restoreId = restoreId;
        WorkspaceTask = task;
        Focusable = true;
        ClipToBounds = true;
        TextOptions.SetTextRenderingMode(this, OperatingSystem.IsWindows() ? TextRenderingMode.Antialias : TextRenderingMode.SubpixelAntialias);
        if (OperatingSystem.IsWindows()) TextOptions.SetBaselinePixelAlignment(this, BaselinePixelAlignment.Aligned);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnDrop);
        lock (Live) { Live.RemoveAll(w => !w.TryGetTarget(out _)); Live.Add(new WeakReference<TerminalControl>(this)); }
        _blinkTimer.Tick += (_, _) =>
        {
            if (_viewOffset != 0 || _session?.Emulator is not { CursorVisible: true, CursorBlink: true }) return;
            _cursorOn = !_cursorOn;
            Repaint();
        };
        _text = new DrawLayer(RenderText);
        VisualChildren.Add(_text);
        _effectTimer.Tick += (_, _) =>
        {
            foreach (var layer in _effectVisuals)
                if (layer.Drawing.IsVisible && RenderEffects.Interval(layer.Effect) is not null) layer.Drawing.InvalidateVisual();
        };
        _layer.Invalidated += RequestBackdrop;
        ApplyProfile(profile);
    }

    /// <summary>A non-interactive control that shows sample output in a profile's look (used by the settings page).</summary>
    public static TerminalControl CreatePreview(Profile profile) => CreatePreview(profile, PreviewText);

    public static TerminalControl CreatePreview(Profile profile, string text)
    {
        var c = new TerminalControl(profile) { Focusable = false, IsHitTestVisible = false };
        c._preview = new TerminalEmulator(64, Math.Max(11, 1 + text.Count(ch => ch == '\n')));
        c._preview.Feed(System.Text.Encoding.UTF8.GetBytes(text));
        c.InvalidateMeasure();
        return c;
    }

    private const string PreviewText =
        "\e[1;32mmax@mac\e[0m:\e[1;34m~/projects\e[0m$ ls --color\r\n" +
        "\e[34mdocs\e[0m  \e[34msrc\e[0m  \e[32mbuild.sh\e[0m  README.md  \e[31marchive.zip\e[0m\r\n" +
        "\e[1;32mmax@mac\e[0m:\e[1;34m~/projects\e[0m$ echo colors\r\n" +
        "\e[30;47m blk \e[31m red \e[32m grn \e[33m yel \e[34m blu \e[35m mag \e[36m cyn \e[0m\r\n" +
        "\e[90m gry \e[91m red \e[92m grn \e[93m yel \e[94m blu \e[95m mag \e[96m cyn \e[0m\r\n" +
        "\e[1mbold\e[0m \e[3mitalic\e[0m \e[4munderline\e[0m \e[7minverse\e[0m \e[9mstrike\e[0m\r\n" +
        "Unicode: é ñ ü → ✓ ─│┌┐└┘\r\n" +
        "\e[1;32mmax@mac\e[0m:\e[1;34m~/projects\e[0m$ ";

    /// <summary>
    /// Re-applies a profile's appearance (font, colors, background media) to this control. A running shell is
    /// not restarted, so changes to the command itself only affect new tabs.
    /// </summary>
    public void ApplyProfile(Profile profile)
    {
        _profile = profile;
        _accessibility?.Changed();
        var theme = Themes.Find(profile.Theme);
        _ansi = theme?.AnsiColors;
        _defaultFg = Color.TryParse(profile.Foreground, out var fg) ? fg : theme is null ? TerminalPalette.DefaultForeground : Color.Parse(theme.Foreground);
        _defaultBg = Color.TryParse(profile.Background, out var bg) ? bg : theme is null ? TerminalPalette.DefaultBackground : Color.Parse(theme.Background);
        _cursorColor = Color.TryParse(profile.CursorColor, out var cc) ? cc : theme is null ? null : Color.Parse(theme.Cursor);
        _fontSize = Math.Clamp(profile.FontSize + _zoom, Profile.MinFontSize, Profile.MaxFontSize);
        _font = new FontFamily(string.IsNullOrWhiteSpace(profile.FontFamily) ? FallbackFonts : $"{profile.FontFamily}, {FallbackFonts}");
        _typefaces.Clear();
        _brushes.Clear();
        MeasureCell();
        _layer.Apply(profile);
        _effects = RenderEffects.For(profile);
        RebuildEffectVisuals();
        UpdateEffectTimer();
        InvalidateMeasure();
        InvalidateArrange();     // the grid size depends on the cell size, so recompute columns and rows
        RepaintAll();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        _preview is null ? base.MeasureOverride(availableSize)
                         : new Size(_preview.Buffer.Cols * _cellW + 2 * PadX, _preview.Buffer.Rows * _cellH + 2 * PadY);

    /// <summary>Tells the control whether its tab is showing; a hidden tab stops its background video.</summary>
    public void SetShown(bool shown) { _shown = shown; _layer.SetActive(shown); UpdateEffectTimer(); }

    /// <summary>Animated effects repaint on a timer, but only while this terminal is actually on screen.</summary>
    private void UpdateEffectTimer()
    {
        var inactive = VisualRoot is Window { IsActive: false };
        foreach (var layer in _effectVisuals)
        {
            if (layer.Animation is null) continue;
            var backdrop = RenderEffects.Interval(layer.Effect) is null ? null : (ICompositorBackdrop)layer.Effect;
            layer.Animation.Configure(backdrop, _defaultFg, _shown && !IsClosed, inactive);
            layer.Drawing.IsVisible = layer.Animation.ComposedEffect is null;
        }
        var interval = _effectVisuals.Where(layer => layer.Drawing.IsVisible)
            .Select(layer => RenderEffects.Interval(layer.Effect)).OfType<TimeSpan>().DefaultIfEmpty(TimeSpan.Zero).Min();
        _effectTimer.Stop();
        if (interval == TimeSpan.Zero || !_shown || VisualRoot is null) return;
        _effectTimer.Interval = inactive ? interval * 3 : interval;   // a window you are not looking at animates slowly
        _effectTimer.Start();
    }

    // ---- lifecycle ----

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is Window w)
        {
            _window = w;
            w.Activated += OnWindowActivity;
            w.Deactivated += OnWindowActivity;
            w.ScalingChanged += OnScalingChanged;
        }
        _layer.SetActive(_shown);
        UpdateEffectTimer();
        MeasureCell();
        InvalidateArrange();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        RestartBlink(forceRepaint: true);
        if (_session?.Emulator.FocusReporting == true) _session.Send([0x1B, (byte)'[', (byte)'I']);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        if (_session?.Emulator.FocusReporting == true) _session.Send([0x1B, (byte)'[', (byte)'O']);
        _blinkTimer.Stop();
        _cursorOn = true;
        Repaint();
    }

    private void RestartBlink(bool forceRepaint = false)
    {
        bool wasOff = !_cursorOn;
        _cursorOn = true;
        _blinkTimer.Stop();
        if (_preview is null) _blinkTimer.Start();
        if (wasOff || forceRepaint) Repaint();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _blinkTimer.Stop();
        _effectTimer.Stop();
        if (_window is { } win)
        {
            win.Activated -= OnWindowActivity;
            win.Deactivated -= OnWindowActivity;
            win.ScalingChanged -= OnScalingChanged;
            _window = null;
        }
        _layer.SetActive(false);
    }

    internal void CloseSession(bool detach = false)
    {
        if (IsClosed) return;
        IsClosed = true;
        ClearFind();
        var session = _session;
        _session = null;
        if (session is not null)
        {
            session.Session.Changed -= OnSessionOutput;
            session.Session.Exited -= OnShellExit;
            session.Emulator.Notification -= OnNotification;
            session.Emulator.CommandFinished -= OnCommandFinished;
            session.Emulator.ClipboardWrite -= OnClipboardWrite;
            session.Emulator.Bell -= OnBell;
            session.Emulator.TitleChanged -= OnTitleChanged;
            if (detach) session.Dispose(); else session.Terminate();
        }
        _blinkTimer.Stop();
        _effectTimer.Stop();
        _syncRepaintTimer?.Stop();
        foreach (var layer in _effectVisuals) layer.Animation?.Configure(null, _defaultFg, false, false);
        _rowCache = [];
        _textCache.Clear();
        _layer.Dispose();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        void ArrangeLayer(Control layer) { layer.Measure(finalSize); layer.Arrange(new Rect(finalSize)); }
        ArrangeLayer(_text);
        foreach (var layer in _effectVisuals)
        {
            ArrangeLayer(layer.Drawing);
            if (layer.Animation is not null) ArrangeLayer(layer.Animation);
        }
        _frameDirty = true;
        if (_startError is not null) { _startError.Measure(finalSize); _startError.Arrange(new Rect(finalSize)); }
        if (_preview is not null) return size;
        // Count whole device pixels so an exactly fitting row survives fractional display scales.
        var width = (int)Math.Round((finalSize.Width - 2 * PadX) * _renderScale);
        var height = (int)Math.Round((finalSize.Height - 2 * PadY) * _renderScale);
        if (width < _cellPixels.Width || height < _cellPixels.Height) return size;
        var cols = Math.Max(2, width / _cellPixels.Width);
        var rows = height / _cellPixels.Height;

        if (cols != _cols || rows != _rows)
        {
            _cols = cols; _rows = rows;
            if (_session is { } session)
            {
                var buffer = session.Emulator.Buffer;
                (int Line, int Col)[]? points = _viewOffset > 0 || _selStart.HasValue || _dragAnchor.HasValue
                    ? [(Math.Max(0, buffer.ScrollbackCount - _viewOffset), 0), _selStart ?? default, _selEnd ?? default, _dragAnchor ?? default] : null;
                session.Resize(cols, rows, points);
                _lastSb = buffer.ScrollbackCount;
                if (points is not null)
                {
                    if (_viewOffset > 0) _viewOffset = Math.Clamp(_lastSb - points[0].Line, 0, _lastSb);
                    int last = _lastSb + rows - 1;
                    if (_selStart.HasValue) _selStart = (Math.Min(last, points[1].Line), points[1].Col);
                    if (_selEnd.HasValue) _selEnd = (Math.Min(last, points[2].Line), points[2].Col);
                    if (_dragAnchor.HasValue) _dragAnchor = (Math.Min(last, points[3].Line), points[3].Col);
                }
            }
            _accessibility?.Changed();
            GridResized?.Invoke();
            Repaint();
        }
        return size;
    }

    internal void StartSession(SessionAttachment? attachment = null)
    {
        if (IsClosed || _session is not null) return;
        if (_startError is not null) { VisualChildren.Remove(_startError); LogicalChildren.Remove(_startError); _startError = null; }
        try
        {
            attachment ??= _restoreId is { } id ? _host.TryAttach(id) : null;
            if (attachment is null) _session = _host.Create(_profile, _cols, _rows, ObserveSession, WorkspaceTask);
            else
            {
                _session = attachment;
                WorkspaceTask = attachment.Session.Task;
                ObserveSession(attachment.Session);
                if (_profile.Id != attachment.Session.Profile.Id)
                    ApplyProfile(attachment.Session.Profile);
            }
        }
        catch (Exception e)
        {
            // Show why (bad path, missing executable...) instead of leaving an empty tab with no clue.
            _startError = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = new SelectableTextBlock { Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap,
                    Foreground = BrushFor(Color.Parse("#F14C4C")), FontFamily = _font, FontSize = _fontSize,
                    Text = $"Could not start {WorkspaceTask?.Name ?? _profile.Name} ({WorkspaceTask?.Executable ?? _profile.Command}).\n{e.Message}" }
            };
            LogicalChildren.Add(_startError);
            VisualChildren.Add(_startError);
            InvalidateArrange();
            Repaint();
            return;
        }
        if (_session.Session.Completion.IsCompleted) OnShellExit();
        if (_session.Emulator.Title.Length > 0) OnTitleChanged();
        // A reattached terminal can already have a different grid size.
        if (Bounds.Width >= _cellW + 2 * PadX && Bounds.Height >= _cellH + 2 * PadY)
        {
            if (_session.Emulator.Buffer.Cols != _cols || _session.Emulator.Buffer.Rows != _rows)
                _session.Resize(_cols, _rows);
        }
        else
        {
            _cols = _session.Emulator.Buffer.Cols;
            _rows = _session.Emulator.Buffer.Rows;
        }
        MeasureCell();
        Repaint();
    }

    private void ObserveSession(TerminalSession session)
    {
        session.Changed += OnSessionOutput;
        session.Exited += OnShellExit;
        session.Emulator.Notification += OnNotification;
        session.Emulator.CommandFinished += OnCommandFinished;
        session.Emulator.ClipboardWrite += OnClipboardWrite;
        session.Emulator.Bell += OnBell;
        session.Emulator.TitleChanged += OnTitleChanged;
    }

    private void OnShellExit() => Dispatcher.UIThread.Post(() => { if (!IsClosed) { if (KeepsExitTranscript) TitleChanged?.Invoke(LastTitle); ShellExited?.Invoke(); } });
    private void OnNotification(string title, string body) =>
        Dispatcher.UIThread.Post(() => { if (!IsClosed) NotificationRequested?.Invoke(title, body); });
    private void OnCommandFinished(PromptMark mark) =>
        Dispatcher.UIThread.Post(() => { if (!IsClosed) CommandFinished?.Invoke(mark.ExitCode, mark.Duration ?? TimeSpan.Zero); });
    private void OnClipboardWrite(string text) => Dispatcher.UIThread.Post(async () =>
    {
        if (!IsClosed && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    });
    private void OnBell() => Dispatcher.UIThread.Post(() =>
    {
        if (IsClosed) return;
        BellRang?.Invoke();
        _bellUntil = DateTime.UtcNow.AddMilliseconds(140);
        Repaint();
        DispatcherTimer.RunOnce(Repaint, TimeSpan.FromMilliseconds(160));
    });
    private void OnTitleChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (_session is not null) TitleChanged?.Invoke(LastTitle);
    });

    private DispatcherTimer? _syncRepaintTimer;

    private void RequestRepaint()
    {
        // Coalesce bursts of output and video frames into one repaint per UI frame.
        if (System.Threading.Interlocked.Exchange(ref _invalidatePending, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            System.Threading.Interlocked.Exchange(ref _invalidatePending, 0);
            RepaintWhenReady();
        }, DispatcherPriority.Render);
    }

    private void RepaintWhenReady()
    {
        if (IsClosed) return;
        if (_session?.Emulator.SynchronizedOutput != true)
        {
            _syncRepaintTimer?.Stop();
            Repaint();
            return;
        }
        // A TUI may send many chunks before releasing its synchronized frame. One timer covers
        // a missing release. A release arriving through the PTY can repaint immediately.
        if (_syncRepaintTimer is null)
        {
            _syncRepaintTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _syncRepaintTimer.Tick += (_, _) => RepaintWhenReady();
        }
        if (!_syncRepaintTimer.IsEnabled) _syncRepaintTimer.Start();
    }

    // ---- rendering ----

    private Typeface TypefaceFor(bool bold, bool italic)
    {
        if (!_typefaces.TryGetValue((bold, italic), out var tf))
            _typefaces[(bold, italic)] = tf = new Typeface(_font,
                italic ? FontStyle.Italic : FontStyle.Normal,
                bold ? FontWeight.Bold : OperatingSystem.IsWindows() ? FontWeight.Normal : FontWeight.Medium);
        return tf;
    }

    private SolidColorBrush BrushFor(Color c)
    {
        if (!_brushes.TryGetValue(c, out var b)) _brushes[c] = b = new SolidColorBrush(c);
        return b;
    }

    private FormattedText Format(string text, Typeface tf, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, _fontSize, brush);

    private double SnapToPixel(double value) => Math.Round(value * _renderScale) / _renderScale;

    private void OnScalingChanged(object? sender, EventArgs e)
    {
        MeasureCell();
        InvalidateMeasure();
        InvalidateArrange();
        RepaintAll();
    }

    private void MeasureCell()
    {
        _rowCache = [];
        var ft = Format("M", TypefaceFor(false, false), Brushes.White);
        // Snap the cell to whole device pixels so glyphs land on the pixel grid instead of being blurred between pixels.
        _renderScale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var width = Math.Max(1, (int)Math.Round(ft.WidthIncludingTrailingWhitespace * _renderScale));
        var height = Math.Max(1, (int)Math.Ceiling(ft.Height * _renderScale));
        _cellPixels = new PixelSize(width, height);
        _cellW = width / _renderScale;
        _cellH = height / _renderScale;
        _textCache.Reset(_fontSize, _cellW);
        if (_session is { } session) session.SetCellPixels(width, height);
    }

    private IReadOnlyList<IRenderEffect> _effects = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Avalonia.Threading.DispatcherTimer _effectTimer = new();
    private bool _shown = true;
    private Window? _window;
    private void OnWindowActivity(object? sender, EventArgs e) => UpdateEffectTimer();

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<InlineImage, Avalonia.Media.Imaging.Bitmap?> _bitmaps = new();

    private void DrawImages(DrawingContext ctx, TerminalEmulator emu)
    {
        lock (emu.SyncRoot)
        {
            if (emu.Images.Count == 0) return;
            var buf = emu.Buffer;
            var top = buf.ScrollbackCount - _viewOffset;
            foreach (var image in emu.Images)
            {
                var line = buf.HistoryLine(image.Line);
                if (line < 0 || line + image.Rows <= top || line >= top + _rows) continue;
                if (!_bitmaps.TryGetValue(image, out var bitmap))
                {
                    try { bitmap = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(image.Data)); }
                    catch (Exception) { bitmap = null; }              // corrupt data: leave the reserved rows blank
                    _bitmaps.Add(image, bitmap);
                }
                if (bitmap is null) continue;
                ctx.DrawImage(bitmap, new Rect(PadX, PadY + (line - top) * _cellH, image.Cols * _cellW, image.Rows * _cellH));
            }
        }
    }
}
