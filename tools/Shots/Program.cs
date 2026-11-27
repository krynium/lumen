using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MyConsole.Rendering;
using MyConsole;
using MyConsole.Profiles;

// Renders the settings page offscreen to PNG files so the design can be reviewed without a display.
// usage: Shots <outputDir> [height] [--width=440]
var outDir = args.Length > 0 ? args[0] : "/tmp/shots";
Directory.CreateDirectory(outDir);

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

var temp = Path.Combine(Path.GetTempPath(), "mc-shots-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
using var store = new ProfileStore(Path.Combine(temp, "profiles.json"), () => ShellDetector.Detect(ShellEnvironment.Current()));
var settings = new AppSettings();
var view = new SettingsView(store, settings);
var widthArg = args.FirstOrDefault(a => a.StartsWith("--width="));
var width = widthArg is null ? 440 : int.Parse(widthArg["--width=".Length..]);
var window = new Window { Width = width, Height = args.Length > 1 && int.TryParse(args[1], out var height) ? height : 820, Background = new SolidColorBrush(Color.Parse("#1E1E1E")), Content = view };
window.Show();

void Shot(string name)
{
    Dispatcher.UIThread.RunJobs();
    using var frame = window.CaptureRenderedFrame();
    frame?.Save(Path.Combine(outDir, name + ".png"), PngBitmapEncoderOptions.Default);
}

T Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
var rail = Named<ListBox>("SettingsPages");
var sub = Named<ListBox>("ProfileSections");
string[] names = ["profiles", "general", "shortcuts", "about"];
for (var i = 0; i < names.Length; i++)
{
    rail.SelectedIndex = i;
    Shot(names[i]);
}
rail.SelectedIndex = 0;
sub.SelectedIndex = 0; Shot("profiles-appearance");
var effect = Named<ComboBox>("ProfileEffect");
effect.SelectedItem = RenderEffects.Find("rain"); Shot("effect-rain");
effect.SelectedItem = RenderEffects.Find("grass"); Shot("effect-grass");
sub.SelectedIndex = 1; Shot("profiles-shell");
sub.SelectedIndex = 2; Shot("profiles-background");
sub.SelectedIndex = 0;
var schemes = (MenuFlyout)Named<Button>("ChooseColorScheme").Flyout!;
schemes.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetName(i) == "Neon Nights")
    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
Shot("effect-from-theme");
effect.SelectedItem = "None"; Shot("effect-off");
Console.WriteLine("wrote " + outDir);

if (args.Contains("--grass"))
{
    var meadow = new Profile("Meadow", "sh", [], Background: "#17191B", Foreground: "#E2E4E0",
        Effect: "grass", FontSize: 18);
    const string prompt = "\e[38;2;196;213;182mPS C:\\lumen>\e[0m ";
    var output = string.Join("\r\n", prompt + "ls .\\effects -Directory -Name",
        "FlickeringNeon", "Glow", "Grass", "Neon", "Rain", "",
        prompt + "ls .\\effects\\Grass -Filter *.csproj -Name", "Grass.LumenEffect.csproj", "",
        prompt + "ls .\\effects\\Grass -Filter *.cs -Name", "GrassBatch.cs", "GrassEffect.cs", "GrassPlugin.cs",
        "GrassSprites.cs", "MeadowButterfly.cs", "", prompt);
    var terminal = TerminalControl.CreatePreview(meadow, output);
    var preview = new Window { Width = 840, SizeToContent = SizeToContent.Height, Content = terminal };
    preview.Show();
    var motion = args.Contains("--motion");
    Thread.Sleep(50);
    var snapshots = new List<Bitmap>();
    var clock = System.Diagnostics.Stopwatch.StartNew();
    for (var i = 0; i < (motion ? 240 : 1); i++)
    {
        var delay = TimeSpan.FromSeconds(i / 30.0) - clock.Elapsed;
        if (delay > TimeSpan.Zero) Thread.Sleep(delay);
        Dispatcher.UIThread.RunJobs();
        snapshots.Add(preview.CaptureRenderedFrame() ?? throw new InvalidOperationException("Missing preview frame."));
    }
    if (motion) Console.WriteLine(FormattableString.Invariant($"Capture fps {(snapshots.Count - 1) / clock.Elapsed.TotalSeconds:F3}"));
    // Encode after sampling so PNG compression cannot delay the next frame.
    snapshots[0].Save(Path.Combine(outDir, "grass-terminal.png"), PngBitmapEncoderOptions.Default);
    for (var i = 0; i < snapshots.Count; i++)
    {
        using var frame = snapshots[i];
        if (motion) frame.Save(Path.Combine(outDir, $"grass-{i:D3}.png"), PngBitmapEncoderOptions.Default);
    }
    terminal.ApplyProfile(meadow.WithEffectSetting("grass", "height", System.Text.Json.JsonSerializer.SerializeToElement(180)));
    Dispatcher.UIThread.RunJobs();
    using var tall = preview.CaptureRenderedFrame();
    tall?.Save(Path.Combine(outDir, "grass-tall.png"), PngBitmapEncoderOptions.Default);
    preview.Close();
}

if (args.Contains("--picker"))
{
    var cf = new ColorField(Colors.SeaGreen);
    var w3 = new Window { Width = 500, Height = 560, Background = new SolidColorBrush(Color.Parse("#1E1E1E")), Content = new Border { Padding = new Avalonia.Thickness(20), Child = cf } };
    w3.Show();
    Dispatcher.UIThread.RunJobs();
    var btn = cf.Children.OfType<Button>().First();
    btn.Flyout!.ShowAt(btn);
    for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(50); }
    w3.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "picker.png"), PngBitmapEncoderOptions.Default);
}

if (args.Contains("--glow"))
{
    var neon = Themes.Find("Neon Nights")!;
    var prof = new Profile("t", "/bin/sh", [], Theme: neon.Name, Foreground: neon.Foreground, Background: neon.Background, CursorColor: neon.Cursor, FontSize: 16);
    var plain = prof with { Effect = "grass", EffectStrength = 0.6 };
    var panel = new StackPanel { Spacing = 8, Children = { TerminalControl.CreatePreview(prof), TerminalControl.CreatePreview(plain) } };
    var w4 = new Window { Width = 900, Height = 600, Background = Brushes.Black, Content = panel };
    w4.Show();
    for (var i = 0; i < 12; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(100); }
    w4.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "glow.png"), PngBitmapEncoderOptions.Default);
}

if (args.Contains("--about"))
{
    var about = new AboutDialog();
    about.Show();
    for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(50); }
    about.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "about-dialog.png"), PngBitmapEncoderOptions.Default);
}
