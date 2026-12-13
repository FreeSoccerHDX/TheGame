"""Generates the 0.40 icons of the ships: harbour, pier, build_boat_small, build_boat_large.

Usage:  python -I tools/generate_icons_ships.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from generate_icons_weapons.py / generate_icons.py;
fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons_weapons as gw  # noqa: E402
from generate_icons_weapons import STONES, WOOD, WOOD_DARK  # noqa: E402

SEA = [(38, 84, 122), (58, 120, 164), (124, 182, 212)]
SAIL = [(196, 182, 150), (228, 216, 184), (246, 238, 214)]
RED = [(134, 48, 40), (176, 66, 52), (206, 98, 78)]


def water(ic, y, x0=36, x1=476):
    with ic.piece() as L:
        L.poly([(x0, y), (x1, y), (x1 - 34, y + 62), (x0 + 34, y + 62)], SEA[1])
        L.poly([(x0, y), (x1, y), (x1 - 8, y + 14), (x0 + 8, y + 14)], SEA[2])
        L.poly([(x0 + 74, y + 34), (x0 + 168, y + 34), (x0 + 152, y + 44), (x0 + 90, y + 44)], SEA[2])
        L.poly([(x1 - 180, y + 38), (x1 - 84, y + 38), (x1 - 100, y + 48), (x1 - 164, y + 48)], SEA[2])


def hull(ic, x0, x1, y, h, bow=46):
    """Side view, bow right."""
    with ic.piece() as L:
        L.poly([(x0, y), (x1 + bow, y - 18), (x1 - 16, y + h), (x0 + 42, y + h)], WOOD[1])
        L.poly([(x0, y), (x1 + bow, y - 18), (x1 + bow - 14, y + 4), (x0 + 8, y + 18)], WOOD[2])
        L.line([(x0 + 18, y + h * 0.5), (x1 + 14, y + h * 0.42)], WOOD_DARK[1], 8)


def mast(ic, x, top, bottom, w=16):
    with ic.piece() as L:
        L.poly([(x - w / 2, top), (x + w / 2, top), (x + w / 2, bottom), (x - w / 2, bottom)], WOOD_DARK[1])


def square_sail(ic, x, top, w, h, stripe=True):
    with ic.piece() as L:
        L.poly([(x - w / 2, top), (x + w / 2, top), (x + w / 2 + 20, top + h), (x - w / 2 + 8, top + h), (x - w / 2 + 22, top + h / 2)], SAIL[1])
        L.poly([(x - w / 2, top), (x - w / 2 + 34, top), (x - w / 2 + 54, top + h / 2), (x - w / 2 + 42, top + h), (x - w / 2 + 8, top + h), (x - w / 2 + 22, top + h / 2)], SAIL[2])
        if stripe:
            L.poly([(x - w / 2 + 18, top + h * 0.36), (x + w / 2 + 8, top + h * 0.36), (x + w / 2 + 12, top + h * 0.6), (x - w / 2 + 20, top + h * 0.6)], RED[1])
    with ic.piece() as L:
        L.poly([(x - w / 2 - 14, top - 14), (x + w / 2 + 14, top - 14), (x + w / 2 + 14, top + 2), (x - w / 2 - 14, top + 2)], WOOD[1])


def icon_build_boat_small(ic, rng):
    """One mast with a three-cornered sail on a short open hull."""
    mast(ic, 236, 64, 372)
    with ic.piece() as L:
        L.poly([(254, 84), (414, 316), (254, 336)], SAIL[1])
        L.poly([(254, 84), (306, 160), (284, 332), (254, 336)], SAIL[2])
    with ic.piece() as L:
        L.poly([(220, 120), (220, 330), (122, 322)], SAIL[0])
    hull(ic, 92, 372, 354, 82)
    water(ic, 420)


def icon_build_boat_large(ic, rng):
    """Two masts with square sails, a high stern and a pennant."""
    mast(ic, 176, 88, 350)
    mast(ic, 318, 48, 350, 18)
    with ic.piece() as L:
        L.poly([(318, 40), (386, 58), (318, 78)], RED[1])
    square_sail(ic, 176, 128, 122, 168, False)
    square_sail(ic, 318, 100, 148, 200)
    with ic.piece() as L:  # stern house
        L.poly([(50, 290), (140, 298), (140, 356), (58, 356)], WOOD[2])
        L.poly([(40, 278), (148, 288), (148, 302), (40, 292)], WOOD_DARK[1])
        L.poly([(78, 314), (106, 316), (106, 338), (78, 336)], WOOD_DARK[0])
    hull(ic, 48, 404, 344, 92, 62)
    water(ic, 420, 20, 492)


def icon_harbour(ic, rng):
    """A boat house with a red roof on posts over the water, a small sail beside it."""
    mast(ic, 408, 190, 390, 12)
    with ic.piece() as L:
        L.poly([(418, 204), (492, 346), (418, 356)], SAIL[2])
    hull(ic, 344, 450, 372, 50, 30)
    with ic.piece() as L:  # posts
        for x in (76, 180, 286):
            L.poly([(x, 372), (x + 24, 372), (x + 24, 452), (x, 452)], WOOD_DARK[0])
    with ic.piece() as L:  # quay
        L.poly([(40, 362), (340, 362), (340, 392), (40, 392)], STONES[1])
        L.poly([(40, 362), (340, 362), (340, 372), (40, 372)], STONES[2])
    with ic.piece() as L:  # hall
        L.poly([(72, 226), (308, 226), (308, 362), (72, 362)], WOOD[1])
        for y in (256, 288, 320):
            L.line([(76, y), (304, y)], WOOD_DARK[1], 6)
    with ic.piece() as L:  # gate with the bow of a new ship
        L.poly([(126, 362), (126, 268), (190, 236), (254, 268), (254, 362)], WOOD_DARK[0])
        L.poly([(146, 296), (234, 296), (212, 362), (168, 362)], WOOD[2])
        L.line([(190, 290), (190, 362)], WOOD_DARK[1], 8)
    with ic.piece() as L:  # roof
        L.poly([(40, 240), (190, 96), (340, 240), (308, 254), (190, 142), (72, 254)], RED[1])
        L.poly([(40, 240), (190, 96), (190, 118), (54, 248)], RED[2])
    water(ic, 430, 24, 488)


def icon_pier(ic, rng):
    """Planks on posts running out over the water."""
    water(ic, 330, 24, 488)
    with ic.piece() as L:
        for x, y in ((92, 330), (214, 296), (326, 262)):
            L.poly([(x, y), (x + 26, y), (x + 26, y + 120), (x, y + 120)], WOOD_DARK[0])
        for x, y in ((222, 390), (340, 340), (432, 300)):
            L.poly([(x, y), (x + 26, y), (x + 26, y + 92), (x, y + 92)], WOOD_DARK[1])
    with ic.piece() as L:
        L.poly([(52, 316), (340, 222), (480, 290), (206, 414)], WOOD[1])
        for i in range(7):
            t = i / 7
            ax, ay = 52 + 288 * t, 316 - 94 * t
            bx, by = 206 + 274 * t, 414 - 124 * t
            L.poly([(ax, ay), (ax + 28, ay - 9), (bx + 26, by - 12), (bx, by)], WOOD[2])
        L.poly([(52, 316), (206, 414), (206, 430), (52, 332)], WOOD_DARK[1])
        L.poly([(206, 414), (480, 290), (480, 306), (206, 430)], WOOD_DARK[1])


gw.ICONS = [("harbour", icon_harbour), ("pier", icon_pier), ("build_boat_small", icon_build_boat_small), ("build_boat_large", icon_build_boat_large)]
gw.SEED = 20264001

if __name__ == "__main__":
    gw.main()
