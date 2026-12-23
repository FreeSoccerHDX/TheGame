"""Generates the 0.15 toolmaking icons in the style of tools/generate_icons.py (stylized, faceted, outlined,
soft drop shadow): the wooden tools workers carve (wood_axe, wood_pickaxe, wood_rake), the stone rake
(stone_rake); 0.45: the handcart. 128x128 RGBA like the other icons.

Usage:  python -I tools/generate_icons_toolmaking.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
The drawing helpers are imported from generate_icons.py (untouched); fixed seeds, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import STONE, STONE_EDGE, frame, handle, render, unit, v2  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261505

# Pale, hardened wood for wooden tool heads (lighter than the handle so the head reads as a separate part).
HEAD_WOOD = [(120, 80, 44), (160, 112, 64), (198, 150, 94), (226, 188, 132)]
HEAD_EDGE = (240, 214, 168)
WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70), (200, 152, 96)]
WOOD_DARK = [(48, 31, 18), (70, 45, 26), (94, 62, 36)]
STONES = [(104, 102, 98), (138, 134, 128), (176, 172, 162)]


def icon_wood_axe(ic, rng):
    gi.axe(ic, rng, HEAD_WOOD, HEAD_EDGE)


def icon_wood_pickaxe(ic, rng):
    gi.pickaxe(ic, rng, HEAD_WOOD, HEAD_EDGE)


def rake(ic, rng, tones, edge, stone):
    """A rake: long handle to the upper right, a crossbar with five tines pointing down-left."""
    butt, top = v2((110, 450)), v2((360, 150))
    handle(ic, tuple(butt), tuple(top), width=28)
    u = unit(top - butt)
    p = v2((u[1], -u[0]))
    if p[0] > 0:
        p = -p
    f = frame(top - u * 20, u, p)
    with ic.piece() as L:  # crossbar across the handle end
        a, b = f(-120, 10)[:2], f(120, 10)[:2]
        gi.stroke_two_tone(L, [a, b], [30, 30], WOOD[1], WOOD[3])
    with ic.piece() as L:  # tines pointing away from the handle (towards the ground)
        for k in range(5):
            x = -100 + 50 * k
            root, tip = f(x, 4)[:2], f(x + 4, 92)[:2]
            if stone:
                # a knapped stone tooth bound to the bar
                side = v2(f(x + 16, 4)[:2]) - v2(root)
                L.poly([tuple(v2(root) - side), tuple(v2(root) + side), tip], tones[1])
                L.poly([tuple(v2(root) - side), root, tip], tones[3])
                L.line([root, tip], edge, 3)
            else:
                gi.stroke_two_tone(L, [root, tip], [18, 12], tones[1], tones[3])
    if stone:
        with ic.piece() as L:
            for k in range(5):
                x = -100 + 50 * k
                gi.cord_band(L, f(x - 14, -4)[:2], f(x + 14, 18)[:2], 10)


def icon_wood_rake(ic, rng):
    rake(ic, rng, HEAD_WOOD, HEAD_EDGE, stone=False)


def icon_stone_rake(ic, rng):
    rake(ic, rng, STONE, STONE_EDGE, stone=True)


def icon_handcart(ic, rng):
    """0.45: a two-wheeled handcart loaded with logs, its shafts to the right."""
    with ic.piece() as L:  # logs on the bed
        for x, y in ((128, 214), (196, 214), (264, 214), (162, 160), (230, 160)):
            L.circle((x, y), 37, WOOD[0], n=18)
            L.circle((x, y), 27, WOOD[3], n=16)
            L.circle((x, y), 13, WOOD[2], n=12)
    with ic.piece() as L:  # shaft with a grip
        L.line([(300, 316), (468, 236)], WOOD_DARK[2], 24)
        L.line([(300, 310), (466, 231)], WOOD[2], 9)
        L.line([(440, 248), (474, 232)], WOOD_DARK[0], 30)
    with ic.piece() as L:  # bed with boards
        L.poly([(58, 232), (336, 232), (322, 340), (74, 340)], WOOD[1])
        L.poly([(58, 232), (336, 232), (333, 256), (62, 256)], WOOD[3])
        L.line([(66, 296), (328, 296)], WOOD_DARK[1], 6)
        for x in (112, 284):
            L.line([(x, 238), (x, 338)], WOOD_DARK[2], 14)
    with ic.piece() as L:  # wheel
        L.circle((196, 372), 88, WOOD_DARK[1], n=28)
        L.circle((196, 372), 68, WOOD[2], n=24)
        for dx, dy in ((0, 66), (47, 47), (66, 0), (47, -47)):
            L.line([(196 - dx, 372 - dy), (196 + dx, 372 + dy)], WOOD_DARK[2], 11)
        L.circle((196, 372), 22, STONES[1], n=14)


ICONS = [
    ("wood_axe", icon_wood_axe),
    ("wood_pickaxe", icon_wood_pickaxe),
    ("wood_rake", icon_wood_rake),
    ("stone_rake", icon_stone_rake),
    ("handcart", icon_handcart),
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
