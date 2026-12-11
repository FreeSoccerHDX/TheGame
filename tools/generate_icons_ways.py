"""Generates the 0.37 icons of the build menu tab "Wege und Ebenen" in the style of tools/generate_icons.py
(stylized, outlined, soft drop shadow), 128x128 RGBA like the other icons.

  stone_ramp.png    a paved stone ramp up a cliff
  stone_stairs.png  a short steep flight of stone steps up a rock edge
  path.png          a gravel path winding over grass
  level_tool.png    a flat earth terrace with a spade and a level mark
  wall_walk.png     a thick stone wall with a walkway on top and stairs at its end

Usage:  python -I tools/generate_icons_ways.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
Fixed seed: the output is reproducible.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402
from generate_icons_stonedefense import blocks, merlons, STONE  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20263701

ROCK = [(88, 86, 84), (118, 114, 108), (150, 146, 138), (182, 178, 168)]
GRASS = [(70, 120, 52), (98, 152, 66), (132, 184, 86)]
EARTH = [(108, 74, 44), (142, 100, 60), (176, 132, 84)]
GRAVEL = [(150, 138, 116), (188, 176, 150), (214, 204, 180)]
WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70)]
IRON = (70, 72, 78)


def cliff(L, rng):
    L.poly([(250, 170), (440, 150), (440, 420), (250, 420)], ROCK[1])
    L.poly([(440, 150), (470, 175), (470, 430), (440, 420)], ROCK[0])
    for y in (230, 290, 350):
        L.line([(262, y + int(rng.integers(-6, 7))), (432, y + int(rng.integers(-6, 7)))], ROCK[0], 6)


def plateau(L):
    L.poly([(244, 172), (440, 150), (474, 176), (280, 196)], GRASS[1])
    L.poly([(244, 172), (280, 196), (280, 206), (244, 182)], GRASS[0])


def icon_stone_ramp(ic, rng):
    with ic.piece() as L:
        cliff(L, rng)
    with ic.piece() as L:
        plateau(L)
    with ic.piece() as L:  # paved wedge: grey slabs instead of earth, a stone kerb on its side
        L.poly([(70, 420), (130, 440), (300, 205), (256, 184)], STONE[1])
        L.poly([(130, 440), (300, 440), (300, 205)], ROCK[0])
        for k in range(1, 7):
            t = k / 7.0
            ax, ay = 70 + (256 - 70) * t, 420 + (184 - 420) * t
            bx, by = 130 + (300 - 130) * t, 440 + (205 - 440) * t
            L.line([(ax + 4, ay), (bx - 4, by)], STONE[2], 7)
        L.line([(130, 440), (300, 205)], STONE[2], 10)


def icon_stone_stairs(ic, rng):
    with ic.piece() as L:
        cliff(L, rng)
    with ic.piece() as L:
        plateau(L)
    with ic.piece() as L:  # a steep flight of blocks against the cliff
        steps = 6
        for i in range(steps):
            x0 = 110 + i * 26
            y0 = 420 - (i + 1) * 40
            L.poly([(x0, y0), (x0 + 120, y0), (x0 + 120, 430), (x0, 430)], STONE[1] if i % 2 == 0 else STONE[0])
            L.poly([(x0, y0), (x0 + 120, y0), (x0 + 132, y0 - 10), (x0 + 12, y0 - 10)], STONE[2])


def icon_path(ic, rng):
    with ic.piece() as L:  # meadow
        L.poly([(40, 300), (472, 250), (472, 450), (40, 450)], GRASS[1])
        L.poly([(40, 300), (472, 250), (472, 268), (40, 318)], GRASS[2])
    with ic.piece() as L:  # gravel band curving from the front to the back
        pts_l = [(150, 450), (180, 400), (240, 350), (330, 300), (420, 262)]
        pts_r = [(290, 450), (300, 405), (340, 362), (400, 318), (462, 280)]
        L.poly(pts_l + list(reversed(pts_r)), GRAVEL[1])
        L.line(pts_l, GRAVEL[0], 7)
        L.line(pts_r, GRAVEL[0], 7)
        for _ in range(26):
            t = rng.random()
            i = min(3, int(t * 4))
            f = t * 4 - i
            lx = pts_l[i][0] + (pts_l[i + 1][0] - pts_l[i][0]) * f
            ly = pts_l[i][1] + (pts_l[i + 1][1] - pts_l[i][1]) * f
            rx = pts_r[i][0] + (pts_r[i + 1][0] - pts_r[i][0]) * f
            ry = pts_r[i][1] + (pts_r[i + 1][1] - pts_r[i][1]) * f
            s = 0.15 + rng.random() * 0.7
            x, y = lx + (rx - lx) * s, ly + (ry - ly) * s
            L.poly([(x - 6, y), (x, y - 5), (x + 6, y), (x, y + 5)], GRAVEL[2])


def icon_level_tool(ic, rng):
    with ic.piece() as L:  # uneven ground on the left, a flat terrace on the right
        L.poly([(40, 330), (120, 290), (190, 330), (250, 300), (250, 450), (40, 450)], EARTH[1])
        L.poly([(250, 260), (470, 260), (470, 450), (250, 450)], EARTH[0])
        L.poly([(250, 240), (470, 240), (470, 262), (250, 262)], EARTH[2])
    with ic.piece() as L:  # level mark: a red and white pole with a horizontal arrow
        L.poly([(352, 90), (366, 90), (366, 242), (352, 242)], (236, 236, 230))
        for y in (100, 150, 200):
            L.poly([(352, y), (366, y), (366, y + 24), (352, y + 24)], (196, 60, 48))
        L.line([(272, 170), (446, 170)], (250, 210, 80), 10)
        L.poly([(446, 156), (470, 170), (446, 184)], (250, 210, 80))
        L.poly([(272, 156), (248, 170), (272, 184)], (250, 210, 80))
    with ic.piece() as L:  # spade
        L.line([(110, 110), (170, 260)], WOOD[1], 14)
        L.poly([(150, 250), (196, 232), (214, 300), (176, 318)], IRON)


def icon_wall_walk(ic, rng):
    with ic.piece() as L:  # thick wall with a walkway (merlons on the far side only)
        blocks(L, 120, 230, 470, 440, 4, rng)
        L.poly([(120, 200), (470, 200), (470, 232), (120, 232)], WOOD[2])
        merlons(L, 128, 462, 200, 5, 46)
    with ic.piece() as L:  # stairs up to the walkway at its left end
        for i in range(5):
            x0 = 40 + i * 18
            y0 = 440 - (i + 1) * 46
            L.poly([(x0, y0), (x0 + 82, y0), (x0 + 82, 440), (x0, 440)], STONE[0] if i % 2 else STONE[1])
            L.poly([(x0, y0), (x0 + 82, y0), (x0 + 88, y0 - 7), (x0 + 6, y0 - 7)], STONE[2])
    with ic.piece() as L:  # a small archer on the walkway
        L.poly([(300, 120), (330, 120), (334, 200), (296, 200)], (70, 98, 150))
        L.poly([(302, 92), (328, 92), (328, 120), (302, 120)], (226, 190, 150))
        L.line([(346, 100), (356, 150), (346, 196)], WOOD[1], 6)


ICONS = [
    ("stone_ramp", icon_stone_ramp),
    ("stone_stairs", icon_stone_stairs),
    ("path", icon_path),
    ("level_tool", icon_level_tool),
    ("wall_walk", icon_wall_walk),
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
