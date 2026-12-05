"""Hero progression icons (0.16): equipment items and the two ability icons of the HUD.

Usage (from the project root): python tools/generate_icons_heroskills.py
Writes assets/icons/hide_cap.png, hide_vest.png, wolf_tooth_amulet.png, lucky_charm.png,
ability_warcry.png and ability_whirl.png (128x128, transparent). Pure PIL, deterministic.
"""
import math
import os
from PIL import Image, ImageDraw, ImageFilter

SIZE = 128
OUT = os.path.join(os.path.dirname(__file__), "..", "assets", "icons")

FUR = (138, 104, 72)
FUR_DARK = (92, 66, 44)
FUR_LIGHT = (178, 142, 104)
STRAP = (70, 48, 32)
BONE = (236, 228, 206)
FLINT = (88, 92, 104)


def canvas():
    return Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))


def shadow(img, blur=5, offset=(0, 4), alpha=110):
    a = img.split()[3]
    sh = Image.new("RGBA", img.size, (0, 0, 0, 0))
    sh.putalpha(a.point(lambda v: min(alpha, v)))
    sh = sh.filter(ImageFilter.GaussianBlur(blur))
    out = canvas()
    out.alpha_composite(sh, offset)
    out.alpha_composite(img)
    return out


def fur_strokes(d, box, colour, n=60, seed=1):
    x0, y0, x1, y1 = box
    s = seed
    for i in range(n):
        s = (s * 1103515245 + 12345) & 0x7FFFFFFF
        x = x0 + (s % 1000) / 1000 * (x1 - x0)
        s = (s * 1103515245 + 12345) & 0x7FFFFFFF
        y = y0 + (s % 1000) / 1000 * (y1 - y0)
        d.line([(x, y), (x + 3, y + 6)], fill=colour + (150,), width=2)


def hide_cap():
    img = canvas()
    d = ImageDraw.Draw(img)
    d.pieslice((20, 26, 108, 118), 180, 360, fill=FUR + (255,), outline=FUR_DARK + (255,), width=4)
    fur_strokes(d, (28, 34, 100, 70), FUR_DARK, 70, 3)
    fur_strokes(d, (28, 34, 100, 70), FUR_LIGHT, 40, 7)
    d.rounded_rectangle((14, 64, 114, 84), radius=10, fill=FUR_LIGHT + (255,), outline=FUR_DARK + (255,), width=4)
    fur_strokes(d, (18, 66, 110, 80), FUR, 40, 11)
    # two small ears of the wolf pelt
    d.polygon([(34, 40), (40, 18), (52, 34)], fill=FUR_DARK + (255,))
    d.polygon([(76, 34), (88, 18), (94, 40)], fill=FUR_DARK + (255,))
    return shadow(img)


def hide_vest():
    img = canvas()
    d = ImageDraw.Draw(img)
    body = [(30, 22), (50, 16), (64, 30), (78, 16), (98, 22), (106, 52), (96, 56), (98, 112), (30, 112), (32, 56), (22, 52)]
    d.polygon(body, fill=FUR + (255,), outline=FUR_DARK + (255,))
    d.line(body + [body[0]], fill=FUR_DARK + (255,), width=4)
    fur_strokes(d, (34, 30, 94, 108), FUR_DARK, 110, 5)
    fur_strokes(d, (34, 30, 94, 108), FUR_LIGHT, 60, 9)
    d.line([(64, 30), (64, 112)], fill=STRAP + (255,), width=4)
    for y in (48, 68, 88):
        d.line([(54, y), (74, y + 4)], fill=STRAP + (255,), width=5)
        d.line([(74, y), (54, y + 4)], fill=STRAP + (255,), width=5)
    d.rectangle((30, 96, 98, 104), fill=STRAP + (255,))
    return shadow(img)


def tooth(d, cx, cy, ang, length=26, width=9):
    dx, dy = math.sin(ang), math.cos(ang)
    px, py = -dy, dx
    tip = (cx + dx * length, cy + dy * length)
    a = (cx + px * width / 2, cy + py * width / 2)
    b = (cx - px * width / 2, cy - py * width / 2)
    d.polygon([a, tip, b], fill=BONE + (255,), outline=(160, 150, 128, 255))


def wolf_tooth_amulet():
    img = canvas()
    d = ImageDraw.Draw(img)
    d.arc((16, 4, 112, 92), 20, 160, fill=STRAP + (255,), width=5)
    pts = []
    for i in range(7):
        a = math.radians(30 + i * 20)
        pts.append((64 + math.cos(a) * 46, 48 + math.sin(a) * 44))
    for i, (x, y) in enumerate(pts):
        ang = math.atan2(x - 64, y - 48)
        length = 30 if i == 3 else 22
        tooth(d, x, y, ang, length, 11 if i == 3 else 9)
        d.ellipse((x - 4, y - 4, x + 4, y + 4), fill=STRAP + (255,))
    return shadow(img)


def lucky_charm():
    img = canvas()
    d = ImageDraw.Draw(img)
    d.line([(64, 8), (64, 30)], fill=STRAP + (255,), width=4)
    d.arc((30, 0, 98, 40), 200, 340, fill=STRAP + (255,), width=4)
    d.ellipse((24, 26, 104, 112), fill=(150, 112, 70, 255), outline=(96, 68, 40, 255), width=4)
    d.ellipse((34, 36, 94, 102), outline=(112, 80, 48, 255), width=3)
    # a flint chip set in the middle
    chip = [(64, 44), (82, 62), (76, 88), (56, 92), (44, 70)]
    d.polygon(chip, fill=FLINT + (255,), outline=(52, 56, 66, 255))
    d.line([(58, 54), (70, 82)], fill=(140, 146, 160, 255), width=2)
    hl = canvas()
    ImageDraw.Draw(hl).ellipse((36, 34, 70, 58), fill=(255, 255, 255, 40))
    img.alpha_composite(hl.filter(ImageFilter.GaussianBlur(5)))
    return shadow(img)


def glow_disc(colour):
    img = canvas()
    halo = canvas()
    ImageDraw.Draw(halo).ellipse((8, 8, 120, 120), fill=colour + (90,))
    img.alpha_composite(halo.filter(ImageFilter.GaussianBlur(8)))
    return img


def ability_warcry():
    img = glow_disc((240, 186, 76))
    d = ImageDraw.Draw(img)
    # a horn sounding, with sound arcs
    horn = [(18, 78), (60, 58), (92, 30), (104, 44), (76, 76), (26, 92)]
    d.polygon(horn, fill=(222, 196, 150, 255), outline=(120, 92, 56, 255))
    d.line(horn + [horn[0]], fill=(120, 92, 56, 255), width=3)
    for i, r in enumerate((14, 24, 34)):
        d.arc((98 - r, 37 - r, 98 + r, 37 + r), 250, 350, fill=(255, 226, 140, 255 - i * 50), width=5)
    d.line([(40, 70), (46, 86)], fill=(120, 92, 56, 255), width=3)
    d.line([(60, 60), (68, 76)], fill=(120, 92, 56, 255), width=3)
    return img


def ability_whirl():
    img = glow_disc((230, 100, 80))
    d = ImageDraw.Draw(img)
    for i in range(3):
        a0 = i * 120
        d.arc((22, 22, 106, 106), a0, a0 + 80, fill=(255, 210, 190, 255), width=7)
        d.arc((36, 36, 92, 92), a0 + 40, a0 + 110, fill=(255, 160, 130, 220), width=5)
    # club in the middle
    d.line([(52, 82), (76, 46)], fill=(120, 84, 52, 255), width=9)
    d.ellipse((66, 34, 86, 54), fill=(140, 100, 64, 255), outline=(90, 60, 36, 255), width=3)
    return img


def main():
    os.makedirs(OUT, exist_ok=True)
    for name, fn in (("hide_cap", hide_cap), ("hide_vest", hide_vest), ("wolf_tooth_amulet", wolf_tooth_amulet),
                     ("lucky_charm", lucky_charm), ("ability_warcry", ability_warcry), ("ability_whirl", ability_whirl)):
        fn().save(os.path.join(OUT, name + ".png"))
        print("wrote", name + ".png")


if __name__ == "__main__":
    main()
