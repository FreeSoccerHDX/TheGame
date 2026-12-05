"""Generates the building icons of defence (0.14) in the style of tools/generate_icons.py
(stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_defense.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  palisade.png    a row of sharpened stakes with a binding beam
  gate.png        two heavy posts with a lintel and a closed plank door
  watchtower.png  a log tower on four legs with a platform and a pointed roof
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
SEED = 20261434

TIP = (222, 182, 124)
BEAM = (92, 60, 36)
ROOF = [(110, 66, 40), (146, 92, 56), (178, 120, 74)]


def stake(L, x, top, bottom, w, color, light):
    """A vertical stake from bottom to top with a pointed tip (lit on the left)."""
    L.poly([(x - w, bottom), (x - w, top), (x, top - w * 1.5), (x + w, top), (x + w, bottom)], color)
    L.poly([(x - w, bottom), (x - w, top), (x, top - w * 1.5), (x - w * 0.2, top), (x - w * 0.2, bottom)], light)
    L.poly([(x - w, top), (x, top - w * 1.5), (x + w, top)], TIP)


def icon_palisade(ic, rng):
    with ic.piece() as L:
        for k in range(5):
            x = 112 + k * 72
            top = 150 + rng.uniform(-14, 14)
            dark = k % 2 == 1
            stake(L, x, top, 430, 32, WOOD_DARK[1] if dark else WOOD[1], WOOD_DARK[2] if dark else WOOD[2])
    with ic.piece() as L:
        L.poly([(70, 230), (444, 220), (444, 252), (70, 262)], BEAM)
        L.poly([(70, 350), (444, 342), (444, 374), (70, 382)], BEAM)


def icon_gate(ic, rng):
    with ic.piece() as L:
        for x in (88, 424):
            stake(L, x, 112, 448, 34, WOOD_DARK[1], WOOD_DARK[2])
    with ic.piece() as L:
        # roof over the lintel
        L.poly([(52, 150), (256, 84), (460, 150), (460, 172), (52, 172)], ROOF[1])
        L.poly([(52, 150), (256, 84), (256, 172), (52, 172)], ROOF[2])
        L.poly([(70, 172), (442, 172), (442, 200), (70, 200)], BEAM)
    with ic.piece() as L:
        # two door leaves of planks
        for k in range(6):
            x0 = 126 + k * 44
            c = WOOD[2] if k % 2 == 0 else WOOD[1]
            L.poly([(x0, 210), (x0 + 42, 210), (x0 + 42, 440), (x0, 440)], c)
        L.poly([(124, 258), (388, 258), (388, 282), (124, 282)], BEAM)
        L.poly([(124, 372), (388, 372), (388, 396), (124, 396)], BEAM)
        L.line([(254, 210), (254, 440)], WOOD_DARK[0], 6)


def icon_watchtower(ic, rng):
    deck = 236
    with ic.piece() as L:
        # legs and cross braces
        L.line([(150, 460), (178, deck)], WOOD_DARK[1], 26)
        L.line([(362, 460), (334, deck)], WOOD_DARK[1], 26)
        L.line([(160, 440), (340, 300)], BEAM, 12)
        L.line([(352, 440), (172, 300)], BEAM, 12)
        L.line([(164, 360), (348, 360)], BEAM, 12)
    with ic.piece() as L:
        # platform with a stake parapet
        L.poly([(120, deck), (392, deck), (392, deck + 24), (120, deck + 24)], BEAM)
        for k in range(7):
            x = 138 + k * 40
            c = WOOD[2] if k % 2 == 0 else WOOD[1]
            L.poly([(x - 16, deck), (x - 16, 170), (x, 156), (x + 16, 170), (x + 16, deck)], c)
    with ic.piece() as L:
        # corner posts and a pointed roof
        L.line([(134, 160), (134, 112)], WOOD_DARK[1], 10)
        L.line([(378, 160), (378, 112)], WOOD_DARK[1], 10)
        L.poly([(96, 118), (256, 30), (416, 118)], ROOF[1])
        L.poly([(96, 118), (256, 30), (256, 118)], ROOF[2])


ICONS = [
    ("palisade", icon_palisade),
    ("gate", icon_gate),
    ("watchtower", icon_watchtower),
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
