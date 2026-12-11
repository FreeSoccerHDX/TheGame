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
public static partial class DefenseModels
{
    static StandardMaterial3D _stake, _stakeDark, _tip, _beam, _roof, _cloth, _skin, _bow, _stoneLight, _stoneMid, _stoneDarkM, _iron;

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
    // 0.31 stone defence.
    static StandardMaterial3D StoneLight => Mat(ref _stoneLight, new Color(0.66f, 0.64f, 0.60f));
    static StandardMaterial3D StoneMid => Mat(ref _stoneMid, new Color(0.55f, 0.53f, 0.50f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDarkM, new Color(0.40f, 0.39f, 0.37f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.22f, 0.22f, 0.24f), 0.6f);

    /// <summary>Model of a defence building, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        DefenseRules.Palisade or "palisade" => Joined(id, WallJoin.E | WallJoin.W),
        DefenseRules.StoneWall or "stone_wall" => Joined(id, WallJoin.E | WallJoin.W), // 0.31
        DefenseRules.WattleFence or "wattle_fence" => Joined(id, WallJoin.E | WallJoin.W), // 0.36
        WayRules.WallWalk or "wall_walk" => Joined(id, WallJoin.E | WallJoin.W), // 0.37 (DefenseModelsWays.cs)
        DefenseRules.StoneGate or "stone_gate" => Baked("stone_gate", StoneGate(), "DoorL", "DoorR"),
        DefenseRules.StoneTower or "stone_tower" => Baked($"stone_tower:{def?.Height ?? 7.2f}", StoneTower(def?.Height ?? 7.2f), "Guard"),
        DefenseRules.Gate or "gate" => Baked("gate", Gate(), "DoorL", "DoorR"),
        DefenseRules.Watchtower or "watchtower" => Baked($"tower:{def?.Height ?? 5.4f}", Watchtower(def?.Height ?? 5.4f), "Guard"),
        _ => null,
    };

    /// <summary>
    /// 0.36: the wall pieces that carry a 45° gate out to the corners of its square: along the model's ±X from
    /// <paramref name="from"/> to <paramref name="to"/> (palisade stakes, or masonry for a stone gate).
    /// </summary>
    public static Node3D DiagonalWings(bool stone, float from, float to)
    {
        string key = $"wings:{(stone ? 1 : 0)}:{from:0.00}:{to:0.00}";
        var root = new Node3D();
        float len = Mathf.Max(0.1f, to - from + 0.1f);
        foreach (float side in new[] { 1f, -1f })
        {
            var arm = new Node3D { Rotation = new Vector3(0f, side > 0 ? 0f : Mathf.Pi, 0f) };
            root.AddChild(arm);
            if (stone) StoneRun(arm, from - 0.1f, len, new[] { from + len * 0.5f });
            else
            {
                int k = 0;
                for (float t = from + 0.12f; t < to; t += 0.2f, k++)
                    StakeAt(arm, t, (k % 2) * 0.03f - 0.015f, 1.88f + (k * 37 % 5) * 0.035f, 0.125f, k % 2 == 1);
                Box(arm, new Vector3(len, 0.1f, 0.08f), Beam, new Vector3(from + len * 0.5f - 0.05f, 1.35f, 0.13f));
                Box(arm, new Vector3(len, 0.1f, 0.08f), Beam, new Vector3(from + len * 0.5f - 0.05f, 0.45f, 0.13f));
                Box(arm, new Vector3(len, 0.12f, 0.5f), StakeDark, new Vector3(from + len * 0.5f - 0.05f, 0.04f, 0));
            }
        }
        return Baked(key, root);
    }

    /// <summary>True for the wall types whose model joins its neighbours (<see cref="Joined"/>).</summary>
    public static bool Joins(string id) => id is DefenseRules.Palisade or "palisade" or DefenseRules.StoneWall or "stone_wall" or DefenseRules.WattleFence or "wattle_fence"
        or WayRules.WallWalk or "wall_walk"; // 0.37

    /// <summary>
    /// 0.31: a wall segment that reaches out to its neighbours: <paramref name="mask"/> = WallJoin arms in the
    /// model's own axes (the view turns the model back by the building's rotation). Straight pieces look like
    /// the old segment; corners, T-junctions, crossings and diagonal steps get a post in the middle with an
    /// arm towards every neighbour, so the stakes (or the masonry) run on without a gap.
    /// </summary>
    public static Node3D Joined(string id, int mask)
    {
        bool stone = id is DefenseRules.StoneWall or "stone_wall";
        if (id is DefenseRules.WattleFence or "wattle_fence") return Baked($"wattle:{mask}", Wattle(mask)); // 0.36
        if (id is WayRules.WallWalk or "wall_walk") return Baked($"wallwalk:{mask}", WallWalk(mask, WayRules.Deck(BuildingDatabase.Get(WayRules.WallWalk)))); // 0.37
        string key = $"{(stone ? "stonewall" : "palisade")}:{mask}";
        return Baked(key, stone ? StoneWall(mask) : Palisade(mask));
    }

    /// <summary>Yaw that turns the model's +X onto the arm direction <paramref name="dir"/> (WallJoin.Dirs).</summary>
    static float ArmYaw(int dir)
    {
        var (dx, dz) = WallJoin.Dirs[dir];
        return Mathf.Atan2(-dz, dx);
    }

    static float ArmLength(int dir) => WallJoin.Diagonal(dir) ? 0.7072f : 0.5f;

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

    static Node3D Palisade(int mask)
    {
        if (mask == (WallJoin.E | WallJoin.W)) return Palisade();
        if (mask == (WallJoin.N | WallJoin.S))
        {
            var turned = new Node3D();
            var inner = Palisade();
            inner.Rotation = new Vector3(0f, Mathf.Pi * 0.5f, 0f);
            turned.AddChild(inner);
            return turned;
        }
        var root = new Node3D();
        // A thicker corner post, then per arm stakes every 0.2 m out to the cell edge (they meet the neighbour's).
        StakeAt(root, 0f, 0f, 2.08f, 0.15f, true);
        Box(root, new Vector3(0.62f, 0.12f, 0.62f), StakeDark, new Vector3(0, 0.04f, 0));
        int k = 0;
        for (int d = 0; d < 8; d++)
        {
            if ((mask & 1 << d) == 0) continue;
            float len = ArmLength(d);
            var arm = new Node3D { Rotation = new Vector3(0f, ArmYaw(d), 0f) };
            root.AddChild(arm);
            for (float t = 0.2f; t < len - 0.05f; t += 0.2f, k++)
                StakeAt(arm, t, (k % 2) * 0.03f - 0.015f, 1.88f + (k * 37 % 5) * 0.035f, 0.125f, k % 2 == 1);
            Box(arm, new Vector3(len + 0.04f, 0.1f, 0.08f), Beam, new Vector3(len * 0.5f, 1.35f, 0.13f));
            Box(arm, new Vector3(len + 0.04f, 0.1f, 0.08f), Beam, new Vector3(len * 0.5f, 0.45f, 0.13f));
            Box(arm, new Vector3(len, 0.12f, 0.5f), StakeDark, new Vector3(len * 0.5f, 0.04f, 0));
        }
        return root;
    }

    // 0.36 Flechtzaun: a post in the middle, per arm thin stakes and woven branch bands (1.2 m high).
    static Node3D Wattle(int mask)
    {
        var root = new Node3D();
        Cyl(root, 0.06f, 0.07f, 1.7f, StakeDark, new Vector3(0, 0.45f, 0));
        int k = 0;
        for (int d = 0; d < 8; d++)
        {
            if ((mask & 1 << d) == 0) continue;
            float len = ArmLength(d);
            var arm = new Node3D { Rotation = new Vector3(0f, ArmYaw(d), 0f) };
            root.AddChild(arm);
            for (float t = 0.25f; t < len - 0.05f; t += 0.25f, k++)
                Cyl(arm, 0.035f, 0.04f, 1.6f, k % 2 == 0 ? Stake : StakeDark, new Vector3(t, 0.4f, 0));
            for (int row = 0; row < 5; row++)
            {
                float z = (row % 2 == 0 ? 0.03f : -0.03f);
                Box(arm, new Vector3(len + 0.04f, 0.09f, 0.05f), row % 2 == 0 ? Tip : Stake, new Vector3(len * 0.5f, 0.25f + row * 0.2f, z));
            }
        }
        return root;
    }

    // 0.31 stone wall: a masonry wall 0.62 m thick with a plinth, darker courses and merlons every 0.5 m.
    const float StoneH = 2.3f, StoneT = 0.62f;

    static Node3D StoneWall(int mask)
    {
        var root = new Node3D();
        if (WallJoin.Straight(mask))
        {
            var piece = new Node3D { Rotation = new Vector3(0f, mask == (WallJoin.N | WallJoin.S) ? Mathf.Pi * 0.5f : 0f, 0f) };
            root.AddChild(piece);
            StoneRun(piece, -0.5f, 1.0f, new[] { -0.25f, 0.25f });
            return root;
        }
        // A square pillar in the middle, a little higher, then the masonry out to every neighbour.
        Box(root, new Vector3(0.8f, StoneH + 0.9f, 0.8f), StoneMid, new Vector3(0, (StoneH + 0.9f) * 0.5f - 0.6f, 0));
        Box(root, new Vector3(0.9f, 0.1f, 0.9f), StoneDark, new Vector3(0, StoneH + 0.35f, 0));
        Box(root, new Vector3(0.92f, 0.32f, 0.92f), StoneDark, new Vector3(0, 0.1f, 0));
        foreach (var (x, z) in new[] { (-0.3f, -0.3f), (0.3f, -0.3f), (-0.3f, 0.3f), (0.3f, 0.3f) })
            Box(root, new Vector3(0.22f, 0.34f, 0.22f), StoneMid, new Vector3(x, StoneH + 0.57f, z));
        for (int d = 0; d < 8; d++)
        {
            if ((mask & 1 << d) == 0) continue;
            float len = ArmLength(d);
            var arm = new Node3D { Rotation = new Vector3(0f, ArmYaw(d), 0f) };
            root.AddChild(arm);
            StoneRun(arm, 0.2f, len - 0.2f + 0.02f, WallJoin.Diagonal(d) ? new[] { 0.6f } : new[] { 0.5f - 0.25f + 0.0f });
        }
        return root;
    }

    /// <summary>A run of masonry along +X from <paramref name="x0"/>, <paramref name="len"/> long, merlons centred at <paramref name="merlons"/>.</summary>
    static void StoneRun(Node3D parent, float x0, float len, float[] merlons)
    {
        float cx = x0 + len * 0.5f;
        // 0.6 m in the ground: no gap on a slope.
        Box(parent, new Vector3(len, StoneH + 0.6f, StoneT), StoneLight, new Vector3(cx, (StoneH - 0.6f) * 0.5f, 0));
        Box(parent, new Vector3(len, 0.3f, StoneT + 0.12f), StoneDark, new Vector3(cx, 0.1f, 0));
        foreach (float y in new[] { 0.75f, 1.35f, 1.95f })
            Box(parent, new Vector3(len, 0.05f, StoneT + 0.02f), StoneMid, new Vector3(cx, y, 0));
        Box(parent, new Vector3(len, 0.08f, StoneT + 0.08f), StoneDark, new Vector3(cx, StoneH, 0));
        foreach (float m in merlons)
            Box(parent, new Vector3(0.26f, 0.36f, StoneT - 0.06f), StoneMid, new Vector3(m, StoneH + 0.22f, 0));
    }

    static Node3D StoneGate()
    {
        var root = new Node3D();
        // Two square gate towers with merlons, an arch beam with a walkway and two iron-banded door leaves.
        foreach (float x in new[] { -1.22f, 1.22f })
        {
            Box(root, new Vector3(0.56f, 4.2f, 1.0f), StoneLight, new Vector3(x, 1.5f, 0));
            Box(root, new Vector3(0.68f, 0.32f, 1.12f), StoneDark, new Vector3(x, 0.1f, 0));
            Box(root, new Vector3(0.66f, 0.1f, 1.08f), StoneDark, new Vector3(x, 3.6f, 0));
            foreach (float z in new[] { -0.32f, 0.32f })
                Box(root, new Vector3(0.24f, 0.36f, 0.24f), StoneMid, new Vector3(x, 3.83f, z));
            foreach (float y in new[] { 0.8f, 1.6f, 2.4f })
                Box(root, new Vector3(0.58f, 0.05f, 1.02f), StoneMid, new Vector3(x, y, 0));
        }
        Box(root, new Vector3(1.9f, 0.7f, 0.9f), StoneLight, new Vector3(0, 3.0f, 0));
        Box(root, new Vector3(2.0f, 0.1f, 0.96f), StoneDark, new Vector3(0, 3.38f, 0));
        foreach (float x in new[] { -0.5f, 0f, 0.5f })
            Box(root, new Vector3(0.24f, 0.34f, 0.7f), StoneMid, new Vector3(x, 3.6f, 0));
        Box(root, new Vector3(1.9f, 0.08f, 0.2f), StoneDark, new Vector3(0, 2.64f, -0.36f));
        foreach (var (name, px, dir) in new[] { ("DoorL", -0.94f, 1f), ("DoorR", 0.94f, -1f) })
        {
            var pivot = new Node3D { Name = name, Position = new Vector3(px, 0, 0) };
            root.AddChild(pivot);
            for (int i = 0; i < 4; i++)
                Box(pivot, new Vector3(0.23f, 2.55f, 0.12f), i % 2 == 0 ? StakeDark : Beam, new Vector3(dir * (0.12f + i * 0.235f), 1.3f, 0));
            foreach (float y in new[] { 0.55f, 1.3f, 2.05f })
                Box(pivot, new Vector3(0.94f, 0.08f, 0.04f), Iron, new Vector3(dir * 0.47f, y, -0.08f));
        }
        return root;
    }

    static Node3D StoneTower(float height)
    {
        var root = new Node3D();
        float deck = height - 1.3f;
        // A square masonry body that narrows a little, courses, arrow slits, a door at the front (−Z).
        var body = Cyl(root, 1.3f, 1.42f, deck + 0.6f, StoneLight, new Vector3(0, (deck + 0.6f) * 0.5f - 0.6f, 0), null, 4);
        body.RotationDegrees = new Vector3(0, 45, 0);
        var plinth = Cyl(root, 1.5f, 1.52f, 0.4f, StoneDark, new Vector3(0, 0.12f, 0), null, 4);
        plinth.RotationDegrees = new Vector3(0, 45, 0);
        for (float y = 1.0f; y < deck - 0.3f; y += 1.1f)
        {
            float r = 1.42f - (1.42f - 1.3f) * (y + 0.6f) / (deck + 0.6f) + 0.02f;
            var ring = Cyl(root, r, r, 0.06f, StoneMid, new Vector3(0, y, 0), null, 4);
            ring.RotationDegrees = new Vector3(0, 45, 0);
        }
        for (int side = 0; side < 4; side++)
        {
            var face = new Node3D { RotationDegrees = new Vector3(0, side * 90, 0) };
            root.AddChild(face);
            Box(face, new Vector3(0.1f, 0.55f, 0.06f), StoneDark, new Vector3(0, deck * 0.62f, -0.95f));
            if (side != 0) Box(face, new Vector3(0.1f, 0.45f, 0.06f), StoneDark, new Vector3(0, deck * 0.3f, -0.98f));
        }
        Box(root, new Vector3(0.7f, 1.4f, 0.08f), StakeDark, new Vector3(0, 0.7f, -0.99f));
        Box(root, new Vector3(0.82f, 0.12f, 0.12f), StoneDark, new Vector3(0, 1.46f, -0.99f));
        // Top: a platform jutting out, merlons all around.
        Box(root, new Vector3(2.3f, 0.3f, 2.3f), StoneDark, new Vector3(0, deck, 0));
        for (int side = 0; side < 4; side++)
        {
            var wall = new Node3D { RotationDegrees = new Vector3(0, side * 90, 0) };
            root.AddChild(wall);
            Box(wall, new Vector3(2.3f, 0.5f, 0.24f), StoneLight, new Vector3(0, deck + 0.4f, -1.03f));
            foreach (float x in new[] { -0.9f, -0.3f, 0.3f, 0.9f })
                Box(wall, new Vector3(0.34f, 0.4f, 0.24f), StoneMid, new Vector3(x, deck + 0.85f, -1.03f));
        }
        // A banner pole.
        Cyl(root, 0.03f, 0.03f, 1.6f, Beam, new Vector3(0.8f, deck + 1.0f, 0.8f), null, 5);
        Box(root, new Vector3(0.5f, 0.32f, 0.02f), Cloth, new Vector3(1.05f, deck + 1.55f, 0.8f));
        // The archer (shown while the tower is manned).
        var guard = new Node3D { Name = "Guard", Position = new Vector3(0, deck + 0.15f, 0), Visible = false };
        root.AddChild(guard);
        Cyl(guard, 0.16f, 0.2f, 0.75f, Cloth, new Vector3(0, 0.38f, 0), null, 8);
        var head = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f, Height = 0.3f, RadialSegments = 10, Rings = 6 }, MaterialOverride = Skin, Position = new Vector3(0, 0.9f, 0) };
        guard.AddChild(head);
        Cyl(guard, 0.17f, 0.17f, 0.06f, Iron, new Vector3(0, 1.02f, 0), null, 10);
        Box(guard, new Vector3(0.05f, 0.95f, 0.05f), Bow, new Vector3(0.12f, 0.6f, -0.28f));
        Box(guard, new Vector3(0.24f, 0.07f, 0.07f), Skin, new Vector3(0.06f, 0.62f, -0.2f));
        return root;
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
