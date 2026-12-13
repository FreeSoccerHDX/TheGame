"""Generates the 0.37 icon in the style of tools/generate_icons.py (stylized, outlined, soft drop shadow):
portal.png (Portal, build menu "Dorf"): a wide stone arch with lit runes and a glowing blue gate (redrawn for 0.40). 128x128 RGBA.

Usage:  python -I tools/generate_icons_portal.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder. Fixed seed, reproducible output.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261211

STONE = [(92, 90, 86), (138, 135, 128), (176, 172, 164)]
GLOW = [(70, 96, 210), (110, 150, 245), (200, 225, 255)]


def icon_portal(ic, rng):
    # 0.40: the wide gate (6x3 cells): a round arch of wedge stones with lit runes over a low step.
    cx, ground, spring = 256, 432, 250
    outer, inner = 206, 146

    def at(radius, deg):
        a = math.radians(deg)
        return (cx + radius * math.cos(a), spring - radius * math.sin(a))

    with ic.piece() as L:  # step
        L.poly([(cx - 236, ground - 24), (cx + 236, ground - 24), (cx + 246, ground + 22), (cx - 246, ground + 22)], STONE[0])
        L.line([(cx - 226, ground - 16), (cx + 226, ground - 16)], STONE[1], 10)
    with ic.piece() as L:  # glowing gate
        L.poly([(cx - inner - 8, ground - 24)] + [at(inner + 8, d) for d in range(180, -1, -10)] + [(cx + inner + 8, ground - 24)], GLOW[0])
        L.ellipse((cx, 292), 112, 122, GLOW[1])
        L.ellipse((cx, 296), 76, 88, GLOW[2])
        L.ellipse((cx, 300), 36, 46, (240, 248, 255))
    for side in (-1, 1):  # pillars
        with ic.piece() as L:
            x0, x1 = cx + side * inner, cx + side * outer
            L.poly([(x0, ground - 22), (x1, ground - 22), (x1, spring), (x0, spring)], STONE[1] if side < 0 else STONE[0])
            m = (x0 + x1) / 2
            L.poly([(m - 10, 300), (m + 10, 300), (m + 10, 356), (m - 10, 356)], GLOW[2])
    for i in range(6):  # wedge stones
        d0, d1 = 180 - i * 30, 150 - i * 30
        with ic.piece() as L:
            L.poly([at(inner, d0), at(outer, d0), at(outer + 4, (d0 + d1) / 2), at(outer, d1), at(inner, d1)], STONE[1] if i < 3 else STONE[0])
            L.ellipse(at((inner + outer) / 2, (d0 + d1) / 2), 10, 14, GLOW[2])
    with ic.piece() as L:  # keystone
        L.poly([(cx - 34, 26), (cx + 34, 26), (cx + 24, 110), (cx - 24, 110)], STONE[2])


ICONS = [("portal", icon_portal)]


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


if __name__ == "__main__":
    main()
