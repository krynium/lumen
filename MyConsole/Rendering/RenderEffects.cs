using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MyConsole.Profiles;

namespace MyConsole.Rendering;

public static class RenderEffects
{
    public const string None = "none";
    internal const string StrengthKey = "strength";
    public static string PluginDirectory => Path.Combine(Path.GetDirectoryName(ProfileStore.DefaultPath)!, "plugins");
    private static readonly Lazy<EffectCatalog> Installed = new(() => EffectCatalog.Load(PluginDirectory));
    public static EffectCatalog Catalog => Installed.Value;
    public static IReadOnlyList<EffectInfo> All => Catalog.All;
    public static EffectInfo? Find(string? id) => Catalog.Find(id);

    /// <summary>Resolves the editor even when strength is zero so the user can turn the effect back up.</summary>
    internal static (EffectInfo Info, double Strength, EffectValues Values)? Settings(Profile profile, EffectCatalog catalog)
    {
        var theme = Themes.Find(profile.Theme);
        var info = catalog.Find(profile.Effect ?? theme?.Effect);
        if (info is null) return null;
        var values = new EffectValues(profile.SettingsFor(info.Id));
        var fallback = (profile.Effect is null ? theme?.EffectStrength : null) ?? info.DefaultStrength;
        var saved = new EffectRange(StrengthKey, "Strength", 0, 1, fallback, 0.01).Read(values);
        return (info, Math.Clamp(profile.EffectStrength ?? saved, 0, 1), values);
    }

    internal static IReadOnlyList<EffectLayer> Layers(Profile profile, EffectCatalog catalog)
    {
        if (profile.EffectStack is { } stack) return stack;
        return Settings(profile, catalog) is { } legacy
            ? [new EffectLayer(legacy.Info.Id, Strength: legacy.Strength, Settings: profile.SettingsFor(legacy.Info.Id))] : [];
    }

    internal static double Strength(EffectLayer layer, EffectInfo info) =>
        Math.Clamp(layer.Strength ?? info.DefaultStrength, 0, 1);

    public static (EffectInfo Info, double Strength)? Resolve(Profile profile)
    {
        foreach (var layer in Layers(profile, Catalog))
            if (layer.Enabled && Catalog.Find(layer.Effect) is { } info && Strength(layer, info) > 0)
                return (info, Strength(layer, info));
        return null;
    }

    public static TimeSpan? Interval(IRenderEffect e) =>
        e is IAnimatedEffect a && a.FrameInterval > TimeSpan.Zero && a.FrameInterval < TimeSpan.FromHours(1) ? a.FrameInterval : null;

    public static IReadOnlyList<IRenderEffect> For(Profile profile)
    {
        var effects = new List<IRenderEffect>();
        foreach (var layer in Layers(profile, Catalog))
        {
            if (!layer.Enabled || Catalog.Find(layer.Effect) is not { } info) continue;
            var strength = Strength(layer, info);
            if (strength > 0) effects.Add(info.Create(strength, new EffectValues(layer.Settings)));
        }
        return effects;
    }
}
