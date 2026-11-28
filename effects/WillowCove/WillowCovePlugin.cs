using Avalonia;
using MyConsole.Rendering.Scenery;
using SkiaSharp;
using static MyConsole.Rendering.Scenery.SceneWave;

namespace MyConsole.Rendering;

public sealed class WillowCovePlugin : IEffectPlugin
{
    private static readonly EffectRange Breeze = new("breeze", "Willow breeze", 0, 100, 55, 5, "%");
    private static readonly EffectToggle Rings = new("rings", "Leaf-tip ripples", true);
    public EffectInfo Effect { get; } = new("willow-cove", "Willow Cove",
        "Willow leaves hang over a still lake. A trailing tip sends a ripple between the lily pads.", 0.55,
        [Breeze, Rings], (s, v) => new WillowCoveEffect(s, Breeze.Read(v) / 100, Rings.Read(v)), c => c.Form());
}

public sealed class WillowCoveEffect(double strength, double breeze, bool rings)
    : PhotoBackdrop(Photo, strength, new Point(0.69, 0.56), Waves(breeze, rings), rings)
{
    private static readonly ScenePhoto Photo = new(typeof(WillowCoveEffect), "WillowCove.scene.webp");
    private const double TipX = 1146, TipY = 583, Period = 14;
    private readonly bool _rings = rings;
    private readonly double _breeze = breeze;

    private static double HangingLeaves(double x, double y)
    {
        var tip = Math.Exp(-Math.Pow((x - 0.689) / 0.020, 2));
        var hem = 0.12 + 0.34 * Smooth(0.28, 0.60, x) + 0.18 * tip;
        return Smooth(0.19, 0.24, x) * (1 - Smooth(0.81, 0.91, x))
            * Smooth(0, 0.32, y) * (1 - Smooth(hem - 0.018, hem + 0.015, y));
    }

    private static double Dip(double time)
    {
        var t = time % Period;
        return Smooth(0, 1.4, t) * (1 - Smooth(1.4, 3.4, t));
    }

    private static SceneWave[] Waves(double breeze, bool rings) =>
    [
        new(HangingLeaves, (x,y) => 7*x - 3*y, 0.82, ShiftX: 8*breeze, ShiftY: 1.3*breeze),
        new(HangingLeaves, (x,y) => 14*x + 5*y, -0.47, ShiftX: 3*breeze),
        new((x,y) => HangingLeaves(x,y) * Math.Exp(-Math.Pow((x - (0.745 - 0.09*y)) / 0.035, 2)),
            (x,y) => Math.PI / 2, 0, ShiftY: rings ? -4.5 : 0, Envelope: Dip)
    ];

    protected override void DrawDetails(SKCanvas canvas, double time, double opacity)
    {
        if (!_rings) return;
        var age = time % Period - 1.4;
        if (age <= 0 || age >= 6) return;
        var touch = time - age;
        var x = TipX - _breeze * (8 * Math.Sin(7 * 0.686 - 3 * 0.62 + touch * 0.82)
            + 3 * Math.Sin(14 * 0.686 + 5 * 0.62 - touch * 0.47));
        using var ink = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round };
        for (var i = 0; i < 2; i++)
        {
            var t = (age - i * 0.56) / 5.4;
            if (t <= 0 || t >= 1) continue;
            var radius = (float)(5 + 96 * Math.Sqrt(t));
            var oval = new SKRect((float)x - radius, (float)TipY - radius * 0.155f, (float)x + radius, (float)TipY + radius * 0.155f);
            var alpha = opacity * Smooth(0, 0.09, t) * (1 - t);
            ink.StrokeWidth = (float)(1.8 - 0.75 * t);
            ink.Color = new SKColor(213, 220, 171, (byte)(145 * alpha));
            canvas.DrawArc(oval, 17, 151, false, ink);
            ink.Color = new SKColor(181, 200, 157, (byte)(100 * alpha));
            canvas.DrawArc(oval, 190, 144, false, ink);
        }
    }
}
