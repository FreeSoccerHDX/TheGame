"""Generates the icons of the 0.14 animal husbandry (Tierhaltung, roadmap stage 32) in the style of
tools/generate_icons.py (stylized, faceted look, outlined, soft drop shadow):
items egg.png (Eier), meat.png (Fleisch), wool.png (Wolle) and the build menu icons pasture.png (Weide)
and coop.png (Hühnerstall). 128x128 RGBA like the others.

Usage:  python -I tools/generate_icons_herds.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
The drawing helpers are imported from generate_icons.py and generate_icons_farm.py (both untouched);
fixed seeds, reproducible output.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import dome, render  # noqa: E402
from generate_icons_farm import (  # noqa: E402
    BONE, MEAT, THATCH, WOOD, WOOD_DARK, box, hut,
)

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261405

SHELL = [(176, 136, 96), (208, 170, 126), (232, 202, 160), (248, 232, 204)]
SHELL_WHITE = [(190, 184, 170), (222, 216, 202), (240, 236, 224), (252, 250, 244)]
WOOL = [(176, 168, 150), (212, 206, 190), (236, 232, 220), (252, 250, 242)]
FACE = [(40, 34, 30), (66, 56, 48)]
GRASS = [(62, 112, 46), (88, 146, 58), (124, 178, 76)]
HEN = [(196, 186, 170), (226, 218, 204), (246, 242, 232)]
COMB = (206, 44, 36)
BEAK = (236, 176, 52)
FAT = (232, 200, 170)


# ---------------------------------------------------------------- items
def egg_shape(cx, cy, rx, ry, n=22):
    pts = []
    for k in range(n):
        a = 2 * math.pi * k / n
        y = math.sin(a) * ry
        x = math.cos(a) * rx * (0.82 if y < 0 else 1.0)  # narrower towards the top
        pts.append((cx + x, cy + y))
    return pts


def icon_egg(ic, rng):
    """Three eggs in a small heap, one white, two brown."""
    for (cx, cy, tones) in ((190, 300, SHELL), (330, 296, SHELL_WHITE), (262, 352, SHELL)):
        out = egg_shape(cx, cy, 92, 118)
        with ic.piece() as L:
            L.tris(dome(out, (cx, cy), 120, rng, inner=0.6, shift=(-0.14, -0.2), z_jit=0.04), tones)
            L.ellipse((cx - 34, cy - 50), 16, 30, tones[3], rot=0.35, n=12)


def icon_meat(ic, rng):
    """A thick steak with a fat rim and a round bone."""
    out = [(96, 300), (124, 214), (210, 168), (320, 168), (408, 210), (430, 290), (384, 364), (276, 392), (160, 378)]
    with ic.piece() as L:
        L.tris(dome(out, (262, 280), 90, rng, inner=0.55, shift=(-0.12, -0.18), z_jit=0.05), MEAT)
        L.line([(118, 300), (140, 224), (212, 182), (318, 182), (396, 220)], FAT, 14)
    with ic.piece() as L:
        L.circle((300, 270), 40, BONE[1], n=16)
        L.circle((300, 270), 18, BONE[0], n=12)


def icon_wool(ic, rng):
    """A fluffy bundle of wool made of overlapping puffs, with a loose strand."""
    puffs = [(180, 300, 92), (282, 250, 104), (360, 320, 86), (250, 360, 90), (160, 380, 62), (370, 400, 56)]
    for (x, y, r) in puffs:
        out = [(x + math.cos(a) * r * (1 + rng.uniform(-0.06, 0.06)), y + math.sin(a) * r * 0.86)
               for a in [2 * math.pi * k / 16 for k in range(16)]]
        with ic.piece() as L:
            L.tris(dome(out, (x, y), r, rng, inner=0.55, shift=(-0.14, -0.2), z_jit=0.06), WOOL)
    with ic.piece() as L:
        L.line([(400, 420), (440, 448), (470, 430), (480, 460)], WOOL[1], 12)


# ---------------------------------------------------------------- buildings
def sheep(ic, x, y, s, rng):
    """A small sheep seen from the side, facing left."""
    with ic.piece() as L:
        for lx in (-0.45, -0.2, 0.25, 0.45):
            L.line([(x + lx * 90 * s, y + 20 * s), (x + lx * 90 * s, y + 70 * s)], FACE[0], 12 * s)
    with ic.piece() as L:
        out = [(x + math.cos(a) * 82 * s, y + math.sin(a) * 52 * s) for a in [2 * math.pi * k / 16 for k in range(16)]]
        L.tris(dome(out, (x, y), 60 * s, rng, inner=0.55, shift=(-0.1, -0.2), z_jit=0.06), WOOL)
    with ic.piece() as L:
        L.ellipse((x - 86 * s, y - 18 * s), 24 * s, 32 * s, FACE[1], rot=0.6, n=12)
        L.ellipse((x - 70 * s, y - 40 * s), 10 * s, 18 * s, FACE[0], rot=1.2, n=10)


def icon_pasture(ic, rng):
    """A grassy pasture in oblique view with a wooden fence and two sheep."""
    x0, y0, w, h, dx, dy = 60, 300, 300, 90, 130, -120
    with ic.piece() as L:
        L.poly([(x0, y0 + h), (x0 + w, y0 + h), (x0 + w + dx, y0 + h + dy), (x0 + dx, y0 + h + dy)], GRASS[1])
        L.poly([(x0, y0 + h), (x0 + w, y0 + h), (x0 + w, y0 + h + 22), (x0, y0 + h + 22)], GRASS[0])
        L.poly([(x0 + w, y0 + h), (x0 + w + dx, y0 + h + dy), (x0 + w + dx, y0 + h + dy + 22), (x0 + w, y0 + h + 22)], GRASS[0])
    # back fence along the far edge
    with ic.piece() as L:
        bx, by = x0 + dx, y0 + h + dy
        for k in range(5):
            px = bx + w * k / 4
            L.line([(px, by), (px, by - 56)], WOOD[1], 10)
        L.line([(bx, by - 44), (bx + w, by - 44)], WOOD[2], 9)
        L.line([(bx, by - 20), (bx + w, by - 20)], WOOD[2], 9)
    sheep(ic, 210, 290, 1.15, rng)
    sheep(ic, 360, 250, 0.95, rng)
    # front fence
    with ic.piece() as L:
        for k in range(5):
            px = x0 + w * k / 4
            L.line([(px, y0 + h + 10), (px, y0 + h - 48)], WOOD[1], 12)
        L.line([(x0, y0 + h - 36), (x0 + w, y0 + h - 36)], WOOD[2], 10)
        L.line([(x0, y0 + h - 10), (x0 + w, y0 + h - 10)], WOOD[2], 10)
        for k in range(3):
            t = (k + 1) / 3
            px, py = x0 + w + dx * t, y0 + h + dy * t
            L.line([(px, py + 10), (px, py - 48)], WOOD[1], 12)
        L.line([(x0 + w, y0 + h - 36), (x0 + w + dx, y0 + h + dy - 36)], WOOD[2], 10)


def icon_coop(ic, rng):
    """A small henhouse on stilts with a ramp and a hen in front."""
    with ic.piece() as L:
        for px in (120, 300):
            L.line([(px, 440), (px, 380)], WOOD_DARK[1], 14)
    top = hut(ic, 100, 240, 220, 130, 90, -56, WOOD, THATCH[1], THATCH[2])
    with ic.piece() as L:
        L.line([(190, 372), (250, 440)], WOOD[2], 18)
        for k in range(4):
            t = (k + 0.5) / 4
            L.line([(180 + 60 * t, 376 + 64 * t), (204 + 60 * t, 368 + 64 * t)], WOOD[0], 4)
    # hen
    x, y = 380, 380
    with ic.piece() as L:
        L.line([(x - 10, y + 40), (x - 10, y + 70)], BEAK, 7)
        L.line([(x + 14, y + 40), (x + 14, y + 70)], BEAK, 7)
    with ic.piece() as L:
        out = [(x + math.cos(a) * 62, y + math.sin(a) * 46) for a in [2 * math.pi * k / 16 for k in range(16)]]
        L.tris(dome(out, (x, y), 50, rng, inner=0.55, shift=(-0.1, -0.2), z_jit=0.05), HEN)
        L.poly([(x + 50, y - 20), (x + 92, y - 64), (x + 70, y + 6)], HEN[0])
        L.circle((x - 52, y - 40), 28, HEN[2], n=14)
    with ic.piece(outline=0) as L:
        L.poly([(x - 66, y - 66), (x - 58, y - 84), (x - 46, y - 70), (x - 38, y - 86), (x - 32, y - 64)], COMB)
        L.poly([(x - 80, y - 44), (x - 104, y - 36), (x - 80, y - 30)], BEAK)
        L.circle((x - 60, y - 44), 5, (20, 20, 24), n=8)
    return top


ICONS = [
    ("egg", icon_egg),
    ("meat", icon_meat),
    ("wool", icon_wool),
    ("pasture", icon_pasture),
    ("coop", icon_coop),
]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    rendered = []
    for i, (name, fn) in enumerate(ICONS):
        im = render(fn, SEED + i)
        im.save(OUT / f"{name}.png", optimize=True)
        rendered.append((name, im))
        print("wrote", name)
    if PREVIEW is not None:
        PREVIEW.parent.mkdir(parents=True, exist_ok=True)
        gi.contact_sheet(rendered).save(PREVIEW, optimize=True)
    print("done ->", OUT, "" if PREVIEW is None else f"and {PREVIEW}")


if __name__ == "__main__":
    main()
