"""Generates icons for researches that no item or building picture shows (data/techs.json, "icon": "tech_*.png"), in the
style of tools/generate_icons.py (stylized, faceted, outlined, soft drop shadow). 128x128 RGBA like the other icons.
  tech_basket  tech_wheelbarrow  tech_ram  tech_rider  tech_book  tech_crossbow  tech_chainmail  tech_plan  tech_gears

Usage:  python -I tools/generate_icons_research.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder; a contact sheet only if a preview path is given.
Fixed seed, reproducible output.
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
SEED = 20264101

STEEL = [(88, 96, 108), (140, 150, 162), (190, 200, 210), (232, 238, 244)]
BRASS = [(130, 96, 34), (180, 138, 52), (222, 184, 86)]
WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70), (200, 152, 96)]
LEATHER = [(84, 50, 30), (118, 74, 44), (150, 100, 62)]
WICKER = [(140, 98, 50), (182, 136, 74), (214, 172, 104)]
HORSE = [(96, 58, 34), (138, 86, 50), (170, 112, 68)]
MANE = (52, 34, 24)
PAPER = [(196, 178, 136), (236, 222, 186), (250, 242, 218)]
INK = (62, 84, 128)
RED = [(132, 34, 30), (184, 54, 44), (214, 86, 66)]


def icon_basket(ic, rng):
    """A woven back basket with a high handle and a few apples on top."""
    with ic.piece() as L:  # handle
        pts = [(256 - 130 * math.cos(math.pi * k / 14), 230 - 160 * math.sin(math.pi * k / 14)) for k in range(15)]
        for a, b in zip(pts, pts[1:]):
            L.line([a, b], WICKER[0], 22)
    for c, col in (((190, 222), RED[1]), ((262, 206), (150, 178, 62)), ((330, 222), RED[2])):
        with ic.piece() as L:
            L.circle(c, 44, col, n=14)
            L.circle((c[0] - 12, c[1] - 14), 13, tuple(min(255, v + 46) for v in col), n=10)
    with ic.piece() as L:  # body, woven in bands
        rows = 5
        for r in range(rows):
            y0, y1 = 240 + r * 38, 240 + (r + 1) * 38
            w0, w1 = 160 - r * 12, 160 - (r + 1) * 12
            for k in range(8):
                x = lambda w, i: 256 - w + 2 * w * i / 8
                L.poly([(x(w0, k), y0), (x(w0, k + 1), y0), (x(w1, k + 1), y1), (x(w1, k), y1)], WICKER[1 + (k + r) % 2])
    with ic.piece() as L:  # rim
        L.line([(88, 240), (424, 240)], WICKER[0], 30)
        L.line([(96, 234), (416, 234)], WICKER[2], 9)


def icon_wheelbarrow(ic, rng):
    with ic.piece() as L:  # frame and grips
        L.line([(160, 392), (470, 250)], WOOD[1], 26)
        L.line([(330, 330), (350, 440)], WOOD[0], 24)
    with ic.piece() as L:  # load
        L.circle((214, 190), 52, (150, 146, 138), n=8)
        L.circle((300, 176), 60, (178, 174, 164), n=8)
        L.circle((370, 200), 42, (136, 132, 124), n=7)
    with ic.piece() as L:  # tub
        L.poly([(116, 206), (434, 206), (356, 346), (190, 346)], WOOD[2])
        L.poly([(116, 206), (434, 206), (424, 226), (126, 226)], WOOD[3])
        for t in (0.35, 0.68):
            L.line([(116 + 74 * t, 206 + 140 * t), (434 - 78 * t, 206 + 140 * t)], WOOD[0], 6)
    with ic.piece() as L:  # wheel
        c = (130, 390)
        L.circle(c, 70, WOOD[0], n=20)
        L.circle(c, 50, WOOD[2], n=20)
        for k in range(4):
            a = math.pi * k / 4
            L.line([(c[0] - 50 * math.cos(a), c[1] - 50 * math.sin(a)), (c[0] + 50 * math.cos(a), c[1] + 50 * math.sin(a))], WOOD[0], 9)
        L.circle(c, 15, STEEL[1], n=10)


def icon_ram(ic, rng):
    """A tree trunk with an iron head hanging under a small roof on wheels."""
    with ic.piece() as L:  # posts
        for x in (180, 400):
            L.line([(x, 190), (x, 400)], WOOD[0], 26)
    with ic.piece() as L:  # trunk
        L.poly([(150, 262), (466, 262), (466, 330), (150, 330)], WOOD[2])
        L.poly([(150, 262), (466, 262), (466, 280), (150, 280)], WOOD[3])
        L.line([(250, 262), (250, 330)], LEATHER[0], 14)
        L.line([(350, 262), (350, 330)], LEATHER[0], 14)
    with ic.piece() as L:  # iron head
        L.poly([(160, 248), (96, 266), (44, 296), (96, 326), (160, 344)], STEEL[1])
        L.poly([(160, 248), (96, 266), (44, 296), (160, 290)], STEEL[2])
    with ic.piece() as L:  # roof
        L.poly([(112, 206), (200, 96), (388, 96), (472, 206)], LEATHER[1])
        L.poly([(112, 206), (200, 96), (240, 96), (170, 206)], LEATHER[2])
        L.line([(112, 206), (472, 206)], WOOD[0], 14)
    with ic.piece() as L:  # base and wheels
        L.line([(130, 396), (456, 396)], WOOD[1], 26)
    for x in (184, 400):
        with ic.piece() as L:
            L.circle((x, 416), 52, WOOD[0], n=18)
            L.circle((x, 416), 34, WOOD[2], n=18)
            L.circle((x, 416), 12, STEEL[1], n=10)


def icon_rider(ic, rng):
    """A horse's head with a bridle."""
    with ic.piece() as L:  # ears
        L.poly([(268, 128), (284, 44), (322, 122)], HORSE[0])
        L.poly([(316, 126), (348, 52), (366, 142)], HORSE[1])
    with ic.piece() as L:  # neck and head
        L.poly([(290, 110), (372, 130), (430, 240), (452, 456), (214, 456), (238, 330), (216, 318)], HORSE[1])
        L.poly([(290, 110), (250, 150), (196, 220), (98, 300), (84, 346), (112, 384), (164, 380), (238, 334), (300, 290), (340, 200)], HORSE[2])
        L.poly([(98, 300), (84, 346), (112, 384), (164, 380), (172, 330)], HORSE[0])
    with ic.piece() as L:  # mane
        L.poly([(306, 100), (384, 118), (446, 226), (474, 400), (426, 350), (418, 290), (386, 262), (382, 206), (344, 180)], MANE)
    with ic.piece() as L:  # eye and nostril
        L.circle((244, 206), 14, (24, 18, 16), n=12)
        L.circle((110, 336), 9, (40, 24, 18), n=10)
    with ic.piece() as L:  # bridle
        L.line([(176, 238), (212, 350)], RED[1], 15)
        L.line([(212, 346), (372, 300)], RED[1], 13)
        L.line([(282, 122), (322, 312)], RED[1], 13)
        L.circle((206, 340), 17, BRASS[2], n=12)


def icon_book(ic, rng):
    """An open ledger with lines and a quill."""
    with ic.piece() as L:
        L.poly([(40, 170), (256, 206), (472, 170), (472, 410), (256, 446), (40, 410)], LEATHER[1])
    with ic.piece() as L:
        L.poly([(62, 146), (160, 144), (256, 190), (256, 420), (160, 378), (62, 384)], PAPER[2])
        L.poly([(450, 146), (352, 144), (256, 190), (256, 420), (352, 378), (450, 384)], PAPER[1])
    with ic.piece(outline=0) as L:
        for k in range(4):
            y = 204 + k * 42
            L.line([(88, y), (154, y), (230, y + 34)], INK, 9)
        for k in range(2):
            y = 296 + k * 42
            L.line([(424, y), (358, y), (282, y + 34)], INK, 9)
    with ic.piece() as L:  # quill
        L.poly([(300, 300), (340, 190), (420, 92), (470, 50), (456, 130), (392, 224)], (236, 238, 244))
        L.poly([(300, 300), (396, 160), (470, 50), (456, 130), (392, 224)], (196, 204, 216))
        L.line([(288, 322), (360, 206)], WOOD[0], 8)


def icon_crossbow(ic, rng):
    def p(u, v):  # u along the stock (to the top right), v across
        s = math.sqrt(0.5)
        return 256 + (u + v) * s, 256 + (-u + v) * s
    with ic.piece() as L:  # string
        L.line([p(120, -176), p(16, 0), p(120, 176)], PAPER[2], 8)
    with ic.piece() as L:  # stock
        L.poly([p(-226, -30), p(-150, -22), p(176, -20), p(176, 20), p(-60, 24), p(-120, 40), p(-226, 40)], WOOD[2])
        L.poly([p(-226, -30), p(-150, -22), p(176, -20), p(176, -4), p(-226, -10)], WOOD[3])
    with ic.piece() as L:  # bow
        limb = [p(118 + 62 * math.sin(math.pi * k / 12), -178 + 356 * k / 12) for k in range(13)]
        for a, b in zip(limb, limb[1:]):
            L.line([a, b], STEEL[1], 28)
        for a, b in zip(limb[1:-1], limb[2:-1]):
            L.line([a, b], STEEL[3], 8)
    with ic.piece() as L:  # bolt
        L.line([p(16, 0), p(214, 0)], WOOD[0], 11)
        L.poly([p(204, -20), p(262, 0), p(204, 20)], STEEL[2])
    with ic.piece() as L:  # trigger
        L.line([p(-70, 30), p(-104, 78)], STEEL[0], 14)


def icon_chainmail(ic, rng):
    """A mail shirt: grey body with rows of rings and a leather collar."""
    shirt = [(176, 92), (336, 92), (446, 150), (478, 262), (398, 292), (376, 244), (384, 446), (128, 446), (136, 244), (114, 292), (34, 262), (66, 150)]
    with ic.piece() as L:
        L.poly(shirt, STEEL[0])
    with ic.piece(outline=0) as L:
        for r in range(11):
            y = 118 + r * 31
            half = 180 if 1 <= r <= 4 else 112
            if r == 0:
                half = 100
            x = 256 - half + (14 if r % 2 else 0)
            while x <= 256 + half:
                if not (r == 4 and 120 < abs(x - 256) < 138):
                    L.circle((x, y), 13.5, STEEL[2], n=12)
                    L.circle((x, y + 2), 7, STEEL[0], n=10)
                x += 29
    with ic.piece() as L:
        L.poly([(176, 88), (256, 150), (336, 88), (312, 78), (256, 116), (200, 78)], LEATHER[1])
    with ic.piece() as L:
        L.line([(130, 372), (382, 372)], LEATHER[1], 28)
        L.poly([(234, 354), (278, 354), (278, 390), (234, 390)], BRASS[2])


def icon_plan(ic, rng):
    """A rolled-out building plan with a house on it."""
    with ic.piece() as L:
        L.poly([(84, 108), (428, 108), (428, 410), (84, 410)], PAPER[1])
        L.poly([(84, 108), (428, 108), (428, 136), (84, 136)], PAPER[0])
    with ic.piece(outline=0) as L:
        house = [(158, 366), (158, 254), (256, 174), (354, 254), (354, 366), (158, 366)]
        L.line(house, INK, 13)
        L.line([(140, 254), (372, 254)], INK, 9)
        L.line([(230, 366), (230, 300), (282, 300), (282, 366)], INK, 10)
        L.line([(116, 180), (116, 366)], RED[1], 7)
        L.line([(104, 180), (128, 180)], RED[1], 7)
        L.line([(104, 366), (128, 366)], RED[1], 7)
    for y in (104, 414):
        with ic.piece() as L:
            L.line([(70, y), (442, y)], PAPER[2], 46)
            L.line([(70, y + 12), (442, y + 12)], PAPER[0], 14)
            L.circle((66, y), 24, WOOD[1], n=12)
            L.circle((446, y), 24, WOOD[1], n=12)


def icon_gears(ic, rng):
    def gear(c, r, teeth, tone, light, turn):
        with ic.piece() as L:
            pts = []
            for k in range(teeth * 4):
                a = turn + math.tau * k / (teeth * 4)
                rr = r if k % 4 in (0, 1) else r * 0.78
                pts.append((c[0] + rr * math.cos(a), c[1] + rr * math.sin(a)))
            L.poly(pts, tone)
            L.circle(c, r * 0.6, light, n=24)
            L.circle(c, r * 0.46, tone, n=24)
        with ic.piece() as L:
            L.circle(c, r * 0.2, WOOD[0], n=14)
    gear((196, 296), 160, 10, STEEL[1], STEEL[2], 0.1)
    gear((376, 150), 104, 8, BRASS[1], BRASS[2], 0.32)


ICONS = [("tech_" + f.__name__[5:], f) for f in (icon_basket, icon_wheelbarrow, icon_ram, icon_rider, icon_book, icon_crossbow, icon_chainmail, icon_plan, icon_gears)]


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


if __name__ == "__main__":
    main()
