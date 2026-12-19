"""Icons of the 0.45 military of the iron and knight ages, in the style of tools/generate_icons.py.

Usage:  python -I tools/generate_icons_siege45.py [output_dir] [preview.png]
  crossbow.png       Armbrust (item), lying the other way round than the research icon tech_crossbow.png
  plate_armour.png   Plattenrüstung (item): breastplate with pauldrons and a gorget
  castle.png         Burg: keep between two round towers, gate, red flag
  tech_catapult.png  Wurfmaschinen: a catapult with its arm up and a flying stone
  tech_knight.png    Rittertum: a closed helm with a red plume
Fixed seed: the output is reproducible.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render, STONE  # noqa: E402
from generate_icons_farm import WOOD, WOOD_DARK  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20264501

RED, RED_DARK = (196, 44, 36), (146, 28, 26)
GOLD = (232, 186, 72)
STEEL, STEEL_LIGHT, STEEL_DARK, STEEL_DEEP = (176, 184, 198), (220, 226, 236), (128, 136, 152), (70, 76, 90)
ROPE = (222, 206, 164)
SLATE = (84, 92, 112)


def icon_crossbow(ic, rng):
    def p(u, v):  # u along the stock (to the top left), v across
        s = math.sqrt(0.5)
        return 256 - (u + v) * s, 256 + (-u + v) * s
    with ic.piece() as L:
        L.line([p(96, -190), p(-20, 0), p(96, 190)], ROPE, 9)
    with ic.piece() as L:
        L.poly([p(-230, -34), p(-140, -20), p(190, -20), p(190, 22), p(-70, 24), p(-130, 46), p(-230, 46)], WOOD[2])
        L.poly([p(-230, -34), p(-140, -20), p(190, -20), p(190, -4), p(-230, -12)], WOOD[3])
        L.poly([p(40, -20), p(70, -20), p(70, 22), p(40, 22)], STEEL_DARK)
    with ic.piece() as L:
        limb = [p(96 + 84 * math.sin(math.pi * k / 12), -192 + 384 * k / 12) for k in range(13)]
        for a, b in zip(limb, limb[1:]):
            L.line([a, b], STEEL_DARK, 32)
        for a, b in zip(limb[1:-1], limb[2:-1]):
            L.line([a, b], STEEL_LIGHT, 9)
    with ic.piece() as L:
        L.line([p(-60, 30), p(-96, 86)], STEEL_DARK, 15)


def icon_plate_armour(ic, rng):
    with ic.piece() as L:  # skirt of plates
        L.poly([(156, 350), (356, 350), (392, 452), (120, 452)], STEEL_DARK)
        for x in (188, 256, 324):
            L.line([(256 + (x - 256) * 0.8, 352), (x, 452)], STEEL_DEEP, 6)
    with ic.piece() as L:  # breastplate
        L.poly([(150, 120), (362, 120), (388, 230), (356, 366), (156, 366), (124, 230)], STEEL)
        L.poly([(150, 120), (256, 120), (256, 366), (156, 366), (124, 230)], STEEL_LIGHT)
        L.line([(256, 130), (256, 362)], STEEL_DARK, 8)
        L.line([(136, 296), (376, 296)], STEEL_DARK, 7)
    for sx in (-1, 1):
        with ic.piece() as L:  # pauldrons
            L.ellipse((256 + sx * 148, 158), 72, 58, STEEL if sx > 0 else STEEL_LIGHT)
            L.ellipse((256 + sx * 160, 206), 58, 34, STEEL_DARK)
            L.circle((256 + sx * 140, 150), 11, GOLD)
    with ic.piece() as L:  # gorget
        L.poly([(190, 74), (322, 74), (342, 132), (170, 132)], STEEL_DARK)
        L.line([(180, 124), (332, 124)], GOLD, 10)


def icon_castle(ic, rng):
    with ic.piece() as L:  # flag
        L.line([(256, 130), (256, 26)], WOOD_DARK[1], 9)
        L.poly([(260, 30), (348, 48), (330, 66), (348, 88), (260, 84)], RED)
    with ic.piece() as L:  # keep
        L.poly([(186, 130), (326, 130), (326, 330), (186, 330)], STONE[2])
        L.poly([(256, 130), (326, 130), (326, 330), (256, 330)], STONE[1])
        for x in (178, 218, 258, 298):
            L.poly([(x, 100), (x + 30, 100), (x + 30, 134), (x, 134)], STONE[2])
        for x in (212, 284):
            L.poly([(x, 176), (x + 16, 176), (x + 16, 218), (x, 218)], WOOD_DARK[0])
    with ic.piece() as L:  # wall with the gate
        L.poly([(120, 280), (392, 280), (392, 440), (120, 440)], STONE[3])
        for x in range(128, 392, 44):
            L.poly([(x, 256), (x + 26, 256), (x + 26, 284), (x, 284)], STONE[3])
        L.circle((256, 350), 44, WOOD_DARK[1])
        L.poly([(212, 350), (300, 350), (300, 440), (212, 440)], WOOD_DARK[1])
        for x in (234, 256, 278):
            L.line([(x, 316), (x, 440)], STEEL_DARK, 6)
        for y in (350, 390):
            L.line([(214, y), (298, y)], STEEL_DARK, 6)
    for x in (92, 420):
        with ic.piece() as L:  # round towers with pointed roofs
            L.poly([(x - 48, 220), (x + 48, 220), (x + 54, 452), (x - 54, 452)], STONE[2])
            L.poly([(x + 8, 220), (x + 48, 220), (x + 54, 452), (x + 8, 452)], STONE[1])
            L.poly([(x - 7, 290), (x + 7, 290), (x + 7, 336), (x - 7, 336)], WOOD_DARK[0])
        with ic.piece() as L:
            L.poly([(x - 64, 226), (x + 64, 226), (x, 110)], SLATE)
            L.poly([(x, 110), (x + 64, 226), (x + 14, 226)], (62, 70, 88))


def icon_tech_catapult(ic, rng):
    with ic.piece() as L:  # flying stone with a trail
        for i in range(3):
            L.line([(300 + i * 26, 92 - i * 14), (330 + i * 26, 76 - i * 14)], ROPE, 7)
    with ic.piece() as L:
        L.circle((430, 76), 42, STONE[2])
        L.circle((418, 64), 20, STONE[3])
    with ic.piece() as L:  # arm
        L.line([(220, 360), (196, 96)], WOOD[2], 32)
        L.line([(212, 350), (188, 100)], WOOD[3], 9)
        L.poly([(140, 70), (240, 60), (226, 116), (158, 122)], WOOD_DARK[1])
    with ic.piece() as L:  # frame with the upright
        L.line([(290, 400), (290, 210)], WOOD[1], 30)
        L.line([(390, 396), (290, 232)], WOOD[1], 20)
        L.line([(170, 226), (312, 212)], WOOD_DARK[2], 28)
        L.line([(70, 396), (446, 396)], WOOD[2], 40)
        L.line([(70, 384), (446, 384)], WOOD[3], 9)
        L.circle((222, 368), 34, ROPE)
        L.circle((222, 368), 14, WOOD_DARK[1])
    for x in (130, 392):
        with ic.piece() as L:
            L.circle((x, 424), 58, WOOD[1])
            L.circle((x, 424), 40, WOOD[3])
            L.line([(x - 44, 424), (x + 44, 424)], WOOD_DARK[1], 11)
            L.line([(x, 380), (x, 468)], WOOD_DARK[1], 11)
            L.circle((x, 424), 13, STEEL_DARK)


def icon_tech_knight(ic, rng):
    with ic.piece() as L:  # plume
        L.poly([(250, 120), (270, 40), (356, 20), (440, 64), (470, 160), (440, 260), (408, 170), (340, 110)], RED)
        L.poly([(270, 60), (356, 42), (430, 92), (452, 170), (400, 110), (330, 84)], RED_DARK)
    with ic.piece() as L:  # gorget
        L.poly([(136, 380), (376, 380), (410, 470), (102, 470)], STEEL_DARK)
        L.line([(118, 440), (394, 440)], GOLD, 10)
    with ic.piece() as L:  # helm
        L.poly([(132, 190), (170, 112), (256, 84), (342, 112), (380, 190), (376, 350), (256, 420), (136, 350)], STEEL)
        L.poly([(132, 190), (170, 112), (256, 84), (256, 420), (136, 350)], STEEL_LIGHT)
        L.line([(134, 190), (378, 190)], STEEL_DARK, 10)
    with ic.piece() as L:  # eye slit, nose ridge, breath holes
        L.poly([(146, 216), (366, 216), (358, 246), (154, 246)], (34, 34, 40))
        L.line([(256, 92), (256, 412)], GOLD, 14)
        for i in range(3):
            for sx in (-1, 1):
                L.circle((256 + sx * (44 + i * 26), 306 + (i % 2) * 24), 8, (34, 34, 40))


ICONS = [("crossbow", icon_crossbow), ("plate_armour", icon_plate_armour), ("castle", icon_castle), ("tech_catapult", icon_tech_catapult), ("tech_knight", icon_tech_knight)]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    rendered = []
    for i, (name, fn) in enumerate(ICONS):
        im = render(fn, SEED + i)
        im.save(OUT / f"{name}.png", optimize=True)
        rendered.append((name, im))
        print("wrote", name)
    if PREVIEW is not None:
        gi.contact_sheet(rendered).save(PREVIEW, optimize=True)


if __name__ == "__main__":
    main()
