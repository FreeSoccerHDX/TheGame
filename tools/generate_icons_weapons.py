"""Generates the 0.34 weapon icons in the style of tools/generate_icons.py (stylized, faceted, outlined, soft drop
shadow): sword, bow, arrows, the shared iron bar (iron_bar, agent E owns the item) and the buildings Waffenwerkbank
(weapon_bench) and Waffenschmiede (weapon_smith). 128x128 RGBA like the other icons.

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
WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70), (200, 152, 96)]
WOOD_DARK = [(48, 31, 18), (70, 45, 26), (94, 62, 36)]
LEATHER = [(84, 50, 30), (118, 74, 44), (150, 100, 62)]
FEATHER = [(170, 52, 40), (214, 86, 64), (236, 220, 200)]
STONES = [(104, 102, 98), (138, 134, 128), (176, 172, 162)]
ROOF = [(88, 60, 36), (122, 86, 52), (156, 114, 72)]
FIRE = [(196, 64, 20), (240, 128, 32), (255, 210, 90)]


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


def icon_bow(ic, rng):
    """A long bow drawn as a curved stave from top to bottom with a taut string and a leather grip."""
    top, bottom = (300, 56), (300, 456)
    stave = []
    for k in range(17):
        t = k / 16
        y = top[1] + (bottom[1] - top[1]) * t
        x = 300 - 150 * math.sin(math.pi * t) + 26 * math.sin(math.pi * t) ** 6
        stave.append((x, y))
    with ic.piece() as L:  # string
        L.line([(stave[0][0] + 4, stave[0][1] + 4), (stave[-1][0] + 4, stave[-1][1] - 4)], (232, 222, 196), 6)
    with ic.piece() as L:
        for i in range(len(stave) - 1):
            w = 30 - 14 * abs(i - 8) / 8
            L.line([stave[i], stave[i + 1]], WOOD[2], w)
        for i in range(2, len(stave) - 3, 3):
            L.line([stave[i], stave[i + 1]], WOOD[3], 8)
    with ic.piece() as L:  # grip
        mid = stave[8]
        L.poly([(mid[0] - 22, mid[1] - 40), (mid[0] + 22, mid[1] - 40), (mid[0] + 22, mid[1] + 40), (mid[0] - 22, mid[1] + 40)], LEATHER[1])
    with ic.piece() as L:  # tips
        for p in (stave[0], stave[-1]):
            L.circle(p, 12, WOOD_DARK[2], n=8)


def arrow(ic, a, b):
    nx, ny = normal(a, b)
    with ic.piece() as L:
        L.line([a, b], WOOD[3], 11)
    with ic.piece() as L:  # fletching at a
        for s in (1, -1):
            f0 = along(a, b, 0.02)
            f1 = along(a, b, 0.2)
            L.poly([f0, (f0[0] + s * nx * 26, f0[1] + s * ny * 26), (f1[0] + s * nx * 10, f1[1] + s * ny * 10), f1],
                   FEATHER[1] if s > 0 else FEATHER[0])
    with ic.piece() as L:  # stone head at b
        dx, dy = b[0] - a[0], b[1] - a[1]
        ln = math.hypot(dx, dy)
        tip = (b[0] + dx / ln * 46, b[1] + dy / ln * 46)
        L.poly([(b[0] + nx * 20, b[1] + ny * 20), tip, (b[0] - nx * 20, b[1] - ny * 20)], STONES[1])
        L.poly([(b[0] + nx * 20, b[1] + ny * 20), tip, b], STONES[2])


def icon_arrows(ic, rng):
    """Three arrows in a fan."""
    arrow(ic, (90, 440), (380, 120))
    arrow(ic, (130, 456), (432, 200))
    arrow(ic, (70, 380), (318, 80))


def icon_iron_bar(ic, rng):
    """Two stacked iron ingots (trapezoid bars with a lit top face)."""
    def bar(x, y):
        with ic.piece() as L:
            L.poly([(x, y + 70), (x + 300, y + 70), (x + 270, y), (x + 30, y)], IRON[2])
            L.poly([(x + 30, y), (x + 270, y), (x + 250, y - 28), (x + 50, y - 28)], IRON[3])
            L.poly([(x, y + 70), (x + 300, y + 70), (x + 300, y + 92), (x, y + 92)], IRON[0])
    bar(110, 330)
    bar(70, 230)


def icon_weapon_bench(ic, rng):
    """A heavy wooden bench with an anvil, a vice and a sword and bow on a rack behind it."""
    with ic.piece() as L:  # rack with a bow and a sword
        L.line([(110, 140), (110, 300)], WOOD[1], 14)
        L.line([(400, 140), (400, 300)], WOOD[1], 14)
        L.line([(100, 160), (410, 160)], WOOD_DARK[2], 12)
    with ic.piece() as L:
        L.line([(170, 170), (300, 300)], STEEL[2], 16)
        L.line([(146, 194), (194, 146)], BRASS[1], 12)
        for k in range(9):
            t = k / 8
            L.line([(330 + 40 * math.sin(math.pi * t), 168 + 120 * t), (330 + 40 * math.sin(math.pi * (t + 0.125)), 168 + 120 * (t + 0.125))], WOOD[2], 10)
    with ic.piece() as L:  # bench top and legs
        L.poly([(70, 300), (442, 300), (442, 336), (70, 336)], WOOD[2])
        for x in (96, 416):
            L.poly([(x - 14, 336), (x + 14, 336), (x + 14, 452), (x - 14, 452)], WOOD_DARK[2])
    with ic.piece() as L:  # anvil
        L.poly([(170, 256), (300, 256), (290, 282), (180, 282)], IRON[2])
        L.poly([(300, 256), (344, 262), (300, 274)], IRON[2])
        L.poly([(206, 282), (264, 282), (276, 300), (194, 300)], IRON[1])
        L.poly([(170, 256), (300, 256), (296, 248), (174, 248)], IRON[3])
    with ic.piece() as L:  # vice
        L.poly([(360, 268), (404, 268), (404, 300), (360, 300)], IRON[1])
        L.line([(352, 284), (412, 284)], IRON[3], 6)


def icon_weapon_smith(ic, rng):
    """A smithy: stone forge with fire and chimney, a roof, an anvil in front and a sword on it."""
    with ic.piece() as L:  # chimney
        L.poly([(330, 60), (386, 60), (386, 200), (330, 200)], STONES[0])
    with ic.piece() as L:  # back wall of planks
        L.poly([(100, 200), (420, 200), (420, 400), (100, 400)], WOOD[2])
        for y in (250, 300, 350):
            L.line([(104, y), (416, y)], WOOD[1], 5)
    with ic.piece() as L:  # roof
        L.poly([(60, 210), (460, 210), (420, 130), (100, 130)], ROOF[1])
        L.poly([(60, 210), (460, 210), (460, 226), (60, 226)], ROOF[0])
    with ic.piece() as L:  # forge with fire
        L.poly([(270, 300), (410, 300), (410, 420), (270, 420)], STONES[1])
        L.poly([(296, 320), (384, 320), (384, 372), (296, 372)], (60, 30, 20))
        L.poly([(304, 372), (340, 330), (376, 372)], FIRE[1])
        L.poly([(322, 372), (340, 348), (358, 372)], FIRE[2])
    with ic.piece() as L:  # anvil on a block
        L.poly([(120, 360), (240, 360), (232, 384), (128, 384)], IRON[2])
        L.poly([(240, 360), (276, 366), (240, 376)], IRON[2])
        L.poly([(150, 384), (210, 384), (220, 456), (140, 456)], WOOD[1])
        L.poly([(120, 360), (240, 360), (236, 352), (124, 352)], IRON[3])
    with ic.piece() as L:  # sword on the anvil
        L.line([(130, 346), (236, 330)], STEEL[3], 9)
        L.line([(122, 336), (126, 360)], BRASS[1], 8)


ICONS = [
    ("sword", icon_sword),
    ("bow", icon_bow),
    ("arrows", icon_arrows),
    ("iron_bar", icon_iron_bar),
    ("weapon_bench", icon_weapon_bench),
    ("weapon_smith", icon_weapon_smith),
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
