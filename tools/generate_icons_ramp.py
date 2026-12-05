"""Generates the 0.14 icon ramp.png ("Rampe", build menu tab "Wege") in the style of tools/generate_icons.py
(stylized, outlined, soft drop shadow): a rock cliff with a grassy plateau and a dug earth ramp leading up to it.
128x128 RGBA like the other icons.

Usage:  python -I tools/generate_icons_ramp.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
The drawing helpers are imported from generate_icons.py (untouched); fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261214

ROCK = [(88, 86, 84), (118, 114, 108), (150, 146, 138), (182, 178, 168)]
GRASS = [(70, 120, 52), (98, 152, 66), (132, 184, 86)]
EARTH = [(108, 74, 44), (142, 100, 60), (176, 132, 84)]
WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70)]


def icon_ramp(ic, rng):
    with ic.piece() as L:  # cliff body (front face and right side)
        L.poly([(250, 170), (440, 150), (440, 420), (250, 420)], ROCK[1])
        L.poly([(440, 150), (470, 175), (470, 430), (440, 420)], ROCK[0])
        for y in (230, 290, 350):  # rock layers
            L.line([(262, y + int(rng.integers(-6, 7))), (432, y + int(rng.integers(-6, 7)))], ROCK[0], 6)
        L.line([(300, 190), (290, 250)], ROCK[3], 6)
        L.line([(390, 260), (400, 330)], ROCK[2], 6)
    with ic.piece() as L:  # grassy plateau on top
        L.poly([(244, 172), (440, 150), (474, 176), (280, 196)], GRASS[1])
        L.poly([(244, 172), (280, 196), (280, 206), (244, 182)], GRASS[0])
        L.line([(262, 176), (430, 156)], GRASS[2], 6)
    with ic.piece() as L:  # the dug ramp: an earth wedge from the bottom left up to the plateau edge
        L.poly([(40, 420), (110, 440), (300, 205), (250, 182)], EARTH[1])
        L.poly([(110, 440), (300, 440), (300, 205)], EARTH[0])
        for k in range(1, 6):  # tread lines
            t = k / 6.0
            ax, ay = 40 + (250 - 40) * t, 420 + (182 - 420) * t
            bx, by = 110 + (300 - 110) * t, 440 + (205 - 440) * t
            L.line([(ax + 4, ay), (bx - 4, by)], EARTH[2], 6)
    with ic.piece() as L:  # two wooden support posts along the ramp's side
        for (x, y) in ((150, 330), (230, 240)):
            L.poly([(x - 9, y), (x + 9, y), (x + 9, y + 70), (x - 9, y + 70)], WOOD[1])
            L.poly([(x - 12, y - 8), (x + 12, y - 8), (x + 12, y + 4), (x - 12, y + 4)], WOOD[2])


ICONS = [
    ("ramp", icon_ramp),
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
