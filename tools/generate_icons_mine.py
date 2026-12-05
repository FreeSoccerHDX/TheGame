"""Generates the icon of the mine (0.13) in the style of tools/generate_icons.py and
tools/generate_icons_farm.py (stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_mine.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  mine.png   a rock mound with a timber-framed tunnel portal, rails and a cart of stones
Fixed seed: the output is reproducible.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402  (helpers; its main() only runs as a script)
from generate_icons import dome, render  # noqa: E402
from generate_icons_farm import WOOD, WOOD_DARK, box  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261305

ROCK = [(70, 68, 64), (100, 97, 92), (132, 128, 120), (168, 164, 154)]
TUNNEL = (22, 18, 16)
IRON = [(52, 52, 56), (92, 92, 98)]
STONES = [(118, 116, 110), (150, 146, 138), (186, 182, 172)]
LAMP = (252, 204, 110)


def icon_mine(ic, rng):
    """A faceted rock mound, a dark tunnel mouth in a timber frame, rails and a cart with stones."""
    cx, cy = 256, 300
    out = []
    n = 16
    for k in range(n):
        a = math.pi + math.pi * k / (n - 1)  # upper half: left -> top -> right
        r = 1.0 + rng.uniform(-0.07, 0.07)
        out.append((cx + math.cos(a) * 225 * r, cy + math.sin(a) * 190 * r))
    out += [(cx + 230, cy + 120), (cx - 230, cy + 120)]
    with ic.piece() as L:
        L.tris(dome(out, (cx, cy - 20), 190, rng, inner=0.55, shift=(-0.1, -0.2), z_jit=0.18), ROCK)
    # tunnel mouth (arched) and its timber frame
    with ic.piece() as L:
        arch = [(196, 420), (196, 300)]
        for k in range(9):
            a = math.pi + math.pi * k / 8
            arch.append((256 + math.cos(a) * 60, 300 + math.sin(a) * 50))
        arch.append((316, 420))
        L.poly(arch, TUNNEL)
    with ic.piece() as L:
        L.poly([(180, 420), (180, 236), (204, 236), (204, 420)], WOOD[1])
        L.poly([(308, 420), (308, 236), (332, 236), (332, 420)], WOOD[2])
        L.poly([(164, 216), (348, 216), (348, 244), (164, 244)], WOOD[2])
        L.poly([(164, 244), (348, 244), (348, 252), (164, 252)], WOOD_DARK[1])
        L.circle((352, 300), 13, LAMP, n=12)
    # rails out of the tunnel
    with ic.piece() as L:
        L.poly([(226, 420), (236, 420), (200, 486), (184, 486)], IRON[1])
        L.poly([(276, 420), (286, 420), (328, 486), (312, 486)], IRON[1])
        for k, y in enumerate((436, 458, 480)):
            w = 52 + k * 14
            L.poly([(256 - w, y), (256 + w, y), (256 + w, y + 8), (256 - w, y + 8)], WOOD_DARK[2])
    # the cart with stones (right, in front)
    with ic.piece() as L:
        box(L, 330, 392, 120, 62, 28, -18, WOOD[2], WOOD[0], WOOD[3])
        L.poly([(330, 392), (450, 392), (450, 402), (330, 402)], IRON[0])
        for x in (350, 430):
            L.circle((x, 460), 16, IRON[0], n=12)
    with ic.piece() as L:
        for (x, y, r, t) in ((360, 382, 22, 1), (398, 376, 26, 2), (436, 384, 20, 0), (380, 366, 16, 2), (416, 362, 15, 1)):
            L.circle((x, y), r, STONES[t], n=7)
    # pickaxe leaning on the left post
    with ic.piece() as L:
        L.line([(96, 470), (150, 300)], WOOD[2], 12)
        L.line([(108, 290), (150, 300), (196, 330)], IRON[1], 14)


ICONS = [
    ("mine", icon_mine),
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
