using System;
using System.Collections.Generic;
using System.Numerics;

namespace ModularSandbox.Game;

/// <summary>
/// 0.40 z-fighting detector (Godot-free): finds triangles that lie in (almost) the same plane, face the same way, overlap and
/// have different colours. The depth buffer cannot tell them apart, so they flicker while the camera moves. Works on the final
/// triangles of a scene (any rotation, several buildings together, the terrain), see src/World/CoplanarCollect.cs for the
/// collector. A pair only counts where a camera above the horizon can see it: regions covered by other parts are skipped.
/// </summary>
public static class CoplanarScan
{
    /// <summary>One triangle: corners, colour, the part (mesh) it belongs to. <see cref="Soft"/>: ground shadows and other decals that fade out by themselves where a surface lies at their height (never reported).</summary>
    public readonly record struct Tri(Vector3 A, Vector3 B, Vector3 C, Vector3 N, Vector3 Colour, int Part, bool Soft = false);

    /// <summary>A fighting region: the two parts, its centre, normal, the distance of the planes there and the area (m²) within the tolerance.</summary>
    public readonly record struct Hit(int PartA, int PartB, Vector3 At, Vector3 Normal, float Gap, float Area, Vector3 ColourA, Vector3 ColourB);

    /// <summary>Planes closer than this (m) count as the same one.</summary>
    public const float DefaultTolerance = 0.004f;
    const float Cell = 0.5f;
    /// <summary>Colour difference (sum of the channels) below which a fight is invisible.</summary>
    const float SameColour = 0.03f;

    /// <summary>Makes a triangle with its normal; <paramref name="outward"/> only gives the side. Null for slivers.</summary>
    public static Tri? Make(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Vector3 colour, int part, bool soft = false)
    {
        var n = Vector3.Cross(b - a, c - a);
        float len = n.Length();
        if (!(len > 2e-6f)) return null;
        n /= len;
        if (Vector3.Dot(n, outward) < 0) n = -n;
        return new Tri(a, b, c, n, colour, part, soft);
    }

    /// <summary>All visible fights, at most one per pair of triangles; pairs of one part count too (a part may hold several colours).</summary>
    public static List<Hit> Find(IReadOnlyList<Tri> tris, float tolerance = DefaultTolerance, float minArea = 0.0004f)
    {
        var hits = new List<Hit>();
        if (tris == null || tris.Count < 2) return hits;
        var index = new Grid(tris, tolerance);
        var poly = new List<Vector3>(8);
        var work = new List<Vector3>(8);
        for (int i = 0; i < tris.Count; i++)
        {
            var a = tris[i];
            if (a.Soft || a.N.Y < -0.1f) continue; // facing down: the camera is above
            foreach (int j in index.Near(i))
            {
                var b = tris[j];
                if (b.Soft) continue;
                if (Vector3.Dot(a.N, b.N) < 0.9995f) continue; // ~1.8 degrees
                var dc = Vector3.Abs(a.Colour - b.Colour);
                if (dc.X + dc.Y + dc.Z < SameColour) continue;
                if (!Overlap(a, b, tolerance, poly, work)) continue;
                float area = Area(poly, a.N);
                if (area < minArea) continue;
                var mid = Vector3.Zero;
                foreach (var p in poly) mid += p;
                mid /= poly.Count;
                if (!index.Visible(mid, a.N, tolerance, poly)) continue;
                hits.Add(new Hit(a.Part, b.Part, mid, a.N, Vector3.Dot(mid - b.A, b.N), area, a.Colour, b.Colour));
            }
        }
        return hits;
    }

    /// <summary>The part of triangle a (as a polygon) that lies over b within the tolerance of b's plane.</summary>
    static bool Overlap(in Tri a, in Tri b, float tol, List<Vector3> poly, List<Vector3> work)
    {
        poly.Clear();
        poly.Add(a.A);
        poly.Add(a.B);
        poly.Add(a.C);
        // Inside b's three edges (prism along b's normal).
        var centre = (b.A + b.B + b.C) / 3f;
        Span<Vector3> v = stackalloc Vector3[] { b.A, b.B, b.C };
        for (int e = 0; e < 3; e++)
        {
            var side = Vector3.Cross(b.N, v[(e + 1) % 3] - v[e]);
            if (Vector3.Dot(centre - v[e], side) < 0) side = -side;
            Clip(poly, work, v[e], side);
            if (poly.Count < 3) return false;
        }
        Clip(poly, work, b.A + b.N * tol, -b.N);
        if (poly.Count < 3) return false;
        Clip(poly, work, b.A - b.N * tol, b.N);
        return poly.Count >= 3;
    }

    /// <summary>Keeps the part of the polygon on the side of <paramref name="n"/>.</summary>
    static void Clip(List<Vector3> poly, List<Vector3> work, Vector3 at, Vector3 n)
    {
        work.Clear();
        for (int i = 0; i < poly.Count; i++)
        {
            var p = poly[i];
            var q = poly[(i + 1) % poly.Count];
            float dp = Vector3.Dot(p - at, n), dq = Vector3.Dot(q - at, n);
            if (dp >= 0) work.Add(p);
            if (dp >= 0 != dq >= 0) work.Add(p + (q - p) * (dp / (dp - dq)));
        }
        poly.Clear();
        poly.AddRange(work);
    }

    static float Area(List<Vector3> poly, Vector3 n)
    {
        var sum = Vector3.Zero;
        for (int i = 1; i + 1 < poly.Count; i++) sum += Vector3.Cross(poly[i] - poly[0], poly[i + 1] - poly[0]);
        return Math.Abs(Vector3.Dot(sum, n)) * 0.5f;
    }

    /// <summary>Triangles by half-metre cells: candidates for pairs and the rays of the visibility test.</summary>
    sealed class Grid
    {
        readonly IReadOnlyList<Tri> _tris;
        readonly Dictionary<(int, int, int), List<int>> _cells = new();
        readonly float _pad;
        readonly List<int> _near = new();
        readonly HashSet<int> _nearSeen = new();
        /// <summary>Directions to a camera: pitches 20°, 35° (the game's lowest), 55° and 80°, eight yaws, and straight up.</summary>
        static readonly Vector3[] Views = MakeViews();

        public Grid(IReadOnlyList<Tri> tris, float tol)
        {
            _tris = tris;
            _pad = tol + 0.001f;
            for (int i = 0; i < tris.Count; i++)
                foreach (var c in Cells(tris[i]))
                {
                    if (!_cells.TryGetValue(c, out var list)) _cells[c] = list = new List<int>(8);
                    list.Add(i);
                }
        }

        static Vector3[] MakeViews()
        {
            var list = new List<Vector3> { Vector3.UnitY };
            foreach (double pitch in new[] { 20.0, 35.0, 55.0, 80.0 })
                for (int k = 0; k < 8; k++)
                {
                    double p = pitch * Math.PI / 180, y = (k + 0.37) * Math.PI / 4;
                    list.Add(new Vector3((float)(Math.Cos(p) * Math.Sin(y)), (float)Math.Sin(p), (float)(Math.Cos(p) * Math.Cos(y))));
                }
            return list.ToArray();
        }

        static int C(float v) => (int)MathF.Floor(v / Cell);

        IEnumerable<(int, int, int)> Cells(Tri t)
        {
            var lo = Vector3.Min(t.A, Vector3.Min(t.B, t.C)) - new Vector3(_pad);
            var hi = Vector3.Max(t.A, Vector3.Max(t.B, t.C)) + new Vector3(_pad);
            for (int x = C(lo.X); x <= C(hi.X); x++)
            for (int y = C(lo.Y); y <= C(hi.Y); y++)
            for (int z = C(lo.Z); z <= C(hi.Z); z++)
            {
                // Skip cells the triangle's plane misses (big roofs fill a lot of empty boxes otherwise).
                var mid = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * Cell;
                float reach = (Math.Abs(t.N.X) + Math.Abs(t.N.Y) + Math.Abs(t.N.Z)) * Cell * 0.5f + _pad;
                if (Math.Abs(Vector3.Dot(mid - t.A, t.N)) <= reach) yield return (x, y, z);
            }
        }

        public List<int> Near(int i)
        {
            _near.Clear();
            _nearSeen.Clear();
            foreach (var c in Cells(_tris[i]))
                if (_cells.TryGetValue(c, out var list))
                    foreach (int j in list)
                        if (j > i && _nearSeen.Add(j)) _near.Add(j);
            return _near;
        }

        /// <summary>True if a camera sees the region: a ray from its middle (or near a corner) towards one of the views is free.</summary>
        public bool Visible(Vector3 mid, Vector3 n, float tol, List<Vector3> poly)
        {
            for (int k = -1; k < Math.Min(poly.Count, 4); k++)
            {
                var p = (k < 0 ? mid : mid + (poly[k] - mid) * 0.8f) + n * (tol + 0.002f);
                foreach (var d in Views)
                    if (Vector3.Dot(d, n) > 0.08f && Free(p, d)) return true;
            }
            return false;
        }

        bool Free(Vector3 o, Vector3 d)
        {
            // Walks the cells along the ray (at most 12 m: nothing in a scene is higher).
            int x = C(o.X), y = C(o.Y), z = C(o.Z);
            int sx = d.X > 0 ? 1 : -1, sy = d.Y > 0 ? 1 : -1, sz = d.Z > 0 ? 1 : -1;
            float Next(float v, float dir, int cell) => Math.Abs(dir) < 1e-6f ? float.MaxValue : ((dir > 0 ? cell + 1 : cell) * Cell - v) / dir;
            float tx = Next(o.X, d.X, x), ty = Next(o.Y, d.Y, y), tz = Next(o.Z, d.Z, z);
            float dx = Math.Abs(d.X) < 1e-6f ? float.MaxValue : Cell / Math.Abs(d.X), dy = Math.Abs(d.Y) < 1e-6f ? float.MaxValue : Cell / Math.Abs(d.Y), dz = Math.Abs(d.Z) < 1e-6f ? float.MaxValue : Cell / Math.Abs(d.Z);
            float t = 0;
            while (t < 12f)
            {
                if (_cells.TryGetValue((x, y, z), out var list))
                    foreach (int i in list)
                        if (!_tris[i].Soft && Crosses(_tris[i], o, d)) return false;
                if (tx <= ty && tx <= tz) { t = tx; tx += dx; x += sx; }
                else if (ty <= tz) { t = ty; ty += dy; y += sy; }
                else { t = tz; tz += dz; z += sz; }
            }
            return true;
        }

        static bool Crosses(in Tri t, Vector3 o, Vector3 d)
        {
            var e1 = t.B - t.A;
            var e2 = t.C - t.A;
            var p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (Math.Abs(det) < 1e-9f) return false;
            float inv = 1f / det;
            var s = o - t.A;
            float u = Vector3.Dot(s, p) * inv;
            if (u < -1e-5f || u > 1.00001f) return false;
            var q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(d, q) * inv;
            return v >= -1e-5f && u + v <= 1.00001f && Vector3.Dot(e2, q) * inv > 1e-4f;
        }
    }
}
