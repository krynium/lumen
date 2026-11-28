using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using MyConsole.Profiles;
using MyConsole.Rendering;

namespace MyConsole;

public partial class SettingsView
{
    private readonly StackPanel _stackEditors = new();
    private readonly Button _themeEffects = new() { Content = "Use theme effect", IsVisible = false };

    private Control LayerActions()
    {
        var add = new Button { Content = "Add effect…", Name = "AddEffect" };
        var options = new MenuFlyout();
        foreach (var plugin in _catalog.All)
        {
            var item = new MenuItem { Header = plugin.Name };
            item.Click += (_, _) => ChangeLayers(layers => layers.Add(new(plugin.Id)));
            options.Items.Add(item);
        }
        add.Flyout = options;
        _themeEffects.Click += (_, _) =>
        {
            Edit(p => p with { EffectStack = null, Effect = null, EffectStrength = null });
            ShowEffect(_profiles[_index]);
        };
        return new WrapPanel { Margin = new Thickness(10, 6), Children = { add, _themeEffects } };
    }

    private void ChangeLayers(Action<List<EffectLayer>> change, bool rebuild = true)
    {
        Edit(profile =>
        {
            var layers = RenderEffects.Layers(profile, _catalog).ToList();
            change(layers);
            return profile with { EffectStack = layers };
        });
        if (rebuild) ShowEffect(_profiles[_index]);
    }

    private Control BuildLayerEditor(EffectLayer layer, int index, int count, int revision)
    {
        var plugin = _catalog.Find(layer.Effect);
        var name = plugin?.Name ?? $"Unavailable · {layer.Effect}";
        var enable = new CheckBox { Content = name, IsChecked = layer.Enabled, MinWidth = 0 };
        AutomationProperties.SetName(enable, $"Enable {name}");
        void Change(Func<EffectLayer, EffectLayer> change)
        {
            if (revision == _editorRevision) ChangeLayers(layers => layers[index] = change(layers[index]), rebuild: false);
        }
        enable.IsCheckedChanged += (_, _) => Change(l => l with { Enabled = enable.IsChecked == true });

        Button ActionButton(string glyph, string label, Action<List<EffectLayer>> change, bool enabled = true)
        {
            var button = new Button { Content = glyph, IsEnabled = enabled, Padding = new Thickness(7, 3) };
            ToolTip.SetTip(button, label);
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => { if (revision == _editorRevision) ChangeLayers(change); };
            return button;
        }
        var up = ActionButton("↑", $"Move {name} up", layers => (layers[index - 1], layers[index]) = (layers[index], layers[index - 1]), index > 0);
        var down = ActionButton("↓", $"Move {name} down", layers => (layers[index + 1], layers[index]) = (layers[index], layers[index + 1]), index + 1 < count);
        var remove = ActionButton("×", $"Remove {name}", layers => layers.RemoveAt(index));
        var header = Columns("*,Auto", 4, enable, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { up, down, remove } });
        var card = new StackPanel { Spacing = 6, Children = { header } };
        if (plugin is not null)
            card.Children.Add(PluginEditor(plugin, new EffectValues(layer.Settings), RenderEffects.Strength(layer, plugin),
                value => { if (double.IsFinite(value)) Change(l => l with { Strength = Math.Clamp(value, 0, 1) }); },
                (key, value) => Change(l => l.WithSetting(key, value))));
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(12, 8), Child = card };
    }

    private Control PluginEditor(EffectInfo info, EffectValues values, double strength, Action<double> setStrength, Action<string, JsonElement> save)
    {
        Control Strength() => EffectSlider("Strength", 0, 100, 1, strength * 100, "%", v => setStrength(v / 100));
        Control Field(EffectProperty property) => EffectField(property, values, save);
        var context = new EffectEditorContext(values, info.Properties, strength, setStrength, Strength, Field, save);
        try { return info.CreateEditor(context); }
        catch (Exception e) { return Description($"Could not open the editor for {info.Name}. {e.GetBaseException().Message}"); }
    }
}
