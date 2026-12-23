using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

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
    static StandardMaterial3D _barkLight, _barkDark, _lashing;
    static StandardMaterial3D BarkLight => Mat(ref _barkLight, new Color(0.40f, 0.27f, 0.17f));
    static StandardMaterial3D BarkDark => Mat(ref _barkDark, new Color(0.30f, 0.20f, 0.12f));
    static StandardMaterial3D Lashing => Mat(ref _lashing, new Color(0.72f, 0.60f, 0.40f));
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
        DefenseRules.StoneGate or "stone_gate" => Baked("stone_gate", StoneGate(WayRules.Deck(def)), "DoorL", "DoorR"),
        DefenseRules.StoneTower or "stone_tower" => StoneTower(def?.Height ?? 7.2f),
        CastleRules.Castle or "castle" => Castle(def?.Height ?? 10f), // 0.45 (CastleModel.cs)
        LateTowerRules.CannonTower or "cannon_tower" => CannonTower(), // 0.46 (LateTowerModels46.cs)
        LateTowerRules.TeslaTower or "tesla_tower" => Baked("tesla_tower", TeslaTower(), "Coil"),
        DefenseRules.Gate or "gate" => Gate(),
        DefenseRules.Watchtower or "watchtower" => Watchtower(def?.Height ?? 5.4f),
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
            if (stone) WalkSpur(arm, from, to - from, WayRules.Deck(BuildingDatabase.Get(DefenseRules.StoneWall))); // 0.40: runs on at deck height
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
        if (id is DefenseRules.WattleFence or "wattle_fence") return Baked($"wattle:{mask}", Wattle(mask)); // 0.36
        if (id is DefenseRules.StoneWall or "stone_wall" or WayRules.WallWalk or "wall_walk")
        {
            float deck = WayRules.Deck(BuildingDatabase.Get(DefenseRules.StoneWall)); // 0.40: one stone wall, walkable on top (DefenseModelsWays.cs)
            return Baked($"stonewall:{deck:0.00}:{mask}", WallWalk(mask, deck));
        }
        return Baked($"palisade:{mask}", Palisade(mask));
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
        // 0.48: bark on the lower part, rope around every stake at the binding beam.
        float bark = 0.95f + (dark ? 0.12f : 0f);
        Cyl(parent, radius * 1.1f, radius * 1.16f, bark + 0.2f, dark ? BarkDark : BarkLight, new Vector3(x, (bark - 0.2f) * 0.5f, z));
        Cyl(parent, radius * 1.13f, radius * 1.13f, 0.09f, Lashing, new Vector3(x, 1.35f, z));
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

    static StandardMaterial3D _wattleLight;
    static StandardMaterial3D WattleLight => Mat(ref _wattleLight, new Color(0.60f, 0.45f, 0.28f));
    static StandardMaterial3D WattleTone(int i) => (i % 4) switch { 0 => Tip, 1 => Stake, 2 => WattleLight, _ => BarkLight };

    // 0.36 Flechtzaun: a post in the middle, per arm thin stakes and woven branch bands (1.2 m high).
    static Node3D Wattle(int mask)
    {
        var root = new Node3D();
        Cyl(root, 0.075f, 0.085f, 1.7f, StakeDark, new Vector3(0, 0.45f, 0)); // 0.40: clear of the bands' faces (5.5 cm)
        int k = 0;
        for (int d = 0; d < 8; d++)
        {
            if ((mask & 1 << d) == 0) continue;
            float len = ArmLength(d);
            var arm = new Node3D { Rotation = new Vector3(0f, ArmYaw(d), 0f) };
            root.AddChild(arm);
            // 0.48: rods woven round the stakes: in front of one, behind the next; in the middle of the wall at the cell's
            // edge, so they run on into the neighbour's whatever way that one is turned.
            float last = WallJoin.Diagonal(d) ? 0.5f : 0.25f;
            for (float t = 0.25f; t <= last; t += 0.25f, k++)
                Cyl(arm, 0.032f, 0.042f, 1.62f + k * 5 % 3 * 0.05f, k % 2 == 0 ? BarkLight : StakeDark, new Vector3(t, 0.41f, 0));
            for (int row = 0; row < 9; row++)
            {
                float y = 0.12f + row * 0.117f, from = 0f, z0 = 0f;
                for (int i = 1; from < len - 0.01f; i++)
                {
                    float to = i * 0.25f > last ? len : i * 0.25f, z1 = i * 0.25f > last ? 0f : (i + row) % 2 == 0 ? 0.06f : -0.06f;
                    var rod = new Vector3(to - from, 0, z1 - z0);
                    Cyl(arm, 0.056f, 0.056f, rod.Length() + (z1 == 0f ? 0f : 0.014f), WattleTone(row), new Vector3((from + to) / 2, y, (z0 + z1) / 2),
                        new Vector3(0, -Mathf.RadToDeg(Mathf.Atan2(rod.Z, rod.X)), 90), 5);
                    (from, z0) = (to, z1);
                }
            }
        }
        return root;
    }

    static Node3D StoneTower(float height)
    {
        var root = Look48.StoneTowerBody(height); // 0.48
        float deck = height - 1.3f;
        // The archer (shown while the tower is manned).
        var guard = new Node3D { Name = "Guard", Position = new Vector3(0, deck + 0.15f, 0), Visible = false };
        root.AddChild(guard);
        Cyl(guard, 0.16f, 0.2f, 0.75f, Cloth, new Vector3(0, 0.38f, 0), null, 8);
        var head = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f, Height = 0.3f, RadialSegments = 10, Rings = 6 }, MaterialOverride = Skin, Position = new Vector3(0, 0.9f, 0) };
        guard.AddChild(head);
        Cyl(guard, 0.17f, 0.17f, 0.06f, Iron, new Vector3(0, 1.02f, 0), null, 10);
        Box(guard, new Vector3(0.05f, 0.95f, 0.05f), Bow, new Vector3(0.12f, 0.6f, -0.28f));
        Box(guard, new Vector3(0.24f, 0.07f, 0.07f), Skin, new Vector3(0.06f, 0.62f, -0.2f));
        BakeLater("stone_tower/Guard", guard);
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
        var root = Look48.GateFrame(); // 0.48
        // Two door leaves on pivots at the posts (the view turns "DoorL"/"DoorR" around Y to open them).
        foreach (var (name, px, dir) in new[] { ("DoorL", -1.18f, 1f), ("DoorR", 1.18f, -1f) })
        {
            var pivot = new Node3D { Name = name, Position = new Vector3(px, 0, 0) };
            root.AddChild(pivot);
            Look48.GateLeaf(pivot, dir);
            BakeLater("gate/" + name, pivot);
        }
        return root;
    }

    /// <summary>0.48: bakes a moving part of a Look48 model (its body goes through StaticBatch, which keeps the fine detail apart).</summary>
    static void BakeLater(string key, Node3D part)
    {
        if (Look48.Trace == null) BakeGroup(key, part, Array.Empty<string>());
    }

    static Node3D Watchtower(float height)
    {
        var root = Look48.WatchtowerBody(height); // 0.48
        float deck = height * 0.64f;
        // Ladder at the front (−Z), 0.42 (playtest: "the ladder of the tower looks odd"): it leans against the platform –
        // the foot out in front, the top at the edge of the deck – and its rails reach past the deck as handholds through
        // the opening of the parapet; the rungs follow the rails.
        var foot = new Vector3(0f, -0.1f, -1.52f);
        var top = new Vector3(0f, deck + 0.78f, -1.1f);
        var along = top - foot;
        float lean = Mathf.RadToDeg(Mathf.Atan2(along.Z, along.Y));
        foreach (float x in new[] { -0.22f, 0.22f })
            Box(root, new Vector3(0.07f, along.Length(), 0.07f), Stake, (foot + top) * 0.5f + new Vector3(x, 0f, 0f), new Vector3(lean, 0, 0));
        for (float y = 0.32f; y < deck - 0.1f; y += 0.36f)
        {
            float t = (y - foot.Y) / along.Y;
            Box(root, new Vector3(0.44f, 0.05f, 0.05f), StakeDark, foot + along * t, new Vector3(lean, 0, 0));
        }
        // The archer (shown while the tower is manned).
        var guard = new Node3D { Name = "Guard", Position = new Vector3(0, deck + 0.08f, 0), Visible = false };
        root.AddChild(guard);
        Cyl(guard, 0.16f, 0.2f, 0.75f, Cloth, new Vector3(0, 0.38f, 0), null, 8);
        var head = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f, Height = 0.3f, RadialSegments = 10, Rings = 6 }, MaterialOverride = Skin, Position = new Vector3(0, 0.9f, 0) };
        guard.AddChild(head);
        Cyl(guard, 0.17f, 0.17f, 0.06f, Cloth, new Vector3(0, 1.02f, 0), null, 10);
        Box(guard, new Vector3(0.05f, 0.95f, 0.05f), Bow, new Vector3(0.12f, 0.6f, -0.28f), new Vector3(0, 0, 0));
        Box(guard, new Vector3(0.24f, 0.07f, 0.07f), Skin, new Vector3(0.06f, 0.62f, -0.2f));
        BakeLater("tower/Guard", guard);
        return root;
    }
}
