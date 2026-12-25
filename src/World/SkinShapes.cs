using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// A closed solid for the hero's skin parts (CharacterModelSkin.cs): the shapes of tools/generate_gnome_model.py at run
/// time, in the figure's coordinates (metres, feet at y = 0, faces -Z, his right side is +X).
/// </summary>
public sealed class SkinShape
{
    public Vector3[] V;
    public int[] T;

    SkinShape(List<Vector3> v, List<int> t)
    {
        V = v.ToArray();
        T = t.ToArray();
        // Counter-clockwise seen from outside (positive volume).
        float volume = 0f;
        var o = V[0];
        for (int i = 0; i < T.Length; i += 3) volume += (V[T[i]] - o).Dot((V[T[i + 1]] - o).Cross(V[T[i + 2]] - o));
        if (volume < 0f) Flip();
    }

    void Flip()
    {
        for (int i = 0; i < T.Length; i += 3) (T[i + 1], T[i + 2]) = (T[i + 2], T[i + 1]);
    }

    /// <summary>Moves every point; <paramref name="mirrors"/> = the map turns the solid inside out.</summary>
    public SkinShape Map(Func<Vector3, Vector3> f, bool mirrors = false)
    {
        for (int i = 0; i < V.Length; i++) V[i] = f(V[i]);
        if (mirrors) Flip();
        return this;
    }

    /// <summary>Turns the shape round <paramref name="centre"/> (radians, axis X, Y or Z).</summary>
    public SkinShape Turn(Vector3 axis, float angle, Vector3 centre) => Map(p => centre + (p - centre).Rotated(axis, angle));

    /// <summary>Skin over rings with the same point count, both ends capped.</summary>
    public static SkinShape Rings(IReadOnlyList<Vector3[]> rings)
    {
        int n = rings[0].Length;
        var v = new List<Vector3>(rings.Count * n + 2);
        var t = new List<int>();
        foreach (var ring in rings) v.AddRange(ring);
        for (int i = 0; i < rings.Count - 1; i++)
        for (int j = 0; j < n; j++)
        {
            int a = i * n + j, b = i * n + (j + 1) % n;
            t.AddRange(new[] { a, b, b + n, a, b + n, a + n });
        }
        foreach (int i in new[] { 0, rings.Count - 1 })
        {
            int c = v.Count;
            v.Add(rings[i].Aggregate(Vector3.Zero, (x, y) => x + y) / n);
            for (int j = 0; j < n; j++)
            {
                int a = i * n + j, b = i * n + (j + 1) % n;
                t.AddRange(i == 0 ? new[] { b, a, c } : new[] { a, b, c });
            }
        }
        return new SkinShape(v, t);
    }

    /// <summary>Profile (radius, y) turned round the Y axis through (cx, cz); <paramref name="wave"/>(angle) scales the radius.</summary>
    public static SkinShape Lathe(float cx, float cz, int segs, Func<float, float> wave, params (float R, float Y)[] profile) =>
        Rings(profile.Select(p => Enumerable.Range(0, segs).Select(i =>
        {
            float a = i * Mathf.Tau / segs, r = Mathf.Max(p.R, 0.001f) * (wave?.Invoke(a) ?? 1f);
            return new Vector3(cx + r * Mathf.Cos(a), p.Y, cz + r * Mathf.Sin(a));
        }).ToArray()).ToList());

    public static SkinShape Ball(float x, float y, float z, float rx, float ry, float rz, int segs = 14, int rows = 9)
    {
        var profile = new (float, float)[rows + 1];
        for (int i = 0; i <= rows; i++) profile[i] = (Mathf.Sin(Mathf.Pi * i / rows), -Mathf.Cos(Mathf.Pi * i / rows));
        return Lathe(0f, 0f, segs, null, profile).Map(p => new Vector3(x + p.X * rx, y + p.Y * ry, z + p.Z * rz));
    }

    public static SkinShape Ball(float x, float y, float z, float r) => Ball(x, y, z, r, r, r, r < 0.03f ? 8 : 14, r < 0.03f ? 6 : 9);

    /// <summary>Tube through rows (x, y, z, radius); <paramref name="flat"/> scales it along <paramref name="across"/>.</summary>
    public static SkinShape Tube(Vector3 across, float flat, int segs, int steps, params Vector4[] rows)
    {
        var p = new List<Vector4> { 2f * rows[0] - rows[1] };
        p.AddRange(rows);
        p.Add(2f * rows[^1] - rows[^2]);
        var pts = new List<Vector4>();
        for (int i = 1; i < p.Count - 2; i++)
        for (int s = 0; s < steps; s++)
        {
            float t = (float)s / steps;
            pts.Add(0.5f * (2f * p[i] + (p[i + 1] - p[i - 1]) * t + (2f * p[i - 1] - 5f * p[i] + 4f * p[i + 1] - p[i + 2]) * (t * t)
                            + (3f * p[i] - p[i - 1] - 3f * p[i + 1] + p[i + 2]) * (t * t * t)));
        }
        pts.Add(rows[^1]);
        static Vector3 At(Vector4 q) => new(q.X, q.Y, q.Z);
        var rings = new List<Vector3[]>();
        for (int i = 0; i < pts.Count; i++)
        {
            var d = (At(pts[Math.Min(i + 1, pts.Count - 1)]) - At(pts[Math.Max(i - 1, 0)])).Normalized();
            var u = across.Cross(d);
            u = u.LengthSquared() < 1e-6f ? (Mathf.Abs(d.X) < 0.9f ? Vector3.Right : Vector3.Up).Cross(d).Normalized() : u.Normalized();
            var w = d.Cross(u);
            float r = Mathf.Max(pts[i].W, 0.001f);
            var ring = new Vector3[segs];
            for (int j = 0; j < segs; j++)
            {
                float a = Mathf.Tau * j / segs;
                ring[j] = At(pts[i]) + u * (Mathf.Cos(a) * r) + w * (Mathf.Sin(a) * r * flat);
            }
            rings.Add(ring);
        }
        return Rings(rings);
    }

    public static SkinShape Tube(params Vector4[] rows) => Tube(Vector3.Back, 1f, 10, 3, rows);

    /// <summary>Ring lying round the Y axis; <paramref name="h"/> = half its height.</summary>
    public static SkinShape Torus(float x, float y, float z, float rx, float rz, float r, float h = 0f, int segs = 22, int tube = 8)
    {
        if (h <= 0f) h = r;
        var v = new List<Vector3>();
        var t = new List<int>();
        for (int i = 0; i < segs; i++)
        {
            float a = Mathf.Tau * i / segs;
            for (int j = 0; j < tube; j++)
            {
                float b = Mathf.Tau * (j + 0.5f) / tube;
                v.Add(new Vector3(x + (rx + r * Mathf.Cos(b)) * Mathf.Cos(a), y + h * Mathf.Sin(b), z + (rz + r * Mathf.Cos(b)) * Mathf.Sin(a)));
                int c = (i + 1) % segs * tube, d = (j + 1) % tube, e = i * tube;
                t.AddRange(new[] { e + j, c + j, c + d, e + j, c + d, e + d });
            }
        }
        return new SkinShape(v, t);
    }

    /// <summary>Ring facing the viewer (round the Z axis), e.g. a lens frame.</summary>
    public static SkinShape Hoop(float x, float y, float z, float radius, float r) =>
        Torus(x, y, z, radius, radius, r, segs: 18, tube: 6).Turn(Vector3.Right, Mathf.Pi / 2f, new Vector3(x, y, z));

    /// <summary>Plate with a simple outline in the plane <paramref name="right"/>/<paramref name="up"/>, centred on <paramref name="origin"/>.</summary>
    public static SkinShape Plate(Vector2[] outline, float thickness, Vector3 origin, Vector3 right, Vector3 up)
    {
        int n = outline.Length;
        var normal = right.Cross(up);
        var v = new List<Vector3>();
        foreach (float s in new[] { -0.5f, 0.5f })
            foreach (var q in outline) v.Add(origin + right * q.X + up * q.Y + normal * (s * thickness));
        // The caps and the sides must agree on the direction, so the outline is made counter-clockwise first.
        float area = 0f;
        for (int i = 0; i < n; i++) area += outline[i].Cross(outline[(i + 1) % n]);
        var t = new List<int>();
        int[] caps = Geometry2D.TriangulatePolygon(outline);
        if (caps.Length == 0) throw new ArgumentException("outline crosses itself");
        for (int i = 0; i < caps.Length; i += 3)
        {
            int a = caps[i], b = caps[i + 1], c = caps[i + 2];
            bool ccw = (outline[b] - outline[a]).Cross(outline[c] - outline[a]) > 0f;
            if (ccw != area > 0f) (b, c) = (c, b);
            t.AddRange(new[] { c, b, a, a + n, b + n, c + n });
        }
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            t.AddRange(new[] { i, j, j + n, i, j + n, i + n });
        }
        return new SkinShape(v, t);
    }

    /// <summary>
    /// Curved sheet with a front and a back face over u, v in 0..1 (cape, mouth): both faces are functions, so it can
    /// follow any surface. The rims are closed.
    /// </summary>
    public static SkinShape Sheet(int nu, int nv, Func<float, float, Vector3> front, Func<float, float, Vector3> back)
    {
        var v = new List<Vector3>();
        var t = new List<int>();
        foreach (var f in new[] { front, back })
            for (int i = 0; i <= nu; i++)
            for (int j = 0; j <= nv; j++) v.Add(f((float)i / nu, (float)j / nv));
        int w = nv + 1, m = (nu + 1) * w;
        void Quad(int a, int b, int c, int d) => t.AddRange(new[] { a, b, c, a, c, d });
        for (int i = 0; i < nu; i++)
        for (int j = 0; j < nv; j++)
        {
            int a = i * w + j;
            Quad(a, a + w, a + w + 1, a + 1);
            Quad(m + a, m + a + 1, m + a + w + 1, m + a + w);
        }
        for (int i = 0; i < nu; i++)
        {
            int a = i * w, b = i * w + nv;
            Quad(a, m + a, m + a + w, a + w);
            Quad(b, b + w, m + b + w, m + b);
        }
        for (int j = 0; j < nv; j++)
        {
            int a = j, b = nu * w + j;
            Quad(a, a + 1, m + a + 1, m + a);
            Quad(b, m + b, m + b + 1, b + 1);
        }
        return new SkinShape(v, t);
    }

    /// <summary>Box with soft edges (superellipsoid).</summary>
    public static SkinShape Box(float x, float y, float z, float sx, float sy, float sz)
    {
        const int segs = 20, rows = 10;
        static float P(float q) => Mathf.Sign(q) * Mathf.Pow(Mathf.Abs(q), 0.4f);
        var rings = new List<Vector3[]>();
        for (int i = 0; i <= rows; i++)
        {
            float b = -Mathf.Pi / 2f + Mathf.Pi * i / rows;
            float cb = i is > 0 and < rows ? Mathf.Pow(Mathf.Max(0f, Mathf.Cos(b)), 0.4f) : 0.02f;
            rings.Add(Enumerable.Range(0, segs).Select(j =>
            {
                float a = Mathf.Tau * (j + 0.5f) / segs;
                return new Vector3(x + sx / 2f * cb * P(Mathf.Cos(a)), y + sy / 2f * P(Mathf.Sin(b)), z + sz / 2f * cb * P(Mathf.Sin(a)));
            }).ToArray());
        }
        return Rings(rings);
    }

    public static Vector2[] Star(float r, int points, float inner = 0.42f) =>
        Enumerable.Range(0, points * 2).Select(i => Vector2.Up.Rotated(Mathf.Pi * i / points) * (i % 2 == 0 ? -r : -r * inner)).ToArray();

    public static Vector2[] Disc(float r, int n = 16) => Enumerable.Range(0, n).Select(i => Vector2.Right.Rotated(Mathf.Tau * i / n) * r).ToArray();
}

/// <summary>One mesh of a skin part, collected as shapes per material name.</summary>
public sealed class SkinMesh
{
    readonly List<(string Material, SkinShape Shape)> _shapes = new();

    public void Add(string material, params SkinShape[] shapes)
    {
        foreach (var s in shapes) _shapes.Add((material, s));
    }

    /// <summary>The shape and its mirror image on the other side.</summary>
    public void Both(string material, Func<SkinShape> shape)
    {
        Add(material, shape(), shape().Map(p => p with { X = -p.X }, mirrors: true));
    }

    public void Mirror()
    {
        foreach (var (_, s) in _shapes) s.Map(p => p with { X = -p.X }, mirrors: true);
    }

    /// <summary>Godot mesh relative to the pivot, one surface per material; smooth across edges flatter than 48°.</summary>
    public (ArrayMesh Mesh, string[] Materials) Build(Vector3 pivot)
    {
        var mesh = new ArrayMesh();
        var names = new List<string>();
        foreach (var group in _shapes.GroupBy(s => s.Material))
        {
            var pos = new List<Vector3>();
            var nor = new List<Vector3>();
            var idx = new List<int>();
            foreach (var (_, s) in group) Shade(s, pivot, pos, nor, idx);
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = nor.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            names.Add(group.Key);
        }
        return (mesh, names.ToArray());
    }

    internal static void Shade(SkinShape s, Vector3 pivot, List<Vector3> pos, List<Vector3> nor, List<int> idx)
    {
        float limit = Mathf.Cos(Mathf.DegToRad(48f));
        int count = s.T.Length / 3;
        var area = new Vector3[count]; // face normal times twice the area
        var unit = new Vector3[count];
        var around = new List<int>[s.V.Length];
        for (int f = 0; f < count; f++)
        {
            Vector3 a = s.V[s.T[f * 3]], b = s.V[s.T[f * 3 + 1]], c = s.V[s.T[f * 3 + 2]];
            area[f] = (b - a).Cross(c - a);
            float len = area[f].Length();
            if (len < 1e-10f) continue;
            unit[f] = area[f] / len;
            for (int k = 0; k < 3; k++) (around[s.T[f * 3 + k]] ??= new List<int>()).Add(f);
        }
        var seen = new Dictionary<(int, Vector3I), int>();
        for (int f = 0; f < count; f++)
        {
            if (unit[f] == Vector3.Zero) continue;
            for (int k = 0; k < 3; k++)
            {
                int c = s.T[f * 3 + (3 - k) % 3]; // clockwise: Godot's front faces
                var n = Vector3.Zero;
                foreach (int g in around[c])
                    if (unit[g].Dot(unit[f]) >= limit) n += area[g];
                n = n.Normalized();
                var key = (c, new Vector3I(Mathf.RoundToInt(n.X * 500f), Mathf.RoundToInt(n.Y * 500f), Mathf.RoundToInt(n.Z * 500f)));
                if (!seen.TryGetValue(key, out int at))
                {
                    seen[key] = at = pos.Count;
                    pos.Add(s.V[c] - pivot);
                    nor.Add(n);
                }
                idx.Add(at);
            }
        }
    }
}
