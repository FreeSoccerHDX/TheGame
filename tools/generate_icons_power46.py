"""Generates the icon of the power warning (0.46) in the style of tools/generate_icons.py.

Usage:  python -I tools/generate_icons_power46.py [output_dir] [preview.png]
  no_power.png  the sign over a building without power: a red disc with a struck-through flash
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20264601

RED = [(140, 26, 22), (206, 52, 42)]
FLASH = [(250, 196, 40), (255, 236, 140)]


def icon_no_power(ic, rng):
    with ic.piece() as L:
        L.circle((256, 256), 206, RED[0], n=48)
        L.circle((256, 256), 180, (34, 30, 32), n=48)
    with ic.piece() as L:
        L.poly([(288, 104), (166, 276), (244, 276), (214, 410), (346, 224), (266, 224)], FLASH[0])
        L.poly([(280, 128), (190, 262), (226, 262)], FLASH[1])
    with ic.piece() as L:
        L.line([(124, 124), (388, 388)], RED[1], 40)


ICONS = [
    ("no_power", icon_no_power),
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
