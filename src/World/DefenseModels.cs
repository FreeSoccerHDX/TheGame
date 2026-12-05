using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 3D models of the defence buildings (0.14): the palisade segment (1×1, a row of sharpened stakes along +X with
// a binding beam), the gate (3×1, two heavy posts with a lintel and two door leaves "DoorL"/"DoorR" that the
// view swings open, BuildingViewDefense.cs) and the watchtower (2×2, four log legs, braces, a platform with a
// parapet, a pointed roof, a ladder at the front and an archer "Guard" that the view shows while the tower is
// manned). Same conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z.
public static class DefenseModels
{
    static StandardMaterial3D _stake, _stakeDark, _tip, _beam, _roof, _cloth, _skin, _bow;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Stake => Mat(ref _stake, new Color(0.50f, 0.35f, 0.21f));
    static StandardMaterial3D StakeDark => Mat(ref _stakeDark, new Color(0.36f, 0.24f, 0.14f));
    static StandardMaterial3D Tip => Mat(ref _tip, new Color(0.74f, 0.58f, 0.38f));
    static StandardMaterial3D Beam => Mat(ref _beam, new Color(0.29f, 0.19f, 0.11f));
    static StandardMaterial3D Roof => Mat(ref _roof, new Color(0.42f, 0.27f, 0.16f));
    static StandardMaterial3D Cloth => Mat(ref _cloth, new Color(0.30f, 0.42f, 0.26f));
    static StandardMaterial3D Skin => Mat(ref _skin, new Color(0.86f, 0.67f, 0.52f));
    static StandardMaterial3D Bow => Mat(ref _bow, new Color(0.40f, 0.25f, 0.12f));

    /// <summary>Model of a defence building, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        DefenseRules.Palisade or "palisade" => Baked("palisade", Palisade()),
        DefenseRules.Gate or "gate" => Baked("gate", Gate(), "DoorL", "DoorR"),
        DefenseRules.Watchtower or "watchtower" => Baked($"tower:{def?.Height ?? 5.4f}", Watchtower(def?.Height ?? 5.4f), "Guard"),
        _ => null,
    };

    // ---------------------------------------------------------------- baking
    // A ring of palisades is a hundred segments: each built from a dozen primitives it cost a dozen draw calls
    // (and as many in every shadow pass). The parts of a model are baked into one vertex-coloured mesh per
    // group (the static body, each door leaf, the archer), shared by every model of the type.

    static readonly Dictionary<string, ArrayMesh> _baked = new();
    static StandardMaterial3D _vertexColour;

    static Node3D Baked(string key, Node3D root, params string[] groups)
    {
        BakeGroup(key, root, groups);
        foreach (string g in groups)
            if (root.FindChild(g, true, false) is Node3D n) BakeGroup($"{key}/{g}", n, Array.Empty<string>());
        return root;
    }

    /// <summary>Replaces every mesh under <paramref name="group"/> (not under the named sub-groups) with one baked mesh.</summary>
    static void BakeGroup(string key, Node3D group, string[] skip)
    {
        var parts = new List<(MeshInstance3D Mi, Transform3D Xf)>();
        Collect(group, Transform3D.Identity, skip, parts);
        if (parts.Count == 0) return;
        if (!_baked.TryGetValue(key, out var mesh))
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            foreach (var (mi, xf) in parts)
            {
                var colour = (mi.MaterialOverride as StandardMaterial3D)?.AlbedoColor ?? Colors.White;
                for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                {
                    var arrays = mi.Mesh.SurfaceGetArrays(s);
                    var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                    var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                    var index = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                    int n = index?.Length ?? verts.Length;
                    for (int k = 0; k < n; k++)
                    {
                        int v = index?[k] ?? k;
                        st.SetColor(colour);
                        if (normals.Length > v) st.SetNormal((xf.Basis * normals[v]).Normalized());
                        st.AddVertex(xf * verts[v]);
                    }
                }
            }
            mesh = st.Commit();
            _vertexColour ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f };
            mesh.SurfaceSetMaterial(0, _vertexColour);
            _baked[key] = mesh;
        }
        foreach (var (mi, _) in parts)
        {
            mi.GetParent()?.RemoveChild(mi);
            mi.Free();
        }
        group.AddChild(new MeshInstance3D { Name = "Baked", Mesh = mesh });
    }

    static void Collect(Node node, Transform3D parent, string[] skip, List<(MeshInstance3D, Transform3D)> parts)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is not Node3D n3 || Array.IndexOf(skip, (string)n3.Name) >= 0) continue;
            var xf = parent * n3.Transform;
            if (n3 is MeshInstance3D mi && mi.Mesh != null) parts.Add((mi, xf));
            Collect(n3, xf, skip, parts);
        }
    }

    static MeshInstance3D Cyl(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 7)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = height, RadialSegments = sides, Rings = 1 },
            MaterialOverride = mat,
            Position = pos,
        };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    /// <summary>A sharpened stake standing at (x, z) with its foot on the ground.</summary>
    static void StakeAt(Node3D parent, float x, float z, float height, float radius, bool dark)
    {
        // 0.8 m in the ground: on a slope (walls may stand steeper than houses) no stake floats.
        Cyl(parent, radius, radius * 1.08f, height + 0.8f, dark ? StakeDark : Stake, new Vector3(x, (height - 0.8f) * 0.5f, z));
        Cyl(parent, 0.01f, radius, 0.28f, Tip, new Vector3(x, height + 0.14f, z));
    }

    static Node3D Palisade()
    {
        var root = new Node3D();
        // Four stakes across the cell (slightly uneven heights), a binding beam on the inner (+Z) side.
        float[] heights = { 1.86f, 1.98f, 1.9f, 2.02f };
        for (int i = 0; i < 4; i++)
            StakeAt(root, -0.375f + i * 0.25f, (i % 2) * 0.03f - 0.015f, heights[i], 0.125f, i % 2 == 1);
        Box(root, new Vector3(1.04f, 0.1f, 0.08f), Beam, new Vector3(0, 1.35f, 0.13f));
        Box(root, new Vector3(1.04f, 0.1f, 0.08f), Beam, new Vector3(0, 0.45f, 0.13f));
        // A little earth mound at the foot.
        Box(root, new Vector3(1.0f, 0.12f, 0.5f), StakeDark, new Vector3(0, 0.04f, 0));
        return root;
    }

    static Node3D Gate()
    {
        var root = new Node3D();
        // Posts and lintel with a small roof.
        foreach (float x in new[] { -1.38f, 1.38f })
        {
            Cyl(root, 0.2f, 0.22f, 2.6f, StakeDark, new Vector3(x, 1.3f, 0));
            Cyl(root, 0.01f, 0.2f, 0.32f, Tip, new Vector3(x, 2.76f, 0));
        }
        Box(root, new Vector3(3.0f, 0.22f, 0.3f), Beam, new Vector3(0, 2.3f, 0));
        Box(root, new Vector3(3.2f, 0.08f, 0.7f), Roof, new Vector3(0, 2.48f, 0), new Vector3(8, 0, 0));
        // Two door leaves on pivots at the posts (the view turns "DoorL"/"DoorR" around Y to open them).
        foreach (var (name, px, dir) in new[] { ("DoorL", -1.18f, 1f), ("DoorR", 1.18f, -1f) })
        {
            var pivot = new Node3D { Name = name, Position = new Vector3(px, 0, 0) };
            root.AddChild(pivot);
            for (int i = 0; i < 5; i++)
            {
                float x = dir * (0.12f + i * 0.235f);
                Box(pivot, new Vector3(0.22f, 2.0f - (i % 2) * 0.06f, 0.1f), i % 2 == 0 ? Stake : StakeDark, new Vector3(x, 1.08f, 0));
            }
            Box(pivot, new Vector3(1.18f, 0.12f, 0.06f), Beam, new Vector3(dir * 0.59f, 0.6f, 0.08f));
            Box(pivot, new Vector3(1.18f, 0.12f, 0.06f), Beam, new Vector3(dir * 0.59f, 1.6f, 0.08f));
            Box(pivot, new Vector3(1.3f, 0.1f, 0.06f), Beam, new Vector3(dir * 0.59f, 1.1f, 0.08f), new Vector3(0, 0, dir * 38f));
        }
        return root;
    }

    static Node3D Watchtower(float height)
    {
        var root = new Node3D();
        float deck = height * 0.64f;
        // Four log legs leaning a little inwards.
        foreach (var (x, z) in new[] { (-0.82f, -0.82f), (0.82f, -0.82f), (-0.82f, 0.82f), (0.82f, 0.82f) })
        {
            var leg = Cyl(root, 0.11f, 0.14f, deck + 0.9f, StakeDark, new Vector3(x * 0.94f, (deck + 0.9f) * 0.5f, z * 0.94f));
            leg.RotationDegrees = new Vector3(z > 0 ? -2.5f : 2.5f, 0, x > 0 ? 2.5f : -2.5f);
        }
        // Cross braces on every side.
        for (int side = 0; side < 4; side++)
        {
            var brace = new Node3D { RotationDegrees = new Vector3(0, side * 90, 0) };
            root.AddChild(brace);
            Box(brace, new Vector3(0.08f, deck * 0.95f, 0.08f), Beam, new Vector3(0, deck * 0.48f, -0.8f), new Vector3(0, 0, 38));
            Box(brace, new Vector3(0.08f, deck * 0.95f, 0.08f), Beam, new Vector3(0, deck * 0.48f, -0.8f), new Vector3(0, 0, -38));
            Box(brace, new Vector3(1.7f, 0.1f, 0.1f), Beam, new Vector3(0, deck * 0.45f, -0.8f));
        }
        // Platform and parapet of small stakes.
        Box(root, new Vector3(2.1f, 0.16f, 2.1f), Beam, new Vector3(0, deck, 0));
        for (int side = 0; side < 4; side++)
        {
            var wall = new Node3D { RotationDegrees = new Vector3(0, side * 90, 0) };
            root.AddChild(wall);
            for (int i = 0; i < 8; i++)
            {
                float x = -0.92f + i * 0.263f;
                Cyl(wall, 0.065f, 0.07f, 0.85f, i % 2 == 0 ? Stake : StakeDark, new Vector3(x, deck + 0.5f, -0.98f));
            }
            Box(wall, new Vector3(2.05f, 0.08f, 0.08f), Beam, new Vector3(0, deck + 0.7f, -0.94f));
        }
        // Corner posts carrying a pointed four-sided roof.
        foreach (var (x, z) in new[] { (-0.92f, -0.92f), (0.92f, -0.92f), (-0.92f, 0.92f), (0.92f, 0.92f) })
            Cyl(root, 0.06f, 0.06f, height - deck - 0.5f, StakeDark, new Vector3(x, deck + (height - deck - 0.5f) * 0.5f, z));
        var roof = Cyl(root, 0.02f, 1.62f, 0.95f, Roof, new Vector3(0, height - 0.45f, 0), null, 4);
        roof.RotationDegrees = new Vector3(0, 45, 0);
        // Ladder at the front (−Z).
        foreach (float x in new[] { -0.22f, 0.22f })
            Box(root, new Vector3(0.06f, deck + 0.3f, 0.06f), Stake, new Vector3(x, (deck + 0.3f) * 0.5f, -1.12f), new Vector3(-6, 0, 0));
        for (float y = 0.35f; y < deck; y += 0.38f)
            Box(root, new Vector3(0.44f, 0.05f, 0.05f), Stake, new Vector3(0, y, -1.12f + y * 0.105f));
        // The archer (shown while the tower is manned).
        var guard = new Node3D { Name = "Guard", Position = new Vector3(0, deck + 0.08f, 0), Visible = false };
        root.AddChild(guard);
        Cyl(guard, 0.16f, 0.2f, 0.75f, Cloth, new Vector3(0, 0.38f, 0), null, 8);
        var head = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f, Height = 0.3f, RadialSegments = 10, Rings = 6 }, MaterialOverride = Skin, Position = new Vector3(0, 0.9f, 0) };
        guard.AddChild(head);
        Cyl(guard, 0.17f, 0.17f, 0.06f, Cloth, new Vector3(0, 1.02f, 0), null, 10);
        Box(guard, new Vector3(0.05f, 0.95f, 0.05f), Bow, new Vector3(0.12f, 0.6f, -0.28f), new Vector3(0, 0, 0));
        Box(guard, new Vector3(0.24f, 0.07f, 0.07f), Skin, new Vector3(0.06f, 0.62f, -0.2f));
        return root;
    }
}
