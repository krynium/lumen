using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace MyConsole.Rendering;

public sealed class KelpForestEffect(double strength, double current, double sunlight, bool fish) : ICompositorBackdrop
{
    private static readonly SKSamplingOptions Linear = new(SKFilterMode.Linear);
    private static readonly Lazy<SKImage> Image = new(() =>
    {
        using var stream = OpenImage();
        using var pixels = SKBitmap.Decode(stream);
        pixels.SetImmutable();
        return SKImage.FromBitmap(pixels);
    });
    private static readonly Lazy<SKShader> Texture = new(() =>
        Image.Value.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear));
    private static readonly Lazy<Bitmap> Fallback = new(() =>
    {
        using var stream = OpenImage();
        return new Bitmap(stream);
    });
    private static Stream OpenImage() => typeof(KelpForestEffect).Assembly.GetManifestResourceStream("KelpForest.seascape.webp")
        ?? throw new FileNotFoundException("Missing embedded Kelp Forest image.");

    private readonly double _strength = Math.Clamp(strength, 0, 1);
    private readonly double _current = Math.Clamp(current, 0, 1);
    private readonly double _sunlight = Math.Clamp(sunlight, 0, 1);
    private readonly bool _fish = fish;
    private double? _schoolEpoch;
    private Painter? _snapshot;
    public RenderStage Stage => RenderStage.BehindText;
    public TimeSpan FrameInterval => _strength > 0 && (_current > 0 || _sunlight > 0 || _fish)
        ? TimeSpan.FromSeconds(1.0 / 24) : Timeout.InfiniteTimeSpan;

    public Action<ImmediateDrawingContext, Rect, double> CreatePainter(Color foreground)
    {
        var painter = new Painter(this);
        return (context, bounds, time) =>
        {
            // Show the first school on entry, even if the compositor has been running for hours.
            if (_schoolEpoch is null || time < _schoolEpoch.Value) _schoolEpoch = time;
            painter.Draw(context, bounds, time, time - _schoolEpoch.Value);
        };
    }

    public void Draw(DrawingContext context, RenderFrame frame) =>
        context.Custom(new Snapshot(frame.Bounds, frame.Time, _snapshot ??= new Painter(this)));

    private sealed class Snapshot(Rect bounds, double time, Painter painter) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Render(ImmediateDrawingContext context) => painter.Draw(context, bounds, time, time);
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
    }

    private sealed class Painter(KelpForestEffect effect)
    {
        private KelpCanopy? _canopy;

        private static Rect Crop(Size source, Size pane)
        {
            var scale = Math.Min(source.Width / pane.Width, source.Height / pane.Height);
            var width = Math.Min(source.Width, pane.Width * scale);
            var height = Math.Min(source.Height, pane.Height * scale);
            // Keep some sand in a wide pane and the sunlit blades in a vertical split.
            return new Rect((source.Width - width) * 0.61, (source.Height - height) * 0.82, width, height);
        }

        public void Draw(ImmediateDrawingContext context, Rect bounds, double time, double schoolTime)
        {
            if (effect._strength <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return;
            using var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease();
            if (lease is null)
            {
                var bitmap = Fallback.Value;
                using (context.PushOpacity(effect._strength, bounds))
                    context.DrawBitmap(bitmap, Crop(bitmap.Size, bounds.Size), bounds);
                return;
            }

            var canvas = lease.SkCanvas;
            var image = Image.Value;
            var imageSize = new Size(image.Width, image.Height);
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(effect._strength * 255)) };
            if (effect._current > 0 || effect._sunlight > 0)
            {
                if (_canopy is null || _canopy.Bounds != bounds)
                    _canopy = new KelpCanopy(bounds, Crop(imageSize, bounds.Size), imageSize);
                paint.Shader = Texture.Value;
                _canopy.Draw(canvas, paint, time, effect._current, effect._sunlight);
            }
            else
                canvas.DrawImage(image, Crop(imageSize, bounds.Size).ToSKRect(), bounds.ToSKRect(), Linear, paint);

            if (effect._fish) SilverSchool.Draw(canvas, bounds, schoolTime, effect._strength);
        }
    }

}
