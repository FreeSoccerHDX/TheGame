"""Generates the 0.13 icons in the style of tools/generate_icons.py (stylized, outlined, soft drop shadow):
well.png (Brunnen, build menu) and water.png (the village water stock "Wasser" in the resource bar and the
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

WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70)]
WOOD_DARK = [(48, 31, 18), (70, 45, 26)]
STONE = [(96, 94, 90), (130, 128, 122), (166, 164, 156), (190, 188, 180)]
ROOF = [(98, 52, 32), (132, 72, 44), (164, 96, 60)]
WATER = [(40, 92, 150), (64, 132, 196), (120, 186, 236), (206, 236, 252)]
ROPE = (200, 176, 124)


def icon_well(ic, rng):
    cx, top, bottom, rx, ry = 240, 300, 420, 140, 46
    with ic.piece() as L:  # stone shaft: front wall between two ellipse halves
        L.poly([(cx - rx, top), (cx + rx, top), (cx + rx, bottom), (cx - rx, bottom)], STONE[1])
        L.ellipse((cx, bottom), rx, ry, STONE[1])
        for k, y in enumerate((top + 30, top + 66, top + 102)):
            L.line([(cx - rx + 4, y), (cx + rx - 4, y)], STONE[0], 5)
            for j in range(4):
                x = cx - rx + 40 + j * 70 + (35 if k % 2 else 0)
                if x < cx + rx - 10:
                    L.line([(x, y - 34), (x, y)], STONE[0], 5)
    with ic.piece() as L:  # rim and water
        L.ellipse((cx, top), rx, ry, STONE[3])
        L.ellipse((cx, top + 4), rx - 22, ry - 12, STONE[0])
        L.ellipse((cx, top + 10), rx - 30, ry - 18, WATER[1])
        L.ellipse((cx - 30, top + 6), 30, 7, WATER[3])
    with ic.piece() as L:  # posts and winch
        for px in (cx - rx + 14, cx + rx - 14):
            L.poly([(px - 12, top + 20), (px + 12, top + 20), (px + 12, top - 190), (px - 12, top - 190)], WOOD[1])
        L.poly([(cx - rx - 6, top - 158), (cx + rx + 6, top - 158), (cx + rx + 6, top - 136), (cx - rx - 6, top - 136)], WOOD_DARK[1])
        L.poly([(cx - 40, top - 164), (cx + 40, top - 164), (cx + 40, top - 130), (cx - 40, top - 130)], ROPE)
        L.line([(cx, top - 130), (cx, top - 40)], ROPE, 5)
    with ic.piece() as L:  # bucket
        L.poly([(cx - 30, top - 44), (cx + 30, top - 44), (cx + 22, top + 2), (cx - 22, top + 2)], WOOD[2])
        L.line([(cx - 28, top - 30), (cx + 28, top - 30)], WOOD_DARK[0], 5)
    with ic.piece() as L:  # gable roof
        L.poly([(cx - rx - 40, top - 170), (cx + rx + 40, top - 170), (cx + 40, top - 260), (cx - 40, top - 260)], ROOF[1])
        L.poly([(cx - rx - 40, top - 170), (cx - 40, top - 260), (cx - 60, top - 262), (cx - rx - 60, top - 168)], ROOF[0])
        L.line([(cx - 40, top - 260), (cx + 40, top - 260)], ROOF[2], 8)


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
    ("well", icon_well),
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
