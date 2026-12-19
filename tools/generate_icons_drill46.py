"""Generates the 0.46 icon of the Bohrturm (drill) in the style of the other icons.

Usage:  python -I tools/generate_icons_drill46.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from the other icon scripts; fixed seed, reproducible output.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons_weapons as gw  # noqa: E402
from generate_icons_weapons import IRON, STONES, WOOD, WOOD_DARK  # noqa: E402

BRASS = [(120, 82, 30), (176, 128, 48), (222, 178, 84)]


def icon_drill(ic, rng):
    """A timber derrick with a brass gear on the drill rod, rock at its foot."""
    with ic.piece() as L:  # back legs and braces
        for a, b in (((170, 420), (232, 96)), ((342, 420), (280, 96))):
            L.line([a, b], WOOD_DARK[0], 18)
    with ic.piece() as L:  # rod and screw
        L.line([(256, 70), (256, 440)], IRON[1], 20)
        for y in range(330, 440, 28):
            L.line([(214, y + 12), (298, y - 12)], IRON[2], 14)
    with ic.piece() as L:  # front legs, braces, crown
        for y, w in ((190, 58), (290, 90)):
            L.line([(256 - w, y), (256 + w, y)], WOOD[2], 16)
        L.line([(166, 290), (314, 190)], WOOD[1], 12)
        L.line([(96, 440), (218, 84)], WOOD[1], 30)
        L.line([(416, 440), (294, 84)], WOOD[1], 30)
        L.poly([(196, 64), (316, 64), (316, 100), (196, 100)], WOOD_DARK[1])
    with ic.piece() as L:  # gear
        cx, cy = 256, 244
        for i in range(10):
            t = math.tau * i / 10
            c, s = math.cos(t), math.sin(t)
            L.poly([(cx + c * 78 - s * 13, cy + s * 48 + c * 8), (cx + c * 78 + s * 13, cy + s * 48 - c * 8),
                    (cx + c * 50 + s * 13, cy + s * 30 - c * 8), (cx + c * 50 - s * 13, cy + s * 30 + c * 8)], BRASS[0])
        L.poly([(cx + math.cos(math.tau * i / 24) * 66, cy + math.sin(math.tau * i / 24) * 40) for i in range(24)], BRASS[1])
        L.poly([(cx + math.cos(math.tau * i / 24) * 50, cy - 4 + math.sin(math.tau * i / 24) * 28) for i in range(24)], BRASS[2])
        L.poly([(cx + math.cos(math.tau * i / 16) * 18, cy - 4 + math.sin(math.tau * i / 16) * 11) for i in range(16)], IRON[0])
    with ic.piece() as L:  # deck and rock
        L.poly([(70, 436), (442, 436), (442, 468), (70, 468)], WOOD_DARK[1])
        L.poly([(336, 452), (356, 396), (410, 380), (452, 414), (460, 468), (336, 468)], STONES[0])
        L.poly([(356, 396), (410, 380), (452, 414), (396, 426)], STONES[-1])


gw.ICONS = [("drill", icon_drill)]
gw.SEED = 20264601

if __name__ == "__main__":
    gw.main()
