"""Generates the build menu icon of the 0.12 school (Schule, research building) in the style of
tools/generate_icons_village.py: school.png, 128x128 RGBA.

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


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    im = render(icon_school, SEED)
    im.save(OUT / "school.png", optimize=True)
    print("wrote school ->", OUT)


if __name__ == "__main__":
    main()
