using Avalonia;
using MyConsole.Rendering.Scenery;
using static MyConsole.Rendering.Scenery.SceneWave;

namespace MyConsole.Rendering;

public sealed class GlasswaterCovePlugin : IEffectPlugin
{
    private static readonly EffectRange Swell = new("swell", "Shore swell", 0, 100, 60, 5, "%");
    private static readonly EffectRange Sun = new("sun", "Refracted sunlight", 0, 100, 65, 5, "%");
    public EffectInfo Effect { get; } = new("glasswater-cove", "Glasswater Cove",
        "Low waves bend ribbons of sunlight across white sand beneath clear turquoise water.", 0.50,
        [Swell, Sun], (s, v) => new GlasswaterCoveEffect(s, Swell.Read(v) / 100, Sun.Read(v) / 100), c => c.Form());
}

public sealed class GlasswaterCoveEffect(double strength, double swell, double sun)
    : PhotoBackdrop(Photo, strength, new Point(0.60, 0.39), Waves(swell, sun))
{
    private static readonly ScenePhoto Photo = new(typeof(GlasswaterCoveEffect), "GlasswaterCove.scene.webp");

    private static double Shoreline(double x)
    {
        // Trace the white beach curving from the headland to the near right edge.
        var beach = Math.Max(0, (x - 0.58) / 0.42);
        return 0.305 + 0.145 * beach * beach;
    }

    private static double Water(double x, double y)
    {
        var shore = Shoreline(x);
        return Smooth(shore + 0.006, shore + 0.06, y);
    }

    private static SceneWave[] Waves(double swell, double sun) =>
    [
        new(Water, (x, y) => 25 * Math.Sqrt(y) - 6 * x + 0.8 * Math.Sin(7 * x), -0.85,
            ShiftX: 8 * swell, ShiftY: 6 * swell),
        new(Water, (x, y) => 44 * y + 10 * x, -1.22, ShiftX: 2 * swell, ShiftY: 2 * swell),
        new((x, y) => Smooth(0.66, 0.82, x) * (1 - Smooth(0.009, 0.042, Math.Abs(y - Shoreline(x)))),
            (x, y) => 4.4 * x - 0.8, -0.64, ShiftY: 6 * swell),
        new((x, y) => Water(x, y) * Smooth(0.40, 0.77, y),
            (x, y) => y * 46 + x * 19 + 2 * Math.Sin(x * 17 - y * 11), -1.1,
            ShiftX: 3 * sun, ShiftY: 3 * sun, Shade: 55 * sun)
    ];
}
