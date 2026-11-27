using Avalonia.Input;
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Media;

namespace MyConsole;

/// <summary>A color setting: a swatch that opens a picker, a hex box, and a button to go back to the default.</summary>
public sealed class ColorField : StackPanel
{
    private readonly Border _swatch = new() { Width = 26, Height = 26, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.Parse("#555555")) };
    private readonly TextBox _hex = new() { Width = 92, PlaceholderText = "default", FontFamily = new FontFamily("Menlo, Consolas, monospace"), MinHeight = 30 };
    private readonly ColorView _picker = new() { IsAlphaVisible = false, IsAlphaEnabled = false, IsColorSpectrumVisible = true, IsComponentSliderVisible = true, IsColorPaletteVisible = true, IsColorModelVisible = true, IsHexInputVisible = true, IsAccentColorsVisible = false, Width = 340 };
    private Color _fallback;
    private bool _updating;

    /// <summary>Raised with a "#RRGGBB" string, or null when reset to the default. Not raised for typing that is not yet valid.</summary>
    public event Action<string?>? ValueChanged;

    public ColorField(Color fallbackShown)
    {
        _fallback = fallbackShown;
        Orientation = Orientation.Horizontal;
        Spacing = 6;

        var swatchButton = new Button
        {
            Content = _swatch, Padding = new Thickness(4), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
            Flyout = new Flyout { Content = _picker, Placement = PlacementMode.BottomEdgeAlignedLeft },
        };
        var reset = new Button { Content = "↺", Padding = new Thickness(8, 4), FontSize = 13 };
        AutomationProperties.SetName(swatchButton, "Pick a color");
        AutomationProperties.SetName(_hex, "Hex color");
        AutomationProperties.SetName(reset, "Restore default color");
        ToolTip.SetTip(swatchButton, "Pick a color");
        ToolTip.SetTip(reset, "Use the default color");

        Children.Add(swatchButton);
        Children.Add(_hex);
        Children.Add(reset);

        _picker.ColorChanged += (_, e) =>
        {
            if (_updating) return;
            Commit(Format(e.NewColor));
        };
        _hex.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || _updating) return;
            var text = (_hex.Text ?? "").Trim();
            if (text.Length == 0) { Commit(null); return; }
            if (text[0] != '#') text = "#" + text;
            var ok = text.Length == 7 && Color.TryParse(text, out Color _);
            if (ok) _hex.ClearValue(TextBox.ForegroundProperty); else _hex.Foreground = new SolidColorBrush(Color.Parse("#F14C4C"));
            if (ok) Commit(text.ToUpperInvariant(), fromHex: true);
        };
        reset.Click += (_, _) => Commit(null);
        SetValue(null);
    }

    public static string Format(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Shows a value without raising <see cref="ValueChanged"/>.</summary>
    public void SetValue(string? value, Color? inherited = null)
    {
        if (inherited.HasValue) _fallback = inherited.Value;
        _updating = true;
        try { Show(value, updateText: true); }
        finally { _updating = false; }
    }

    private void Commit(string? value, bool fromHex = false)
    {
        _updating = true;
        try { Show(value, updateText: !fromHex); }
        finally { _updating = false; }
        ValueChanged?.Invoke(value);
    }

    private void Show(string? value, bool updateText)
    {
        var shown = Color.TryParse(value, out var c) ? c : _fallback;
        _swatch.Background = new SolidColorBrush(shown);
        _picker.Color = shown;
        if (updateText) _hex.Text = value ?? Format(shown);       // an unset color shows the default's hex, dimmed
        if (value is null) _hex.Foreground = new SolidColorBrush(Color.Parse("#B5B2AF"));
        else _hex.ClearValue(TextBox.ForegroundProperty);
    }
}
