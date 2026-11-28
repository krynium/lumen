using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace MyConsole.Rendering.Scenery;

public abstract class PhotoBackdrop : ICompositorBackdrop
{
    private readonly ScenePhoto _photo;
    private readonly Point _focus;
    private readonly SceneWave[] _waves;
    private readonly double _strength;
    private double? _compositorStart;
    private Action<ImmediateDrawingContext, Rect, double>? _snapshot;
    public RenderStage Stage => RenderStage.BehindText;
    public TimeSpan FrameInterval { get; }

    protected PhotoBackdrop(ScenePhoto photo, double strength, Point focus, IEnumerable<SceneWave> waves, bool animateDetails = false)
    {
        _photo = photo;
        _focus = focus;
        _strength = Math.Clamp(strength, 0, 1);
        _waves = waves.Where(wave => wave.Active).ToArray();
        FrameInterval = _strength > 0 && (_waves.Length > 0 || animateDetails)
            ? TimeSpan.FromSeconds(1.0 / 24) : Timeout.InfiniteTimeSpan;
    }

    // The canvas is in photograph pixels, so a leaf or a ripple stays registered through pane resizes.
    protected virtual void DrawDetails(SKCanvas canvas, double time, double strength) { }

    private Rect Crop(double width, double height, Size pane)
    {
        var scale = Math.Min(width / pane.Width, height / pane.Height);
        var w = Math.Min(width, pane.Width * scale);
        var h = Math.Min(height, pane.Height * scale);
        return new Rect((width - w) * _focus.X, (height - h) * _focus.Y, w, h);
    }

    public Action<ImmediateDrawingContext, Rect, double> CreatePainter(Color foreground) => Painter(relativeTime: true);

    private Action<ImmediateDrawingContext, Rect, double> Painter(bool relativeTime)
    {
        SceneMesh? mesh = null;
        return (context, bounds, time) =>
        {
            if (_strength <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return;
            using var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease();
            if (lease is null)
            {
                var bitmap = _photo.Fallback;
                using (context.PushOpacity(_strength, bounds))
                    context.DrawBitmap(bitmap, Crop(bitmap.Size.Width, bitmap.Size.Height, bounds.Size), bounds);
                return;
            }
            if (relativeTime)
            {
                // Refocusing a tab replaces the painter. Keep the same scene clock for this effect instance.
                if (_compositorStart is null || time < _compositorStart.Value) _compositorStart = time;
                time -= _compositorStart.Value;
            }
            var canvas = lease.SkCanvas;
            var image = _photo.Image;
            var crop = Crop(image.Width, image.Height, bounds.Size);
            using var restore = new SKAutoCanvasRestore(canvas);
            canvas.ClipRect(bounds.ToSKRect());
            canvas.Translate((float)bounds.X, (float)bounds.Y);
            canvas.Scale((float)(bounds.Width / crop.Width), (float)(bounds.Height / crop.Height));
            canvas.Translate((float)-crop.X, (float)-crop.Y);
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * _strength)) };
            if (_waves.Length > 0)
            {
                mesh ??= new SceneMesh(image, _waves);
                paint.Shader = _photo.Texture;
                mesh.Draw(canvas, paint, time);
            }
            else
                canvas.DrawImage(image, 0, 0, ScenePhoto.Linear, paint);
            DrawDetails(canvas, time, _strength);
        };
    }

    public void Draw(DrawingContext context, RenderFrame frame) =>
        context.Custom(new Snapshot(frame.Bounds, frame.Time, _snapshot ??= Painter(relativeTime: false)));

    private sealed class Snapshot(Rect bounds, double time, Action<ImmediateDrawingContext, Rect, double> draw) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Render(ImmediateDrawingContext context) => draw(context, bounds, time);
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
    }
}
