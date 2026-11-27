using Avalonia;
using Avalonia.Media;
using SkiaSharp;

namespace MyConsole.Rendering;

internal readonly record struct GrassPlant(float X, float Root, float Width, float Height, bool Mirror, double Flex, double Phase)
{
    public float Sway(double time, double wind) => wind == 0 ? 0 : (float)(wind * Flex * Height *
        (0.12 * Math.Sin(X * 0.013 - time * 1.6) + 0.055 * Math.Sin(X * 0.032 - time * 2.4 + Phase * 0.35)
        + 0.024 * Math.Sin(time * 3.1 + Phase)));
}

/// <summary>One textured mesh for all copies of a plant in a depth layer. Only positions change with the wind.</summary>
internal sealed class GrassBatch
{
    private const int Bands = 4;
    private const int Vertices = (Bands + 1) * 2;
    private readonly GrassSprite _sprite;
    private readonly GrassPlant[] _plants;
    private readonly byte _opacity;
    private readonly float _sourcePixelsPerDip;
    private readonly SKPoint[] _points, _texture;
    private readonly SKColor[] _colors;
    private readonly ushort[] _indices;

    public GrassBatch(GrassSprite sprite, GrassPlant[] plants, byte opacity)
    {
        _sprite = sprite;
        _plants = plants;
        _opacity = opacity;
        _sourcePixelsPerDip = sprite.Height / plants.Max(p => p.Height);
        _points = new SKPoint[plants.Length * Vertices];
        _texture = new SKPoint[_points.Length];
        _colors = new SKColor[_points.Length];
        _indices = new ushort[plants.Length * Bands * 6];
        int index = 0;
        for (int p = 0; p < plants.Length; p++)
        {
            var plant = plants[p];
            for (int band = 0; band <= Bands; band++)
            {
                var v = p * Vertices + band * 2;
                var y = sprite.Height * (1 - band / (float)Bands);
                _texture[v] = new SKPoint(plant.Mirror ? sprite.Width : 0, y);
                _texture[v + 1] = new SKPoint(plant.Mirror ? 0 : sprite.Width, y);
                // Let the terminal background through at the roots, where the prompt often sits.
                var alpha = band == 0 ? (byte)165 : band == 1 ? (byte)224 : (byte)255;
                _colors[v] = _colors[v + 1] = SKColors.White.WithAlpha(alpha);
                if (band == Bands) continue;
                _indices[index++] = (ushort)v;
                _indices[index++] = (ushort)(v + 1);
                _indices[index++] = (ushort)(v + 2);
                _indices[index++] = (ushort)(v + 2);
                _indices[index++] = (ushort)(v + 1);
                _indices[index++] = (ushort)(v + 3);
            }
        }
    }

    public void Draw(SKCanvas canvas, SKPaint paint, double time, double wind)
    {
        int v = 0;
        foreach (var plant in _plants)
        {
            var bend = plant.Sway(time, wind);
            for (int band = 0; band <= Bands; band++)
            {
                var t = band / (float)Bands;
                var x = plant.X + bend * t * t;
                var y = plant.Root - plant.Height * t;
                _points[v++] = new SKPoint(x - plant.Width * 0.5f, y);
                _points[v++] = new SKPoint(x + plant.Width * 0.5f, y);
            }
        }
        paint.Color = SKColors.White.WithAlpha(_opacity);
        var transform = canvas.TotalMatrix;
        var deviceScale = MathF.Sqrt(transform.SkewX * transform.SkewX + transform.ScaleY * transform.ScaleY);
        paint.Shader = _sprite.ShaderFor(_sourcePixelsPerDip / Math.Max(0.01f, deviceScale));
        using var mesh = SKVertices.CreateCopy(SKVertexMode.Triangles, _points, _texture, _colors, _indices);
        canvas.DrawVertices(mesh, SKBlendMode.Modulate, paint);
    }

    public void Draw(ImmediateDrawingContext ctx, double time, double wind)
    {
        var bitmap = _sprite.Bitmap.Value;
        foreach (var plant in _plants)
        {
            var tilt = plant.Sway(time, wind) / plant.Height;
            var rect = new Rect(-plant.Width / 2, -plant.Height, plant.Width, plant.Height);
            using (ctx.PushPreTransform(new Matrix(plant.Mirror ? -1 : 1, 0, -tilt, 1, plant.X, plant.Root)))
            using (ctx.PushOpacity(_opacity / 255.0, rect))
                ctx.DrawBitmap(bitmap, rect);
        }
    }
}
