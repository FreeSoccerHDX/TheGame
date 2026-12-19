"""Generates the 0.15 toolmaking icons in the style of tools/generate_icons.py (stylized, faceted, outlined,
soft drop shadow): the wooden tools workers carve (wood_axe, wood_pickaxe, wood_rake), the stone rake
(stone_rake) and the village building Werkzeugmacher (toolmaker); 0.45: the handcart. 128x128 RGBA like the other icons.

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
ROOF = [(88, 60, 36), (122, 86, 52), (156, 114, 72)]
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


def icon_toolmaker(ic, rng):
    """An open lean-to shed: posts, a plank back wall with a tool rack, a sloped roof, a work bench and a chopping block."""
    with ic.piece() as L:  # back wall
        L.poly([(120, 200), (400, 200), (400, 400), (120, 400)], WOOD[2])
        for y in (240, 290, 340):
            L.line([(124, y), (396, y)], WOOD[1], 5)
    with ic.piece() as L:  # tools on the rack: axe, pickaxe, rake
        L.line([(140, 222), (380, 222)], WOOD_DARK[1], 10)
        L.line([(190, 226), (190, 330)], WOOD[3], 9)
        L.poly([(190, 236), (232, 230), (236, 262), (190, 258)], STONES[1])
        L.line([(262, 226), (262, 330)], WOOD[3], 9)
        L.poly([(222, 240), (262, 230), (302, 240), (262, 248)], STONES[2])
        L.line([(334, 226), (334, 330)], WOOD[3], 9)
        L.line([(306, 236), (362, 236)], WOOD_DARK[2], 9)
        for k in range(5):
            L.line([(310 + 12 * k, 240), (310 + 12 * k, 258)], STONES[2], 5)
    with ic.piece() as L:  # posts
        for x in (110, 402):
            L.poly([(x - 12, 160), (x + 12, 160), (x + 12, 440), (x - 12, 440)], WOOD[1])
    with ic.piece() as L:  # sloped roof (front edge lower)
        L.poly([(60, 196), (452, 196), (430, 120), (82, 120)], ROOF[1])
        L.poly([(60, 196), (452, 196), (452, 212), (60, 212)], ROOF[0])
        for x in range(110, 440, 52):
            L.line([(x, 124), (x - 6, 194)], ROOF[2], 4)
    with ic.piece() as L:  # work bench with a stone slab and a hammer
        L.poly([(150, 360), (330, 360), (330, 384), (150, 384)], WOOD[2])
        for x in (164, 312):
            L.poly([(x - 9, 384), (x + 9, 384), (x + 9, 448), (x - 9, 448)], WOOD_DARK[2])
        L.poly([(176, 340), (260, 340), (266, 360), (170, 360)], STONES[2])
        L.line([(272, 352), (322, 330)], WOOD[3], 8)
        L.poly([(312, 318), (334, 312), (342, 336), (320, 342)], STONES[0])
    with ic.piece() as L:  # chopping block with a hatchet
        L.poly([(356, 400), (446, 400), (440, 462), (362, 462)], WOOD[1])
        L.ellipse((401, 400), 45, 13, WOOD[3])
        L.line([(392, 398), (440, 340)], WOOD[2], 9)
        L.poly([(372, 386), (404, 380), (410, 402), (378, 408)], STONES[1])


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
    ("toolmaker", icon_toolmaker),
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
