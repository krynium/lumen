namespace MyConsole.Rendering;

public sealed class EmeraldLakePlugin : IEffectPlugin
{
    private static readonly EffectRange Breeze = new("breeze", "Lake breeze", 0, 100, 45, 5, "%");
    private static readonly EffectToggle Fish = new("fish", "Fish ripples", true);

    public EffectInfo Effect { get; } = new("emerald-lake", "Emerald Lake",
        "Pines reflect in deep green water. A rising fish occasionally breaks the surface.", 0.55,
        [Breeze, Fish], (strength, values) => new EmeraldLakeEffect(strength, Breeze.Read(values) / 100, Fish.Read(values)),
        context => context.Form());
}
