using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace MyConsole.Rendering;

/// <summary>
/// A reusable "blurred copy of the text" building block for effects: draws chosen runs (recolored as asked) into a
/// small offscreen bitmap, then paints it back enlarged and blurred with Skia. Keep one instance per layer.
/// </summary>
public sealed class BlurLayer
{
    private RenderTargetBitmap? _bitmap;
    private WriteableBitmap? _scratch;
    private PixelSize _size;

    /// <param name="color">Color to paint each run in, or null to leave it out of the layer.</param>
    /// <param name="sigma">Blur radius in control units.</param>
    /// <param name="additive">Add light to what is underneath (overlaps get brighter) instead of covering it.</param>
    public void Draw(DrawingContext ctx, RenderFrame frame, Func<StyledRun, Color?> color, double sigma, double alpha, bool additive = false)
    {
        const double shrink = 2;
        var size = new PixelSize(Math.Max(1, (int)Math.Ceiling(frame.Bounds.Width / shrink)), Math.Max(1, (int)Math.Ceiling(frame.Bounds.Height / shrink)));

        // The expensive part (draw the text, read the pixels back) only depends on the text, so redo it only
        // when the text or the size changed. Animating alpha or blur afterwards is nearly free.
        if (_source is null || frame.Version != _version || size != _size)
        {
            if (_bitmap is null || size != _size)
            {
                _bitmap?.Dispose();
                _bitmap = new RenderTargetBitmap(size, new Vector(96 / shrink, 96 / shrink));   // one DIP = one control unit
                _size = size;
            }
            using (var bc = _bitmap.CreateDrawingContext())
                frame.DrawRuns(bc, color);
            var pixels = CopyPixels(_bitmap);
            _source = pixels is null ? null : new PixelSource(pixels, size, _bitmap.Format);
            _version = frame.Version;
        }

        if (_source is null) { DrawStretched(ctx, shrink, alpha); return; }
        ctx.Custom(new SkiaBlurOperation(new Rect(frame.Bounds.Size), _source, shrink, sigma, alpha, additive, () => { }));
    }

    private PixelSource? _source;
    private int _version = -1;

    private byte[]? CopyPixels(RenderTargetBitmap rtb)
    {
        try
        {
            var format = rtb.Format ?? Avalonia.Platform.PixelFormat.Bgra8888;
            if (_scratch is null || _scratch.PixelSize != rtb.PixelSize)
            {
                _scratch?.Dispose();
                _scratch = new WriteableBitmap(rtb.PixelSize, rtb.Dpi, format, Avalonia.Platform.AlphaFormat.Premul);
            }
            using var fb = _scratch.Lock();
            rtb.CopyPixels(fb);
            var bytes = new byte[fb.RowBytes * fb.Size.Height];
            System.Runtime.InteropServices.Marshal.Copy(fb.Address, bytes, 0, bytes.Length);
            return bytes;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Fallback for non-Skia renderers: smooth stretching instead of a true blur.</summary>
    private void DrawStretched(DrawingContext ctx, double shrink, double alpha)
    {
        if (_bitmap is null) return;
        using (ctx.PushOpacity(Math.Clamp(alpha, 0, 1)))
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            ctx.DrawImage(_bitmap, new Rect(0, 0, _size.Width, _size.Height), new Rect(0, 0, _size.Width * shrink, _size.Height * shrink));
    }
}
