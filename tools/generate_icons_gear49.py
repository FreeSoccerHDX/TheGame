"""Generates the 0.49 icons of the hero's late gear and the iron and steel tools, in the style of the other icons:
iron_axe, iron_pickaxe, iron_rake, steel_axe, steel_pickaxe, steel_rake, steel_sword, crystal_blade, iron_helmet,
iron_cuirass, steel_helmet, steel_cuirass, crystal_amulet.

Usage:  python -I tools/generate_icons_gear49.py [output_dir] [preview.png]
Default output: assets/icons. Colours and drawing helpers come from the other icon scripts; fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
import generate_icons_weapons as gw  # noqa: E402
from generate_icons import frame, handle, render, unit, v2  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20264901

IRON = [(62, 64, 70), (92, 95, 103), (126, 129, 138), (164, 167, 176)]
IRON_EDGE = (206, 208, 214)
STEEL = [(96, 110, 130), (142, 158, 178), (190, 204, 218), (232, 240, 247)]
STEEL_EDGE = (255, 255, 255)
GOLD = [(150, 104, 20), (214, 160, 40), (250, 214, 96)]
CRYSTAL = [(92, 60, 160), (146, 106, 220), (194, 164, 250), (240, 230, 255)]
LEATHER = gw.LEATHER


def rake(ic, tones, edge):
    butt, top = v2((110, 450)), v2((360, 150))
    handle(ic, tuple(butt), tuple(top), width=28)
    u = unit(top - butt)
    p = v2((u[1], -u[0]))
    if p[0] > 0:
        p = -p
    f = frame(top - u * 20, u, p)
    with ic.piece() as L:
        gi.stroke_two_tone(L, [f(-124, 8)[:2], f(124, 8)[:2]], [30, 30], tones[0], tones[2])
    with ic.piece() as L:
        for k in range(6):
            x = -110 + 44 * k
            gi.stroke_two_tone(L, [f(x, 10)[:2], f(x + 2, 96)[:2]], [17, 9], tones[1], tones[3])
            L.line([f(x + 2, 72)[:2], f(x + 2, 96)[:2]], edge, 4)


def blade(ic, tones, guard_tones, width, gem=None):
    pommel, guard, tip = (92, 436), (176, 352), (446, 66)
    nx, ny = gw.normal(guard, tip)
    with ic.piece() as L:
        L.line([pommel, guard], LEATHER[0], 27)
        for k in range(4):
            x, y = gw.along(pommel, guard, 0.2 + 0.2 * k)
            L.line([(x - 12 * nx, y - 12 * ny), (x + 12 * nx, y + 12 * ny)], LEATHER[2], 5)
    with ic.piece() as L:
        L.circle(pommel, 25, guard_tones[1], n=10)
        L.circle(pommel, 12, gem or guard_tones[2], n=8)
    with ic.piece() as L:
        w = width
        base, near = gw.along(guard, tip, 0.03), gw.along(guard, tip, 0.8)
        L.poly([(base[0] + nx * w * 0.8, base[1] + ny * w * 0.8), (near[0] + nx * w, near[1] + ny * w), tip,
                (near[0] - nx * w, near[1] - ny * w), (base[0] - nx * w * 0.8, base[1] - ny * w * 0.8)], tones[1])
        L.poly([base, (base[0] + nx * w * 0.8, base[1] + ny * w * 0.8), (near[0] + nx * w, near[1] + ny * w), tip], tones[3])
        L.line([gw.along(guard, tip, 0.08), gw.along(guard, tip, 0.74)], tones[2], 9)
    with ic.piece() as L:
        a = (guard[0] + nx * 80 + 14, guard[1] + ny * 80 - 14)
        b = (guard[0] - nx * 80 + 14, guard[1] - ny * 80 - 14)
        L.line([a, guard, b], guard_tones[1], 26)
        L.line([a, guard], guard_tones[2], 9)
        L.circle(guard, 17, gem or guard_tones[2], n=8)


def crystal_blade(ic, rng):
    blade(ic, CRYSTAL, GOLD, 34, CRYSTAL[2])
    tip, guard = (446, 66), (176, 352)
    nx, ny = gw.normal(guard, tip)
    with ic.piece() as L:  # facets along the edge
        for t, s in ((0.28, 1), (0.46, -1), (0.62, 1)):
            x, y = gw.along(guard, tip, t)
            L.poly([(x, y), (x + s * nx * 48, y + s * ny * 48), gw.along(guard, tip, t + 0.13)], CRYSTAL[3 if s > 0 else 0])


def helmet(ic, tones, trim, crest):
    if crest:
        with ic.piece() as L:
            L.poly([(238, 40), (300, 26), (372, 66), (420, 140), (440, 226), (404, 210), (360, 128), (274, 96)], (176, 52, 44))
            L.poly([(238, 40), (300, 26), (372, 66), (400, 108), (330, 78), (262, 74)], (218, 92, 74))
    with ic.piece() as L:  # bowl
        L.poly([(98, 282), (106, 190), (160, 112), (256, 78), (352, 112), (406, 190), (414, 282)], tones[1])
        L.poly([(98, 282), (106, 190), (160, 112), (256, 78), (228, 160), (214, 282)], tones[3])
        L.poly([(352, 112), (406, 190), (414, 282), (352, 282), (346, 190)], tones[0])
    with ic.piece() as L:  # cheeks
        L.poly([(104, 290), (208, 290), (196, 372), (168, 436), (118, 396)], tones[2])
        L.poly([(408, 290), (304, 290), (316, 372), (344, 436), (394, 396)], tones[0])
    with ic.piece() as L:  # brow band and nose guard
        L.line([(92, 284), (420, 284)], trim[0], 38)
        L.line([(96, 276), (416, 276)], trim[2], 13)
        L.poly([(236, 270), (276, 270), (270, 396), (256, 414), (242, 396)], trim[1])
        for x in (130, 190, 322, 382):
            L.circle((x, 286), 8, tones[3], n=8)


def cuirass(ic, tones, trim, pauldrons):
    with ic.piece() as L:
        L.poly([(150, 92), (206, 78), (256, 122), (306, 78), (362, 92), (398, 176), (372, 300), (384, 430), (128, 430), (140, 300), (114, 176)], tones[1])
        L.poly([(150, 92), (206, 78), (256, 122), (256, 300), (214, 318), (140, 300), (114, 176)], tones[3])
        L.poly([(256, 122), (306, 78), (362, 92), (398, 176), (372, 300), (298, 318), (256, 300)], tones[2])
        L.poly([(140, 306), (256, 326), (372, 306), (377, 350), (256, 372), (135, 350)], tones[0])
        L.poly([(135, 356), (256, 378), (377, 356), (384, 430), (128, 430)], tones[1])
        L.line([(256, 130), (256, 300)], tones[3], 7)
    with ic.piece() as L:
        L.line([(148, 90), (206, 78), (256, 124), (306, 78), (364, 90)], trim[1], 20)
        L.line([(130, 426), (382, 426)], trim[1], 20)
        L.line([(130, 420), (382, 420)], trim[2], 7)
    if pauldrons:
        for s in (-1, 1):
            with ic.piece() as L:
                x = 256 + s * 150
                L.poly([(x - s * 42, 84), (x + s * 24, 92), (x + s * 66, 156), (x + s * 58, 206), (x - s * 26, 176)], tones[3 if s < 0 else 1])
                L.line([(x + s * 60, 204), (x - s * 26, 176)], trim[1], 13)


def amulet(ic, rng):
    with ic.piece() as L:
        L.line([(256, 270), (150, 190), (112, 100), (170, 52), (256, 40), (342, 52), (400, 100), (362, 190), (256, 270)], GOLD[0], 20)
        L.line([(256, 270), (150, 190), (112, 100), (170, 52), (256, 40)], GOLD[2], 8)
    with ic.piece() as L:
        L.circle((256, 340), 112, GOLD[1], n=20)
        L.circle((256, 340), 86, GOLD[0], n=20)
    with ic.piece() as L:
        L.poly([(256, 246), (324, 312), (306, 392), (256, 434), (206, 392), (188, 312)], CRYSTAL[1])
        L.poly([(256, 246), (188, 312), (256, 330)], CRYSTAL[3])
        L.poly([(256, 246), (324, 312), (256, 330)], CRYSTAL[2])
        L.poly([(188, 312), (256, 330), (256, 434), (206, 392)], CRYSTAL[2])
        L.poly([(324, 312), (256, 330), (256, 434), (306, 392)], CRYSTAL[0])


ICONS = [
    ("iron_axe", lambda ic, rng: gi.axe(ic, rng, IRON, IRON_EDGE)),
    ("iron_pickaxe", lambda ic, rng: gi.pickaxe(ic, rng, IRON, IRON_EDGE)),
    ("iron_rake", lambda ic, rng: rake(ic, IRON, IRON_EDGE)),
    ("steel_axe", lambda ic, rng: gi.axe(ic, rng, STEEL, STEEL_EDGE)),
    ("steel_pickaxe", lambda ic, rng: gi.pickaxe(ic, rng, STEEL, STEEL_EDGE)),
    ("steel_rake", lambda ic, rng: rake(ic, STEEL, STEEL_EDGE)),
    ("steel_sword", lambda ic, rng: blade(ic, STEEL, GOLD, 31)),
    ("crystal_blade", crystal_blade),
    ("iron_helmet", lambda ic, rng: helmet(ic, IRON, gw.LEATHER, False)),
    ("iron_cuirass", lambda ic, rng: cuirass(ic, IRON, gw.LEATHER, False)),
    ("steel_helmet", lambda ic, rng: helmet(ic, STEEL, GOLD, True)),
    ("steel_cuirass", lambda ic, rng: cuirass(ic, STEEL, GOLD, True)),
    ("crystal_amulet", amulet),
]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    rendered = []
    for i, (name, fn) in enumerate(ICONS):
        im = render(fn, SEED + i)
        im.save(OUT / f"{name}.png", optimize=True)
        rendered.append((name, im))
    if PREVIEW is not None:
        PREVIEW.parent.mkdir(parents=True, exist_ok=True)
        gi.contact_sheet(rendered).save(PREVIEW, optimize=True)
    print("done ->", OUT, "" if PREVIEW is None else f"and {PREVIEW}")


if __name__ == "__main__":
    main()
