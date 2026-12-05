"""Generates the item icons of the cave loot (0.16) in the style of tools/generate_icons.py
(stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_caves.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  iron_ore.png      a lump of grey rock with rust-red iron veins
  gold_nugget.png   two shiny gold nuggets
  cave_crystal.png  a cluster of pale violet crystals
Fixed seed: the output is reproducible.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402  (helpers; its main() only runs as a script)
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261640

ROCK = [(78, 76, 74), (112, 108, 104), (150, 146, 140)]
RUST = [(120, 52, 30), (168, 82, 44), (206, 124, 70)]
GOLD = [(150, 104, 20), (214, 160, 40), (250, 214, 96), (255, 244, 190)]
CRYSTAL = [(96, 70, 150), (146, 116, 204), (196, 176, 240), (236, 228, 255)]


def lump(cx, cy, rx, ry, rng, n=11, jitter=0.12):
    pts = []
    for k in range(n):
        a = math.tau * k / n
        r = 1.0 + rng.uniform(-jitter, jitter)
        pts.append((cx + math.cos(a) * rx * r, cy + math.sin(a) * ry * r))
    return pts


def icon_iron_ore(ic, rng):
    """A faceted lump of rock with rust-red veins and spots."""
    with ic.piece() as L:
        L.poly(lump(256, 270, 175, 140, rng), ROCK[1])
        L.poly([(140, 200), (250, 140), (360, 175), (300, 250), (190, 260)], ROCK[2])
        L.poly([(150, 330), (260, 380), (380, 320), (300, 300)], ROCK[0])
    with ic.piece() as L:
        L.line([(150, 250), (230, 230), (290, 280), (370, 260)], RUST[1], 18)
        L.line([(210, 330), (270, 300), (330, 340)], RUST[0], 14)
        for (x, y, r) in ((230, 190, 18), (320, 220, 14), (190, 300, 16), (340, 300, 12)):
            L.circle((x, y), r, RUST[2], n=7)


def nugget(L, cx, cy, s, rng):
    L.poly(lump(cx, cy, 95 * s, 75 * s, rng, n=10, jitter=0.18), GOLD[1])
    L.poly(lump(cx - 15 * s, cy - 15 * s, 55 * s, 38 * s, rng, n=8, jitter=0.15), GOLD[2])
    L.poly([(cx - 40 * s, cy - 30 * s), (cx - 5 * s, cy - 42 * s), (cx - 20 * s, cy - 18 * s)], GOLD[3])
    L.poly([(cx - 60 * s, cy + 30 * s), (cx + 60 * s, cy + 45 * s), (cx + 20 * s, cy + 60 * s)], GOLD[0])


def icon_gold_nugget(ic, rng):
    with ic.piece() as L:
        nugget(L, 300, 300, 1.25, rng)
    with ic.piece() as L:
        nugget(L, 190, 210, 0.9, rng)


def shard(L, base, length, angle, width, cols):
    dx, dy = math.sin(angle), -math.cos(angle)
    nx, ny = -dy, dx
    tip = (base[0] + dx * length, base[1] + dy * length)
    sh = (base[0] + dx * length * 0.78, base[1] + dy * length * 0.78)
    l0 = (base[0] - nx * width, base[1] - ny * width)
    r0 = (base[0] + nx * width, base[1] + ny * width)
    l1 = (sh[0] - nx * width, sh[1] - ny * width)
    r1 = (sh[0] + nx * width, sh[1] + ny * width)
    L.poly([l0, l1, tip, sh, base], cols[1])
    L.poly([base, sh, tip, r1, r0], cols[2])
    L.line([base, sh], cols[3], 5)


def icon_cave_crystal(ic, rng):
    with ic.piece() as L:
        L.poly(lump(256, 400, 150, 45, rng, n=9), ROCK[0])
    for (bx, length, ang, w) in ((256, 300, 0.0, 46), (180, 210, -0.45, 34), (335, 230, 0.4, 36), (130, 130, -0.8, 24), (380, 140, 0.75, 24)):
        with ic.piece() as L:
            shard(L, (bx, 400), length, ang, w, CRYSTAL)


ICONS = [
    ("iron_ore", icon_iron_ore),
    ("gold_nugget", icon_gold_nugget),
    ("cave_crystal", icon_cave_crystal),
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
