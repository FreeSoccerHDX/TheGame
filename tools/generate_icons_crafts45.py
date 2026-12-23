"""Generates the 0.45 icons of the age Handwerk: cloth, cloth_vest, stone_hammer and iron_hammer, in the style of the other icons.

Usage:  python -I tools/generate_icons_crafts45.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from the other icon scripts; fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
import generate_icons_weapons as gw  # noqa: E402
from generate_icons import frame, handle, lash, unit, v2  # noqa: E402
from generate_icons_weapons import (  # noqa: E402
    IRON, WOOD,
)

CLOTH = [(96, 34, 40), (140, 52, 54), (176, 78, 72), (206, 112, 98)]
LINEN = [(150, 134, 104), (194, 178, 144), (226, 214, 184)]


def icon_cloth(ic, rng):
    """A roll of red cloth with its end laid out in front."""
    with ic.piece() as L:  # laid out end
        L.poly([(96, 330), (376, 330), (430, 432), (148, 432)], CLOTH[2])
        L.poly([(140, 412), (420, 412), (430, 432), (148, 432)], LINEN[2])
    with ic.piece() as L:  # roll
        L.poly([(96, 190), (376, 190), (376, 340), (96, 340)], CLOTH[1])
        L.poly([(96, 190), (376, 190), (376, 228), (96, 228)], CLOTH[3])
        L.poly([(96, 300), (376, 300), (376, 340), (96, 340)], CLOTH[0])
        L.line([(330, 192), (330, 338)], LINEN[2], 14)
    with ic.piece() as L:  # end of the roll
        L.circle((378, 265), 76, CLOTH[0], n=20)
        L.circle((378, 265), 56, CLOTH[2], n=18)
        L.circle((378, 265), 36, CLOTH[0], n=16)
        L.circle((378, 265), 20, WOOD[2], n=12)


def icon_cloth_vest(ic, rng):
    """A quilted red vest with a light hem."""
    body = [(116, 92), (196, 70), (256, 124), (316, 70), (396, 92), (428, 214), (384, 230), (392, 446), (120, 446), (128, 230), (84, 214)]
    with ic.piece() as L:
        L.poly(body, CLOTH[1])
        L.poly([(116, 92), (196, 70), (256, 124), (256, 446), (200, 446), (186, 250), (128, 230), (84, 214)], CLOTH[2])
        for k in range(5):  # quilting
            x = 160 + 48 * k
            L.line([(x, 150 if k in (1, 2, 3) else 120), (x, 440)], CLOTH[0], 7)
        for y in (200, 270, 340, 410):
            L.line([(130, y), (382, y)], CLOTH[0], 6)
        L.poly([(120, 424), (392, 424), (392, 448), (120, 448)], LINEN[2])
    with ic.piece() as L:  # collar and laces
        L.line([(190, 76), (256, 136), (322, 76)], LINEN[2], 20)
        for y in (190, 250, 310):
            L.line([(234, y), (278, y + 16)], LINEN[2], 11)


def hammer(ic, tones, edge, iron):
    butt, top = v2((118, 440)), v2((330, 190))
    u = unit(top - butt)
    p = v2((u[1], -u[0]))
    if p[0] > 0:
        p = -p
    handle(ic, tuple(butt), tuple(top + u * (34 if iron else 0)))
    f = frame(top - u * 10, u, p)

    def quad(L, a, b, c, d, tone):
        L.poly([f(*a)[:2], f(*b)[:2], f(*c)[:2], f(*d)[:2]], tone)
    w = 56 if iron else 72
    with ic.piece() as L:
        quad(L, (-124, w), (124, w), (124, -w), (-124, -w), tones[1])
        quad(L, (-124, w), (124, w), (124, w - 34), (-124, w - 34), tones[3])
        quad(L, (-124, -w + 30), (124, -w + 30), (124, -w), (-124, -w), tones[0])
        if iron:  # broad faces at both ends
            for s in (-1, 1):
                quad(L, (s * 100, w + 16), (s * 146, w + 16), (s * 146, -w - 16), (s * 100, -w - 16), tones[2])
        L.line([f(146 if iron else 124, w)[:2], f(146 if iron else 124, -w)[:2]], edge, 7)
    if not iron:
        lash(ic, f)


def icon_stone_hammer(ic, rng):
    hammer(ic, gi.STONE, gi.STONE_EDGE, False)


def icon_iron_hammer(ic, rng):
    hammer(ic, IRON, IRON[-1], True)


gw.ICONS = [("cloth", icon_cloth), ("cloth_vest", icon_cloth_vest),
            ("stone_hammer", icon_stone_hammer), ("iron_hammer", icon_iron_hammer)]
gw.SEED = 20264501

if __name__ == "__main__":
    gw.main()
