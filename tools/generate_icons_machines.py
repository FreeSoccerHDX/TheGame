"""Generates the icons of roadmap stage 23 (machines): charcoal, stone_brick, furnace, saw.
Simple flat, outlined shapes drawn with Pillow at 4x and downsampled to 128x128 (reproducible).

Usage:  python -I tools/generate_icons_machines.py [output_dir]
Default output: assets/icons next to this tools folder.
"""
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
S = 512
LINE = (28, 24, 22, 255)
W = 14


def canvas():
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    return im, ImageDraw.Draw(im)


def finish(im):
    shadow = Image.new("RGBA", im.size, (0, 0, 0, 0))
    alpha = im.split()[3].point(lambda a: 90 if a > 0 else 0)
    shadow.putalpha(alpha)
    shadow = shadow.filter(ImageFilter.GaussianBlur(10))
    base = Image.new("RGBA", im.size, (0, 0, 0, 0))
    base.alpha_composite(shadow, (8, 14))
    base.alpha_composite(im)
    return base.resize((128, 128), Image.LANCZOS)


def charcoal():
    im, d = canvas()
    pieces = [((120, 250), (300, 200), (330, 330), (150, 380)),
              ((250, 170), (400, 150), (420, 280), (300, 300)),
              ((180, 330), (360, 310), (390, 420), (200, 440))]
    shades = [(52, 48, 50), (70, 66, 68), (40, 37, 39)]
    for poly, c in zip(pieces, shades):
        d.polygon(poly, fill=c + (255,), outline=LINE, width=W)
        d.line([poly[0], poly[2]], fill=(95, 90, 92, 255), width=5)
    d.ellipse((330, 190, 350, 210), fill=(230, 120, 50, 255))
    return finish(im)


def stone_brick():
    im, d = canvas()
    d.polygon([(90, 220), (300, 150), (430, 220), (220, 300)], fill=(196, 120, 92, 255), outline=LINE, width=W)
    d.polygon([(90, 220), (220, 300), (220, 400), (90, 320)], fill=(150, 84, 62, 255), outline=LINE, width=W)
    d.polygon([(220, 300), (430, 220), (430, 320), (220, 400)], fill=(176, 100, 74, 255), outline=LINE, width=W)
    return finish(im)


def furnace():
    im, d = canvas()
    d.rectangle((96, 120, 416, 430), fill=(128, 126, 120, 255), outline=LINE, width=W)
    for y in range(180, 430, 62):
        d.line([(96, y), (416, y)], fill=(90, 88, 84, 255), width=6)
    d.rounded_rectangle((176, 260, 336, 400), radius=50, fill=(40, 22, 14, 255), outline=LINE, width=W)
    d.ellipse((206, 310, 306, 390), fill=(250, 140, 40, 255))
    d.ellipse((230, 335, 282, 385), fill=(255, 220, 110, 255))
    d.rectangle((300, 50, 360, 120), fill=(100, 98, 94, 255), outline=LINE, width=W)
    return finish(im)


def saw():
    im, d = canvas()
    d.rectangle((70, 260, 442, 310), fill=(178, 128, 76, 255), outline=LINE, width=W)
    for x in (100, 400):
        d.rectangle((x - 18, 300, x + 18, 440), fill=(120, 80, 46, 255), outline=LINE, width=W)
    d.pieslice((150, 100, 362, 312), 180, 360, fill=(200, 204, 210, 255), outline=LINE, width=W)
    import math
    for k in range(13):
        a = math.pi + k * math.pi / 12
        x, y = 256 + math.cos(a) * 112, 206 + math.sin(a) * 112
        d.ellipse((x - 9, y - 9, x + 9, y + 9), fill=LINE)
    d.ellipse((236, 186, 276, 226), fill=(90, 92, 96, 255), outline=LINE, width=8)
    return finish(im)


ICONS = [("charcoal", charcoal), ("stone_brick", stone_brick), ("furnace", furnace), ("saw", saw)]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for name, fn in ICONS:
        fn().save(OUT / f"{name}.png", optimize=True)
        print("wrote", name)


if __name__ == "__main__":
    main()
