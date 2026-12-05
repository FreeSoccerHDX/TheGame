"""Generates the icons of the 0.12 food chain and forestry (roadmap stage 32) in the style of
tools/generate_icons.py (stylized, faceted look, outlined, soft drop shadow):
items grain.png (Getreide), bread.png (Brot), fish.png (Fisch), venison.png (Jagdfleisch) and the
build menu icons field.png (Feld), mill.png (Mühle), fisher.png (Fischerhütte), hunter.png
(Jagdhütte), gatherer.png (Sammlerhütte), forester.png (Förster). 128x128 RGBA like the others.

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
PLASTER = [(178, 166, 140), (214, 204, 180), (236, 228, 208)]
THATCH = [(140, 104, 44), (178, 140, 66), (212, 176, 96), (236, 208, 140)]
STONE = [(96, 94, 90), (130, 128, 122), (166, 164, 156)]
GRAIN = [(150, 104, 30), (196, 146, 50), (230, 186, 84), (248, 220, 140)]
STALK = [(150, 120, 50), (196, 166, 84)]
CRUST = [(122, 66, 26), (164, 96, 40), (200, 132, 62), (230, 172, 100)]
CRUMB = (244, 222, 170)
FISH = [(52, 74, 96), (84, 112, 136), (130, 160, 180), (190, 212, 222)]
FISH_BELLY = (226, 232, 226)
MEAT = [(84, 24, 20), (128, 40, 30), (166, 62, 44), (196, 96, 70)]
BONE = [(214, 204, 180), (240, 232, 214)]
SOIL = [(66, 46, 32), (96, 68, 44), (124, 90, 58)]
LEAF = [(44, 94, 44), (76, 140, 56), (120, 180, 74)]
WATER = [(40, 92, 128), (70, 130, 170)]
APPLE = (200, 50, 36)
SAIL = [(200, 190, 168), (236, 228, 208)]
GLASS = (246, 206, 116)


def box(L, x0, y0, w, h, dx, dy, front, side, top=None):
    """An oblique box: front face, right side face and optional top face."""
    L.poly([(x0, y0), (x0 + w, y0), (x0 + w, y0 + h), (x0, y0 + h)], front)
    L.poly([(x0 + w, y0), (x0 + w + dx, y0 + dy), (x0 + w + dx, y0 + h + dy), (x0 + w, y0 + h)], side)
    if top is not None:
        L.poly([(x0, y0), (x0 + dx, y0 + dy), (x0 + w + dx, y0 + dy), (x0 + w, y0)], top)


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


def hut(ic, x0, y0, w, h, dx, dy, wall, roof, roof_side):
    with ic.piece() as L:
        box(L, x0 - 10, y0 + h, w + 20, 22, dx, dy, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:
        box(L, x0, y0, w, h, dx, dy, wall[2], wall[0])
        for k in range(1, 4):
            L.line([(x0 + 4, y0 + h * k / 4), (x0 + w - 4, y0 + h * k / 4)], wall[1], 4)
        L.poly([(x0 + 30, y0 + h), (x0 + 30, y0 + 52), (x0 + 84, y0 + 52), (x0 + 84, y0 + h)], WOOD_DARK[2])
    with ic.piece() as L:
        top = (x0 + w * 0.5, y0 - 110)
        L.poly([(x0 - 6, y0 + 4), (x0 + w + 6, y0 + 4), top], wall[3] if len(wall) > 3 else wall[2])
        L.poly([(x0 - 26, y0 + 16), top, (top[0] + dx, top[1] + dy), (x0 - 26 + dx, y0 + 16 + dy)], roof)
        L.poly([top, (x0 + w + 26, y0 + 16), (x0 + w + 26 + dx, y0 + 16 + dy), (top[0] + dx, top[1] + dy)], roof_side)
    return top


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
def icon_field(ic, rng):
    """A ploughed field in oblique view with rows of ripe grain."""
    x0, y0, w, h, dx, dy = 70, 300, 300, 90, 120, -110
    with ic.piece() as L:
        L.poly([(x0, y0 + h), (x0 + w, y0 + h), (x0 + w + dx, y0 + h + dy), (x0 + dx, y0 + h + dy)], SOIL[1])
        L.poly([(x0, y0 + h), (x0 + w, y0 + h), (x0 + w, y0 + h + 24), (x0, y0 + h + 24)], SOIL[0])
        L.poly([(x0 + w, y0 + h), (x0 + w + dx, y0 + h + dy), (x0 + w + dx, y0 + h + dy + 24), (x0 + w, y0 + h + 24)], SOIL[0])
    with ic.piece() as L:
        for r in range(4):
            t = (r + 0.5) / 4
            for k in range(7):
                s = (k + 0.5) / 7
                x = x0 + dx * (1 - t) + w * s
                y = y0 + h + dy * (1 - t)
                L.line([(x, y), (x + 6, y - 70)], STALK[1], 7)
                L.ellipse((x + 7, y - 78), 12, 22, GRAIN[2 if (k + r) % 2 else 3], n=12)


def icon_mill(ic, rng):
    """A tower windmill with four sails."""
    with ic.piece() as L:
        L.poly([(180, 440), (330, 440), (306, 190), (204, 190)], PLASTER[1])
        L.poly([(330, 440), (360, 420), (330, 190), (306, 190)], PLASTER[0])
        L.poly([(234, 440), (234, 370), (276, 370), (276, 440)], WOOD_DARK[2])
        L.poly([(240, 270), (270, 270), (270, 300), (240, 300)], GLASS)
    with ic.piece() as L:
        L.poly([(188, 196), (322, 196), (255, 110)], THATCH[2])
        L.poly([(322, 196), (342, 186), (255, 110)], THATCH[0])
    cx, cy = 255, 190
    with ic.piece() as L:
        for k in range(4):
            a = math.pi / 4 + k * math.pi / 2
            ux, uy = math.cos(a), math.sin(a)
            nx, ny = -uy, ux
            L.line([(cx, cy), (cx + ux * 200, cy + uy * 200)], WOOD[0], 12)
            p0 = (cx + ux * 50, cy + uy * 50)
            p1 = (cx + ux * 196, cy + uy * 196)
            L.poly([p0, p1, (p1[0] + nx * 44, p1[1] + ny * 44), (p0[0] + nx * 44, p0[1] + ny * 44)], SAIL[k % 2])
        L.circle((cx, cy), 18, WOOD_DARK[1], n=14)


def icon_fisher(ic, rng):
    """A small hut on the shore with a fishing rod and a fish."""
    with ic.piece() as L:
        L.poly([(40, 420), (470, 420), (470, 470), (40, 470)], WATER[0])
        L.poly([(40, 420), (470, 420), (470, 432), (40, 432)], WATER[1])
    hut(ic, 120, 250, 200, 130, 90, -56, WOOD, THATCH[1], THATCH[2])
    with ic.piece() as L:
        L.line([(380, 400), (470, 170)], WOOD[1], 9)
        L.line([(470, 170), (470, 400)], (220, 220, 220), 3)
        L.ellipse((470, 410), 22, 10, (90, 120, 140), n=12)


def icon_hunter(ic, rng):
    """A lodge with antlers over the door and a bow."""
    top = hut(ic, 110, 250, 220, 130, 90, -56, WOOD_DARK + [WOOD[1]], WOOD[1], WOOD[0])
    with ic.piece() as L:
        cx, cy = 167, 230
        for s in (-1, 1):
            L.line([(cx, cy), (cx + s * 40, cy - 40), (cx + s * 50, cy - 80)], BONE[1], 9)
            L.line([(cx + s * 30, cy - 30), (cx + s * 66, cy - 40)], BONE[1], 7)
    with ic.piece() as L:
        L.line([(400, 160), (440, 260), (400, 380)], WOOD[2], 12)
        L.line([(400, 160), (400, 380)], (230, 220, 200), 3)


def icon_gatherer(ic, rng):
    """A small hut beside an apple tree and a basket of apples."""
    with ic.piece() as L:
        L.line([(380, 440), (380, 260)], WOOD[0], 26)
    with ic.piece() as L:
        for (x, y, r) in ((380, 200, 92), (320, 240, 62), (440, 240, 62)):
            L.circle((x, y), r, LEAF[1 if x != 380 else 2], n=12)
        for (x, y) in ((350, 190), (410, 230), (330, 260), (440, 180)):
            L.circle((x, y), 14, APPLE, n=12)
    hut(ic, 70, 300, 170, 110, 70, -44, WOOD, THATCH[1], THATCH[2])
    with ic.piece() as L:
        L.poly([(270, 400), (350, 400), (340, 450), (280, 450)], WOOD[2])
        for ox in (-22, 0, 22):
            L.circle((310 + ox, 392), 15, APPLE, n=12)


def icon_forester(ic, rng):
    """A timber house with a young conifer and a sapling in front."""
    hut(ic, 70, 260, 200, 130, 80, -50, WOOD, THATCH[1], THATCH[2])
    with ic.piece() as L:
        L.line([(400, 440), (400, 360)], WOOD[0], 18)
        for k, (w, y) in enumerate(((120, 380), (96, 320), (70, 262))):
            L.poly([(400 - w / 2, y), (400 + w / 2, y), (400, y - 90)], LEAF[k % 3])
    with ic.piece() as L:
        L.poly([(300, 450), (360, 450), (352, 430), (308, 430)], SOIL[1])
        L.line([(330, 432), (330, 380)], STALK[0], 6)
        L.ellipse((316, 392), 16, 8, LEAF[2], rot=0.5, n=10)
        L.ellipse((344, 380), 16, 8, LEAF[1], rot=-0.5, n=10)


ICONS = [
    ("grain", icon_grain),
    ("bread", icon_bread),
    ("fish", icon_fish),
    ("venison", icon_venison),
    ("field", icon_field),
    ("mill", icon_mill),
    ("fisher", icon_fisher),
    ("hunter", icon_hunter),
    ("gatherer", icon_gatherer),
    ("forester", icon_forester),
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
