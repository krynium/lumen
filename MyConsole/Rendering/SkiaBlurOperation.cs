using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Skia;
using SkiaSharp;

namespace MyConsole.Rendering;

/// <summary>A small premultiplied bitmap shared between frames; the Skia image is built once, on first use.</summary>
internal sealed class PixelSource(byte[] pixels, PixelSize size, PixelFormat? format)
{
    private SKImage? _image;
    public PixelSize Size => size;

    public SKImage Image => _image ??= SKImage.FromPixelCopy(
        new SKImageInfo(size.Width, size.Height, format == PixelFormat.Rgba8888 ? SKColorType.Rgba8888 : SKColorType.Bgra8888, SKAlphaType.Premul),
        pixels, pixels.Length / size.Height);

    ~PixelSource() => _image?.Dispose();
}

/// <summary>
/// Draws a <see cref="PixelSource"/> blurred with Skia's own Gaussian filter, scaled up to the control.
/// Needs the Skia renderer (the desktop default); otherwise it runs the supplied fallback.
/// </summary>
internal sealed class SkiaBlurOperation(Rect bounds, PixelSource source, double scale, double sigma, double alpha, bool additive, Action fallback)
    : Avalonia.Rendering.SceneGraph.ICustomDrawOperation
{
    public Rect Bounds => bounds;
    public bool HitTest(Point p) => false;
    public bool Equals(Avalonia.Rendering.SceneGraph.ICustomDrawOperation? other) => false;
    public void Dispose() { }

    public void Render(ImmediateDrawingContext context)
    {
        var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
        if (lease is null) { fallback(); return; }
        using var l = lease.Lease();
        using var paint = new SKPaint
        {
            ImageFilter = SKImageFilter.CreateBlur((float)sigma, (float)sigma),
            Color = new SKColor(255, 255, 255, (byte)Math.Clamp(alpha * 255, 0, 255)),
            BlendMode = additive ? SKBlendMode.Plus : SKBlendMode.SrcOver,
        };
        l.SkCanvas.DrawImage(source.Image, new SKRect(0, 0, (float)(source.Size.Width * scale), (float)(source.Size.Height * scale)), paint);
    }
}
