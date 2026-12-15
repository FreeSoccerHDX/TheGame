"""Draws the Gnomeworks logo (0.40): a gnome's pointed hat, nose and beard in front of a golden gear.

Writes (own drawing, no external sources; needs Pillow):
  assets/logo.png   512x512, transparent: main menu, loading screen
  assets/icon.png   256x256, the logo on the dark rounded tile: window and project icon
  assets/icon.ico   16..256 px: the exe
  tools/dist/linux/icons/<n>.png   16..512 px: the hicolor icons of the Linux build (0.42, drawn at each size)
Usage: python tools/generate_logo.py [--linux-icons]   (--linux-icons: only the Linux icons)
"""
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ASSETS = Path(__file__).resolve().parent.parent / "assets"
LINUX_ICONS = Path(__file__).resolve().parent / "dist" / "linux" / "icons"
LINUX_SIZES = (16, 24, 32, 48, 64, 128, 256, 512)
SS = 4  # supersampling
GOLD, GOLD_DARK, GOLD_LIGHT = (214, 158, 64), (150, 102, 38), (242, 198, 108)
HAT, HAT_DARK, HAT_LIGHT = (196, 62, 48), (142, 38, 34), (226, 98, 74)
BAND, BAND_DARK = (84, 58, 40), (58, 40, 28)
BEARD, BEARD_SHADE = (244, 240, 230), (206, 204, 200)
SKIN, SKIN_DARK = (236, 178, 138), (206, 140, 104)
TILE, TILE_EDGE = (31, 75, 102), (20, 50, 70)


def gear(d, cx, cy, r, teeth, fill, hole=None):
    pts = []
    for k in range(teeth):
        a = 2 * math.pi * k / teeth
        w = math.pi / teeth
        for da, rr in ((-w * 0.95, r * 0.84), (-w * 0.62, r), (w * 0.62, r), (w * 0.95, r * 0.84)):
            pts.append((cx + math.cos(a + da) * rr, cy + math.sin(a + da) * rr))
    d.polygon(pts, fill=fill)
    if hole:
        d.ellipse((cx - hole, cy - hole, cx + hole, cy + hole), fill=(0, 0, 0, 0))


def curve(p0, p1, p2, n=40):
    """Quadratic Bezier."""
    return [((1 - t) ** 2 * p0[0] + 2 * (1 - t) * t * p1[0] + t * t * p2[0],
             (1 - t) ** 2 * p0[1] + 2 * (1 - t) * t * p1[1] + t * t * p2[1]) for t in (i / n for i in range(n + 1))]


def logo(size=512):
    s = size * SS
    u = s / 512.0
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    P = lambda *pts: [(x * u, y * u) for x, y in pts]
    S = lambda pts: [(x * u, y * u) for x, y in pts]

    # gear behind the gnome
    gear(d, 256 * u, 300 * u, 204 * u, 12, GOLD_DARK)
    gear(d, 256 * u, 294 * u, 198 * u, 12, GOLD)
    d.ellipse((110 * u, 148 * u, 402 * u, 440 * u), fill=GOLD_LIGHT)
    d.ellipse((118 * u, 156 * u, 394 * u, 432 * u), fill=GOLD_DARK)
    d.ellipse((124 * u, 164 * u, 388 * u, 432 * u), fill=TILE_EDGE)

    # beard: one big drop with a lighter front and a few cuts
    d.polygon(S(curve((150, 300), (140, 420), (256, 492))) + S(curve((256, 492), (372, 420), (362, 300))), fill=BEARD_SHADE)
    d.polygon(S(curve((162, 296), (160, 408), (256, 474))) + S(curve((256, 474), (352, 408), (350, 296))), fill=BEARD)
    for x, y0, y1 in ((206, 372, 426), (256, 388, 452), (306, 372, 426)):
        d.line(P((x, y0), (256 + (x - 256) * 0.8, y1)), fill=BEARD_SHADE, width=int(7 * u))
    # moustache and nose
    d.polygon(S(curve((256, 330), (200, 322), (172, 356))) + S(curve((172, 356), (220, 372), (256, 346))), fill=(255, 253, 246))
    d.polygon(S(curve((256, 330), (312, 322), (340, 356))) + S(curve((340, 356), (292, 372), (256, 346))), fill=(255, 253, 246))
    d.ellipse((220 * u, 300 * u, 292 * u, 366 * u), fill=SKIN_DARK)
    d.ellipse((220 * u, 296 * u, 292 * u, 360 * u), fill=SKIN)
    d.ellipse((232 * u, 318 * u, 258 * u, 338 * u), fill=(250, 206, 172))

    # hat: pointed, the tip bends to the right
    outline = S(curve((126, 290), (196, 150), (232, 48))) + S(curve((232, 48), (292, 6), (368, 72))) \
        + S(curve((368, 72), (318, 70), (312, 104))) + S(curve((312, 104), (340, 210), (386, 290)))
    d.polygon(outline, fill=HAT)
    d.polygon(S(curve((262, 290), (300, 190), (300, 60))) + S(curve((300, 60), (336, 50), (368, 72)))
              + S(curve((368, 72), (318, 70), (312, 104))) + S(curve((312, 104), (340, 210), (386, 290))), fill=HAT_DARK)
    d.polygon(S(curve((158, 270), (214, 160), (240, 62))) + S(curve((240, 62), (232, 170), (196, 270))), fill=HAT_LIGHT)
    d.ellipse((346 * u, 50 * u, 392 * u, 96 * u), fill=GOLD)
    d.ellipse((354 * u, 56 * u, 372 * u, 74 * u), fill=GOLD_LIGHT)
    # band with a small gear as buckle
    d.polygon(S(curve((120, 262), (256, 300), (392, 262))) + S(curve((398, 300), (256, 344), (114, 300))), fill=BAND_DARK)
    d.polygon(S(curve((122, 256), (256, 294), (390, 256))) + S(curve((395, 290), (256, 332), (117, 290))), fill=BAND)
    gear(d, 256 * u, 298 * u - 4 * u, 30 * u, 8, GOLD)
    d.ellipse((246 * u, 284 * u, 266 * u, 304 * u), fill=BAND_DARK)
    return img.resize((size, size), Image.LANCZOS)


def icon(size=256):
    s = size * SS
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    m, r = s * 0.02, s * 0.2
    d.rounded_rectangle((m, m, s - m, s - m), radius=r, fill=TILE_EDGE)
    d.rounded_rectangle((m * 2, m * 2, s - m * 2, s - m * 2.6), radius=r * 0.92, fill=TILE)
    img = img.resize((size, size), Image.LANCZOS)
    inner = int(size * 0.90)
    top = logo(512).resize((inner, inner), Image.LANCZOS)
    shadow = Image.new("RGBA", img.size, (0, 0, 0, 0))
    off = (size - inner) // 2
    shadow.paste((8, 20, 28, 120), (off, off + size // 64), top.split()[3])
    img = Image.alpha_composite(img, shadow.filter(ImageFilter.GaussianBlur(size / 64)))
    img.alpha_composite(top, (off, off))
    return img


def linux_icons():
    LINUX_ICONS.mkdir(parents=True, exist_ok=True)
    for n in LINUX_SIZES:
        icon(n).save(LINUX_ICONS / f"{n}.png", optimize=True)
    print("wrote", len(LINUX_SIZES), "Linux icons ->", LINUX_ICONS)


def main():
    import sys
    linux_icons()
    if "--linux-icons" in sys.argv:
        return
    logo().save(ASSETS / "logo.png", optimize=True)
    i = icon()
    i.save(ASSETS / "icon.png", optimize=True)
    i.save(ASSETS / "icon.ico", sizes=[(n, n) for n in (16, 24, 32, 48, 64, 128, 256)])
    print("wrote logo.png, icon.png, icon.ico ->", ASSETS)


if __name__ == "__main__":
    main()
