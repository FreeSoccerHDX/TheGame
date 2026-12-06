"""Generates the building icon of the 0.30 military in the style of tools/generate_icons.py
(stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_military.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  archery_range.png   a straw target with red and white rings on a wooden stand, an arrow in it, a bow beside
  stable.png          (0.33) a timber stable with a sloped roof, a horse head over the half door, a horseshoe
Fixed seed: the output is reproducible.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402  (helpers; its main() only runs as a script)
from generate_icons import render  # noqa: E402
from generate_icons_farm import WOOD, WOOD_DARK  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20262101

STRAW = (222, 186, 98)
RED = (196, 48, 38)
WHITE = (238, 232, 218)
STRING = (240, 236, 224)
FLETCH = (240, 240, 236)


def icon_archery_range(ic, rng):
    with ic.piece() as L:
        # stand: two legs and a cross beam
        L.line([(170, 460), (214, 250)], WOOD_DARK[1], 22)
        L.line([(330, 460), (290, 250)], WOOD_DARK[1], 22)
        L.line([(186, 400), (318, 400)], WOOD[1], 14)
    with ic.piece() as L:
        # straw target with rings
        c = (252, 236)
        L.circle(c, 150, STRAW)
        L.circle(c, 116, RED)
        L.circle(c, 80, WHITE)
        L.circle(c, 44, RED)
    with ic.piece() as L:
        # an arrow stuck near the centre, coming from the right
        L.line([(266, 228), (430, 150)], WOOD[2], 10)
        L.poly([(424, 140), (466, 116), (452, 158)], FLETCH)
        L.poly([(410, 148), (446, 128), (438, 166)], FLETCH)
    with ic.piece() as L:
        # a bow leaning on the left
        L.line([(88, 110), (62, 270), (88, 430)], WOOD[1], 16)
        L.line([(90, 114), (90, 426)], STRING, 4)


ROOF = (122, 72, 50)
COAT = (126, 80, 46)
MANE = (40, 30, 24)
IRON = (150, 156, 164)


def icon_stable(ic, rng):
    # 0.33 military: the Stall
    with ic.piece() as L:
        # walls and the dark opening
        L.poly([(90, 250), (420, 250), (420, 450), (90, 450)], WOOD[1])
        L.poly([(170, 290), (340, 290), (340, 450), (170, 450)], WOOD_DARK[2])
    with ic.piece() as L:
        # sloped roof
        L.poly([(60, 262), (452, 262), (400, 140), (110, 140)], ROOF)
    with ic.piece() as L:
        # horse head looking out over the half door
        L.poly([(220, 360), (300, 360), (300, 250), (262, 220), (210, 300)], COAT)
        L.poly([(212, 300), (262, 220), (250, 210), (196, 296)], MANE)
        L.poly([(262, 222), (276, 190), (288, 228)], COAT)
        L.circle((272, 262), 9, MANE)
    with ic.piece() as L:
        # half door
        L.poly([(170, 360), (340, 360), (340, 450), (170, 450)], WOOD[2])
        L.line([(170, 405), (340, 405)], WOOD_DARK[1], 8)
    with ic.piece() as L:
        # horseshoe on the right
        L.line([(380, 470), (370, 400), (400, 360), (440, 360), (470, 400), (460, 470)], IRON, 22)


ICONS = [
    ("archery_range", icon_archery_range),
    ("stable", icon_stable),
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
