"""Generates the 0.13 icon in the style of tools/generate_icons.py (stylized, outlined, soft drop shadow):
water.png (the village water stock "Wasser" in the resource bar and the
town centre window). 128x128 RGBA like the other icons.

Usage:  python -I tools/generate_icons_well.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
The drawing helpers are imported from generate_icons.py (untouched); fixed seeds, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261213

WATER = [(40, 92, 150), (64, 132, 196), (120, 186, 236), (206, 236, 252)]


def icon_water(ic, rng):
    cx, cy = 240, 260
    with ic.piece() as L:  # big drop
        pts = []
        import math
        for i in range(41):
            t = i / 40 * 2 * math.pi
            # teardrop: circle at the bottom, point at the top
            r = 120
            x = cx + r * math.sin(t) * (1 - 0.5 * (1 + math.cos(t)) * 0.0)
            y = cy + 40 - r * math.cos(t)
            if math.cos(t) > 0.35:  # upper part narrows to the tip
                k = (math.cos(t) - 0.35) / 0.65
                x = cx + (x - cx) * (1 - k)
                y = y - k * 90
            pts.append((x, y))
        L.poly(pts, WATER[1])
    with ic.piece() as L:  # shading and highlight
        L.ellipse((cx + 30, cy + 90), 70, 50, WATER[0])
        L.ellipse((cx - 45, cy + 40), 22, 42, WATER[3], rot=-0.3)
        L.ellipse((cx - 20, cy - 30), 10, 18, WATER[2], rot=-0.4)


ICONS = [
    ("water", icon_water),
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
