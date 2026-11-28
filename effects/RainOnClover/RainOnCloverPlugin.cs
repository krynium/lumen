using Avalonia;
using MyConsole.Rendering.Scenery;
using SkiaSharp;
using static MyConsole.Rendering.Scenery.SceneWave;

namespace MyConsole.Rendering;

public sealed class RainOnCloverPlugin : IEffectPlugin
{
    private static readonly EffectRange Breeze = new("breeze", "Meadow breeze", 0, 100, 45, 5, "%");
    private static readonly EffectToggle Dew = new("dew", "Falling dewdrop", true);
    public EffectInfo Effect { get; } = new("rain-on-clover", "Rain on Clover",
        "A bead gathers under a clover leaf beside wild violets. The stem lifts as the drop falls.", 0.55,
        [Breeze, Dew], (s, v) => new RainOnCloverEffect(s, Breeze.Read(v) / 100, Dew.Read(v)), c => c.Form());
}

public sealed class RainOnCloverEffect : PhotoBackdrop
{
    private static readonly ScenePhoto Photo = new(typeof(RainOnCloverEffect), "RainOnClover.scene.webp");
    private static readonly ScenePhoto Meadow = new(typeof(RainOnCloverEffect), "RainOnClover.meadow.webp");
    private static readonly PhotoDetail Bead = new(Photo, Meadow, new(665, 425),
        "M94 111 C109 91 143 74 181 64 C188 76 194 95 192 115 C190 141 171 162 147 164 " +
        "C124 166 104 152 97 133 Q93 122 94 111 Z", new(809, 504),
        "M69 115 Q104 83 181 58 Q215 55 231 98 Q245 149 200 185 Q124 211 74 172 Q53 147 69 115 Z", 7);
    private readonly double _breeze;
    private readonly bool _dew;
    private const double Release = 19;

    public RainOnCloverEffect(double strength, double breeze, bool dew)
        : base(dew ? Bead.Background : Photo, strength, new Point(0.53, 0.56), Waves(breeze, dew), dew)
        => (_breeze, _dew) = (breeze, dew);

    private static double Phase(double time) => (time + 12.8) % 24;
    private static double Leaf(double x, double y) =>
        Math.Exp(-Math.Pow((x - 0.55) / 0.21, 2) - Math.Pow((y - 0.44) / 0.32, 2));
    private static double LiftMask(double x, double y) =>
        Math.Exp(-Math.Pow((x - 0.48) / 0.14, 2) - Math.Pow((y - 0.5) / 0.19, 2));

    private static double Recoil(double time)
    {
        var age = Phase(time) - Release;
        return age < 0 ? 0 : Smooth(0, 0.14, age) * Math.Exp(-0.92 * age) * (0.72 + 0.28 * Math.Cos(6.5 * age));
    }

    private static SceneWave[] Waves(double breeze, bool dew) =>
    [
        new(Leaf, (x,y) => 5.1*x - 2.6*y, 0.83, ShiftX: 6*breeze, ShiftY: 2.8*breeze),
        new((x,y) => Smooth(0.71, 0.94, x) * (1 - Smooth(0.65, 0.98, y)),
            (x,y) => 9*x + 3*y, -0.65, ShiftX: 5*breeze, ShiftY: 3*breeze),
        new(LiftMask, (x,y) => Math.PI/2, 0, ShiftY: dew ? 10 : 0, Envelope: Recoil)
    ];

    protected override void DrawDetails(SKCanvas canvas, double time, double strength)
    {
        if (!_dew) return;
        var phase = Phase(time);
        var falling = phase - Release;
        if (phase < 0.6 || falling > 0.57) return;
        var growth = Math.Pow(Math.Clamp((phase - 0.6) / 17.3, 0, 1), 0.58);
        const double x = 809.0 / 1672, y = 504.0 / 941;
        var attachedAt = time - Math.Max(0, falling);
        var wind = -_breeze * Leaf(x, y) * Math.Sin(5.1 * x - 2.6 * y + 0.83 * attachedAt);
        var fall = Math.Max(0, falling);
        var stretch = Smooth(0, 0.15, fall);
        Bead.Draw(canvas, 6 * wind + 5 * fall, 2.8 * wind + 1710 * fall * fall, 0,
            growth * (1 - 0.17 * stretch), growth * (1 + 0.24 * stretch), strength);
    }
}
