"""Generates the food item icons of roadmap stage 19 (hunger and thirst) in the style of
tools/generate_icons.py (stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_food.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.

The drawing helpers (Pen, Icon, dome, render, palettes, ...) are imported from generate_icons.py,
which stays untouched; each icon uses its own fixed seed, so the output is reproducible.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402  (helpers; its main() only runs as a script)
from generate_icons import (  # noqa: E402
    BARK, TWIG, dome, leaf, render, resample, stroke_two_tone, unit, v2,
)

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261219

# ---------------------------------------------------------------- palettes (dark -> light)
APPLE = [(122, 26, 24), (168, 40, 32), (206, 66, 44), (232, 112, 68)]
APPLE_BLUSH = (240, 142, 84)
APPLE_HL = (255, 236, 214)
SEED_SHELL = [(92, 60, 36), (132, 92, 56), (170, 126, 80), (204, 164, 112)]
SEED_KERNEL = [(196, 162, 104), (226, 198, 142), (246, 228, 186)]
CONE = [(70, 44, 26), (104, 68, 40), (140, 96, 58), (172, 126, 78)]
MEAT = [(70, 22, 18), (104, 36, 26), (138, 56, 38), (168, 82, 56)]
MEAT_FAT = (222, 186, 150)
MEAT_SALT = (236, 226, 210)


# ---------------------------------------------------------------- icons
def icon_apple(ic, rng):
    """A round, slightly flattened apple with a dimple, a stalk and one leaf."""
    cx, cy = 256, 286
    out = []
    n = 18
    for k in range(n):
        a = 2 * math.pi * k / n - math.pi / 2
        r = 1.0 + rng.uniform(-0.025, 0.025)
        x = math.cos(a) * 178 * r
        y = math.sin(a) * 164 * r
        # dimple at the top, a little narrower at the bottom
        if y < 0:
            y *= 1.0 - 0.16 * math.exp(-(x / 60) ** 2)
        else:
            x *= 1.0 - 0.08 * (y / 164)
        out.append((cx + x, cy + y))
    with ic.piece() as L:
        L.tris(dome(out, (cx, cy), 170, rng, inner=0.6, shift=(-0.12, -0.14), z_jit=0.06), APPLE)
        # warm blush on the lit side and a crisp highlight
        L.poly([(150, 214), (176, 180), (214, 166), (196, 196), (170, 232)], APPLE_BLUSH)
        L.poly([(146, 262), (150, 238), (162, 224), (160, 250)], APPLE_HL)
    with ic.piece() as L:
        stroke_two_tone(L, resample([(258, 150), (262, 118), (276, 84)], 6), np.linspace(20, 13, 6), TWIG[0], TWIG[1])
    leaf(ic, (330, 92), 62, 32, math.atan2(-0.35, 1.0))


def icon_pine_nuts(ic, rng):
    """A small pine cone behind a few loose seeds (shelled kernels in front)."""
    # cone: rows of faceted scales, lying diagonally
    base, tip = v2((150, 330)), v2((330, 120))
    d = unit(tip - base)
    nrm = v2((d[1], -d[0]))
    length = float(np.linalg.norm(tip - base))
    with ic.piece() as L:
        rows = 6
        for r in range(rows):
            t0 = r / rows
            t1 = (r + 1) / rows
            w0 = 92 * math.sin(math.pi * (0.18 + 0.78 * t0)) + 18
            w1 = 92 * math.sin(math.pi * (0.18 + 0.78 * t1)) + 18
            c0 = base + d * (length * t0)
            c1 = base + d * (length * t1)
            for side in (-1, 0, 1):
                off = side * 0.55
                a = c0 + nrm * (w0 * off) - nrm * (w0 * 0.34)
                b = c0 + nrm * (w0 * off) + nrm * (w0 * 0.34)
                tipp = c1 + nrm * (w1 * off * 0.9) + d * 8
                mid = (a + b) / 2 - d * 18
                lit = 3 if side < 0 else 2 if side == 0 else 1
                L.poly([tuple(mid), tuple(a), tuple(tipp), tuple(b)], CONE[lit])
                L.poly([tuple(mid), tuple((a + b) / 2), tuple(b)], CONE[max(0, lit - 2)])
        stroke_two_tone(L, [tuple(base - d * 6), tuple(base - d * 40)], [20, 14], BARK[0], BARK[1])
    # loose seeds in front: dark shells and pale kernels
    seeds = [((300, 372), 40, 26, 0.5, True), ((376, 318), 38, 24, -0.4, False),
             ((214, 410), 36, 23, -0.2, False), ((392, 402), 40, 25, 0.25, True)]
    for (sx, sy), rx, ry, rot, kernel in seeds:
        pts = []
        for k in range(12):
            a = 2 * math.pi * k / 12
            x = math.cos(a) * rx
            y = math.sin(a) * ry * (0.75 if math.cos(a) > 0 else 1.0)  # teardrop: narrower towards one end
            ca, sa = math.cos(rot), math.sin(rot)
            pts.append((sx + x * ca - y * sa, sy + x * sa + y * ca))
        with ic.piece() as L:
            tones = SEED_KERNEL if kernel else SEED_SHELL[1:]
            L.tris(dome(pts, (sx, sy), ry * 1.4, rng, inner=0.55, z_jit=0.05), tones)


def icon_dried_meat(ic, rng):
    """Two overlapping strips of jerky with fat streaks and a pinch of salt."""
    def strip(points, widths, tones, streaks):
        left, right = gi.ribbon(points, widths)
        # wavy, torn edges
        left = [(x + rng.uniform(-5, 5), y + rng.uniform(-5, 5)) for x, y in left]
        right = [(x + rng.uniform(-5, 5), y + rng.uniform(-5, 5)) for x, y in right]
        with ic.piece() as L:
            L.poly(left + right[::-1], tones[1])
            lit = left if gi.side_lit(v2(points[-1]) - v2(points[0])) else right
            inner = [tuple(v2(p) * 0.5 + v2(q) * 0.5) for p, q in zip(points, lit)]
            L.poly(lit + inner[::-1], tones[2])
            shade = right if lit is left else left
            inner2 = [tuple(v2(p) * 0.35 + v2(q) * 0.65) for p, q in zip(points, shade)]
            L.poly(shade + inner2[::-1], tones[0])
            for i0, i1, off in streaks:
                a, b = v2(points[i0]), v2(points[i1])
                n = unit(b - a)
                n = v2((n[1], -n[0]))
                L.line([tuple(a + n * off), tuple((a + b) / 2 + n * (off + 6)), tuple(b + n * off)], MEAT_FAT, 7)
            for _ in range(7):
                k = int(rng.integers(1, len(points) - 1))
                p = v2(points[k]) + v2((rng.uniform(-14, 14), rng.uniform(-14, 14)))
                L.circle(tuple(p), rng.uniform(3, 5), MEAT_SALT, n=8)

    back = resample([(120, 226), (220, 196), (320, 214), (414, 180)], 7)
    strip(back, np.linspace(84, 70, 7), MEAT, [(1, 3, 8), (4, 6, -10)])
    front = resample([(102, 356), (196, 316), (300, 330), (408, 292)], 7)
    strip(front, np.linspace(96, 78, 7), MEAT, [(0, 2, -12), (3, 5, 10), (2, 4, 22)])


ICONS = [
    ("apple", icon_apple),
    ("pine_nuts", icon_pine_nuts),
    ("dried_meat", icon_dried_meat),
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
