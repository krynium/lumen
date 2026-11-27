# Meadow grass artwork

![Meadow grass swaying behind a terminal prompt](../preview.webp)

The meadow combines twelve side-view plant renders from CC0 Poly Haven models with two original butterfly sprites.

| Images | Source | Artists |
| --- | --- | --- |
| `meadow-1` through `meadow-4` | [Grass Medium 01](https://polyhaven.com/a/grass_medium_01) | Rico Cilliers and Rob Tuytel |
| `bermuda-1` and `bermuda-2` | [Grass Bermuda 01](https://polyhaven.com/a/grass_bermuda_01) | Rico Cilliers |
| `flower-1` and `flower-2` | [Dandelion 01](https://polyhaven.com/a/dandelion_01) | Rico Cilliers and Rob Tuytel |
| `sorrel-1` and `sorrel-2` | [Shrub Sorrel 01](https://polyhaven.com/a/shrub_sorrel_01) | Rico Cilliers |
| `heliophila-1` and `heliophila-2` | [Flower Heliophila](https://polyhaven.com/a/flower_heliophila) | Jenelle van Heerden |

`butterfly-1` (small tortoiseshell) and `butterfly-2` (common blue) are AI-generated artwork created for Lumen. The renderer folds the wings around the body. Butterflies land on flower heads or grass when wildflowers are off. The **Butterflies** switch controls both species. At zero wind they rest and the scene draws a single frame.

To reproduce the plant artwork, extract the five **1K Blender** downloads under a directory named for each asset ID. Keep the supplied `textures` directory beside each blend file. Run the following command from the repository root using Blender 5.2.

```sh
blender -b --factory-startup --disable-autoexec --python-exit-code 1 --python tools/bake-grass.py -- path/to/models effects/Grass/Assets
```

The bake uses the source materials, a low orthographic camera, soft daylight and a transparent background. The plugin embeds the images and animates them offline. To supply a local PNG pack, place root-aligned sprites under `%APPDATA%\myconsole\grass` on Windows or `~/.config/myconsole/grass` on macOS and Linux. Names beginning with `flower` follow the wildflowers switch.
