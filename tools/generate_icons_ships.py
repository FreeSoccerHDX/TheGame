"""Generates the 0.40 icons of the ships: build_boat_small, build_boat_large.

Usage:  python -I tools/generate_icons_ships.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from generate_icons_weapons.py / generate_icons.py;
fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons_weapons as gw  # noqa: E402
from generate_icons_weapons import (  # noqa: E402
    WOOD, WOOD_DARK,
)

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


gw.ICONS = [("build_boat_small", icon_build_boat_small), ("build_boat_large", icon_build_boat_large)]
gw.SEED = 20264001

if __name__ == "__main__":
    gw.main()
