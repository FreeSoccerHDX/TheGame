"""Generates the icon of the steam engine (0.16) in the style of tools/generate_icons.py and
tools/generate_icons_sawmill.py (stylized, flat low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_steam.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  steam_engine.png   a green boiler on a brick firebox with a glowing door, a chimney with smoke, a flywheel
Fixed seed: the output is reproducible.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402  (helpers; its main() only runs as a script)
from generate_icons import render  # noqa: E402
from generate_icons_farm import box  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261601

BOILER = [(40, 70, 58), (58, 100, 82), (84, 132, 108)]
BRICK = [(120, 56, 40), (150, 74, 52), (176, 96, 70)]
IRON = [(40, 40, 46), (62, 62, 70), (90, 90, 100)]
BRASS = [(170, 130, 50), (214, 172, 80)]
FIRE = [(250, 140, 40), (255, 210, 90)]
SMOKE = [(190, 192, 198), (220, 222, 228)]
STONE = [(110, 108, 102), (140, 138, 130), (168, 166, 158)]


def icon_steam(ic, rng):
    """Stone base, brick firebox with fire, boiler, chimney with smoke, flywheel."""
    # smoke puffs
    with ic.piece() as L:
        for k, (x, y, r) in enumerate([(330, 120, 30), (360, 82, 38), (400, 48, 44)]):
            L.circle((x, y), r, SMOKE[k % 2], n=20)
    # chimney
    with ic.piece() as L:
        L.poly([(300, 340), (300, 150), (346, 150), (346, 340)], IRON[1])
        L.poly([(290, 150), (290, 132), (356, 132), (356, 150)], IRON[0])
    # stone base
    with ic.piece() as L:
        box(L, 60, 400, 380, 44, 40, -24, STONE[1], STONE[0], STONE[2])
    # firebox
    with ic.piece() as L:
        box(L, 70, 270, 130, 130, 30, -18, BRICK[1], BRICK[0], BRICK[2])
        for k in range(1, 4):
            L.line([(72, 270 + k * 32), (198, 270 + k * 32)], BRICK[0], 4)
    with ic.piece() as L:
        L.poly([(100, 330), (170, 330), (170, 384), (100, 384)], FIRE[0])
        L.poly([(112, 352), (158, 352), (158, 384), (112, 384)], FIRE[1])
    # boiler (side view: a long rounded body)
    with ic.piece() as L:
        L.poly([(190, 250), (400, 250), (400, 360), (190, 360)], BOILER[1])
        L.ellipse((400, 305), 26, 55, BOILER[2], n=24)
        L.poly([(190, 250), (400, 250), (400, 268), (190, 268)], BOILER[2])
        for x in (240, 300, 360):
            L.line([(x, 252), (x, 358)], BOILER[0], 6)
    with ic.piece() as L:
        L.poly([(250, 250), (250, 216), (290, 216), (290, 250)], BRASS[1])
        L.ellipse((270, 216), 20, 8, BRASS[0], n=16)
    # flywheel
    cx, cy, r = 400, 360, 78
    with ic.piece() as L:
        L.circle((cx, cy), r, IRON[1], n=36)
        L.circle((cx, cy), r - 16, IRON[2], n=36)
        for k in range(6):
            a = math.pi * k / 3
            L.line([(cx, cy), (cx + math.cos(a) * (r - 10), cy + math.sin(a) * (r - 10))], IRON[0], 10)
        L.circle((cx, cy), 16, BRASS[1], n=14)


ICONS = [
    ("steam_engine", icon_steam),
]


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
    print("done ->", OUT, "" if PREVIEW is None else f"and {PREVIEW}")


if __name__ == "__main__":
    main()
