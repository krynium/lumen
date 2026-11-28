using Avalonia;
using SkiaSharp;

namespace MyConsole.Rendering;

internal static class SilverSchool
{
    private const double Crossing = 11;
    private const double Period = 145;
    private static readonly (float X, float Y, float Size)[] Formation =
    [
        (0.9f, 0.15f, 0.88f), (0.15f, -0.50f, 0.84f), (0.02f, 0.48f, 1f),
        (-0.80f, -1.09f, 0.72f), (-0.98f, -0.19f, 0.94f), (-1.15f, 0.82f, 0.81f),
        (-1.87f, -0.68f, 0.78f), (-2.04f, 0.31f, 0.80f), (-2.95f, -0.28f, 0.66f)
    ];
    private static readonly Lazy<SKPath> Silhouette = new(() =>
    {
        var path = new SKPath();
        path.MoveTo(0.53f, 0);
        path.CubicTo(0.31f, -0.15f, 0.05f, -0.21f, -0.34f, -0.035f);
        path.LineTo(-0.56f, -0.14f);
        path.LineTo(-0.50f, 0);
        path.LineTo(-0.57f, 0.15f);
        path.LineTo(-0.33f, 0.035f);
        path.CubicTo(0.04f, 0.16f, 0.35f, 0.13f, 0.53f, 0);
        path.Close();
        return path;
    });
    private static readonly Lazy<SKShader> Scales = new(() => SKShader.CreateLinearGradient(
        new SKPoint(0, -0.15f), new SKPoint(0, 0.15f),
        [new SKColor(46, 81, 74), new SKColor(109, 151, 138), new SKColor(182, 204, 183), new SKColor(109, 142, 128)],
        [0, 0.44f, 0.59f, 1], SKShaderTileMode.Clamp));

    public static void Draw(SKCanvas canvas, Rect bounds, double time, double strength)
    {
        var visit = Math.Floor(time / Period);
        var age = time - visit * Period;
        if (age < 0 || age >= Crossing) return;
        var p = age / Crossing;
        var visibility = Math.Clamp(Math.Min(p * 7, (1 - p) * 6), 0, 1);
        var direction = visit % 2 == 0 ? 1 : -1;
        var along = 0.05 + 0.92 * p;
        var x = bounds.X + bounds.Width * (direction > 0 ? along : 1 - along);
        var y = bounds.Y + bounds.Height * (0.58 + 0.055 * Math.Sin(visit * 2.2 - p * 4));
        var size = Math.Min(bounds.Width * 0.032, bounds.Height * 0.050);
        size = Math.Min(size, 26);
        using var body = new SKPaint { IsAntialias = true, Shader = Scales.Value };
        using var detail = new SKPaint { IsAntialias = true };
        for (var i = 0; i < Formation.Length; i++)
        {
            var member = Formation[i];
            // A short bank travels from the head to the tail of the school.
            var turn = Math.Clamp((age - 4.4 - i * 0.065) / 1.7, 0, 1);
            var bank = Math.Sin(Math.PI * turn);
            var flash = bank * bank * bank * bank;
            var px = x + direction * size * (member.X * 1.26 + 0.12 * Math.Sin(age * 1.9 + i));
            var py = y + size * (member.Y * 0.69 + 0.12 * Math.Sin(age * 2.3 + i * 1.8) - 0.7 * turn);
            var length = (float)(size * member.Size * (1 - p * 0.22));
            var opacity = strength * visibility;
            body.Color = SKColors.White.WithAlpha((byte)(opacity * (184 + flash * 71)));
            using var restore = new SKAutoCanvasRestore(canvas);
            canvas.Translate((float)px, (float)py);
            canvas.Scale(direction * length, length);
            canvas.RotateDegrees((float)(-6 - 15 * bank + 3 * Math.Sin(age * 2.5 + i)));
            canvas.Scale((float)(1 - 0.32 * bank), (float)(0.85 + 0.3 * bank));
            canvas.DrawPath(Silhouette.Value, body);
            detail.Color = new SKColor(230, 241, 221, (byte)(opacity * flash * 230));
            canvas.DrawOval(0.065f, 0.01f, 0.32f, 0.055f, detail);
            detail.Color = new SKColor(26, 51, 45, (byte)(opacity * 190));
            canvas.DrawCircle(0.32f, -0.035f, 0.045f, detail);
        }
    }
}
