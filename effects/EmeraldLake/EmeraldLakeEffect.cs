using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace MyConsole.Rendering;

public sealed class EmeraldLakeEffect(double strength, double breeze, bool fish) : ICompositorBackdrop
{
    private static readonly Lazy<SKImage> Landscape = new(() =>
    {
        using var stream = OpenLandscape();
        using var pixels = SKBitmap.Decode(stream);
        pixels.SetImmutable();
        return SKImage.FromBitmap(pixels);
    });
    private static readonly SKSamplingOptions Linear = new(SKFilterMode.Linear);
    private static readonly Lazy<SKShader> Texture = new(() =>
        Landscape.Value.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear));
    private static readonly Lazy<Bitmap> Fallback = new(() =>
    {
        using var stream = OpenLandscape();
        return new Bitmap(stream);
    });

    private readonly double _strength = Math.Clamp(strength, 0, 1);
    private readonly double _breeze = Math.Clamp(breeze, 0, 1);
    private Action<ImmediateDrawingContext, Rect, double>? _draw;
    public RenderStage Stage => RenderStage.BehindText;
    public TimeSpan FrameInterval => _strength > 0 && (_breeze > 0 || fish)
        ? TimeSpan.FromSeconds(1.0 / 24) : Timeout.InfiniteTimeSpan;

    private static Stream OpenLandscape() => typeof(EmeraldLakeEffect).Assembly.GetManifestResourceStream("EmeraldLake.lake.webp")
        ?? throw new FileNotFoundException("Missing embedded Emerald Lake landscape.");

    // Anchor a cover crop to the waterline when a split pane changes aspect ratio.
    private static Rect Crop(double width, double height, Size pane)
    {
        var scale = Math.Min(width / pane.Width, height / pane.Height);
        var w = Math.Min(width, pane.Width * scale);
        var h = Math.Min(height, pane.Height * scale);
        return new Rect((width - w) * 0.55, (height - h) * 0.51, w, h);
    }

    public Action<ImmediateDrawingContext, Rect, double> CreatePainter(Color foreground)
    {
        LakeSurface? surface = null;
        return (context, bounds, time) =>
        {
            if (_strength <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return;
            using var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease();
            if (lease is null)
            {
                var bitmap = Fallback.Value;
                using (context.PushOpacity(_strength, bounds))
                    context.DrawBitmap(bitmap, Crop(bitmap.Size.Width, bitmap.Size.Height, bounds.Size), bounds);
                return;
            }

            var canvas = lease.SkCanvas;
            var image = Landscape.Value;
            var source = Crop(image.Width, image.Height, bounds.Size);
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * _strength)) };
            if (_breeze == 0)
                canvas.DrawImage(image, source.ToSKRect(), bounds.ToSKRect(), Linear, paint);
            else
            {
                if (surface is null || surface.Bounds != bounds)
                    surface = new LakeSurface(bounds, source, image.Height);
                paint.Shader = Texture.Value;
                surface.Draw(canvas, paint, time, _breeze);
            }
            if (fish) DrawFishRise(canvas, bounds, source, image.Height, time);
        };
    }

    private void DrawFishRise(SKCanvas canvas, Rect bounds, Rect source, double imageHeight, double time)
    {
        const double period = 9.7;
        var cycle = Math.Floor(time / period);
        var age = time - cycle * period;
        if (age >= 3.6) return;
        var water = Math.Clamp((imageHeight * LakeSurface.Waterline - source.Y) / source.Height, 0, 1);
        var x = bounds.X + bounds.Width * (0.17 + 0.66 * ((0.54 + cycle * 0.618034) % 1));
        var depth = 0.31 + 0.32 * ((0.37 + cycle * 0.414214) % 1);
        var y = bounds.Y + bounds.Height * (water + depth * (1 - water));
        var radius = Math.Min(45, Math.Min(bounds.Width * 0.12, bounds.Height * (1 - water) * 0.65));
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.85f };
        for (var ring = 0; ring < 3; ring++)
        {
            var t = (age - ring * 0.34) / 2.9;
            if (t <= 0 || t >= 1) continue;
            var r = (float)(radius * Math.Sqrt(t));
            paint.Color = new SKColor(178, 214, 187, (byte)(110 * _strength * Math.Sin(Math.PI * t) * (1 - t)));
            canvas.DrawOval((float)x, (float)y, r, r * 0.18f, paint);
        }
    }

    public void Draw(DrawingContext context, RenderFrame frame) =>
        context.Custom(new LakeFrame(frame.Bounds, frame.Time, _draw ??= CreatePainter(frame.Foreground)));

    private sealed class LakeFrame(Rect bounds, double time, Action<ImmediateDrawingContext, Rect, double> draw) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Render(ImmediateDrawingContext context) => draw(context, bounds, time);
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
    }
}
