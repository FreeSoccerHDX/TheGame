"""Generates the 0.45 icons of the age Handwerk: Ziegelei (brickworks), Weberei (weaving_mill), cloth, cloth_vest,
stone_hammer and iron_hammer, in the style of the other icons.

Usage:  python -I tools/generate_icons_crafts45.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from the other icon scripts; fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
import generate_icons_weapons as gw  # noqa: E402
from generate_icons import frame, handle, lash, unit, v2  # noqa: E402
from generate_icons_smelting import BRICK, smoke  # noqa: E402
from generate_icons_weapons import FIRE, IRON, STONES, WOOD, WOOD_DARK  # noqa: E402

CLOTH = [(96, 34, 40), (140, 52, 54), (176, 78, 72), (206, 112, 98)]
LINEN = [(150, 134, 104), (194, 178, 144), (226, 214, 184)]


def brick(L, x, y, w=56, h=26, d=12):
    L.poly([(x, y), (x + w, y), (x + w, y + h), (x, y + h)], BRICK[1])
    L.poly([(x, y), (x + d, y - d), (x + w + d, y - d), (x + w, y)], BRICK[2])
    L.poly([(x + w, y), (x + w + d, y - d), (x + w + d, y + h - d), (x + w, y + h)], BRICK[0])


def icon_brickworks(ic, rng):
    """A domed brick kiln with a glowing mouth, a drying roof beside it and a stack of bricks."""
    smoke(ic, 190, 92)
    with ic.piece() as L:  # chimney and kiln
        L.poly([(158, 110), (226, 110), (236, 200), (148, 200)], BRICK[0])
        L.poly([(60, 430), (60, 300), (96, 214), (192, 176), (288, 214), (324, 300), (324, 430)], BRICK[1])
        L.poly([(60, 430), (60, 300), (96, 214), (192, 176), (150, 240), (120, 320), (120, 430)], BRICK[2])
        for y in (270, 330, 388):
            L.line([(64, y), (320, y)], BRICK[0], 8)
    with ic.piece() as L:  # mouth
        L.poly([(140, 430), (140, 350), (192, 306), (244, 350), (244, 430)], (60, 30, 20))
        L.poly([(158, 430), (192, 332), (226, 430)], FIRE[1])
        L.poly([(176, 430), (192, 374), (210, 430)], FIRE[2])
    with ic.piece() as L:  # roof on posts
        for x in (350, 462):
            L.line([(x, 250), (x, 430)], WOOD_DARK[1], 20)
        L.poly([(306, 262), (496, 262), (458, 186), (330, 186)], WOOD[1])
        L.poly([(306, 262), (496, 262), (496, 280), (306, 280)], WOOD_DARK[1])
    with ic.piece() as L:  # bricks
        for x, y in ((330, 440), (400, 440), (364, 408), (330, 376), (400, 376)):
            brick(L, x, y)


def icon_weaving_mill(ic, rng):
    """A half-timbered house with a loom in front that carries red cloth."""
    with ic.piece() as L:  # wall
        L.poly([(90, 230), (422, 230), (422, 430), (90, 430)], LINEN[2])
        L.poly([(90, 230), (422, 230), (422, 262), (90, 262)], LINEN[1])
        for x in (98, 414):
            L.line([(x, 230), (x, 430)], WOOD_DARK[1], 20)
    with ic.piece() as L:  # roof
        L.poly([(52, 250), (460, 250), (376, 116), (136, 116)], WOOD[1])
        L.poly([(136, 116), (256, 116), (220, 250), (52, 250)], WOOD[2])
        L.poly([(52, 250), (460, 250), (460, 270), (52, 270)], WOOD_DARK[1])
    with ic.piece() as L:  # loom: cloth in a frame
        L.poly([(176, 292), (336, 292), (336, 452), (176, 452)], LINEN[2])
        for x in (196, 222, 248, 274, 300, 322):
            L.line([(x, 292), (x, 360)], LINEN[0], 5)
        L.poly([(180, 360), (332, 360), (332, 452), (180, 452)], CLOTH[1])
        L.poly([(180, 360), (332, 360), (332, 378), (180, 378)], CLOTH[3])
        L.line([(180, 412), (332, 412)], LINEN[2], 10)
    with ic.piece() as L:
        for x in (164, 348):
            L.line([(x, 280), (x, 470)], WOOD[2], 24)
        L.line([(146, 290), (366, 290)], WOOD[1], 24)
        L.line([(146, 456), (366, 456)], WOOD[1], 24)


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


gw.ICONS = [("brickworks", icon_brickworks), ("weaving_mill", icon_weaving_mill), ("cloth", icon_cloth), ("cloth_vest", icon_cloth_vest),
            ("stone_hammer", icon_stone_hammer), ("iron_hammer", icon_iron_hammer)]
gw.SEED = 20264501

if __name__ == "__main__":
    gw.main()
