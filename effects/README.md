# Lumen effect plugins

Each effect is an independent .NET 11 class library. Rain, Grass, Soft Glow, Neon and Flickering Neon each produce one `*.LumenEffect.dll`. The terminal draws the selected effect and the settings pane builds an editor from the same plugin definition.

## Build an effect

Start with [RainPlugin.cs](Rain/RainPlugin.cs) for the editor definition and [RainEffect.cs](Rain/RainEffect.cs) for the renderer. A plugin project references [Lumen.Effects](../Lumen.Effects/Lumen.Effects.csproj). Name the project or set its assembly name to `MyEffect.LumenEffect`. Bundled projects live under `effects/<name>/` and are included in the app build automatically.

Export a public, parameterless implementation of `IEffectPlugin`. Its `EffectInfo` supplies a stable ID, display name, default strength, settings and a factory. For example, a wind control can be declared and consumed in the same class.

```csharp
private static readonly EffectRange Wind = new("wind", "Wind velocity", -600, 600, 164, 1, " px/s");

public EffectInfo Effect { get; } = new(
    "example-rain", "Example rain", "Rain driven by a crosswind.", 0.6,
    [Wind], (strength, values) => new ExampleRainEffect(strength, Wind.Read(values)),
    context => context.Form());
```

Implement `IRenderEffect` to draw behind or above the text. Implement `IAnimatedEffect` for animation and `ICompositorBackdrop` for a backdrop that can paint independently of the UI thread. The factory reads settings when the effect is created. Keep JSON lookups out of the frame loop.

## Compose the editor

`EffectRange` supplies a bounded slider with a readout and unit. `EffectToggle` supplies a switch. Every effect supplies a `CreateEditor` factory that returns its complete Avalonia control. A standard editor can return `context.Form()` to compose strength and the declared properties in order.

For a bespoke editor, return a new `UserControl` from the plugin project. [RainEditor.axaml](Rain/RainEditor.axaml) and [its code-behind](Rain/RainEditor.axaml.cs) are a working example. Rain embeds `context.Strength()`, builds a signed velocity input, and places the reusable density slider and splash switch via `context.Field(property)`. Initialize custom controls from `context.Values` and send edits through `context.Set(key, value)`. A custom strength control can read `context.EffectiveStrength` and call `context.SetStrength(value)` with a value between 0 and 1. The host owns profile selection and persistence.

The profile stores values under `effectSettings.<effect-id>.<property-key>`. Keep IDs and property keys stable across releases. Switching effects restores each effect’s own values. Existing profiles can still use `effectStrength`. An explicit zero disables rendering and keeps the editor available. Unavailable plugins keep their saved settings.

## Install a separate package

Build the project with `dotnet build -c Release`. In Lumen, open **Settings → About → Open plugins folder**. Put the entry DLL and its private dependencies in a single child folder, then restart Lumen. Use `<EnableDynamicLoading>true</EnableDynamicLoading>` in a project with private dependencies and include its generated `.deps.json` with the build output.

Lumen loads these local .NET assemblies with the app’s permissions. The package shares the host’s effect SDK, terminal types, Avalonia and SkiaSharp. Each package gets its own assembly load context for private dependencies. Bundled effect IDs take precedence when two packages register the same ID. Discovery errors appear under **About → Effect plugins**.
