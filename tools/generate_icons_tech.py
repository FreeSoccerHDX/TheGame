"""Generates the build menu icons of the research buildings in the style of
tools/generate_icons_village.py: school.png (0.12 Schule), barracks.png (0.15 Kaserne) and
laboratory.png (0.15 Labor), 128x128 RGBA.

Usage:  python -I tools/generate_icons_tech.py [output_dir]
Default output: assets/icons next to this tools folder. Fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_icons import render  # noqa: E402
from generate_icons_village import box, WOOD, WOOD_DARK, PLASTER, STONE, GLASS  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
SEED = 20261212
ROOF = [(70, 84, 112), (92, 108, 140), (120, 136, 168)]
BOOK = [(150, 40, 34), (40, 84, 150), (220, 200, 150)]


def icon_school(ic, rng):
    x0, y0, w, h, dx, dy = 96, 250, 250, 150, 104, -64
    with ic.piece() as L:  # stone base
        box(L, x0 - 14, y0 + h, w + 28, 26, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:  # plastered walls with timber framing, tall windows
        box(L, x0, y0, w, h, dx, dy, PLASTER[2], PLASTER[0])
        for t in (0, 1):
            L.line([(x0 + w * t, y0), (x0 + w * t, y0 + h)], WOOD_DARK[1], 10)
        L.line([(x0, y0 + 4), (x0 + w, y0 + 4)], WOOD_DARK[1], 10)
        L.line([(x0 + w + dx, y0 + dy), (x0 + w + dx, y0 + h + dy)], WOOD_DARK[0], 9)
        L.poly([(x0 + w * 0.5 - 28, y0 + h), (x0 + w * 0.5 - 28, y0 + h - 80), (x0 + w * 0.5, y0 + h - 98),
                (x0 + w * 0.5 + 28, y0 + h - 80), (x0 + w * 0.5 + 28, y0 + h)], WOOD_DARK[2])
        for cx in (x0 + 50, x0 + w - 50):
            L.poly([(cx - 20, y0 + 30), (cx, y0 + 16), (cx + 20, y0 + 30), (cx + 20, y0 + 92), (cx - 20, y0 + 92)], GLASS)
    with ic.piece() as L:  # slate roof with a gable
        top = (x0 + w * 0.5, y0 - 110)
        L.poly([(x0 - 6, y0 + 4), (x0 + w + 6, y0 + 4), top], PLASTER[1])
        L.poly([(x0 - 26, y0 + 16), top, (top[0] + dx, top[1] + dy), (x0 - 26 + dx, y0 + 16 + dy)], ROOF[1])
        L.poly([top, (x0 + w + 26, y0 + 16), (x0 + w + 26 + dx, y0 + 16 + dy), (top[0] + dx, top[1] + dy)], ROOF[2])
        L.line([top, (top[0] + dx, top[1] + dy)], ROOF[0], 8)
        L.circle((top[0], top[1] + 62), 18, GLASS, n=16)  # round gable window
    with ic.piece() as L:  # bell tower
        bx, by = top[0] + dx * 0.5 - 22, top[1] + dy * 0.5 - 6
        box(L, bx, by - 70, 44, 70, 16, -10, WOOD[2], WOOD[0])
        L.poly([(bx - 10, by - 68), (bx + 22, by - 130), (bx + 54, by - 68)], ROOF[1])
        L.circle((bx + 22, by - 36), 11, (214, 170, 60), n=12)
    with ic.piece() as L:  # stack of books in front
        for i, c in enumerate(BOOK):
            yy = y0 + h + 8 - i * 20
            L.poly([(x0 - 60, yy), (x0 + 10, yy), (x0 + 10, yy + 18), (x0 - 60, yy + 18)], c)
            L.line([(x0 - 54, yy + 9), (x0 + 4, yy + 9)], (236, 228, 208), 3)


STEEL = [(110, 118, 128), (160, 168, 178), (210, 216, 222)]
FLAG = [(150, 32, 28), (200, 60, 44)]
COPPER = [(150, 84, 44), (196, 120, 64), (228, 168, 108)]
FLASK = [(60, 160, 120), (110, 210, 170)]


def icon_barracks(ic, rng):
    x0, y0, w, h, dx, dy = 86, 262, 260, 138, 104, -64
    with ic.piece() as L:  # stone base
        box(L, x0 - 14, y0 + h, w + 28, 26, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:  # dark timber hall with a wide gate
        box(L, x0, y0, w, h, dx, dy, WOOD[1], WOOD[0])
        for t in (0, 0.33, 0.66, 1):
            L.line([(x0 + w * t, y0), (x0 + w * t, y0 + h)], WOOD_DARK[1], 9)
        L.poly([(x0 + w * 0.5 - 40, y0 + h), (x0 + w * 0.5 - 40, y0 + h - 84), (x0 + w * 0.5, y0 + h - 104),
                (x0 + w * 0.5 + 40, y0 + h - 84), (x0 + w * 0.5 + 40, y0 + h)], WOOD_DARK[0])
    with ic.piece() as L:  # flat roof with battlements
        L.poly([(x0 - 10, y0), (x0 + w + 10, y0), (x0 + w + 10 + dx, y0 + dy), (x0 - 10 + dx, y0 + dy)], STONE[2])
        for i in range(6):
            bx = x0 - 6 + i * (w + 4) / 5.5
            L.poly([(bx, y0), (bx, y0 - 26), (bx + 26, y0 - 26), (bx + 26, y0)], STONE[1])
    with ic.piece() as L:  # flag pole with a red banner
        px, py = x0 + w + dx * 0.5, y0 + dy * 0.5
        L.line([(px, py), (px, py - 170)], WOOD_DARK[1], 8)
        L.poly([(px + 4, py - 168), (px + 84, py - 150), (px + 4, py - 120)], FLAG[1])
    with ic.piece() as L:  # crossed spears in front
        L.line([(x0 - 50, y0 + h + 30), (x0 + 70, y0 + 10)], WOOD[2], 10)
        L.line([(x0 + 70, y0 + h + 30), (x0 - 50, y0 + 10)], WOOD[2], 10)
        for tip in ((x0 + 70, y0 + 10), (x0 - 50, y0 + 10)):
            L.poly([(tip[0] - 12, tip[1] + 14), (tip[0], tip[1] - 26), (tip[0] + 12, tip[1] + 14)], STEEL[2])


def icon_laboratory(ic, rng):
    x0, y0, w, h, dx, dy = 96, 250, 240, 150, 104, -64
    with ic.piece() as L:  # stone base
        box(L, x0 - 14, y0 + h, w + 28, 26, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:  # stone walls with round windows
        box(L, x0, y0, w, h, dx, dy, STONE[2], STONE[0])
        L.poly([(x0 + w * 0.5 - 26, y0 + h), (x0 + w * 0.5 - 26, y0 + h - 82), (x0 + w * 0.5 + 26, y0 + h - 82),
                (x0 + w * 0.5 + 26, y0 + h)], WOOD_DARK[2])
        for cx in (x0 + 48, x0 + w - 48):
            L.circle((cx, y0 + 58), 24, GLASS, n=16)
    with ic.piece() as L:  # copper roof
        top = (x0 + w * 0.5, y0 - 90)
        L.poly([(x0 - 6, y0 + 4), (x0 + w + 6, y0 + 4), top], STONE[1])
        L.poly([(x0 - 24, y0 + 14), top, (top[0] + dx, top[1] + dy), (x0 - 24 + dx, y0 + 14 + dy)], COPPER[1])
        L.poly([top, (x0 + w + 24, y0 + 14), (x0 + w + 24 + dx, y0 + 14 + dy), (top[0] + dx, top[1] + dy)], COPPER[2])
    with ic.piece() as L:  # chimney with a puff
        cx, cy = x0 + w + dx * 0.6 - 30, y0 + dy * 0.6 - 30
        box(L, cx, cy - 90, 40, 110, 14, -9, STONE[1], STONE[0])
        L.circle((cx + 34, cy - 124), 22, (226, 226, 230), n=14)
        L.circle((cx + 62, cy - 150), 16, (236, 236, 240), n=12)
    with ic.piece() as L:  # big flask in front
        fx, fy = x0 - 20, y0 + h + 10
        L.poly([(fx - 12, fy - 110), (fx + 12, fy - 110), (fx + 12, fy - 70), (fx + 50, fy), (fx - 50, fy), (fx - 12, fy - 70)], (220, 236, 240))
        L.poly([(fx - 30, fy - 34), (fx + 30, fy - 34), (fx + 50, fy), (fx - 50, fy)], FLASK[1])


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for name, fn in (("school", icon_school), ("barracks", icon_barracks), ("laboratory", icon_laboratory)):
        im = render(fn, SEED)
        im.save(OUT / f"{name}.png", optimize=True)
        print("wrote", name, "->", OUT)


if __name__ == "__main__":
    main()
