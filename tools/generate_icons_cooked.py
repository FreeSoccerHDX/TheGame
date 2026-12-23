"""Generates the icons of roadmap stage 22 (cooked food) in the style
of tools/generate_icons.py (stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_cooked.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
Writes roasted_apple.png and roasted_pine_nuts.png. 128x128 RGBA like the other icons.

The drawing helpers are imported from generate_icons.py and generate_icons_food.py (both stay
untouched); each icon uses its own fixed seed, so the output is reproducible.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import (  # noqa: E402
    dome, render, resample, stroke_two_tone, v2,
)

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261224

ROAST = [(78, 26, 14), (116, 44, 22), (156, 70, 34), (196, 112, 56)]
ROAST_GLAZE = (236, 170, 92)
ROAST_HL = (255, 226, 180)
NUT = [(88, 50, 22), (128, 78, 36), (168, 110, 56), (204, 150, 86)]
NUT_HL = (236, 196, 136)
STEAM = (226, 232, 236)


# ---------------------------------------------------------------- icons


def icon_roasted_apple(ic, rng):
    """A caramel-brown roasted apple with a split, glazed skin and a wisp of steam."""
    cx, cy = 256, 300
    out = []
    n = 18
    for k in range(n):
        a = 2 * math.pi * k / n - math.pi / 2
        r = 1.0 + rng.uniform(-0.03, 0.03)
        x = math.cos(a) * 170 * r
        y = math.sin(a) * 150 * r
        if y < 0:
            y *= 1.0 - 0.18 * math.exp(-(x / 60) ** 2)
        out.append((cx + x, cy + y))
    with ic.piece() as L:
        L.tris(dome(out, (cx, cy), 160, rng, inner=0.6, shift=(-0.12, -0.14), z_jit=0.06), ROAST)
        # burst skin showing the soft inside, glaze and highlight
        L.poly([(196, 250), (232, 236), (276, 246), (312, 236), (296, 268), (248, 276), (210, 270)], ROAST_GLAZE)
        L.poly([(150, 286), (156, 256), (170, 240), (166, 272)], ROAST_HL)
    with ic.piece() as L:
        stroke_two_tone(L, resample([(256, 176), (252, 140), (238, 110)], 5), np.linspace(18, 12, 5), gi.TWIG[0], gi.TWIG[1])
    with ic.piece(outline=0) as L:
        for ox in (-70, 40):
            pts = [(cx + ox + 16 * math.sin(t * 2.2), 150 - t * 34) for t in np.linspace(0, 3, 10)]
            L.line(pts, STEAM + (170,), 10)


def icon_roasted_pine_nuts(ic, rng):
    """A small heap of browned pine kernels with a few lighter toasted spots."""
    seeds = [((178, 330), 0.4), ((256, 340), -0.3), ((334, 326), 0.6), ((212, 268), -0.5), ((300, 266), 0.2),
             ((256, 210), 0.9), ((150, 390), -0.1), ((236, 400), 0.3), ((322, 398), -0.6), ((390, 372), 0.1)]
    for (sx, sy), rot in sorted(seeds, key=lambda s: s[0][1]):
        rx, ry = 52, 30
        pts = []
        for k in range(12):
            a = 2 * math.pi * k / 12
            x = math.cos(a) * rx
            y = math.sin(a) * ry * (0.7 if math.cos(a) > 0 else 1.0)
            ca, sa = math.cos(rot), math.sin(rot)
            pts.append((sx + x * ca - y * sa, sy + x * sa + y * ca))
        with ic.piece() as L:
            L.tris(dome(pts, (sx, sy), ry * 1.4, rng, inner=0.55, z_jit=0.05), NUT)
            d = v2((math.cos(rot), math.sin(rot)))
            p = v2((sx, sy)) - d * 14 + v2((-4, -8))
            L.ellipse(tuple(p), 10, 5, NUT_HL, rot=rot, n=10)


ICONS = [
    ("roasted_apple", icon_roasted_apple),
    ("roasted_pine_nuts", icon_roasted_pine_nuts),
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
