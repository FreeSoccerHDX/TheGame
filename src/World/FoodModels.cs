using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 3D models of the food and forestry buildings (0.12, stage 32): field (4×4 soil with crop rows that
// grow in stages), mill (3×3 tower windmill whose sails turn while the miller works), fisher's hut,
// hunting lodge, gatherer's hut and forester's house (2×2 each). Same conventions as BuildingModels:
// origin at the footprint centre on the ground, front towards −Z. Hooked into BuildingModels.Create;
// BuildingView calls Refresh after every change of a building (crop stage, sail). The forester's
// saplings are drawn by SaplingView (world positions, follows the floating origin).
public static class FoodModels
{
    const string CropName = "Crop", EarsName = "Ears", SailsName = "Sails";

    static StandardMaterial3D _wood, _woodDark, _woodLight, _stone, _thatch, _plaster, _soil, _soilDark, _sail,
        _green, _greenYoung, _yellowGreen, _gold, _fish, _red, _bone, _leaf, _pelt, _water;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.76f, 0.60f, 0.38f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.56f, 0.55f, 0.52f));
    static StandardMaterial3D Thatch => Mat(ref _thatch, new Color(0.74f, 0.60f, 0.30f), 1f);
    static StandardMaterial3D Plaster => Mat(ref _plaster, new Color(0.88f, 0.84f, 0.74f));
    static StandardMaterial3D Soil => Mat(ref _soil, new Color(0.40f, 0.29f, 0.19f), 1f);
    static StandardMaterial3D SoilDark => Mat(ref _soilDark, new Color(0.30f, 0.21f, 0.14f), 1f);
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
        FoodRules.Fisher or "fisher" => Fisher(),
        FoodRules.Hunter or "hunter" => Hunter(),
        FoodRules.Gatherer or "gatherer" => Gatherer(),
        FoodRules.Forester or "forester" => Forester(),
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

    /// <summary>A gable roof with its ridge along X.</summary>
    static void GableRoof(Node3D parent, float width, float depth, float baseY, float rise, Material roof, Material ridge)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(depth + 0.35f, rise, width + 0.3f) },
            MaterialOverride = roof,
            Position = new Vector3(0, baseY + rise / 2, 0),
            RotationDegrees = new Vector3(0, 90, 0),
        });
        Box(parent, new Vector3(width + 0.4f, 0.1f, 0.1f), ridge, new Vector3(0, baseY + rise, 0));
    }

    /// <summary>A small 2×2 hut: stone footing, walls with corner posts, a door at the front and a gable roof.</summary>
    static Node3D Hut(Material walls, Material roof, float wallH = 1.2f, float w = 1.5f, float d = 1.3f, float x = 0f, float z = 0.15f)
    {
        var root = new Node3D();
        Box(root, new Vector3(w + 0.2f, 0.18f, d + 0.2f), Stone, new Vector3(x, 0.09f, z));
        Box(root, new Vector3(w, wallH, d), walls, new Vector3(x, 0.18f + wallH / 2, z));
        foreach (var px in new[] { -w / 2, w / 2 })
        foreach (var pz in new[] { -d / 2, d / 2 })
            Box(root, new Vector3(0.11f, wallH, 0.11f), WoodDark, new Vector3(x + px, 0.18f + wallH / 2, z + pz));
        Box(root, new Vector3(0.45f, 0.85f, 0.05f), WoodDark, new Vector3(x - 0.25f, 0.6f, z - d / 2 - 0.02f));
        var r = new Node3D { Position = new Vector3(x, 0, z) };
        root.AddChild(r);
        GableRoof(r, w + 0.15f, d + 0.1f, 0.18f + wallH, 0.8f, roof, Wood);
        return root;
    }

    // ---------------------------------------------------------------- field (4×4)

    static Node3D Field(BuildingDef def)
    {
        var root = new Node3D();
        float w = def?.SizeX ?? 4, d = def?.SizeZ ?? 4;
        Box(root, new Vector3(w * 0.98f, 0.1f, d * 0.98f), SoilDark, new Vector3(0, 0.03f, 0));
        const int rows = 8;
        for (int i = 0; i < rows; i++)
        {
            float z = -d / 2 + (i + 0.5f) * d / rows;
            Box(root, new Vector3(w * 0.92f, 0.08f, d / rows * 0.55f), Soil, new Vector3(0, 0.1f, z));
        }
        // Low fence posts at the corners and the middle of the sides.
        foreach (var x in new[] { -w / 2 + 0.06f, 0f, w / 2 - 0.06f })
        foreach (var z in new[] { -d / 2 + 0.06f, d / 2 - 0.06f })
            Box(root, new Vector3(0.08f, 0.45f, 0.08f), Wood, new Vector3(x, 0.22f, z));
        // Crop: one MultiMesh of stalks over the rows, one of ears (ripe only).
        var crop = new Node3D { Name = CropName };
        root.AddChild(crop);
        int per = 12;
        var stalks = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = new Vector3(0.05f, 1f, 0.05f) } };
        var ears = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = new Vector3(0.08f, 0.16f, 0.08f) } };
        stalks.InstanceCount = rows * per;
        ears.InstanceCount = rows * per;
        var rng = new Random(17);
        for (int i = 0; i < rows; i++)
        for (int k = 0; k < per; k++)
        {
            float x = -w / 2 + (k + 0.5f) * w / per + (float)(rng.NextDouble() - 0.5) * 0.12f;
            float z = -d / 2 + (i + 0.5f) * d / rows + (float)(rng.NextDouble() - 0.5) * 0.08f;
            var tilt = new Basis(new Vector3(1, 0, 0), (float)(rng.NextDouble() - 0.5) * 0.25f);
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
        var root = new Node3D();
        Box(root, new Vector3(2.9f, 0.3f, 2.9f), Stone, new Vector3(0, 0.15f, 0));
        Cyl(root, 0.85f, 1.25f, 3.4f, Plaster, new Vector3(0, 0.3f + 1.7f, 0), null, 8);
        Cyl(root, 0.95f, 0.95f, 0.12f, WoodDark, new Vector3(0, 3.7f, 0), null, 8);
        Cyl(root, 0f, 1.05f, 1.1f, Thatch, new Vector3(0, 3.7f + 0.55f, 0), null, 8);
        // Door and small windows at the front (−Z).
        Box(root, new Vector3(0.55f, 0.95f, 0.1f), WoodDark, new Vector3(0, 0.78f, -1.2f), new Vector3(-6, 0, 0));
        Box(root, new Vector3(0.3f, 0.3f, 0.08f), WoodLight, new Vector3(0, 2.4f, -0.98f), new Vector3(-6, 0, 0));
        // Sacks of grain and flour by the door.
        Cyl(root, 0.18f, 0.22f, 0.45f, Thatch, new Vector3(0.9f, 0.52f, -1.15f), null, 7);
        Cyl(root, 0.18f, 0.22f, 0.45f, Plaster, new Vector3(1.1f, 0.52f, -0.8f), null, 7);
        // Hub and four sails on the front, turning about the Z axis.
        Cyl(root, 0.08f, 0.08f, 0.5f, WoodDark, new Vector3(0, 3.4f, -0.95f), new Vector3(90, 0, 0), 6);
        var sails = new FoodSpinner { Name = SailsName, Position = new Vector3(0, 3.4f, -1.2f) };
        root.AddChild(sails);
        Cyl(sails, 0.14f, 0.14f, 0.12f, WoodDark, Vector3.Zero, new Vector3(90, 0, 0), 8);
        for (int i = 0; i < 4; i++)
        {
            var arm = new Node3D { RotationDegrees = new Vector3(0, 0, 45 + i * 90) };
            sails.AddChild(arm);
            Box(arm, new Vector3(0.08f, 2.3f, 0.06f), Wood, new Vector3(0, 1.15f, 0));
            Box(arm, new Vector3(0.42f, 1.7f, 0.03f), SailCloth, new Vector3(0.25f, 1.35f, 0.03f));
            for (int k = 0; k < 4; k++) Box(arm, new Vector3(0.46f, 0.03f, 0.05f), WoodLight, new Vector3(0.25f, 0.6f + k * 0.5f, 0.05f));
        }
        return root;
    }

    // ---------------------------------------------------------------- huts (2×2)

    static Node3D Fisher()
    {
        var root = Hut(Wood, Thatch);
        // Drying rack with fish beside the hut, a rod leaning at the corner.
        foreach (var x in new[] { 0.35f, 0.85f })
            Box(root, new Vector3(0.06f, 1.0f, 0.06f), WoodDark, new Vector3(x, 0.5f, -0.85f));
        Box(root, new Vector3(0.6f, 0.05f, 0.05f), WoodDark, new Vector3(0.6f, 0.98f, -0.85f));
        foreach (var x in new[] { 0.45f, 0.62f, 0.78f })
            Box(root, new Vector3(0.07f, 0.3f, 0.03f), FishSkin, new Vector3(x, 0.78f, -0.85f));
        Cyl(root, 0.015f, 0.025f, 1.9f, Wood, new Vector3(-0.85f, 0.95f, -0.7f), new Vector3(-20, 0, 15), 5);
        Cyl(root, 0.2f, 0.16f, 0.22f, WoodLight, new Vector3(-0.7f, 0.11f, -0.85f), null, 8); // bucket
        Cyl(root, 0.17f, 0.17f, 0.02f, Water, new Vector3(-0.7f, 0.225f, -0.85f), null, 8); // 0.40: a disc just above the rim (was a square in its plane: flicker)
        return root;
    }

    static Node3D Hunter()
    {
        var root = Hut(WoodDark, Wood);
        // Antlers above the door, a pelt on a frame, a bow on the wall.
        var antlers = new Node3D { Position = new Vector3(-0.25f, 1.25f, -0.55f) };
        root.AddChild(antlers);
        foreach (var s in new[] { -1f, 1f })
        {
            Box(antlers, new Vector3(0.04f, 0.35f, 0.04f), Bone, new Vector3(s * 0.12f, 0.15f, 0), new Vector3(0, 0, -s * 35));
            Box(antlers, new Vector3(0.03f, 0.18f, 0.03f), Bone, new Vector3(s * 0.2f, 0.2f, 0), new Vector3(0, 0, -s * 70));
        }
        foreach (var x in new[] { 0.4f, 0.9f })
            Box(root, new Vector3(0.05f, 0.95f, 0.05f), Wood, new Vector3(x, 0.47f, -0.85f));
        Box(root, new Vector3(0.45f, 0.55f, 0.03f), Pelt, new Vector3(0.65f, 0.62f, -0.85f));
        Box(root, new Vector3(0.04f, 0.9f, 0.04f), WoodLight, new Vector3(0.45f, 0.75f, -0.53f), new Vector3(0, 0, 8));
        return root;
    }

    static Node3D Gatherer()
    {
        var root = Hut(Wood, Thatch, 1.1f, 1.3f, 1.2f, -0.2f, 0.2f);
        // Baskets with apples at the front.
        foreach (var (x, z) in new[] { (0.55f, -0.55f), (0.75f, -0.05f) })
        {
            Cyl(root, 0.2f, 0.16f, 0.22f, Thatch, new Vector3(x, 0.11f, z), null, 9);
            foreach (var (dx, dz) in new[] { (-0.06f, 0f), (0.07f, 0.04f), (0f, -0.07f) })
                Ball(root, 0.07f, Red, new Vector3(x + dx, 0.25f, z + dz));
        }
        Box(root, new Vector3(0.05f, 1.5f, 0.05f), WoodLight, new Vector3(0.85f, 0.75f, 0.6f), new Vector3(10, 0, -6)); // ladder rail
        Box(root, new Vector3(0.05f, 1.5f, 0.05f), WoodLight, new Vector3(0.65f, 0.75f, 0.6f), new Vector3(10, 0, -6));
        for (int k = 0; k < 4; k++) Box(root, new Vector3(0.24f, 0.04f, 0.04f), WoodLight, new Vector3(0.75f, 0.25f + k * 0.35f, 0.62f - k * 0.06f));
        return root;
    }

    static Node3D Forester()
    {
        var root = Hut(Wood, WoodDark, 1.3f, 1.5f, 1.3f, 0f, 0.25f);
        // Sapling beds at the front and a stack of logs at the side.
        Box(root, new Vector3(1.3f, 0.12f, 0.35f), Soil, new Vector3(0.1f, 0.06f, -0.75f));
        foreach (var x in new[] { -0.35f, 0.1f, 0.55f })
            Sapling(root, new Vector3(x, 0.1f, -0.75f), 0.35f);
        for (int i = 0; i < 3; i++)
            Cyl(root, 0.08f, 0.08f, 0.9f, Wood, new Vector3(0.88f, 0.1f + i * 0.15f, 0.25f), new Vector3(90, 0, 0), 6);
        return root;
    }

    /// <summary>A small conifer sapling of height <paramref name="h"/> at <paramref name="pos"/> (also used by SaplingView).</summary>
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
        using var prof = ModularSandbox.Game.Profiler.Scope("fields"); // 0.15 profiler
        if (Spinning) RotateObjectLocal(Vector3.Back, (float)delta * Speed);
    }
}

/// <summary>
/// Draws the saplings of all foresters (Building.Food.Saplings) at their world positions, growing with
/// their stage. Child of the BuildingView; follows the building store and the floating origin.
/// </summary>
public partial class SaplingView : Node3D
{
    readonly WorldView _view;
    readonly BuildingStore _store;
    readonly Dictionary<long, Node3D> _byForester = new();
    long _originX = long.MinValue, _originZ = long.MinValue;

    public SaplingView(WorldView view, BuildingStore store)
    {
        _view = view;
        _store = store;
        Name = "Saplings";
    }

    public SaplingView() { }

    /// <summary>Saplings drawn (tests).</summary>
    public int Count { get; private set; }

    public override void _Ready()
    {
        if (_store == null) return;
        _store.Added += Show;
        _store.Changed += Show;
        _store.Removed += Hide;
        foreach (var b in _store.All) Show(b);
    }

    public override void _ExitTree()
    {
        if (_store == null) return;
        _store.Added -= Show;
        _store.Changed -= Show;
        _store.Removed -= Hide;
    }

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("fields"); // 0.15 profiler
        if (_view == null || (_view.OriginX == _originX && _view.OriginZ == _originZ)) return;
        _originX = _view.OriginX;
        _originZ = _view.OriginZ;
        foreach (var b in _store.All)
            if (b.Def == FoodRules.Forester) Show(b);
    }

    void Hide(Building b)
    {
        if (!_byForester.Remove(b.Id, out var node)) return;
        Count -= node.GetChildCount();
        node.QueueFree();
    }

    void Show(Building b)
    {
        if (b?.Def != FoodRules.Forester || _view?.Generator == null) return;
        Hide(b);
        var list = b.Food?.Saplings;
        if (list == null || list.Count == 0) return;
        var node = new Node3D { Name = $"Forester{b.Id}" };
        foreach (var s in list)
        {
            var one = new Node3D();
            float ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, s.X, s.Z), 0f);
            one.Position = new Vector3((float)(s.X - _view.OriginX), ground, (float)(s.Z - _view.OriginZ));
            float h = 0.35f + s.Stage * 0.45f;
            FoodModels.Sapling(one, Vector3.Zero, h);
            node.AddChild(one);
        }
        AddChild(node);
        _byForester[b.Id] = node;
        Count += list.Count;
    }
}
