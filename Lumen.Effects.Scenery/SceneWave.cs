using SkiaSharp;

namespace MyConsole.Rendering.Scenery;

/// <summary>Mask and phase are sampled once in normalized photograph coordinates. Displacement is in source pixels.</summary>
public sealed record SceneWave(Func<double, double, double> Mask, Func<double, double, double> Phase,
    double Speed, double ShiftX = 0, double ShiftY = 0, double Shade = 0, Func<double, double>? Envelope = null)
{
    internal bool Active => ShiftX != 0 || ShiftY != 0 || Shade != 0;

    public static double Smooth(double low, double high, double value)
    {
        var t = Math.Clamp((value - low) / (high - low), 0, 1);
        return t * t * (3 - 2 * t);
    }
}

internal sealed class SceneMesh
{
    private const int Columns = 56;
    private const int Rows = 40;
    private const int Stride = Columns + 1;
    private readonly SKPoint[] _positions = new SKPoint[Stride * (Rows + 1)];
    private readonly SKPoint[] _samples = new SKPoint[Stride * (Rows + 1)];
    private readonly float[] _shade = new float[Stride * (Rows + 1)];
    private readonly SKColor[] _colors = new SKColor[Stride * (Rows + 1)];
    private readonly ushort[] _indices = new ushort[Columns * Rows * 6];
    private readonly Band[] _bands;

    private readonly record struct Influence(int Index, float Sin, float Cos, float Weight);
    private sealed record Band(SceneWave Wave, Influence[] Influences);

    public SceneMesh(SKImage image, IReadOnlyList<SceneWave> waves)
    {
        int index = 0;
        for (var row = 0; row <= Rows; row++)
            for (var col = 0; col <= Columns; col++)
            {
                var i = row * Stride + col;
                _positions[i] = new SKPoint(col * image.Width / (float)Columns, row * image.Height / (float)Rows);
                if (row == Rows || col == Columns) continue;
                _indices[index++] = (ushort)i;
                _indices[index++] = (ushort)(i + 1);
                _indices[index++] = (ushort)(i + Stride);
                _indices[index++] = (ushort)(i + Stride);
                _indices[index++] = (ushort)(i + 1);
                _indices[index++] = (ushort)(i + Stride + 1);
            }
        _bands = waves.Select(wave =>
        {
            var entries = new List<Influence>();
            for (var i = 0; i < _positions.Length; i++)
            {
                var x = _positions[i].X / image.Width;
                var y = _positions[i].Y / image.Height;
                var weight = (float)Math.Clamp(wave.Mask(x, y), 0, 1);
                if (weight == 0) continue;
                var (sin, cos) = Math.SinCos(wave.Phase(x, y));
                entries.Add(new(i, (float)sin, (float)cos, weight));
            }
            return new Band(wave, entries.ToArray());
        }).ToArray();
    }

    public void Draw(SKCanvas canvas, SKPaint paint, double time)
    {
        _positions.CopyTo(_samples, 0);
        Array.Clear(_shade);
        foreach (var band in _bands)
        {
            var wave = band.Wave;
            var amount = (float)(wave.Envelope?.Invoke(time) ?? 1);
            if (amount == 0) continue;
            var (sin, cos) = Math.SinCos(time * wave.Speed);
            foreach (var entry in band.Influences)
            {
                var weight = amount * entry.Weight;
                var offset = (float)(entry.Sin * cos + entry.Cos * sin) * weight;
                ref var uv = ref _samples[entry.Index];
                uv.X += offset * (float)wave.ShiftX;
                uv.Y += offset * (float)wave.ShiftY;
                _shade[entry.Index] += (weight + offset) * (float)(0.5 * wave.Shade);
            }
        }
        for (var i = 0; i < _colors.Length; i++)
        {
            var light = (byte)(255 - Math.Clamp(_shade[i], 0, 255));
            _colors[i] = new SKColor(light, light, light);
        }
        using var vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, _positions, _samples, _colors, _indices);
        canvas.DrawVertices(vertices, SKBlendMode.Modulate, paint);
    }
}
