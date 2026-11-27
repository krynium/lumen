using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace MyConsole.Rendering;

// Crown coordinates are measured on the baked plant. Apply the same four-band bend as the plant mesh.
internal readonly record struct MeadowPerch(GrassPlant Plant, Point Crown)
{
    public double X => Plant.X + (Crown.X - 0.5) * Plant.Width * (Plant.Mirror ? -1 : 1);

    public Point At(double time, double wind)
    {
        var rise = 1 - Crown.Y;
        var band = Math.Floor(rise * 4) / 4;
        var bend = band * band + (rise - band) * (2 * band + 0.25);
        return new Point(X + Plant.Sway(time, wind) * bend, Plant.Root - Plant.Height * rise);
    }
}

internal sealed class MeadowButterfly(Bitmap sprite, MeadowPerch[] route, int species, double span, double flightHeight)
{
    public static MeadowButterfly[] Place(List<MeadowPerch> perches, Size bounds, double grassHeight)
    {
        if (perches.Count == 0) return [];
        perches.Sort((a, b) => a.X.CompareTo(b.X));
        var count = bounds.Width >= 620 && perches.Count >= 4 ? 2 : 1;
        var visitors = new MeadowButterfly[count];
        for (var i = 0; i < count; i++)
        {
            var center = bounds.Width * (count == 1 ? 0.5 : i == 0 ? 0.26 : 0.75);
            // Adjacent flower heads sometimes overlap. Choose distinct stops across this patch.
            var stops = new List<MeadowPerch>(3);
            foreach (var perch in perches.OrderBy(p => Math.Abs(p.X - center)))
            {
                if (stops.All(other => Math.Abs(other.X - perch.X) > grassHeight)) stops.Add(perch);
                if (stops.Count == 3) break;
            }
            var route = stops.OrderBy(p => p.X).ToArray();
            if (i == 1) Array.Reverse(route);
            var span = Math.Clamp(grassHeight * 0.57, 17, 42) * (i == 0 ? 1 : 0.87);
            visitors[i] = new MeadowButterfly(GrassSprites.Butterflies.Value[i], route, i, span,
                Math.Min(bounds.Height * 0.13, grassHeight * 0.94));
        }
        return visitors;
    }

    public void Draw(ImmediateDrawingContext ctx, double time, double wind)
    {
        var still = wind <= 0;
        if (still) time = 0;
        var leg = still ? 0 : time / (6.1 + 0.9 * species) + (species == 0 ? 0.57 : 0.12);
        var index = (int)(Math.Floor(leg) % route.Length);
        var from = route[index].At(time, wind);
        var to = route[(index + 1) % route.Length].At(time, wind);
        var progress = Math.Clamp((leg - Math.Floor(leg) - 0.36) / 0.64, 0, 1);
        var t = progress * progress * (3 - 2 * progress);
        var arc = Math.Sin(Math.PI * t);
        var phase = species * 2.3 + time;
        var x = from.X + (to.X - from.X) * t + arc * span * (0.44 * Math.Sin(phase * 3.1) + 0.22 * Math.Sin(phase * 5.2));
        var y = from.Y + (to.Y - from.Y) * t - arc * flightHeight * (0.9 + 0.20 * Math.Sin(phase * 3.6));
        // Pivot on the thorax. Wings flex slowly on a perch, then alternate short beats and glides.
        var rest = 0.65 + 0.10 * Math.Sin(phase * 1.65);
        var beat = 0.59 + 0.37 * Math.Sin(phase * 27 + 1.4 * Math.Sin(phase * 3.2));
        var flight = Math.Min(1, arc * 5);
        var opening = rest + (beat - rest) * flight;
        var bank = (1 - t) * Math.Sin(route[index].X) + t * Math.Sin(route[(index + 1) % route.Length].X);
        var angle = bank * 0.34 + arc * (0.94 * Math.Sign(to.X - from.X) + 0.16 * Math.Sin(phase * 3.1));
        var bodyHeight = span * sprite.Size.Height / sprite.Size.Width;
        using var pose = ctx.PushPreTransform(Matrix.CreateRotation(angle) * Matrix.CreateTranslation(x, y - bodyHeight * 0.15));
        var half = sprite.Size.Width / 2;
        DrawWing(ctx, -1, new Rect(0, 0, half, sprite.Size.Height), bodyHeight, opening);
        DrawWing(ctx, 1, new Rect(half, 0, half, sprite.Size.Height), bodyHeight, opening);
    }

    private void DrawWing(ImmediateDrawingContext ctx, int side, Rect source, double height, double opening)
    {
        using var fold = ctx.PushPreTransform(new Matrix(opening, -side * 0.46 * (1 - opening), 0, 0.78, 0, 0));
        var left = side < 0 ? -span / 2 : 0;
        ctx.DrawBitmap(sprite, source, new Rect(left, -height * 0.49, span / 2, height));
    }
}
