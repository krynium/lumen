namespace MyConsole.Rendering;

public sealed class KelpForestPlugin : IEffectPlugin
{
    private static readonly EffectRange Current = new("current", "Water current", 0, 100, 55, 5, "%");
    private static readonly EffectRange Sunlight = new("sunlight", "Sunlight shimmer", 0, 100, 65, 5, "%");
    private static readonly EffectToggle Fish = new("fish", "Passing fish", true);

    public EffectInfo Effect { get; } = new("kelp-forest", "Kelp Forest",
        "Sunlight crosses the sand beneath swaying kelp. Small schools of silver fish pass through the clearing.",
        0.63, [Current, Sunlight, Fish],
        (strength, values) => new KelpForestEffect(strength, Current.Read(values) / 100, Sunlight.Read(values) / 100, Fish.Read(values)),
        context => context.Form());
}
