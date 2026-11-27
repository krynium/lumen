namespace MyConsole.Rendering;

public sealed class FlickeringNeonEffect(double strength, double core = 1, double spread = 1, double rate = 1)
    : NeonTubeEffect(strength, core, spread), IAnimatedEffect
{
    public TimeSpan FrameInterval => TimeSpan.FromMilliseconds(40);

    protected override double Brightness(double time)
    {
        time *= rate;
        var slot = (long)(time * 12);
        var h = (uint)(slot * 2654435761L >> 7) % 29;
        var dip = h == 0 ? 0.30 : h == 1 ? 0.60 : 1;
        return dip * (0.96 + 0.04 * Math.Sin(time * 40));
    }
}

public sealed class FlickeringNeonPlugin : IEffectPlugin
{
    private static readonly EffectRange Core = new("core", "Tube brightness", 0, 160, 100, 5, "%");
    private static readonly EffectRange Spread = new("spread", "Halo spread", 25, 200, 100, 5, "%");
    private static readonly EffectRange Rate = new("rate", "Flicker speed", 20, 200, 100, 5, "%");
    public EffectInfo Effect { get; } = new("neon-flicker", "Neon (flickering)", "Neon tubes with an irregular flicker.", 0.7,
        [Core, Spread, Rate], (s, v) => new FlickeringNeonEffect(s, Core.Read(v) / 100, Spread.Read(v) / 100, Rate.Read(v) / 100), context => context.Form());
}
