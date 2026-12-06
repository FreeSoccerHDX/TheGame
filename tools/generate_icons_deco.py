"""Generates the 0.34 deco icons (build menu "Deko") in the style of tools/generate_icons.py (stylized, outlined,
soft drop shadow), 128x128 RGBA:
deco_flowerbed, deco_bench, deco_lantern, deco_statue, deco_fountain, deco_haybales, deco_barrels, deco_signpost,
deco_scarecrow, deco_flagpole.

Usage:  python -I tools/generate_icons_deco.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder. Fixed seed, reproducible output.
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
SEED = 20261234

WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70), (206, 160, 104)]
STONE = [(90, 88, 86), (126, 122, 116), (162, 158, 148), (196, 192, 180)]
SOIL = [(70, 48, 32), (104, 74, 48)]
LEAF = [(44, 94, 44), (76, 140, 56), (120, 180, 74)]
RED = [(150, 38, 30), (204, 56, 44)]
BLUE = [(44, 70, 120), (66, 104, 164)]
GOLD = [(196, 146, 40), (240, 194, 66)]
STRAW = [(176, 138, 64), (220, 182, 96), (240, 214, 138)]
IRON = [(46, 46, 50), (84, 84, 90)]
WATER = [(48, 104, 150), (86, 150, 196), (170, 214, 236)]
GLOW = [(250, 196, 90), (255, 236, 170)]
PETALS = [(220, 60, 60), (246, 206, 64), (240, 238, 228), (150, 96, 206)]


def rect(L, x0, y0, x1, y1, col):
    L.poly([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], col)


def icon_flowerbed(ic, rng):
    with ic.piece() as L:  # soil bed
        L.poly([(40, 330), (472, 330), (440, 410), (72, 410)], SOIL[1])
        L.poly([(72, 380), (440, 380), (440, 410), (72, 410)], SOIL[0])
    with ic.piece() as L:  # stone rim
        for i in range(9):
            x = 60 + i * 49
            L.ellipse((x, 405), 30, 20, STONE[2] if i % 2 else STONE[1])
    for i in range(7):  # tufts with flowers
        x = 90 + i * 55
        with ic.piece() as L:
            L.ellipse((x, 320), 34, 26, LEAF[1] if i % 2 else LEAF[0])
            L.line([(x, 320), (x + (i % 3 - 1) * 8, 230 - (i % 2) * 30)], LEAF[0], 8)
        with ic.piece() as L:
            cx, cy = x + (i % 3 - 1) * 8, 230 - (i % 2) * 30
            for k in range(5):
                a = k * 2 * math.pi / 5
                L.circle((cx + math.cos(a) * 18, cy + math.sin(a) * 18), 15, PETALS[i % 4])
            L.circle((cx, cy), 10, GOLD[1] if i % 4 != 1 else RED[1])


def icon_bench(ic, rng):
    with ic.piece() as L:  # legs
        for x in (110, 400):
            L.poly([(x - 18, 300), (x + 18, 300), (x + 26, 430), (x - 10, 430)], WOOD[0])
            L.poly([(x + 18, 300), (x + 50, 300), (x + 60, 410), (x + 28, 410)], WOOD[0])
    with ic.piece() as L:  # back rest posts and boards
        for x in (130, 420):
            L.poly([(x - 14, 150), (x + 14, 150), (x + 14, 300), (x - 14, 300)], WOOD[1])
        L.poly([(70, 150), (480, 150), (480, 205), (70, 205)], WOOD[2])
        L.poly([(70, 220), (480, 220), (480, 255), (70, 255)], WOOD[1])
    with ic.piece() as L:  # seat
        L.poly([(40, 280), (470, 280), (500, 320), (70, 320)], WOOD[3])
        L.poly([(70, 320), (500, 320), (500, 345), (70, 345)], WOOD[1])


def icon_lantern(ic, rng):
    with ic.piece() as L:  # stone foot
        L.poly([(170, 470), (290, 470), (275, 430), (185, 430)], STONE[1])
    with ic.piece() as L:  # post and arm
        L.poly([(214, 440), (246, 440), (240, 60), (220, 60)], WOOD[1])
        L.poly([(220, 60), (380, 60), (380, 82), (220, 82)], WOOD[0])
        L.line([(240, 140), (300, 82)], WOOD[0], 12)
    with ic.piece() as L:  # lantern
        L.line([(360, 82), (360, 120)], IRON[0], 8)
        L.poly([(320, 120), (400, 120), (380, 100), (340, 100)], IRON[1])
        L.poly([(326, 125), (394, 125), (388, 220), (332, 220)], GLOW[0])
        L.poly([(342, 140), (378, 140), (374, 205), (346, 205)], GLOW[1])
        L.poly([(318, 220), (402, 220), (402, 236), (318, 236)], IRON[1])
        for x in (330, 390):
            L.line([(x, 125), (x, 220)], IRON[0], 7)


def icon_statue(ic, rng):
    with ic.piece() as L:  # plinth
        L.poly([(120, 470), (392, 470), (392, 430), (120, 430)], STONE[0])
        L.poly([(150, 430), (362, 430), (362, 350), (150, 350)], STONE[1])
        L.poly([(140, 350), (372, 350), (372, 334), (140, 334)], STONE[3])
    with ic.piece() as L:  # robe and body
        L.poly([(190, 334), (322, 334), (296, 200), (216, 200)], STONE[2])
        L.poly([(206, 200), (306, 200), (296, 150), (216, 150)], STONE[3])
    with ic.piece() as L:  # head and helmet
        L.circle((256, 125), 34, STONE[3])
        L.poly([(220, 112), (292, 112), (256, 52)], STONE[1])
    with ic.piece() as L:  # spear
        L.line([(330, 330), (330, 40)], STONE[1], 12)
        L.poly([(318, 48), (342, 48), (330, 12)], STONE[0])
    with ic.piece() as L:  # shield
        L.circle((205, 235), 50, STONE[1])
        L.circle((205, 235), 14, STONE[0])


def icon_fountain(ic, rng):
    with ic.piece() as L:  # basin
        L.ellipse((256, 400), 220, 60, STONE[1])
        L.poly([(36, 400), (476, 400), (476, 340), (36, 340)], STONE[1])
        L.ellipse((256, 340), 220, 60, STONE[3])
    with ic.piece() as L:  # water
        L.ellipse((256, 345), 190, 46, WATER[1])
        L.ellipse((210, 335), 70, 14, WATER[2])
    with ic.piece() as L:  # pillar and bowl
        L.poly([(236, 350), (276, 350), (270, 200), (242, 200)], STONE[2])
        L.ellipse((256, 200), 90, 26, STONE[3])
        L.ellipse((256, 196), 70, 16, WATER[1])
    with ic.piece() as L:  # jet and drops
        L.poly([(248, 196), (264, 196), (260, 110), (252, 110)], WATER[2])
        L.circle((256, 100), 18, WATER[2])
        for x, y in ((180, 260), (330, 250), (150, 300), (360, 300)):
            L.ellipse((x, y), 8, 13, WATER[2])


def icon_haybales(ic, rng):
    def bale(cx, cy, r, w):
        with ic.piece() as L:
            L.poly([(cx - w, cy - r), (cx + w, cy - r), (cx + w, cy + r), (cx - w, cy + r)], STRAW[1])
            L.ellipse((cx + w, cy), r * 0.45, r, STRAW[2])
            L.ellipse((cx + w, cy), r * 0.25, r * 0.6, STRAW[0])
            for dx in (-w * 0.45, w * 0.35):
                L.line([(cx + dx, cy - r + 4), (cx + dx, cy + r - 4)], WOOD[0], 9)
    bale(150, 370, 80, 90)
    bale(350, 380, 80, 90)
    bale(250, 220, 78, 92)


def icon_barrels(ic, rng):
    def barrel(cx, cy, w, h):
        with ic.piece() as L:
            L.poly([(cx - w * 0.85, cy - h / 2), (cx + w * 0.85, cy - h / 2), (cx + w, cy), (cx + w * 0.85, cy + h / 2),
                    (cx - w * 0.85, cy + h / 2), (cx - w, cy)], WOOD[2])
            L.poly([(cx + w * 0.25, cy - h / 2), (cx + w * 0.85, cy - h / 2), (cx + w, cy), (cx + w * 0.85, cy + h / 2),
                    (cx + w * 0.25, cy + h / 2)], WOOD[1])
            for t in (-0.36, -0.12, 0.12, 0.36):
                y = cy + t * h
                ww = w * (0.9 + 0.1 * (1 - abs(t) * 2))
                L.line([(cx - ww, y), (cx + ww, y)], IRON[0], 9)
            L.ellipse((cx, cy - h / 2), w * 0.85, 18, WOOD[3])
    barrel(170, 250, 90, 230)
    barrel(350, 270, 90, 230)
    with ic.piece() as L:  # lying barrel in front
        L.ellipse((256, 420), 110, 62, WOOD[1])
        L.ellipse((380, 420), 30, 62, WOOD[3])
        for x in (200, 300):
            L.line([(x, 362), (x, 478)], IRON[0], 9)


def icon_signpost(ic, rng):
    with ic.piece() as L:  # stones and post
        L.ellipse((210, 465), 46, 24, STONE[1])
        L.ellipse((300, 470), 40, 20, STONE[2])
        L.poly([(240, 470), (272, 470), (268, 70), (244, 70)], WOOD[1])
        L.poly([(226, 75), (286, 75), (256, 40)], WOOD[0])
    boards = [(120, 1, WOOD[3]), (200, -1, WOOD[2]), (280, 1, WOOD[3])]
    for y, side, col in boards:
        with ic.piece() as L:
            if side > 0:
                L.poly([(256, y), (420, y), (460, y + 30), (420, y + 60), (256, y + 60)], col)
                L.line([(285, y + 30), (400, y + 30)], WOOD[0], 6)
            else:
                L.poly([(256, y), (92, y), (52, y + 30), (92, y + 60), (256, y + 60)], col)
                L.line([(110, y + 30), (226, y + 30)], WOOD[0], 6)


def icon_scarecrow(ic, rng):
    with ic.piece() as L:  # pole and cross bar
        L.poly([(246, 480), (266, 480), (266, 140), (246, 140)], WOOD[0])
        L.poly([(70, 210), (442, 210), (442, 232), (70, 232)], WOOD[0])
    with ic.piece() as L:  # shirt and sleeves
        L.poly([(190, 200), (322, 200), (340, 360), (172, 360)], BLUE[1])
        L.poly([(90, 196), (190, 196), (190, 246), (90, 246)], BLUE[0])
        L.poly([(322, 196), (422, 196), (422, 246), (322, 246)], BLUE[0])
        rect(L, 270, 270, 310, 310, RED[1])
    with ic.piece() as L:  # straw tufts
        for x, s in ((90, -1), (422, 1)):
            L.poly([(x, 200), (x, 242), (x + s * 40, 260), (x + s * 46, 221), (x + s * 40, 186)], STRAW[2])
        L.poly([(180, 355), (332, 355), (350, 410), (300, 390), (256, 420), (210, 390), (162, 410)], STRAW[1])
    with ic.piece() as L:  # head and hat
        L.circle((256, 150), 50, STRAW[1])
        L.circle((238, 145), 7, WOOD[0])
        L.circle((274, 145), 7, WOOD[0])
        L.ellipse((256, 104), 110, 22, STRAW[2])
        L.poly([(210, 104), (302, 104), (288, 50), (224, 50)], STRAW[1])
        rect(L, 214, 86, 298, 100, RED[0])


def icon_flagpole(ic, rng):
    with ic.piece() as L:  # base
        L.poly([(170, 480), (342, 480), (330, 440), (182, 440)], STONE[1])
        L.poly([(200, 440), (312, 440), (304, 410), (208, 410)], STONE[2])
    with ic.piece() as L:  # mast
        L.poly([(248, 412), (264, 412), (261, 40), (251, 40)], WOOD[2])
        L.circle((256, 34), 16, GOLD[1])
    with ic.piece() as L:  # flag (red over blue, swallow tail)
        L.poly([(262, 50), (470, 62), (420, 125), (262, 125)], RED[1])
        L.poly([(262, 125), (420, 125), (470, 196), (262, 200)], BLUE[1])
        L.line([(270, 54), (270, 196)], GOLD[1], 12)


ICONS = [
    ("deco_flowerbed", icon_flowerbed), ("deco_bench", icon_bench), ("deco_lantern", icon_lantern),
    ("deco_statue", icon_statue), ("deco_fountain", icon_fountain), ("deco_haybales", icon_haybales),
    ("deco_barrels", icon_barrels), ("deco_signpost", icon_signpost), ("deco_scarecrow", icon_scarecrow),
    ("deco_flagpole", icon_flagpole),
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


if __name__ == "__main__":
    main()
