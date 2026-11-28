using Avalonia;
using SkiaSharp;

namespace MyConsole.Rendering;

// The first strip spans the stationary forest. Only texture coordinates below the shore move.
internal sealed class LakeSurface
{
    public const double Waterline = 0.521;
    private const int Columns = 16;
    private const int Rows = 34;
    private const int Stride = Columns + 1;
    private readonly SKPoint[] _points = new SKPoint[(Rows + 2) * Stride];
    private readonly SKPoint[] _source = new SKPoint[(Rows + 2) * Stride];
    private readonly SKPoint[] _texture;
    private readonly ushort[] _indices = new ushort[(Rows + 1) * Columns * 6];
    private readonly float _amplitude;
    public Rect Bounds { get; }

    public LakeSurface(Rect bounds, Rect crop, double imageHeight)
    {
        Bounds = bounds;
        var shore = Math.Clamp((imageHeight * Waterline - crop.Y) / crop.Height, 0, 1);
        _amplitude = (float)(Math.Min(crop.Height, crop.Width) * 0.006);
        var index = 0;
        for (var row = 0; row <= Rows + 1; row++)
        {
            var y = row == 0 ? 0 : shore + (1 - shore) * (row - 1) / Rows;
            for (var column = 0; column <= Columns; column++)
            {
                var x = column / (double)Columns;
                var i = row * Stride + column;
                _points[i] = new SKPoint((float)(bounds.X + x * bounds.Width), (float)(bounds.Y + y * bounds.Height));
                _source[i] = new SKPoint((float)(crop.X + x * crop.Width), (float)(crop.Y + y * crop.Height));
                if (column == Columns || row == Rows + 1) continue;
                _indices[index++] = (ushort)i;
                _indices[index++] = (ushort)(i + 1);
                _indices[index++] = (ushort)(i + Stride);
                _indices[index++] = (ushort)(i + Stride);
                _indices[index++] = (ushort)(i + 1);
                _indices[index++] = (ushort)(i + Stride + 1);
            }
        }
        _texture = (SKPoint[])_source.Clone();
    }

    public void Draw(SKCanvas canvas, SKPaint paint, double time, double breeze)
    {
        var phase = time * (0.65 + breeze * 1.2);
        for (var row = 2; row <= Rows + 1; row++)
        {
            var depth = (row - 1) / (double)Rows;
            var amplitude = _amplitude * breeze * depth;
            for (var column = 0; column <= Columns; column++)
            {
                var i = row * Stride + column;
                var wave = Math.Sin(row * 1.24 + column * 0.37 - phase);
                var swell = Math.Sin(row * 0.61 - column * 0.22 + phase * 0.73);
                _texture[i] = new SKPoint(_source[i].X + (float)(amplitude * (wave + 0.45 * swell)),
                    _source[i].Y + (float)(amplitude * (0.57 * wave - 0.8 * swell)));
            }
        }
        using var mesh = SKVertices.CreateCopy(SKVertexMode.Triangles, _points, _texture, null, _indices);
        canvas.DrawVertices(mesh, SKBlendMode.Modulate, paint);
    }
}
