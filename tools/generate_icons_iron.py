"""Generates the iron bar icon (0.34) in the style of tools/generate_icons.py
(stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_iron.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  iron_bar.png      two stacked bars of smelted iron (grey-blue, trapezoid ingots)
  coal.png          a heap of black, faceted coal lumps with bluish glints
Fixed seed: the output is reproducible.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402  (helpers; its main() only runs as a script)
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20263401

COAL = [(18, 18, 22), (40, 40, 46), (70, 72, 82), (150, 160, 185)]
IRON = [(62, 68, 78), (98, 106, 120), (140, 150, 166), (196, 206, 220)]


def ingot(L, cx, cy, s):
    """A trapezoid ingot seen from the front-top: top face, front face, side face, a highlight."""
    w, h, d, t = 150 * s, 46 * s, 40 * s, 28 * s
    top = [(cx - w + t, cy - h), (cx + w - t, cy - h), (cx + w - t + d, cy - h - d), (cx - w + t + d, cy - h - d)]
    front = [(cx - w, cy + h), (cx + w, cy + h), (cx + w - t, cy - h), (cx - w + t, cy - h)]
    side = [(cx + w, cy + h), (cx + w + d, cy + h - d), (cx + w - t + d, cy - h - d), (cx + w - t, cy - h)]
    L.poly(front, IRON[1])
    L.poly(top, IRON[2])
    L.poly(side, IRON[0])
    L.line([(cx - w + t + 18 * s, cy - h - d * 0.5), (cx + w - t - 30 * s, cy - h - d * 0.5)], IRON[3], 8 * s)


def icon_iron_bar(ic, rng):
    with ic.piece() as L:
        ingot(L, 236, 360, 1.0)
    with ic.piece() as L:
        ingot(L, 276, 222, 0.92)


def coal_lump(L, cx, cy, s, rng):
    pts = []
    n = 7
    for k in range(n):
        a = math.tau * k / n + rng.uniform(-0.2, 0.2)
        r = s * rng.uniform(0.8, 1.15)
        pts.append((cx + math.cos(a) * r, cy + math.sin(a) * r * 0.85))
    L.poly(pts, COAL[1])
    L.poly([pts[3], pts[4], pts[5], (cx, cy)], COAL[2])
    L.poly([pts[5], pts[6], (cx + s * 0.2, cy - s * 0.1)], COAL[0])
    L.line([(cx - s * 0.45, cy - s * 0.35), (cx - s * 0.1, cy - s * 0.5)], COAL[3], max(4, s * 0.08))


def icon_coal(ic, rng):
    for (x, y, s) in ((170, 340, 95), (340, 345, 100), (255, 230, 110)):
        with ic.piece() as L:
            coal_lump(L, x, y, s, rng)


ICONS = [
    ("iron_bar", icon_iron_bar),
    ("coal", icon_coal),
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
