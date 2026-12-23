using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.32 test helper: finds coplanar, overlapping faces of different colour in a model (z-fighting: they flicker
/// while the camera moves, like the well's ground plate in the 0.31 playtest). Looks at boxes and the caps of
/// upright cylinders whose transform (relative to the model root) is axis-aligned; faces must point the same way
/// (not down: the camera is always above), not be covered by another part (its bounding box),
/// lie within <c>tol</c> of the same plane and overlap by at least <c>minArea</c>. Faces of the same colour are
/// ignored (their fight is invisible). Does not need the model in the scene tree.
/// </summary>
public static class ZFightScan
{
    /// <summary>Two fighting faces; PartA and PartB count the visible meshes below the root in tree order.</summary>
    public readonly record struct Hit(string A, string B, string Plane, float Area, int PartA, int PartB, Vector3 Normal);

    readonly record struct Face(int Axis, int Sign, float Plane, float U0, float U1, float V0, float V1, Color Color, string Name, int Owner);

    public static List<Hit> Find(Node3D root, float tol = 0.003f, float minArea = 0.0004f)
    {
        var faces = new List<Face>();
        var solids = new List<Aabb>();
        Collect(root, Transform3D.Identity, root, faces, solids);
        var hits = new List<Hit>();
        for (int i = 0; i < faces.Count; i++)
        for (int j = i + 1; j < faces.Count; j++)
        {
            var a = faces[i];
            var b = faces[j];
            if (a.Axis != b.Axis || a.Sign != b.Sign || Math.Abs(a.Plane - b.Plane) > tol) continue;
            // Downward faces are never seen: the camera is always above the buildings (pitch 35°–80°).
            if (a.Axis == 1 && a.Sign < 0) continue;
            float du = Math.Min(a.U1, b.U1) - Math.Max(a.U0, b.U0), dv = Math.Min(a.V1, b.V1) - Math.Max(a.V0, b.V0);
            if (du <= 0f || dv <= 0f || du * dv < minArea) continue;
            // Hidden: just in front of the overlap lies inside another part (a post top under the roof).
            var p = Vector3.Zero;
            int u = (a.Axis + 1) % 3, v = (a.Axis + 2) % 3;
            p[a.Axis] = a.Plane + a.Sign * 0.01f;
            p[u] = (Math.Max(a.U0, b.U0) + Math.Min(a.U1, b.U1)) * 0.5f;
            p[v] = (Math.Max(a.V0, b.V0) + Math.Min(a.V1, b.V1)) * 0.5f;
            bool hidden = false;
            for (int k = 0; k < solids.Count && !hidden; k++)
                hidden = k != a.Owner && k != b.Owner && solids[k].Grow(-0.001f).HasPoint(p);
            if (hidden) continue;
            var ca = a.Color;
            var cb = b.Color;
            if (Math.Abs(ca.R - cb.R) + Math.Abs(ca.G - cb.G) + Math.Abs(ca.B - cb.B) < 0.03f) continue;
            string plane = $"{"xyz"[a.Axis]}{(a.Sign > 0 ? "+" : "-")}={a.Plane:0.000}";
            var normal = Vector3.Zero;
            normal[a.Axis] = a.Sign;
            hits.Add(new Hit(a.Name, b.Name, plane, du * dv, a.Owner, b.Owner, normal));
        }
        return hits;
    }

    static void Collect(Node node, Transform3D parent, Node3D root, List<Face> faces, List<Aabb> solids)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is not Node3D n3) continue;
            if (!n3.Visible) continue;
            var t = parent * n3.Transform;
            if (n3 is MeshInstance3D mi && mi.Mesh != null)
            {
                solids.Add(t * mi.Mesh.GetAabb()); // occluder (conservative for roofs and logs)
                Add(mi, t, solids.Count - 1, faces);
            }
            Collect(n3, t, root, faces, solids);
        }
    }

    static Color ColorOf(MeshInstance3D mi)
    {
        var m = mi.MaterialOverride ?? (mi.Mesh.GetSurfaceCount() > 0 ? mi.Mesh.SurfaceGetMaterial(0) : null);
        if (m is BaseMaterial3D b) return b.AlbedoColor;
        if (m == null) return new Color(1, 1, 1);
        // Shader materials: a colour per material instance (any two differ).
        int h = m.GetInstanceId().GetHashCode();
        return new Color((h & 255) / 255f, ((h >> 8) & 255) / 255f, ((h >> 16) & 255) / 255f);
    }

    /// <summary>True if every basis column points along one axis (90° turns, scale allowed).</summary>
    static bool AxisAligned(Basis b)
    {
        for (int c = 0; c < 3; c++)
        {
            var v = b[c];
            float m = Math.Max(Math.Abs(v.X), Math.Max(Math.Abs(v.Y), Math.Abs(v.Z)));
            if (m < 1e-6f) return false;
            float rest = Math.Abs(v.X) + Math.Abs(v.Y) + Math.Abs(v.Z) - m;
            if (rest > m * 0.002f) return false;
        }
        return true;
    }

    static void Add(MeshInstance3D mi, Transform3D t, int owner, List<Face> faces)
    {
        if (!AxisAligned(t.Basis)) return;
        var color = ColorOf(mi);
        string name = System.FormattableString.Invariant($"{mi.Mesh.GetType().Name.Replace("Mesh", "")}@({t.Origin.X:0.00},{t.Origin.Y:0.00},{t.Origin.Z:0.00})");
        switch (mi.Mesh)
        {
            case BoxMesh box:
            {
                var h = box.Size * 0.5f;
                var aabb = t * new Aabb(-h, box.Size);
                AddBox(aabb, color, name, owner, faces);
                break;
            }
            case CylinderMesh cyl:
            {
                // Upright only: the local Y axis along the root's Y.
                var y = t.Basis.Y;
                if (Math.Abs(y.Y) < 0.999f * y.Length()) return;
                float half = cyl.Height * 0.5f;
                float sx = t.Basis.X.Length(), sz = t.Basis.Z.Length();
                var top = t * new Vector3(0, half, 0);
                var bottom = t * new Vector3(0, -half, 0);
                int up = y.Y > 0 ? 1 : -1;
                // The inscribed square of the cap (conservative overlap).
                void Cap(Vector3 c, float r, int sign)
                {
                    if (r <= 0f) return;
                    float hx = r * sx * 0.7071f, hz = r * sz * 0.7071f;
                    faces.Add(new Face(1, sign, c.Y, c.X - hx, c.X + hx, c.Z - hz, c.Z + hz, color, name + " (cap)", owner));
                }
                if (cyl.CapTop) Cap(top, cyl.TopRadius, up);
                if (cyl.CapBottom) Cap(bottom, cyl.BottomRadius, -up);
                break;
            }
        }
    }

    static void AddBox(Aabb a, Color color, string name, int owner, List<Face> faces)
    {
        var lo = a.Position;
        var hi = a.End;
        for (int axis = 0; axis < 3; axis++)
        {
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            faces.Add(new Face(axis, -1, lo[axis], lo[u], hi[u], lo[v], hi[v], color, name, owner));
            faces.Add(new Face(axis, 1, hi[axis], lo[u], hi[u], lo[v], hi[v], color, name, owner));
        }
    }
}
