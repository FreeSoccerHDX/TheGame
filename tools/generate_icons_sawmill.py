"""Generates the icon of the sawmill (0.15) in the style of tools/generate_icons.py and
tools/generate_icons_farm.py (stylized, flat low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_sawmill.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  sawmill.png   an open shed with a gable roof, a big circular saw blade cutting a log, a stack of planks
Fixed seed: the output is reproducible.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402  (helpers; its main() only runs as a script)
from generate_icons import render  # noqa: E402
from generate_icons_farm import WOOD, WOOD_DARK, box  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261501

ROOF = [(96, 62, 38), (128, 84, 52)]
BLADE = [(150, 154, 162), (196, 200, 208), (226, 228, 234)]
IRON = (60, 60, 66)
BARK = [(70, 46, 28), (96, 64, 40)]
CUT = [(214, 172, 112), (236, 200, 140)]


def icon_sawmill(ic, rng):
    """Open shed, saw bench with a log and a big blade, planks in front."""
    # shed: back wall, posts and a gable roof
    with ic.piece() as L:
        box(L, 120, 230, 270, 160, 40, -26, WOOD[1], WOOD[0])
        for k in range(1, 4):
            L.line([(124, 230 + k * 40), (386, 230 + k * 40)], WOOD_DARK[2], 4)
    with ic.piece() as L:
        for x in (112, 386):
            L.poly([(x, 400), (x, 222), (x + 20, 222), (x + 20, 400)], WOOD_DARK[1])
    with ic.piece() as L:
        top = (262, 118)
        L.poly([(86, 236), top, (top[0] + 40, top[1] - 26), (126, 210)], ROOF[1])
        L.poly([top, (438, 236), (478, 210), (top[0] + 40, top[1] - 26)], ROOF[0])
    # saw bench with a log
    with ic.piece() as L:
        box(L, 100, 372, 300, 26, 30, -18, WOOD[2], WOOD[1], WOOD[3])
        for x in (120, 370):
            L.poly([(x, 398), (x, 462), (x + 18, 462), (x + 18, 398)], WOOD_DARK[1])
    with ic.piece() as L:
        L.poly([(110, 328), (300, 328), (300, 372), (110, 372)], BARK[1])
        L.poly([(110, 328), (300, 328), (300, 338), (110, 338)], BARK[0])
        L.ellipse((110, 350), 14, 22, CUT[1], n=12)
    # the blade
    cx, cy, r = 330, 330, 92
    with ic.piece() as L:
        teeth = []
        n = 24
        for k in range(n):
            a = 2 * math.pi * k / n
            teeth.append((cx + math.cos(a) * (r + 12), cy + math.sin(a) * (r + 12)))
            a2 = a + math.pi / n
            teeth.append((cx + math.cos(a2) * r, cy + math.sin(a2) * r))
        L.poly(teeth, BLADE[1])
        L.circle((cx, cy), r - 20, BLADE[2], n=24)
        L.circle((cx, cy), 22, IRON, n=14)
    # planks in front
    with ic.piece() as L:
        for k in range(3):
            y = 452 - k * 20
            box(L, 210 + k * 6, y, 220, 16, 18, -10, CUT[0], WOOD[2], CUT[1])


ICONS = [
    ("sawmill", icon_sawmill),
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
