"""Generates the build menu icons of the 0.11 village buildings in the style of tools/generate_icons.py
(stylized, faceted look, outlined, soft drop shadow): town_center.png (Dorfzentrum), storehouse.png
(Lager) and house.png (Haus). 128x128 RGBA like the other icons.

Usage:  python -I tools/generate_icons_village.py [output_dir] [preview.png]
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
SEED = 20261205

WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70), (200, 152, 96)]
WOOD_DARK = [(48, 31, 18), (70, 45, 26), (94, 62, 36)]
PLASTER = [(178, 166, 140), (214, 204, 180), (236, 228, 208)]
THATCH = [(140, 104, 44), (178, 140, 66), (212, 176, 96), (236, 208, 140)]
STONE = [(96, 94, 90), (130, 128, 122), (166, 164, 156)]
GLASS = (246, 206, 116)
BANNER = [(140, 30, 24), (190, 52, 40)]
APPLE = (200, 50, 36)


def box(L, x0, y0, w, h, dx, dy, front, side, top=None):
    """An oblique box: front face, right side face and optional top face."""
    L.poly([(x0, y0), (x0 + w, y0), (x0 + w, y0 + h), (x0, y0 + h)], front)
    L.poly([(x0 + w, y0), (x0 + w + dx, y0 + dy), (x0 + w + dx, y0 + h + dy), (x0 + w, y0 + h)], side)
    if top is not None:
        L.poly([(x0, y0), (x0 + dx, y0 + dy), (x0 + w + dx, y0 + dy), (x0 + w, y0)], top)


def icon_town_center(ic, rng):
    x0, y0, w, h, dx, dy = 90, 250, 270, 150, 110, -70
    with ic.piece() as L:  # stone base
        box(L, x0 - 16, y0 + h, w + 32, 34, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:  # walls with timber framing
        box(L, x0, y0, w, h, dx, dy, PLASTER[2], PLASTER[0])
        for t in (0, 0.5, 1):
            x = x0 + w * t
            L.line([(x, y0), (x, y0 + h)], WOOD_DARK[1], 10)
        L.line([(x0, y0 + 4), (x0 + w, y0 + 4)], WOOD_DARK[1], 10)
        L.line([(x0, y0 + h * 0.5), (x0 + w, y0 + h * 0.5)], WOOD_DARK[1], 8)
        L.line([(x0 + w + dx, y0 + dy), (x0 + w + dx, y0 + h + dy)], WOOD_DARK[0], 9)
        L.line([(x0 + w + dx * 0.5, y0 + dy * 0.5), (x0 + w + dx * 0.5, y0 + h + dy * 0.5)], WOOD_DARK[0], 8)
        # door and windows
        L.poly([(x0 + w * 0.5 - 30, y0 + h), (x0 + w * 0.5 - 30, y0 + h - 86), (x0 + w * 0.5 + 30, y0 + h - 86),
                (x0 + w * 0.5 + 30, y0 + h)], WOOD_DARK[2])
        for cx in (x0 + 62, x0 + w - 62):
            L.poly([(cx - 22, y0 + 26), (cx + 22, y0 + 26), (cx + 22, y0 + 58), (cx - 22, y0 + 58)], GLASS)
    with ic.piece() as L:  # hipped roof
        apex_l, apex_r = (x0 + 110, y0 - 120), (x0 + w - 40, y0 - 120)
        L.poly([(x0 - 26, y0 + 8), (x0 + w + 26, y0 + 8), apex_r, apex_l], THATCH[2])
        L.poly([(x0 + w + 26, y0 + 8), (x0 + w + dx + 26, y0 + dy + 8), (apex_r[0] + dx * 0.5, apex_r[1] + dy * 0.5), apex_r], THATCH[0])
        L.poly([apex_l, apex_r, (apex_r[0] + dx * 0.5, apex_r[1] + dy * 0.5), (apex_l[0] + dx * 0.5, apex_l[1] + dy * 0.5)], THATCH[3])
        for t in (0.3, 0.6):
            L.line([(x0 - 26 + (apex_l[0] - x0 + 26) * t, y0 + 8 + (apex_l[1] - y0 - 8) * t),
                    (x0 + w + 26 + (apex_r[0] - x0 - w - 26) * t, y0 + 8 + (apex_r[1] - y0 - 8) * t)], THATCH[1], 5)
    with ic.piece() as L:  # banner pole
        px = x0 - 50
        L.line([(px, y0 + h + 30), (px, y0 - 150)], WOOD_DARK[1], 10)
        L.poly([(px + 4, y0 - 148), (px + 92, y0 - 132), (px + 4, y0 - 100)], BANNER[1])
        L.poly([(px + 4, y0 - 124), (px + 92, y0 - 132), (px + 4, y0 - 100)], BANNER[0])


def icon_house(ic, rng):
    x0, y0, w, h, dx, dy = 120, 270, 210, 130, 100, -62
    with ic.piece() as L:
        box(L, x0 - 10, y0 + h, w + 20, 24, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:
        box(L, x0, y0, w, h, dx, dy, WOOD[2], WOOD[0])
        for k in range(1, 4):
            L.line([(x0 + 4, y0 + h * k / 4), (x0 + w - 4, y0 + h * k / 4)], WOOD[1], 4)
        L.poly([(x0 + 30, y0 + h), (x0 + 30, y0 + 52), (x0 + 84, y0 + 52), (x0 + 84, y0 + h)], WOOD_DARK[2])
        L.poly([(x0 + 130, y0 + 40), (x0 + 180, y0 + 40), (x0 + 180, y0 + 82), (x0 + 130, y0 + 82)], GLASS)
        L.line([(x0 + 155, y0 + 40), (x0 + 155, y0 + 82)], WOOD_DARK[1], 5)
    with ic.piece() as L:  # gable on the front, roof slope to the side
        top = (x0 + w * 0.5, y0 - 118)
        L.poly([(x0 - 6, y0 + 4), (x0 + w + 6, y0 + 4), top], WOOD[3])
        L.poly([(x0 - 26, y0 + 16), top, (top[0] + dx, top[1] + dy), (x0 - 26 + dx, y0 + 16 + dy)], THATCH[1])
        L.poly([top, (x0 + w + 26, y0 + 16), (x0 + w + 26 + dx, y0 + 16 + dy), (top[0] + dx, top[1] + dy)], THATCH[2])
        L.line([top, (top[0] + dx, top[1] + dy)], THATCH[3], 8)
    with ic.piece() as L:  # chimney
        box(L, x0 + w + 20, y0 - 120, 30, 70, 14, -9, STONE[1], STONE[0], STONE[2])


def icon_storehouse(ic, rng):
    x0, y0, w, h, dx, dy = 100, 230, 280, 170, 110, -66
    with ic.piece() as L:  # floor
        box(L, x0 - 10, y0 + h, w + 20, 18, dx, dy, WOOD_DARK[1], WOOD_DARK[0], WOOD_DARK[2])
    with ic.piece() as L:  # back wall
        L.poly([(x0 + dx, y0 + dy + 20), (x0 + w + dx, y0 + dy + 20), (x0 + w + dx, y0 + h + dy), (x0 + dx, y0 + h + dy)], WOOD[1])
    with ic.piece() as L:  # logs
        for row in range(3):
            for i in range(3 - row):
                cx, cy = x0 + 50 + i * 46 + row * 23, y0 + h - 22 - row * 40
                L.circle((cx, cy), 22, WOOD[2], n=16)
                L.circle((cx, cy), 13, (226, 186, 128), n=12)
    with ic.piece() as L:  # basket with apples, stones
        bx, by = x0 + 220, y0 + h - 40
        L.poly([(bx - 40, by - 10), (bx + 40, by - 10), (bx + 32, by + 34), (bx - 32, by + 34)], (176, 128, 64))
        for ox in (-20, 2, 22):
            L.circle((bx + ox, by - 16), 15, APPLE, n=14)
        L.circle((bx + 80, by + 20), 22, STONE[1], n=7)
    with ic.piece() as L:  # posts and lean-to roof
        for px in (x0, x0 + w):
            L.line([(px, y0 + h), (px, y0 - 20)], WOOD[0], 14)
        L.poly([(x0 - 30, y0 - 30), (x0 + w + 30, y0 - 30), (x0 + w + 30 + dx, y0 - 30 + dy + 34), (x0 - 30 + dx, y0 - 30 + dy + 34)], WOOD_DARK[2])
        L.poly([(x0 - 30, y0 - 30), (x0 + w + 30, y0 - 30), (x0 + w + 30, y0 - 12), (x0 - 30, y0 - 12)], WOOD_DARK[1])


ICONS = [
    ("town_center", icon_town_center),
    ("storehouse", icon_storehouse),
    ("house", icon_house),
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
