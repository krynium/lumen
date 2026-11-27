"""Draws the app icon: a dark rounded square with a neon prompt (>_). Run: python3 tools/icon/make_icon.py
Writes MyConsole/Assets/icon.png (1024), icon.ico and, on macOS, icon.icns."""
import os, subprocess, shutil, tempfile
from PIL import Image, ImageDraw, ImageFilter

S = 1024
out = os.path.join(os.path.dirname(__file__), "..", "..", "MyConsole", "Assets")
os.makedirs(out, exist_ok=True)

def rounded_mask(size, radius):
    m = Image.new("L", (size, size), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size - 1, size - 1], radius, fill=255)
    return m

# background: deep night gradient
bg = Image.new("RGBA", (S, S))
px = bg.load()
for y in range(S):
    t = y / S
    for x in range(S):
        d = ((x - S * 0.3) ** 2 + (y - S * 0.2) ** 2) ** 0.5 / S
        r = int(12 + 26 * max(0, 1 - d * 1.6)); g = int(10 + 12 * max(0, 1 - d * 1.6)); b = int(24 + 40 * max(0, 1 - d * 1.5))
        px[x, y] = (r, g, b, 255)

def glyph(color, width):
    layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    # chevron >
    d.line([(285, 330), (505, 512), (285, 694)], fill=color, width=width, joint="curve")
    for p in [(285, 330), (505, 512), (285, 694)]:
        d.ellipse([p[0] - width // 2, p[1] - width // 2, p[0] + width // 2, p[1] + width // 2], fill=color)
    # underscore cursor
    d.rounded_rectangle([560, 690 - width // 2, 760, 690 + width // 2], width // 2, fill=color)
    return layer

magenta, cyan, white = (255, 46, 196, 255), (0, 229, 255, 255), (255, 255, 255, 255)
img = bg.copy()
# neon glow: wide haze, tight halo, then the tube itself with a white-hot core
for color, blur, alpha in [(magenta, 70, 0.9), (magenta, 26, 1.0), (cyan, 14, 0.5)]:
    g = glyph(color, 70).filter(ImageFilter.GaussianBlur(blur))
    g.putalpha(g.getchannel("A").point(lambda v, a=alpha: min(255, int(v * a * 1.6))))
    img = Image.alpha_composite(img, g)
img = Image.alpha_composite(img, glyph(magenta, 64))
img = Image.alpha_composite(img, glyph((255, 190, 240, 255), 34))
img = Image.alpha_composite(img, glyph(white, 14))

# thin rim light
rim = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ImageDraw.Draw(rim).rounded_rectangle([3, 3, S - 4, S - 4], 220, outline=(255, 255, 255, 38), width=4)
img = Image.alpha_composite(img, rim)

# macOS icons keep ~10% margin so the squircle matches system icons
canvas = Image.new("RGBA", (S, S), (0, 0, 0, 0))
inner = img.resize((824, 824), Image.LANCZOS)
inner.putalpha(rounded_mask(824, 185))
canvas.paste(inner, (100, 100), inner)
canvas.save(os.path.join(out, "icon.png"))
canvas.resize((256, 256), Image.LANCZOS).save(os.path.join(out, "icon.ico"), sizes=[(16, 16), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])

if shutil.which("iconutil"):
    with tempfile.TemporaryDirectory() as t:
        iconset = os.path.join(t, "icon.iconset"); os.makedirs(iconset)
        for size in (16, 32, 128, 256, 512):
            canvas.resize((size, size), Image.LANCZOS).save(os.path.join(iconset, f"icon_{size}x{size}.png"))
            canvas.resize((size * 2, size * 2), Image.LANCZOS).save(os.path.join(iconset, f"icon_{size}x{size}@2x.png"))
        subprocess.run(["iconutil", "-c", "icns", iconset, "-o", os.path.join(out, "icon.icns")], check=True)
print("wrote", os.listdir(out))
