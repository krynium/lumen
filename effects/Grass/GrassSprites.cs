using Avalonia;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace MyConsole.Rendering;

/// <summary>The baked plants are shared by every pane. A local PNG pack can replace them.</summary>
internal sealed record GrassSprites(GrassSprite[] Tufts, GrassSprite[] SeedHeads, GrassSprite[] Flowers,
    GrassSprite[] GroundCover, GrassSprite[] FieldFlowers)
{
    private static readonly Lazy<GrassSprites> Default = new(() => new GrassSprites(
        Load("meadow", 4), Load("bermuda", 2), Load("flower", 2, [new(0.50, 0.08), new(0.66, 0.10)]),
        Load("sorrel", 2), Load("heliophila", 2, [new(0.26, 0.11), new(0.35, 0.06)])));
    public static readonly Lazy<Bitmap[]> Butterflies = new(() => [LoadButterfly(1), LoadButterfly(2)]);

    private static Stream Open(string name, int index) =>
        typeof(GrassSprites).Assembly.GetManifestResourceStream($"Grass.Art.{name}-{index}.png")
        ?? throw new FileNotFoundException($"Missing bundled meadow artwork {name}-{index}.");

    private static Bitmap LoadButterfly(int index)
    {
        using var stream = Open("butterfly", index);
        return Bitmap.DecodeToWidth(stream, 88, BitmapInterpolationMode.HighQuality);
    }

    private static GrassSprite[] Load(string name, int count, Point[]? crowns = null) => Enumerable.Range(1, count).Select(i =>
    {
        using var stream = Open(name, i);
        return GrassSprite.Read(stream, crowns?[i - 1]);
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
        return grass.Count > 0 ? new GrassSprites([.. grass], [], [.. flowers], [], [])
            : flowers.Count > 0 ? Default.Value with { Flowers = [.. flowers], FieldFlowers = [] } : Default.Value;
    }
}

internal sealed class GrassSprite
{
    public int Width { get; }
    public int Height { get; }
    public Point Crown { get; }
    private readonly List<SKShader> _levels = [];
    public Lazy<Bitmap> Bitmap { get; }

    private GrassSprite(byte[] data, Point? crown)
    {
        using var pixels = SKBitmap.Decode(data) ?? throw new InvalidDataException("Invalid plant image.");
        Width = pixels.Width;
        Height = pixels.Height;
        Crown = crown ?? new Point(0.5, 0.20);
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

    public static GrassSprite Read(Stream stream, Point? crown = null)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return new GrassSprite(buffer.ToArray(), crown);
    }
}
