using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: the triangles of simple meshes without asking the renderer. Godot reads the arrays of a mesh back from the graphics
/// card, also those of a BoxMesh; each time the processor waits for the card. Baking a castle (some hundred parts) stopped the
/// picture for up to a second when it was seen for the first time. The shapes here have the same surface as Godot's
/// (tour step "models49" compares them); any thread.
/// </summary>
public static class MeshShapes
{
    public readonly record struct Shape(Vector3[] Vertices, Vector3[] Normals, int[] Indices);

    /// <summary>Arrays of meshes made here in code, until the model is baked (by instance id).</summary>
    static readonly ConcurrentDictionary<ulong, Shape> Made = new();
    const int MadeLimit = 20000;

    /// <summary>Remembers what an ArrayMesh was made of (one surface).</summary>
    public static void Remember(ArrayMesh mesh, Vector3[] vertices, Vector3[] normals, int[] indices = null)
    {
        if (Made.Count > MadeLimit) Made.Clear(); // models that were never baked
        Made[mesh.GetInstanceId()] = new Shape(vertices, normals, indices);
    }

    public static void Forget(Mesh mesh) => Made.TryRemove(mesh.GetInstanceId(), out _);

    /// <summary>The surface of a mesh, or null: only the renderer knows it.</summary>
    public static Shape? Of(Mesh mesh, int surface)
    {
        switch (mesh)
        {
            case ArrayMesh when surface == 0 && Made.TryGetValue(mesh.GetInstanceId(), out var known): return known;
            case BoxMesh b when b.SubdivideWidth == 0 && b.SubdivideHeight == 0 && b.SubdivideDepth == 0 && !b.FlipFaces: return Box(b.Size);
            case PrismMesh p when p.SubdivideWidth == 0 && p.SubdivideHeight == 0 && p.SubdivideDepth == 0 && !p.FlipFaces: return Prism(p.Size, p.LeftToRight);
            case CylinderMesh c when !c.FlipFaces: return Cylinder(c.TopRadius, c.BottomRadius, c.Height, c.RadialSegments, c.Rings, c.CapTop, c.CapBottom);
            case SphereMesh s when !s.IsHemisphere && !s.FlipFaces: return Sphere(s.Radius, s.Height, s.RadialSegments, s.Rings);
            case TorusMesh t when !t.FlipFaces: return Torus(t.InnerRadius, t.OuterRadius, t.Rings, t.RingSegments);
            case CapsuleMesh k when !k.FlipFaces: return Capsule(k.Radius, k.Height, k.RadialSegments, k.Rings);
            default: return null;
        }
    }

    sealed class Builder
    {
        public readonly List<Vector3> V = new(), N = new();
        public readonly List<int> I = new();

        /// <summary>A flat face with its corners clockwise seen from outside.</summary>
        public void Face(params ReadOnlySpan<Vector3> p)
        {
            int start = V.Count;
            var normal = (p[2] - p[0]).Cross(p[1] - p[0]).Normalized();
            foreach (var v in p)
            {
                V.Add(v);
                N.Add(normal);
            }
            for (int i = 2; i < p.Length; i++) // from the second corner on: the engine divides its rectangles that way
            {
                I.Add(start + 1 % p.Length);
                I.Add(start + i);
                I.Add(start + (i + 1) % p.Length);
            }
        }

        public void Add(Vector3 v, Vector3 n)
        {
            V.Add(v);
            N.Add(n);
        }

        /// <summary>The two triangles between the points i - 1 and i of two rows.</summary>
        public void Quad(int previous, int current, int i)
        {
            I.Add(previous + i - 1);
            I.Add(previous + i);
            I.Add(current + i - 1);
            I.Add(previous + i);
            I.Add(current + i);
            I.Add(current + i - 1);
        }

        public Shape Done() => new(V.ToArray(), N.ToArray(), I.ToArray());
    }

    static Shape Box(Vector3 size)
    {
        var h = size * 0.5f;
        var b = new Builder();
        Vector3 P(int x, int y, int z) => new(h.X * x, h.Y * y, h.Z * z);
        b.Face(P(-1, 1, 1), P(1, 1, 1), P(1, -1, 1), P(-1, -1, 1));
        b.Face(P(1, 1, -1), P(-1, 1, -1), P(-1, -1, -1), P(1, -1, -1));
        b.Face(P(1, 1, 1), P(1, 1, -1), P(1, -1, -1), P(1, -1, 1));
        b.Face(P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), P(-1, -1, -1));
        b.Face(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1));
        b.Face(P(-1, -1, 1), P(1, -1, 1), P(1, -1, -1), P(-1, -1, -1));
        return b.Done();
    }

    static Shape Prism(Vector3 size, float leftToRight)
    {
        var h = size * 0.5f;
        float top = -h.X + size.X * leftToRight;
        var b = new Builder();
        Vector3 L(float z) => new(-h.X, -h.Y, z);
        Vector3 R(float z) => new(h.X, -h.Y, z);
        Vector3 T(float z) => new(top, h.Y, z);
        b.Face(T(h.Z), R(h.Z), L(h.Z));
        b.Face(T(-h.Z), L(-h.Z), R(-h.Z));
        b.Face(T(h.Z), T(-h.Z), R(-h.Z), R(h.Z));
        b.Face(T(-h.Z), T(h.Z), L(h.Z), L(-h.Z));
        b.Face(L(h.Z), R(h.Z), R(-h.Z), L(-h.Z));
        return b.Done();
    }

    static (float X, float Z) Around(int i, int segments)
    {
        if (i == segments) return (0f, 1f);
        float a = Mathf.Tau * i / segments;
        return (Mathf.Sin(a), Mathf.Cos(a));
    }

    static Shape Cylinder(float top, float bottom, float height, int segments, int rings, bool capTop, bool capBottom)
    {
        var b = new Builder();
        float slope = (bottom - top) / height;
        for (int j = 0, row = 0, last = 0; j <= rings + 1; j++, last = row, row = b.V.Count)
        {
            float t = (float)j / (rings + 1), radius = top + (bottom - top) * t, y = height * 0.5f - height * t;
            for (int i = 0; i <= segments; i++)
            {
                var (x, z) = Around(i, segments);
                b.Add(new Vector3(x * radius, y, z * radius), new Vector3(x, slope, z).Normalized());
                if (i > 0 && j > 0) b.Quad(last, row, i);
            }
        }
        void Cap(float radius, float y, bool up)
        {
            int middle = b.V.Count;
            var n = up ? Vector3.Up : Vector3.Down;
            b.Add(new Vector3(0f, y, 0f), n);
            for (int i = 0; i <= segments; i++)
            {
                var (x, z) = Around(i, segments);
                b.Add(new Vector3(x * radius, y, z * radius), n);
                if (i == 0) continue;
                b.I.Add(middle);
                b.I.Add(up ? middle + i + 1 : middle + i);
                b.I.Add(up ? middle + i : middle + i + 1);
            }
        }
        if (capTop && top > 0f) Cap(top, height * 0.5f, true);
        if (capBottom && bottom > 0f) Cap(bottom, -height * 0.5f, false);
        return b.Done();
    }

    static Shape Sphere(float radius, float height, int segments, int rings)
    {
        var b = new Builder();
        float scale = height / radius * 0.5f;
        for (int j = 0, row = 0, last = 0; j <= rings + 1; j++, last = row, row = b.V.Count)
        {
            float t = (float)j / (rings + 1), w = j == rings + 1 ? 0f : Mathf.Sin(Mathf.Pi * t), y = j == rings + 1 ? -1f : Mathf.Cos(Mathf.Pi * t);
            for (int i = 0; i <= segments; i++)
            {
                var (x, z) = Around(i, segments);
                b.Add(new Vector3(x * w, y * scale, z * w) * radius, new Vector3(x * w * scale, y, z * w * scale).Normalized());
                if (i > 0 && j > 0) b.Quad(last, row, i);
            }
        }
        return b.Done();
    }

    static Shape Torus(float inner, float outer, int rings, int segments)
    {
        var b = new Builder();
        float min = Mathf.Min(inner, outer), thick = Mathf.Abs(outer - inner) * 0.5f;
        for (int i = 0, row = 0, last = 0; i <= rings; i++, last = row, row = b.V.Count)
        {
            var (ax, az) = Around(i, rings);
            for (int j = 0; j <= segments; j++)
            {
                float a = j == segments ? 0f : Mathf.Tau * j / segments, cos = -Mathf.Cos(a), sin = Mathf.Sin(a), reach = min + thick + cos * thick;
                b.Add(new Vector3(-ax * reach, sin * thick, -az * reach), new Vector3(-ax * cos, sin, -az * cos));
                if (i == 0 || j == 0) continue;
                b.I.Add(row + j - 1);
                b.I.Add(last + j);
                b.I.Add(last + j - 1);
                b.I.Add(row + j - 1);
                b.I.Add(row + j);
                b.I.Add(last + j);
            }
        }
        return b.Done();
    }

    static Shape Capsule(float radius, float height, int segments, int rings)
    {
        var b = new Builder();
        float middle = height * 0.5f - radius;
        for (int part = 0; part < 3; part++) // the upper half ball, the cylinder, the lower half ball
            for (int j = 0, row = b.V.Count, last = row; j <= rings + 1; j++, last = row, row = b.V.Count)
            {
                float t = (float)j / (rings + 1), a = Mathf.Pi * 0.5f * t;
                float w = part == 0 ? Mathf.Sin(a) : part == 1 ? 1f : Mathf.Cos(a), y = part == 0 ? Mathf.Cos(a) : part == 1 ? 0f : -Mathf.Sin(a);
                float up = part == 0 ? middle : part == 1 ? middle - 2f * middle * t : -middle;
                for (int i = 0; i <= segments; i++)
                {
                    var (x, z) = Around(i, segments);
                    var n = new Vector3(-x * w, y, -z * w);
                    b.Add(n * radius + new Vector3(0f, up, 0f), n);
                    if (i > 0 && j > 0) b.Quad(last, row, i);
                }
            }
        return b.Done();
    }

    /// <summary>Tests: compares a shape with what the renderer has: every triangle once, in the same turn, with the same normals. Null = equal.</summary>
    public static string Difference(Mesh mesh)
    {
        if (Of(mesh, 0) is not { } own) return mesh.GetType().Name + ": no shape";
        var arrays = mesh.SurfaceGetArrays(0);
        var v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var n = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var index = arrays[(int)Mesh.ArrayType.Index] is { VariantType: not Variant.Type.Nil } iv ? iv.AsInt32Array() : null;
        var a = Triangles(own.Vertices, own.Normals, own.Indices);
        var b = Triangles(v, n, index);
        if (a.Count != b.Count) return $"{mesh.GetType().Name}: {a.Count} triangles instead of {b.Count}";
        foreach (var t in a)
        {
            int at = b.FindIndex(o => Same(t, o));
            if (at < 0) return $"{mesh.GetType().Name}: triangle {t.A} {t.B} {t.C} normal {t.Na} is not in Godot's";
            b.RemoveAt(at);
        }
        return null;
    }

    readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C, Vector3 Na, Vector3 Nb, Vector3 Nc);

    static List<Triangle> Triangles(Vector3[] v, Vector3[] n, int[] index)
    {
        var list = new List<Triangle>();
        int count = index?.Length ?? v.Length;
        for (int i = 0; i < count; i += 3)
        {
            int a = index?[i] ?? i, b = index?[i + 1] ?? i + 1, c = index?[i + 2] ?? i + 2;
            if ((v[b] - v[a]).Cross(v[c] - v[a]).Length() < 1e-7f) continue; // poles: nothing to see
            list.Add(new Triangle(v[a], v[b], v[c], n[a].Normalized(), n[b].Normalized(), n[c].Normalized()));
        }
        return list;
    }

    static bool Same(in Triangle s, in Triangle t) => Match(s, t) || Match(s, new Triangle(t.B, t.C, t.A, t.Nb, t.Nc, t.Na)) || Match(s, new Triangle(t.C, t.A, t.B, t.Nc, t.Na, t.Nb));

    static bool Match(in Triangle s, in Triangle t) => Near(s.A, t.A, 1e-3f) && Near(s.B, t.B, 1e-3f) && Near(s.C, t.C, 1e-3f)
        && Near(s.Na, t.Na, 2e-2f) && Near(s.Nb, t.Nb, 2e-2f) && Near(s.Nc, t.Nc, 2e-2f);

    static bool Near(Vector3 a, Vector3 b, float slack) => a.DistanceTo(b) <= slack;
}
