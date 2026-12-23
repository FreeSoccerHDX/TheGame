"""Generates the 0.46 icon of the drone in the style of the other icons.

Usage:  python -I tools/generate_icons_drones46.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from the other icon scripts; fixed seed, reproducible output.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons_weapons as gw  # noqa: E402
from generate_icons_weapons import (  # noqa: E402
    IRON, WOOD, WOOD_DARK,
)

BRASS = [(120, 82, 30), (176, 128, 48), (222, 178, 84)]
COPPER = [(110, 52, 30), (164, 84, 50), (206, 122, 78)]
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


gw.ICONS = [("drone", icon_drone), ]
gw.SEED = 20264605

if __name__ == "__main__":
    gw.main()
