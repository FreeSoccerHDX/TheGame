"""Generates the 0.36 icons in the style of tools/generate_icons.py (stylized, outlined, soft drop shadow):
wattle_fence.png (Flechtzaun, build menu "Verteidigung"): upright stakes with branches woven between them;
brushwood.png (Reisigbündel, item): a bundle of twigs tied with a cord. 128x128 RGBA.

Usage:  python -I tools/generate_icons_wattle.py [output_dir] [preview.png]
Default output: assets/icons next to this tools folder. Fixed seed, reproducible output.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402
from generate_icons import render  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "assets" / "icons"
PREVIEW = Path(sys.argv[2]) if len(sys.argv) > 2 else None
SEED = 20261211

WOOD = [(92, 58, 32), (132, 88, 50), (170, 120, 70)]
TWIG = [(104, 74, 40), (146, 108, 62), (186, 148, 92)]
CORD = [(170, 40, 30), (214, 70, 50)]


def icon_wattle(ic, rng):
    ground = 430
    posts = [70, 190, 310, 430]
    with ic.piece() as L:  # stakes
        for x in posts:
            L.poly([(x - 14, ground), (x + 14, ground), (x + 12, 110), (x, 82), (x - 12, 110)], WOOD[1])
    for row in range(5):  # woven branches, alternating in front of / behind the stakes
        y = 150 + row * 55
        with ic.piece() as L:
            pts = []
            for i, x in enumerate(range(40, 470, 30)):
                wob = 10 if (i + row) % 4 < 2 else -10
                pts.append((x, y + wob))
            L.line(pts, TWIG[1 + row % 2], 18)
            L.line([(p[0], p[1] - 4) for p in pts], TWIG[2], 5)


def icon_brushwood(ic, rng):
    cx, cy = 256, 270
    with ic.piece() as L:  # twigs
        for i in range(-5, 6):
            dy = i * 14
            tilt = rng.uniform(-14, 14)
            L.line([(cx - 200, cy + dy - 70 + tilt), (cx + 200, cy + dy + 70 - tilt)], TWIG[i % 3], 18)
        for x0, y0, x1, y1 in [(cx + 120, cy + 40, cx + 200, cy - 10), (cx - 140, cy - 40, cx - 210, cy + 10), (cx + 60, cy + 20, cx + 110, cy + 110)]:
            L.line([(x0, y0), (x1, y1)], TWIG[0], 9)
    with ic.piece() as L:  # cord
        for off in (-70, 60):
            L.poly([(cx + off - 16, cy - 90 + off * 0.3), (cx + off + 16, cy - 90 + off * 0.3),
                    (cx + off + 16, cy + 90 + off * 0.3), (cx + off - 16, cy + 90 + off * 0.3)], CORD[0])
            L.line([(cx + off - 6, cy - 84 + off * 0.3), (cx + off - 6, cy + 84 + off * 0.3)], CORD[1], 6)


ICONS = [("wattle_fence", icon_wattle), ("brushwood", icon_brushwood)]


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
