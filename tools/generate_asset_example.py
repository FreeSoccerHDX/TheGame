"""Builds the example asset pack tools/testmods_assets/asset_example (roadmap stage 45).

The pack overrides the flint icon (assets/icons/flint.png), adds a building model
(assets/models/asset_hut.glb, used by data/buildings.json via "model": "asset_hut") with its icon,
and replaces the chopping sound through the "assets.sounds" map (assets/audio/chop.ogg).

Needs Pillow and ffmpeg (libvorbis) on PATH. Run from the project root:
    python tools/generate_asset_example.py
"""
import json
import math
import os
import random
import struct
import subprocess
import tempfile
import wave

from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD = os.path.join(ROOT, "tools", "testmods_assets", "asset_example")
ASSETS = os.path.join(MOD, "assets")


def ensure(path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    return path


# ---------------------------------------------------------------- icons

def flint_icon():
    """The game's flint icon with a blue mod gem in the corner (clearly the same item, clearly replaced)."""
    base = Image.open(os.path.join(ROOT, "assets", "icons", "flint.png")).convert("RGBA")
    # cool blue tint
    px = base.load()
    for y in range(base.height):
        for x in range(base.width):
            r, g, b, a = px[x, y]
            if a:
                px[x, y] = (int(r * 0.55), int(g * 0.75), min(255, int(b * 1.1 + 60)), a)
    d = ImageDraw.Draw(base)
    d.ellipse((84, 84, 124, 124), fill=(40, 120, 230, 255), outline=(240, 250, 255, 255), width=4)
    d.polygon([(104, 92), (114, 104), (104, 116), (94, 104)], fill=(220, 240, 255, 255))
    base.save(ensure(os.path.join(ASSETS, "icons", "flint.png")))


def hut_icon():
    img = Image.new("RGBA", (128, 128), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rectangle((26, 62, 102, 112), fill=(150, 112, 70, 255), outline=(70, 48, 28, 255), width=4)
    d.polygon([(14, 66), (64, 18), (114, 66)], fill=(70, 140, 80, 255), outline=(30, 70, 40, 255))
    d.rectangle((54, 82, 74, 112), fill=(70, 45, 25, 255))
    d.ellipse((88, 88, 122, 122), fill=(40, 120, 230, 255), outline=(240, 250, 255, 255), width=3)
    img.save(ensure(os.path.join(ASSETS, "icons", "asset_hut.png")))


# ---------------------------------------------------------------- model (glb)

def box(x0, y0, z0, x1, y1, z1):
    """Positions, normals, indices of an axis-aligned box (outward faces, CCW)."""
    faces = [
        ((1, 0, 0), [(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)]),
        ((-1, 0, 0), [(x0, y0, z1), (x0, y1, z1), (x0, y1, z0), (x0, y0, z0)]),
        ((0, 1, 0), [(x0, y1, z0), (x0, y1, z1), (x1, y1, z1), (x1, y1, z0)]),
        ((0, -1, 0), [(x0, y0, z1), (x0, y0, z0), (x1, y0, z0), (x1, y0, z1)]),
        ((0, 0, 1), [(x1, y0, z1), (x1, y1, z1), (x0, y1, z1), (x0, y0, z1)]),
        ((0, 0, -1), [(x0, y0, z0), (x0, y1, z0), (x1, y1, z0), (x1, y0, z0)]),
    ]
    return quads(faces)


def quads(faces):
    pos, nor, idx = [], [], []
    for n, quad in faces:
        b = len(pos)
        pos += quad
        nor += [n] * 4
        idx += [b, b + 1, b + 2, b, b + 2, b + 3]
    return pos, nor, idx


def roof(w, d, y0, h):
    """Pyramid roof over a w x d base at height y0 (with a small overhang)."""
    x0, x1, z0, z1 = -w / 2, w / 2, -d / 2, d / 2
    top = (0.0, y0 + h, 0.0)
    corners = [(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)]
    pos, nor, idx = [], [], []
    for i in range(4):
        a, b = corners[i], corners[(i + 1) % 4]
        u = [b[k] - a[k] for k in range(3)]
        v = [top[k] - a[k] for k in range(3)]
        n = (u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0])
        ln = math.sqrt(sum(c * c for c in n)) or 1
        n = tuple(c / ln for c in n)
        if n[1] < 0:
            n = tuple(-c for c in n)
            a, b = b, a
        base = len(pos)
        pos += [a, b, top]
        nor += [n] * 3
        idx += [base, base + 1, base + 2]
    return pos, nor, idx


def write_glb(path, parts):
    """parts: list of (name, (pos, nor, idx), rgba). One mesh per part, one node each."""
    bin_data = bytearray()
    buffer_views, accessors, meshes, nodes, materials = [], [], [], [], []

    def add_view(data, target):
        while len(bin_data) % 4:
            bin_data.append(0)
        off = len(bin_data)
        bin_data.extend(data)
        buffer_views.append({"buffer": 0, "byteOffset": off, "byteLength": len(data), "target": target})
        return len(buffer_views) - 1

    for name, (pos, nor, idx), color in parts:
        pdata = b"".join(struct.pack("<3f", *p) for p in pos)
        ndata = b"".join(struct.pack("<3f", *n) for n in nor)
        idata = b"".join(struct.pack("<H", i) for i in idx)
        pv = add_view(pdata, 34962)
        nv = add_view(ndata, 34962)
        iv = add_view(idata, 34963)
        mins = [min(p[k] for p in pos) for k in range(3)]
        maxs = [max(p[k] for p in pos) for k in range(3)]
        accessors.append({"bufferView": pv, "componentType": 5126, "count": len(pos), "type": "VEC3", "min": mins, "max": maxs})
        pa = len(accessors) - 1
        accessors.append({"bufferView": nv, "componentType": 5126, "count": len(nor), "type": "VEC3"})
        na = len(accessors) - 1
        accessors.append({"bufferView": iv, "componentType": 5123, "count": len(idx), "type": "SCALAR"})
        ia = len(accessors) - 1
        linear = [c ** 2.2 for c in color[:3]] + [color[3]]  # glTF colours are linear; the table above is sRGB
        materials.append({"name": name, "pbrMetallicRoughness": {"baseColorFactor": linear, "metallicFactor": 0.0, "roughnessFactor": 0.9}})
        meshes.append({"name": name, "primitives": [{"attributes": {"POSITION": pa, "NORMAL": na}, "indices": ia, "material": len(materials) - 1}]})
        nodes.append({"name": name, "mesh": len(meshes) - 1})

    gltf = {
        "asset": {"version": "2.0", "generator": "tools/generate_asset_example.py"},
        "scene": 0,
        "scenes": [{"name": "asset_hut", "nodes": list(range(len(nodes)))}],
        "nodes": nodes,
        "meshes": meshes,
        "materials": materials,
        "accessors": accessors,
        "bufferViews": buffer_views,
        "buffers": [{"byteLength": len(bin_data)}],
    }
    js = json.dumps(gltf, separators=(",", ":")).encode("utf-8")
    while len(js) % 4:
        js += b" "
    while len(bin_data) % 4:
        bin_data.append(0)
    total = 12 + 8 + len(js) + 8 + len(bin_data)
    with open(ensure(path), "wb") as f:
        f.write(struct.pack("<4sII", b"glTF", 2, total))
        f.write(struct.pack("<I4s", len(js), b"JSON"))
        f.write(js)
        f.write(struct.pack("<I4s", len(bin_data), b"BIN\x00"))
        f.write(bin_data)


def hut_model():
    # Footprint 2 x 2 m, origin at its centre on the ground, door towards -Z (game convention).
    parts = [
        ("walls", box(-0.8, 0.0, -0.8, 0.8, 1.3, 0.8), (0.62, 0.45, 0.28, 1.0)),
        ("roof", roof(2.1, 2.1, 1.3, 1.1), (0.25, 0.55, 0.30, 1.0)),
        ("door", box(-0.25, 0.0, -0.84, 0.25, 0.9, -0.8), (0.30, 0.19, 0.10, 1.0)),
        ("gem", box(-0.15, 2.35, -0.15, 0.15, 2.65, 0.15), (0.16, 0.47, 0.90, 1.0)),
        ("base", box(-0.95, -0.05, -0.95, 0.95, 0.06, 0.95), (0.45, 0.44, 0.42, 1.0)),
    ]
    write_glb(os.path.join(ASSETS, "models", "asset_hut.glb"), parts)


# ---------------------------------------------------------------- sound (ogg)

def chop_sound():
    """A bright 'tock' with a short woody ring - clearly different from the game's chop."""
    rate = 44100
    n = int(rate * 0.35)
    rnd = random.Random(45)
    samples = []
    for i in range(n):
        t = i / rate
        env = math.exp(-t * 18)
        tone = 0.6 * math.sin(2 * math.pi * 620 * t) + 0.3 * math.sin(2 * math.pi * 1240 * t * (1 - t * 0.3))
        noise = rnd.uniform(-1, 1) * math.exp(-t * 60)
        v = (tone * env + 0.5 * noise) * 0.7
        samples.append(max(-1.0, min(1.0, v)))
    tmp = os.path.join(tempfile.mkdtemp(), "chop.wav")
    with wave.open(tmp, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes(b"".join(struct.pack("<h", int(s * 32000)) for s in samples))
    out = ensure(os.path.join(ASSETS, "audio", "chop.ogg"))
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", tmp, "-c:a", "libvorbis", "-q:a", "4",
                    "-map_metadata", "-1", "-fflags", "+bitexact", "-flags:a", "+bitexact", out], check=True)


if __name__ == "__main__":
    flint_icon()
    hut_icon()
    hut_model()
    chop_sound()
    print("asset_example written to", MOD)
