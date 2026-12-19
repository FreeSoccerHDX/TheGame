"""Generates the 0.46 icons of the drones (drone, drone_port) in the style of the other icons.

Usage:  python -I tools/generate_icons_drones46.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from the other icon scripts; fixed seed, reproducible output.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons_weapons as gw  # noqa: E402
from generate_icons_weapons import IRON, STONES, WOOD, WOOD_DARK  # noqa: E402

BRASS = [(120, 82, 30), (176, 128, 48), (222, 178, 84)]
COPPER = [(110, 52, 30), (164, 84, 50), (206, 122, 78)]
BRICK = [(92, 42, 30), (134, 66, 48), (164, 88, 64)]
GLOW = [(60, 150, 170), (120, 225, 240), (214, 250, 255)]


def oval(cx, cy, rx, ry, n=28):
    return [(cx + math.cos(math.tau * i / n) * rx, cy + math.sin(math.tau * i / n) * ry) for i in range(n)]


def drone(ic, cx, cy, s, crate):
    """A brass drone seen from the front; s = scale (1 = the whole icon)."""
    def p(x, y):
        return (cx + x * s, cy + y * s)

    with ic.piece() as L:  # back arms
        for side in (-1, 1):
            L.line([p(0, -20), p(side * 120, -70)], WOOD_DARK[0], int(18 * s))
            L.poly(oval(cx + side * 120 * s, cy - 92 * s, 74 * s, 10 * s), WOOD[1])
    if crate:
        with ic.piece() as L:
            L.line([p(-34, 70), p(-34, 120)], IRON[0], int(10 * s))
            L.line([p(34, 70), p(34, 120)], IRON[0], int(10 * s))
            L.poly([p(-62, 116), p(62, 116), p(62, 206), p(-62, 206)], WOOD[1])
            L.line([p(-62, 146), p(62, 146)], WOOD_DARK[1], int(10 * s))
            L.line([p(-62, 178), p(62, 178)], WOOD_DARK[1], int(10 * s))
    with ic.piece() as L:  # front arms with propellers
        for side in (-1, 1):
            L.line([p(side * 40, 0), p(side * 176, -24)], WOOD[1], int(22 * s))
            L.poly([p(side * 176 - 16, -50), p(side * 176 + 16, -50), p(side * 176 + 16, 2), p(side * 176 - 16, 2)], COPPER[1])
            L.poly(oval(cx + side * 176 * s, cy - 58 * s, 70 * s, 12 * s), WOOD[2])
    with ic.piece() as L:  # kettle
        L.poly(oval(cx, cy, 92 * s, 86 * s), BRASS[0])
        L.poly(oval(cx, cy - 4 * s, 84 * s, 76 * s), BRASS[1])
        L.poly(oval(cx - 24 * s, cy - 34 * s, 40 * s, 24 * s), BRASS[2])
        L.poly([p(-92, -8), p(92, -8), p(88, 18), p(-88, 18)], COPPER[1])
        L.poly([p(-30, -104), p(30, -104), p(36, -78), p(-36, -78)], IRON[1])
    with ic.piece() as L:  # eye
        L.poly(oval(cx, cy + 6 * s, 44 * s, 42 * s), IRON[0])
        L.poly(oval(cx, cy + 6 * s, 32 * s, 30 * s), GLOW[1])
        L.poly(oval(cx - 8 * s, cy - 4 * s, 12 * s, 10 * s), GLOW[2])


def icon_drone(ic, rng):
    drone(ic, 256, 226, 1.0, True)


def icon_drone_port(ic, rng):
    """A brick hall with a copper roof and a landing pad, a drone above it."""
    with ic.piece() as L:  # hall
        L.poly([(84, 300), (428, 300), (428, 430), (84, 430)], BRICK[1])
        L.poly([(84, 300), (428, 300), (428, 318), (84, 318)], BRICK[0])
    with ic.piece() as L:  # roof
        L.poly([(66, 306)] + [(256 + math.cos(math.pi - math.pi * i / 16) * 190, 306 - math.sin(math.pi * i / 16) * 64) for i in range(17)] + [(446, 306)], COPPER[1])
        L.poly([(96, 290), (160, 256), (256, 246), (256, 262), (170, 272)], COPPER[2])
    with ic.piece() as L:  # gate
        L.poly([(196, 340), (316, 340), (316, 430), (196, 430)], (34, 30, 30))
        L.line([(196, 340), (316, 340)], BRASS[2], 12)
    with ic.piece() as L:  # pad
        L.poly(oval(256, 446, 206, 36), STONES[0])
        L.poly(oval(256, 438, 190, 30), IRON[1])
        L.poly(oval(256, 438, 120, 18), GLOW[1])
        L.poly(oval(256, 438, 96, 13), IRON[1])
    drone(ic, 256, 148, 0.82, False)


gw.ICONS = [("drone", icon_drone), ("drone_port", icon_drone_port)]
gw.SEED = 20264605

if __name__ == "__main__":
    gw.main()
