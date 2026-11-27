namespace MyConsole.Rendering;

public sealed class NeonEffect(double strength, double core = 1, double spread = 1)
    : NeonTubeEffect(strength, core, spread);

public sealed class NeonPlugin : IEffectPlugin
{
    private static readonly EffectRange Core = new("core", "Tube brightness", 0, 160, 100, 5, "%");
    private static readonly EffectRange Spread = new("spread", "Halo spread", 25, 200, 100, 5, "%");
    public EffectInfo Effect { get; } = new("neon", "Neon", "Colored light around a bright tube core.", 0.7,
        [Core, Spread], (s, v) => new NeonEffect(s, Core.Read(v) / 100, Spread.Read(v) / 100), context => context.Form());
}
