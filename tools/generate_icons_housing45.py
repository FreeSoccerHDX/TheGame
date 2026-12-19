"""Generates the build menu icons of the 0.45 dwellings (style and helpers of generate_icons_village.py):
longhouse.png (Langhaus) and stone_house.png (Steinhaus). 128x128 RGBA, fixed seeds.

Usage:  python -I tools/generate_icons_housing45.py [output_dir]
"""
import sys
from pathlib import Path

ARGS = sys.argv[1:]
sys.argv = sys.argv[:1]  # the imported modules read their own arguments
sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_icons import render  # noqa: E402
from generate_icons_village import BANNER, GLASS, STONE, THATCH, WOOD, WOOD_DARK, box  # noqa: E402

OUT = Path(ARGS[0]) if ARGS else Path(__file__).resolve().parent.parent / "assets" / "icons"
ASHLAR = [(124, 116, 102), (170, 160, 142), (204, 194, 174)]
SLATE = [(52, 62, 76), (78, 92, 112), (106, 122, 144)]


def icon_longhouse(ic, rng):
    x0, y0, w, h, dx, dy = 50, 290, 330, 100, 84, -52
    with ic.piece() as L:
        box(L, x0 - 8, y0 + h, w + 16, 22, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:
        box(L, x0, y0, w, h, dx, dy, WOOD[1], WOOD[0])
        for k in range(9):
            x = x0 + 4 + k * (w - 8) / 8
            L.line([(x, y0), (x, y0 + h)], WOOD_DARK[0], 7)
        L.poly([(x0 + 135, y0 + h), (x0 + 135, y0 + 22), (x0 + 195, y0 + 22), (x0 + 195, y0 + h)], WOOD_DARK[2])
        for x in (40, 88, 222, 270):
            L.poly([(x0 + x, y0 + 30), (x0 + x + 26, y0 + 30), (x0 + x + 26, y0 + 62), (x0 + x, y0 + 62)], GLASS)
    with ic.piece() as L:  # long roof, ridge along the front, gable on the right
        rx, ry = dx * 0.5, dy * 0.5 - 128
        L.poly([(x0 + w + 8, y0 + 10), (x0 + w + dx + 8, y0 + dy + 10), (x0 + w + rx + 12, y0 + ry)], WOOD[2])
        L.poly([(x0 - 24, y0 + 22), (x0 + w + 12, y0 + 22), (x0 + w + rx * 0.45 + 14, y0 - 72), (x0 + rx * 0.45 - 18, y0 - 72)], THATCH[1])
        L.poly([(x0 + rx * 0.45 - 18, y0 - 72), (x0 + w + rx * 0.45 + 14, y0 - 72), (x0 + w + rx + 14, y0 + ry), (x0 + rx - 14, y0 + ry)], THATCH[2])
        L.line([(x0 + rx - 14, y0 + ry), (x0 + w + rx + 14, y0 + ry)], THATCH[3], 9)
        L.line([(x0 + w + rx - 10, y0 + ry + 30), (x0 + w + rx + 30, y0 + ry - 34)], WOOD[3], 10)
        L.line([(x0 + w + rx + 34, y0 + ry + 30), (x0 + w + rx - 4, y0 + ry - 34)], WOOD[3], 10)
    with ic.piece() as L:
        box(L, x0 + 118, y0 - 6, 94, 20, 0, 0, BANNER[1], BANNER[0])


def icon_stone_house(ic, rng):
    x0, y0, w, h, dx, dy = 110, 196, 220, 210, 92, -56
    with ic.piece() as L:
        box(L, x0 - 12, y0 + h, w + 24, 26, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:
        box(L, x0, y0, w, h, dx, dy, ASHLAR[2], ASHLAR[0])
        for k in range(1, 7):
            y = y0 + h * k / 7
            L.line([(x0 + 4, y), (x0 + w - 4, y)], ASHLAR[1], 4)
        L.poly([(x0 + 84, y0 + h), (x0 + 84, y0 + 128), (x0 + 138, y0 + 128), (x0 + 138, y0 + h)], WOOD_DARK[2])
        for x, y in ((24, 30), (92, 30), (160, 30), (24, 130), (160, 130)):
            L.poly([(x0 + x, y0 + y), (x0 + x + 38, y0 + y), (x0 + x + 38, y0 + y + 48), (x0 + x, y0 + y + 48)], GLASS)
            L.line([(x0 + x + 19, y0 + y), (x0 + x + 19, y0 + y + 48)], WOOD_DARK[1], 5)
        L.poly([(x0, y0 + 96), (x0 + w, y0 + 96), (x0 + w, y0 + 112), (x0, y0 + 112)], STONE[1])
    with ic.piece() as L:
        box(L, x0 + 16, y0 - 138, 30, 96, 14, -9, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:  # hipped slate roof
        a, b = (x0 + 78, y0 - 112), (x0 + w - 18, y0 - 112)
        L.poly([(x0 - 22, y0 + 10), (x0 + w + 20, y0 + 10), b, a], SLATE[1])
        L.poly([(x0 + w + 20, y0 + 10), (x0 + w + dx + 18, y0 + dy + 6), (b[0] + 34, b[1] - 18), b], SLATE[0])
        L.poly([a, b, (b[0] + 34, b[1] - 18), (a[0] + 34, a[1] - 18)], SLATE[2])
    with ic.piece() as L:
        box(L, x0 + w + 12, y0 - 130, 30, 84, 14, -9, STONE[1], STONE[0], STONE[2])


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for i, (name, fn) in enumerate([("longhouse", icon_longhouse), ("stone_house", icon_stone_house)]):
        render(fn, 20261219 + i).save(OUT / f"{name}.png", optimize=True)
        print("wrote", name)


if __name__ == "__main__":
    main()
