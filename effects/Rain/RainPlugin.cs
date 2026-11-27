namespace MyConsole.Rendering;

public sealed class RainPlugin : IEffectPlugin
{
    internal static readonly EffectRange Wind = new("wind", "Wind velocity", -600, 600, 164, 1, " px/s");
    internal static readonly EffectRange Rainfall = new("rainfall", "Rain density", 25, 200, 100, 5, "%");
    internal static readonly EffectToggle Splashes = new("splashes", "Ground splashes", true);
    public EffectInfo Effect { get; } = new("rain", "Rain", "Falling rain with ripples along the bottom edge.", 0.6,
        [Wind, Rainfall, Splashes], (s, v) => new RainEffect(s, Wind.Read(v), Rainfall.Read(v), Splashes.Read(v)), context => new RainEditor(context));
}
