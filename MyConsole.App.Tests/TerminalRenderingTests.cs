using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using MyConsole;
using MyConsole.Profiles;
using MyConsole.Rendering;
using MyConsole.Sessions;
using MyConsole.Terminal;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont();
}

[Collection("Avalonia")]
public class TerminalRenderingTests
{
    [Fact]
    public async Task Batched_glyphs_match_individually_positioned_cells_at_fractional_scale()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            const string sample = "Hello fi != => 0123456789";
            const double scale = 1.25, em = 16, width = 12 / scale;
            var face = new Typeface("fonts:Inter#Inter");
            var cache = new TerminalTextCache();
            cache.Reset(em, width);
            try
            {
                var shaped = cache.Get(sample, face, Brushes.White, CellAttrs.None);
                var grid = Assert.IsType<GlyphRun>(cache.GetGrid(shaped, sample, face));
                var size = new PixelSize(350, 50);
                var dpi = new Vector(96 * scale, 96 * scale);
                using var reference = new RenderTargetBitmap(size, dpi);
                using var batch = new RenderTargetBitmap(size, dpi);
                using (var ctx = reference.CreateDrawingContext())
                {
                    for (int i = 0; i < sample.Length; i++)
                    {
                        var cell = new FormattedText(sample[i].ToString(), CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight, face, em, Brushes.White);
                        ctx.DrawText(cell, new Point(8 + width * i, 8));
                    }
                }
                using (var ctx = batch.CreateDrawingContext())
                using (ctx.PushTransform(Matrix.CreateTranslation(8, 8)))
                    ctx.DrawGlyphRun(Brushes.White, grid);
                Assert.Equal(Png(reference), Png(batch));
            }
            finally { cache.Clear(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Retained_rows_match_a_fresh_render_after_edit_search_and_scroll()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            var profile = OperatingSystem.IsWindows()
                ? new Profile("wait", Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/q", "/c", "set /p wait="])
                : new Profile("wait", "/bin/sh", ["-c", "read value"]);
            using var host = new SessionHost();
            var panes = new PaneContainer(host, new ShellPane(profile.Name), _ => profile, false);
            var window = new Window { Width = 560, Height = 250, Content = panes };
            try
            {
                window.Show();
                panes.StartPanes();
                var pane = panes.Active;
                var emu = Assert.Single(host.Sessions).Emulator;
                byte[] Capture()
                {
                    pane.Repaint();
                    using var frame = window.CaptureRenderedFrame()!;
                    return Png(frame);
                }
                byte[] CheckWarmFrame()
                {
                    var warm = Capture();
                    pane.ApplyProfile(profile);
                    Assert.Equal(warm, Capture());
                    return warm;
                }
                void Output(string vt) => emu.Feed(Encoding.UTF8.GetBytes(vt));

                Output("\e[?25l\e[2J\e[Halpha\r\n\e[44msecond row\e[0m\r\n\e[4m中文\e[0m");
                var original = CheckWarmFrame();
                Output("\e[1;1Hbravo");
                var edited = CheckWarmFrame();
                Assert.False(original.SequenceEqual(edited));
                pane.Find("second", true, true);
                Assert.False(edited.SequenceEqual(CheckWarmFrame()));
                pane.ClearFind();
                Assert.Equal(edited, CheckWarmFrame());
                Output(string.Concat(Enumerable.Repeat("\r\nanother row", emu.Buffer.Rows + 1)));
                Assert.False(edited.SequenceEqual(CheckWarmFrame()));
            }
            finally { panes.CloseAll(); window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("rain", typeof(RainEffect))]
    [InlineData("grass", typeof(GrassEffect))]
    [InlineData("emerald-lake", typeof(EmeraldLakeEffect))]
    [InlineData("kelp-forest", typeof(KelpForestEffect))]
    [InlineData("rain-on-clover", typeof(RainOnCloverEffect))]
    [InlineData("willow-cove", typeof(WillowCoveEffect))]
    [InlineData("woodland-brook", typeof(WoodlandBrookEffect))]
    [InlineData("glasswater-cove", typeof(GlasswaterCoveEffect))]
    public async Task Backdrop_animates_behind_a_static_terminal_and_stops_when_hidden_or_removed(string id, Type type)
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            var plain = new Profile("preview", "sh", [], Effect: "none");
            var pane = TerminalControl.CreatePreview(plain);
            var window = new Window { Width = 640, Height = 280, Content = pane };
            byte[] Capture()
            {
                using var frame = window.CaptureRenderedFrame()!;
                return Png(frame);
            }
            try
            {
                window.Show();
                var text = Capture();
                pane.ApplyProfile(plain with { Effect = id });
                var animation = Assert.Single(pane.GetVisualDescendants().OfType<AnimatedBackdrop>());
                Assert.IsType(type, animation.ComposedEffect);
                var withEffect = Capture();
                Assert.False(text.SequenceEqual(withEffect));
                Assert.True(SpinWait.SpinUntil(() => !withEffect.SequenceEqual(Capture()), TimeSpan.FromSeconds(2)));
                pane.SetShown(false);
                var paused = Capture();
                Thread.Sleep(100);
                Assert.Equal(paused, Capture());
                pane.SetShown(true);
                Assert.True(SpinWait.SpinUntil(() => !paused.SequenceEqual(Capture()), TimeSpan.FromSeconds(2)));
                window.Content = null;
                Assert.Null(animation.ComposedEffect);
                window.Content = pane;
                Capture();
                Assert.IsType(type, animation.ComposedEffect);
                pane.ApplyProfile(plain);
                Assert.Null(animation.ComposedEffect);
                Assert.Equal(text, Capture());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("grass", "wind", null, null)]
    [InlineData("emerald-lake", "breeze", "fish", null)]
    [InlineData("kelp-forest", "current", "fish", "sunlight")]
    [InlineData("rain-on-clover", "breeze", "dew", null)]
    [InlineData("willow-cove", "breeze", "rings", null)]
    [InlineData("woodland-brook", "current", "leaf", null)]
    [InlineData("glasswater-cove", "swell", null, "sun")]
    public async Task Still_scenery_remains_visible_without_scheduling_an_animation(string effect, string wind, string? wildlife, string? lighting)
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            var plain = new Profile("preview", "sh", []);
            var pane = TerminalControl.CreatePreview(plain);
            var window = new Window { Width = 460, Height = 200, Content = pane };
            try
            {
                window.Show();
                using var before = window.CaptureRenderedFrame()!;
                var profile = (plain with { Effect = effect }).WithEffectSetting(effect, wind,
                    System.Text.Json.JsonSerializer.SerializeToElement(0));
                if (wildlife is not null)
                    profile = profile.WithEffectSetting(effect, wildlife, System.Text.Json.JsonSerializer.SerializeToElement(false));
                if (lighting is not null)
                    profile = profile.WithEffectSetting(effect, lighting, System.Text.Json.JsonSerializer.SerializeToElement(0));
                pane.ApplyProfile(profile);
                using var still = window.CaptureRenderedFrame()!;
                Assert.Null(Assert.Single(pane.GetVisualDescendants().OfType<AnimatedBackdrop>()).ComposedEffect);
                Assert.False(Png(before).SequenceEqual(Png(still)));
                Thread.Sleep(100);
                using var later = window.CaptureRenderedFrame()!;
                Assert.Equal(Png(still), Png(later));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static byte[] Png(Bitmap bitmap)
    {
        using var bytes = new MemoryStream();
        bitmap.Save(bytes, PngBitmapEncoderOptions.Default);
        return bytes.ToArray();
    }
}
