using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using V3 = System.Numerics.Vector3;

namespace Gnomeworks.World;

/// <summary>
/// 0.40: collects the drawn triangles of nodes in the scene tree (and of the terrain) for <see cref="CoplanarScan"/>:
/// every visible mesh with its final transform and its colour (material or vertex colours). Labels, sprites, particles and
/// see-through effects are left out; contact shadows come in as "soft" decals
/// (never reported: their shader fades them out where a floor lies at their height, BuildingViewGround.cs).
/// </summary>
public sealed class CoplanarCollect
{
    public readonly List<CoplanarScan.Tri> Tris = new();
    /// <summary>Description of each part (node path below the collected root).</summary>
    public readonly List<string> Parts = new();
    readonly Vector3 _origin;

    /// <param name="origin">Scene-local point the coordinates are taken from (keeps them small and exact).</param>
    public CoplanarCollect(Vector3 origin) => _origin = origin;

    static V3 N(Vector3 v) => new(v.X, v.Y, v.Z);
    static V3 N(Color c) => new(c.R, c.G, c.B);

    /// <summary>All visible meshes at or below <paramref name="node"/>.</summary>
    public void Add(Node node, string label)
    {
        if (node is Node3D { Visible: false } || node.IsQueuedForDeletion()) return;
        if (node is MeshInstance3D mi && mi.Mesh != null && mi.IsInsideTree()) AddMesh(mi, label);
        foreach (var child in node.GetChildren()) Add(child, node is BuildingView ? label : $"{label}/{child.Name}");
    }

    void AddMesh(MeshInstance3D mi, string label)
    {
        if (mi.Transparency > 0.01f) return;
        bool soft = mi.Name == "GroundShadow";
        var xf = mi.GlobalTransform;
        xf.Origin -= _origin;
        var nb = xf.Basis.Inverse().Transposed();
        int part = -1;
        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
        {
            var mat = mi.MaterialOverride ?? mi.GetSurfaceOverrideMaterial(s) ?? mi.Mesh.SurfaceGetMaterial(s);
            var tint = Colors.White;
            bool vertex = false;
            if (mat is BaseMaterial3D bm)
            {
                if (bm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled) continue;
                tint = bm.AlbedoColor;
                vertex = bm.VertexColorUseAsAlbedo;
                if (bm.AlbedoTexture != null) tint = new Color(tint.R, tint.G, 1f - tint.B); // a textured look differs from a plain one
                if (bm.EmissionEnabled) tint = new Color(tint.R + 0.5f, tint.G, tint.B);
            }
            else if (mat is ShaderMaterial sm)
            {
                string code = sm.Shader?.Code ?? "";
                if (!soft && (code.Contains("blend_add") || code.Contains("ALPHA"))) continue; // flames, smoke, glass
                vertex = code.Contains("COLOR");
                // 0.49: window glass shows the plain vertex colour, like the plain parts beside it.
                tint = NightGlass.Is(sm) ? Colors.White : vertex ? new Color(0.9f, 1f, 1.1f) : new Color(0.1f, 0.2f, 0.6f);
            }
            var arrays = mi.Mesh.SurfaceGetArrays(s);
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = Get<Vector3[]>(arrays, Mesh.ArrayType.Normal, v => v.AsVector3Array());
            var colours = vertex ? Get<Color[]>(arrays, Mesh.ArrayType.Color, v => v.AsColorArray()) : null;
            var index = Get<int[]>(arrays, Mesh.ArrayType.Index, v => v.AsInt32Array());
            var uv = soft ? Get<Vector2[]>(arrays, Mesh.ArrayType.TexUV, v => v.AsVector2Array()) : null;
            var uv2 = soft ? Get<Vector2[]>(arrays, Mesh.ArrayType.TexUV2, v => v.AsVector2Array()) : null;
            int n = index is { Length: > 0 } ? index.Length : verts.Length;
            for (int k = 0; k + 2 < n; k += 3)
            {
                int i0 = index is { Length: > 0 } ? index[k] : k, i1 = index is { Length: > 0 } ? index[k + 1] : k + 1, i2 = index is { Length: > 0 } ? index[k + 2] : k + 2;
                if (soft && uv?.Length > i2 && uv2?.Length > i2 && Faded(uv[i0], uv2[i0]) && Faded(uv[i1], uv2[i1]) && Faded(uv[i2], uv2[i2])) continue;
                Vector3 a = xf * verts[i0], b = xf * verts[i1], c = xf * verts[i2];
                var outward = normals != null && normals.Length == verts.Length ? nb * (normals[i0] + normals[i1] + normals[i2]) : (c - a).Cross(b - a);
                var col = colours != null && colours.Length == verts.Length ? (colours[i0] + colours[i1] + colours[i2]) / 3f * tint : tint;
                if (part < 0)
                {
                    part = Parts.Count;
                    Parts.Add(label);
                }
                if (CoplanarScan.Make(N(a), N(b), N(c), N(outward), N(col), part, soft) is { } t) Tris.Add(t);
            }
        }
    }

    static bool Faded(Vector2 outside, Vector2 fade) => Mathf.Max(outside.X, outside.Y) >= fade.X;

    static T Get<T>(Godot.Collections.Array arrays, Mesh.ArrayType type, Func<Variant, T> read) where T : class
    {
        var v = arrays[(int)type];
        return v.VariantType == Variant.Type.Nil ? null : read(v);
    }

    /// <summary>The terrain surface (TileBuilder's triangles) over the cells [x0, x1) × [z0, z1).</summary>
    public void AddGround(WorldView view, int x0, int z0, int x1, int z1)
    {
        int part = Parts.Count;
        Parts.Add("Boden");
        V3 P(int x, int z) => N(new Vector3((float)(x - view.OriginX), TileBuilder.SurfaceHeight(view.Generator, x, z), (float)(z - view.OriginZ)) - _origin);
        var green = new V3(0.21f, 0.62f, 0.13f);
        for (int z = z0; z < z1; z++)
        for (int x = x0; x < x1; x++)
        {
            V3 a = P(x, z), b = P(x + 1, z), c = P(x, z + 1), d = P(x + 1, z + 1);
            if (CoplanarScan.Make(a, b, c, V3.UnitY, green, part) is { } t) Tris.Add(t);
            if (CoplanarScan.Make(b, d, c, V3.UnitY, green, part) is { } u) Tris.Add(u);
        }
    }

    /// <summary>One line per pair of parts and plane, the biggest first ("A / B bei (x, y, z) n=… Abstand … mm, … cm²").</summary>
    public List<string> Describe(List<CoplanarScan.Hit> hits, int max)
    {
        var groups = new Dictionary<string, (float Area, CoplanarScan.Hit Hit, int N)>();
        foreach (var h in hits)
        {
            string axis = FormattableString.Invariant($"{h.Normal.X:0.0},{h.Normal.Y:0.0},{h.Normal.Z:0.0}");
            string key = $"{h.PartA}|{h.PartB}|{axis}|{Hex(h.ColourA)}|{Hex(h.ColourB)}|{MathF.Round(System.Numerics.Vector3.Dot(h.At, h.Normal) * 50)}";
            groups.TryGetValue(key, out var g);
            groups[key] = (g.Area + h.Area, g.N == 0 || h.Area > g.Hit.Area ? h : g.Hit, g.N + 1);
        }
        var list = new List<(float, string)>();
        foreach (var (area, h, n) in groups.Values)
            list.Add((area, FormattableString.Invariant($"{Parts[h.PartA]} {Hex(h.ColourA)} / {Parts[h.PartB]} {Hex(h.ColourB)} at ({h.At.X:0.00}, {h.At.Y:0.00}, {h.At.Z:0.00}) n=({h.Normal.X:0.0}, {h.Normal.Y:0.0}, {h.Normal.Z:0.0}) gap {h.Gap * 1000:0.0} mm, {area * 1e4f:0} cm2 in {n}")));
        list.Sort((a, b) => b.Item1.CompareTo(a.Item1));
        var lines = new List<string>();
        for (int i = 0; i < list.Count && i < max; i++) lines.Add(list[i].Item2);
        if (list.Count > max) lines.Add($"... {list.Count - max} more");
        return lines;
    }

    static string Hex(V3 c) => "#" + new Color(Mathf.Clamp(c.X, 0, 1), Mathf.Clamp(c.Y, 0, 1), Mathf.Clamp(c.Z, 0, 1)).ToHtml(false);
}
