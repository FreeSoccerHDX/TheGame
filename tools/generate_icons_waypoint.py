"""Generates the 0.32 icon in the style of tools/generate_icons.py (stylized, outlined, soft drop shadow):
waypoint.png (Wegpunkt, build menu "Wege"): a wooden post with a red pennant and field stones. 128x128 RGBA.

Usage:  python -I tools/generate_icons_waypoint.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder. Fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261206

WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70)]
STONE = [(96, 94, 90), (130, 128, 122), (166, 164, 156)]
CLOTH = [(150, 38, 30), (198, 52, 40), (240, 194, 66)]


def icon_waypoint(ic, rng):
    cx, ground = 220, 420
    with ic.piece() as L:  # field stones
        L.ellipse((cx - 70, ground - 10), 58, 34, STONE[1])
        L.ellipse((cx + 70, ground - 6), 52, 30, STONE[0])
        L.ellipse((cx + 5, ground + 8), 62, 32, STONE[2])
    with ic.piece() as L:  # post
        L.poly([(cx - 16, ground), (cx + 16, ground), (cx + 13, 70), (cx - 13, 70)], WOOD[1])
        L.line([(cx - 4, ground - 10), (cx - 4, 90)], WOOD[2], 6)
    with ic.piece() as L:  # pennant
        L.poly([(cx + 12, 78), (cx + 230, 150), (cx + 12, 222)], CLOTH[1])
        L.poly([(cx + 12, 150), (cx + 230, 150), (cx + 12, 222)], CLOTH[0])
        L.line([(cx + 14, 80), (cx + 14, 220)], CLOTH[2], 10)
    with ic.piece() as L:  # sign board
        L.poly([(cx - 80, 250), (cx + 80, 250), (cx + 80, 310), (cx - 80, 310)], WOOD[2])
        L.line([(cx - 52, 280), (cx + 52, 280)], WOOD[0], 7)


ICONS = [("waypoint", icon_waypoint)]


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
