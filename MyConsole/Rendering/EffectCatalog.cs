using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace MyConsole.Rendering;

/// <summary>Loads installed effect packages once at startup. Each package resolves its private dependencies locally.</summary>
public sealed class EffectCatalog
{
    private readonly Dictionary<string, EffectInfo> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _messages = [];
    public IReadOnlyList<EffectInfo> All { get; private set; } = [];
    public IReadOnlyList<string> Messages => _messages;
    public EffectInfo? Find(string? id) => id is null ? null : _byId.GetValueOrDefault(id);

    public static EffectCatalog Load(string directory, string? bundledDirectory = null)
    {
        var catalog = new EffectCatalog();
        foreach (var path in Directory.GetFiles(bundledDirectory ?? AppContext.BaseDirectory, "*.LumenEffect.dll").Order(StringComparer.Ordinal))
            catalog.LoadPackage(path, bundled: true);
        try
        {
            if (Directory.Exists(directory))
            {
                var dirs = Directory.GetDirectories(directory).Prepend(directory);
                var entries = dirs.SelectMany(d => Directory.GetFiles(d, "*.LumenEffect.dll")).Order(StringComparer.Ordinal);
                foreach (var path in entries) catalog.LoadPackage(Path.GetFullPath(path), bundled: false);
            }
        }
        catch (Exception e) { catalog._messages.Add($"Could not read the plugins folder: {e.Message}"); }
        catalog.All = catalog._byId.Values.ToArray();
        return catalog;
    }

    private void LoadPackage(string path, bool bundled)
    {
        var name = Path.GetFileName(path);
        try
        {
            var assembly = bundled ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : new PluginContext(path).LoadFromAssemblyPath(path);
            var types = assembly.GetExportedTypes().Where(t => !t.IsAbstract && typeof(IEffectPlugin).IsAssignableFrom(t)).ToArray();
            if (types.Length == 0) _messages.Add($"{name} has no effect plugin entry point.");
            foreach (var type in types)
                Register((IEffectPlugin)Activator.CreateInstance(type)!, name);
        }
        catch (Exception e) { _messages.Add($"{name}: {e.GetBaseException().Message}"); }
    }

    private void Register(IEffectPlugin plugin, string name)
    {
        var effect = plugin.Effect;
        if (string.IsNullOrWhiteSpace(effect.Id) || string.IsNullOrWhiteSpace(effect.Name)
            || string.Equals(effect.Id, RenderEffects.None, StringComparison.OrdinalIgnoreCase)
            || !double.IsFinite(effect.DefaultStrength) || effect.DefaultStrength is < 0 or > 1
            || effect.Create is null || effect.CreateEditor is null || effect.Properties is null || !ValidProperties(effect.Properties))
        {
            _messages.Add($"{name} contains an invalid definition for '{effect.Id}'.");
            return;
        }
        if (!_byId.TryAdd(effect.Id, effect)) _messages.Add($"{name}: effect ID '{effect.Id}' is already registered.");
    }

    private static bool ValidProperties(IReadOnlyList<EffectProperty> properties)
    {
        var keys = new HashSet<string> { RenderEffects.StrengthKey };
        foreach (var property in properties)
        {
            if (property is null || string.IsNullOrWhiteSpace(property.Key) || !keys.Add(property.Key)) return false;
            if (property is EffectRange r && !(double.IsFinite(r.Min) && double.IsFinite(r.Max) && r.Max > r.Min
                && r.Default >= r.Min && r.Default <= r.Max && double.IsFinite(r.Step) && r.Step > 0)) return false;
            if (property is not (EffectRange or EffectToggle)) return false;
        }
        return true;
    }

    private sealed class PluginContext(string path) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(path))
    {
        private readonly AssemblyDependencyResolver _resolver = new(path);
        protected override Assembly? Load(AssemblyName name)
        {
            // Rendering types cross the plugin boundary and must have the host's type identity.
            if (name.Name is "Lumen.Effects" or "MyConsole.Terminal" or "SkiaSharp" or "Avalonia"
                || name.Name?.StartsWith("Avalonia.", StringComparison.Ordinal) == true)
                return Default.LoadFromAssemblyName(name);
            return _resolver.ResolveAssemblyToPath(name) is { } dependency ? LoadFromAssemblyPath(dependency) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string name) => _resolver.ResolveUnmanagedDllToPath(name) is { } library
            ? LoadUnmanagedDllFromPath(library) : IntPtr.Zero;
    }
}
