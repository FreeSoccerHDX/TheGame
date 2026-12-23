using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 3D models of the food and forestry buildings (0.12, stage 32): field (4×4 soil with crop rows that
// grow in stages), mill (3×3 tower windmill whose sails turn while the miller works), fisher's hut,
// hunting lodge, gatherer's hut and forester's house (2×2 each). Same conventions as BuildingModels:
// origin at the footprint centre on the ground, front towards −Z. Hooked into BuildingModels.Create;
// BuildingView calls Refresh after every change of a building (crop stage, sail). The forester's
// saplings are drawn by PlantedTreeView.
public static class FoodModels
{
    const string CropName = "Crop", EarsName = "Ears", SailsName = "Sails";

    static StandardMaterial3D _wood, _woodDark, _woodLight, _stone, _thatch, _plaster, _sail,
        _green, _greenYoung, _yellowGreen, _gold, _fish, _red, _bone, _leaf, _pelt, _water;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.76f, 0.60f, 0.38f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.56f, 0.55f, 0.52f));
    static StandardMaterial3D Thatch => Mat(ref _thatch, new Color(0.74f, 0.60f, 0.30f), 1f);
    static StandardMaterial3D Plaster => Mat(ref _plaster, new Color(0.88f, 0.84f, 0.74f));
    static StandardMaterial3D SailCloth => Mat(ref _sail, new Color(0.90f, 0.86f, 0.76f));
    static StandardMaterial3D Green => Mat(ref _green, new Color(0.30f, 0.58f, 0.22f));
    static StandardMaterial3D GreenYoung => Mat(ref _greenYoung, new Color(0.45f, 0.72f, 0.28f));
    static StandardMaterial3D YellowGreen => Mat(ref _yellowGreen, new Color(0.62f, 0.68f, 0.26f));
    static StandardMaterial3D Gold => Mat(ref _gold, new Color(0.90f, 0.72f, 0.30f));
    static StandardMaterial3D FishSkin => Mat(ref _fish, new Color(0.52f, 0.62f, 0.70f), 0.5f);
    static StandardMaterial3D Red => Mat(ref _red, new Color(0.78f, 0.20f, 0.14f));
    static StandardMaterial3D Bone => Mat(ref _bone, new Color(0.90f, 0.86f, 0.76f));
    internal static StandardMaterial3D Leaf => Mat(ref _leaf, new Color(0.24f, 0.50f, 0.22f));
    static StandardMaterial3D Pelt => Mat(ref _pelt, new Color(0.52f, 0.36f, 0.22f), 1f);
    static StandardMaterial3D Water => Mat(ref _water, new Color(0.30f, 0.52f, 0.66f), 0.3f);
    internal static StandardMaterial3D Stem => WoodDark;

    /// <summary>Model of a food building id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        FoodRules.Field or "field" => Field(def),
        FoodRules.Mill or "mill" => Mill(),
        FoodRules.Fisher or "fisher" => Look48.Fisher(),
        FoodRules.Hunter or "hunter" => Look48.Hunter(),
        FoodRules.Gatherer or "gatherer" => Look48.Gatherer(),
        FoodRules.Forester or "forester" => Look48.Forester(),
        _ => null,
    };

    /// <summary>Shows the state of a building on its model (crop stage of a field, turning sails of a working mill).</summary>
    public static void Refresh(Node3D buildingNode, Building b)
    {
        if (buildingNode == null || b == null) return;
        var model = buildingNode.GetNodeOrNull<Node3D>("Model");
        if (model == null) return;
        if (b.Def == FoodRules.Field) SetCropStage(model, b.Food?.Stage ?? 0);
        else if (b.Def == FoodRules.Mill && model.GetNodeOrNull<FoodSpinner>(SailsName) is { } sails) sails.Spinning = b.Food?.Working == true;
        else HerdModels.Refresh(model, b); // 0.14: animals of a pasture or coop (HerdModels.cs)
    }

    /// <summary>Stage shown by a field model (tests), −1 if none.</summary>
    public static int CropStageOf(Node3D buildingNode) =>
        buildingNode?.GetNodeOrNull<Node3D>("Model")?.GetNodeOrNull<Node3D>(CropName) is { } crop ? (int)crop.GetMeta("stage", -1) : -1;

    /// <summary>True when the sails of a mill model turn (tests).</summary>
    public static bool SailsTurning(Node3D buildingNode) =>
        buildingNode?.GetNodeOrNull<Node3D>("Model")?.GetNodeOrNull<FoodSpinner>(SailsName)?.Spinning == true;

    // ---------------------------------------------------------------- helpers

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Cyl(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 8)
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

    static void Ball(Node3D parent, float r, Material mat, Vector3 pos) =>
        parent.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = r, Height = r * 2, RadialSegments = 8, Rings = 4 }, MaterialOverride = mat, Position = pos });

    // ---------------------------------------------------------------- field (4×4)

    static Node3D Field(BuildingDef def)
    {
        float w = def?.SizeX ?? 4, d = def?.SizeZ ?? 4;
        const int rows = 8;
        var root = Look48.FieldBed(w, d, rows); // 0.48
        // Crop: one MultiMesh of stalks over the rows, one of ears (ripe only).
        var crop = new Node3D { Name = CropName };
        root.AddChild(crop);
        int per = 16;
        var stalks = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Look48.Stalk };
        var ears = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Look48.Ear };
        stalks.InstanceCount = rows * per;
        ears.InstanceCount = rows * per;
        var rng = new Random(17);
        for (int i = 0; i < rows; i++)
        for (int k = 0; k < per; k++)
        {
            float x = (-0.5f + (k + 0.5f) / per) * w * 0.92f + (float)(rng.NextDouble() - 0.5) * 0.12f;
            float z = -d / 2 + (i + 0.5f) * d / rows + (float)(rng.NextDouble() - 0.5) * 0.08f;
            var tilt = new Basis(new Vector3(1, 0, 0), (float)(rng.NextDouble() - 0.5) * 0.25f) * new Basis(Vector3.Up, (float)rng.NextDouble() * Mathf.Tau);
            stalks.SetInstanceTransform(i * per + k, new Transform3D(tilt, new Vector3(x, 0.5f, z)));
            ears.SetInstanceTransform(i * per + k, new Transform3D(tilt, new Vector3(x, 1.02f, z)));
        }
        crop.AddChild(new MultiMeshInstance3D { Name = "Stalks", Multimesh = stalks, MaterialOverride = Green });
        crop.AddChild(new MultiMeshInstance3D { Name = EarsName, Multimesh = ears, MaterialOverride = Gold });
        SetCropStage(root, 0);
        return root;
    }

    static void SetCropStage(Node3D model, int stage)
    {
        if (model.GetNodeOrNull<Node3D>(CropName) is not { } crop) return;
        crop.SetMeta("stage", stage);
        crop.Visible = stage > 0;
        float h = stage switch { 1 => 0.08f, 2 => 0.25f, 3 => 0.5f, _ => 0.7f };
        crop.Scale = new Vector3(1f, h, 1f);
        crop.Position = new Vector3(0, 0.12f, 0);
        if (crop.GetNodeOrNull<MultiMeshInstance3D>("Stalks") is { } stalks)
            stalks.MaterialOverride = stage switch { 1 => GreenYoung, 2 => GreenYoung, 3 => YellowGreen, _ => Gold };
        if (crop.GetNodeOrNull<MultiMeshInstance3D>(EarsName) is { } ears) ears.Visible = stage >= FoodRules.RipeStage;
    }

    // ---------------------------------------------------------------- mill (3×3)

    static Node3D Mill()
    {
        var root = Look48.MillTower(); // 0.48
        // Hub and four sails on the front, turning about the Z axis.
        Cyl(root, 0.08f, 0.08f, 0.5f, WoodDark, new Vector3(0, 3.4f, -1.05f), new Vector3(90, 0, 0), 6);
        var sails = new FoodSpinner { Name = SailsName, Position = new Vector3(0, 3.4f, -1.2f) };
        root.AddChild(sails);
        Cyl(sails, 0.14f, 0.14f, 0.12f, WoodDark, Vector3.Zero, new Vector3(90, 0, 0), 8);
        for (int i = 0; i < 4; i++)
        {
            var arm = new Node3D { RotationDegrees = new Vector3(0, 0, 45 + i * 90) };
            sails.AddChild(arm);
            Box(arm, new Vector3(0.08f, 2.3f, 0.06f), Wood, new Vector3(0, 1.15f, 0));
            Box(arm, new Vector3(0.42f, 1.7f, 0.03f), SailCloth, new Vector3(0.25f, 1.35f, 0.03f));
            for (int k = 0; k < 4; k++) Box(arm, new Vector3(0.46f, 0.03f, 0.05f), WoodLight, new Vector3(0.25f, 0.6f + k * 0.5f, 0.015f));
        }
        return root;
    }

    /// <summary>A small conifer sapling of height <paramref name="h"/> at <paramref name="pos"/> (also used by PlantedTreeView).</summary>
    public static void Sapling(Node3D parent, Vector3 pos, float h)
    {
        Cyl(parent, 0.012f + h * 0.02f, 0.02f + h * 0.03f, h * 0.45f, Stem, pos + new Vector3(0, h * 0.22f, 0), null, 5);
        Cyl(parent, 0f, h * 0.28f, h * 0.55f, Leaf, pos + new Vector3(0, h * 0.6f, 0), null, 6);
        Cyl(parent, 0f, h * 0.2f, h * 0.4f, Leaf, pos + new Vector3(0, h * 0.85f, 0), null, 6);
    }
}

/// <summary>Turns its children about the local Z axis while <see cref="Spinning"/> (mill sails).</summary>
public partial class FoodSpinner : Node3D
{
    public bool Spinning { get; set; }
    public float Speed { get; set; } = 1.1f;

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("fields"); // 0.15 profiler
        if (Spinning) RotateObjectLocal(Vector3.Back, (float)delta * Speed);
    }
}
