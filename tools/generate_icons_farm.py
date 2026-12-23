"""Generates the icons of the 0.12 food chain (roadmap stage 32) in the style of
tools/generate_icons.py (stylized, faceted look, outlined, soft drop shadow):
items grain.png (Getreide), bread.png (Brot), fish.png (Fisch), venison.png (Jagdfleisch).
128x128 RGBA like the others.

Usage:  python -I tools/generate_icons_farm.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
The drawing helpers are imported from generate_icons.py (untouched); fixed seeds, reproducible output.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import dome, render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261212

WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70), (200, 152, 96)]
WOOD_DARK = [(48, 31, 18), (70, 45, 26), (94, 62, 36)]
GRAIN = [(150, 104, 30), (196, 146, 50), (230, 186, 84), (248, 220, 140)]
STALK = [(150, 120, 50), (196, 166, 84)]
CRUST = [(122, 66, 26), (164, 96, 40), (200, 132, 62), (230, 172, 100)]
CRUMB = (244, 222, 170)
FISH = [(52, 74, 96), (84, 112, 136), (130, 160, 180), (190, 212, 222)]
FISH_BELLY = (226, 232, 226)
MEAT = [(84, 24, 20), (128, 40, 30), (166, 62, 44), (196, 96, 70)]
BONE = [(214, 204, 180), (240, 232, 214)]


def ear(L, x, y, angle, length=120, tones=GRAIN):
    """One ear of grain: a stalk with kernels on both sides."""
    ca, sa = math.sin(angle), -math.cos(angle)
    L.line([(x, y), (x + ca * length * 1.2, y + sa * length * 1.2)], STALK[0], 9)
    for k in range(6):
        t = length * (0.55 + k * 0.12)
        cx, cy = x + ca * t, y + sa * t
        for side in (-1, 1):
            ox, oy = -sa * side * 13, ca * side * 13
            L.ellipse((cx + ox, cy + oy), 15, 9, tones[2 if side < 0 else 1], rot=angle + side * 0.5 - math.pi / 2, n=12)
    tx, ty = x + ca * length * 1.33, y + sa * length * 1.33
    L.ellipse((tx, ty), 12, 8, tones[3], rot=angle - math.pi / 2, n=12)


# ---------------------------------------------------------------- items
def icon_grain(ic, rng):
    """A bundle of three ears of grain, tied with a band."""
    with ic.piece() as L:
        for a in (-0.38, 0.0, 0.38):
            ear(L, 256 + a * 40, 430, a, 150)
    with ic.piece() as L:
        L.poly([(214, 350), (300, 350), (296, 376), (218, 376)], WOOD[2])


def icon_bread(ic, rng):
    """A round loaf with scored crust."""
    cx, cy = 256, 290
    out = [(cx + math.cos(a) * 190, cy + math.sin(a) * (118 if math.sin(a) < 0 else 90))
           for a in [2 * math.pi * k / 20 for k in range(20)]]
    with ic.piece() as L:
        L.tris(dome(out, (cx, cy), 150, rng, inner=0.6, shift=(-0.1, -0.2), z_jit=0.05), CRUST)
    with ic.piece(outline=0) as L:
        for k in range(3):
            x = cx - 90 + k * 90
            L.poly([(x - 40, cy - 40), (x - 10, cy - 70), (x + 40, cy - 40), (x + 10, cy - 14)], CRUMB)


def icon_fish(ic, rng):
    """A fish lying sideways, tail to the right."""
    with ic.piece() as L:
        body = [(90, 270), (150, 210), (250, 190), (340, 214), (392, 262), (340, 312), (250, 336), (150, 320)]
        L.tris(dome(body, (240, 262), 70, rng, inner=0.55, shift=(-0.1, -0.2), z_jit=0.05), FISH)
        L.poly([(170, 300), (250, 318), (330, 300), (250, 336), (150, 320)], FISH_BELLY)
    with ic.piece() as L:
        L.poly([(380, 262), (450, 196), (436, 262), (450, 328)], FISH[1])
        L.poly([(220, 196), (280, 150), (310, 204)], FISH[2])
    with ic.piece(outline=0) as L:
        L.circle((140, 250), 12, (250, 250, 240), n=12)
        L.circle((142, 250), 6, (20, 20, 24), n=10)


def icon_venison(ic, rng):
    """A leg of game meat with a bone end."""
    with ic.piece() as L:
        L.line([(330, 190), (420, 110)], BONE[0], 34)
        L.circle((428, 96), 26, BONE[1], n=14)
        L.circle((410, 82), 22, BONE[1], n=14)
    with ic.piece() as L:
        out = [(110, 330), (130, 250), (200, 190), (290, 170), (350, 200), (360, 260), (300, 340), (200, 380), (130, 378)]
        L.tris(dome(out, (230, 280), 120, rng, inner=0.55, shift=(-0.12, -0.18), z_jit=0.06), MEAT)
        L.line([(170, 300), (240, 250), (300, 230)], (226, 186, 150), 8)


# ---------------------------------------------------------------- buildings


ICONS = [
    ("grain", icon_grain),
    ("bread", icon_bread),
    ("fish", icon_fish),
    ("venison", icon_venison),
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
