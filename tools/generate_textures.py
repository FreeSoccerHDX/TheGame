"""Generates all procedural textures of the prototype (tileable, stylized).

Usage:  python tools/generate_textures.py [output_dir]
Default output: assets/textures next to this tools folder.
Every texture is derived from a fixed seed, so the output is reproducible.
"""
import math
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

SIZE = 512
SEED = 20261203
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "textures"


# ---------------------------------------------------------------- noise helpers
def value_noise(rng, size, cells):
    """Periodic value noise: tiles seamlessly because the lattice wraps."""
    lat = rng.random((cells, cells))
    c = np.arange(size) * cells / size
    i0 = np.floor(c).astype(int)
    f = c - i0
    f = f * f * (3 - 2 * f)
    i1 = (i0 + 1) % cells
    a = lat[np.ix_(i0, i0)]
    b = lat[np.ix_(i0, i1)]
    cc = lat[np.ix_(i1, i0)]
    d = lat[np.ix_(i1, i1)]
    fy = f[:, None]
    fx = f[None, :]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (cc * (1 - fx) + d * fx) * fy


def fbm(rng, size, base_cells, octaves, gain=0.5):
    total = np.zeros((size, size))
    amp, norm, cells = 1.0, 0.0, base_cells
    for _ in range(octaves):
        total += value_noise(rng, size, cells) * amp
        norm += amp
        amp *= gain
        cells *= 2
    return total / norm


def voronoi(rng, size, points):
    """Toroidal Voronoi: returns F1, F2 distances in pixels."""
    pts = rng.random((points, 2)) * size
    yy, xx = np.mgrid[0:size, 0:size]
    f1 = np.full((size, size), 1e9)
    f2 = np.full((size, size), 1e9)
    for px, py in pts:
        dx = np.abs(xx - px)
        dy = np.abs(yy - py)
        dx = np.minimum(dx, size - dx)
        dy = np.minimum(dy, size - dy)
        d = np.sqrt(dx * dx + dy * dy)
        f2 = np.where(d < f1, f1, np.minimum(f2, d))
        f1 = np.minimum(f1, d)
    return f1, f2


def normalize(a):
    lo, hi = np.percentile(a, 1), np.percentile(a, 99)
    return np.clip((a - lo) / (hi - lo + 1e-9), 0, 1)


def gradient(t, stops):
    """Map 0..1 to colors. stops: list of (pos, (r,g,b))."""
    t = np.clip(t, 0, 1)
    out = np.zeros(t.shape + (3,))
    for (p0, c0), (p1, c1) in zip(stops[:-1], stops[1:]):
        m = (t >= p0) & (t <= p1)
        k = ((t - p0) / (p1 - p0 + 1e-9))[..., None]
        out = np.where(m[..., None], np.array(c0) * (1 - k) + np.array(c1) * k, out)
    return out


def posterize(rgb, levels=7, mix=0.55):
    """Soft posterize of brightness only (keeps hue) for a painted, slightly cartoony look."""
    lum = rgb.mean(axis=-1, keepdims=True) + 1e-6
    q = np.maximum(np.round(lum / 255 * levels) / levels * 255, 255 / levels * 0.5)
    return rgb * (1 - mix) + rgb * (q / lum) * mix


def to_img(rgb):
    return Image.fromarray(np.clip(rgb, 0, 255).astype(np.uint8), "RGB")


def wrapped_draw(img, draw_fn):
    """Draw on a 3x3 tiled canvas and crop the centre: strokes crossing an edge wrap around."""
    big = Image.new("RGBA", (SIZE * 3, SIZE * 3), (0, 0, 0, 0))
    d = ImageDraw.Draw(big)
    draw_fn(d)
    tile = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    for ox in range(3):
        for oy in range(3):
            tile.alpha_composite(big.crop((ox * SIZE, oy * SIZE, ox * SIZE + SIZE, oy * SIZE + SIZE)))
    base = img.convert("RGBA")
    base.alpha_composite(tile)
    return base.convert("RGB")


def blades(rng, count, palette, length=(6, 14), width=2, alpha=150):
    def fn(d):
        for _ in range(count):
            x, y = rng.random() * SIZE + SIZE, rng.random() * SIZE + SIZE
            ang = -math.pi / 2 + (rng.random() - 0.5) * 1.1
            ln = rng.uniform(*length)
            col = palette[rng.integers(len(palette))]
            d.line((x, y, x + math.cos(ang) * ln, y + math.sin(ang) * ln), fill=col + (alpha,), width=width)
    return fn


def blobs(rng, count, palette, radius=(3, 8), alpha=170):
    def fn(d):
        for _ in range(count):
            x, y = rng.random() * SIZE + SIZE, rng.random() * SIZE + SIZE
            rx, ry = rng.uniform(*radius), rng.uniform(*radius) * rng.uniform(0.5, 1.0)
            col = palette[rng.integers(len(palette))]
            d.ellipse((x - rx, y - ry, x + rx, y + ry), fill=col + (alpha,))
    return fn


# ---------------------------------------------------------------- ground textures
def tex_grass(rng):
    n = normalize(fbm(rng, SIZE, 4, 5) * 0.7 + fbm(rng, SIZE, 16, 3) * 0.3)
    rgb = gradient(n, [(0, (62, 112, 44)), (0.45, (88, 146, 58)), (0.8, (118, 172, 70)), (1, (146, 190, 84))])
    img = to_img(posterize(rgb))
    img = wrapped_draw(img, blades(rng, 2600, [(70, 128, 48), (128, 182, 78), (56, 104, 40), (150, 196, 92)]))
    return img.filter(ImageFilter.SMOOTH)


def tex_forest(rng):
    n = normalize(fbm(rng, SIZE, 4, 5))
    rgb = gradient(n, [(0, (46, 62, 30)), (0.5, (70, 86, 40)), (1, (98, 104, 52))])
    img = to_img(posterize(rgb))
    img = wrapped_draw(img, blobs(rng, 700, [(112, 82, 40), (138, 104, 48), (84, 100, 42), (150, 120, 60)], (3, 7)))
    img = wrapped_draw(img, blades(rng, 900, [(60, 96, 40), (90, 120, 50)], (4, 9)))
    return img.filter(ImageFilter.SMOOTH)


def tex_dry(rng):
    n = normalize(fbm(rng, SIZE, 4, 5))
    rgb = gradient(n, [(0, (150, 128, 66)), (0.5, (184, 160, 84)), (1, (212, 190, 110))])
    img = to_img(posterize(rgb))
    img = wrapped_draw(img, blades(rng, 2000, [(200, 176, 96), (160, 136, 70), (222, 204, 128), (132, 128, 64)]))
    return img.filter(ImageFilter.SMOOTH)


def tex_sand(rng):
    warp = fbm(rng, SIZE, 4, 3)
    yy, xx = np.mgrid[0:SIZE, 0:SIZE] / SIZE
    ripples = 0.5 + 0.5 * np.sin((yy * 10 + xx * 3 + warp * 2.2) * 2 * math.pi)
    n = normalize(fbm(rng, SIZE, 8, 4) * 0.6 + ripples * 0.4)
    rgb = gradient(n, [(0, (196, 168, 116)), (0.5, (220, 196, 142)), (1, (238, 218, 168))])
    grain = (rng.random((SIZE, SIZE)) - 0.5) * 14
    rgb = posterize(rgb) + grain[..., None]
    return to_img(rgb).filter(ImageFilter.SMOOTH)


def tex_rock(rng):
    f1, f2 = voronoi(rng, SIZE, 38)
    edge = np.clip((f2 - f1) / 10.0, 0, 1)
    shade = normalize(fbm(rng, SIZE, 4, 5))
    facets = normalize(f1 / f1.max() * 0.4 + shade * 0.6)
    rgb = gradient(facets, [(0, (92, 92, 98)), (0.5, (124, 122, 124)), (1, (162, 158, 152))])
    rgb = posterize(rgb, 6, 0.7)
    rgb *= (0.55 + 0.45 * edge)[..., None]
    return to_img(rgb).filter(ImageFilter.SMOOTH)


def tex_snow(rng):
    n = normalize(fbm(rng, SIZE, 4, 5))
    rgb = gradient(n, [(0, (196, 212, 230)), (0.5, (226, 236, 246)), (1, (250, 252, 255))])
    img = to_img(posterize(rgb, 8, 0.4))
    sparkle = blobs(rng, 260, [(255, 255, 255), (214, 232, 255)], (0.8, 1.6), 230)
    return wrapped_draw(img, sparkle)


def tex_dirt(rng):
    n = normalize(fbm(rng, SIZE, 4, 5))
    rgb = gradient(n, [(0, (88, 64, 42)), (0.5, (116, 86, 56)), (1, (142, 110, 74))])
    img = to_img(posterize(rgb))
    img = wrapped_draw(img, blobs(rng, 900, [(150, 132, 112), (96, 84, 74), (170, 150, 120), (72, 56, 40)], (1.5, 4)))
    return img.filter(ImageFilter.SMOOTH)


def tex_tundra(rng):
    n = normalize(fbm(rng, SIZE, 4, 5) * 0.6 + fbm(rng, SIZE, 12, 3) * 0.4)
    rgb = gradient(n, [(0, (92, 100, 82)), (0.45, (118, 128, 98)), (0.75, (140, 146, 112)), (1, (176, 176, 150))])
    img = to_img(posterize(rgb))
    img = wrapped_draw(img, blobs(rng, 500, [(128, 140, 92), (160, 120, 110), (186, 182, 160)], (2, 6), 140))
    return img.filter(ImageFilter.SMOOTH)


# ---------------------------------------------------------------- water + icon
def tex_water_normal(rng):
    h = fbm(rng, SIZE, 8, 5)
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 6
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 6
    nz = np.ones_like(h)
    ln = np.sqrt(gx * gx + gy * gy + nz)
    rgb = np.stack([(-gx / ln) * 0.5 + 0.5, (-gy / ln) * 0.5 + 0.5, (nz / ln) * 0.5 + 0.5], -1) * 255
    return to_img(rgb)


def tex_noise(rng):
    n = normalize(fbm(rng, SIZE, 6, 5))
    return to_img(np.repeat(n[..., None] * 255, 3, -1))


def icon():
    s = 256
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((8, 8, s - 8, s - 8), radius=48, fill=(31, 75, 102, 255))
    d.ellipse((150, 40, 206, 96), fill=(244, 196, 92, 255))                                # sun
    d.polygon([(28, 196), (100, 70), (150, 150), (178, 116), (228, 196)], fill=(222, 232, 240, 255))
    d.polygon([(28, 196), (100, 70), (122, 110), (96, 120), (78, 150)], fill=(176, 194, 210, 255))
    d.rectangle((24, 190, 232, 232), fill=(88, 146, 58, 255))                              # meadow
    for x in (52, 84, 196):                                                                 # trees
        d.polygon([(x, 150), (x - 16, 196), (x + 16, 196)], fill=(46, 104, 52, 255))
    cx, cy, r = 140, 200, 22                                                                # gear
    for k in range(8):
        a = k * math.pi / 4
        d.rectangle((cx + math.cos(a) * r - 6, cy + math.sin(a) * r - 6,
                     cx + math.cos(a) * r + 6, cy + math.sin(a) * r + 6), fill=(214, 158, 64, 255))
    d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=(214, 158, 64, 255))
    d.ellipse((cx - 9, cy - 9, cx + 9, cy + 9), fill=(31, 75, 102, 255))
    return img


GROUND = [  # order = layer index in the terrain texture array (must match TerrainMaterials.cs)
    ("ground_00_gras", tex_grass),
    ("ground_01_waldboden", tex_forest),
    ("ground_02_trockengras", tex_dry),
    ("ground_03_sand", tex_sand),
    ("ground_04_fels", tex_rock),
    ("ground_05_schnee", tex_snow),
    ("ground_06_erde", tex_dirt),
    ("ground_07_tundra", tex_tundra),
]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for i, (name, fn) in enumerate(GROUND):
        fn(np.random.default_rng(SEED + i)).save(OUT / f"{name}.png", optimize=True)
        print("wrote", name)
    tex_water_normal(np.random.default_rng(SEED + 100)).save(OUT / "water_normal.png", optimize=True)
    tex_noise(np.random.default_rng(SEED + 101)).save(OUT / "noise.png", optimize=True)
    icon().save(OUT.parent / "icon.png", optimize=True)
    print("done ->", OUT)


if __name__ == "__main__":
    main()
