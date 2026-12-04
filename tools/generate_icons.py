"""Generates the item icons of the prototype (stylized, faceted low-poly look).

Usage:  python -I tools/generate_icons.py [output_dir]
Default output: assets/icons next to this tools folder, plus docs/icons_preview.png.

Every icon is drawn at 4x (512 px) from flat-shaded facets with a fixed light from the
top-left, outlined, given a soft drop shadow and downscaled to 128 px with LANCZOS.
Each icon uses its own fixed seed, so the output is reproducible.
"""
import math
import sys
from contextlib import contextmanager
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = ROOT / "docs" / "icons_preview.png"

SEED = 20261203
FINAL = 128                     # output size
SS = 4                          # supersampling factor
S = FINAL * SS                  # drawing size (512)
MARGIN = 10 * SS                # free border around the object
OUTER_W = 2 * SS                # silhouette outline (2 px at final size)
INNER_W = 5                     # outline between parts (~1.25 px at final size)
OUTLINE = (27, 20, 16)          # #1b1410
UI_BG = (16, 32, 42)            # #10202a
MAX_SCALE = 1.25                # auto-fit may enlarge a drawing at most this much

_L = np.array([-0.55, -0.7, 0.9])
LIGHT = _L / np.linalg.norm(_L)  # x right, y down, z towards the viewer: light from top-left
LIGHT2 = np.array([-0.6, -0.8])  # same light projected into the picture plane

# ---------------------------------------------------------------- palettes (dark -> light)
BARK = [(74, 48, 31), (108, 72, 43), (142, 98, 59), (170, 122, 74)]
END_GRAIN = (226, 190, 136)
END_GRAIN_SHADE = (206, 166, 112)
RING = (178, 132, 82)
TWIG = [(84, 60, 40), (128, 94, 58), (164, 124, 78)]
HANDLE = [(104, 66, 36), (156, 106, 60), (194, 144, 86)]
CORD = [(122, 90, 50), (176, 140, 86), (214, 184, 124)]
STONE = [(84, 82, 84), (116, 112, 110), (150, 144, 136), (186, 180, 168)]
STONE_EDGE = (212, 207, 196)    # sharpened tool edges
FLINT = [(34, 42, 58), (54, 66, 88), (80, 96, 124), (112, 132, 162)]
FLINT_HL = (176, 196, 222)
AMBER = [(172, 78, 16), (212, 116, 24), (238, 154, 38), (252, 194, 80)]
AMBER_HL = (255, 246, 214)
SOIL = [(66, 46, 32), (96, 68, 44), (124, 90, 58), (148, 112, 74)]
LEAF = [(44, 94, 44), (76, 140, 56), (120, 180, 74)]
STEM = [(86, 78, 40), (120, 110, 58)]
NEEDLE = [(24, 64, 48), (36, 90, 60), (54, 118, 74), (80, 146, 88)]
SLATE = [(52, 62, 74), (70, 84, 98), (92, 108, 124), (116, 134, 150)]
GLYPH = [(168, 156, 132), (236, 228, 208)]
PLANK = [(134, 92, 52), (176, 128, 76), (212, 166, 108), (234, 198, 142)]
PLANK_GRAIN = (160, 112, 64)


# ---------------------------------------------------------------- small math helpers
def v2(a):
    return np.asarray(a, float)


def unit(a):
    a = v2(a)
    return a / (np.linalg.norm(a) + 1e-9)


def light_index(normal, n_tones, cuts=None):
    """Lambert term of a 3D normal against LIGHT, quantized to one of n_tones flat tones."""
    n = unit(normal)
    if n[2] < 0:
        n = -n
    i = float(n @ LIGHT)
    cuts = cuts or {2: (0.62,), 3: (0.45, 0.78), 4: (0.36, 0.62, 0.86)}[n_tones]
    return int(sum(i > c for c in cuts))


def tri_normal(a, b, c):
    a, b, c = v2(a), v2(b), v2(c)
    return np.cross(b - a, c - a)


def side_lit(direction):
    """True if the left-hand side (+normal) of a 2D direction faces the light."""
    d = unit(direction)
    return float(np.array([d[1], -d[0]]) @ LIGHT2) > 0


def ribbon(points, widths):
    """Offset a polyline to both sides. Returns (left, right) point lists (left = +normal)."""
    pts = [v2(p) for p in points]
    left, right = [], []
    for i, p in enumerate(pts):
        if i == 0:
            d = pts[1] - p
        elif i == len(pts) - 1:
            d = p - pts[i - 1]
        else:
            d = unit(pts[i + 1] - p) + unit(p - pts[i - 1])
        d = unit(d)
        n = np.array([d[1], -d[0]])
        w = widths[i] / 2
        left.append(tuple(p + n * w))
        right.append(tuple(p - n * w))
    return left, right


def resample(points, count):
    """Evenly spaced points along a polyline (for smooth tapered strokes)."""
    pts = [v2(p) for p in points]
    seg = [np.linalg.norm(b - a) for a, b in zip(pts[:-1], pts[1:])]
    total = sum(seg)
    out = []
    for k in range(count):
        t = total * k / (count - 1)
        acc = 0.0
        for i, s in enumerate(seg):
            if acc + s >= t - 1e-9 or i == len(seg) - 1:
                f = (t - acc) / (s + 1e-9)
                out.append(tuple(pts[i] + (pts[i + 1] - pts[i]) * min(f, 1.0)))
                break
            acc += s
    return out


# ---------------------------------------------------------------- drawing infrastructure
class Pen:
    """Maps design coordinates to the canvas (used by the auto-fit second pass)."""

    def __init__(self, scale=1.0, ox=0.0, oy=0.0):
        self.s, self.ox, self.oy = scale, ox, oy

    def pts(self, pts):
        return [(x * self.s + self.ox, y * self.s + self.oy) for x, y in pts]



class Layer:
    """One flat-shaded part; all sizes are in design units and go through the pen."""

    def __init__(self, pen, size=S):
        self.pen = pen
        self.im = Image.new("RGBA", (size, size), (0, 0, 0, 0))
        self.d = ImageDraw.Draw(self.im)

    def poly(self, pts, fill):
        p = self.pen.pts([tuple(map(float, q[:2])) for q in pts])
        col = tuple(fill) + (255,) if len(fill) == 3 else tuple(fill)
        self.d.polygon(p, fill=col, outline=col)

    def circle(self, c, r, fill, n=40):
        self.poly([(c[0] + math.cos(a) * r, c[1] + math.sin(a) * r)
                   for a in np.linspace(0, 2 * math.pi, n, endpoint=False)], fill)

    def ellipse(self, c, rx, ry, fill, rot=0.0, n=40):
        ca, sa = math.cos(rot), math.sin(rot)
        pts = []
        for a in np.linspace(0, 2 * math.pi, n, endpoint=False):
            x, y = math.cos(a) * rx, math.sin(a) * ry
            pts.append((c[0] + x * ca - y * sa, c[1] + x * sa + y * ca))
        self.poly(pts, fill)

    def line(self, pts, fill, width):
        """Polyline with round joints and caps."""
        for a, b in zip(pts[:-1], pts[1:]):
            l, r = ribbon([a, b], [width, width])
            self.poly(l + r[::-1], fill)
        for p in pts:
            self.circle(p, width / 2, fill, n=20)

    def tris(self, tris, tones, cuts=None, invert=False):
        """Flat-shade 3D triangles (x, y, z) by their normal."""
        for t in tris:
            k = light_index(tri_normal(*t), len(tones), cuts)
            if invert:
                k = len(tones) - 1 - k
            self.poly([p[:2] for p in t], tones[k])


def dilate(a, r):
    """Disk-shaped max filter on a uint8 alpha array."""
    out = a.copy()
    h, w = a.shape
    ri = int(math.ceil(r))
    for dy in range(-ri, ri + 1):
        for dx in range(-ri, ri + 1):
            if dx * dx + dy * dy > r * r + r * 0.6 or (dx == 0 and dy == 0):
                continue
            ys, yd = slice(max(0, dy), h + min(0, dy)), slice(max(0, -dy), h + min(0, -dy))
            xs, xd = slice(max(0, dx), w + min(0, dx)), slice(max(0, -dx), w + min(0, -dx))
            np.maximum(out[ys, xs], a[yd, xd], out=out[ys, xs])
    return out


def outline_layer(alpha, width, color=OUTLINE):
    ol = Image.new("RGBA", alpha.size, color + (0,))
    ol.putalpha(Image.fromarray(dilate(np.asarray(alpha), width)))
    return ol


class Icon:
    def __init__(self, pen, size=S):
        self.pen = pen
        self.size = size
        self.img = Image.new("RGBA", (size, size), (0, 0, 0, 0))

    @contextmanager
    def piece(self, outline=INNER_W):
        layer = Layer(self.pen, self.size)
        yield layer
        if outline:
            self.img.alpha_composite(outline_layer(layer.im.getchannel("A"), outline))
        self.img.alpha_composite(layer.im)

    def composed(self):
        """Object with the dark silhouette outline underneath (no shadow)."""
        out = outline_layer(self.img.getchannel("A"), OUTER_W)
        out.alpha_composite(self.img)
        return out


def finish(obj):
    """Soft drop shadow towards bottom-right, then downscale to the final size."""
    a = obj.getchannel("A")
    sh_a = Image.new("L", (S, S), 0)
    sh_a.paste(a.point(lambda v: int(v * 0.5)), (3 * SS, 4 * SS))
    sh_a = sh_a.filter(ImageFilter.GaussianBlur(3 * SS))
    base = Image.new("RGBA", (S, S), (6, 4, 2, 0))
    base.putalpha(sh_a)
    base.alpha_composite(obj)
    return base.resize((FINAL, FINAL), Image.Resampling.LANCZOS)


def render(draw_fn, seed):
    """Draw once to measure, then redraw scaled and centred inside the margin."""
    pad = S // 2                                 # probe canvas is larger so nothing gets clipped
    probe = Icon(Pen(1.0, pad, pad), S + 2 * pad)
    draw_fn(probe, np.random.default_rng(seed))
    bbox = probe.composed().getchannel("A").point(lambda v: 255 if v > 8 else 0).getbbox()
    x0, y0, x1, y1 = (v - pad for v in bbox)
    avail = S - 2 * MARGIN - 2 * OUTER_W
    scale = min(avail / (x1 - x0 - 2 * OUTER_W), avail / (y1 - y0 - 2 * OUTER_W), MAX_SCALE)
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    icon = Icon(Pen(scale, S / 2 - cx * scale, S / 2 - cy * scale))
    draw_fn(icon, np.random.default_rng(seed))
    return finish(icon.composed())


# ---------------------------------------------------------------- facet meshes
def dome(outline, center, height, rng, inner=0.55, shift=(-0.12, -0.16), z_jit=0.15):
    """Low-poly dome over a closed outline: outer ring (z=0), inner ring, apex.
    Returns 3D triangles. shift moves the top towards the light so lit faces stay small."""
    o = [v2(p) for p in outline]
    n = len(o)
    c = v2(center)
    ext = max(np.ptp([p[0] for p in o]), np.ptp([p[1] for p in o])) / 2
    top = c + v2(shift) * ext
    ring = []
    for i in range(n):
        m = (o[i] + o[(i + 1) % n]) / 2
        p = top + (m - c) * inner * (1 + rng.uniform(-0.1, 0.1))
        ring.append((p[0], p[1], height * 0.62 * (1 + rng.uniform(-z_jit, z_jit))))
    apex = (top[0] + rng.uniform(-3, 3), top[1] + rng.uniform(-3, 3), height)
    outer = [(p[0], p[1], 0.0) for p in o]
    tris = []
    for i in range(n):
        j = (i + 1) % n
        tris.append((outer[i], outer[j], ring[i]))
        tris.append((ring[i], outer[j], ring[j]))
        tris.append((ring[i], ring[j], apex))
    return tris


def jittered_ellipse(cx, cy, rx, ry, n, rng, jit=0.1, rot=None, flat_bottom=0.0):
    rot = rng.uniform(0, 2 * math.pi) if rot is None else rot
    pts = []
    for k in range(n):
        a = rot + (k + rng.uniform(-0.3, 0.3)) * 2 * math.pi / n
        r = 1 + rng.uniform(-jit, jit)
        y = math.sin(a) * ry * r
        if flat_bottom and y > 0:
            y *= 1 - flat_bottom
        pts.append((cx + math.cos(a) * rx * r, cy + y))
    return pts


def zip_strip(a, b):
    """Triangulate between two chains of 3D points ordered along the same direction."""
    tris, i, j = [], 0, 0
    while i < len(a) - 1 or j < len(b) - 1:
        if j == len(b) - 1 or (i < len(a) - 1 and a[i + 1][3] <= b[j + 1][3]):
            tris.append((a[i][:3], a[i + 1][:3], b[j][:3]))
            i += 1
        else:
            tris.append((a[i][:3], b[j + 1][:3], b[j][:3]))
            j += 1
    return tris


# ---------------------------------------------------------------- shared parts
def stroke_two_tone(L, pts, widths, dark, light, cap=True):
    """Tapered stroke: darker full body, lit half on the light-facing side."""
    left, right = ribbon(pts, widths)
    L.poly(left + right[::-1], dark)
    if cap:
        L.circle(pts[0], widths[0] / 2, dark, n=24)
        L.circle(pts[-1], widths[-1] / 2, dark, n=24)
    lit = left if side_lit(v2(pts[-1]) - v2(pts[0])) else right
    inner = [tuple(v2(p) * 0.45 + v2(q) * 0.55) for p, q in zip(pts, lit)]
    L.poly(lit + inner[::-1], light)


def handle(ic, butt, top, width=34):
    pts = resample([butt, top], 6)
    with ic.piece() as L:
        stroke_two_tone(L, pts, [width] * 6, HANDLE[1], HANDLE[2])
        d = unit(v2(top) - v2(butt))
        n = np.array([d[1], -d[0]])
        shade = n if not side_lit(d) else -n
        # dark strip on the shadow side for a 3-tone round look
        a = [tuple(v2(p) + shade * width * 0.5) for p in pts]
        b = [tuple(v2(p) + shade * width * 0.22) for p in pts]
        L.poly(a + b[::-1], HANDLE[0])
        L.circle(butt, width / 2 - 4, HANDLE[0], n=20)
        L.circle(butt, width / 2 - 9, END_GRAIN_SHADE, n=20)


def cord_band(L, a, b, width=14):
    """One cord wrap from a to b, lit on the upper edge."""
    L.line([a, b], CORD[0], width)
    d = unit(v2(b) - v2(a))
    n = np.array([d[1], -d[0]])
    if float(n @ LIGHT2) < 0:
        n = -n
    L.line([tuple(v2(a) + n * width * 0.18), tuple(v2(b) + n * width * 0.18)], CORD[1], width * 0.55)
    L.line([tuple(v2(a) + n * width * 0.3), tuple(v2(b) + n * width * 0.3)], CORD[2], width * 0.2)


def lash(ic, f):
    """Cord lashing where a tool head meets the handle: X over the joint, wraps below."""
    with ic.piece() as L:
        for b in (-50, -64, -78):
            cord_band(L, f(-24, b)[:2], f(24, b + 3)[:2], 13)
        cord_band(L, f(-34, -40)[:2], f(30, 40)[:2], 13)
        cord_band(L, f(-34, 40)[:2], f(30, -40)[:2], 13)


def frame(origin, u, p):
    """Local (a along p, b along u) -> screen coordinates."""
    o, u, p = v2(origin), unit(u), unit(p)

    def f(a, b, z=0.0):
        q = o + p * a + u * b
        return (q[0], q[1], z)
    return f


# ---------------------------------------------------------------- icons
def icon_wood(ic, rng):
    r = 76
    sx = 0.84                       # caps are seen slightly from the side
    D = v2((158, -78))              # log extends back towards top-right
    gap = 4
    bl = (150.0, 352.0)
    br = (bl[0] + 2 * r * sx + gap, bl[1])
    tp = ((bl[0] + br[0]) / 2, bl[1] - r * 1.72)
    for cx, cy in (bl, br, tp):
        rot = rng.uniform(0, math.pi / 4)
        cap = []
        for k in range(8):
            a = rot + k * math.pi / 4
            rr = r * (1 + rng.uniform(-0.04, 0.04))
            cap.append(v2((cx + math.cos(a) * rr * sx, cy + math.sin(a) * rr)))
        with ic.piece() as L:
            # bark sides: faces whose outward normal points along the extrusion are visible
            faces = []
            for i in range(8):
                p, q = cap[i], cap[(i + 1) % 8]
                e = q - p
                m = unit((e[1], -e[0]))
                if float(m @ (v2((cx, cy)) - p)) > 0:
                    m = -m
                if float(m @ D) > 0:
                    faces.append((p, q, m))
            for p, q, m in faces:
                # round log: top faces light, side faces mid, underside dark
                up = float(m @ unit((-0.35, -0.94)))
                k = int(sum(up > c for c in (-0.5, 0.1, 0.7)))
                L.poly([p, q, q + D, p + D], BARK[k])
                # bark grooves along the log
                for _ in range(2):
                    t = rng.uniform(0.25, 0.75)
                    s0, s1 = rng.uniform(0.1, 0.35), rng.uniform(0.6, 0.95)
                    base = p + (q - p) * t
                    L.line([tuple(base + D * s0), tuple(base + D * s1)], BARK[max(0, k - 1)], 5)
            # end grain
            L.poly(cap, BARK[1])
            c = v2((cx, cy))
            inner = [c + (p - c) * 0.84 for p in cap]
            L.poly(inner, END_GRAIN)
            half = [inner[i] for i in range(8) if float((inner[i] - c) @ v2((1, 1))) >= -1]
            if len(half) >= 3:
                L.poly([tuple(c)] + [tuple(h) for h in half], END_GRAIN_SHADE)
            for f in (0.58, 0.32):
                ring = [c + (p - c) * f * (1 + rng.uniform(-0.05, 0.05)) for p in cap]
                L.line([tuple(q) for q in ring + [ring[0]]], RING, 5)
            L.circle(tuple(c), 7, RING)
            a = rng.uniform(0, 2 * math.pi)
            L.line([tuple(c + v2((math.cos(a), math.sin(a))) * r * 0.2),
                    tuple(c + v2((math.cos(a) * sx, math.sin(a))) * r * 0.8)], RING, 4)


def leaf(ic, ctr, rx, ry, rot, n=10):
    """Low-poly leaf: two flat halves split by a darker midrib, lit half towards the light."""
    cx, cy = ctr
    ca, sa = math.cos(rot), math.sin(rot)

    def ell(t):
        return (cx + math.cos(t) * rx * ca - math.sin(t) * ry * sa,
                cy + math.cos(t) * rx * sa + math.sin(t) * ry * ca)
    with ic.piece() as L:
        L.poly([ell(t) for t in np.linspace(0, 2 * math.pi, n, endpoint=False)], LEAF[1])
        lit = 1 if float(v2((-sa, ca)) @ LIGHT2) > 0 else -1
        L.poly([ell(t) for t in np.linspace(0, lit * math.pi, n // 2 + 1)], LEAF[2])
        L.line([(cx - rx * ca * 0.92, cy - rx * sa * 0.92), (cx + rx * ca * 0.8, cy + rx * sa * 0.8)], LEAF[0], 5)


def icon_sticks(ic, rng):
    C = v2((256, 270))
    sticks = [  # angle (deg), offset at the tie, length back, length front, width (back to front)
        (44, -30, 150, 176, 30),
        (23, 30, 168, 168, 32),
        (37, 12, 186, 190, 36),
        (30, -10, 176, 172, 34),
    ]
    for idx, (ang, off, lb, lf, w) in enumerate(sticks):
        a = math.radians(ang)
        d = v2((math.cos(a), -math.sin(a)))
        n = v2((d[1], -d[0]))
        bend = rng.uniform(-10, 10)
        pts = [tuple(C + n * (off + bend * math.sin(math.pi * k / 6)) + d * (-lb + (lb + lf) * k / 6))
               for k in range(7)]
        widths = [w * (1 - 0.4 * k / 6) for k in range(7)]
        if idx == 1:
            # forked twig branching off a back stick: a Y with one leaf on the right prong
            base = v2(pts[4])
            tdir = unit(d * 0.35 + v2((-0.15, -1.0)))
            fork = base + tdir * 74
            left_tip = fork + unit(v2((-0.75, -1.0))) * 70
            right_tip = fork + unit(v2((0.8, -0.75))) * 58
            with ic.piece() as L:
                stroke_two_tone(L, [tuple(base), tuple(base + tdir * 40), tuple(fork)], [22, 19, 16], TWIG[1], TWIG[2])
                stroke_two_tone(L, [tuple(fork), tuple(left_tip)], [15, 9], TWIG[1], TWIG[2])
                stroke_two_tone(L, [tuple(fork), tuple(right_tip)], [14, 9], TWIG[1], TWIG[2])
            leaf(ic, tuple(right_tip + v2((26, -12))), 36, 21, math.atan2(-0.45, 1))
        with ic.piece() as L:
            stroke_two_tone(L, pts, widths, TWIG[1], TWIG[2])
            rot = math.atan2(d[1], d[0])
            L.ellipse(pts[0], widths[0] / 2 * 0.78, widths[0] / 2, TWIG[0], rot=rot, n=16)
            L.ellipse(pts[0], widths[0] / 2 * 0.5, widths[0] / 2 * 0.68, END_GRAIN, rot=rot, n=16)
            # a knot / side stub for a branchy look
            k = 2 + idx % 3
            stub = v2(pts[k]) + n * (widths[k] * 0.35 if idx % 2 else -widths[k] * 0.35)
            L.line([tuple(stub), tuple(stub + unit(d + n * (1.2 if idx % 2 else -1.2)) * 22)], TWIG[1], 11)
    # tie around the bundle
    a = math.radians(34)
    d = v2((math.cos(a), -math.sin(a)))
    n = v2((d[1], -d[0]))
    with ic.piece() as L:
        for s in (-18, 14):
            cord_band(L, tuple(C + d * s + n * 58), tuple(C + d * (s + 8) - n * 56), 15)


def icon_resin(ic, rng):
    def teardrop(cx, cy, a, b, n, tilt=0.0):
        pts = []
        for k in range(n):
            t = 2 * math.pi * k / n
            x = a * math.sin(t) * math.sin(t / 2) ** 1.1
            y = -b * math.cos(t)
            if y > 0:
                y *= 0.88
            ct, st = math.cos(tilt), math.sin(tilt)
            pts.append((cx + x * ct - y * st, cy + x * st + y * ct))
        return pts

    def drop(outline, center, h, glow, hl):
        """Translucent amber: faces turned away from the light glow (inverted shading),
        plus a bright inner glow at the bottom-right and a crisp specular streak."""
        with ic.piece() as L:
            L.tris(dome(outline, center, h, rng, inner=0.62, shift=(0.08, 0.1), z_jit=0.05), AMBER, invert=True)
            L.poly(glow, AMBER[3])
            L.poly(hl, AMBER_HL)

    # small bead behind, to the right
    c2 = (372, 372)
    small = jittered_ellipse(c2[0], c2[1], 60, 54, 12, rng, jit=0.03, flat_bottom=0.12)
    drop(small, c2, 50,
         [(380, 404), (404, 388), (414, 364), (404, 380), (384, 394)],
         [(334, 356), (340, 336), (356, 324), (348, 342), (340, 356)])
    big = teardrop(250, 236, 150, 178, 20, tilt=-0.1)
    drop(big, (252, 290), 130,
         [(236, 380), (290, 368), (330, 330), (344, 282), (340, 248), (322, 300), (290, 344), (250, 368)],
         [(168, 290), (170, 240), (186, 196), (212, 150), (232, 122), (224, 160), (204, 206), (190, 250), (184, 292)])
    with ic.piece(outline=0) as L:
        L.circle((184, 322), 9, AMBER_HL, n=12)
        L.circle((300, 196), 7, AMBER[3], n=10)


def icon_stone(ic, rng):
    big = jittered_ellipse(220, 236, 158, 122, 9, rng, jit=0.1, flat_bottom=0.25)
    with ic.piece() as L:
        L.tris(dome(big, (220, 236), 150, rng, inner=0.58, shift=(-0.1, -0.22)), STONE)
    small = jittered_ellipse(352, 346, 96, 74, 8, rng, jit=0.1, flat_bottom=0.25)
    with ic.piece() as L:
        L.tris(dome(small, (352, 346), 96, rng, inner=0.55, shift=(-0.1, -0.22)), STONE)


def icon_flint(ic, rng):
    B, T = v2((150, 404)), v2((388, 104))
    u = unit(T - B)
    p = v2((u[1], -u[0]))
    if float(p @ LIGHT2) < 0:
        p = -p
    length = float(np.linalg.norm(T - B))

    def P(t, w, z):
        q = B + u * t * length + p * w
        return (q[0], q[1], z, t)

    # angular outline: broken-off flat base, straight knapped edges with notches, sharp tip
    up = [(0.0, 74), (0.16, 92), (0.34, 84), (0.42, 66), (0.52, 70), (0.7, 46), (0.84, 30), (1.0, 0)]
    lo = [(0.0, -70), (0.14, -84), (0.3, -70), (0.46, -72), (0.6, -50), (0.74, -40), (0.88, -14), (1.0, 0)]
    up_e = [P(t, w, rng.uniform(0, 6)) for t, w in up]
    lo_e = [P(t, w, rng.uniform(0, 6)) for t, w in lo]
    up_m = [P(t, w, 30 + rng.uniform(-12, 12)) for t, w in [(0.04, 46), (0.22, 54), (0.44, 40), (0.62, 30), (0.8, 18)]]
    lo_m = [P(t, w, 28 + rng.uniform(-12, 12)) for t, w in [(0.06, -40), (0.26, -40), (0.5, -36), (0.72, -22)]]
    ridge = [P(0.0, 4, 50), P(0.3, 10, 62), P(0.62, 2, 44), P(0.86, 0, 22), P(1.0, 0, 0)]
    tris = zip_strip(up_e, up_m) + zip_strip(up_m, ridge) + zip_strip(ridge, lo_m) + zip_strip(lo_m, lo_e)
    with ic.piece() as L:
        outline = [q[:2] for q in up_e[::-1]] + [q[:2] for q in lo_e]
        L.poly(outline, FLINT[1])
        L.tris(tris, FLINT)
        # broken base shows a lighter fracture face
        L.poly([up_e[0][:2], P(-0.05, 62, 0)[:2], P(-0.08, 4, 0)[:2], P(-0.05, -58, 0)[:2], lo_e[0][:2]],
               FLINT[2])
        # glossy glints on a few sharp facet edges
        L.line([ridge[1][:2], ridge[2][:2]], FLINT_HL, 5)
        L.line([up_m[1][:2], up_m[2][:2]], FLINT_HL, 4)
        L.line([up_e[5][:2], up_e[6][:2]], FLINT_HL, 4)


def soil_mound(ic, rng, cx=256, cy=402, rx=150, ry=46):
    out = jittered_ellipse(cx, cy, rx, ry, 10, rng, jit=0.06, rot=0.1, flat_bottom=0.1)
    with ic.piece() as L:
        L.tris(dome(out, (cx, cy), 60, rng, inner=0.6, shift=(-0.05, -0.3)), SOIL)
    for px, py, pr in ((cx - 88, cy + 10, 16), (cx + 96, cy + 4, 12)):
        pts = jittered_ellipse(px, py, pr, pr * 0.8, 6, rng, jit=0.1)
        with ic.piece() as L:
            L.tris(dome(pts, (px, py), pr, rng), STONE[1:])


def icon_sapling_broadleaf(ic, rng):
    soil_mound(ic, rng)
    stem = [(256, 396), (250, 330), (262, 262), (252, 196), (256, 150)]
    with ic.piece() as L:
        stroke_two_tone(L, resample(stem, 8), np.linspace(22, 12, 8), STEM[0], STEM[1])
        stroke_two_tone(L, [(254, 300), (222, 272), (196, 250)], [12, 10, 8], STEM[0], STEM[1])
        stroke_two_tone(L, [(258, 236), (292, 210), (318, 196)], [12, 10, 8], STEM[0], STEM[1])
    leaves = [  # centre, rx, ry, rotation
        ((168, 232), 46, 34, -2.6),
        ((346, 180), 46, 34, -0.45),
        ((206, 158), 42, 30, -2.2),
        ((300, 112), 44, 32, -0.9),
        ((252, 92), 40, 32, -1.57),
    ]
    for ctr, rx, ry, rot in leaves:
        leaf(ic, ctr, rx, ry, rot)


def icon_sapling_conifer(ic, rng):
    soil_mound(ic, rng)
    with ic.piece() as L:
        L.poly([(242, 404), (240, 310), (272, 310), (270, 404)], BARK[1])
        L.poly([(242, 404), (240, 310), (252, 310), (254, 404)], BARK[2])
    tiers = [(332, 248, 210), (258, 200, 160), (188, 146, 110)]  # base y, width, height
    for base, w, h in tiers:
        apex = v2((256 + rng.uniform(-3, 3), base - h))
        xs = [-w / 2, -w / 4, 0, w / 4, w / 2]
        sag = [0, 12, 18, 12, 0]
        pts = [v2((256 + x, base + s + rng.uniform(-3, 3))) for x, s in zip(xs, sag)]
        with ic.piece() as L:
            tones = [NEEDLE[3], NEEDLE[2], NEEDLE[1], NEEDLE[0]]
            for k in range(4):
                L.poly([apex, pts[k], pts[k + 1]], tones[k])


def icon_stone_axe(ic, rng):
    axe(ic, rng, STONE, STONE_EDGE)


def axe(ic, rng, tones, edge, flint=False):
    """Axe with a lashed head; flint=True: slimmer knapped blade with resin at the joint."""
    butt, top = v2((112, 436)), v2((368, 156))
    u = unit(top - butt)
    p = v2((u[1], -u[0]))
    if p[0] > 0:
        p = -p                                   # blade points to the upper left
    H = top - u * 72
    handle(ic, tuple(butt), tuple(top))
    f = frame(H, u, p)
    pts = {
        "bt": f(-52, 36, 10), "bk": f(-64, 0, 10), "bb": f(-52, -36, 10),
        "u1": f(12, 46), "u2": f(80, 66), "u3": f(146, 102), "hu": f(198, 132),
        "e1": f(216, 72), "e2": f(222, 6), "e3": f(216, -58), "hl": f(194, -122),
        "l3": f(140, -88), "l2": f(72, -56), "l1": f(12, -44),
        "r0": f(-40, 0, 48), "r1": f(52, 2, 52), "r2": f(144, 4, 44),
        "bu": f(174, 98, 22), "bm": f(188, 6, 26), "bl": f(170, -86, 22),
    }
    if flint:
        # longer, narrower blade with notched (knapped) sides and a wide, sharp edge
        pts.update({
            "bt": f(-46, 30, 10), "bb": f(-46, -30, 10),
            "u1": f(16, 36), "u2": f(86, 50), "u3": f(158, 98), "hu": f(222, 150),
            "e1": f(238, 80), "e2": f(242, 6), "e3": f(236, -70), "hl": f(214, -140),
            "l3": f(150, -84), "l2": f(80, -42), "l1": f(16, -34),
            "r0": f(-34, 0, 40), "r1": f(56, 2, 44), "r2": f(156, 4, 38),
            "bu": f(196, 106, 20), "bm": f(208, 6, 22), "bl": f(192, -96, 20),
        })
    tl = [("bk", "bt", "r0"), ("bt", "u1", "r0"), ("u1", "r1", "r0"), ("u1", "u2", "r1"),
          ("u2", "r2", "r1"), ("u2", "u3", "r2"), ("u3", "bu", "r2"), ("u3", "hu", "bu"),
          ("hu", "e1", "bu"), ("e1", "bm", "bu"), ("bu", "bm", "r2"),
          ("bk", "r0", "bb"), ("bb", "r0", "l1"), ("l1", "r0", "r1"), ("l1", "r1", "l2"),
          ("l2", "r1", "r2"), ("l2", "r2", "l3"), ("l3", "r2", "bl"), ("l3", "bl", "hl"),
          ("hl", "bl", "e3"), ("e3", "bl", "bm"), ("bl", "r2", "bm"), ("e1", "e2", "bm"), ("e2", "e3", "bm")]
    with ic.piece() as L:
        L.tris([tuple(pts[k] for k in t) for t in tl], tones)
        L.line([pts["hu"][:2], pts["e1"][:2], pts["e2"][:2], pts["e3"][:2], pts["hl"][:2]], edge, 5)
        if flint:
            L.line([pts["r0"][:2], pts["r1"][:2], pts["r2"][:2]], edge, 4)
    lash(ic, f)
    if flint:
        resin_dabs(ic, f)


def icon_stone_pickaxe(ic, rng):
    pickaxe(ic, rng, STONE, STONE_EDGE)


def pickaxe(ic, rng, tones, edge, flint=False):
    """Pickaxe with a curved, lashed head; flint=True: longer, thinner, sharper picks with resin."""
    butt, top = v2((128, 438)), v2((346, 124))
    u = unit(top - butt)
    p = v2((u[1], -u[0]))
    if p[0] > 0:
        p = -p
    H = top - u * 46
    handle(ic, tuple(butt), tuple(top))
    f = frame(H, u, p)
    span = 222 if flint else 196
    N = 9 if flint else 7
    up, mid, lo = [], [], []
    for k in range(N):
        a = -span + 2 * span * k / (N - 1)
        t = abs(a) / span
        bend = -58 * t ** 1.8
        if flint:
            thick = (1 - t ** 1.25) ** 0.9 * (0.86 if k % 2 else 1.0)  # knapped, slightly notched
        else:
            thick = (1 - t ** 1.5) ** 0.7
        up.append(f(a, bend + 46 * thick, 0) + (a,))
        lo.append(f(a, bend - 38 * thick, 0) + (a,))
        mid.append(f(a, bend + 6 * thick, 46 * thick) + (a,))
    tris = zip_strip(up, mid) + zip_strip(mid, lo)
    with ic.piece() as L:
        L.tris(tris, tones)
        L.line([q[:2] for q in up[1:-1]], edge, 4)
        if flint:
            L.line([q[:2] for q in mid[2:-2]], edge, 3)
    lash(ic, f)
    if flint:
        resin_dabs(ic, f)


def resin_dabs(ic, f):
    """Amber resin glue over the lashing (flint tools are glued and bound)."""
    with ic.piece() as L:
        for a, b, r in ((-30, -2, 15), (28, 10, 12), (0, -88, 11)):
            c = f(a, b)[:2]
            L.circle(c, r, AMBER[1], n=14)
            L.circle((c[0] - r * 0.3, c[1] - r * 0.3), r * 0.55, AMBER[3], n=12)
            L.circle((c[0] - r * 0.4, c[1] - r * 0.45), r * 0.2, AMBER_HL, n=8)


def icon_flint_axe(ic, rng):
    axe(ic, rng, FLINT, FLINT_HL, flint=True)


def icon_flint_pickaxe(ic, rng):
    pickaxe(ic, rng, FLINT, FLINT_HL, flint=True)


def icon_planks(ic, rng):
    """Three rough boards stacked crosswise-free: top face light, left end shows the grain."""
    L_ = 300
    a = v2((math.cos(math.radians(28)), -math.sin(math.radians(28)))) * L_   # along the board (right-up)
    b = v2((-math.cos(math.radians(32)), -math.sin(math.radians(32)))) * 84  # depth (left-up)
    th = v2((0, -30))                                                         # thickness (up)
    base = v2((178, 404))
    for k in range(3):
        o = base + th * 1.08 * k + a * (0.05 * (k % 2) - 0.03 * k) + b * (0.08 * k)
        jit = [v2((rng.uniform(-4, 4), rng.uniform(-3, 3))) for _ in range(2)]
        top = [o + th, o + th + a + jit[0], o + th + a + b + jit[0], o + th + b]
        side = [o, o + a + jit[0], o + a + th + jit[0], o + th]                  # long side towards the viewer
        end = [o, o + th, o + th + b, o + b]                                      # left end (end grain)
        with ic.piece() as L:
            L.poly([tuple(q) for q in side], PLANK[1])
            L.poly([tuple(q) for q in end], END_GRAIN)
            L.poly([tuple(o + th * 0.5), tuple(o + th), tuple(o + th + b), tuple(o + th * 0.5 + b)], END_GRAIN_SHADE)
            L.poly([tuple(q) for q in top], PLANK[3])
            # wood grain along the top, a darker strip at the lower edge of the side
            for f in (0.25, 0.5, 0.78):
                s0, s1 = rng.uniform(0.04, 0.2), rng.uniform(0.75, 0.96)
                p0 = o + th + b * f + a * s0
                p1 = o + th + b * (f + rng.uniform(-0.06, 0.06)) + a * s1
                L.line([tuple(p0), tuple(p1)], PLANK[2], 4)
            L.poly([tuple(o), tuple(o + a + jit[0]), tuple(o + a + jit[0] + th * 0.28), tuple(o + th * 0.28)], PLANK[0])
            for f in (0.35, 0.7):
                L.line([tuple(o + th * 0.5 + b * f * 0.6), tuple(o + th * 0.5 + b * (f * 0.6 + 0.2))], RING, 3)
            # a nail head near each end of the top board face
            if k == 2:
                for t in (0.12, 0.88):
                    L.circle(tuple(o + th + a * t + b * 0.5), 6, (88, 84, 82), n=10)
                    L.circle(tuple(o + th + a * t + b * 0.5 + v2((-1.5, -1.5))), 3, (170, 166, 160), n=8)


def icon_placeholder(ic, rng):
    out = jittered_ellipse(256, 256, 176, 176, 8, rng, jit=0.0, rot=math.pi / 8)
    with ic.piece() as L:
        L.tris(dome(out, (256, 256), 70, rng, inner=0.78, shift=(-0.04, -0.05), z_jit=0.0), SLATE)
    arc = [(256 + math.cos(math.radians(a)) * 62, 214 + math.sin(math.radians(a)) * 58)
           for a in np.linspace(196, 400, 9)]
    glyph = arc + [(262, 286), (256, 302), (256, 316)]
    with ic.piece() as L:
        L.line([(x + 6, y + 8) for x, y in glyph], GLYPH[0], 46)
        L.circle((262, 378), 26, GLYPH[0], n=20)
        L.line(glyph, GLYPH[1], 46)
        L.circle((256, 370), 26, GLYPH[1], n=20)


ICONS = [
    ("wood", icon_wood),
    ("sticks", icon_sticks),
    ("resin", icon_resin),
    ("stone", icon_stone),
    ("flint", icon_flint),
    ("sapling_broadleaf", icon_sapling_broadleaf),
    ("sapling_conifer", icon_sapling_conifer),
    ("stone_axe", icon_stone_axe),
    ("stone_pickaxe", icon_stone_pickaxe),
    ("placeholder", icon_placeholder),
    # roadmap stage 18 (handcrafting): appended so the seeds of the icons above stay the same
    ("flint_axe", icon_flint_axe),
    ("flint_pickaxe", icon_flint_pickaxe),
    ("planks", icon_planks),
]


# ---------------------------------------------------------------- preview sheet
def font(size):
    try:
        return ImageFont.load_default(size=size)
    except TypeError:
        return ImageFont.load_default()


def contact_sheet(icons):
    cols, cw, ch, top = 5, 236, 190, 44
    rows = (len(icons) + cols - 1) // cols
    strip_h = 110
    W, H = cols * cw + 16, top + rows * ch + strip_h
    sheet = Image.new("RGBA", (W, H), UI_BG + (255,))
    d = ImageDraw.Draw(sheet)
    d.text((16, 12), "Item-Icons  -  128 px und 48 px auf #10202a", fill=(214, 226, 234), font=font(18))
    for i, (name, im) in enumerate(icons):
        x = 16 + (i % cols) * cw
        y = top + (i // cols) * ch
        d.rounded_rectangle((x - 4, y - 4, x + cw - 20, y + ch - 14), 8, outline=(32, 54, 68), width=1)
        sheet.alpha_composite(im, (x + 4, y + 4))
        small = im.resize((48, 48), Image.Resampling.LANCZOS)
        sheet.alpha_composite(small, (x + 148, y + 4 + 40))
        d.text((x + 6, y + 140), f"{name}.png", fill=(196, 210, 220), font=font(15))
    # row of 48 px icons in UI-style slots
    y = top + rows * ch + 8
    d.text((16, y), "48 px in Inventar-Slots", fill=(160, 180, 192), font=font(14))
    for i, (name, im) in enumerate(icons):
        x = 16 + i * 64
        d.rounded_rectangle((x, y + 24, x + 56, y + 80), 6, fill=(24, 44, 57), outline=(44, 70, 86), width=2)
        sheet.alpha_composite(im.resize((48, 48), Image.Resampling.LANCZOS), (x + 4, y + 28))
    return sheet.convert("RGB")


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    rendered = []
    for i, (name, fn) in enumerate(ICONS):
        im = render(fn, SEED + i)
        im.save(OUT / f"{name}.png", optimize=True)
        rendered.append((name, im))
        print("wrote", name)
    PREVIEW.parent.mkdir(parents=True, exist_ok=True)
    contact_sheet(rendered).save(PREVIEW, optimize=True)
    print("done ->", OUT, "and", PREVIEW)


if __name__ == "__main__":
    main()
