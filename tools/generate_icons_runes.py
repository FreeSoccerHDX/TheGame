"""Rune icons (0.16): a rounded rune stone with a carved, glowing glyph in the rarity colour.

Usage (from the project root): python tools/generate_icons_runes.py
Writes assets/icons/rune_*.png (128x128, transparent). Pure PIL, deterministic.
"""
import math
import os
from PIL import Image, ImageDraw, ImageFilter

SIZE = 128
OUT = os.path.join(os.path.dirname(__file__), "..", "assets", "icons")

COMMON = (201, 210, 216)
RARE = (90, 168, 255)
EPIC = (199, 125, 255)

# name: (stone colour, glow colour, glyph polylines in 0..1 coordinates)
RUNES = {
    "strength": ((112, 104, 96), COMMON, [[(0.38, 0.30), (0.62, 0.30), (0.62, 0.42), (0.38, 0.42), (0.38, 0.30)], [(0.50, 0.42), (0.50, 0.72)]]),
    "haste": ((104, 112, 110), COMMON, [[(0.30, 0.62), (0.50, 0.38), (0.70, 0.62)], [(0.30, 0.48), (0.50, 0.26), (0.70, 0.48)]]),
    "diligence": ((110, 100, 90), COMMON, [[(0.30, 0.36), (0.50, 0.28), (0.70, 0.36)], [(0.50, 0.28), (0.50, 0.72)]]),
    "stone": ((96, 98, 104), COMMON, [[(0.34, 0.30), (0.66, 0.30), (0.66, 0.70), (0.34, 0.70), (0.34, 0.30)], [(0.34, 0.50), (0.66, 0.50)]]),
    "life": ((98, 92, 96), RARE, [[(0.50, 0.70), (0.32, 0.48), (0.38, 0.34), (0.50, 0.42), (0.62, 0.34), (0.68, 0.48), (0.50, 0.70)]]),
    "fury": ((120, 70, 64), RARE, [[(0.56, 0.26), (0.40, 0.52), (0.56, 0.50), (0.44, 0.74)]]),
    "berserker": ((96, 44, 48), EPIC, [[(0.32, 0.30), (0.68, 0.70)], [(0.68, 0.30), (0.32, 0.70)], [(0.50, 0.24), (0.50, 0.76)]]),
    "wild": ((70, 98, 72), EPIC, [[(0.50, 0.74), (0.50, 0.30)], [(0.50, 0.48), (0.34, 0.34)], [(0.50, 0.40), (0.66, 0.28)], [(0.50, 0.60), (0.66, 0.50)]]),
}


def stone_shape(draw, colour):
    pts = []
    for i in range(14):
        a = i / 14 * math.tau
        r = 0.40 + 0.03 * math.sin(i * 2.3) + 0.02 * math.cos(i * 1.7)
        pts.append((SIZE / 2 + math.cos(a) * r * SIZE * 0.92, SIZE / 2 + math.sin(a) * r * SIZE * 1.02))
    draw.polygon(pts, fill=colour + (255,))
    return pts


def make(name, stone, glow, glyph):
    img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    # soft rarity glow behind the stone
    halo = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    hd = ImageDraw.Draw(halo)
    hd.ellipse((10, 8, SIZE - 10, SIZE - 8), fill=glow + (110,))
    halo = halo.filter(ImageFilter.GaussianBlur(9))
    img.alpha_composite(halo)
    base = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    d = ImageDraw.Draw(base)
    pts = stone_shape(d, stone)
    d.line(pts + [pts[0]], fill=tuple(max(0, c - 45) for c in stone) + (255,), width=4)
    # highlight on the upper left
    hl = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    ImageDraw.Draw(hl).ellipse((28, 22, 70, 52), fill=(255, 255, 255, 45))
    hl = hl.filter(ImageFilter.GaussianBlur(6))
    mask = base.split()[3]
    base.alpha_composite(Image.composite(hl, Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0)), mask))
    img.alpha_composite(base)
    # glyph: dark carving, then glowing line
    g = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    gd = ImageDraw.Draw(g)
    for line in glyph:
        p = [(x * SIZE, y * SIZE) for x, y in line]
        gd.line(p, fill=glow + (255,), width=9, joint="curve")
    blur = g.filter(ImageFilter.GaussianBlur(4))
    img.alpha_composite(blur)
    carve = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    cd = ImageDraw.Draw(carve)
    for line in glyph:
        p = [(x * SIZE, y * SIZE) for x, y in line]
        cd.line(p, fill=tuple(min(255, c + 40) for c in glow) + (255,), width=5, joint="curve")
    img.alpha_composite(carve)
    img.save(os.path.join(OUT, f"rune_{name}.png"))


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    for n, (s, gl, gy) in RUNES.items():
        make(n, s, gl, gy)
    print(f"{len(RUNES)} rune icons written to {os.path.abspath(OUT)}")
