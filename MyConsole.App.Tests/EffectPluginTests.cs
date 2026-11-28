using System.Runtime.Loader;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MyConsole;
using MyConsole.Profiles;
using MyConsole.Rendering;

[Collection("Avalonia")]
public class EffectPluginTests
{
    [Fact]
    public void Separate_plugin_assemblies_load_through_the_external_package_path()
    {
        var empty = Directory.CreateTempSubdirectory("lumen-bundled-");
        try
        {
            var plugins = EffectCatalog.Load(AppContext.BaseDirectory, empty.FullName);
            Assert.Empty(plugins.Messages);
            string[] names = ["glow", "neon", "neon-flicker", "rain", "grass", "emerald-lake", "kelp-forest", "glasswater-cove", "woodland-brook", "willow-cove", "rain-on-clover"];
            var assemblies = names.Select(id =>
            {
                var info = Assert.IsType<EffectInfo>(plugins.Find(id));
                var effect = info.Create(info.DefaultStrength, new EffectValues(null));
                var assembly = effect.GetType().Assembly;
                Assert.NotEqual(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(assembly));
                return assembly.GetName().Name;
            });
            Assert.Equal(names.Length, assemblies.Distinct().Count());
        }
        finally { empty.Delete(); }
    }

    [Fact]
    public async Task Effect_editor_restores_per_effect_values_and_persists_on_reopen()
    {
        var temp = Directory.CreateTempSubdirectory("lumen-settings-");
        try
        {
            using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
            await ui.Dispatch(() =>
            {
                var path = Path.Combine(temp.FullName, "profiles.json");
                var profile = new Profile("First", "sh", [], Effect: "rain", EffectStrength: 0.4);
                using var store = new ProfileStore(path, () => new ProfileSet([profile, profile with { Name = "Second" }], "First"));
                var installed = EffectCatalog.Load(AppContext.BaseDirectory, temp.FullName);
                var settings = new SettingsView(store, new AppSettings(), installed);
                var window = new Window { Width = 340, Height = 640, Content = settings };
                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    T Named<T>(string name) where T : Control => settings.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
                    T Field<T>(string label) where T : Control
                    {
                        window.UpdateLayout();
                        return settings.GetVisualDescendants().OfType<T>()
                            .Single(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == label);
                    }
                    var rainEditor = settings.GetVisualDescendants().OfType<UserControl>()
                        .Single(c => c.GetType().FullName == typeof(RainEditor).FullName);
                    Assert.NotEqual(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(rainEditor.GetType().Assembly));
                    var effect = Named<ComboBox>("ProfileEffect");
                    Assert.Equal(40, Field<Slider>("Strength").Value);
                    Field<NumericUpDown>("Wind velocity").Value = -300;
                    Field<Slider>("Rain density").Value = 160;
                    Field<ToggleSwitch>("Ground splashes").IsChecked = false;
                    Field<Slider>("Strength").Value = 0;
                    effect.SelectedItem = installed.Find("grass");
                    Field<Slider>("Wind strength").Value = 25;
                    Field<ToggleSwitch>("Butterflies").IsChecked = false;
                    effect.SelectedItem = installed.Find("kelp-forest");
                    Field<Slider>("Water current").Value = 30;
                    Field<Slider>("Sunlight shimmer").Value = 80;
                    Field<ToggleSwitch>("Passing fish").IsChecked = false;
                    effect.SelectedItem = installed.Find("glasswater-cove");
                    Field<Slider>("Refracted sunlight").Value = 35;
                    effect.SelectedItem = installed.Find("woodland-brook");
                    Field<ToggleSwitch>("Drifting leaf").IsChecked = false;
                    effect.SelectedItem = installed.Find("willow-cove");
                    Field<Slider>("Willow breeze").Value = 75;
                    effect.SelectedItem = installed.Find("rain-on-clover");
                    Field<Slider>("Meadow breeze").Value = 15;
                    effect.SelectedItem = installed.Find("rain");
                    Assert.Equal(-300, Field<NumericUpDown>("Wind velocity").Value);
                    Assert.Equal(0, Field<Slider>("Strength").Value);
                    settings.SelectProfile("Second");
                    Assert.Equal(164, Field<NumericUpDown>("Wind velocity").Value);
                    settings.SelectProfile("First");
                    var scheme = Named<Button>("ChooseColorScheme");
                    var menu = Assert.IsType<MenuFlyout>(scheme.Flyout);
                    menu.ShowAt(scheme);
                    menu.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetName(i) == "Neon Nights")
                        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    menu.Hide();
                    Assert.Equal("Follow the theme", effect.SelectedItem);
                    Assert.NotNull(Field<Slider>("Tube brightness"));
                    effect.SelectedItem = installed.Find("rain");
                    Assert.False(Field<ToggleSwitch>("Ground splashes").IsChecked);
                    var sections = Named<ListBox>("ProfileSections");
                    sections.SelectedItem = "Background";
                    Dispatcher.UIThread.RunJobs();
                    var media = settings.GetVisualDescendants().OfType<MediaField>().First();
                    foreach (var field in media.Children.SelectMany(c => c.GetVisualChildren()).OfType<Control>())
                    {
                        var location = field.TranslatePoint(default, settings)!.Value;
                        Assert.InRange(location.X, 0, 340 - field.Bounds.Width + 1);
                    }
                }
                finally { window.Close(); }

                using var reopened = new ProfileStore(path, () => throw new InvalidOperationException());
                var saved = reopened.Current.Default;
                Assert.Equal("Neon Nights", saved.Theme);
                Assert.Equal(160, saved.SettingsFor("rain")!["rainfall"].GetDouble());
                Assert.Equal(25, saved.SettingsFor("grass")!["wind"].GetDouble());
                Assert.False(saved.SettingsFor("grass")!["butterflies"].GetBoolean());
                var kelp = saved.SettingsFor("kelp-forest")!;
                Assert.Equal(30, kelp["current"].GetDouble());
                Assert.Equal(80, kelp["sunlight"].GetDouble());
                Assert.False(kelp["fish"].GetBoolean());
                Assert.Equal(35, saved.SettingsFor("glasswater-cove")!["sun"].GetDouble());
                Assert.False(saved.SettingsFor("woodland-brook")!["leaf"].GetBoolean());
                Assert.Equal(75, saved.SettingsFor("willow-cove")!["breeze"].GetDouble());
                Assert.Equal(15, saved.SettingsFor("rain-on-clover")!["breeze"].GetDouble());
                Assert.Empty(RenderEffects.For(saved));
                Assert.Null(reopened.Current.Profiles[1].EffectSettings);
            }, CancellationToken.None);
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public async Task Stacked_effect_editors_keep_their_own_values_and_draw_in_order()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        var temp = Directory.CreateTempSubdirectory("lumen-stack-");
        try
        {
            await ui.Dispatch(() =>
            {
                var path = Path.Combine(temp.FullName, "profiles.json");
                var profile = new Profile("stack", "sh", [], Effect: "rain", EffectStrength: 0.42);
                using var store = new ProfileStore(path, () => new ProfileSet([profile], profile.Name));
                var editor = new SettingsView(store, new AppSettings(), RenderEffects.Catalog);
                var window = new Window { Width = 520, Height = 800, Content = editor };
                try
                {
                    window.Show();
                    var add = editor.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AddEffect");
                    void Add(string name) => ((MenuFlyout)add.Flyout!).Items.OfType<MenuItem>().Single(i => Equals(i.Header, name))
                        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Add("Soft glow");
                    var enableGlow = editor.GetVisualDescendants().OfType<CheckBox>().Single(b => AutomationProperties.GetName(b) == "Enable Soft glow");
                    enableGlow.IsChecked = false;
                    Add("Rain");
                    window.UpdateLayout();
                    var winds = editor.GetVisualDescendants().OfType<NumericUpDown>().Where(b => AutomationProperties.GetName(b) == "Wind velocity").ToArray();
                    Assert.Equal(2, winds.Length);
                    winds[0].Value = -200;
                    winds[1].Value = 300;
                    var move = editor.GetVisualDescendants().OfType<Button>().Last(b => AutomationProperties.GetName(b) == "Move Rain up");
                    move.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                finally { window.Close(); }
                var saved = ProfileFile.Parse(File.ReadAllText(path)).Set!.Default;
                var layers = saved.EffectStack!;
                Assert.Equal(new[] { "rain", "rain", "glow" }, layers.Select(e => e.Effect));
                Assert.Equal(0.42, layers[0].Strength);
                Assert.Equal(-200, layers[0].Settings!["wind"].GetDouble());
                Assert.Equal(300, layers[1].Settings!["wind"].GetDouble());
                Assert.False(layers[2].Enabled);
                var combo = saved with { EffectStack = [layers[0], layers[2] with { Enabled = true }, layers[1]] };
                Assert.Collection(RenderEffects.For(combo), e => Assert.IsType<RainEffect>(e), e => Assert.IsType<GlowEffect>(e), e => Assert.IsType<RainEffect>(e));
                var preview = TerminalControl.CreatePreview(combo);
                var display = new Window { Width = 640, Height = 320, Content = preview };
                try
                {
                    display.Show();
                    using var frame = display.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    var rain = preview.GetVisualDescendants().OfType<AnimatedBackdrop>().ToArray();
                    Assert.Equal(2, rain.Length);
                    Assert.All(rain, anim => Assert.IsType<RainEffect>(anim.ComposedEffect));
                }
                finally { display.Close(); }
            }, CancellationToken.None);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public async Task Nature_effect_properties_change_the_rendered_frame()
    {
        using var ui = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
        await ui.Dispatch(() =>
        {
            byte[] Draw(Profile p, double time = 1.7)
            {
                var frame = new RenderFrame { Bounds = new Rect(0, 0, 420, 180), Time = time, CellW = 10, CellH = 20,
                    Background = Colors.Black, Foreground = Colors.White, CursorColor = null, HasMedia = false,
                    Runs = [], DrawRun = (_, _, _, _) => { } };
                using var bitmap = new RenderTargetBitmap(new PixelSize(420, 180), new Vector(96, 96));
                using (var context = bitmap.CreateDrawingContext()) Assert.Single(RenderEffects.For(p)).Draw(context, frame);
                using var stream = new MemoryStream();
                bitmap.Save(stream, PngBitmapEncoderOptions.Default);
                return stream.ToArray();
            }
            void Check(string effect, string field, JsonElement value)
            {
                var original = new Profile("test", "sh", [], Effect: effect);
                Assert.False(Draw(original).SequenceEqual(Draw(original.WithEffectSetting(effect, field, value))), $"{effect}.{field}");
            }
            Check("rain", "wind", JsonSerializer.SerializeToElement(-480));
            Check("rain", "rainfall", JsonSerializer.SerializeToElement(200));
            Check("rain", "splashes", JsonSerializer.SerializeToElement(false));
            Check("grass", "height", JsonSerializer.SerializeToElement(150));
            Check("grass", "wind", JsonSerializer.SerializeToElement(0));
            Check("grass", "flowers", JsonSerializer.SerializeToElement(false));
            Check("grass", "butterflies", JsonSerializer.SerializeToElement(false));
            Check("emerald-lake", "breeze", JsonSerializer.SerializeToElement(0));
            Check("emerald-lake", "fish", JsonSerializer.SerializeToElement(false));
            Check("kelp-forest", "current", JsonSerializer.SerializeToElement(0));
            Check("kelp-forest", "sunlight", JsonSerializer.SerializeToElement(0));
            Check("kelp-forest", "fish", JsonSerializer.SerializeToElement(false));
            Check("rain-on-clover", "breeze", JsonSerializer.SerializeToElement(0));
            Check("rain-on-clover", "dew", JsonSerializer.SerializeToElement(false));
            Check("willow-cove", "breeze", JsonSerializer.SerializeToElement(0));
            Check("willow-cove", "rings", JsonSerializer.SerializeToElement(false));
            Check("woodland-brook", "current", JsonSerializer.SerializeToElement(0));
            Check("woodland-brook", "leaf", JsonSerializer.SerializeToElement(false));
            Check("glasswater-cove", "swell", JsonSerializer.SerializeToElement(0));
            Check("glasswater-cove", "sun", JsonSerializer.SerializeToElement(0));
            var kelp = new Profile("test", "sh", [], Effect: "kelp-forest");
            var withoutSchool = kelp.WithEffectSetting("kelp-forest", "fish", JsonSerializer.SerializeToElement(false));
            Assert.Equal(Draw(withoutSchool, 60), Draw(kelp, 60));
            Assert.False(Draw(withoutSchool, 150).SequenceEqual(Draw(kelp, 150)));
            var leaves = new Profile("test", "sh", [], Effect: "grass")
                .WithEffectSetting("grass", "flowers", JsonSerializer.SerializeToElement(false));
            Assert.False(Draw(leaves).SequenceEqual(Draw(leaves.WithEffectSetting("grass", "butterflies",
                JsonSerializer.SerializeToElement(false)))));
        }, CancellationToken.None);
    }
}
