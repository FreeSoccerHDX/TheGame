using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: rounded, vertex-coloured shapes for figures, so that riders, bandits, troll and workers look like the hero (soft,
/// thick, strong colours) instead of being put together from capsules and boxes: <see cref="Loft"/> draws a skin over rings
/// along a line (body, limb, hood, horse neck), <see cref="Blob"/> an ellipsoid, <see cref="Block"/> a rounded box,
/// <see cref="Curve"/> a thin tapering strand. Everything of one pivot becomes one mesh (one draw call).
/// </summary>
public sealed class FigureShape
{
    /// <summary>One ring of a loft: centre, half width (across) and half depth, colour, and another colour on the front (-Z) side.</summary>
    public readonly record struct Ring(Vector3 C, float W, float D, Color Color, Color? Front = null);

    readonly List<Vector3> _v = new(), _n = new();
    readonly List<Color> _c = new();
    readonly List<int> _i = new();

    public static Ring R(float x, float y, float z, float w, float d, Color c, Color? front = null) => new(new Vector3(x, y, z), w, d, c, front);

    static float Spline(float a, float b, float c, float d, float t) =>
        0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * t * t + (3f * b - a - 3f * c + d) * t * t * t);

    static Vector3 Spline(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t) =>
        new(Spline(a.X, b.X, c.X, d.X, t), Spline(a.Y, b.Y, c.Y, d.Y, t), Spline(a.Z, b.Z, c.Z, d.Z, t));

    /// <summary>
    /// A smooth skin over the rings. Colours change at the rings without a blend when two rings lie close together.
    /// <paramref name="round"/>: how far the closed ends bulge (share of the ring's radius; 0 = flat).
    /// <paramref name="keep"/>: false for a triangle centre = left out (open shapes such as a saddle cloth).
    /// </summary>
    public FigureShape Loft(int sides, int steps, float round, Func<Vector3, bool> keep, params Ring[] rings)
    {
        var line = new List<Ring>();
        for (int k = 0; k < rings.Length - 1; k++)
        {
            Ring a = rings[Math.Max(0, k - 1)], b = rings[k], c = rings[k + 1], d = rings[Math.Min(rings.Length - 1, k + 2)];
            int n = (c.C - b.C).Length() < 0.03f ? 1 : steps;
            for (int s = 0; s < n; s++)
            {
                float t = (float)s / n;
                line.Add(new Ring(Spline(a.C, b.C, c.C, d.C, t), MathF.Max(0.001f, Spline(a.W, b.W, c.W, d.W, t)), MathF.Max(0.001f, Spline(a.D, b.D, c.D, d.D, t)),
                    b.Color.Lerp(c.Color, t), b.Front == null && c.Front == null ? null : (b.Front ?? b.Color).Lerp(c.Front ?? c.Color, t)));
            }
        }
        line.Add(rings[^1]);
        if (round > 0f)
        {
            // A dome over both ends.
            void Dome(bool start)
            {
                var e = start ? line[0] : line[^1];
                var dir = (start ? line[0].C - line[1].C : line[^1].C - line[^2].C).Normalized();
                float reach = MathF.Min(e.W, e.D) * round;
                foreach (float a in new[] { 0.45f, 0.95f, 1.35f })
                {
                    var ring = e with { C = e.C + dir * reach * MathF.Sin(a), W = e.W * MathF.Cos(a), D = e.D * MathF.Cos(a) };
                    if (start) line.Insert(0, ring);
                    else line.Add(ring);
                }
            }
            Dome(true);
            Dome(false);
        }
        int count = line.Count, first = _v.Count;
        var p = new Vector3[count, sides];
        for (int k = 0; k < count; k++)
        {
            var t = (line[Math.Min(count - 1, k + 1)].C - line[Math.Max(0, k - 1)].C).Normalized();
            var across = MathF.Abs(t.X) > 0.8f ? Vector3.Forward : Vector3.Right;
            var x = (across - t * across.Dot(t)).Normalized();
            var z = x.Cross(t);
            for (int s = 0; s < sides; s++)
            {
                float a = MathF.Tau * s / sides;
                p[k, s] = line[k].C + x * MathF.Cos(a) * line[k].W + z * MathF.Sin(a) * line[k].D;
            }
        }
        var centre = Vector3.Zero;
        for (int k = 0; k < count; k++)
        for (int s = 0; s < sides; s++)
        {
            Vector3 along = p[Math.Min(count - 1, k + 1), s] - p[Math.Max(0, k - 1), s], around = p[k, (s + 1) % sides] - p[k, (s + sides - 1) % sides];
            var n = around.Cross(along);
            var outward = p[k, s] - line[k].C;
            n = n.LengthSquared() < 1e-12f ? outward : n;
            if (n.Dot(outward) < 0f) n = -n;
            n = n.LengthSquared() < 1e-14f ? Vector3.Up : n.Normalized();
            float front = Mathf.SmoothStep(0.15f, 0.55f, -n.Z);
            Add(p[k, s], n, line[k].Front is { } f ? line[k].Color.Lerp(f, front) : line[k].Color);
        }
        // Flat (or almost closed) ends.
        int Cap(int k, bool start)
        {
            var dir = (start ? line[0].C - line[1].C : line[^1].C - line[^2].C).Normalized();
            int at = _v.Count;
            for (int s = 0; s < sides; s++) Add(p[k, s], dir, line[k].Color);
            Add(line[k].C, dir, line[k].Color);
            for (int s = 0; s < sides; s++) Tri(at + sides, at + s, at + (s + 1) % sides, keep);
            return at;
        }
        for (int k = 0; k < count - 1; k++)
        for (int s = 0; s < sides; s++)
        {
            int a = first + k * sides + s, b = first + k * sides + (s + 1) % sides, c = a + sides, d = b + sides;
            Tri(a, c, b, keep);
            Tri(b, c, d, keep);
        }
        if (keep == null)
        {
            Cap(0, true);
            Cap(count - 1, false);
        }
        return this;
    }

    public FigureShape Loft(int sides, params Ring[] rings) => Loft(sides, 3, 0.7f, null, rings);

    /// <summary>A strand: tapers from one thickness to the other along the points.</summary>
    public FigureShape Curve(Color color, float from, float to, params Vector3[] points)
    {
        var rings = new Ring[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            float r = Mathf.Lerp(from, to, points.Length == 1 ? 0f : (float)i / (points.Length - 1));
            rings[i] = new Ring(points[i], r, r, color);
        }
        return Loft(7, points.Length > 2 ? 3 : 1, 0.6f, null, rings);
    }

    /// <summary>An ellipsoid, on request with another colour on its lower half.</summary>
    public FigureShape Blob(Vector3 c, Vector3 r, Color color, Vector3? rot = null, int sides = 12, Color? under = null) => Super(c, r, color, rot, sides, 1f, under);

    /// <summary>A box with round edges (full size); <paramref name="edge"/> 0.1 = sharp, 1 = an ellipsoid.</summary>
    public FigureShape Block(Vector3 c, Vector3 size, Color color, Vector3? rot = null, float edge = 0.3f) => Super(c, size * 0.5f, color, rot, 12, edge, null);

    FigureShape Super(Vector3 c, Vector3 r, Color color, Vector3? rot, int sides, float e, Color? under)
    {
        static float P(float v, float e) => MathF.Sign(v) * MathF.Pow(MathF.Abs(v), e);
        var basis = Basis.FromEuler(rot ?? Vector3.Zero);
        int rows = Math.Max(4, sides / 2 + 1), first = _v.Count;
        for (int j = 0; j <= rows; j++)
        {
            float v = -MathF.PI / 2f + MathF.PI * j / rows, cv = MathF.Max(0f, MathF.Cos(v)), sv = MathF.Sin(v);
            for (int i = 0; i < sides; i++)
            {
                float u = MathF.Tau * (i + (e < 0.9f ? 0.5f : 0f)) / sides, cu = MathF.Cos(u), su = MathF.Sin(u);
                var p = new Vector3(P(cv, e) * P(cu, e) * r.X, P(sv, e) * r.Y, P(cv, e) * P(su, e) * r.Z);
                var n = new Vector3(P(cv, 2f - e) * P(cu, 2f - e) / r.X, P(sv, 2f - e) / r.Y, P(cv, 2f - e) * P(su, 2f - e) / r.Z);
                n = n.LengthSquared() < 1e-12f ? new Vector3(0f, MathF.Sign(sv), 0f) : n.Normalized();
                Add(c + basis * p, basis * n, under is { } lower && sv < -0.05f ? lower : color);
            }
        }
        for (int j = 0; j < rows; j++)
        for (int i = 0; i < sides; i++)
        {
            int a = first + j * sides + i, b = first + j * sides + (i + 1) % sides, d = a + sides, f = b + sides;
            Tri(a, d, b, null);
            Tri(b, d, f, null);
        }
        return this;
    }

    /// <summary>Everything added by <paramref name="half"/> also mirrored to the other side (x to -x).</summary>
    public FigureShape Both(Action<FigureShape, float> half)
    {
        half(this, -1f);
        half(this, 1f);
        return this;
    }

    void Add(Vector3 p, Vector3 n, Color c)
    {
        // A little light from above in the colour: folds and undersides stay readable in flat light.
        float k = 0.93f + 0.11f * n.Y;
        _v.Add(p);
        _n.Add(n);
        _c.Add(new Color(Mathf.Min(1f, c.R * k), Mathf.Min(1f, c.G * k), Mathf.Min(1f, c.B * k)));
    }

    /// <summary>Adds a triangle facing the way its normals point (Godot: clockwise = front).</summary>
    void Tri(int a, int b, int c, Func<Vector3, bool> keep)
    {
        Vector3 pa = _v[a], pb = _v[b], pc = _v[c], face = (pb - pa).Cross(pc - pa);
        if (face.LengthSquared() < 1e-14f || (keep != null && !keep((pa + pb + pc) / 3f))) return;
        if (face.Dot(_n[a] + _n[b] + _n[c]) > 0f) (b, c) = (c, b);
        _i.Add(a);
        _i.Add(b);
        _i.Add(c);
    }

    public int Triangles => _i.Count / 3;

    public ArrayMesh Build(Material material)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _v.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _n.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _c.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = _i.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    static readonly Dictionary<string, ArrayMesh> Cache = new();

    /// <summary>The mesh of a figure's part, built once for all figures of its kind.</summary>
    public static ArrayMesh Get(string key, Action<FigureShape> make)
    {
        if (Cache.TryGetValue(key, out var mesh)) return mesh;
        var shape = new FigureShape();
        make(shape);
        return Cache[key] = shape.Build(WorkerModel.VertexColorMaterial());
    }
}
