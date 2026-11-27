"""Bake Lumen's grass sprites using Blender in background mode.

blender -b --factory-startup --disable-autoexec --python tools/bake-grass.py -- <model-folder> <sprite-folder>
Supply the 1K Poly Haven Blender files and their adjacent textures/ directories.
"""
import math
from pathlib import Path
import sys

import bpy
from mathutils import Vector


def sun(scene, name, position, energy, color, angle):
    lamp = bpy.data.lights.new(name, "SUN")
    lamp.energy, lamp.color, lamp.angle = energy, color, math.radians(angle)
    obj = bpy.data.objects.new(name, lamp)
    scene.collection.objects.link(obj)
    obj.rotation_euler = (-Vector(position)).to_track_quat("-Z", "Y").to_euler()


def render_variant(model, parts, output, yaw):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    names = {name for name, _, _, _ in parts}
    with bpy.data.libraries.load(str(model)) as (source, target):
        if not names.issubset(source.objects):
            raise ValueError(f"Missing plant mesh in {model}")
        target.objects = sorted(names)
    meshes = {obj.name: obj.data for obj in target.objects}
    if model.parent.name == "grass_medium_01":
        grass = bpy.data.materials["grass_medium_01"].node_tree.nodes["grass_medium_01"]
        grass.inputs["Hue"].default_value = 0.53
        grass.inputs["Saturation"].default_value = 1.08

    points = []
    for name, x, y, angle in parts:
        obj = bpy.data.objects.new("Plant", meshes[name])
        scene.collection.objects.link(obj)
        obj.rotation_euler.z = math.radians(angle)
        obj.location = (x, y, 0)
        bpy.context.view_layer.update()
        points.extend(obj.matrix_world @ v.co for v in obj.data.vertices)
    for image in bpy.data.images:
        if image.source == "FILE" and not image.packed_file:
            image.filepath = str(model.parent / "textures" / bpy.path.basename(image.filepath.replace("\\", "/")))
            if not Path(image.filepath).is_file():
                raise FileNotFoundError(image.filepath)

    scene.world = bpy.data.worlds.new("Open sky")
    scene.world.use_nodes = True
    sky = scene.world.node_tree.nodes.get("Background")
    sky.inputs["Color"].default_value = (0.78, 0.87, 1.0, 1)
    sky.inputs["Strength"].default_value = 0.85
    sun(scene, "Daylight", (-0.85, -0.55, 1.4), 2.6, (1.0, 0.96, 0.88), 18)
    sun(scene, "Backlight", (0.6, 1.0, 0.85), 1.8, (0.94, 1.0, 0.90), 28)

    camera = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    scene.collection.objects.link(camera)
    scene.camera = camera
    angle = math.radians(yaw)
    direction = Vector((math.sin(angle), -math.cos(angle), 0.15)).normalized()
    orientation = (-direction).to_track_quat("-Z", "Y")
    right, up = orientation @ Vector((1, 0, 0)), orientation @ Vector((0, 1, 0))
    xs, ys = [p.dot(right) for p in points], [p.dot(up) for p in points]
    center = right * ((min(xs) + max(xs)) / 2) + up * ((min(ys) + max(ys)) / 2)
    width, height = (max(xs) - min(xs)) * 1.03, (max(ys) - min(ys)) * 1.03
    camera.location = center + direction * 2
    camera.rotation_euler = orientation.to_euler()
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = max(width, height)
    scene.render.resolution_x = round(448 * width / max(width, height))
    scene.render.resolution_y = round(448 * height / max(width, height))
    scene.render.resolution_percentage = 100
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.cycles.transparent_max_bounces = 16
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.exposure = 0.65
    scene.render.filepath = str(output)
    bpy.ops.render.render(write_still=True)


def bake_understory(source, destination):
    sorrel = source / "shrub_sorrel_01" / "shrub_sorrel_01.blend"
    for index, (variants, yaw) in enumerate([("bcfc", -18), ("cfbb", 34)], 1):
        parts = [(f"shrub_sorrel_01_{letter}", (i - 1.5) * 0.029,
                  0.012 * math.sin(i * 2), i * 71) for i, letter in enumerate(variants)]
        render_variant(sorrel, parts, destination / f"sorrel-{index}.png", yaw)

    blooms = source / "flower_heliophila" / "flower_heliophila.blend"
    for index, (variant, yaw) in enumerate([("small", 12), ("medium", 68)], 1):
        render_variant(blooms, [(f"flower_heliophila_{variant}_LOD0", 0, 0, 0)],
                       destination / f"heliophila-{index}.png", yaw)


def main():
    source, destination = (Path(p).resolve() for p in sys.argv[sys.argv.index("--") + 1:])
    destination.mkdir(parents=True, exist_ok=True)
    for asset, variants in [
        ("grass_medium_01", [("large_a_LOD0", 10), ("large_b_LOD0", 82), ("mid_a_LOD0", -33), ("mid_c_LOD0", 50)]),
        ("dandelion_01", [("a_LOD0", -8), ("b_LOD0", 46)]),
    ]:
        model = next((source / asset).glob("*.blend"))
        for index, (suffix, angle) in enumerate(variants):
            name = ("flower" if asset == "dandelion_01" else "meadow") + f"-{index + 1}.png"
            render_variant(model, [(f"{asset}_{suffix}", 0, 0, 0)], destination / name, angle)

    asset = "grass_bermuda_01"
    model = next((source / asset).glob("*.blend"))
    for index in range(2):
        parts = []
        for i, suffix in enumerate(["medium_c", "seedling_b", "medium_e", "seedling_a", "medium_a", "medium_f", "seedling_d"]):
            angle = math.radians(137.5 * i)
            parts.append((f"{asset}_{suffix}", 0.031 * math.cos(angle), 0.027 * math.sin(angle), 53 * i + index * 61))
        render_variant(model, parts, destination / f"bermuda-{index + 1}.png", index * 71)
    bake_understory(source, destination)


if __name__ == "__main__":
    main()
