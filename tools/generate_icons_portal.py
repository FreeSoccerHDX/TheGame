"""Generates the 0.37 icon in the style of tools/generate_icons.py (stylized, outlined, soft drop shadow):
portal.png (Portal, build menu "Dorf"): a stone arch on a round step with a glowing blue gate. 128x128 RGBA.

Usage:  python -I tools/generate_icons_portal.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder. Fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261211

STONE = [(92, 90, 86), (138, 135, 128), (176, 172, 164)]
GLOW = [(70, 96, 210), (110, 150, 245), (200, 225, 255)]


def icon_portal(ic, rng):
    cx, ground = 256, 440
    with ic.piece() as L:  # round step
        L.ellipse((cx, ground), 200, 44, STONE[0])
        L.ellipse((cx, ground - 14), 170, 34, STONE[1])
    with ic.piece() as L:  # glowing gate
        L.poly([(cx - 92, ground - 20), (cx + 92, ground - 20), (cx + 92, 140), (cx - 92, 140)], GLOW[1])
        L.ellipse((cx, 250), 60, 100, GLOW[2])
        L.ellipse((cx, 250), 30, 60, (240, 248, 255))
    with ic.piece() as L:  # left pillar
        L.poly([(cx - 150, ground - 16), (cx - 92, ground - 16), (cx - 92, 110), (cx - 150, 110)], STONE[1])
        L.line([(cx - 136, ground - 30), (cx - 136, 130)], STONE[2], 8)
        L.poly([(cx - 128, 240), (cx - 114, 240), (cx - 114, 290), (cx - 128, 290)], GLOW[2])
    with ic.piece() as L:  # right pillar
        L.poly([(cx + 92, ground - 16), (cx + 150, ground - 16), (cx + 150, 110), (cx + 92, 110)], STONE[0])
        L.poly([(cx + 114, 240), (cx + 128, 240), (cx + 128, 290), (cx + 114, 290)], GLOW[2])
    with ic.piece() as L:  # lintel and keystone
        L.poly([(cx - 180, 70), (cx + 180, 70), (cx + 180, 120), (cx - 180, 120)], STONE[1])
        L.line([(cx - 170, 80), (cx + 170, 80)], STONE[2], 8)
        L.poly([(cx - 30, 56), (cx + 30, 56), (cx + 24, 130), (cx - 24, 130)], STONE[0])


ICONS = [("portal", icon_portal)]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    rendered = []
    for i, (name, fn) in enumerate(ICONS):
        im = render(fn, SEED + i)
        im.save(OUT / f"{name}.png", optimize=True)
        rendered.append((name, im))
        print("wrote", name)
    if PREVIEW is not None:
        PREVIEW.parent.mkdir(parents=True, exist_ok=True)
        gi.contact_sheet(rendered).save(PREVIEW, optimize=True)


if __name__ == "__main__":
    main()
