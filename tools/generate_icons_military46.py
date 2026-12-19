"""Generates the icons of the late military (0.46) in the style of tools/generate_icons_steam.py.

Usage:  python -I tools/generate_icons_military46.py [output_dir] [preview.png]
  cannon_tower.png  a round stone tower with brass bands and a cannon
  tesla_tower.png   an iron lattice tower with windings, a brass ball and flashes
  tech_drone.png    a brass drone with four rotors and a blue eye
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20264621

STONE = [(110, 108, 102), (140, 138, 130), (168, 166, 158)]
IRON = [(34, 34, 40), (62, 62, 70), (96, 96, 106)]
BRASS = [(150, 112, 40), (214, 172, 80), (240, 206, 120)]
COPPER = [(132, 72, 44), (190, 110, 70), (214, 146, 102)]
GLOW = [(70, 190, 230), (170, 244, 255)]
WOOD = (92, 62, 38)


def icon_cannon(ic, rng):
    with ic.piece() as L:  # drum
        L.poly([(150, 470), (164, 250), (348, 250), (362, 470)], STONE[1])
        L.poly([(150, 470), (164, 250), (210, 250), (200, 470)], STONE[2])
        L.poly([(312, 250), (348, 250), (362, 470), (322, 470)], STONE[0])
    for y in (300, 384):
        with ic.piece() as L:
            L.poly([(152, y), (360, y), (361, y + 22), (151, y + 22)], BRASS[1])
            for x in (176, 226, 286, 336):
                L.circle((x, y + 11), 6, BRASS[0], n=10)
    with ic.piece() as L:
        L.poly([(224, 470), (224, 426), (256, 410), (288, 426), (288, 470)], WOOD)
    with ic.piece() as L:  # deck and battlements
        L.poly([(128, 250), (140, 208), (372, 208), (384, 250)], STONE[1])
        for x in (128, 204, 284, 346):
            L.poly([(x, 212), (x, 176), (x + 40, 176), (x + 40, 212)], STONE[2])
    with ic.piece() as L:  # cannon
        L.poly([(176, 190), (150, 118), (398, 44), (420, 96)], IRON[1])
        L.poly([(156, 132), (150, 118), (398, 44), (404, 60)], IRON[2])
        L.poly([(382, 42), (412, 34), (436, 98), (406, 108)], BRASS[1])
        L.circle((164, 156), 38, IRON[1], n=24)
        L.circle((230, 166), 30, BRASS[1], n=24)
        L.circle((230, 166), 13, IRON[0], n=16)


def flash(L, pts, w):
    for a, b in zip(pts, pts[1:]):
        L.line([a, b], GLOW[0], w + 10)
    for a, b in zip(pts, pts[1:]):
        L.line([a, b], GLOW[1], w)


def icon_tesla(ic, rng):
    with ic.piece() as L:
        L.poly([(120, 476), (132, 436), (380, 436), (392, 476)], STONE[1])
    with ic.piece() as L:  # lattice
        L.line([(158, 440), (228, 236)], IRON[1], 18)
        L.line([(354, 440), (284, 236)], IRON[1], 18)
        for y in (400, 340, 284):
            d = 98 - (440 - y) * 0.343
            L.line([(256 - d, y), (256 + d, y)], IRON[2], 10)
        L.line([(172, 400), (310, 340)], COPPER[1], 8)
        L.line([(320, 340), (212, 284)], COPPER[1], 8)
    with ic.piece() as L:  # head with windings
        L.poly([(200, 240), (212, 218), (300, 218), (312, 240)], BRASS[1])
        L.poly([(236, 220), (240, 106), (272, 106), (276, 220)], IRON[0])
        for k, y in enumerate((204, 182, 160)):
            L.ellipse((256, y), 44 - k * 4, 10, COPPER[1], n=24)
        for k, y in enumerate((138, 120)):
            L.ellipse((256, y), 38 - k * 6, 9, GLOW[1], n=24)
    with ic.piece() as L:
        L.circle((256, 76), 40, BRASS[1], n=30)
        L.circle((244, 64), 14, BRASS[2], n=16)
    with ic.piece() as L:
        flash(L, [(292, 84), (348, 64), (366, 108), (424, 92), (446, 150)], 9)
        flash(L, [(220, 84), (164, 98), (150, 60), (88, 96), (64, 160)], 9)


def icon_drone(ic, rng):
    for x, y in ((112, 168), (400, 168)):
        with ic.piece() as L:  # back rotors
            L.line([(256, 250), (x, y + 24)], IRON[1], 16)
            L.ellipse((x, y), 74, 18, IRON[2], n=28)
            L.circle((x, y + 10), 14, IRON[0], n=14)
    with ic.piece() as L:  # gun
        L.poly([(240, 320), (272, 320), (268, 432), (244, 432)], IRON[0])
        for y in (352, 378, 404):
            L.ellipse((256, y), 28, 8, GLOW[1], n=20)
    with ic.piece() as L:  # body
        L.ellipse((256, 264), 116, 80, BRASS[1], n=40)
        L.ellipse((236, 232), 66, 26, BRASS[2], n=28)
        L.poly([(144, 280), (368, 280), (362, 300), (150, 300)], BRASS[0])
    with ic.piece() as L:
        L.circle((256, 266), 38, IRON[0], n=28)
        L.circle((256, 266), 28, GLOW[0], n=24)
        L.circle((246, 256), 11, GLOW[1], n=14)
    for x, y in ((76, 300), (436, 300)):
        with ic.piece() as L:  # front rotors
            L.line([(256 + (x - 256) * 0.55, 286), (x, y + 24)], IRON[1], 18)
            L.ellipse((x, y), 72, 20, IRON[2], n=28)
            L.circle((x, y + 10), 16, IRON[0], n=14)


ICONS = [
    ("cannon_tower", icon_cannon),
    ("tesla_tower", icon_tesla),
    ("tech_drone", icon_drone),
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


if __name__ == "__main__":
    main()
