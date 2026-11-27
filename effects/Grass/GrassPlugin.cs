namespace MyConsole.Rendering;

public sealed class GrassPlugin : IEffectPlugin
{
    private static readonly EffectRange Height = new("height", "Grass height", 40, 180, 100, 5, "%");
    private static readonly EffectRange Breeze = new("wind", "Wind strength", 0, 200, 100, 5, "%");
    private static readonly EffectToggle Flowers = new("flowers", "Wildflowers", true);
    public EffectInfo Effect { get; } = new("grass", "Meadow grass", "Sunlit grass tufts, seed heads and dandelions along the bottom edge.", 0.6,
        [Height, Breeze, Flowers], (s, v) => new GrassEffect(s, Height.Read(v) / 100, Breeze.Read(v) / 100, Flowers.Read(v)), context => context.Form());
}
