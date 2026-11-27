using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace MyConsole.Rendering;

/// <summary>A meadow of lit plant cutouts. Wind travels across the strip while roots stay planted.</summary>
public sealed class GrassEffect(double strength, double heightScale = 1, double windScale = 1, bool flowers = true,
    bool butterflies = true) : ICompositorBackdrop
{
    public RenderStage Stage => RenderStage.BehindText;
    public TimeSpan FrameInterval => windScale > 0 ? TimeSpan.FromMilliseconds(33) : Timeout.InfiniteTimeSpan;
    public double Strength { get; } = Math.Clamp(strength, 0, 1);
    public static string SpriteFolder { get; } = Environment.GetEnvironmentVariable("MYCONSOLE_GRASS_DIR") ??
        Path.Combine(Path.GetDirectoryName(Profiles.ProfileStore.DefaultPath)!, "grass");

    private readonly Lazy<GrassSprites> _sprites = new(() => GrassSprites.ForFolder(SpriteFolder));
    private Action<ImmediateDrawingContext, Rect, double>? _draw;

    public Action<ImmediateDrawingContext, Rect, double> CreatePainter(Color foreground)
    {
        var sprites = _sprites.Value;
        Size extent = default;
        GrassBatch[] batches = [];
        MeadowButterfly[] visitors = [];
        return (ctx, bounds, time) =>
        {
            if (bounds.Width <= 0 || bounds.Height <= 0 || Strength <= 0) return;
            if (extent != bounds.Size)
            {
                extent = bounds.Size;
                (batches, visitors) = PlantMeadow(extent, sprites);
            }
            using (var lease = ctx.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease())
            {
                if (lease is null)
                {
                    foreach (var batch in batches) batch.Draw(ctx, time, windScale);
                }
                else
                {
                    using var paint = new SKPaint { IsAntialias = true };
                    foreach (var batch in batches) batch.Draw(lease.SkCanvas, paint, time, windScale);
                }
            }
            foreach (var visitor in visitors) visitor.Draw(ctx, time, windScale);
        };
    }

    public void Draw(DrawingContext ctx, RenderFrame frame) =>
        ctx.Custom(new GrassFrame(frame.Bounds, frame.Time, _draw ??= CreatePainter(frame.Foreground)));

    private sealed class GrassFrame(Rect bounds, double time, Action<ImmediateDrawingContext, Rect, double> draw) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Render(ImmediateDrawingContext context) => draw(context, bounds, time);
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
    }

    private (GrassBatch[], MeadowButterfly[]) PlantMeadow(Size size, GrassSprites sprites)
    {
        var height = Math.Clamp(size.Height * 0.12, 42, 115) * (0.65 + 0.70 * Strength) * heightScale;
        var density = 0.7 + 0.6 * Strength;
        var batches = new List<GrassBatch>();
        var blooms = new List<MeadowPerch>();
        var blades = new List<MeadowPerch>();

        void Row(GrassSprite[] choices, int seed, double spacing, double scale, double stiffness, byte opacity,
            List<MeadowPerch>? perches = null)
        {
            if (choices.Length == 0) return;
            var plants = new List<(GrassSprite Sprite, GrassPlant Plant)>();
            var step = height * spacing / density;
            var count = (int)Math.Ceiling(size.Width / step);
            for (var i = -1; i <= count; i++)
            {
                var id = seed * 100003L + i;
                var sprite = choices[(int)(Unit(id, 1) * choices.Length)];
                var h = height * scale * (0.72 + 0.48 * Unit(id, 2));
                var x = (i + 0.5 + (Unit(id, 3) - 0.5) * 0.58) * step;
                var plant = new GrassPlant((float)x, (float)(size.Height + h * (0.07 + 0.08 * Unit(id, 4))),
                    (float)(h * sprite.Width / sprite.Height), (float)h, Unit(id, 5) < 0.5, stiffness, Unit(id, 6) * Math.Tau);
                plants.Add((sprite, plant));
                if (butterflies && perches is not null)
                {
                    var perch = new MeadowPerch(plant, sprite.Crown);
                    if (perch.X >= 12 && perch.X <= size.Width - 12) perches.Add(perch);
                }
            }
            // Draw each species together within its depth layer. Texture coordinates and triangle indices stay fixed.
            foreach (var group in plants.GroupBy(p => p.Sprite))
                foreach (var chunk in group.Select(p => p.Plant).Chunk(512))
                    batches.Add(new GrassBatch(group.Key, chunk, opacity));
        }

        Row(sprites.Tufts, 1, 0.64, 0.93, 0.85, 165, blades);
        Row(sprites.SeedHeads, 2, 1.68, 1.23, 1.1, 220);
        if (flowers)
        {
            Row(sprites.FieldFlowers, 5, 5.35, 1.48, 0.81, 237, blooms);
            Row(sprites.Flowers, 3, 4.40, 1.30, 0.68, 238, blooms);
        }
        Row(sprites.Tufts, 4, 0.60, 0.82, 0.72, 245);
        Row(sprites.GroundCover, 6, 1.91, 0.46, 0.46, 235);
        return ([.. batches], MeadowButterfly.Place(blooms.Count > 0 ? blooms : blades, size, height));
    }

    private static double Unit(long index, int salt)
    {
        var h = (ulong)(index * 73856093L) ^ (ulong)(salt * 19349663L);
        h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL; h ^= h >> 33;
        return (h >> 11) / (double)(1UL << 53);
    }
}
