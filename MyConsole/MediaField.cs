using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using MyConsole.Profiles;

namespace MyConsole;

/// <summary>Settings for one background picture or video: file, opacity and fit.</summary>
public sealed class MediaField : StackPanel
{
    private readonly TextBox _path = new() { PlaceholderText = "none", MinHeight = 30, MinWidth = 260 };
    private readonly Slider _opacity = new() { Minimum = 0, Maximum = 1, Value = 0.35, Width = 180, TickFrequency = 0.05, IsSnapToTickEnabled = true };
    private readonly TextBlock _opacityText = new() { Width = 40, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _fit = new() { ItemsSource = Enum.GetValues<MediaFit>(), SelectedItem = MediaFit.Cover, MinWidth = 130, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    private readonly FilePickerFileType _kind;
    private readonly string _title;
    private bool _updating;

    public event Action<BackgroundMedia?>? ValueChanged;

    public MediaField(string title, string kindName, IReadOnlyList<string> patterns)
    {
        _title = title;
        _kind = new FilePickerFileType(kindName) { Patterns = patterns };
        Spacing = 8;

        var browse = new Button { Content = "Browse…" };
        var clear = new Button { Content = "Clear" };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _path, browse, clear } };
        var options = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10,
            Children = { new TextBlock { Text = "Opacity", FontSize = 12, Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#8A8A8A")), VerticalAlignment = VerticalAlignment.Center }, _opacity, _opacityText,
                         new TextBlock { Text = "Fit", FontSize = 12, Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#8A8A8A")), VerticalAlignment = VerticalAlignment.Center, Margin = new Avalonia.Thickness(12, 0, 0, 0) }, _fit },
        };
        Children.Add(line);
        Children.Add(options);

        browse.Click += async (_, _) =>
        {
            var top = TopLevel.GetTopLevel(this);
            if (top is null) return;
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = _title, AllowMultiple = false, FileTypeFilter = [_kind],
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } p) { _path.Text = p; Raise(); }
        };
        clear.Click += (_, _) => { _path.Text = ""; Raise(); };
        _path.LostFocus += (_, _) => Raise();
        _path.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Raise(); };
        _opacity.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { UpdateText(); Raise(); } };
        _fit.SelectionChanged += (_, _) => Raise();
        UpdateText();
    }

    public void SetValue(BackgroundMedia? media)
    {
        _updating = true;
        try
        {
            _path.Text = media?.Path ?? "";
            _opacity.Value = media?.Opacity ?? 0.35;
            _fit.SelectedItem = media?.Fit ?? MediaFit.Cover;
            UpdateText();
        }
        finally { _updating = false; }
    }

    private void UpdateText() => _opacityText.Text = $"{(int)Math.Round(_opacity.Value * 100)}%";

    private void Raise()
    {
        if (_updating) return;
        var path = (_path.Text ?? "").Trim();
        ValueChanged?.Invoke(path.Length == 0 ? null
            : new BackgroundMedia(path, Math.Round(_opacity.Value, 2), _fit.SelectedItem is MediaFit f ? f : MediaFit.Cover));
    }
}
