"""Generates the icons of the Kraftwerk and of the power warning (0.46) in the style of tools/generate_icons_steam.py.

Usage:  python -I tools/generate_icons_power46.py [output_dir] [preview.png]
  power_plant.png   a brick hall with a copper roof, a brass gear, two chimneys and a glow coil
  no_power.png      the sign over a building without power: a red disc with a struck-through flash
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402
from generate_icons_farm import box  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20264601

BRICK = [(120, 56, 40), (150, 74, 52), (176, 96, 70)]
COPPER = [(132, 72, 44), (176, 102, 64), (206, 136, 92)]
IRON = [(40, 40, 46), (62, 62, 70), (90, 90, 100)]
BRASS = [(150, 112, 40), (214, 172, 80), (240, 206, 120)]
FIRE = [(250, 140, 40), (255, 210, 90)]
SMOKE = [(190, 192, 198), (220, 222, 228)]
STONE = [(110, 108, 102), (140, 138, 130), (168, 166, 158)]
GLOW = [(70, 190, 230), (150, 240, 255)]
RED = [(140, 26, 22), (206, 52, 42)]
FLASH = [(250, 196, 40), (255, 236, 140)]


def icon_plant(ic, rng):
    with ic.piece() as L:
        for k, (x, y, r) in enumerate([(372, 92, 26), (404, 58, 34), (442, 34, 38)]):
            L.circle((x, y), r, SMOKE[k % 2], n=20)
    for x in (330, 412):
        with ic.piece() as L:
            L.poly([(x, 380), (x + 6, 120), (x + 46, 120), (x + 52, 380)], IRON[1])
            L.poly([(x, 120), (x, 100), (x + 52, 100), (x + 52, 120)], BRASS[1])
            L.poly([(x + 3, 220), (x + 49, 220), (x + 50, 236), (x + 2, 236)], BRASS[0])
    with ic.piece() as L:
        box(L, 44, 410, 420, 42, 36, -22, STONE[1], STONE[0], STONE[2])
    with ic.piece() as L:  # boiler house with the fire
        box(L, 300, 300, 160, 112, 26, -16, BRICK[1], BRICK[0], BRICK[2])
        L.poly([(336, 350), (424, 350), (424, 400), (336, 400)], FIRE[0])
        L.poly([(350, 370), (410, 370), (410, 400), (350, 400)], FIRE[1])
    with ic.piece() as L:  # hall
        box(L, 62, 236, 226, 176, 34, -20, BRICK[1], BRICK[0], BRICK[2])
    with ic.piece() as L:  # barrel roof
        pts = [(175 + math.cos(math.pi * k / 16) * 130, 236 - math.sin(math.pi * k / 16) * 92) for k in range(17)]
        L.poly(pts, COPPER[1])
        for k in (4, 8, 12):
            a = math.pi * k / 16
            L.line([(175 + math.cos(a) * 128, 236 - math.sin(a) * 90), (175 + math.cos(a) * 60, 234)], COPPER[0], 6)
    with ic.piece() as L:  # glow coil
        L.poly([(166, 146), (166, 70), (184, 70), (184, 146)], IRON[1])
        for y in (84, 106, 128):
            L.ellipse((175, y), 32, 9, GLOW[1], n=24)
        L.circle((175, 54), 22, GLOW[0], n=24)
        L.circle((170, 48), 9, GLOW[1], n=16)
    cx, cy, r = 176, 330, 70
    with ic.piece() as L:  # gear
        for k in range(10):
            a = math.tau * k / 10
            c, s = math.cos(a), math.sin(a)
            L.poly([(cx + c * (r - 8) - s * 13, cy + s * (r - 8) + c * 13), (cx + c * (r + 18) - s * 10, cy + s * (r + 18) + c * 10),
                    (cx + c * (r + 18) + s * 10, cy + s * (r + 18) - c * 10), (cx + c * (r - 8) + s * 13, cy + s * (r - 8) - c * 13)], BRASS[1])
        L.circle((cx, cy), r, BRASS[1], n=36)
        L.circle((cx, cy), r - 20, BRICK[0], n=36)
        for k in range(3):
            a = math.pi * k / 3 + 0.3
            L.line([(cx - math.cos(a) * (r - 12), cy - math.sin(a) * (r - 12)), (cx + math.cos(a) * (r - 12), cy + math.sin(a) * (r - 12))], BRASS[2], 14)
        L.circle((cx, cy), 18, IRON[1], n=18)


def icon_no_power(ic, rng):
    with ic.piece() as L:
        L.circle((256, 256), 206, RED[0], n=48)
        L.circle((256, 256), 180, (34, 30, 32), n=48)
    with ic.piece() as L:
        L.poly([(288, 104), (166, 276), (244, 276), (214, 410), (346, 224), (266, 224)], FLASH[0])
        L.poly([(280, 128), (190, 262), (226, 262)], FLASH[1])
    with ic.piece() as L:
        L.line([(124, 124), (388, 388)], RED[1], 40)


ICONS = [
    ("power_plant", icon_plant),
    ("no_power", icon_no_power),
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


if __name__ == "__main__":
    main()
