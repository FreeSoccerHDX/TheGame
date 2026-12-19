"""Icons of the hero's three orders (0.45): order_rally.png, order_charge.png, order_hold.png.

Usage (from the project root): python tools/generate_icons_leader45.py
128x128, transparent, the look of the ability icons (generate_icons_heroskills.py). Pure PIL, deterministic.
"""
import math
import os
from PIL import Image, ImageDraw
from generate_icons_heroskills import OUT, canvas, glow_disc, shadow

WOOD = (120, 84, 50, 255)
DARK = (52, 40, 30, 255)


def rally():
    img = glow_disc((240, 196, 80))
    fig = canvas()
    d = ImageDraw.Draw(fig)
    d.line([(52, 20), (52, 106)], fill=WOOD, width=8)
    cloth = [(56, 22), (102, 32), (88, 46), (104, 62), (56, 64)]
    d.polygon(cloth, fill=(236, 176, 52, 255))
    d.line(cloth + [cloth[0]], fill=DARK, width=4)
    # three arrows running in to the flag
    for ang in (150, 30, 90):
        a = math.radians(ang)
        x, y = 52 + math.cos(a) * 46, 92 + math.sin(a) * 26
        tx, ty = 52 + math.cos(a) * 16, 92 + math.sin(a) * 9
        d.line([(x, y), (tx, ty)], fill=(255, 240, 200, 255), width=7)
    d.ellipse((42, 98, 62, 110), fill=DARK)
    img.alpha_composite(shadow(fig))
    return img


def charge():
    img = glow_disc((232, 92, 62))
    fig = canvas()
    d = ImageDraw.Draw(fig)
    for sx in (1, -1):
        def p(x, y):
            return (64 + sx * x, y)
        blade = [p(-38, 98), p(-30, 106), p(40, 34), p(44, 18), p(28, 22)]
        d.polygon(blade, fill=(214, 220, 230, 255))
        d.line(blade + [blade[0]], fill=DARK, width=3)
        d.line([p(-38, 78), p(-14, 102)], fill=(214, 164, 66, 255), width=8)
        d.line([p(-30, 92), p(-44, 108)], fill=WOOD, width=9)
    img.alpha_composite(shadow(fig))
    return img


def hold():
    img = glow_disc((92, 156, 226))
    fig = canvas()
    d = ImageDraw.Draw(fig)
    shield = [(64, 16), (102, 28), (100, 68), (86, 94), (64, 112), (42, 94), (28, 68), (26, 28)]
    d.polygon(shield, fill=(74, 124, 190, 255))
    d.polygon([(64, 16), (102, 28), (100, 68), (86, 94), (64, 112)], fill=(98, 152, 216, 255))
    d.line(shield + [shield[0]], fill=(214, 222, 234, 255), width=7)
    d.line([(64, 30), (64, 96)], fill=(236, 206, 110, 255), width=8)
    d.line([(40, 54), (88, 54)], fill=(236, 206, 110, 255), width=8)
    img.alpha_composite(shadow(fig))
    return img


if __name__ == "__main__":
    for name, make in (("order_rally", rally), ("order_charge", charge), ("order_hold", hold)):
        make().save(os.path.join(OUT, name + ".png"))
