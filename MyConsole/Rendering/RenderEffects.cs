using System;
using System.Collections.Generic;
using System.Linq;
using MyConsole.Profiles;

namespace MyConsole.Rendering;

/// <summary>An effect a user can pick: how it is named in Settings and how to build it.</summary>
/// <param name="Id">Stable name saved in profiles.json.</param>
/// <param name="DefaultStrength">Used when neither the profile nor the theme gives a strength.</param>
public sealed record EffectInfo(string Id, string Name, string Description, double DefaultStrength, Func<double, IRenderEffect> Create);

/// <summary>
/// The effect catalog and the rule for which effects a profile gets. To add an effect, implement
/// <see cref="IRenderEffect"/> and add one line to <see cref="All"/>; Settings, saving and animation need no changes.
/// </summary>
public static class RenderEffects
{
    /// <summary>Profile value that turns off an effect a theme would otherwise bring.</summary>
    public const string None = "none";

    public static readonly IReadOnlyList<EffectInfo> All =
    [
        new("glow", "Soft glow", "A blurred halo in the text's own colors.", 0.6, s => new GlowEffect(s)),
        new("neon", "Neon", "White-hot tube core with bright colored light around it.", 0.7, s => new NeonEffect(s)),
        new("rain", "Rain", "Rain falling across the screen with splashes along the bottom.", 0.6, s => new RainEffect(s)),
        new("grass", "Grass & flowers", "Grass and wildflowers swaying in the wind along the bottom edge.", 0.6, s => new GrassEffect(s)),
        new("neon-flicker", "Neon (flickering)", "Neon with an occasional faulty-tube flicker.", 0.7, s => new NeonEffect(s, flicker: true)),
    ];

    public static EffectInfo? Find(string? id) => All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The effect id and strength a profile ends up with after layering profile over theme, or null for none.</summary>
    public static (EffectInfo Info, double Strength)? Resolve(Profile profile)
    {
        var theme = Themes.Find(profile.Theme);
        var id = profile.Effect ?? theme?.Effect;
        if (string.Equals(id, None, StringComparison.OrdinalIgnoreCase) || Find(id) is not { } info) return null;
        var fromTheme = profile.Effect is null ? theme?.EffectStrength : null;
        var strength = Math.Clamp(profile.EffectStrength ?? fromTheme ?? info.DefaultStrength, 0, 1);
        return strength > 0 ? (info, strength) : null;
    }

    /// <summary>How often an animated effect wants to repaint, or null if it is static.</summary>
    public static TimeSpan? Interval(IRenderEffect e) =>
        e is IAnimatedEffect a && a.FrameInterval > TimeSpan.Zero && a.FrameInterval < TimeSpan.FromHours(1) ? a.FrameInterval : null;

    public static IReadOnlyList<IRenderEffect> For(Profile profile) =>
        Resolve(profile) is { } r ? [r.Info.Create(r.Strength)] : [];
}
