# Meadow grass artwork

![Meadow grass swaying behind a terminal prompt](../preview.webp)

The eight transparent images are Lumen's side-view renders of three CC0 Poly Haven assets.

| Images | Source | Artists |
| --- | --- | --- |
| `meadow-1` through `meadow-4` | [Grass Medium 01](https://polyhaven.com/a/grass_medium_01) | Rico Cilliers and Rob Tuytel |
| `bermuda-1` and `bermuda-2` | [Grass Bermuda 01](https://polyhaven.com/a/grass_bermuda_01) | Rico Cilliers |
| `flower-1` and `flower-2` | [Dandelion 01](https://polyhaven.com/a/dandelion_01) | Rico Cilliers and Rob Tuytel |

To reproduce the artwork, extract the three **1K Blender** downloads under a directory named for each asset ID. Keep the supplied `textures` directory beside each blend file. Run the following command from the repository root using Blender 5.2.

```sh
blender -b --factory-startup --disable-autoexec --python-exit-code 1 --python tools/bake-grass.py -- path/to/models effects/Grass/Assets
```

The bake uses the source materials, a low orthographic camera, soft daylight and a transparent background. The plugin embeds the images and animates them offline. To supply a local PNG pack, place root-aligned sprites under `%APPDATA%\myconsole\grass` on Windows or `~/.config/myconsole/grass` on macOS and Linux. Names beginning with `flower` follow the wildflowers switch.
