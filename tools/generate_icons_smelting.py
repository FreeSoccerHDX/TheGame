"""Generates the 0.39 building icons Schmelze (smelter) and Köhlerei (charcoal_kiln) in the style of the other icons.

Usage:  python -I tools/generate_icons_smelting.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from generate_icons_weapons.py / generate_icons.py;
fixed seed, reproducible output.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons_weapons as gw  # noqa: E402
from generate_icons_weapons import FIRE, IRON, STONES, WOOD, WOOD_DARK  # noqa: E402

BRICK = [(112, 58, 42), (152, 82, 58), (188, 112, 82)]
EARTH = [(70, 50, 34), (100, 74, 50), (130, 100, 70)]
GRASS = [(70, 92, 44), (98, 124, 60)]
SMOKE = (206, 208, 214)


def smoke(ic, x, y):
    for dx, dy, r in ((0, 0, 24), (24, -38, 32), (62, -70, 26)):
        with ic.piece() as L:
            L.circle((x + dx, y + dy), r, SMOKE, n=12)


def bars(ic, x, y):
    for dx, dy in ((0, 0), (74, 0), (37, -34)):
        with ic.piece() as L:
            L.poly([(x + dx, y + dy), (x + dx + 68, y + dy), (x + dx + 56, y + dy - 30), (x + dx + 12, y + dy - 30)], IRON[2])
            L.poly([(x + dx + 12, y + dy - 30), (x + dx + 56, y + dy - 30), (x + dx + 50, y + dy - 38), (x + dx + 18, y + dy - 38)], IRON[3])


def icon_smelter(ic, rng):
    """Stone hall with a red roof, a tall brick shaft with a glowing mouth and smoke, iron bars in front."""
    smoke(ic, 352, 96)
    with ic.piece() as L:  # shaft
        L.poly([(306, 120), (398, 120), (436, 430), (268, 430)], BRICK[1])
        L.poly([(306, 120), (340, 120), (320, 430), (268, 430)], BRICK[2])
        for y in (180, 250, 320):
            w = 46 + (y - 120) * 0.12
            L.line([(352 - w, y), (352 + w, y)], IRON[1], 12)
    with ic.piece() as L:  # rim
        L.poly([(294, 104), (410, 104), (410, 130), (294, 130)], STONES[0])
    with ic.piece() as L:  # hall
        L.poly([(70, 250), (290, 250), (290, 430), (70, 430)], STONES[1])
        for x, y in ((84, 290), (226, 280), (96, 350), (236, 360), (82, 404)):
            L.poly([(x, y), (x + 40, y), (x + 40, y + 18), (x, y + 18)], STONES[2])
    with ic.piece() as L:  # door
        L.poly([(146, 310), (216, 310), (216, 430), (146, 430)], WOOD_DARK[1])
        L.poly([(156, 322), (206, 322), (206, 430), (156, 430)], WOOD[2])
    with ic.piece() as L:  # roof
        L.poly([(44, 262), (310, 262), (262, 160), (92, 160)], BRICK[1])
        L.poly([(44, 262), (310, 262), (310, 278), (44, 278)], BRICK[0])
    with ic.piece() as L:  # glowing mouth
        L.poly([(312, 430), (312, 376), (352, 344), (392, 376), (392, 430)], (60, 30, 20))
        L.poly([(324, 430), (352, 360), (380, 430)], FIRE[1])
        L.poly([(338, 430), (352, 390), (366, 430)], FIRE[2])
    bars(ic, 300, 470)


def icon_charcoal_kiln(ic, rng):
    """An earth mound with a wooden door, smoke from the top, logs on the left and charcoal on the right."""
    smoke(ic, 262, 116)

    def dome(k):
        return 256 + 190 * math.cos(math.pi * k / 14), 420 - 270 * math.sin(math.pi * k / 14)
    with ic.piece() as L:
        L.poly([dome(k) for k in range(15)], EARTH[1])
        L.poly([(256, 420)] + [dome(k) for k in range(7, 15)], EARTH[2])
        for x, y in ((130, 320), (350, 270), (200, 220), (374, 350)):
            L.poly([(x, y), (x + 46, y - 8), (x + 54, y + 14), (x + 6, y + 20)], EARTH[0])
    with ic.piece() as L:  # smoke hole
        L.poly([(222, 140), (290, 140), (300, 172), (212, 172)], STONES[0])
    with ic.piece() as L:  # grass at the foot
        L.poly([(60, 430), (84, 384), (112, 430)], GRASS[1])
        L.poly([(400, 430), (430, 386), (454, 430)], GRASS[0])
    with ic.piece() as L:  # door with a glow behind it
        L.poly([(194, 296), (318, 296), (318, 430), (194, 430)], WOOD_DARK[1])
        L.poly([(210, 314), (302, 314), (302, 430), (210, 430)], FIRE[0])
        L.poly([(210, 314), (270, 314), (270, 430), (210, 430)], WOOD[2])
        L.line([(212, 350), (268, 350)], IRON[1], 8)
    for x, y in ((70, 440), (128, 440), (99, 392)):  # log ends
        with ic.piece() as L:
            L.circle((x, y), 28, WOOD[0], n=12)
            L.circle((x, y), 20, WOOD[3], n=12)
            L.circle((x, y), 9, WOOD[2], n=10)
    for x, y, r in ((372, 444, 26), (420, 448, 24), (396, 408, 24)):  # charcoal
        with ic.piece() as L:
            L.circle((x, y), r, (44, 44, 50), n=6)
            L.poly([(x - r * 0.5, y - r * 0.2), (x, y - r * 0.7), (x + r * 0.3, y - r * 0.2)], (92, 94, 104))


gw.ICONS = [("smelter", icon_smelter), ("charcoal_kiln", icon_charcoal_kiln)]
gw.SEED = 20263901

if __name__ == "__main__":
    gw.main()
