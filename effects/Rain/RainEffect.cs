using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;

namespace MyConsole.Rendering;

/// <summary>
/// Rain in three depth layers, drawn behind the text. Far drops are short, dim and slow; near drops are long,
/// bright and fast. Each streak fades along its length (like motion blur), a gentle gust sways the slant, and drops
/// land across a band at the bottom (far ones higher up, which reads as a floor in perspective). A landing makes a
/// flat ripple and, for nearer drops, a small crown of droplets that fly up and fall back, with mist hanging low.
/// Every drop is a pure function of its index and <see cref="RenderFrame.Time"/>, so no state is kept.
/// <c>Strength</c> sets how heavy the rain is.
/// </summary>
public sealed partial class RainEffect(double strength, double windVelocity = 164, double rainfall = 100, bool splashes = true) : ICompositorBackdrop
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

    private sealed class Palette
    {
        internal readonly Color Tint;
        internal readonly ImmutablePen[,] Streaks = new ImmutablePen[Layers.Length, 3];
        internal readonly ImmutableSolidColorBrush[] Spray = new ImmutableSolidColorBrush[256];
        internal readonly ImmutablePen[] Ripples = new ImmutablePen[256];
        internal readonly ImmutableLinearGradientBrush Mist;

        public Palette(Color tint, double gain)
        {
            Tint = tint;
            for (int i = 0; i < Spray.Length; i++)
            {
                Spray[i] = new ImmutableSolidColorBrush(Color.FromArgb((byte)i, tint.R, tint.G, tint.B));
                Ripples[i] = new ImmutablePen(Spray[i], 0.9);
            }
            for (int li = 0; li < Layers.Length; li++)
            {
                var layer = Layers[li];
                for (int part = 0; part < 3; part++)
                {
                    var alpha = (byte)(255 * layer.Alpha * gain * (part == 0 ? 1 : part == 1 ? 0.55 : 0.22));
                    Streaks[li, part] = new ImmutablePen(Spray[alpha], layer.Width, lineCap: PenLineCap.Round);
                }
            }
            Mist = new ImmutableLinearGradientBrush(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Spray[0].Color, 0), new GradientStop(Spray[0x1E].Color, 1) }
            });
        }
    }

    private Action<ImmediateDrawingContext, Rect, double>? _painter;
    private Color _foreground;

    public Action<ImmediateDrawingContext, Rect, double> CreatePainter(Color foreground)
    {
        if (_painter is not null && _foreground == foreground) return _painter;
        _foreground = foreground;
        var tint = Mix(Color.FromRgb(0xB4, 0xD2, 0xF0), foreground, 0.2);
        var gain = Math.Min(1, 0.45 + Strength);
        var heavy = (0.25 + 1.25 * Strength) * rainfall / 100;
        var palette = new Palette(tint, gain);
        return _painter = (ctx, bounds, time) =>
        {
            if (bounds.Width <= 0 || bounds.Height <= 0 || Strength <= 0) return;
            var height = bounds.Height * 0.22;
            ctx.DrawRectangle(palette.Mist, null, new Rect(0, bounds.Height - height, bounds.Width, height));
            DrawParticles(ctx, bounds, time, heavy, gain, palette);
        };
    }

    public void Draw(DrawingContext ctx, RenderFrame frame) =>
        ctx.Custom(new RainFrame(frame.Bounds, frame.Time, CreatePainter(frame.Foreground)));

    private sealed class RainFrame(Rect bounds, double time, Action<ImmediateDrawingContext, Rect, double> paint) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
        public void Render(ImmediateDrawingContext ctx) => paint(ctx, bounds, time);
    }

    private void DrawParticles(ImmediateDrawingContext ctx, Rect bounds, double time, double heavy, double gain, Palette palette)
    {
        var w = bounds.Width;
        var h = bounds.Height;
        // Velocity is measured at the middle depth. Nearer drops travel farther in the same time.
        var wind = windVelocity / 820 * (1 + 0.25 * Math.Sin(time * 0.6) + 0.10 * Math.Sin(time * 2.3));
        using var lease = ctx.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease();
        var sprites = lease is null ? null : new SpriteBatch(lease.SkCanvas, palette.Tint);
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
                var life = time + Unit(id, 4, 0) * period;
                var cycle = (long)Math.Floor(life / period);
                var t = life - cycle * period;                         // seconds into this drop's cycle
                var xLand = Unit(id, 5, cycle) * (w + h * Math.Abs(wind)) + Math.Min(0, h * wind);

                if (t < fall)
                {
                    var y = -length + t * speed;                       // head of the streak
                    var head = new Point(xLand - wind * (ground - y), y);
                    if (sprites is null) DrawStreak(ctx, palette, li, head, length, wind);
                    else sprites.Streak(li, head, length, wind, (byte)(255 * layer.Alpha * gain));
                }
                else if (splashes && li > 0)
                {
                    Splash(ctx, sprites, palette, layer, id, cycle, xLand, ground, (t - fall) / SplashSeconds, gain);
                }
            }
        }
        sprites?.Flush();
    }

    private static void DrawStreak(ImmediateDrawingContext ctx, Palette palette, int li, Point head, double length, double wind)
    {
        var step = new Vector(-wind * length / 3, -length / 3);
        for (int part = 0; part < 3; part++)
        {
            ctx.DrawLine(palette.Streaks[li, part], head + step, head);
            head += step;
        }
    }

    /// <summary>A flat ripple plus, for mid and near drops, a few droplets thrown up in arcs.</summary>
    private static void Splash(ImmediateDrawingContext ctx, SpriteBatch? sprites, Palette palette, Layer layer, int id, long cycle, double x, double y, double s, double gain)
    {
        var fade = 1 - s;
        var ripple = (byte)(255 * 0.55 * fade * gain * (0.5 + 0.5 * layer.Depth));
        var rx = 1.5 + (5 + 9 * layer.Depth) * Math.Sqrt(s);
        if (sprites is null) ctx.DrawEllipse(null, palette.Ripples[ripple], new Point(x, y), rx, rx * 0.30);
        else sprites.Ripple(x, y, rx, ripple);

        var drops = layer.Depth > 0.9 ? 5 : 3;
        var spray = (byte)(255 * 0.7 * fade * gain);
        for (var k = 0; k < drops; k++)
        {
            var vx = (Unit(id, 10 + k, cycle) - 0.5) * (30 + 30 * layer.Depth);      // px/s sideways
            var vy = (16 + 22 * Unit(id, 20 + k, cycle)) * (0.6 + 0.6 * layer.Depth); // px/s upward
            var sec = s * SplashSeconds;
            var py = y - (vy * 4 * sec - 80 * sec * sec * 4);                         // up, then gravity pulls it back
            if (py > y) continue;
            var px = x + vx * sec * 3;
            var radius = 0.7 + 0.4 * layer.Depth;
            if (sprites is null) ctx.DrawEllipse(palette.Spray[spray], null, new Point(px, py), radius, radius);
            else sprites.Droplet(px, py, radius, spray);
        }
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
