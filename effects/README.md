# Lumen effect plugins

Each effect is an independent .NET 11 class library and produces one `*.LumenEffect.dll`. The terminal draws the selected effects in stack order, and the settings pane builds each layer’s editor from its plugin definition.

[Emerald Lake](EmeraldLake/EmeraldLakePlugin.cs) includes an original, generated forest-lake image. **Lake breeze** controls the movement of the reflection. **Fish ripples** adds occasional rings. Set the breeze to zero and turn off fish ripples for a still backdrop.

[Kelp Forest](KelpForest/KelpForestPlugin.cs) animates an original underwater image. **Water current** sways the kelp, **Sunlight shimmer** moves light across the sand, and **Passing fish** brings a school through the clearing on entry and about every two and a half minutes thereafter. Set both sliders to zero and switch off the fish for a still scene.

## Photographic scenes

The four photographic scenes below share [Lumen.Effects.Scenery](../Lumen.Effects.Scenery). Each plugin embeds its own artwork, defines its motion in photograph coordinates, and supplies its own editor. Disabling every motion control keeps the original scene visible and stops its animation.

| Scene | Motion controls |
| --- | --- |
| [Glasswater Cove](GlasswaterCove/GlasswaterCovePlugin.cs) | Shore swell and refracted sunlight |
| [Woodland Brook](WoodlandBrook/WoodlandBrookPlugin.cs) | Stream current and a drifting leaf |
| [Willow Cove](WillowCove/WillowCovePlugin.cs) | Willow breeze and leaf-tip ripples |
| [Rain on Clover](RainOnClover/RainOnCloverPlugin.cs) | Meadow breeze and a falling dewdrop |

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
