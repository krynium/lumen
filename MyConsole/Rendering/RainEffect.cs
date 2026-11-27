using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;

namespace MyConsole.Rendering;

/// <summary>
/// Rain in three depth layers, drawn behind the text. Far drops are short, dim and slow; near drops are long,
/// bright and fast. Each streak fades along its length (like motion blur), a gentle gust sways the slant, and drops
/// land across a band at the bottom (far ones higher up, which reads as a floor in perspective). A landing makes a
/// flat ripple and, for nearer drops, a small crown of droplets that fly up and fall back, with mist hanging low.
/// Every drop is a pure function of its index and <see cref="RenderFrame.Time"/>, so no state is kept.
/// <c>Strength</c> sets how heavy the rain is.
/// </summary>
public sealed class RainEffect(double strength) : IRenderEffect, IAnimatedEffect
{
    public RenderStage Stage => RenderStage.BehindText;      // behind the text, so output stays readable
    public TimeSpan FrameInterval => TimeSpan.FromMilliseconds(25);
    public double Strength { get; } = Math.Clamp(strength, 0, 1);

    private readonly record struct Layer(double Spacing, double Speed, double Length, double Width, double Alpha, double Depth);

    // Spacing: one drop per this many pixels of width. Speed: pixels per second. Depth: 0 far .. 1 near.
    private static readonly Layer[] Layers =
    [
        new(5.0, 520, 11, 0.7, 0.22, 0.0),
        new(9.5, 820, 22, 1.0, 0.38, 0.5),
        new(24.0, 1250, 40, 1.5, 0.62, 1.0),
    ];

    private const double SplashSeconds = 0.38;

    private readonly Dictionary<(int Layer, int Part), Pen> _pens = [];
    private Color _penTint;
    private LinearGradientBrush? _mist;
    private (Color, double) _mistKey;

    public void Draw(DrawingContext ctx, RenderFrame frame)
    {
        var w = frame.Bounds.Width;
        var h = frame.Bounds.Height;
        if (w <= 0 || h <= 0 || Strength <= 0) return;

        var tint = Mix(Color.FromRgb(0xB4, 0xD2, 0xF0), frame.Foreground, 0.2);
        var heavy = 0.25 + 1.25 * Strength;
        var gain = Math.Min(1, 0.45 + Strength);
        var wind = 0.20 + 0.05 * Math.Sin(frame.Time * 0.6) + 0.02 * Math.Sin(frame.Time * 2.3);
        if (tint != _penTint) { _pens.Clear(); _penTint = tint; }

        DrawMist(ctx, w, h, tint);

        for (var li = 0; li < Layers.Length; li++)
        {
            var layer = Layers[li];
            var count = (int)(w / layer.Spacing * heavy);
            var band = 0.11 * h * (1 - layer.Depth);                   // far drops land higher up the screen
            for (var i = 0; i < count; i++)
            {
                var id = li * 100000 + i;
                var speed = layer.Speed * (0.9 + 0.2 * Unit(id, 1, 0));
                var length = layer.Length * (0.8 + 0.4 * Unit(id, 2, 0));
                var ground = h - 4 - band * Unit(id, 3, 0) - 2 * layer.Depth;
                var fall = (ground + length) / speed;                  // seconds from above the top edge to landing
                var period = fall + SplashSeconds;
                var life = frame.Time + Unit(id, 4, 0) * period;
                var cycle = (long)Math.Floor(life / period);
                var t = life - cycle * period;                         // seconds into this drop's cycle
                var xLand = Unit(id, 5, cycle) * (w + h * wind) ;

                if (t < fall)
                {
                    var y = -length + t * speed;                       // head of the streak
                    var head = new Point(xLand - wind * (ground - y), y);
                    DrawStreak(ctx, li, layer, head, length, wind, gain);
                }
                else if (li > 0)
                {
                    Splash(ctx, tint, layer, id, cycle, xLand, ground, (t - fall) / SplashSeconds, gain);
                }
            }
        }
    }

    /// <summary>A streak in three segments that brighten toward the head, which fakes a motion-blur gradient cheaply.</summary>
    private void DrawStreak(DrawingContext ctx, int li, Layer layer, Point head, double length, double wind, double gain)
    {
        var step = new Vector(-wind * length / 3, -length / 3);
        var a = head;
        for (var part = 0; part < 3; part++)
        {
            var b = a + step;
            ctx.DrawLine(PenFor(li, part, layer, gain), b, a);
            a = b;
        }
    }

    private Pen PenFor(int li, int part, Layer layer, double gain)
    {
        // part 0 = head ... 2 = tail
        if (_pens.TryGetValue((li, part), out var pen)) return pen;
        var a = layer.Alpha * gain * (part == 0 ? 1.0 : part == 1 ? 0.55 : 0.22);
        var color = Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), _penTint.R, _penTint.G, _penTint.B);
        return _pens[(li, part)] = new Pen(new SolidColorBrush(color), layer.Width, lineCap: PenLineCap.Round);
    }

    /// <summary>A flat ripple plus, for mid and near drops, a few droplets thrown up in arcs.</summary>
    private static void Splash(DrawingContext ctx, Color tint, Layer layer, int id, long cycle, double x, double y, double s, double gain)
    {
        var fade = 1 - s;
        var ripple = new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * 0.55 * fade * gain * (0.5 + 0.5 * layer.Depth)), tint.R, tint.G, tint.B)), 0.9);
        var rx = 1.5 + (5 + 9 * layer.Depth) * Math.Sqrt(s);
        ctx.DrawEllipse(null, ripple, new Point(x, y), rx, rx * 0.30);

        var drops = layer.Depth > 0.9 ? 5 : 3;
        var spray = new SolidColorBrush(Color.FromArgb((byte)(255 * 0.7 * fade * gain), tint.R, tint.G, tint.B));
        for (var k = 0; k < drops; k++)
        {
            var vx = (Unit(id, 10 + k, cycle) - 0.5) * (30 + 30 * layer.Depth);      // px/s sideways
            var vy = (16 + 22 * Unit(id, 20 + k, cycle)) * (0.6 + 0.6 * layer.Depth); // px/s upward
            var sec = s * SplashSeconds;
            var py = y - (vy * 4 * sec - 80 * sec * sec * 4);                         // up, then gravity pulls it back
            if (py > y) continue;
            ctx.DrawEllipse(spray, null, new Point(x + vx * sec * 3, py), 0.7 + 0.4 * layer.Depth, 0.7 + 0.4 * layer.Depth);
        }
    }

    /// <summary>Faint mist hanging along the bottom, where the rain hits.</summary>
    private void DrawMist(DrawingContext ctx, double w, double h, Color tint)
    {
        var height = h * 0.22;
        if (_mist is null || _mistKey != (tint, height))
        {
            _mist = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, tint.R, tint.G, tint.B), 0),
                    new GradientStop(Color.FromArgb(0x1E, tint.R, tint.G, tint.B), 1),
                },
            };
            _mistKey = (tint, height);
        }
        ctx.FillRectangle(_mist, new Rect(0, h - height, w, height));
    }

    /// <summary>Deterministic pseudo-random number in [0,1) for a drop, a purpose and a cycle.</summary>
    private static double Unit(long i, int salt, long cycle)
    {
        var h = (ulong)(i * 73856093L) ^ (ulong)(salt * 19349663L) ^ (ulong)(cycle * 83492791L);
        h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL; h ^= h >> 33;
        return (h >> 11) / (double)(1UL << 53);
    }

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
