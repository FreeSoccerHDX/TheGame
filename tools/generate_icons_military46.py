"""Generates the research icon of the late military (0.46) in the style of tools/generate_icons.py.

Usage:  python -I tools/generate_icons_military46.py [output_dir] [preview.png]
  tech_drone.png  a brass drone with four rotors and a blue eye
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20264621

IRON = [(34, 34, 40), (62, 62, 70), (96, 96, 106)]
BRASS = [(150, 112, 40), (214, 172, 80), (240, 206, 120)]
GLOW = [(70, 190, 230), (170, 244, 255)]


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
