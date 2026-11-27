using Avalonia.Media.Imaging;
using SkiaSharp;

namespace MyConsole.Rendering;

/// <summary>The baked plants are shared by every pane. A local PNG pack can replace them.</summary>
internal sealed record GrassSprites(GrassSprite[] Tufts, GrassSprite[] SeedHeads, GrassSprite[] Flowers)
{
    private static readonly Lazy<GrassSprites> Default = new(() => new GrassSprites(
        Load("meadow", 4), Load("bermuda", 2), Load("flower", 2)));

    private static GrassSprite[] Load(string name, int count) => Enumerable.Range(1, count).Select(i =>
    {
        using var stream = typeof(GrassSprites).Assembly.GetManifestResourceStream($"Grass.Art.{name}-{i}.png")
            ?? throw new FileNotFoundException($"Missing bundled grass sprite {name}-{i}.");
        return GrassSprite.Read(stream);
    }).ToArray();

    public static GrassSprites ForFolder(string path)
    {
        if (!Directory.Exists(path)) return Default.Value;
        var grass = new List<GrassSprite>();
        var flowers = new List<GrassSprite>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*.png").Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    using var stream = File.OpenRead(file);
                    var list = Path.GetFileName(file).StartsWith("flower", StringComparison.OrdinalIgnoreCase) ? flowers : grass;
                    list.Add(GrassSprite.Read(stream));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return grass.Count > 0 ? new GrassSprites([.. grass], [], [.. flowers])
            : flowers.Count > 0 ? Default.Value with { Flowers = [.. flowers] } : Default.Value;
    }
}

internal sealed class GrassSprite
{
    public int Width { get; }
    public int Height { get; }
    private readonly List<SKShader> _levels = [];
    public Lazy<Bitmap> Bitmap { get; }

    private GrassSprite(byte[] data)
    {
        using var pixels = SKBitmap.Decode(data) ?? throw new InvalidDataException("Invalid plant image.");
        Width = pixels.Width;
        Height = pixels.Height;
        BuildLevels(pixels);
        Bitmap = new(() =>
        {
            using var stream = new MemoryStream(data, writable: false);
            return new Bitmap(stream);
        });
    }

    // Prefilter fine blades in premultiplied alpha. A mesh rendered at 30 px still needs continuous edges.
    private void BuildLevels(SKBitmap pixels)
    {
        using var image = SKImage.FromBitmap(pixels);
        var linear = new SKSamplingOptions(SKFilterMode.Linear);
        var toSource = SKMatrix.CreateScale(Width / (float)pixels.Width, Height / (float)pixels.Height);
        _levels.Add(image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, linear, toSource));
        if (Math.Min(pixels.Width, pixels.Height) <= 16) return;
        using var half = pixels.Resize(new SKSizeI(pixels.Width / 2, pixels.Height / 2), linear);
        BuildLevels(half);
    }

    public SKShader ShaderFor(float sourcePixelsPerDevicePixel) =>
        _levels[Math.Clamp(Math.ILogB(sourcePixelsPerDevicePixel), 0, _levels.Count - 1)];

    public static GrassSprite Read(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return new GrassSprite(buffer.ToArray());
    }
}
