using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.34 decoration (build menu "Deko"): low-poly models of the ten deco objects of data/buildings.json and a nicer stone
// bench for the example mod's "building.stone_bench" (it was a plain box). Flat colours and few segments like the other
// models; same conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z, +X along
// the long side of 2×1 footprints. No gameplay effect. Hooked into BuildingModels.Create.
// 0.48: the ten objects are drawn by Look48 (Look48Deco.cs).
public static class DecoModels
{
    static StandardMaterial3D _stone, _stoneDark, _stoneLight, _leaf, _leafDark, _water, _glow;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c) => slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f };

    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.56f, 0.55f, 0.51f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.40f, 0.39f, 0.37f));
    static StandardMaterial3D StoneLight => Mat(ref _stoneLight, new Color(0.70f, 0.68f, 0.63f));
    static StandardMaterial3D Leaf => Mat(ref _leaf, new Color(0.30f, 0.52f, 0.22f));
    static StandardMaterial3D LeafDark => Mat(ref _leafDark, new Color(0.20f, 0.38f, 0.16f));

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
        "building.deco_flowerbed" => Look48.FlowerBed(),
        "building.deco_bench" => Look48.GardenBench(),
        "building.deco_lantern" => Look48.StreetLantern(Glow),
        "building.deco_statue" => Look48.GuardianStatue(),
        "building.deco_fountain" => Look48.Fountain(Water),
        "building.deco_haybales" => Look48.HayBales(),
        "building.deco_barrels" => Look48.Casks(),
        "building.deco_signpost" => Look48.SignPost(),
        "building.deco_scarecrow" => Look48.Scarecrow(),
        "building.deco_flagpole" => Look48.FlagPole(),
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

    static MeshInstance3D Ball(Node3D p, float r, Material mat, Vector3 pos, float squash = 1f, int segs = 7) =>
        Add(p, new SphereMesh { Radius = r, Height = r * 2f * squash, RadialSegments = segs, Rings = Math.Max(3, segs / 2) }, mat, pos);

    // ---------------------------------------------------------------- the example mod's bench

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
