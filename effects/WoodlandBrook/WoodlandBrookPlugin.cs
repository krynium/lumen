using Avalonia;
using MyConsole.Rendering.Scenery;
using SkiaSharp;
using static MyConsole.Rendering.Scenery.SceneWave;

namespace MyConsole.Rendering;

public sealed class WoodlandBrookPlugin : IEffectPlugin
{
    private static readonly EffectRange Current = new("current", "Stream current", 0, 100, 60, 5, "%");
    private static readonly EffectToggle Leaf = new("leaf", "Drifting leaf", true);
    public EffectInfo Effect { get; } = new("woodland-brook", "Woodland Brook",
        "A beech leaf turns in a small eddy beside moss and wood anemones, then drifts downstream.", 0.54,
        [Current, Leaf], (s, v) => new WoodlandBrookEffect(s, Current.Read(v) / 100, Leaf.Read(v)), c => c.Form());
}

public sealed class WoodlandBrookEffect : PhotoBackdrop
{
    private static readonly ScenePhoto Photo = new(typeof(WoodlandBrookEffect), "WoodlandBrook.scene.webp");
    private static readonly ScenePhoto Eddy = new(typeof(WoodlandBrookEffect), "WoodlandBrook.eddy.webp");
    private static readonly PhotoDetail Leaf = new(Photo, Eddy, new(870, 700),
        "M86 104 L114 94 Q118 89 111 79 L117 76 L114 71 L124 70 L126 64 L134 66 L136 58 L143 60 " +
        "L149 56 L155 58 L163 53 L168 51 L176 51 L181 45 L188 48 L193 46 L199 48 L207 45 L215 46 " +
        "L218 49 L228 50 L245 43 L246 45 L231 54 L232 62 L230 65 L232 70 L226 73 L226 78 L219 80 " +
        "L216 85 L208 84 L205 88 L198 89 L197 93 L190 93 L185 97 L179 96 L174 100 L163 98 L154 99 " +
        "L149 96 L142 98 L135 95 L130 97 L120 94 L88 105 Z", new(1046, 775));
    private readonly bool _drift;

    public WoodlandBrookEffect(double strength, double current, bool drift)
        : base(drift ? Leaf.Background : Photo, strength, new Point(0.64, 0.76), Waves(current), drift) => _drift = drift;

    private static double Stream(double x, double y)
    {
        var farBank = 0.42 - 0.12 * x;
        // Follow the foreground mossy rock and the right bank; keep their reflections in the water.
        var bank = 0.99 - 0.57 * x - 0.09 * Math.Exp(-Math.Pow((x - 0.73) / 0.095, 2));
        var middle = Smooth(farBank, farBank + 0.05, y) * (1 - Smooth(bank - 0.04, bank, y));
        var foreground = Smooth(0.81, 0.87, y) * (1 - Smooth(0.60, 0.69, x));
        return Math.Max(middle, foreground);
    }

    private static SceneWave[] Waves(double current) =>
    [
        new(Stream, (x,y) => 45*y + 7*x + Math.Sin(10*x), -1.35, ShiftX: 5.5*current, ShiftY: 4*current),
        new(Stream, (x,y) => 62*y - 11*x, -1.8, ShiftX: 2.4*current, Shade: 19*current)
    ];

    protected override void DrawDetails(SKCanvas canvas, double time, double strength)
    {
        if (!_drift) return;
        var t = time % 44;
        if (t >= 23) return;
        var orbit = Math.Min(t / 8, 1) * Math.Tau;
        var downstream = Math.Max(0, (t - 8) / 15);
        var travel = downstream * downstream;
        var x = 49 * Math.Sin(orbit) - 1260 * travel;
        var y = 13 * (1 - Math.Cos(orbit)) + 235 * travel;
        var angle = 17 * Math.Sin(orbit) - 20 * downstream + 4 * Math.Sin(1.6 * t);
        var fade = time < 44 ? 1 : Smooth(0, 1.5, t);
        Leaf.Draw(canvas, x, y, angle, 1 + 0.18 * travel, 1 + 0.12 * travel, strength * fade);
    }
}
