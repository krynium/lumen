using Avalonia;
using SkiaSharp;

namespace MyConsole.Rendering;

// A fixed-size textured mesh draws both the kelp and the light on the sand in one pass.
internal sealed class KelpCanopy
{
    private const int Columns = 38;
    private const int Rows = 32;
    private const int Stride = Columns + 1;
    private readonly SKPoint[] _points = new SKPoint[Stride * (Rows + 1)];
    private readonly SKPoint[] _texture = new SKPoint[Stride * (Rows + 1)];
    private readonly SKColor[] _lighting = new SKColor[Stride * (Rows + 1)];
    private readonly Vertex[] _vertices = new Vertex[Stride * (Rows + 1)];
    private readonly ushort[] _indices = new ushort[Columns * Rows * 6];
    public Rect Bounds { get; }

    // Cache spatial phases on resize. Advancing a wave uses only the two time coefficients for this frame.
    private readonly record struct Phase(float Sin, float Cos)
    {
        public static Phase From(double angle) => new((float)Math.Sin(angle), (float)Math.Cos(angle));
        public float At(Phase time) => Sin * time.Cos + Cos * time.Sin;
    }

    private readonly record struct Vertex(SKPoint Source, float Flex, float Sand, Phase Sway, Phase Drift, Phase Light, Phase CrossLight);

    public KelpCanopy(Rect bounds, Rect crop, Size image)
    {
        Bounds = bounds;
        var index = 0;
        for (var row = 0; row <= Rows; row++)
        for (var col = 0; col <= Columns; col++)
        {
            var x = col / (double)Columns;
            var y = row / (double)Rows;
            var i = row * Stride + col;
            var source = new SKPoint((float)(crop.X + x * crop.Width), (float)(crop.Y + y * crop.Height));
            var u = source.X / image.Width;
            var v = source.Y / image.Height;
            _points[i] = new SKPoint((float)(bounds.X + x * bounds.Width), (float)(bounds.Y + y * bounds.Height));

            var sides = Math.Clamp(Math.Abs(u - 0.44) * 2.8, 0.10, 1);
            var border = Math.Clamp(Math.Min(u, 1 - u) * 35, 0, 1);
            var flex = (float)(image.Width * 0.013 * Math.Clamp((0.78 - v) * 1.7, 0, 1) * sides * border);
            var sand = (float)(Math.Clamp((v - 0.75) * 9, 0, 1) * Math.Clamp(Math.Min(u, 1 - u) * 5, 0, 1));
            _vertices[i] = new Vertex(source, flex, sand, Phase.From(u * 12 + v * 4.7), Phase.From(u * 6 - v * 9.1),
                Phase.From(v * 69 + u * 12 + 2 * Math.Sin(u * 17)), Phase.From(u * 30 - v * 23));

            if (row == Rows || col == Columns) continue;
            _indices[index++] = (ushort)i;
            _indices[index++] = (ushort)(i + 1);
            _indices[index++] = (ushort)(i + Stride);
            _indices[index++] = (ushort)(i + Stride);
            _indices[index++] = (ushort)(i + 1);
            _indices[index++] = (ushort)(i + Stride + 1);
        }
    }

    public void Draw(SKCanvas canvas, SKPaint paint, double time, double current, double sunlight)
    {
        var tide = time * (0.38 + 0.42 * current);
        var sway = Phase.From(tide);
        var drift = Phase.From(-tide * 0.58);
        var light = Phase.From(time * 0.86);
        var crossLight = Phase.From(-time * 0.53);
        for (var i = 0; i < _vertices.Length; i++)
        {
            ref readonly var v = ref _vertices[i];
            var bend = v.Flex * (float)current;
            var ripple = v.Drift.At(drift);
            _texture[i] = new SKPoint(v.Source.X + bend * (v.Sway.At(sway) + 0.35f * ripple),
                v.Source.Y + bend * 0.17f * ripple);
            var caustic = Math.Clamp(1 - Math.Abs(v.Light.At(light) + 0.48f * v.CrossLight.At(crossLight)) * 2, 0, 1);
            var shade = (byte)Math.Round(255 - 109 * sunlight * v.Sand * (1 - caustic));
            _lighting[i] = new SKColor(shade, shade, shade);
        }
        using var mesh = SKVertices.CreateCopy(SKVertexMode.Triangles, _points, _texture, _lighting, _indices);
        canvas.DrawVertices(mesh, SKBlendMode.Modulate, paint);
    }
}
