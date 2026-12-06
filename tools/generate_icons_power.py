"""Generates the build-menu icons of roadmap stage 24 (energy): water_wheel.png, burner_generator.png,
power_pole.png, lamp.png. Simple flat shapes with an outline and a soft shadow, 128x128 RGBA.

Usage:  python -I tools/generate_icons_power.py [output_dir]
"""
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
ARGS = [a for a in sys.argv[1:] if not a.startswith("--")]
OUT = Path(ARGS[0]) if ARGS else ROOT / "assets" / "icons"
S = 4  # supersampling
WOOD, WOOD_D, STONE, IRON, GLOW, WATER, OUTLINE = (170, 120, 70), (96, 64, 38), (140, 138, 130), (80, 84, 92), (255, 222, 120), (70, 140, 200), (30, 22, 16)


def canvas():
    return Image.new("RGBA", (128 * S, 128 * S), (0, 0, 0, 0))


def finish(img, name):
    alpha = img.split()[3]
    shadow = Image.new("RGBA", img.size, (0, 0, 0, 0))
    shadow.putalpha(alpha.point(lambda a: int(a * 0.45)))
    shadow = shadow.filter(ImageFilter.GaussianBlur(4 * S))
    out = Image.new("RGBA", img.size, (0, 0, 0, 0))
    out.alpha_composite(shadow, (3 * S, 4 * S))
    out.alpha_composite(img)
    out.resize((128, 128), Image.LANCZOS).save(OUT / name)


def p(*xy):
    return [v * S for v in xy]


def water_wheel():
    img = canvas()
    d = ImageDraw.Draw(img)
    d.rectangle(p(8, 92, 120, 118), fill=WATER, outline=OUTLINE, width=3 * S)
    d.ellipse(p(20, 14, 108, 102), outline=OUTLINE, fill=WOOD_D, width=4 * S)
    d.ellipse(p(32, 26, 96, 90), fill=(0, 0, 0, 0), outline=WOOD, width=5 * S)
    import math
    for i in range(8):
        a = i * math.pi / 4
        x, y = 64 + 44 * math.cos(a), 58 + 44 * math.sin(a)
        d.line(p(64, 58, x, y), fill=WOOD, width=5 * S)
        d.rectangle(p(x - 6, y - 6, x + 6, y + 6), fill=WOOD, outline=OUTLINE, width=2 * S)
    d.ellipse(p(56, 50, 72, 66), fill=IRON, outline=OUTLINE, width=2 * S)
    finish(img, "water_wheel.png")


def burner_generator():
    img = canvas()
    d = ImageDraw.Draw(img)
    d.rounded_rectangle(p(18, 40, 110, 116), radius=8 * S, fill=IRON, outline=OUTLINE, width=4 * S)
    d.rectangle(p(80, 10, 96, 40), fill=STONE, outline=OUTLINE, width=3 * S)
    d.rounded_rectangle(p(32, 62, 72, 100), radius=4 * S, fill=(60, 30, 16), outline=OUTLINE, width=3 * S)
    d.polygon(p(40, 98, 52, 70, 64, 98), fill=(240, 120, 28))
    d.polygon(p(46, 98, 52, 80, 58, 98), fill=GLOW)
    d.polygon(p(86, 60, 78, 80, 88, 80, 80, 100, 100, 74, 90, 74, 98, 60), fill=GLOW, outline=OUTLINE)
    finish(img, "burner_generator.png")


def power_pole():
    img = canvas()
    d = ImageDraw.Draw(img)
    d.rectangle(p(58, 14, 70, 118), fill=WOOD, outline=OUTLINE, width=3 * S)
    d.rectangle(p(26, 24, 102, 34), fill=WOOD_D, outline=OUTLINE, width=3 * S)
    for x in (32, 64, 96):
        d.ellipse(p(x - 6, 14, x + 6, 26), fill=(230, 230, 236), outline=OUTLINE, width=2 * S)
    d.arc(p(-40, 18, 32, 60), 270, 360, fill=OUTLINE, width=2 * S)
    d.arc(p(96, 18, 168, 60), 180, 270, fill=OUTLINE, width=2 * S)
    finish(img, "power_pole.png")


def power_pylon():
    """0.33: Hochspannungsmast - stone base, tall metal lattice, two cross arms with insulators."""
    img = canvas()
    d = ImageDraw.Draw(img)
    d.rectangle(p(40, 100, 88, 120), fill=STONE, outline=OUTLINE, width=3 * S)
    d.polygon(p(48, 100, 80, 100, 70, 12, 58, 12), fill=(0, 0, 0, 0), outline=OUTLINE)
    d.line(p(48, 100, 58, 12), fill=IRON, width=5 * S)
    d.line(p(80, 100, 70, 12), fill=IRON, width=5 * S)
    for y0, y1 in ((100, 78), (78, 56), (56, 34), (34, 14)):
        w0, w1 = 16 - (100 - y0) * 0.11, 16 - (100 - y1) * 0.11
        d.line(p(64 - w0, y0, 64 + w1, y1), fill=IRON, width=3 * S)
        d.line(p(64 + w0, y0, 64 - w1, y1), fill=IRON, width=3 * S)
    for y, half in ((26, 40), (46, 32)):
        d.rectangle(p(64 - half, y, 64 + half, y + 6), fill=IRON, outline=OUTLINE, width=2 * S)
        for x in (64 - half + 4, 64 + half - 4):
            d.rectangle(p(x - 3, y + 6, x + 3, y + 16), fill=(230, 230, 236), outline=OUTLINE, width=2 * S)
    finish(img, "power_pylon.png")


def lamp():
    img = canvas()
    d = ImageDraw.Draw(img)
    d.ellipse(p(20, 8, 108, 96), fill=(255, 236, 150, 90))
    d.rectangle(p(58, 60, 70, 112), fill=IRON, outline=OUTLINE, width=3 * S)
    d.rectangle(p(40, 108, 88, 120), fill=STONE, outline=OUTLINE, width=3 * S)
    d.polygon(p(40, 30, 88, 30, 78, 62, 50, 62), fill=GLOW, outline=OUTLINE, width=3 * S)
    d.rectangle(p(44, 22, 84, 30), fill=IRON, outline=OUTLINE, width=3 * S)
    finish(img, "lamp.png")


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    if "--pylon" in sys.argv:  # 0.33: only the new icon (the others stay byte-identical)
        power_pylon()
        print("wrote power_pylon.png to", OUT)
    else:
        water_wheel(); burner_generator(); power_pole(); power_pylon(); lamp()
        print("wrote 5 icons to", OUT)
