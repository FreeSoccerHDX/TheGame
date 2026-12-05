"""Generates the game's mouse cursors (0.13): brass, leather and flint in the faceted style of
the item icons (tools/generate_icons.py), with a dark outline and a soft shadow so they read on
grass, snow and the dark UI panels alike.

Usage:  python -I tools/generate_cursors.py [output_dir]
Default output: assets/cursors next to this tools folder, plus docs/cursors_preview.png.

Every cursor is drawn on a 32-unit grid at 16x (512 px) and downscaled with LANCZOS to the sizes
in SIZES (<name>_<size>.png). src/UI/GameCursor.cs picks the size from the UI scale and holds the
hotspots; HOTSPOTS below must stay in step with it (units of the 32 grid).
"""
import math
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "cursors"
PREVIEW = ROOT / "docs" / "cursors_preview.png"

GRID = 32
K = 16                    # drawing pixels per grid unit
S = GRID * K              # 512
SIZES = (32, 40, 48, 64)  # Godot custom cursors must be <= 256 px

OUTLINE = (27, 20, 16)    # #1b1410, as the icons
UI_BG = (16, 32, 42)      # #10202a, the panel colour
BRASS = [(150, 98, 34), (206, 152, 58), (238, 196, 104), (255, 232, 168)]
LEATHER = [(104, 66, 36), (150, 100, 56), (190, 138, 82), (222, 178, 120)]
WOOD = [(96, 60, 32), (146, 98, 54), (186, 136, 80)]
FLINT = [(34, 42, 58), (54, 66, 88), (80, 96, 124), (140, 160, 190)]
IRON = [(70, 74, 80), (112, 118, 126), (160, 166, 172), (214, 218, 222)]
TEAL = [(28, 74, 96), (66, 148, 189), (110, 190, 226)]   # UiTheme.Accent family
RED = [(120, 28, 24), (198, 64, 52), (236, 110, 92)]
SAND = (236, 198, 120)

# Hotspots in grid units (x, y); GameCursor.cs has the same table.
HOTSPOTS = {
    "arrow": (3, 2), "hand": (12, 2), "grab": (15, 5), "ibeam": (16, 16), "move": (16, 16),
    "busy": (3, 2), "wait": (16, 16), "forbidden": (16, 16), "axe": (3, 15), "pickaxe": (7, 7),
    "hammer": (7, 7), "movehere": (8, 29), "build_blocked": (3, 2),
    "resize_h": (16, 16), "resize_v": (16, 16), "resize_d1": (16, 16), "resize_d2": (16, 16),
    "attack": (3, 3),
}


# ---------------------------------------------------------------- drawing helpers (grid units)
class Pen:
    def __init__(self):
        self.im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
        self.d = ImageDraw.Draw(self.im)

    @staticmethod
    def _p(pts):
        return [(x * K, y * K) for x, y in pts]

    def poly(self, pts, fill, line=None, w=0.45):
        self.d.polygon(self._p(pts), fill=fill)
        if line:
            p = self._p(pts)
            self.d.line(p + [p[0]], fill=line, width=max(1, int(w * K)), joint="curve")

    def line(self, pts, color, w):
        self.d.line(self._p(pts), fill=color, width=int(w * K), joint="curve")
        r = w * K / 2
        for x, y in self._p(pts):
            self.d.ellipse([x - r, y - r, x + r, y + r], fill=color)

    def circle(self, c, r, fill, line=None, w=0.45):
        x, y = c[0] * K, c[1] * K
        self.d.ellipse([x - r * K, y - r * K, x + r * K, y + r * K], fill=fill,
                       outline=line, width=int(w * K) if line else 0)

    def rrect(self, x0, y0, x1, y1, r, fill, line=None, w=0.45):
        self.d.rounded_rectangle([x0 * K, y0 * K, x1 * K, y1 * K], radius=r * K, fill=fill,
                                 outline=line, width=int(w * K) if line else 0)


def thick(a, b, w):
    """Quad of a bar from a to b with width w."""
    dx, dy = b[0] - a[0], b[1] - a[1]
    n = math.hypot(dx, dy) or 1
    nx, ny = -dy / n * w / 2, dx / n * w / 2
    return [(a[0] + nx, a[1] + ny), (b[0] + nx, b[1] + ny), (b[0] - nx, b[1] - ny), (a[0] - nx, a[1] - ny)]


def finish(art, outline=1.25):
    """Outer outline (dilated silhouette), soft drop shadow, art on top."""
    a = art.getchannel("A")
    grown = a.filter(ImageFilter.GaussianBlur(outline * K * 0.55)).point(lambda v: 255 if v > 8 else 0)
    grown = grown.filter(ImageFilter.GaussianBlur(K * 0.15))
    out = Image.new("RGBA", (S, S), OUTLINE + (0,))
    out.putalpha(grown)
    shadow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    moved = Image.new("L", (S, S), 0)
    moved.paste(grown, (int(0.9 * K), int(1.3 * K)))
    sh_a = moved.filter(ImageFilter.GaussianBlur(K * 0.9))
    shadow.putalpha(sh_a.point(lambda v: int(v * 0.45)))
    im = Image.alpha_composite(shadow, out)
    return Image.alpha_composite(im, art)


# ---------------------------------------------------------------- cursor drawings
ARROW = [(3, 2), (3, 24), (8.6, 19), (12.4, 27.6), (16.2, 26), (12.6, 17.6), (19.6, 17.4)]


def arrow(p, ox=0.0, oy=0.0):
    pts = [(x + ox, y + oy) for x, y in ARROW]
    p.poly(pts, BRASS[1])
    tip, notch = pts[0], (10.6 + ox, 18.3 + oy)
    p.poly([tip, pts[1], pts[2], notch], BRASS[2])          # lit left facet
    p.poly([tip, (4.6 + ox, 6.2 + oy), (4.6 + ox, 19.5 + oy)], BRASS[3])  # highlight sliver
    p.poly([notch, pts[3], pts[4], pts[5]], BRASS[0])        # shaded tail facet
    p.line([tip, notch], BRASS[0], 0.35)


def c_arrow(p):
    arrow(p)


def glove_finger(p, x0, y0, x1, y1):
    p.rrect(x0, y0, x1, y1, (x1 - x0) / 2, LEATHER[2], OUTLINE, 0.4)
    p.rrect(x0 + 0.8, y0 + 0.9, x0 + 1.8, y1 - 1.2, 0.5, LEATHER[3])


def cuff(p, x0, y0, x1, y1):
    p.rrect(x0, y0, x1, y1, 1.0, TEAL[1], OUTLINE, 0.4)
    p.rrect(x0 + 0.8, y0 + 0.7, x1 - 0.8, y0 + 1.6, 0.4, TEAL[2])


def c_hand(p):
    p.rrect(7.5, 12, 24.5, 26.5, 4.5, LEATHER[1], OUTLINE, 0.4)     # palm
    for x0, y0 in ((14.6, 11.2), (18.0, 12.0), (21.2, 13.2)):        # curled fingers
        p.rrect(x0, y0, x0 + 3.6, y0 + 6.2, 1.8, LEATHER[2], OUTLINE, 0.4)
    glove_finger(p, 9.8, 1.4, 14.6, 17)                               # index finger
    p.d.ellipse([3.6 * K, 15.4 * K, 11 * K, 21.6 * K], fill=LEATHER[2], outline=OUTLINE, width=int(0.4 * K))  # thumb
    p.rrect(9.6, 19, 13.5, 24.5, 1.6, LEATHER[3])                     # light on the palm
    cuff(p, 8.5, 25, 23.5, 30)


def c_grab(p):
    p.rrect(7, 14, 25, 27, 5, LEATHER[1], OUTLINE, 0.4)              # palm
    for x0, y0, y1 in ((8.0, 6.2, 17), (12.2, 3.0, 16), (16.4, 3.6, 16), (20.6, 6.6, 17)):
        glove_finger(p, x0, y0, x0 + 4.2, y1)
    p.d.ellipse([2.2 * K, 15.2 * K, 9.6 * K, 21 * K], fill=LEATHER[2], outline=OUTLINE, width=int(0.4 * K))
    p.rrect(10, 18, 15, 23, 1.8, LEATHER[3])
    cuff(p, 8, 25.4, 24, 30.2)


def c_ibeam(p):
    p.rrect(14.4, 4, 17.6, 28, 0.6, BRASS[1])
    p.rrect(14.4, 4, 15.8, 28, 0.6, BRASS[2])
    for y in (3, 26.4):
        p.rrect(10.5, y, 21.5, y + 2.6, 1.2, BRASS[2])
        p.rrect(10.5, y + 1.5, 21.5, y + 2.6, 0.8, BRASS[0])


def arrowhead(p, c, ang, length, half, shaft, shaft_w=2.6, cols=BRASS):
    """Arrow from c pointing at angle ang (radians) with a shaft of length shaft behind the head."""
    dx, dy = math.cos(ang), math.sin(ang)
    nx, ny = -dy, dx
    tip = (c[0] + dx * (shaft + length), c[1] + dy * (shaft + length))
    base = (c[0] + dx * shaft, c[1] + dy * shaft)
    p.poly(thick(c, (base[0] + dx * 0.5, base[1] + dy * 0.5), shaft_w), cols[1])
    l = (base[0] + nx * half, base[1] + ny * half)
    r = (base[0] - nx * half, base[1] - ny * half)
    p.poly([tip, l, r], cols[1])
    lit = l if (nx * -0.6 + ny * -0.8) > 0 else r
    p.poly([tip, lit, base], cols[2])


def c_move(p):
    for k in range(4):
        arrowhead(p, (16, 16), k * math.pi / 2, 6.2, 4.6, 7.4)
    p.circle((16, 16), 3.1, BRASS[2], OUTLINE, 0.4)
    p.circle((15.4, 15.4), 1.2, BRASS[3])


def hourglass(p, cx, cy, s):
    """Wooden hourglass of height ~22*s around (cx, cy)."""
    def q(x, y):
        return cx + x * s, cy + y * s
    p.poly([q(-6.2, -9), q(6.2, -9), q(0.9, 0), q(6.2, 9), q(-6.2, 9), q(-0.9, 0)], (196, 222, 232), OUTLINE, 0.4)
    p.poly([q(-3.2, -3.4), q(3.2, -3.4), q(0.5, 0), q(-0.5, 0)], SAND)
    p.poly([q(-5.2, 8.4), q(5.2, 8.4), q(0, 3.6)], SAND)
    p.line([q(0, 0), q(0, 7.5)], SAND, 0.5 * s)
    for y in (-10.6, 10.6):
        p.rrect(*q(-8, y - 1.6), *q(8, y + 1.6), 0.9 * s, WOOD[1], OUTLINE, 0.4)
        p.rrect(*q(-7.2, y - 1.0), *q(7.2, y - 0.2), 0.4 * s, WOOD[2])
    for x in (-6.8, 6.8):
        p.line([q(x, -9.5), q(x, 9.5)], WOOD[0], 1.2 * s)


def c_wait(p):
    hourglass(p, 16, 16, 1.15)


def c_busy(p):
    arrow(p)
    hourglass(p, 23.5, 22.5, 0.62)


def forbidden(p, cx, cy, r, ring):
    p.circle((cx, cy), r, RED[1])
    p.circle((cx, cy), r - ring, (0, 0, 0, 0))
    a = math.radians(45)
    dx, dy = math.cos(a) * (r - ring * 0.5), math.sin(a) * (r - ring * 0.5)
    p.poly(thick((cx - dx, cy - dy), (cx + dx, cy + dy), ring * 0.95), RED[1])
    p.d.arc([(cx - r + ring * 0.3) * K, (cy - r + ring * 0.3) * K, (cx + r - ring * 0.3) * K, (cy + r - ring * 0.3) * K],
            200, 250, fill=RED[2], width=int(ring * 0.35 * K))


def c_forbidden(p):
    forbidden(p, 16, 16, 12, 3.6)


def c_build_blocked(p):
    arrow(p)
    forbidden(p, 23, 23, 7, 2.4)


def handle(p, a, b, w=3.0):
    p.poly(thick(a, b, w), WOOD[1], OUTLINE, 0.4)
    p.poly(thick((a[0] - 0.5, a[1] + 0.2), (b[0] - 0.5, b[1] + 0.2), w * 0.3), WOOD[2])


def along(t, u, v, a, b):
    """Point t + a*u + b*v (grid units)."""
    return (t[0] + a * u[0] + b * v[0], t[1] + a * u[1] + b * v[1])


D = 1 / math.sqrt(2)
UP_LEFT, DOWN_LEFT = (-D, -D), (-D, D)


def c_axe(p):
    t = (10.5, 9.0)  # top of the handle; the blade fans out to the lower left
    handle(p, (t[0] - 1.2, t[1] - 1.2), (27.5, 28))
    p.poly(thick((23.2, 23.4), (25.6, 26), 3.4), LEATHER[0])            # grip wrap
    edge = [along(t, UP_LEFT, DOWN_LEFT, a, b) for a, b in ((3.4, 8.6), (2.2, 9.9), (0.0, 10.4), (-2.4, 10.0), (-4.6, 8.8))]
    root = [along(t, UP_LEFT, DOWN_LEFT, -3.6, 1.0), along(t, UP_LEFT, DOWN_LEFT, 1.4, 1.0)]
    blade = [root[1]] + edge + [root[0]]
    p.poly(blade, FLINT[1], OUTLINE, 0.4)
    p.poly([root[1], edge[0], edge[1], edge[2], along(t, UP_LEFT, DOWN_LEFT, -0.4, 4.0)], FLINT[2])  # lit facet
    p.line([along(t, UP_LEFT, DOWN_LEFT, a, b) for a, b in ((2.6, 8.8), (1.4, 9.6), (-0.4, 9.8), (-2.2, 9.4))], FLINT[3], 0.7)
    p.poly(thick(along(t, UP_LEFT, DOWN_LEFT, 1.8, 0.4), along(t, UP_LEFT, DOWN_LEFT, -3.8, 0.4), 2.2), LEATHER[1], OUTLINE, 0.3)


def c_pickaxe(p):
    m = (11.6, 11.6)  # head centre on the handle
    handle(p, (m[0] + 0.6, m[1] + 0.6), (28, 28))
    across = (D, -D)
    outer, inner = [], []
    n = 24
    for i in range(n + 1):
        s_ = -1 + 2 * i / n
        c = along(m, across, UP_LEFT, 9.6 * s_, 4.4 * (1 - s_ * s_))
        w = 2.8 * (1 - s_ * s_) ** 0.5 + 1.0
        outer.append(along(c, across, UP_LEFT, 0, w / 2))
        inner.append(along(c, across, UP_LEFT, 0, -w / 2))
    p.poly(outer + inner[::-1], IRON[1], OUTLINE, 0.4)
    p.poly(outer[:n // 2 + 1] + [inner[n // 2]], IRON[2])
    p.line(outer[3:-3], IRON[3], 0.6)
    p.circle(m, 2.0, IRON[0], OUTLINE, 0.35)


def c_hammer(p):
    m = (9.4, 9.4)  # head centre; the head lies across the handle
    handle(p, m, (27.5, 27.5), 2.8)
    across, down = (D, -D), (D, D)

    def corner(a, b):
        return along(m, across, down, a, b)
    p.poly([corner(-7.4, -3.2), corner(7.4, -3.2), corner(7.4, 3.2), corner(-7.4, 3.2)], WOOD[1], OUTLINE, 0.4)
    p.poly([corner(-7.4, -3.2), corner(7.4, -3.2), corner(7.4, -1.2), corner(-7.4, -1.2)], WOOD[2])
    for a in (-5.6, 4.2):  # iron bands near the ends
        p.poly([corner(a, -3.4), corner(a + 1.4, -3.4), corner(a + 1.4, 3.4), corner(a, 3.4)], IRON[2], OUTLINE, 0.3)


def c_movehere(p):
    p.d.ellipse([2.4 * K, 26.2 * K, 13.6 * K, 31.2 * K], outline=TEAL[2], width=int(1.3 * K))
    p.line([(8, 29), (8, 3)], WOOD[1], 1.9)
    p.line([(7.6, 28), (7.6, 4)], WOOD[2], 0.5)
    flag = [(9, 3.2), (24.5, 5.6), (20.6, 9.8), (24.8, 14.2), (9, 14.6)]
    p.poly(flag, TEAL[1], OUTLINE, 0.4)
    p.poly([(9, 3.2), (24.5, 5.6), (20.6, 9.8), (9, 9.0)], TEAL[2])
    p.circle((8, 2.6), 1.6, BRASS[2], OUTLINE, 0.35)


def c_attack(p):
    """0.14: a short flint-bladed sword pointing to the upper left (over enemies)."""
    tip, guard = (3.0, 3.0), (17.0, 17.0)
    down = (D, D)
    side = (D, -D)
    blade = [tip, along(guard, down, side, -0.6, 2.4), along(guard, down, side, 0.0, 2.2),
             along(guard, down, side, 0.0, -2.2), along(guard, down, side, -0.6, -2.4)]
    p.poly(blade, IRON[1], OUTLINE, 0.4)
    p.poly([tip, along(guard, down, side, -0.6, 2.4), along(guard, down, side, 0.0, 2.2), along(guard, down, side, 0.0, 0.0)], IRON[2])
    p.line([along(tip, down, side, 2.0, 0.0), along(guard, down, side, -2.0, 0.0)], IRON[3], 0.6)
    p.poly(thick(along(guard, down, side, 0.4, 5.6), along(guard, down, side, 0.4, -5.6), 2.2), BRASS[1], OUTLINE, 0.35)
    handle(p, along(guard, down, side, 1.6, 0.0), (26.2, 26.2), 2.6)
    p.poly(thick(along(guard, down, side, 3.4, 0.0), along(guard, down, side, 7.0, 0.0), 3.0), LEATHER[1], OUTLINE, 0.3)
    p.circle((27.2, 27.2), 1.9, BRASS[2], OUTLINE, 0.35)
    p.circle((4.6, 4.6), 0.9, RED[2])


def c_resize(p, ang):
    arrowhead(p, (16, 16), ang, 6.2, 4.8, 6.8)
    arrowhead(p, (16, 16), ang + math.pi, 6.2, 4.8, 6.8)


CURSORS = {
    "arrow": c_arrow, "hand": c_hand, "grab": c_grab, "ibeam": c_ibeam, "move": c_move,
    "busy": c_busy, "wait": c_wait, "forbidden": c_forbidden, "axe": c_axe, "pickaxe": c_pickaxe,
    "hammer": c_hammer, "movehere": c_movehere, "build_blocked": c_build_blocked,
    "resize_h": lambda p: c_resize(p, 0), "resize_v": lambda p: c_resize(p, math.pi / 2),
    "resize_d1": lambda p: c_resize(p, math.pi / 4), "resize_d2": lambda p: c_resize(p, -math.pi / 4),
    "attack": c_attack,
}


def render(fn):
    p = Pen()
    fn(p)
    return finish(p.im)


def preview(images):
    """Sheet of all cursors at 32 and 64 px on the panel colour, grass and snow, with the hotspot."""
    names = list(images)
    cell, pad = 76, 6
    backs = [UI_BG, (88, 128, 60), (226, 230, 234)]
    w = len(names) * cell + pad * 2
    h = len(backs) * 2 * cell + pad * 2
    sheet = Image.new("RGBA", (w, h), (40, 40, 40, 255))
    d = ImageDraw.Draw(sheet)
    for bi, bg in enumerate(backs):
        for si, size in enumerate((32, 64)):
            y = pad + (bi * 2 + si) * cell
            d.rectangle([pad, y, w - pad, y + cell - 1], fill=bg + (255,))
            for i, n in enumerate(names):
                im = images[n][size]
                x = pad + i * cell + (cell - size) // 2
                yy = y + (cell - size) // 2
                sheet.alpha_composite(im, (x, yy))
                hx, hy = HOTSPOTS[n]
                px, py = x + round(hx * size / GRID), yy + round(hy * size / GRID)
                d.point([(px, py)], fill=(255, 0, 255, 255))
    return sheet


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    images = {}
    for name, fn in CURSORS.items():
        big = render(fn)
        images[name] = {}
        for size in SIZES:
            im = big.resize((size, size), Image.LANCZOS)
            im.save(OUT / f"{name}_{size}.png", optimize=True)
            images[name][size] = im
    PREVIEW.parent.mkdir(parents=True, exist_ok=True)
    preview(images).save(PREVIEW, optimize=True)
    print(f"wrote {len(CURSORS)} cursors x {len(SIZES)} sizes -> {OUT}, preview {PREVIEW}")


if __name__ == "__main__":
    main()
