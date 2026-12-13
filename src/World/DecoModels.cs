using System;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.34 decoration (build menu "Deko"): low-poly models of the ten deco objects of data/buildings.json and a nicer stone
// bench for the example mod's "building.stone_bench" (it was a plain box). Flat colours and few segments like the other
// models; same conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z, +X along
// the long side of 2×1 footprints. No gameplay effect. Hooked into BuildingModels.Create.
public static class DecoModels
{
    static StandardMaterial3D _wood, _woodDark, _woodLight, _stone, _stoneDark, _stoneLight, _iron, _soil, _leaf, _leafDark,
        _straw, _strawDark, _cloth, _clothBlue, _clothGold, _water, _glow, _petalRed, _petalYellow, _petalWhite, _petalViolet;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f, bool twoSided = false) =>
        slot ??= new StandardMaterial3D
        {
            AlbedoColor = c, Roughness = rough, Metallic = metal,
            CullMode = twoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back,
        };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.33f, 0.21f, 0.12f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.72f, 0.55f, 0.34f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.56f, 0.55f, 0.51f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.40f, 0.39f, 0.37f));
    static StandardMaterial3D StoneLight => Mat(ref _stoneLight, new Color(0.70f, 0.68f, 0.63f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.22f, 0.22f, 0.24f), 0.55f, 0.6f);
    static StandardMaterial3D Soil => Mat(ref _soil, new Color(0.34f, 0.24f, 0.15f), 1f);
    static StandardMaterial3D Leaf => Mat(ref _leaf, new Color(0.30f, 0.52f, 0.22f));
    static StandardMaterial3D LeafDark => Mat(ref _leafDark, new Color(0.20f, 0.38f, 0.16f));
    static StandardMaterial3D Straw => Mat(ref _straw, new Color(0.86f, 0.72f, 0.38f), 1f);
    static StandardMaterial3D StrawDark => Mat(ref _strawDark, new Color(0.70f, 0.56f, 0.27f), 1f);
    static StandardMaterial3D Cloth => Mat(ref _cloth, new Color(0.74f, 0.22f, 0.17f), 0.95f, 0f, true);
    static StandardMaterial3D ClothBlue => Mat(ref _clothBlue, new Color(0.24f, 0.38f, 0.62f), 0.95f, 0f, true);
    static StandardMaterial3D ClothGold => Mat(ref _clothGold, new Color(0.93f, 0.74f, 0.25f), 0.95f, 0f, true);
    static StandardMaterial3D PetalRed => Mat(ref _petalRed, new Color(0.86f, 0.22f, 0.22f));
    static StandardMaterial3D PetalYellow => Mat(ref _petalYellow, new Color(0.96f, 0.82f, 0.25f));
    static StandardMaterial3D PetalWhite => Mat(ref _petalWhite, new Color(0.95f, 0.94f, 0.90f));
    static StandardMaterial3D PetalViolet => Mat(ref _petalViolet, new Color(0.58f, 0.36f, 0.80f));

    static StandardMaterial3D Water => _water ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.30f, 0.55f, 0.75f, 0.82f), Roughness = 0.15f, Metallic = 0.1f,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
    };

    static StandardMaterial3D Glow => _glow ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.82f, 0.45f), EmissionEnabled = true, Emission = new Color(1f, 0.70f, 0.30f), EmissionEnergyMultiplier = 1.6f,
    };

    /// <summary>Ids of the deco buildings this class draws (tests).</summary>
    public static readonly string[] Ids =
    {
        "building.deco_flowerbed", "building.deco_bench", "building.deco_lantern", "building.deco_statue", "building.deco_fountain",
        "building.deco_haybales", "building.deco_barrels", "building.deco_signpost", "building.deco_scarecrow", "building.deco_flagpole",
    };

    /// <summary>Model of a deco object, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        "building.deco_flowerbed" => FlowerBed(),
        "building.deco_bench" => Bench(),
        "building.deco_lantern" => Lantern(),
        "building.deco_statue" => Statue(),
        "building.deco_fountain" => Fountain(),
        "building.deco_haybales" => HayBales(),
        "building.deco_barrels" => Barrels(),
        "building.deco_signpost" => SignPost(),
        "building.deco_scarecrow" => Scarecrow(),
        "building.deco_flagpole" => FlagPole(),
        "building.stone_bench" or "stone_bench" => StoneBench(), // the example mod's bench (was a plain box)
        _ => null,
    };

    // ---------------------------------------------------------------- helpers

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null, Vector3? scale = null)
    {
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        if (scale is { } s) mi.Scale = s;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Box(Node3D p, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
        Add(p, new BoxMesh { Size = size }, mat, pos, rotDeg);

    static MeshInstance3D Cyl(Node3D p, float top, float bottom, float h, Material mat, Vector3 pos, int sides = 7, Vector3? rotDeg = null) =>
        Add(p, new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = h, RadialSegments = sides, Rings = 1 }, mat, pos, rotDeg);

    static MeshInstance3D Ball(Node3D p, float r, Material mat, Vector3 pos, float squash = 1f, int segs = 7) =>
        Add(p, new SphereMesh { Radius = r, Height = r * 2f * squash, RadialSegments = segs, Rings = Math.Max(3, segs / 2) }, mat, pos);

    static MeshInstance3D Triangle(Node3D p, Vector3 a, Vector3 b, Vector3 c, Material mat)
    {
        var mesh = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        var n = (b - a).Cross(c - a).Normalized();
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { a, b, c };
        arrays[(int)Mesh.ArrayType.Normal] = new[] { n, n, n };
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return Add(p, mesh, mat, Vector3.Zero);
    }

    // ---------------------------------------------------------------- the objects

    /// <summary>2×1: a raised bed in a ring of field stones, soil, leafy tufts and flowers in four colours.</summary>
    static Node3D FlowerBed()
    {
        var root = new Node3D();
        Box(root, new Vector3(1.8f, 0.16f, 0.8f), Soil, new Vector3(0, 0.08f, 0));
        var rng = new Random(34001);
        // Stone rim along all four sides.
        for (int i = 0; i < 10; i++)
        {
            float x = -0.9f + i * 0.2f;
            foreach (float z in new[] { -0.42f, 0.42f })
                Ball(root, 0.09f + (float)rng.NextDouble() * 0.03f, (i + (z > 0 ? 1 : 0)) % 3 == 0 ? StoneDark : Stone, new Vector3(x + 0.1f, 0.08f, z), 0.7f, 6);
        }
        foreach (float x in new[] { -0.93f, 0.93f })
            for (int i = 0; i < 4; i++) Ball(root, 0.09f, i % 2 == 0 ? Stone : StoneDark, new Vector3(x, 0.08f, -0.3f + i * 0.2f), 0.7f, 6);
        // Leafy tufts with flower heads.
        var petals = new[] { PetalRed, PetalYellow, PetalWhite, PetalViolet };
        for (int i = 0; i < 12; i++)
        {
            float x = -0.72f + (i % 6) * 0.29f + (float)(rng.NextDouble() - 0.5) * 0.08f;
            float z = (i < 6 ? -0.17f : 0.17f) + (float)(rng.NextDouble() - 0.5) * 0.08f;
            Ball(root, 0.11f, i % 2 == 0 ? Leaf : LeafDark, new Vector3(x, 0.2f, z), 0.8f, 6);
            float h = 0.3f + (float)rng.NextDouble() * 0.1f;
            Cyl(root, 0.008f, 0.012f, h - 0.16f, LeafDark, new Vector3(x, 0.16f + (h - 0.16f) / 2, z), 4);
            Ball(root, 0.06f, petals[i % 4], new Vector3(x, h, z), 0.6f, 6);
        }
        return root;
    }

    /// <summary>2×1: a plank bench on two trestles with a back rest.</summary>
    static Node3D Bench()
    {
        var root = new Node3D();
        foreach (float x in new[] { -0.7f, 0.7f })
        {
            // 0.40: trestle tops shorter than the seat, back posts behind the rails (they lay in the same planes: flicker).
            Box(root, new Vector3(0.09f, 0.42f, 0.08f), WoodDark, new Vector3(x, 0.21f, -0.15f), new Vector3(8, 0, 0));
            Box(root, new Vector3(0.09f, 0.42f, 0.08f), WoodDark, new Vector3(x, 0.21f, 0.15f), new Vector3(-8, 0, 0));
            Box(root, new Vector3(0.09f, 0.08f, 0.38f), WoodDark, new Vector3(x, 0.4f, 0));
            Box(root, new Vector3(0.08f, 0.55f, 0.07f), WoodDark, new Vector3(x, 0.68f, 0.23f), new Vector3(-10, 0, 0));
        }
        Box(root, new Vector3(1.8f, 0.06f, 0.2f), Wood, new Vector3(0, 0.46f, -0.1f));
        Box(root, new Vector3(1.8f, 0.06f, 0.2f), WoodLight, new Vector3(0, 0.46f, 0.11f));
        Box(root, new Vector3(1.75f, 0.14f, 0.05f), Wood, new Vector3(0, 0.78f, 0.26f), new Vector3(-10, 0, 0));
        Box(root, new Vector3(1.75f, 0.06f, 0.05f), WoodLight, new Vector3(0, 0.62f, 0.24f), new Vector3(-10, 0, 0));
        return root;
    }

    /// <summary>1×1: a post on a stone foot with an arm and a glowing lantern.</summary>
    static Node3D Lantern()
    {
        var root = new Node3D();
        Cyl(root, 0.2f, 0.26f, 0.2f, Stone, new Vector3(0, 0.1f, 0), 6);
        Cyl(root, 0.06f, 0.075f, 2.0f, WoodDark, new Vector3(0, 1.15f, 0), 6);
        Box(root, new Vector3(0.05f, 0.05f, 0.46f), WoodDark, new Vector3(0, 2.05f, -0.2f));
        Box(root, new Vector3(0.04f, 0.3f, 0.04f), WoodDark, new Vector3(0, 1.9f, -0.04f), new Vector3(-45, 0, 0));
        // The lantern hangs from the arm's tip (front).
        var lamp = new Node3D { Position = new Vector3(0, 1.75f, -0.38f) };
        root.AddChild(lamp);
        Cyl(lamp, 0.0f, 0.13f, 0.1f, Iron, new Vector3(0, 0.2f, 0), 4);
        Cyl(lamp, 0.09f, 0.08f, 0.22f, Glow, new Vector3(0, 0.04f, 0), 4);
        foreach (var (x, z) in new[] { (0.08f, 0.08f), (-0.08f, 0.08f), (0.08f, -0.08f), (-0.08f, -0.08f) })
            Box(lamp, new Vector3(0.02f, 0.24f, 0.02f), Iron, new Vector3(x, 0.04f, z));
        Box(lamp, new Vector3(0.2f, 0.03f, 0.2f), Iron, new Vector3(0, -0.08f, 0));
        Box(lamp, new Vector3(0.02f, 0.12f, 0.02f), Iron, new Vector3(0, 0.3f, 0));
        return root;
    }

    /// <summary>1×1: a stocky guardian of stone with a shield on a stepped plinth.</summary>
    static Node3D Statue()
    {
        var root = new Node3D();
        Box(root, new Vector3(0.9f, 0.16f, 0.9f), StoneDark, new Vector3(0, 0.08f, 0));
        Box(root, new Vector3(0.7f, 0.3f, 0.7f), Stone, new Vector3(0, 0.31f, 0));
        Box(root, new Vector3(0.76f, 0.05f, 0.76f), StoneLight, new Vector3(0, 0.47f, 0));
        // Body: legs, robe, chest, head with a pointed helmet.
        Cyl(root, 0.17f, 0.25f, 0.62f, StoneLight, new Vector3(0, 0.81f, 0), 6);
        Cyl(root, 0.2f, 0.17f, 0.3f, StoneLight, new Vector3(0, 1.27f, 0), 6);
        Ball(root, 0.13f, StoneLight, new Vector3(0, 1.53f, 0), 1.05f, 7);
        Cyl(root, 0.0f, 0.15f, 0.2f, Stone, new Vector3(0, 1.69f, 0), 6);
        // Arms: the right one holds a spear, the left one a round shield in front.
        Cyl(root, 0.05f, 0.06f, 0.42f, StoneLight, new Vector3(0.24f, 1.18f, -0.04f), 5, new Vector3(-20, 0, 12));
        Cyl(root, 0.025f, 0.025f, 1.5f, Stone, new Vector3(0.3f, 1.15f, -0.12f), 5);
        Cyl(root, 0.0f, 0.045f, 0.14f, StoneDark, new Vector3(0.3f, 1.97f, -0.12f), 4);
        Cyl(root, 0.2f, 0.2f, 0.06f, Stone, new Vector3(-0.2f, 1.05f, -0.2f), 8, new Vector3(90, 0, 0));
        Ball(root, 0.05f, StoneDark, new Vector3(-0.2f, 1.05f, -0.24f), 0.8f, 6);
        return root;
    }

    /// <summary>2×2: a round stone basin with water, a pillar with a small bowl and a spout.</summary>
    static Node3D Fountain()
    {
        var root = new Node3D();
        Cyl(root, 0.92f, 0.95f, 0.12f, StoneDark, new Vector3(0, 0.06f, 0), 10);
        // Basin wall from blocks in a ring, water inside.
        const int n = 12;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.Tau / n;
            Box(root, new Vector3(0.44f, i % 2 == 0 ? 0.36f : 0.39f, 0.16f), i % 2 == 0 ? Stone : StoneLight, new Vector3(Mathf.Sin(a) * 0.78f, i % 2 == 0 ? 0.3f : 0.315f, Mathf.Cos(a) * 0.78f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        Cyl(root, 0.74f, 0.74f, 0.04f, Water, new Vector3(0, 0.38f, 0), 12);
        Cyl(root, 0.12f, 0.16f, 0.9f, Stone, new Vector3(0, 0.6f, 0), 6);
        Cyl(root, 0.36f, 0.14f, 0.14f, StoneLight, new Vector3(0, 1.1f, 0), 8);
        Cyl(root, 0.32f, 0.32f, 0.03f, Water, new Vector3(0, 1.17f, 0), 8);
        Cyl(root, 0.05f, 0.07f, 0.22f, Stone, new Vector3(0, 1.28f, 0), 6);
        // The jet and drops falling into the bowl.
        Cyl(root, 0.015f, 0.035f, 0.16f, Water, new Vector3(0, 1.46f, 0), 5);
        Ball(root, 0.06f, Water, new Vector3(0, 1.55f, 0), 0.8f, 6);
        foreach (float a in new[] { 0.4f, 2.5f, 4.4f })
            Ball(root, 0.03f, Water, new Vector3(Mathf.Sin(a) * 0.22f, 1.3f, Mathf.Cos(a) * 0.22f), 1.4f, 5);
        return root;
    }

    /// <summary>1×1: two round hay bales side by side and one on top, bound with cords.</summary>
    static Node3D HayBales()
    {
        var root = new Node3D();
        void Bale(Vector3 pos, float yaw)
        {
            var b = new Node3D { Position = pos, RotationDegrees = new Vector3(0, yaw, 0) };
            root.AddChild(b);
            Cyl(b, 0.22f, 0.22f, 0.42f, Straw, Vector3.Zero, 8, new Vector3(0, 0, 90));
            Cyl(b, 0.16f, 0.16f, 0.43f, StrawDark, Vector3.Zero, 8, new Vector3(0, 0, 90));
            foreach (float x in new[] { -0.11f, 0.11f })
                Cyl(b, 0.225f, 0.225f, 0.03f, WoodDark, new Vector3(x, 0, 0), 8, new Vector3(0, 0, 90));
        }
        Bale(new Vector3(-0.17f, 0.22f, 0.05f), 8);
        Bale(new Vector3(0.2f, 0.22f, -0.04f), -14);
        Bale(new Vector3(0.02f, 0.6f, 0.0f), 80);
        // A few loose stalks on the ground.
        for (int i = 0; i < 5; i++)
            Box(root, new Vector3(0.24f, 0.03f, 0.02f), Straw, new Vector3(-0.3f + i * 0.13f, 0.045f, -0.36f), new Vector3(0, i * 37, 0));
        return root;
    }

    /// <summary>1×1: two standing barrels with iron hoops and one lying in front.</summary>
    static Node3D Barrels()
    {
        var root = new Node3D();
        void Barrel(Vector3 pos, Vector3 rot)
        {
            var b = new Node3D { Position = pos, RotationDegrees = rot };
            root.AddChild(b);
            Cyl(b, 0.15f, 0.15f, 0.56f, Wood, Vector3.Zero, 8);
            Cyl(b, 0.18f, 0.18f, 0.3f, Wood, Vector3.Zero, 8);
            Cyl(b, 0.17f, 0.15f, 0.13f, Wood, new Vector3(0, 0.215f, 0), 8);
            Cyl(b, 0.15f, 0.17f, 0.13f, Wood, new Vector3(0, -0.215f, 0), 8);
            foreach (float y in new[] { -0.2f, -0.07f, 0.07f, 0.2f })
                Cyl(b, 0.188f, 0.188f, 0.035f, Iron, new Vector3(0, y, 0), 8);
            Cyl(b, 0.14f, 0.14f, 0.01f, WoodDark, new Vector3(0, 0.285f, 0), 8);
        }
        Barrel(new Vector3(-0.2f, 0.29f, 0.17f), Vector3.Zero);
        Barrel(new Vector3(0.2f, 0.29f, 0.2f), new Vector3(0, 30, 0));
        Barrel(new Vector3(0.0f, 0.18f, -0.2f), new Vector3(0, 70, 90));
        return root;
    }

    /// <summary>1×1: a post with three arrow boards pointing different ways and a little roof.</summary>
    static Node3D SignPost()
    {
        var root = new Node3D();
        foreach (var (x, z, r) in new[] { (0.14f, 0.05f, 0.09f), (-0.12f, 0.1f, 0.08f), (0.0f, -0.14f, 0.08f) })
            Ball(root, r, Stone, new Vector3(x, 0.05f, z), 0.7f, 6);
        Cyl(root, 0.05f, 0.065f, 2.0f, Wood, new Vector3(0, 1.0f, 0), 6);
        Cyl(root, 0.0f, 0.12f, 0.12f, WoodDark, new Vector3(0, 2.06f, 0), 4);
        var boards = new (float Y, float Yaw, Material M)[] { (1.72f, 25f, WoodLight), (1.48f, 150f, Wood), (1.24f, -70f, WoodLight) };
        foreach (var (y, yaw, m) in boards)
        {
            var arm = new Node3D { Position = new Vector3(0, y, 0), RotationDegrees = new Vector3(0, yaw, 0) };
            root.AddChild(arm);
            Box(arm, new Vector3(0.5f, 0.14f, 0.03f), m, new Vector3(0.3f, 0, 0));
            // Arrow tip: a short box turned 45°.
            Box(arm, new Vector3(0.1f, 0.1f, 0.031f), m, new Vector3(0.55f, 0, 0), new Vector3(0, 0, 45));
            Box(arm, new Vector3(0.32f, 0.015f, 0.044f), WoodDark, new Vector3(0.28f, 0.0f, 0));
        }
        return root;
    }

    /// <summary>1×1: a scarecrow on a cross of sticks with a straw hat, patched shirt and straw sticking out.</summary>
    static Node3D Scarecrow()
    {
        var root = new Node3D();
        Cyl(root, 0.035f, 0.045f, 1.9f, WoodDark, new Vector3(0, 0.95f, 0), 5);
        Cyl(root, 0.03f, 0.03f, 1.1f, WoodDark, new Vector3(0, 1.38f, 0), 5, new Vector3(0, 0, 90));
        // Shirt over the cross, sleeves along the arms, a patch on the front.
        Box(root, new Vector3(0.36f, 0.5f, 0.2f), ClothBlue, new Vector3(0, 1.2f, 0));
        Box(root, new Vector3(0.8f, 0.14f, 0.16f), ClothBlue, new Vector3(0, 1.38f, 0));
        Box(root, new Vector3(0.12f, 0.12f, 0.01f), Cloth, new Vector3(0.07f, 1.15f, -0.105f));
        Box(root, new Vector3(0.3f, 0.06f, 0.21f), WoodDark, new Vector3(0, 1.0f, 0));
        // Straw at the wrists and the waist.
        foreach (float x in new[] { -0.45f, 0.45f })
            Cyl(root, 0.08f, 0.02f, 0.14f, Straw, new Vector3(x + Math.Sign(x) * 0.06f, 1.38f, 0), 6, new Vector3(0, 0, Math.Sign(x) * 90));
        Cyl(root, 0.2f, 0.12f, 0.16f, Straw, new Vector3(0, 0.88f, 0), 7);
        // Sack head with eyes and a wide straw hat.
        Ball(root, 0.15f, StrawDark, new Vector3(0, 1.6f, 0), 1.1f, 7);
        Box(root, new Vector3(0.04f, 0.04f, 0.01f), WoodDark, new Vector3(-0.05f, 1.63f, -0.145f));
        Box(root, new Vector3(0.04f, 0.04f, 0.01f), WoodDark, new Vector3(0.05f, 1.63f, -0.145f));
        Cyl(root, 0.3f, 0.3f, 0.03f, Straw, new Vector3(0, 1.73f, 0), 9);
        Cyl(root, 0.1f, 0.14f, 0.14f, Straw, new Vector3(0, 1.8f, 0), 8);
        Cyl(root, 0.142f, 0.142f, 0.035f, Cloth, new Vector3(0, 1.76f, 0), 8);
        return root;
    }

    /// <summary>1×1: a tall mast on a stone foot with a two-coloured swallow-tail flag and a gold knob.</summary>
    static Node3D FlagPole()
    {
        var root = new Node3D();
        Box(root, new Vector3(0.6f, 0.14f, 0.6f), StoneDark, new Vector3(0, 0.07f, 0));
        Box(root, new Vector3(0.42f, 0.16f, 0.42f), Stone, new Vector3(0, 0.22f, 0));
        Cyl(root, 0.045f, 0.07f, 4.0f, WoodLight, new Vector3(0, 2.3f, 0), 6);
        Ball(root, 0.07f, ClothGold, new Vector3(0, 4.33f, 0), 1f, 6);
        // Flag towards +X: upper red half, lower blue half with a swallow tail, a gold edge at the mast.
        float top = 4.15f, mid = 3.8f, bottom = 3.45f, len = 1.25f;
        Triangle(root, new Vector3(0.05f, top, 0), new Vector3(len, top - 0.04f, 0), new Vector3(0.05f, mid, 0), Cloth);
        Triangle(root, new Vector3(len, top - 0.04f, 0), new Vector3(len * 0.78f, mid, 0), new Vector3(0.05f, mid, 0), Cloth);
        Triangle(root, new Vector3(0.05f, mid, 0), new Vector3(len * 0.78f, mid, 0), new Vector3(0.05f, bottom, 0), ClothBlue);
        Triangle(root, new Vector3(len * 0.78f, mid, 0), new Vector3(len, bottom + 0.04f, 0), new Vector3(0.05f, bottom, 0), ClothBlue);
        Box(root, new Vector3(0.05f, top - bottom, 0.03f), ClothGold, new Vector3(0.07f, (top + bottom) / 2, 0));
        return root;
    }

    /// <summary>The example mod's stone bench (2×1): two stone legs, a thick slab seat with chamfered edges, moss.</summary>
    static Node3D StoneBench()
    {
        var root = new Node3D();
        foreach (float x in new[] { -0.62f, 0.62f })
        {
            Box(root, new Vector3(0.26f, 0.06f, 0.44f), StoneDark, new Vector3(x, 0.03f, 0));
            Box(root, new Vector3(0.2f, 0.36f, 0.36f), Stone, new Vector3(x, 0.24f, 0));
        }
        Box(root, new Vector3(1.8f, 0.1f, 0.48f), StoneLight, new Vector3(0, 0.46f, 0));
        Box(root, new Vector3(1.72f, 0.05f, 0.42f), Stone, new Vector3(0, 0.39f, 0));
        // Chamfer strips on the long edges, a crack and a little moss.
        Box(root, new Vector3(1.78f, 0.04f, 0.04f), Stone, new Vector3(0, 0.5f, -0.23f), new Vector3(45, 0, 0));
        Box(root, new Vector3(1.78f, 0.04f, 0.04f), Stone, new Vector3(0, 0.5f, 0.23f), new Vector3(45, 0, 0));
        Box(root, new Vector3(0.02f, 0.012f, 0.22f), StoneDark, new Vector3(0.3f, 0.512f, -0.05f), new Vector3(0, 20, 0));
        Ball(root, 0.09f, LeafDark, new Vector3(-0.72f, 0.5f, 0.17f), 0.35f, 6);
        Ball(root, 0.06f, Leaf, new Vector3(0.62f, 0.06f, -0.2f), 0.6f, 6);
        return root;
    }
}
