"""Generates the building icons of the stone defence (0.31) in the style of tools/generate_icons.py
(stylized, faceted low-poly look, outlined, soft drop shadow).

Usage:  python -I tools/generate_icons_stonedefense.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
  stone_wall.png   a masonry wall piece with merlons
  stone_gate.png   two square gate towers, an arch beam and an iron-banded door
  stone_tower.png  a tall square stone tower with a crenellated top and a banner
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
SEED = 20263131

STONE = [(104, 102, 98), (150, 147, 140), (186, 182, 174)]
MORTAR = (88, 86, 82)
IRON = (58, 58, 64)
CLOTH = (78, 118, 70)


def blocks(L, x0, y0, x1, y1, rows, rng):
    """A masonry face from (x0, y0) to (x1, y1): rows of blocks with staggered joints."""
    L.poly([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], STONE[1])
    h = (y1 - y0) / rows
    for r in range(rows):
        y = y0 + r * h
        off = 0 if r % 2 == 0 else 0.5
        n = max(2, int((x1 - x0) / 56))
        w = (x1 - x0) / n
        k = -off
        while k < n:
            a = max(x0, x0 + k * w + 3)
            b = min(x1, x0 + (k + 1) * w - 3)
            if b - a > 6:
                c = STONE[2] if rng.random() < 0.45 else STONE[1]
                L.poly([(a, y + 3), (b, y + 3), (b, y + h - 3), (a, y + h - 3)], c)
            k += 1
        L.line([(x0, y), (x1, y)], MORTAR, 4)


def merlons(L, x0, x1, y, n, h=34):
    w = (x1 - x0) / (2 * n - 1)
    for i in range(n):
        a = x0 + 2 * i * w
        L.poly([(a, y - h), (a + w, y - h), (a + w, y), (a, y)], STONE[2])
        L.poly([(a + w * 0.7, y - h), (a + w, y - h), (a + w, y), (a + w * 0.7, y)], STONE[1])


def icon_stone_wall(ic, rng):
    with ic.piece() as L:
        blocks(L, 70, 200, 442, 430, 5, rng)
        L.poly([(60, 420), (452, 420), (452, 446), (60, 446)], STONE[0])
    with ic.piece() as L:
        L.poly([(62, 186), (450, 186), (450, 204), (62, 204)], STONE[0])
        merlons(L, 70, 442, 188, 5, 50)


def icon_stone_gate(ic, rng):
    with ic.piece() as L:
        for x0 in (56, 352):
            blocks(L, x0, 130, x0 + 104, 448, 7, rng)
            merlons(L, x0, x0 + 104, 132, 2, 40)
    with ic.piece() as L:
        blocks(L, 160, 150, 352, 214, 2, rng)
        merlons(L, 168, 344, 152, 3, 30)
    with ic.piece() as L:
        for k in range(4):
            x0 = 164 + k * 46
            c = WOOD_DARK[2] if k % 2 == 0 else WOOD_DARK[1]
            L.poly([(x0, 214), (x0 + 44, 214), (x0 + 44, 448), (x0, 448)], c)
        for y in (262, 340, 410):
            L.poly([(160, y), (352, y), (352, y + 14), (160, y + 14)], IRON)
        L.line([(256, 214), (256, 448)], WOOD[0], 6)


def icon_stone_tower(ic, rng):
    with ic.piece() as L:
        blocks(L, 160, 150, 352, 460, 9, rng)
        L.poly([(150, 448), (362, 448), (362, 470), (150, 470)], STONE[0])
        # arrow slits and the door
        L.poly([(250, 230), (262, 230), (262, 286), (250, 286)], (40, 40, 44))
        L.poly([(222, 372), (290, 372), (290, 460), (222, 460)], WOOD_DARK[1])
        L.poly([(222, 372), (290, 372), (284, 360), (228, 360)], STONE[0])
    with ic.piece() as L:
        # the top juts out, merlons
        L.poly([(138, 136), (374, 136), (374, 164), (138, 164)], STONE[0])
        merlons(L, 138, 374, 138, 4, 46)
    with ic.piece() as L:
        L.line([(330, 92), (330, 30)], WOOD_DARK[1], 6)
        L.poly([(330, 30), (392, 40), (330, 58)], CLOTH)


ICONS = [
    ("stone_wall", icon_stone_wall),
    ("stone_gate", icon_stone_gate),
    ("stone_tower", icon_stone_tower),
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
