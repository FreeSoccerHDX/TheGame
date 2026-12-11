"""Generates the building icon of the 0.37 Kriegsakademie in the style of tools/generate_icons.py
(stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_waracademy.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  war_academy.png   a stone hall with a slate gable roof and a tower with a red banner, crossed swords over an
                    open book in front
Fixed seed: the output is reproducible.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402  (helpers; its main() only runs as a script)
from generate_icons import render, STONE  # noqa: E402
from generate_icons_farm import WOOD, WOOD_DARK  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20263701

SLATE = (66, 74, 92)
SLATE_LIGHT = (92, 102, 124)
RED = (190, 40, 34)
GOLD = (232, 186, 72)
STEEL = (204, 210, 220)
STEEL_DARK = (140, 148, 160)
PAPER = (240, 230, 200)
PAPER_DARK = (206, 192, 156)


def icon_war_academy(ic, rng):
    with ic.piece() as L:
        # hall walls with a dark door and two windows
        L.poly([(170, 230), (440, 230), (440, 400), (170, 400)], STONE[2])
        L.poly([(275, 290), (335, 290), (335, 400), (275, 400)], WOOD_DARK[1])
        L.circle((305, 290), 30, WOOD_DARK[1])
        L.poly([(200, 270), (232, 270), (232, 320), (200, 320)], GOLD)
        L.poly([(378, 270), (410, 270), (410, 320), (378, 320)], GOLD)
    with ic.piece() as L:
        # slate gable roof
        L.poly([(150, 240), (460, 240), (305, 120)], SLATE)
        L.poly([(305, 120), (460, 240), (420, 240), (305, 150)], SLATE_LIGHT)
    with ic.piece() as L:
        # square tower with battlements on the left
        L.poly([(70, 150), (170, 150), (170, 400), (70, 400)], STONE[1])
        for x in (70, 106, 142):
            L.poly([(x, 120), (x + 28, 120), (x + 28, 152), (x, 152)], STONE[1])
        L.poly([(112, 220), (128, 220), (128, 262), (112, 262)], WOOD_DARK[2])
    with ic.piece() as L:
        # banner on a pole above the tower
        L.line([(120, 120), (120, 40)], WOOD_DARK[1], 8)
        L.poly([(124, 44), (196, 54), (184, 74), (196, 94), (124, 96)], RED)
        L.circle((152, 70), 9, GOLD)
    with ic.piece() as L:
        # open book in front
        L.poly([(150, 470), (256, 440), (256, 380), (150, 404)], PAPER)
        L.poly([(256, 440), (362, 470), (362, 404), (256, 380)], PAPER_DARK)
        L.line([(170, 418), (236, 400)], WOOD[2], 4)
        L.line([(276, 400), (342, 418)], WOOD[2], 4)
    with ic.piece() as L:
        # crossed swords over the book
        L.line([(360, 350), (470, 470)], STEEL, 14)
        L.line([(470, 350), (360, 470)], STEEL_DARK, 14)
        L.line([(372, 446), (404, 420)], GOLD, 12)
        L.line([(458, 446), (426, 420)], GOLD, 12)


ICONS = [
    ("war_academy", icon_war_academy),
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
