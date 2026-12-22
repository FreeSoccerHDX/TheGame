"""Generates assets/models/gnome.glb: the hero figure, the gnome of the Gnomeworks logo (src/World/CharacterModel.cs).

Conventions as in the game: 1 unit = 1 m, origin on the ground between the feet, faces -Z, the figure's
right side is +X. Rest pose: arms and legs straight down. The parts hang on named pivots (Hips, Torso, Head,
Beard, Hat, Arm_L/R, Forearm_L/R, Hand_L/R, Leg_L/R, Shin_L/R) that CharacterModel.cs rotates by name. Coat, Hair,
Ear_L/R, Nose, Eye_L/R, Brow_L/R, Moustache, Glove_L/R and Foot_L/R are own nodes too: the skin editor
(CharacterModelSkin.cs) scales or replaces them. Their pivots lie inside the body, so no size can detach them. The hands
are fists round a bar along Y: the game's tools go into Hand_R (the bow into Hand_L). Needs numpy only.

Usage: python tools/generate_gnome_model.py [output.glb], then import the project once (godot --headless --import).
"""
import json
import math
import os
import struct
import sys

import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
V = lambda *a: np.array(a, dtype=float)

# name: (sRGB hex, metallic, roughness)
MATERIALS = {
    "skin": ("E9AD87", 0.0, 0.75),
    "nose": ("E08F6C", 0.0, 0.65),
    "hat": ("C43D2F", 0.0, 0.9),
    "coat": ("21506B", 0.0, 0.9),
    "coat_dark": ("153A50", 0.0, 0.9),
    "pants": ("5A4636", 0.0, 0.95),
    "leather": ("553728", 0.0, 0.8),
    "sole": ("2E211A", 0.0, 0.95),
    "leather_light": ("8A5A36", 0.0, 0.8),
    "beard": ("DDD6C8", 0.0, 0.95),
    "brass": ("DBA340", 0.35, 0.4),
    "eye": ("17120F", 0.0, 0.2),
    "white": ("FFFFFF", 0.0, 0.4),
}


# ---------------------------------------------------------------- geometry: every shape is a closed mesh (vertices, triangles)

def oriented(verts, tris):
    """Turns the triangles outwards (positive volume)."""
    v, t = np.array(verts, float), np.array(tris, int)
    a, b, c = v[t[:, 0]], v[t[:, 1]], v[t[:, 2]]
    if np.einsum("ij,ij->i", a, np.cross(b, c)).sum() < 0:
        t = t[:, ::-1]
    return v, t


def rings(ring_list):
    """Closed skin over rings with the same point count, both ends capped."""
    n = len(ring_list[0])
    verts = [p for r in ring_list for p in r]
    tris = []
    for i in range(len(ring_list) - 1):
        for j in range(n):
            a, b = i * n + j, i * n + (j + 1) % n
            tris += [(a, b, b + n), (a, b + n, a + n)]
    for i in (0, len(ring_list) - 1):
        c = len(verts)
        verts.append(np.mean(ring_list[i], axis=0))
        for j in range(n):
            a, b = i * n + j, i * n + (j + 1) % n
            tris.append((b, a, c) if i == 0 else (a, b, c))
    return oriented(verts, tris)


def lathe(profile, segs=20, sz=1.0, center=(0, 0, 0)):
    """Profile [(radius, y)] turned round Y; sz flattens it in Z."""
    ang = np.arange(segs) * 2 * math.pi / segs
    return rings([[V(r * math.cos(a), y, r * sz * math.sin(a)) + V(*center) for a in ang] for r, y in profile])


def ellipsoid(center, radii, segs=16, rows=9):
    prof = [(max(math.sin(math.pi * i / rows), 1e-3), -math.cos(math.pi * i / rows)) for i in range(rows + 1)]
    v, t = lathe(prof, segs)
    return v * V(*radii) + V(*center), t


def spline(points, steps):
    """Catmull-Rom through rows of numbers."""
    p = np.array(points, float)
    p = np.vstack([2 * p[0] - p[1], p, 2 * p[-1] - p[-2]])
    out = []
    for i in range(1, len(p) - 2):
        for s in range(steps):
            t = s / steps
            out.append(0.5 * (2 * p[i] + (p[i + 1] - p[i - 1]) * t + (2 * p[i - 1] - 5 * p[i] + 4 * p[i + 1] - p[i + 2]) * t * t
                              + (3 * p[i] - p[i - 1] - 3 * p[i + 1] + p[i + 2]) * t ** 3))
    out.append(p[-2])
    return np.array(out)


def unit(v):
    return v / np.linalg.norm(v)


def tube(rows, segs=10, steps=3, ref=(0, 0, 1), flat=1.0, wave=None):
    """Tube along rows (x, y, z, radius); flat scales it across ref, wave(ring, angle) scales the radius."""
    pts = spline(rows, steps)
    out = []
    for i, row in enumerate(pts):
        d = unit(pts[min(i + 1, len(pts) - 1), :3] - pts[max(i - 1, 0), :3])
        u = unit(np.cross(V(*ref), d))
        w = np.cross(d, u)
        ring = []
        for j in range(segs):
            a = 2 * math.pi * j / segs
            r = max(row[3], 1e-3) * (wave(i / (len(pts) - 1), a) if wave else 1)
            ring.append(row[:3] + u * math.cos(a) * r + w * math.sin(a) * r * flat)
        out.append(ring)
    return rings(out)


def torus(center, rx, rz, r, segs=20, tube_segs=8, h=None):
    """Lying ring; h = half height when it is not round."""
    h = h or r
    verts, tris = [], []
    for i in range(segs):
        a = 2 * math.pi * i / segs
        for j in range(tube_segs):
            b = 2 * math.pi * (j + 0.5) / tube_segs
            verts.append(V(center[0] + (rx + r * math.cos(b)) * math.cos(a), center[1] + h * math.sin(b), center[2] + (rz + r * math.cos(b)) * math.sin(a)))
            c, d = ((i + 1) % segs) * tube_segs, (j + 1) % tube_segs
            tris += [(i * tube_segs + j, c + j, c + d), (i * tube_segs + j, c + d, i * tube_segs + d)]
    return oriented(verts, tris)


def ear_clip(poly):
    """Triangles of a simple counter-clockwise polygon."""
    idx, tris = list(range(len(poly))), []
    cross = lambda o, a, b: (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    while len(idx) > 3:
        for k in range(len(idx)):
            i, j, l = idx[k - 1], idx[k], idx[(k + 1) % len(idx)]
            a, b, c = poly[i], poly[j], poly[l]
            if cross(a, b, c) <= 1e-12:
                continue
            if any(cross(a, b, poly[m]) >= 0 and cross(b, c, poly[m]) >= 0 and cross(c, a, poly[m]) >= 0 for m in idx if m not in (i, j, l)):
                continue
            tris.append((i, j, l))
            idx.pop(k)
            break
        else:
            raise ValueError("polygon is not simple")
    return tris + [tuple(idx)]


def extrude(poly, thickness, origin, right, up):
    """Plate with a counter-clockwise outline in the plane right/up, centred on origin."""
    right, up = unit(V(*right)), unit(V(*up))
    n, count = np.cross(right, up), len(poly)
    verts = [V(*origin) + right * x + up * y + n * s * thickness / 2 for s in (-1, 1) for x, y in poly]
    caps = ear_clip(poly)
    tris = [(c, b, a) for a, b, c in caps] + [(a + count, b + count, c + count) for a, b, c in caps]
    for i in range(count):
        j = (i + 1) % count
        tris += [(i, j, j + count), (i, j + count, i + count)]
    return oriented(verts, tris)


def gear_outline(r_out, r_in, teeth):
    out = []
    for i in range(teeth):
        a = 2 * math.pi * i / teeth
        for da, r in ((-0.30, r_in), (-0.18, r_out), (0.18, r_out), (0.30, r_in)):
            b = a + da * 2 * math.pi / teeth
            out.append((r * math.cos(b), r * math.sin(b)))
    return out


def disc_outline(r, n=14):
    return [(r * math.cos(2 * math.pi * i / n), r * math.sin(2 * math.pi * i / n)) for i in range(n)]


def rounded_box(center, size, power=5.0, segs=20, rows=10):
    """Superellipsoid: a box with soft edges."""
    p = lambda v: math.copysign(abs(v) ** (2 / power), v)
    out = []
    for i in range(rows + 1):
        b = -math.pi / 2 + math.pi * i / rows
        cb = max(math.cos(b), 0.0) ** (2 / power) if 0 < i < rows else 0.02
        out.append([V(center[0] + size[0] / 2 * cb * p(math.cos(a)), center[1] + size[1] / 2 * p(math.sin(b)), center[2] + size[2] / 2 * cb * p(math.sin(a)))
                    for a in (2 * math.pi * (j + 0.5) / segs for j in range(segs))])
    return rings(out)


def mirrored(shape):
    v, t = shape
    return v * V(-1, 1, 1), t[:, ::-1]


# ---------------------------------------------------------------- the figure

class Node:
    def __init__(self, name, pivot, parent=None):
        self.name, self.pivot, self.children, self.parts = name, V(*pivot), [], {}
        self.parent = parent
        if parent:
            parent.children.append(self)

    def add(self, material, *shapes):
        self.parts.setdefault(material, []).extend(shapes)


def fist(node, center, axis, palm, curl=0.041):
    """Gloved fist round a bar through center along axis; palm points from the bar to the back of the hand; curl = radius of the fingers."""
    c, ax, pa = V(*center), unit(V(*axis)), V(*palm)
    pa = unit(pa - ax * pa.dot(ax))
    side = np.cross(ax, pa)
    v, t = ellipsoid((0, 0, 0), (1, 1, 1), 12, 7)
    basis = np.array([ax * 0.058, pa * 0.036, side * 0.05])
    node.add("leather_light", oriented(v @ basis + c + pa * 0.034, t))
    for k in range(4):  # fingers
        o = c + ax * (k - 1.5) * 0.027
        arc = [(*(o + (pa * math.cos(a) + side * math.sin(a)) * curl), r) for a, r in
               ((0.5, 0.013), (1.2, 0.0165), (2.1, 0.017), (3.0, 0.016), (3.6, 0.011))]
        node.add("leather_light", tube(arc, 7, 2, ref=ax))
    o = c + ax * 0.03  # thumb, from the other side
    arc = [(*(o + ax * 0.012 * i + (pa * math.cos(a) + side * math.sin(a)) * (curl + 0.002)), r) for i, (a, r) in
           enumerate(((-0.5, 0.016), (-1.2, 0.019), (-2.0, 0.018), (-2.6, 0.012)))]
    node.add("leather_light", tube(arc, 7, 2, ref=ax))


def build():
    root = Node("Gnome", (0, 0, 0))
    hips = Node("Hips", (0, 0.4, 0), root)
    torso = Node("Torso", (0, 0.45, 0), hips)
    head = Node("Head", (0, 0.95, 0), torso)
    beard = Node("Beard", (0, 1.05, -0.12), head)
    hat = Node("Hat", (0, 1.21, 0.01), head)

    # Legs with big boots, toes slightly up and outwards
    for name, s in (("Leg_L", -1), ("Leg_R", 1)):
        leg = Node(name, (s * 0.125, 0.4, 0), hips)
        shin = Node("Shin" + name[3:], (s * 0.125, 0.24, 0), leg)
        leg.add("pants", lathe([(0.03, 0.17), (0.08, 0.19), (0.103, 0.24), (0.106, 0.3), (0.11, 0.43)], 14, center=(s * 0.125, 0, 0)))
        foot = Node("Foot" + name[3:], (s * 0.127, 0.0, 0.03), shin)
        put = lambda m, shape, node=shin: node.add(m, shape if s > 0 else mirrored(shape))
        put("leather", tube([(0.128, 0.095, 0.09, 0.045), (0.128, 0.098, 0.06, 0.084), (0.13, 0.095, -0.02, 0.09), (0.138, 0.09, -0.11, 0.096),
                             (0.147, 0.1, -0.18, 0.082), (0.151, 0.11, -0.222, 0.052), (0.153, 0.116, -0.24, 0.012)], 14, 3, ref=(0, 1, 0), flat=0.84), foot)
        put("leather", lathe([(0.084, 0.08), (0.086, 0.14), (0.096, 0.2)], 14, center=(0.127, 0, 0.012)))
        put("leather_light", torus((0.126, 0.2, 0.006), 0.102, 0.102, 0.02, 14, 8, h=0.026))
        sole = [(0.132 + 0.1 * math.cos(a) - 0.018 * math.sin(a), 0, -0.06 + 0.178 * math.copysign(abs(math.sin(a)) ** 0.8, math.sin(a)))
                for a in (2 * math.pi * i / 18 for i in range(18))]
        put("sole", rings([[V(x, y, z) for x, _, z in sole] for y in (0.0, 0.034)]), foot)

    # Coat: round belly, flared hem, belt with a gear buckle, pouch, buttons under the beard
    sz = 0.86
    coat = Node("Coat", (0, 0.45, 0), torso)
    coat.add("coat", lathe([(0.255, 0.335), (0.285, 0.325), (0.29, 0.36), (0.272, 0.46), (0.284, 0.53), (0.29, 0.6), (0.278, 0.69), (0.25, 0.78),
                             (0.21, 0.87), (0.15, 0.94), (0.08, 0.975)], 24, sz))
    coat.add("coat_dark", torus((0, 0.345, 0), 0.283, 0.283 * sz, 0.014, 24, 8, h=0.026))
    coat.add("leather", torus((0, 0.485, 0), 0.274, 0.274 * sz, 0.017, 24, 8, h=0.036))
    coat.add("brass", extrude(gear_outline(0.062, 0.047, 8), 0.024, (0, 0.485, -0.257), (-1, 0, 0), (0, 1, 0)))
    coat.add("leather", extrude(disc_outline(0.02), 0.012, (0, 0.485, -0.27), (-1, 0, 0), (0, 1, 0)))
    coat.add("leather_light", rounded_box((-0.2, 0.43, -0.195), (0.115, 0.115, 0.075)))
    coat.add("leather", rounded_box((-0.2, 0.463, -0.2), (0.125, 0.06, 0.082)))
    coat.add("brass", ellipsoid((-0.2, 0.44, -0.243), (0.011, 0.011, 0.008), 8, 5))

    # Arms straight down, both hands closed round a bar along Y (the handle of the game's tools)
    for s, side in ((-1, "L"), (1, "R")):
        sh, el, wr = V(s * 0.25, 0.85, 0), V(s * 0.25, 0.655, 0), V(s * 0.25, 0.455, 0)
        arm = Node("Arm_" + side, sh, torso)
        fore = Node("Forearm_" + side, el, arm)
        hand = Node("Hand_" + side, wr, fore)
        down = lambda rows: tube([(sh[0], y, 0, r) for y, r in rows], 12, 3)
        arm.add("coat", down([(0.925, 0.03), (0.9, 0.066), (0.85, 0.086), (0.75, 0.079), (0.655, 0.071), (0.62, 0.058), (0.6, 0.03)]))
        fore.add("coat", down([(0.71, 0.03), (0.69, 0.056), (0.655, 0.07), (0.6, 0.071), (0.545, 0.076)]))
        fore.add("coat_dark", down([(0.565, 0.079), (0.545, 0.086), (0.52, 0.083)]))
        fore.add("leather_light", down([(0.54, 0.045), (0.5, 0.043), (0.48, 0.036)]))
        fist(Node("Glove_" + side, wr, hand), wr, (0, -1, 0), (s, 0, 0.35), curl=0.031)

    # Head
    head.add("skin", ellipsoid((0, 1.105, 0), (0.195, 0.2, 0.185), 20, 12), lathe([(0.09, 0.9), (0.09, 1.0)], 12))
    Node("Nose", (0, 1.108, -0.172), head).add("nose", ellipsoid((0, 1.108, -0.212), (0.062, 0.054, 0.056), 14, 9))
    moustache, hair = Node("Moustache", (0, 1.06, -0.21), head), Node("Hair", (0, 1.1, 0.03), head)
    for s in (-1, 1):
        flip, side = ((lambda x: x), "R") if s > 0 else (mirrored, "L")
        ear, eye, brow = Node("Ear_" + side, (s * 0.17, 1.1, 0), head), Node("Eye_" + side, (s * 0.07, 1.152, -0.165), head), Node("Brow_" + side, (s * 0.07, 1.19, -0.15), head)
        ear.add("skin", flip(tube([(0.165, 1.1, 0.0, 0.035), (0.21, 1.115, 0.012, 0.05), (0.262, 1.15, 0.03, 0.032), (0.3, 1.185, 0.045, 0.004)], 10, 3, flat=0.45)))
        ear.add("nose", flip(tube([(0.2, 1.112, -0.012, 0.018), (0.225, 1.125, -0.006, 0.026), (0.262, 1.153, 0.012, 0.008)], 8, 2, flat=0.4)))
        head.add("nose", ellipsoid((s * 0.112, 1.092, -0.124), (0.05, 0.034, 0.03), 16, 9))
        eye.add("eye", ellipsoid((s * 0.07, 1.152, -0.168), (0.0195, 0.025, 0.014), 12, 8))
        eye.add("white", ellipsoid((s * 0.07 - 0.007, 1.162, -0.181), (0.006, 0.007, 0.004), 8, 5))
        brow.add("beard", flip(tube([(0.026, 1.183, -0.174, 0.006), (0.055, 1.194, -0.166, 0.018), (0.095, 1.194, -0.146, 0.018), (0.135, 1.178, -0.118, 0.004)], 8, 3)))
        # Moustache, swept outwards with the ends up
        moustache.add("beard", flip(tube([(0.0, 1.068, -0.222, 0.022), (0.045, 1.058, -0.238, 0.038), (0.105, 1.03, -0.222, 0.036), (0.165, 1.022, -0.185, 0.024),
                                     (0.212, 1.05, -0.155, 0.004)], 10, 4)))
        # Sideburns and hair at the back
        hair.add("beard", flip(tube([(0.17, 1.215, -0.045, 0.03), (0.182, 1.14, -0.05, 0.036), (0.175, 1.05, -0.06, 0.05), (0.13, 0.98, -0.07, 0.05)], 10, 3)))
    hair.add("beard", ellipsoid((0, 1.1, 0.03), (0.206, 0.19, 0.182), 20, 12))

    # Beard: grooved, comes to a point above the buckle. Rows: y, z, half width, half depth
    rows = spline([(1.075, -0.085, 0.13, 0.08), (1.04, -0.09, 0.188, 0.125), (0.97, -0.112, 0.208, 0.15), (0.88, -0.15, 0.2, 0.15), (0.79, -0.188, 0.168, 0.128),
                   (0.7, -0.222, 0.118, 0.098), (0.62, -0.25, 0.06, 0.06), (0.565, -0.262, 0.004, 0.006)], 3)
    out = []
    for i, (y, z, w, d) in enumerate(rows):
        f = i / (len(rows) - 1)
        ring = []
        for j in range(44):
            a = 2 * math.pi * j / 44
            g = 1 + 0.1 * min(1, f * 4) * math.cos(11 * a + 1.1 * math.sin(f * 5))
            ring.append(V(math.cos(a) * w * g, y, z + math.sin(a) * d * g))
        out.append(ring)
    beard.add("beard", rings(out))

    # Hat: soft folds, tip bent to the figure's left with a brass ball, leather band with a gear
    folds = lambda f, a: 1 + 0.035 * math.sin(3 * a + 7 * f) * math.sin(math.pi * min(f * 1.3, 1)) + 0.03 * math.sin(f * 27) * (0.25 < f < 0.95)
    hat.add("hat", tube([(0, 1.205, 0.012, 0.222), (0, 1.29, 0.016, 0.205), (0.006, 1.39, 0.022, 0.172), (0.004, 1.5, 0.032, 0.133), (-0.018, 1.6, 0.04, 0.1),
                         (-0.07, 1.68, 0.044, 0.073), (-0.145, 1.705, 0.04, 0.052), (-0.21, 1.672, 0.032, 0.034), (-0.245, 1.615, 0.026, 0.018)], 20, 4, wave=folds))
    hat.add("leather", torus((0, 1.232, 0.012), 0.215, 0.215, 0.024, 24, 8, h=0.043))
    hat.add("brass", ellipsoid((-0.253, 1.583, 0.024), (0.043, 0.043, 0.043), 14, 9))
    hat.add("brass", extrude(gear_outline(0.062, 0.048, 10), 0.026, (0, 1.25, -0.232), (-1, 0, 0), (0, 1, 0)))
    hat.add("leather", extrude(disc_outline(0.021), 0.012, (0, 1.25, -0.247), (-1, 0, 0), (0, 1, 0)))
    return root


# ---------------------------------------------------------------- glb

def shaded(shapes, crease=48.0):
    """Joins shapes; normals are smooth across edges flatter than the crease angle, hard elsewhere."""
    pos, nor, idx = [], [], []
    limit = math.cos(math.radians(crease))
    for v, t in shapes:
        fn = np.cross(v[t[:, 1]] - v[t[:, 0]], v[t[:, 2]] - v[t[:, 0]])
        area = np.linalg.norm(fn, axis=1)
        keep = area > 1e-10
        t, fn = t[keep], fn[keep]
        n1 = fn / area[keep][:, None]
        around = {}
        for f, tri in enumerate(t):
            for c in tri:
                around.setdefault(int(c), []).append(f)
        seen = {}
        for f, tri in enumerate(t):
            for c in tri:
                fs = [g for g in around[int(c)] if n1[g] @ n1[f] >= limit]
                n = unit(fn[fs].sum(axis=0))
                key = (int(c), *np.round(n, 3))
                if key not in seen:
                    seen[key] = len(pos)
                    pos.append(v[c])
                    nor.append(n)
                idx.append(seen[key])
    return np.array(pos, "<f4"), np.array(nor, "<f4"), np.array(idx, "<u4")


def write_glb(path, root):
    blob, views, accessors, meshes, nodes = bytearray(), [], [], [], []
    names = list(MATERIALS)

    def accessor(data, target, kind, component):
        views.append({"buffer": 0, "byteOffset": len(blob), "byteLength": data.nbytes, "target": target})
        blob.extend(data.tobytes())
        acc = {"bufferView": len(views) - 1, "componentType": component, "count": len(data), "type": kind}
        if kind == "VEC3" and target == 34962:
            acc["min"], acc["max"] = data.min(axis=0).tolist(), data.max(axis=0).tolist()
        accessors.append(acc)
        return len(accessors) - 1

    def emit(node):
        index = len(nodes)
        entry = {"name": node.name}
        nodes.append(entry)
        offset = node.pivot - (node.parent.pivot if node.parent else 0)
        if np.abs(offset).max() > 0:
            entry["translation"] = [round(float(x), 5) for x in offset]
        if node.parts:
            prims = []
            for mat, shapes in node.parts.items():
                p, n, i = shaded(shapes)
                p = (p - node.pivot).astype("<f4")
                prims.append({"attributes": {"POSITION": accessor(p, 34962, "VEC3", 5126), "NORMAL": accessor(n, 34962, "VEC3", 5126)},
                              "indices": accessor(i, 34963, "SCALAR", 5125), "material": names.index(mat)})
            meshes.append({"name": node.name, "primitives": prims})
            entry["mesh"] = len(meshes) - 1
        if node.children:
            entry["children"] = [emit(c) for c in node.children]
        return index

    emit(root)
    linear = lambda c: c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4
    materials = [{"name": n, "pbrMetallicRoughness": {"baseColorFactor": [round(linear(int(h[i:i + 2], 16) / 255), 5) for i in (0, 2, 4)] + [1.0],
                                                      "metallicFactor": m, "roughnessFactor": r}} for n, (h, m, r) in MATERIALS.items()]
    doc = {"asset": {"version": "2.0", "generator": "generate_gnome_model.py"}, "scene": 0, "scenes": [{"nodes": [0]}], "nodes": nodes, "meshes": meshes,
           "materials": materials, "accessors": accessors, "bufferViews": views, "buffers": [{"byteLength": len(blob)}]}
    text = json.dumps(doc, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    with open(path, "wb") as f:
        f.write(struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(text) + 8 + len(blob)))
        f.write(struct.pack("<II", len(text), 0x4E4F534A) + text)
        f.write(struct.pack("<II", len(blob), 0x004E4942) + blob)
    tris = sum(accessors[p["indices"]]["count"] for m in meshes for p in m["primitives"]) // 3
    print(f"{path}: {tris} triangles, {len(nodes)} nodes, {os.path.getsize(path) // 1024} KB")


if __name__ == "__main__":
    write_glb(sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "assets", "models", "gnome.glb"), build())
