using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;

namespace MyConsole.Rendering;

public sealed partial class RainEditor : UserControl
{
    public RainEditor() => InitializeComponent();

    public RainEditor(EffectEditorContext context) : this()
    {
        var wind = RainPlugin.Wind;
        StrengthField.Content = context.Strength();
        WindLabel.Text = wind.Label;
        AutomationProperties.SetName(WindSpeed, wind.Label);
        WindSpeed.Minimum = (decimal)wind.Min;
        WindSpeed.Maximum = (decimal)wind.Max;
        WindSpeed.Increment = (decimal)wind.Step;
        WindSpeed.Value = (decimal)wind.Read(context.Values);
        WindSpeed.ValueChanged += (_, e) =>
        {
            if (e.NewValue is { } value) context.Set(wind.Key, JsonSerializer.SerializeToElement((double)value));
        };
        WeatherFields.Children.Add(context.Field(RainPlugin.Rainfall));
        WeatherFields.Children.Add(context.Field(RainPlugin.Splashes));
    }
}
