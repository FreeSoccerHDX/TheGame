"""Generates the 0.46 icons of the late ages: gear, steel, coil, Mechanikwerkstatt, Hochofen, Fabrik and the techs of package A.

Usage:  python -I tools/generate_icons_industry46.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from the other icon scripts; fixed seed, reproducible output.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons_weapons as gw  # noqa: E402
from generate_icons_smelting import BRICK, smoke  # noqa: E402
from generate_icons_weapons import BRASS, FIRE, IRON, ROOF, STEEL, STONES, WOOD, WOOD_DARK  # noqa: E402

COPPER = [(120, 62, 40), (176, 98, 62), (218, 142, 98)]
GLOW = [(60, 150, 180), (110, 214, 236), (206, 248, 255)]
PLASTER = [(160, 142, 112), (204, 186, 152), (228, 214, 184)]


def gear(ic, c, r, teeth, tones, turn=0.0, hub=WOOD_DARK[0]):
    with ic.piece() as L:
        pts = []
        for k in range(teeth * 4):
            a = turn + math.tau * k / (teeth * 4)
            rr = r if k % 4 in (0, 1) else r * 0.8
            pts.append((c[0] + rr * math.cos(a), c[1] + rr * math.sin(a)))
        L.poly(pts, tones[0])
        L.poly([(c[0] + (x - c[0]) * 0.93 - r * 0.03, c[1] + (y - c[1]) * 0.93 - r * 0.04) for x, y in pts], tones[1])
        L.circle(c, r * 0.58, tones[0], n=28)
        L.circle((c[0] + r * 0.03, c[1] + r * 0.03), r * 0.5, tones[2], n=28)
    with ic.piece() as L:
        L.circle(c, r * 0.2, hub, n=16)


def ingot(ic, x, y, w, tones, d=40, h=62):
    with ic.piece() as L:
        L.poly([(x, y), (x + 22, y - h), (x + w - 22, y - h), (x + w, y)], tones[1])
        L.poly([(x + 22, y - h), (x + 22 + d, y - h - d), (x + w - 22 + d, y - h - d), (x + w - 22, y - h)], tones[-1])
        L.poly([(x + w, y), (x + w - 22, y - h), (x + w - 22 + d, y - h - d), (x + w + d, y - d)], tones[0])


def coil(ic, x, y, s=1.0, rings=5):
    """A copper coil with glowing turns on an iron foot; (x, y) = middle of the foot."""
    with ic.piece() as L:
        L.poly([(x - 90 * s, y), (x - 62 * s, y - 48 * s), (x + 62 * s, y - 48 * s), (x + 90 * s, y)], IRON[1])
        L.poly([(x - 62 * s, y - 48 * s), (x - 30 * s, y - 48 * s), (x - 48 * s, y), (x - 90 * s, y)], IRON[2])
    with ic.piece() as L:
        L.poly([(x - 34 * s, y - 48 * s), (x - 34 * s, y - 300 * s), (x + 34 * s, y - 300 * s), (x + 34 * s, y - 48 * s)], COPPER[1])
        L.poly([(x - 34 * s, y - 48 * s), (x - 34 * s, y - 300 * s), (x - 10 * s, y - 300 * s), (x - 10 * s, y - 48 * s)], COPPER[2])
    for i in range(rings):
        yy, rx = y - (76 + i * 48) * s, (96 - i * 9) * s
        with ic.piece() as L:
            L.ellipse((x, yy), rx, 21 * s, GLOW[0])
            L.ellipse((x - 4 * s, yy - 4 * s), rx * 0.9, 13 * s, GLOW[1])
            L.ellipse((x - rx * 0.3, yy - 7 * s), rx * 0.38, 5 * s, GLOW[2])
    with ic.piece() as L:
        L.circle((x, y - 338 * s), 46 * s, BRASS[1], n=26)
        L.circle((x - 12 * s, y - 350 * s), 20 * s, BRASS[2], n=18)


def wall(ic, x0, y0, x1, y1, tones, courses=True):
    with ic.piece() as L:
        L.poly([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], tones[1])
        L.poly([(x0, y0), (x1, y0), (x1, y0 + 22), (x0, y0 + 22)], tones[0])
        if courses:
            for y in range(int(y0) + 60, int(y1) - 10, 46):
                L.line([(x0 + 4, y), (x1 - 4, y)], tones[0], 6)


def icon_gear(ic, rng):
    gear(ic, (256, 256), 206, 10, BRASS, 0.12, IRON[0])


def icon_steel(ic, rng):
    ingot(ic, 60, 412, 200, STEEL)
    ingot(ic, 262, 412, 190, STEEL)
    ingot(ic, 150, 306, 210, STEEL)


def icon_coil(ic, rng):
    coil(ic, 256, 452, 1.1)


def icon_mechanics_workshop(ic, rng):
    wall(ic, 96, 250, 416, 440, PLASTER, False)
    with ic.piece() as L:
        for x in (108, 404):
            L.line([(x, 250), (x, 440)], WOOD_DARK[1], 24)
    with ic.piece() as L:
        L.poly([(50, 268), (256, 88), (462, 268), (424, 290), (256, 146), (88, 290)], ROOF[1])
        L.poly([(50, 268), (256, 88), (256, 116), (70, 280)], ROOF[2])
    with ic.piece() as L:
        L.poly([(210, 440), (210, 340), (302, 340), (302, 440)], WOOD_DARK[2])
        L.line([(256, 344), (256, 438)], WOOD_DARK[0], 8)
    gear(ic, (238, 250), 78, 9, BRASS, 0.1)
    gear(ic, (342, 298), 48, 7, STEEL, 0.5)


def icon_blast_furnace(ic, rng):
    smoke(ic, 268, 84)
    with ic.piece() as L:  # hoist
        L.line([(54, 430), (236, 150)], WOOD[1], 24)
        L.line([(120, 330), (120, 436)], WOOD_DARK[1], 20)
    with ic.piece() as L:  # skip
        L.poly([(92, 300), (150, 252), (184, 292), (128, 340)], IRON[1])
    with ic.piece() as L:  # stack
        L.poly([(170, 440), (222, 150), (346, 150), (398, 440)], BRICK[1])
        L.poly([(170, 440), (222, 150), (256, 150), (232, 440)], BRICK[2])
        for y, w in ((210, 73), (300, 89), (376, 103)):
            L.line([(284 - w, y), (284 + w, y)], IRON[1], 18)
    with ic.piece() as L:
        L.poly([(206, 156), (194, 112), (374, 112), (362, 156)], BRASS[1])
        L.poly([(206, 156), (194, 112), (240, 112), (246, 156)], BRASS[2])
    with ic.piece() as L:  # tap hole and the runner
        L.poly([(236, 440), (236, 372), (284, 336), (332, 372), (332, 440)], (58, 30, 22))
        L.poly([(254, 440), (284, 360), (314, 440)], FIRE[1])
        L.poly([(270, 440), (284, 396), (298, 440)], FIRE[2])
    with ic.piece() as L:
        L.poly([(262, 440), (306, 440), (350, 478), (270, 478)], FIRE[1])
    ingot(ic, 384, 470, 76, STEEL, 22, 34)


def icon_factory(ic, rng):
    smoke(ic, 384, 78)
    with ic.piece() as L:  # chimney
        L.poly([(352, 290), (362, 96), (410, 96), (420, 290)], BRICK[1])
        L.poly([(352, 290), (362, 96), (380, 96), (374, 290)], BRICK[2])
        L.line([(356, 104), (416, 104)], BRASS[1], 22)
    wall(ic, 58, 286, 454, 446, BRICK)
    for x in (58, 190, 322):  # saw-tooth roof
        with ic.piece() as L:
            L.poly([(x, 292), (x, 196), (x + 132, 292)], ROOF[1])
            L.poly([(x, 292), (x, 196), (x + 34, 222), (x + 34, 292)], GLOW[0])
    with ic.piece() as L:
        L.poly([(330, 446), (330, 344), (420, 344), (420, 446)], WOOD_DARK[2])
        L.line([(375, 348), (375, 444)], WOOD_DARK[0], 8)
    gear(ic, (170, 366), 84, 10, BRASS, 0.1)
    gear(ic, (272, 396), 44, 7, STEEL, 0.2)


def icon_tech_hoist(ic, rng):
    """Pulley, rope and a hanging block of stone."""
    with ic.piece() as L:
        L.line([(96, 452), (96, 84), (392, 84)], WOOD[1], 34)
        L.line([(100, 200), (214, 92)], WOOD[0], 24)
    with ic.piece() as L:
        L.line([(258, 156), (150, 452)], PLASTER[1], 14)
        L.line([(366, 156), (366, 320)], PLASTER[1], 14)
    gear(ic, (312, 150), 62, 24, BRASS)
    with ic.piece() as L:
        L.poly([(284, 452), (284, 330), (446, 330), (446, 452)], STONES[1])
        L.poly([(284, 330), (446, 330), (424, 300), (308, 300)], STONES[2])


def icon_tech_shaft(ic, rng):
    """A shaft with two wheels and a belt."""
    with ic.piece() as L:
        L.line([(40, 178), (472, 178)], STEEL[2], 34)
        L.line([(40, 170), (472, 170)], STEEL[3], 8)
    with ic.piece() as L:
        L.line([(110, 178), (200, 400)], WOOD_DARK[2], 26)
        L.line([(262, 178), (320, 372)], WOOD_DARK[2], 26)
    gear(ic, (186, 178), 92, 28, BRASS)
    gear(ic, (262, 392), 74, 28, COPPER)
    gear(ic, (398, 178), 66, 8, STEEL, 0.2)


def icon_tech_light(ic, rng):
    """A glass bulb with a glowing coil in a brass socket."""
    with ic.piece() as L:
        L.circle((256, 206), 150, GLOW[1], n=40)
        L.circle((232, 180), 112, GLOW[2], n=36)
        L.poly([(176, 320), (336, 320), (312, 376), (200, 376)], GLOW[1])
    with ic.piece() as L:
        L.line([(206, 330), (190, 230), (222, 180), (240, 250), (262, 180), (282, 250), (310, 190), (320, 240), (306, 330)], COPPER[1], 14)
    with ic.piece() as L:
        L.poly([(194, 372), (318, 372), (306, 456), (206, 456)], BRASS[1])
        for y in (394, 424):
            L.line([(200, y), (312, y)], BRASS[0], 10)


def icon_tech_tube(ic, rng):
    """Brass tubes with a capsule rushing through."""
    with ic.piece() as L:
        L.line([(60, 452), (60, 170), (110, 112), (452, 112)], BRASS[0], 92)
        L.line([(56, 452), (56, 168), (108, 106), (452, 106)], BRASS[1], 66)
        L.line([(44, 452), (44, 160), (104, 92), (452, 92)], BRASS[2], 14)
    with ic.piece() as L:
        for x in (232, 404):
            L.line([(x, 56), (x, 168)], IRON[1], 26)
    with ic.piece() as L:
        L.poly([(180, 250), (380, 250), (440, 310), (380, 370), (180, 370)], COPPER[1])
        L.poly([(180, 250), (380, 250), (404, 274), (180, 284)], COPPER[2])
        L.poly([(220, 290), (330, 290), (330, 340), (220, 340)], PLASTER[2])
    with ic.piece() as L:
        for y in (270, 310, 350):
            L.line([(112, y), (158, y)], GLOW[1], 12)


def icon_tech_selfrunner(ic, rng):
    """A big gear with a glowing heart."""
    gear(ic, (256, 256), 206, 12, STEEL, 0.1)
    with ic.piece() as L:
        L.circle((256, 256), 96, GLOW[0], n=32)
        L.circle((250, 248), 76, GLOW[1], n=30)
        L.poly([(278, 176), (206, 270), (250, 270), (232, 336), (308, 238), (262, 238)], GLOW[2])


def icon_tech_glowtool(ic, rng):
    """A pickaxe whose head glows."""
    with ic.piece() as L:
        L.line([(126, 456), (312, 148)], WOOD[1], 44)
        L.line([(116, 448), (300, 142)], WOOD[2], 12)
    with ic.piece() as L:
        L.poly([(96, 176), (190, 92), (312, 78), (420, 148), (470, 272), (388, 214), (300, 160), (204, 152)], GLOW[0])
        L.poly([(110, 166), (194, 104), (310, 92), (404, 152), (440, 222), (372, 178), (296, 136), (200, 136)], GLOW[1])
    with ic.piece() as L:
        L.poly([(262, 84), (338, 84), (350, 178), (272, 178)], BRASS[1])


gw.ICONS = [("gear", icon_gear), ("steel", icon_steel), ("coil", icon_coil), ("mechanics_workshop", icon_mechanics_workshop),
            ("blast_furnace", icon_blast_furnace), ("factory", icon_factory), ("tech_hoist", icon_tech_hoist), ("tech_shaft", icon_tech_shaft),
            ("tech_light", icon_tech_light), ("tech_tube", icon_tech_tube), ("tech_selfrunner", icon_tech_selfrunner), ("tech_glowtool", icon_tech_glowtool)]
gw.SEED = 20264601

if __name__ == "__main__":
    gw.main()
