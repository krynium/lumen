using System;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace MyConsole.Rendering;

/// <summary>
/// A strip of grass and wildflowers along the bottom edge, swaying in a wind that rolls across the screen.
/// Three rows of blades (dark and short at the back, bright and tall at the front) give depth, with the flowers
/// planted between the middle and front rows. Each row is drawn as a few filled paths instead of one object per
/// blade, so it stays cheap. Everything is a pure function of position and <see cref="RenderFrame.Time"/>.
/// <c>Strength</c> sets how tall and dense the meadow is.
/// <para>
/// Photo-real mode: drop transparent PNGs into <c>~/.config/myconsole/grass/</c> (Windows: <c>%APPDATA%\myconsole\grass</c>).
/// Every <c>flower*.png</c> is a flower, every other PNG is a grass clump. Draw each with its base at the bottom
/// centre of the image. The effect then plants, flips, scales and bends those images in the wind instead of the
/// drawn blades. With no images it falls back to the drawn meadow.
/// </para>
/// </summary>
public sealed class GrassEffect(double strength, double heightScale = 1, double windScale = 1, bool flowers = true) : IRenderEffect, IAnimatedEffect
{
    public RenderStage Stage => RenderStage.BehindText;      // behind the text, so a prompt on the last line stays readable
    public TimeSpan FrameInterval => windScale > 0 ? TimeSpan.FromMilliseconds(33) : System.Threading.Timeout.InfiniteTimeSpan;
    public double Strength { get; } = Math.Clamp(strength, 0, 1);

    /// <summary>Spacing in pixels between blades, height as a share of the strip, blade width, and three shades.</summary>
    private readonly record struct Row(double Spacing, double Height, double Width, Color[] Shades, double Sway);

    private static readonly Row[] Rows =
    [
        new(5.5, 0.62, 3.2, [C(0x1B, 0x4A, 0x2A), C(0x20, 0x55, 0x2E), C(0x17, 0x40, 0x25)], 0.7),
        new(6.5, 0.82, 3.8, [C(0x2C, 0x73, 0x38), C(0x35, 0x80, 0x3F), C(0x27, 0x66, 0x34)], 0.9),
        new(8.0, 1.00, 4.4, [C(0x4B, 0xA6, 0x48), C(0x5C, 0xB8, 0x52), C(0x3F, 0x94, 0x40)], 1.0),
    ];

    private static readonly Color[] Petals =
    [
        C(0xFF, 0x7A, 0xA8), C(0xFF, 0xD9, 0x4A), C(0xF4, 0xF1, 0xFF), C(0xB9, 0x8B, 0xFF), C(0xFF, 0x6B, 0x5B), C(0xFF, 0xA8, 0x4A),
    ];

    private readonly System.Collections.Generic.Dictionary<Color, SolidColorBrush> _brushes = [];
    private readonly System.Collections.Generic.Dictionary<(Color, double), LinearGradientBrush> _shadeBrushes = [];

    public static string SpriteFolder { get; } = Environment.GetEnvironmentVariable("MYCONSOLE_GRASS_DIR") ?? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(MyConsole.Profiles.ProfileStore.DefaultPath)!, "grass");

    private System.Collections.Generic.List<Avalonia.Media.Imaging.Bitmap>? _clumps, _flowers;

    private void LoadSprites()
    {
        if (_clumps is not null) return;
        _clumps = []; _flowers = [];
        try
        {
            if (!System.IO.Directory.Exists(SpriteFolder)) return;
            foreach (var file in System.IO.Directory.EnumerateFiles(SpriteFolder, "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var bmp = new Avalonia.Media.Imaging.Bitmap(file);
                    (System.IO.Path.GetFileName(file).StartsWith("flower", StringComparison.OrdinalIgnoreCase) ? _flowers : _clumps).Add(bmp);
                }
                catch (Exception) { /* a bad image is skipped, the rest still load */ }
            }
        }
        catch (Exception) { /* unreadable folder: fall back to the drawn meadow */ }
    }

    public void Draw(DrawingContext ctx, RenderFrame frame)
    {
        var w = frame.Bounds.Width;
        var h = frame.Bounds.Height;
        if (w <= 0 || h <= 0 || Strength <= 0) return;

        var strip = Math.Clamp(h * 0.07, 30, 130) * (0.6 + 0.8 * Strength) * heightScale;      // height of the tallest blades
        var density = 0.55 + 0.9 * Strength;
        var t = frame.Time;
        var ground = h + 2;

        LoadSprites();
        if (_clumps!.Count > 0) { DrawSprites(ctx, w, ground, strip, density, t); return; }

        DrawRow(ctx, Rows[0], 0, w, ground, strip, density, t);
        DrawRow(ctx, Rows[1], 1, w, ground, strip, density, t);
        if (flowers) DrawFlowers(ctx, w, ground, strip, t);
        DrawRow(ctx, Rows[2], 2, w, ground, strip, density, t);
    }

    /// <summary>Photo-real mode: plant, flip, scale and bend the user's images, three rows deep.</summary>
    private void DrawSprites(DrawingContext ctx, double w, double ground, double strip, double density, double t)
    {
        for (var row = 0; row < 3; row++)
        {
            var spec = Rows[row];
            var step = spec.Spacing * 9 / density;                            // one image covers many blades' worth of width
            var count = (int)(w / step) + 2;
            for (var i = 0; i < count; i++)
            {
                var id = row * 100000L + i;
                var x = i * step + (Unit(id, 1) - 0.5) * step;
                var image = _clumps![(int)(Unit(id, 2) * _clumps.Count)];
                var height = strip * spec.Height * (0.9 + 0.35 * Unit(id, 3)) * 1.25;
                Plant(ctx, image, x, ground, height, Unit(id, 4) < 0.5, Wind(x, t + Unit(id, 5) * 0.3) * spec.Sway, 0.55 + 0.45 * (row / 2.0));
            }
            if (flowers && row == 1 && _flowers!.Count > 0)
            {
                var n = (int)(w / 130 * (0.5 + Strength));
                for (var i = 0; i < n; i++)
                {
                    const long salt = 900000;
                    var x = (i + 0.15 + 0.7 * Unit(salt + i, 1)) * (w / Math.Max(1, n));
                    var image = _flowers[(int)(Unit(salt + i, 2) * _flowers.Count)];
                    Plant(ctx, image, x, ground, strip * (1.0 + 0.7 * Unit(salt + i, 3)), Unit(salt + i, 4) < 0.5, Wind(x, t) * 1.1, 1);
                }
            }
        }
    }

    /// <summary>Draws one image standing on the ground at <paramref name="x"/>, sheared so its top moves more than its base.</summary>
    private static void Plant(DrawingContext ctx, Avalonia.Media.Imaging.Bitmap image, double x, double ground, double height, bool flip, double wind, double opacity)
    {
        var width = height * image.Size.Width / Math.Max(1, image.Size.Height);
        var shear = wind * 0.38;                                                // 0.38 = the top travels about a third of the height
        var m = Matrix.CreateTranslation(-width / 2, -height)                   // base of the image to the origin
              * Matrix.CreateScale(flip ? -1 : 1, 1)
              * new Matrix(1, 0, -shear, 1, 0, 0)                               // x += shear * (distance above the base)
              * Matrix.CreateTranslation(x, ground);
        using (ctx.PushTransform(m))
        using (ctx.PushOpacity(opacity))
            ctx.DrawImage(image, new Rect(0, 0, width, height));
    }

    /// <summary>Wind at a place and time, -1..1: slow waves rolling left to right, a faster ripple, and a gentle overall breathing.</summary>
    private double Wind(double x, double t) => windScale * (
        0.55 * Math.Sin(x * 0.011 - t * 1.5) + 0.30 * Math.Sin(x * 0.029 - t * 2.7 + 1.3) + 0.15 * Math.Sin(t * 0.8));

    private void DrawRow(DrawingContext ctx, Row row, int rowIndex, double w, double ground, double strip, double density, double t)
    {
        var geos = new StreamGeometry[row.Shades.Length];
        var gcs = new StreamGeometryContext[row.Shades.Length];
        for (var s = 0; s < geos.Length; s++) { geos[s] = new StreamGeometry(); gcs[s] = geos[s].Open(); }

        var step = row.Spacing / density;
        var count = (int)(w / step) + 2;
        for (var i = 0; i < count; i++)
        {
            var id = rowIndex * 100000L + i;
            var x = i * step + (Unit(id, 1) - 0.5) * step * 0.9;
            var height = strip * row.Height * (0.65 + 0.55 * Unit(id, 2));
            var lean = (Unit(id, 3) - 0.5) * 0.35 * height;                       // each blade's own resting lean
            var gust = Wind(x, t + Unit(id, 4) * 0.35) * row.Sway;                  // blades in a clump are slightly out of step
            var tipDx = lean + gust * height * 0.42;
            var bw = row.Width * (0.8 + 0.5 * Unit(id, 5));

            var g = gcs[(int)(Unit(id, 6) * row.Shades.Length)];
            var left = new Point(x - bw / 2, ground);
            // The blade bows along the wind: its middle moves a little less than its tip.
            g.BeginFigure(left, true);
            g.QuadraticBezierTo(new Point(x - bw * 0.30 + tipDx * 0.25, ground - height * 0.55), new Point(x + tipDx, ground - height));
            g.QuadraticBezierTo(new Point(x + bw * 0.30 + tipDx * 0.25, ground - height * 0.55), new Point(x + bw / 2, ground));
            g.EndFigure(true);
        }

        for (var s = 0; s < geos.Length; s++)
        {
            gcs[s].Dispose();
            ctx.DrawGeometry(Brush(row.Shades[s]), null, geos[s]);
            // Light falls on the tips and the roots sit in shade: one gradient, clipped to the blades just drawn.
            using (ctx.PushGeometryClip(geos[s]))
                ctx.FillRectangle(Shade(strip * row.Height * 1.3, ground), new Rect(0, ground - strip * row.Height * 1.3, w, strip * row.Height * 1.3 + 2));
        }
    }

    private void DrawFlowers(DrawingContext ctx, double w, double ground, double strip, double t)
    {
        var count = (int)(w / 120 * (0.5 + Strength));
        var stem = new Pen(Brush(C(0x2F, 0x78, 0x3A)), 1.3, lineCap: PenLineCap.Round);
        for (var i = 0; i < count; i++)
        {
            const long salt = 900000;
            var x = (i + 0.15 + 0.7 * Unit(salt + i, 1)) * (w / Math.Max(1, count));
            var height = strip * (0.95 + 0.7 * Unit(salt + i, 2));
            var sway = Wind(x, t + 0.1) * height * 0.32;
            var head = new Point(x + sway, ground - height);

            var stemGeo = new StreamGeometry();
            using (var g = stemGeo.Open())
            {
                g.BeginFigure(new Point(x, ground), false);
                g.QuadraticBezierTo(new Point(x + sway * 0.2, ground - height * 0.55), head);
                g.EndFigure(false);
            }
            ctx.DrawGeometry(null, stem, stemGeo);

            var petal = Petals[(int)(Unit(salt + i, 3) * Petals.Length)];
            var r = 2.2 + 1.6 * Unit(salt + i, 4);
            var bob = windScale * Math.Sin(t * 2.1 + i) * 0.25;                                // the head nods a little
            var spin = Unit(salt + i, 5) * Math.PI + bob;
            for (var k = 0; k < 5; k++)
            {
                var a = spin + k * (2 * Math.PI / 5);
                ctx.DrawEllipse(Brush(petal), null, new Point(head.X + Math.Cos(a) * r * 0.95, head.Y + Math.Sin(a) * r * 0.95), r * 0.8, r * 0.8);
            }
            ctx.DrawEllipse(Brush(C(0xFF, 0xE0, 0x6A)), null, head, r * 0.55, r * 0.55);
        }
    }

    private LinearGradientBrush Shade(double height, double ground)
    {
        var key = (Colors.Black, Math.Round(height));
        if (_shadeBrushes.TryGetValue(key, out var b)) return b;
        return _shadeBrushes[key] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x38, 0xE8, 0xFF, 0xA0), 0),      // sunlit tip
                new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 0.45),
                new GradientStop(Color.FromArgb(0x95, 0x02, 0x12, 0x06), 1),       // shaded root
            },
        };
    }

    private SolidColorBrush Brush(Color c)
    {
        if (!_brushes.TryGetValue(c, out var b)) _brushes[c] = b = new SolidColorBrush(c);
        return b;
    }

    private static Color C(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    /// <summary>Deterministic pseudo-random number in [0,1) for an item and a purpose.</summary>
    private static double Unit(long i, int salt)
    {
        var h = (ulong)(i * 73856093L) ^ (ulong)(salt * 19349663L);
        h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL; h ^= h >> 33;
        return (h >> 11) / (double)(1UL << 53);
    }
}
