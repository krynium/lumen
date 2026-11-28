using SkiaSharp;

namespace MyConsole.Rendering.Scenery;

/// <summary>Moves a detail from the original photograph, revealing a small registered background patch.</summary>
public sealed class PhotoDetail
{
    private readonly Lazy<(SKImage Sprite, SKRectI Bounds)> _sprite;
    private readonly SKPoint _pivot;
    public ScenePhoto Background { get; }

    public PhotoDetail(ScenePhoto original, ScenePhoto backgroundPatch, SKPoint pathOrigin, string outline, SKPoint pivot,
        string? backgroundOutline = null, float featherRadius = 1.2f)
    {
        _pivot = pivot;
        using var path = SKPath.ParseSvgPathData(outline);
        path.Offset(pathOrigin.X, pathOrigin.Y);
        var contour = new SKPath(path);
        var fillContour = contour;
        if (backgroundOutline is not null)
        {
            fillContour = SKPath.ParseSvgPathData(backgroundOutline);
            fillContour.Offset(pathOrigin.X, pathOrigin.Y);
        }
        _sprite = new(() =>
        {
            var bounds = SKRectI.Ceiling(contour.Bounds);
            bounds.Inflate(2, 2);
            using var surface = SKSurface.Create(new SKImageInfo(bounds.Width, bounds.Height));
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.Translate(-bounds.Left, -bounds.Top);
            using var ink = new SKPaint { Shader = original.Texture, IsAntialias = true };
            surface.Canvas.DrawPath(contour, ink);
            return (surface.Snapshot(), bounds);
        });
        Background = new ScenePhoto(original, () =>
        {
            var image = original.Image;
            using var surface = SKSurface.Create(new SKImageInfo(image.Width, image.Height));
            surface.Canvas.DrawImage(image, 0, 0);
            var position = SKMatrix.CreateTranslation(pathOrigin.X, pathOrigin.Y);
            using var sample = backgroundPatch.Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, ScenePhoto.Linear, position);
            using var feather = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, featherRadius);
            using var fill = new SKPaint
            {
                Shader = sample,
                MaskFilter = feather,
                IsAntialias = true,
                Style = SKPaintStyle.StrokeAndFill,
                StrokeWidth = 5
            };
            surface.Canvas.DrawPath(fillContour, fill);
            return surface.Snapshot();
        });
    }

    public void Draw(SKCanvas canvas, double dx, double dy, double angle, double width, double height, double opacity)
    {
        if (opacity <= 0 || width <= 0 || height <= 0) return;
        var (sprite, bounds) = _sprite.Value;
        using var restore = new SKAutoCanvasRestore(canvas);
        canvas.Translate(_pivot.X + (float)dx, _pivot.Y + (float)dy);
        canvas.RotateDegrees((float)angle);
        canvas.Scale((float)width, (float)height);
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1))) };
        canvas.DrawImage(sprite, bounds.Left - _pivot.X, bounds.Top - _pivot.Y, ScenePhoto.Linear, paint);
    }
}
