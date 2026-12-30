using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// The field (0.12, stage 32: soil with crop rows that grow in stages) and what changes on the food buildings: BuildingView
// calls Refresh after every change of a building (crop stage, sails of the mill, herds). Mill, huts and forester are drawn
// in src/World/Rise. Origin at the footprint centre on the ground, front towards −Z.
public static class FoodModels
{
    const string CropName = "Crop", EarsName = "Ears", SailsName = "Sails";

    static StandardMaterial3D _woodDark, _green, _greenYoung, _yellowGreen, _gold, _leaf;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D Green => Mat(ref _green, new Color(0.30f, 0.58f, 0.22f));
    static StandardMaterial3D GreenYoung => Mat(ref _greenYoung, new Color(0.45f, 0.72f, 0.28f));
    static StandardMaterial3D YellowGreen => Mat(ref _yellowGreen, new Color(0.62f, 0.68f, 0.26f));
    static StandardMaterial3D Gold => Mat(ref _gold, new Color(0.90f, 0.72f, 0.30f));
    internal static StandardMaterial3D Leaf => Mat(ref _leaf, new Color(0.24f, 0.50f, 0.22f));
    internal static StandardMaterial3D Stem => WoodDark;

    /// <summary>Model of a food building id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        FoodRules.Field or "field" => Field(def),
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
