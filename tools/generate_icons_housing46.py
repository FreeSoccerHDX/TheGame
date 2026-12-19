"""Generates the build menu icons of the 0.46 dwellings (style and helpers of generate_icons_village.py):
tenement.png (Mietshaus) and apartment_block.png (Wohnblock). 128x128 RGBA, fixed seeds.

Usage:  python -I tools/generate_icons_housing46.py [output_dir]
"""
import sys
from pathlib import Path

ARGS = sys.argv[1:]
sys.argv = sys.argv[:1]  # the imported modules read their own arguments
sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_icons import render  # noqa: E402
from generate_icons_village import GLASS, STONE, WOOD_DARK, box  # noqa: E402

OUT = Path(ARGS[0]) if ARGS else Path(__file__).resolve().parent.parent / "assets" / "icons"
BRICK = [(96, 46, 36), (136, 66, 50), (168, 86, 64)]
SLATE = [(52, 62, 76), (78, 92, 112), (106, 122, 144)]
BRASS = [(150, 108, 42), (204, 158, 72), (238, 204, 120)]
COPPER = [(122, 66, 40), (182, 106, 66), (214, 142, 98)]
COIL = (130, 236, 255)


def window(L, x, y, w, h):
    L.poly([(x - 5, y - 5), (x + w + 5, y - 5), (x + w + 5, y + h + 5), (x - 5, y + h + 5)], BRASS[1])
    L.poly([(x, y), (x + w, y), (x + w, y + h), (x, y + h)], GLASS)


def icon_tenement(ic, rng):
    x0, y0, w, h, dx, dy = 70, 190, 276, 220, 82, -50
    with ic.piece() as L:
        box(L, x0 - 12, y0 + h, w + 24, 24, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:
        box(L, x0, y0, w, h, dx, dy, BRICK[1], BRICK[0])
        for k in (1, 2):
            y = y0 + h * k / 3
            L.poly([(x0, y - 6), (x0 + w, y - 6), (x0 + w, y + 6), (x0, y + 6)], STONE[2])
        for row in range(3):
            for col in range(5):
                if row == 2 and col == 2:
                    continue
                window(L, x0 + 18 + col * 52, y0 + 18 + row * h / 3, 30, 40)
        L.poly([(x0 + 112, y0 + h), (x0 + 112, y0 + h - 60), (x0 + 164, y0 + h - 60), (x0 + 164, y0 + h)], WOOD_DARK[1])
        L.poly([(x0 + 96, y0 + h - 70), (x0 + 180, y0 + h - 70), (x0 + 180, y0 + h - 58), (x0 + 96, y0 + h - 58)], COPPER[2])
    with ic.piece() as L:  # mansard roof
        L.poly([(x0 - 14, y0 + 6), (x0 + w + 14, y0 + 6), (x0 + w - 22, y0 - 78), (x0 + 30, y0 - 78)], SLATE[1])
        L.poly([(x0 + w + 14, y0 + 6), (x0 + w + dx + 12, y0 + dy + 4), (x0 + w + 30, y0 - 102), (x0 + w - 22, y0 - 78)], SLATE[0])
        L.poly([(x0 + 30, y0 - 78), (x0 + w - 22, y0 - 78), (x0 + w + 30, y0 - 102), (x0 + 82, y0 - 102)], COPPER[2])
        for x in (x0 + 44, x0 + w - 80):
            window(L, x, y0 - 52, 34, 36)
    with ic.piece() as L:  # clock tower
        box(L, x0 + 96, y0 - 110, 84, 116, 22, -13, BRICK[2], BRICK[0])
        L.poly([(x0 + 86, y0 - 108), (x0 + 190, y0 - 108), (x0 + 150, y0 - 168)], COPPER[1])
        L.circle((x0 + 138, y0 - 58), 34, BRASS[1])
        L.circle((x0 + 138, y0 - 58), 24, (250, 240, 206))
        L.line([(x0 + 138, y0 - 58), (x0 + 138, y0 - 76)], WOOD_DARK[0], 6)
        L.line([(x0 + 138, y0 - 58), (x0 + 152, y0 - 54)], WOOD_DARK[0], 6)
    with ic.piece() as L:  # steam pipe at the side
        L.line([(x0 + w + 40, y0 + h - 30), (x0 + w + 40, y0 - 60)], COPPER[1], 16)
        for y in (y0 + 150, y0 + 70, y0 - 10):
            L.line([(x0 + w + 28, y), (x0 + w + 52, y)], BRASS[2], 10)


def icon_apartment_block(ic, rng):
    x0, y0, w, h, dx, dy = 84, 236, 232, 186, 92, -56
    with ic.piece() as L:
        box(L, x0 - 12, y0 + h, w + 24, 22, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:
        box(L, x0, y0, w, h, dx, dy, BRICK[1], BRICK[0], COPPER[2])
        for row in range(3):
            for col in range(3):
                if row == 2 and col == 1:
                    continue
                window(L, x0 + 26 + col * 68, y0 + 14 + row * h / 3, 46, 40)
        L.poly([(x0 + 88, y0 + h), (x0 + 88, y0 + h - 54), (x0 + 144, y0 + h - 54), (x0 + 144, y0 + h)], WOOD_DARK[1])
        for x in (x0 + 6, x0 + w - 6):
            L.line([(x, y0), (x, y0 + h)], BRASS[1], 13)
    with ic.piece() as L:  # set-back storeys
        box(L, x0 + 60, y0 - 104, 144, 92, 58, -35, BRICK[2], BRICK[0], COPPER[2])
        for x in (x0 + 76, x0 + 140):
            window(L, x, y0 - 84, 46, 48)
        for x in (x0 + 64, x0 + 200):
            L.line([(x, y0 - 104), (x, y0 - 14)], BRASS[1], 10)
    with ic.piece() as L:  # dome with the glowing coil
        cx, cy = x0 + 160, y0 - 122
        L.poly([(cx - 60, cy + 4), (cx + 60, cy + 4), (cx + 46, cy - 32), (cx + 18, cy - 54), (cx - 18, cy - 54), (cx - 46, cy - 32)], COPPER[1])
        L.poly([(cx - 64, cy - 2), (cx + 64, cy - 2), (cx + 64, cy + 10), (cx - 64, cy + 10)], BRASS[2])
        L.line([(cx, cy - 50), (cx, cy - 106)], STONE[0], 9)
        for k, r in enumerate((30, 24, 18)):
            L.line([(cx - r, cy - 62 - k * 16), (cx + r, cy - 62 - k * 16)], COIL, 9)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for i, (name, fn) in enumerate([("tenement", icon_tenement), ("apartment_block", icon_apartment_block)]):
        render(fn, 20261246 + i).save(OUT / f"{name}.png", optimize=True)
        print("wrote", name)


if __name__ == "__main__":
    main()
