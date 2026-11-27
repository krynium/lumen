namespace MyConsole.Rendering;

public sealed class GlowPlugin : IEffectPlugin
{
    private static readonly EffectRange Spread = new("spread", "Halo spread", 25, 200, 100, 5, "%");
    public EffectInfo Effect { get; } = new("glow", "Soft glow", "A soft halo in the text’s own colors.", 0.6,
        [Spread], (s, v) => new GlowEffect(s, Spread.Read(v) / 100), context => context.Form());
}
