"""Generates the icon of the wonder "Weltenuhr" (0.46) in the style of tools/generate_icons_power46.py.

Usage:  python -I tools/generate_icons_wonder46.py [output_dir]
  wonder.png   a clock tower on round steps, three brass rings with a glowing core above it, a gear in front
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
SEED = 20264607

STONE = [(110, 108, 102), (146, 142, 132), (176, 172, 160)]
BRICK = [(120, 56, 40), (150, 74, 52), (176, 96, 70)]
BRASS = [(150, 112, 40), (214, 172, 80), (244, 212, 126)]
COPPER = [(132, 72, 44), (176, 102, 64), (206, 136, 92)]
IRON = [(40, 40, 46), (62, 62, 70), (90, 90, 100)]
DIAL = (238, 228, 196)
GLOW = [(60, 180, 224), (150, 240, 255), (232, 255, 255)]


def ring(L, c, rx, ry, tilt, width, color, n=40):
    pts = []
    for k in range(n + 1):
        a = math.tau * k / n
        x, y = math.cos(a) * rx, math.sin(a) * ry
        pts.append((c[0] + x * math.cos(tilt) - y * math.sin(tilt), c[1] + x * math.sin(tilt) + y * math.cos(tilt)))
    L.line(pts, color, width)


def icon_wonder(ic, rng):
    core = (256, 128)
    with ic.piece() as L:  # steps
        L.ellipse((256, 448), 206, 40, STONE[0], n=40)
        L.ellipse((256, 426), 178, 36, STONE[1], n=40)
        L.ellipse((256, 406), 148, 30, STONE[2], n=40)
    with ic.piece() as L:  # tower
        L.poly([(186, 404), (204, 236), (308, 236), (326, 404)], STONE[1])
        L.poly([(186, 404), (204, 236), (222, 236), (208, 404)], STONE[2])
        L.poly([(180, 408), (184, 384), (328, 384), (332, 408)], BRICK[1])
    with ic.piece() as L:  # balcony and claws
        L.poly([(188, 240), (188, 222), (324, 222), (324, 240)], BRASS[1])
        L.poly([(222, 222), (240, 196), (272, 196), (290, 222)], COPPER[1])
        L.line([(200, 222), (168, 176), (186, 132)], IRON[1], 11)
        L.line([(312, 222), (344, 176), (326, 132)], IRON[1], 11)
    with ic.piece() as L:  # rings behind, core, rings in front
        ring(L, core, 104, 104, 0, 15, BRASS[1])
        ring(L, core, 96, 30, 0.42, 12, COPPER[2])
        L.circle(core, 46, GLOW[0], n=32)
        L.circle(core, 35, GLOW[1], n=28)
        L.circle((core[0] - 10, core[1] - 10), 15, GLOW[2], n=20)
        ring(L, core, 100, 26, -0.25, 12, BRASS[2])
    with ic.piece() as L:  # clock
        c = (256, 308)
        L.circle(c, 54, BRASS[1], n=36)
        L.circle(c, 43, DIAL, n=36)
        for k in range(12):
            a = math.tau * k / 12
            L.line([(c[0] + math.cos(a) * 33, c[1] + math.sin(a) * 33), (c[0] + math.cos(a) * 39, c[1] + math.sin(a) * 39)], IRON[0], 5)
        L.line([c, (c[0] + 17, c[1] - 14)], IRON[0], 9)
        L.line([c, (c[0] - 9, c[1] - 32)], IRON[0], 7)
        L.circle(c, 7, COPPER[1], n=14)
    with ic.piece() as L:  # gear at the front
        cx, cy, r = 372, 396, 52
        for k in range(10):
            a = math.tau * k / 10
            co, s = math.cos(a), math.sin(a)
            L.poly([(cx + co * (r - 6) - s * 11, cy + s * (r - 6) + co * 11), (cx + co * (r + 16) - s * 8, cy + s * (r + 16) + co * 8),
                    (cx + co * (r + 16) + s * 8, cy + s * (r + 16) - co * 8), (cx + co * (r - 6) + s * 11, cy + s * (r - 6) - co * 11)], BRASS[1])
        L.circle((cx, cy), r, BRASS[1], n=32)
        L.circle((cx, cy), r - 16, STONE[0], n=32)
        for k in range(3):
            a = math.pi * k / 3 + 0.2
            L.line([(cx - math.cos(a) * 42, cy - math.sin(a) * 42), (cx + math.cos(a) * 42, cy + math.sin(a) * 42)], BRASS[2], 9)
        L.circle((cx, cy), 14, IRON[1], n=18)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    render(icon_wonder, SEED).save(OUT / "wonder.png")
    print(f"wonder.png -> {OUT}")


if __name__ == "__main__":
    main()
