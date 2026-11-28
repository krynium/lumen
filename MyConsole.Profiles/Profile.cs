using System.Text.Json;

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
    bool BoldIntenseText = true,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>? EffectSettings = null)
{
    public IReadOnlyList<EffectLayer>? EffectStack { get; init; }
    public bool RetainCommandHistory { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();

    // Files written before profile IDs use the same identity in every window, including after a restart.
    internal static Guid LegacyId(string name)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("Lumen profile\n" + name.Trim().ToUpperInvariant());
        return new Guid(System.Security.Cryptography.SHA256.HashData(bytes).AsSpan(0, 16));
    }

    public IReadOnlyDictionary<string, JsonElement>? SettingsFor(string effectId) =>
        EffectSettings?.GetValueOrDefault(effectId);

    // Copy both levels so a duplicate profile can be edited independently.
    public Profile WithEffectSetting(string effectId, string key, JsonElement value)
    {
        var effects = EffectSettings is null
            ? new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(EffectSettings, StringComparer.OrdinalIgnoreCase);
        var fields = effects.TryGetValue(effectId, out var previous) ? new Dictionary<string, JsonElement>(previous) : new();
        fields[key] = value.Clone();
        effects[effectId] = fields;
        return this with { EffectSettings = effects };
    }

    public const string DefaultAccent = "#8E9AAF";
    // Avalonia measures in DIPs. Windows Terminal's 12 pt corresponds to 16 DIPs.
    public static double DefaultFontSize => OperatingSystem.IsWindows() ? 16 : 14;
    private readonly double _fontSize = FontSize;
    internal double? ConfiguredFontSize => double.IsNaN(_fontSize) ? null : _fontSize;
    public double FontSize { get => ConfiguredFontSize ?? DefaultFontSize; init => _fontSize = value; }
    public const double MinFontSize = 6, MaxFontSize = 72;
}

/// <summary>One independently configured instance in a profile's ordered effect stack.</summary>
public sealed record EffectLayer(string Effect, bool Enabled = true, double? Strength = null,
    IReadOnlyDictionary<string, JsonElement>? Settings = null)
{
    public EffectLayer WithSetting(string key, JsonElement value)
    {
        var fields = Settings is null ? new Dictionary<string, JsonElement>() : new(Settings);
        fields[key] = value.Clone();
        return this with { Settings = fields };
    }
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
        var seen = new HashSet<Guid>();
        Profiles = profiles.Select(p =>
        {
            if (seen.Add(p.Id)) return p;
            var id = Profile.LegacyId(p.Name);
            while (!seen.Add(id)) id = Guid.NewGuid();
            return p with { Id = id };
        }).ToArray();
        Default = Profiles.FirstOrDefault(p => Same(p.Name, defaultName)) ?? Profiles[0];
    }

    public IReadOnlyList<Profile> Profiles { get; }
    public Profile Default { get; }

    public Profile? Find(Guid? id, string? name)
    {
        if (id is { } stable) return Profiles.FirstOrDefault(p => p.Id == stable);
        if (string.IsNullOrWhiteSpace(name)) return null;
        var legacy = Profile.LegacyId(name);
        return Profiles.FirstOrDefault(p => p.Id == legacy) ?? Profiles.FirstOrDefault(p => Same(p.Name, name));
    }

    internal static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
