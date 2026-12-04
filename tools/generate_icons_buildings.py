"""Generates the icons of roadmap stages 21-22 (crafting stations, chest, cooked food) in the style
of tools/generate_icons.py (stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_buildings.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
Writes chest.png, workbench.png, campfire.png (build menu) and roasted_apple.png,
roasted_pine_nuts.png (items). 128x128 RGBA like the other icons.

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
    BARK, END_GRAIN, PLANK, PLANK_GRAIN, STONE, dome, render, resample, stroke_two_tone, v2,
)

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261221

WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70), (200, 152, 96)]
WOOD_DARK = [(52, 34, 20), (74, 48, 28), (96, 64, 38)]
IRON = [(46, 48, 54), (78, 82, 90), (128, 132, 140), (190, 194, 200)]
ROAST = [(78, 26, 14), (116, 44, 22), (156, 70, 34), (196, 112, 56)]
ROAST_GLAZE = (236, 170, 92)
ROAST_HL = (255, 226, 180)
NUT = [(88, 50, 22), (128, 78, 36), (168, 110, 56), (204, 150, 86)]
NUT_HL = (236, 196, 136)
FLAME = [(214, 70, 20), (240, 120, 28), (252, 176, 52), (255, 228, 140)]
STEAM = (226, 232, 236)


# ---------------------------------------------------------------- icons
def icon_chest(ic, rng):
    """A wooden chest with darker bands, a rounded lid and an iron lock."""
    x0, y0, w, h, depth = 96, 250, 290, 170, 150
    dx, dy = depth * 0.62, -depth * 0.42
    with ic.piece() as L:
        # body: front, side
        L.poly([(x0, y0), (x0 + w, y0), (x0 + w, y0 + h), (x0, y0 + h)], WOOD[2])
        L.poly([(x0 + w, y0), (x0 + w + dx, y0 + dy), (x0 + w + dx, y0 + h + dy), (x0 + w, y0 + h)], WOOD[1])
        for k in (1, 2):
            yy = y0 + h * k / 3
            L.line([(x0 + 6, yy), (x0 + w - 6, yy)], WOOD[0], 5)
    with ic.piece() as L:
        # rounded lid: front arc band and top
        arc_f = [(x0 - 6, y0 + 4), (x0 - 10, y0 - 40), (x0 - 4, y0 - 70), (x0 + 6, y0 - 82)]
        top_front = [(x0 + 6, y0 - 82), (x0 + w + 6, y0 - 82)]
        L.poly(arc_f + top_front[1:] + [(x0 + w + 6, y0 - 82), (x0 + w + 16, y0 - 70), (x0 + w + 22, y0 - 40), (x0 + w + 6, y0 + 4)], WOOD[3])
        L.poly([(x0 + 6, y0 - 82), (x0 + 6 + dx, y0 - 82 + dy), (x0 + w + 6 + dx, y0 - 82 + dy), (x0 + w + 6, y0 - 82)], WOOD[3])
        L.poly([(x0 + w + 6, y0 - 82), (x0 + w + 6 + dx, y0 - 82 + dy), (x0 + w + 22 + dx, y0 - 40 + dy),
                (x0 + w + 6 + dx, y0 + 4 + dy), (x0 + w + 6, y0 + 4), (x0 + w + 22, y0 - 40)], WOOD[1])
        L.line([(x0 - 2, y0 - 40), (x0 + w + 18, y0 - 40)], WOOD[2], 6)
    # dark bands
    for bx in (x0 + 64, x0 + w - 64):
        with ic.piece() as L:
            L.poly([(bx - 16, y0 - 84), (bx + 16, y0 - 84), (bx + 16, y0 + h), (bx - 16, y0 + h)], WOOD_DARK[1])
            L.poly([(bx - 16, y0 - 84), (bx - 16 + dx, y0 - 84 + dy), (bx + 16 + dx, y0 - 84 + dy), (bx + 16, y0 - 84)], WOOD_DARK[2])
            L.poly([(bx - 10, y0 - 70), (bx - 4, y0 - 70), (bx - 4, y0 + h - 8), (bx - 10, y0 + h - 8)], WOOD_DARK[2])
    # iron lock
    with ic.piece() as L:
        cx = x0 + w / 2
        L.poly([(cx - 26, y0 - 22), (cx + 26, y0 - 22), (cx + 26, y0 + 40), (cx - 26, y0 + 40)], IRON[1])
        L.poly([(cx - 26, y0 - 22), (cx + 26, y0 - 22), (cx + 20, y0 - 12), (cx - 20, y0 - 12)], IRON[3])
        L.circle((cx, y0 + 12), 8, IRON[0], n=12)
        L.poly([(cx - 3, y0 + 14), (cx + 3, y0 + 14), (cx + 3, y0 + 30), (cx - 3, y0 + 30)], IRON[0])


def icon_workbench(ic, rng):
    """A sturdy table with splayed legs, a plank and a hammer on top."""
    x0, y0, w, depth = 70, 230, 330, 130
    dx, dy = depth * 0.62, -depth * 0.42
    # legs (back ones first)
    for lx, back in ((x0 + w - 24 + dx * 0.8, True), (x0 + 22 + dx * 0.8, True), (x0 + 22, False), (x0 + w - 24, False)):
        ly = y0 + 34 + (dy * 0.8 if back else 0)
        with ic.piece() as L:
            L.poly([(lx - 15, ly), (lx + 15, ly), (lx + 19, ly + 170), (lx - 11, ly + 170)], WOOD_DARK[1] if back else WOOD[1])
            if not back:
                L.poly([(lx - 15, ly), (lx - 4, ly), (lx, ly + 170), (lx - 11, ly + 170)], WOOD[2])
    with ic.piece() as L:
        # stretcher
        L.poly([(x0 + 30, y0 + 140), (x0 + w - 30, y0 + 140), (x0 + w - 30, y0 + 158), (x0 + 30, y0 + 158)], WOOD[1])
    # top: thick slab
    with ic.piece() as L:
        L.poly([(x0, y0), (x0 + w, y0), (x0 + w, y0 + 36), (x0, y0 + 36)], PLANK[1])
        L.poly([(x0, y0), (x0 + dx, y0 + dy), (x0 + w + dx, y0 + dy), (x0 + w, y0)], PLANK[3])
        L.poly([(x0 + w, y0), (x0 + w + dx, y0 + dy), (x0 + w + dx, y0 + 36 + dy), (x0 + w, y0 + 36)], PLANK[0])
        for t in (0.33, 0.66):
            L.line([(x0 + dx * t + 8, y0 + dy * t), (x0 + w + dx * t - 8, y0 + dy * t)], PLANK_GRAIN, 4)
    # loose plank on top
    with ic.piece() as L:
        px, py = x0 + 40, y0 - 22
        L.poly([(px, py), (px + 170, py - 16), (px + 186, py - 30), (px + 16, py - 14)], PLANK[2])
        L.poly([(px, py), (px + 170, py - 16), (px + 170, py - 4), (px, py + 12)], PLANK[1])
    # hammer
    with ic.piece() as L:
        stroke_two_tone(L, resample([(x0 + 230, y0 - 6), (x0 + 330, y0 - 62)], 5), np.linspace(16, 13, 5), gi.HANDLE[0], gi.HANDLE[2])
    with ic.piece() as L:
        hx, hy = x0 + 330, y0 - 62
        L.poly([(hx - 30, hy - 30), (hx + 6, hy - 52), (hx + 30, hy - 12), (hx - 6, hy + 10)], IRON[1])
        L.poly([(hx - 30, hy - 30), (hx + 6, hy - 52), (hx + 12, hy - 42), (hx - 24, hy - 20)], IRON[3])


def icon_campfire(ic, rng):
    """A ring of stones, crossed logs and a tall flame."""
    cx, cy = 256, 360
    # back stones
    ring = []
    for k in range(9):
        a = 2 * math.pi * k / 9 + 0.2
        ring.append((cx + math.cos(a) * 170, cy + math.sin(a) * 62, math.sin(a)))
    for sx, sy, depth in sorted(ring, key=lambda r: r[2]):
        if depth > 0:
            continue
        r = 40 + rng.uniform(-4, 6)
        pts = [(sx + math.cos(a) * r * 1.15, sy + math.sin(a) * r * 0.75) for a in np.linspace(0, 2 * math.pi, 9, endpoint=False)]
        with ic.piece() as L:
            L.tris(dome(pts, (sx, sy), r, rng, inner=0.55, z_jit=0.1), STONE)
    # logs
    for (a, b) in (((150, 400), (360, 250)), ((362, 404), (160, 252)), ((256, 420), (256, 230))):
        with ic.piece() as L:
            stroke_two_tone(L, resample([a, b], 6), np.linspace(40, 34, 6), BARK[0], BARK[2])
            L.ellipse(a, 18, 14, END_GRAIN, rot=math.atan2(b[1] - a[1], b[0] - a[0]))
    # flame
    with ic.piece() as L:
        outer = [(176, 330), (168, 250), (206, 180), (222, 222), (246, 90), (282, 170), (304, 130), (334, 236), (338, 330)]
        L.poly(outer, FLAME[1])
        mid = [(206, 330), (204, 262), (232, 214), (250, 150), (274, 220), (300, 196), (308, 270), (306, 330)]
        L.poly(mid, FLAME[2])
        core = [(230, 332), (236, 276), (256, 226), (276, 272), (282, 332)]
        L.poly(core, FLAME[3])
    # front stones
    for sx, sy, depth in sorted(ring, key=lambda r: r[2]):
        if depth <= 0:
            continue
        r = 42 + rng.uniform(-4, 6)
        pts = [(sx + math.cos(a) * r * 1.15, sy + math.sin(a) * r * 0.75) for a in np.linspace(0, 2 * math.pi, 9, endpoint=False)]
        with ic.piece() as L:
            L.tris(dome(pts, (sx, sy), r, rng, inner=0.55, z_jit=0.1), STONE)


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
    ("chest", icon_chest),
    ("workbench", icon_workbench),
    ("campfire", icon_campfire),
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
