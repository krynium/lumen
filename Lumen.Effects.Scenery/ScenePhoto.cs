using Avalonia.Media.Imaging;
using SkiaSharp;

namespace MyConsole.Rendering.Scenery;

/// <summary>Immutable artwork shared by all panes displaying one scene.</summary>
public sealed class ScenePhoto
{
    internal static readonly SKSamplingOptions Linear = new(SKFilterMode.Linear);
    private readonly Lazy<SKImage> _image;
    private readonly Lazy<SKShader> _texture;
    private readonly Lazy<Bitmap> _fallback;
    public SKImage Image => _image.Value;
    internal SKShader Texture => _texture.Value;
    internal Bitmap Fallback => _fallback.Value;

    public ScenePhoto(Type owner, string resource)
    {
        Stream Open() => owner.Assembly.GetManifestResourceStream(resource)
            ?? throw new FileNotFoundException(resource, resource);
        _image = new(() =>
        {
            using var stream = Open();
            using var pixels = SKBitmap.Decode(stream) ?? throw new InvalidDataException(resource);
            pixels.SetImmutable();
            return SKImage.FromBitmap(pixels);
        });
        _texture = new(() => Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear));
        _fallback = new(() =>
        {
            using var stream = Open();
            return new Bitmap(stream);
        });
    }

    internal ScenePhoto(ScenePhoto original, Func<SKImage> makeBackground)
    {
        _image = new(makeBackground);
        _texture = new(() => Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear));
        _fallback = original._fallback;
    }
}
