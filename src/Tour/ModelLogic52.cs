using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;

namespace Gnomeworks.Tour;

/// <summary>
/// 0.52.1 checks of a building model that no picture shows reliably (ModelSheet --sheet-logic): parts that hang in the air
/// (not connected to the ground through other parts), parts that reach below the ground or far beyond the footprint.
/// --sheet-map prints the heights over the footprint (front below), the plan for additions.
/// </summary>
static class ModelLogic
{
    sealed record Part(Vector3 Centre, Vector3[] Axes, Vector3 Half, Aabb Box, string Name);

    static List<Part> Parts(Node3D root)
    {
        var list = new List<Part>();
        void Walk(Node node, Transform3D at)
        {
            if (node is Node3D n && node != root) at *= n.Transform;
            if (node is Node3D { Visible: false }) return;
            if (node is MeshInstance3D { Mesh: { } mesh } mi)
            {
                var box = mesh.GetAabb();
                var axes = new[] { at.Basis.X, at.Basis.Y, at.Basis.Z };
                var half = box.Size / 2;
                half = new Vector3(half.X * axes[0].Length(), half.Y * axes[1].Length(), half.Z * axes[2].Length());
                for (int i = 0; i < 3; i++) axes[i] = axes[i].Normalized();
                list.Add(new Part(at * box.GetCenter(), axes, half, at * box, mesh.GetType().Name.Replace("Mesh", "") + (mi.Name.ToString().StartsWith('@') ? "" : ":" + mi.Name)));
            }
            foreach (var child in node.GetChildren()) Walk(child, at);
        }
        Walk(root, Transform3D.Identity);
        return list;
    }

    /// <summary>Do two turned boxes come closer than <paramref name="gap"/> (separating axes)?</summary>
    static bool Touch(Part a, Part b, float gap)
    {
        if (!a.Box.Grow(gap).Intersects(b.Box)) return false;
        var d = b.Centre - a.Centre;
        bool Apart(Vector3 axis)
        {
            if (axis.LengthSquared() < 1e-6f) return false;
            axis = axis.Normalized();
            float ra = 0, rb = 0;
            for (int i = 0; i < 3; i++)
            {
                ra += Mathf.Abs(axis.Dot(a.Axes[i])) * a.Half[i];
                rb += Mathf.Abs(axis.Dot(b.Axes[i])) * b.Half[i];
            }
            return Mathf.Abs(axis.Dot(d)) > ra + rb + gap;
        }
        for (int i = 0; i < 3; i++)
        {
            if (Apart(a.Axes[i]) || Apart(b.Axes[i])) return false;
            for (int k = 0; k < 3; k++)
                if (Apart(a.Axes[i].Cross(b.Axes[k]))) return false;
        }
        return true;
    }

    /// <summary>What is wrong with a model of this footprint; empty = nothing.</summary>
    public static List<string> Problems(Node3D model, float sizeX, float sizeZ)
    {
        var parts = Parts(model);
        var result = new List<string>();
        var seen = new bool[parts.Count];
        var queue = new Queue<int>();
        for (int i = 0; i < parts.Count; i++)
            if (parts[i].Box.Position.Y <= 0.13f) { seen[i] = true; queue.Enqueue(i); }
        void Spread()
        {
            while (queue.TryDequeue(out int i))
                for (int k = 0; k < parts.Count; k++)
                    if (!seen[k] && Touch(parts[i], parts[k], 0.025f)) { seen[k] = true; queue.Enqueue(k); }
        }
        Spread();
        string At(Part p) => FormattableString.Invariant($"{p.Name} {p.Box.Size.X:0.00}x{p.Box.Size.Y:0.00}x{p.Box.Size.Z:0.00} @ {p.Centre.X:0.00},{p.Centre.Y:0.00},{p.Centre.Z:0.00}");
        for (int i = 0; i < parts.Count; i++)
        {
            if (seen[i]) continue;
            var group = seen.ToArray();
            seen[i] = true;
            queue.Enqueue(i);
            Spread();
            var mine = Enumerable.Range(0, parts.Count).Where(k => seen[k] && !group[k]).ToList();
            // The nearest other part: how far it hangs from it.
            float gap = 0.05f;
            string near = "nothing near";
            for (; gap < 0.8f && near == "nothing near"; gap += 0.025f)
                foreach (int m in mine)
                    if (Enumerable.Range(0, parts.Count).FirstOrDefault(k => !mine.Contains(k) && Touch(parts[m], parts[k], gap), -1) is >= 0 and var k)
                    {
                        near = FormattableString.Invariant($"{gap:0.000} m from {At(parts[k])}");
                        break;
                    }
            result.Add($"floats: {mine.Count} part(s), {At(parts[i])}, {near}");
        }
        foreach (var p in parts)
        {
            var end = p.Box.End;
            float over = Math.Max(Math.Max(end.X, -p.Box.Position.X) - sizeX / 2, Math.Max(end.Z, -p.Box.Position.Z) - sizeZ / 2);
            if (over > 0.45f && p.Box.Position.Y < 2f) result.Add($"beyond the footprint by {over:0.00}: {At(p)}");
        }
        return result;
    }

    /// <summary>The filled gables under the roofs: the measures additions on a roof need.</summary>
    public static string Roofs(Node3D model) => string.Concat(Parts(model).Where(p => p.Name.StartsWith("Prism") && p.Box.Size.X * p.Box.Size.Z > 1.2f).Select(p =>
        FormattableString.Invariant($"roof {p.Box.Size.X:0.00}x{p.Box.Size.Y:0.00}x{p.Box.Size.Z:0.00} at {p.Centre.X:0.00},{p.Box.Position.Y:0.00},{p.Centre.Z:0.00}\n")));

    /// <summary>Heights in 0.2 m (0-9, a-z), one sign per 0.25 m of the model's own measure; back above, front below, −X left.</summary>
    public static string Map(Node3D model, float sizeX, float sizeZ, float below)
    {
        const float cell = 0.25f;
        int nx = Mathf.CeilToInt(sizeX / cell), nz = Mathf.CeilToInt(sizeZ / cell);
        var top = new float[nx, nz];
        foreach (var p in Parts(model))
        {
            if (p.Box.Position.Y > below) continue;
            for (int i = 0; i < nx; i++)
            for (int k = 0; k < nz; k++)
            {
                float x = -sizeX / 2 + (i + 0.5f) * cell, z = -sizeZ / 2 + (k + 0.5f) * cell;
                if (x > p.Box.Position.X && x < p.Box.End.X && z > p.Box.Position.Z && z < p.Box.End.Z) top[i, k] = Math.Max(top[i, k], p.Box.End.Y);
            }
        }
        var sb = new StringBuilder();
        for (int k = nz - 1; k >= 0; k--)
        {
            for (int i = 0; i < nx; i++)
            {
                int v = Math.Min(35, Mathf.RoundToInt(top[i, k] / 0.2f));
                sb.Append(v == 0 ? '.' : v < 10 ? (char)('0' + v) : (char)('a' + v - 10));
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
