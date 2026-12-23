"""Generates the icons of roadmap stage 23 (machines): charcoal and stone_brick.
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
    """Three hewn blocks of grey stone, one on top of two."""
    im, d = canvas()

    def block(x, y, w, h, dx, dy, tint):
        """Front face (x, y, w, h), top and right side going back by (dx, -dy)."""
        def c(r, g, b):
            return (r + tint, g + tint, b + tint, 255)
        d.polygon([(x, y), (x + dx, y - dy), (x + w + dx, y - dy), (x + w, y)], fill=c(188, 188, 184), outline=LINE, width=W)
        d.polygon([(x + w, y), (x + w + dx, y - dy), (x + w + dx, y + h - dy), (x + w, y + h)], fill=c(98, 100, 106), outline=LINE, width=W)
        d.polygon([(x, y), (x + w, y), (x + w, y + h), (x, y + h)], fill=c(142, 143, 146), outline=LINE, width=W)
        # Hewn edge: a light bevel above and left, chisel marks.
        d.line([(x + 14, y + h - 16), (x + 14, y + 14), (x + w - 14, y + 14)], fill=c(172, 173, 174), width=9)
        for fx, fy, fl in ((0.30, 0.42, 26), (0.62, 0.66, 32), (0.72, 0.36, 18)):
            d.line([(x + w * fx, y + h * fy), (x + w * fx + fl, y + h * fy + 8)], fill=c(108, 110, 114), width=8)

    block(48, 300, 176, 120, 62, 50, -4)
    block(236, 300, 176, 120, 62, 50, 6)
    block(136, 172, 176, 120, 62, 50, 12)
    return finish(im)


ICONS = [("charcoal", charcoal), ("stone_brick", stone_brick)]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for name, fn in ICONS:
        fn().save(OUT / f"{name}.png", optimize=True)
        print("wrote", name)


if __name__ == "__main__":
    main()
