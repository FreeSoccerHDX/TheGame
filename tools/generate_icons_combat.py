"""Generates the item icons of combat (0.14) in the style of tools/generate_icons.py
(stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_combat.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  wood_club.png    a heavy hardwood club with a knotted head
  stone_spear.png  a long shaft with a lashed flint point
  spear.png        a hunting spear with a fur-wrapped grip and a broad point
  hide.png         a tanned animal skin, spread out
Fixed seed: the output is reproducible.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402  (helpers; its main() only runs as a script)
from generate_icons import render  # noqa: E402
from generate_icons_farm import WOOD, WOOD_DARK  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261433

FLINT = [(70, 74, 86), (104, 108, 122), (150, 154, 168)]
CORD = (120, 92, 58)
HIDE = [(120, 72, 40), (176, 114, 66), (150, 94, 54), (226, 196, 150)]
FUR = [(96, 88, 80), (128, 118, 106), (160, 150, 136), (196, 188, 174)]


def icon_wood_club(ic, rng):
    """Diagonal club: a thin grip bottom left, a thick knotted head top right."""
    with ic.piece() as L:
        L.line([(118, 420), (300, 210)], WOOD[2], 26)
        L.line([(108, 432), (134, 402)], WOOD_DARK[1], 30)
    with ic.piece() as L:
        cx, cy = 340, 168
        pts = []
        n = 12
        for k in range(n):
            a = math.tau * k / n
            r = (98 if k % 2 == 0 else 84) + rng.uniform(-6, 6)
            pts.append((cx + math.cos(a) * r * 0.82, cy + math.sin(a) * r))
        L.poly(pts, WOOD[2])
        L.poly([(cx - 40, cy - 60), (cx + 30, cy - 80), (cx + 60, cy - 20), (cx, cy - 10)], WOOD[3])
        for (x, y, r) in ((cx - 30, cy + 30, 12), (cx + 34, cy + 10, 10), (cx - 4, cy - 40, 9)):
            L.circle((x, y), r, WOOD_DARK[1], n=8)


def spear(ic, rng, point_colors, fur):
    with ic.piece() as L:
        L.line([(80, 450), (360, 150)], WOOD[2], 16)
    if fur:
        with ic.piece() as L:
            L.line([(120, 408), (190, 333)], FUR[1], 28)
            for k in range(4):
                t = 0.15 + k * 0.22
                x, y = 120 + 70 * t, 408 - 75 * t
                L.line([(x - 12, y - 12), (x + 12, y + 12)], FUR[3], 5)
    with ic.piece() as L:
        # lashing below the point
        L.line([(340, 172), (370, 140)], CORD, 24)
    with ic.piece() as L:
        w = 44 if fur else 34
        tip = (452, 58)
        base = (366, 146)
        dx, dy = tip[0] - base[0], tip[1] - base[1]
        ln = math.hypot(dx, dy)
        nx, ny = -dy / ln, dx / ln
        mid = (base[0] + dx * 0.35, base[1] + dy * 0.35)
        L.poly([base, (mid[0] + nx * w, mid[1] + ny * w), tip, (mid[0] - nx * w, mid[1] - ny * w)], point_colors[1])
        L.poly([base, (mid[0] + nx * w, mid[1] + ny * w), tip], point_colors[2])


def icon_stone_spear(ic, rng):
    spear(ic, rng, FLINT, fur=False)


def icon_spear(ic, rng):
    spear(ic, rng, [(90, 92, 98), (140, 142, 150), (196, 198, 206)], fur=True)


def icon_hide(ic, rng):
    """A tanned animal skin, spread out: neck, four legs and tail, a dark back and a pale rim of fur."""
    half = [(0, 66), (34, 60), (52, 92), (84, 112), (150, 84), (186, 104), (168, 150), (118, 186), (104, 240),
            (114, 306), (176, 340), (190, 392), (152, 402), (92, 372), (58, 386), (30, 412), (16, 462), (0, 474)]

    def outline(scale, jitter):
        # Corners rounded by one pass of corner cutting, both sides mirrored.
        pts = [(x * scale, 262 + (y - 262) * scale) for x, y in half]
        ring = [(256 + x, y) for x, y in pts] + [(256 - x, y) for x, y in reversed(pts[1:-1])]
        cut = []
        for (ax, ay), (bx, by) in zip(ring, ring[1:] + ring[:1]):
            cut += [(ax * 0.75 + bx * 0.25, ay * 0.75 + by * 0.25), (ax * 0.25 + bx * 0.75, ay * 0.25 + by * 0.75)]
        return [(x + rng.uniform(-jitter, jitter), y + rng.uniform(-jitter, jitter)) for x, y in cut]

    with ic.piece() as L:
        L.poly(outline(1.04, 5), HIDE[3])
    with ic.piece() as L:
        L.poly(outline(0.86, 2), HIDE[1])
        # The back is darker, with a light stripe where the light falls on it.
        L.poly([(256, 116), (296, 170), (300, 262), (284, 352), (256, 408), (228, 352), (212, 262), (216, 170)], HIDE[0])
        L.poly([(256, 132), (272, 180), (274, 262), (264, 344), (256, 380), (248, 344), (238, 262), (240, 180)], HIDE[2])
        for x, y, r in ((338, 214, 15), (326, 296, 19), (176, 236, 18), (190, 318, 14), (344, 256, 9), (168, 280, 9)):
            L.poly([(x + math.cos(math.tau * k / 9) * r, y + math.sin(math.tau * k / 9) * r * 1.25) for k in range(9)], HIDE[0])


ICONS = [
    ("wood_club", icon_wood_club),
    ("stone_spear", icon_stone_spear),
    ("spear", icon_spear),
    ("hide", icon_hide),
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
