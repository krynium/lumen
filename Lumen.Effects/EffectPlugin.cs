using System.Text.Json;
using Avalonia.Controls;

namespace MyConsole.Rendering;

/// <summary>Entry point exported by an effect assembly. IDs and property keys are persisted in profiles.</summary>
public interface IEffectPlugin
{
    EffectInfo Effect { get; }
}

public sealed record EffectInfo(string Id, string Name, string Description, double DefaultStrength,
    IReadOnlyList<EffectProperty> Properties, Func<double, EffectValues, IRenderEffect> Create,
    Func<EffectEditorContext, Control> CreateEditor)
{
    public override string ToString() => Name;
}

/// <summary>A plugin can lay out standard fields or supply custom controls bound to the same settings.</summary>
public sealed record EffectEditorContext(EffectValues Values, IReadOnlyList<EffectProperty> Properties,
    double EffectiveStrength, Action<double> SetStrength, Func<Control> Strength,
    Func<EffectProperty, Control> Field, Action<string, JsonElement> Set)
{
    /// <summary>Builds a native form using the plugin’s declared property order.</summary>
    public StackPanel Form()
    {
        var form = new StackPanel { Spacing = 8, Children = { Strength() } };
        foreach (var property in Properties) form.Children.Add(Field(property));
        return form;
    }
}

public sealed class EffectValues(IReadOnlyDictionary<string, JsonElement>? values)
{
    public JsonElement Get(string key) => values is not null && values.TryGetValue(key, out var value) ? value : default;
}

public abstract record EffectProperty(string Key, string Label);

public sealed record EffectRange(string Key, string Label, double Min, double Max, double Default, double Step, string Unit = "")
    : EffectProperty(Key, Label)
{
    public double Read(EffectValues values) => values.Get(Key) is { ValueKind: JsonValueKind.Number } element
        && element.TryGetDouble(out var number) && double.IsFinite(number) ? Math.Clamp(number, Min, Max) : Default;
}

public sealed record EffectToggle(string Key, string Label, bool Default) : EffectProperty(Key, Label)
{
    public bool Read(EffectValues values) => values.Get(Key).ValueKind switch
    {
        JsonValueKind.True => true, JsonValueKind.False => false, _ => Default
    };
}
