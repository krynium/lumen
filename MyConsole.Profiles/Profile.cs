namespace MyConsole.Profiles;

/// <summary>A launchable shell: what to run, and how its tab and terminal should look.</summary>
public sealed record Profile(
    string Name,
    string Command,
    string[] Args,
    string? Cwd = null,
    string Accent = Profile.DefaultAccent,
    string? Background = null,
    string? Foreground = null,
    IReadOnlyDictionary<string, string>? Env = null,
    string? FontFamily = null,
    double FontSize = double.NaN,
    string? CursorColor = null,
    BackgroundMedia? Image = null,
    BackgroundMedia? Video = null,
    string? Theme = null,
    string? Effect = null,
    double? EffectStrength = null,
    bool BoldIntenseText = true)
{
    public const string DefaultAccent = "#8E9AAF";
    // Avalonia measures in DIPs. Windows Terminal's 12 pt corresponds to 16 DIPs.
    public static double DefaultFontSize => OperatingSystem.IsWindows() ? 16 : 14;
    private readonly double _fontSize = FontSize;
    internal double? ConfiguredFontSize => double.IsNaN(_fontSize) ? null : _fontSize;
    public double FontSize { get => ConfiguredFontSize ?? DefaultFontSize; init => _fontSize = value; }
    public const double MinFontSize = 6, MaxFontSize = 72;
}

/// <summary>How a background image or video is drawn behind the terminal text.</summary>
public enum MediaFit { Cover, Contain, Stretch, Center }

/// <summary>A background image or video file and how to show it.</summary>
public sealed record BackgroundMedia(string Path, double Opacity = 0.35, MediaFit Fit = MediaFit.Cover);

/// <summary>A non-empty, ordered list of profiles and which one opens by default.</summary>
public sealed class ProfileSet
{
    public ProfileSet(IReadOnlyList<Profile> profiles, string defaultName)
    {
        if (profiles.Count == 0) throw new ArgumentException("A profile set needs at least one profile.", nameof(profiles));
        Profiles = profiles;
        Default = profiles.FirstOrDefault(p => Same(p.Name, defaultName)) ?? profiles[0];
    }

    public IReadOnlyList<Profile> Profiles { get; }
    public Profile Default { get; }

    internal static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
