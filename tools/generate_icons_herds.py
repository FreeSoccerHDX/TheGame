"""Generates the icons of the 0.14 animal husbandry (Tierhaltung, roadmap stage 32) in the style of
tools/generate_icons.py (stylized, faceted look, outlined, soft drop shadow):
items egg.png (Eier), meat.png (Fleisch), wool.png (Wolle). 128x128 RGBA like the others.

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
    BONE, MEAT,
)

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261405

SHELL = [(176, 136, 96), (208, 170, 126), (232, 202, 160), (248, 232, 204)]
SHELL_WHITE = [(190, 184, 170), (222, 216, 202), (240, 236, 224), (252, 250, 244)]
WOOL = [(176, 168, 150), (212, 206, 190), (236, 232, 220), (252, 250, 242)]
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


ICONS = [
    ("egg", icon_egg),
    ("meat", icon_meat),
    ("wool", icon_wool),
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
