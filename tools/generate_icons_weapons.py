"""Generates the 0.34 weapon icons in the style of tools/generate_icons.py (stylized, faceted, outlined, soft drop
shadow): sword and the iron bar (iron_bar). 128x128 RGBA like the other icons.
Bow and arrows are drawn from their models since 0.52 (tools/build_icons.ps1).

Usage:  python -I tools/generate_icons_weapons.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
The drawing helpers are imported from generate_icons.py (untouched); fixed seed, reproducible output.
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
SEED = 20263401

STEEL = [(88, 96, 108), (140, 150, 162), (190, 200, 210), (232, 238, 244)]
IRON = [(70, 72, 78), (104, 106, 114), (138, 140, 148), (176, 178, 186)]
BRASS = [(130, 96, 34), (180, 138, 52), (222, 184, 86)]
LEATHER = [(84, 50, 30), (118, 74, 44), (150, 100, 62)]


def along(a, b, t):
    return (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t)


def normal(a, b):
    dx, dy = b[0] - a[0], b[1] - a[1]
    ln = math.hypot(dx, dy)
    return -dy / ln, dx / ln


def icon_sword(ic, rng):
    """A diagonal sword: leather grip bottom left, brass cross guard, a long steel blade to the top right."""
    pommel, guard, tip = (96, 432), (176, 352), (436, 76)
    nx, ny = normal(guard, tip)
    with ic.piece() as L:  # grip
        L.line([pommel, guard], LEATHER[1], 26)
        for k in range(4):
            x, y = along(pommel, guard, 0.2 + 0.2 * k)
            L.line([(x - 12 * nx, y - 12 * ny), (x + 12 * nx, y + 12 * ny)], LEATHER[2], 5)
    with ic.piece() as L:  # pommel
        L.circle(pommel, 22, BRASS[1], n=10)
    with ic.piece() as L:  # blade with a lit half
        w = 26
        base = along(guard, tip, 0.03)
        near = along(guard, tip, 0.86)
        L.poly([(base[0] + nx * w, base[1] + ny * w), (near[0] + nx * w * 0.9, near[1] + ny * w * 0.9), tip,
                (near[0] - nx * w * 0.9, near[1] - ny * w * 0.9), (base[0] - nx * w, base[1] - ny * w)], STEEL[1])
        L.poly([base, (base[0] + nx * w, base[1] + ny * w), (near[0] + nx * w * 0.9, near[1] + ny * w * 0.9), tip], STEEL[3])
    with ic.piece() as L:  # cross guard
        L.line([(guard[0] + nx * 70, guard[1] + ny * 70), (guard[0] - nx * 70, guard[1] - ny * 70)], BRASS[1], 24)
        L.line([(guard[0] + nx * 66, guard[1] + ny * 66), (guard[0] + nx * 10, guard[1] + ny * 10)], BRASS[2], 9)



def icon_iron_bar(ic, rng):
    """Two stacked iron ingots (trapezoid bars with a lit top face)."""
    def bar(x, y):
        with ic.piece() as L:
            L.poly([(x, y + 70), (x + 300, y + 70), (x + 270, y), (x + 30, y)], IRON[2])
            L.poly([(x + 30, y), (x + 270, y), (x + 250, y - 28), (x + 50, y - 28)], IRON[3])
            L.poly([(x, y + 70), (x + 300, y + 70), (x + 300, y + 92), (x, y + 92)], IRON[0])
    bar(110, 330)
    bar(70, 230)


ICONS = [
    ("sword", icon_sword, 0),
    ("iron_bar", icon_iron_bar, 3),
]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    rendered = []
    for name, fn, seed in ICONS:
        im = render(fn, SEED + seed)
        im.save(OUT / f"{name}.png", optimize=True)
        rendered.append((name, im))
        print("wrote", name)
    if PREVIEW is not None:
        PREVIEW.parent.mkdir(parents=True, exist_ok=True)
        gi.contact_sheet(rendered).save(PREVIEW, optimize=True)
    print("done ->", OUT, "" if PREVIEW is None else f"and {PREVIEW}")


if __name__ == "__main__":
    main()
