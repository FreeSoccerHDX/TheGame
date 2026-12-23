using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 3D model of the sawmill (0.15, src/Game/Sawmill.cs): an open timber shed (3×3) with a gable roof, a long saw
// bench with a log on it and a big circular blade that turns while the sawyers work (Building.Food.Working), a log
// pile at the side and a stack of fresh planks at the front. Same conventions as BuildingModels: origin at the
// footprint centre on the ground, front towards −Z. Hooked into BuildingModels.Create; the blade follows the
// building through UpgradeDecor.Refresh (BuildingView).
public static class SawmillModels
{
    const string BladeName = "Blade";

    static StandardMaterial3D _wood, _woodDark, _woodLight, _iron, _blade, _bark, _cut;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.31f, 0.20f, 0.11f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.80f, 0.64f, 0.42f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.25f, 0.25f, 0.27f), 0.55f, 0.6f);
    static StandardMaterial3D BladeMat => Mat(ref _blade, new Color(0.72f, 0.74f, 0.78f), 0.3f, 0.8f);
    static StandardMaterial3D Bark => Mat(ref _bark, new Color(0.30f, 0.20f, 0.13f));
    static StandardMaterial3D Cut => Mat(ref _cut, new Color(0.84f, 0.68f, 0.45f));

    /// <summary>Model of the sawmill id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) =>
        id == SawmillRules.Sawmill || id == "sawmill" ? Sawmill() : null;

    /// <summary>The blade turns while the sawmill works.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (b?.Def == SawmillRules.Sawmill && model?.GetNodeOrNull<FoodSpinner>(BladeName) is { } blade) blade.Spinning = b.Food?.Working == true;
    }

    /// <summary>The blade of a sawmill model turns (tests).</summary>
    public static bool BladeSpinning(Node3D buildingNode) =>
        buildingNode?.GetNodeOrNull<Node3D>("Model")?.GetNodeOrNull<FoodSpinner>(BladeName)?.Spinning == true;

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Cyl(Node3D parent, float radius, float length, Material mat, Vector3 pos, Vector3 rotDeg, int sides = 8)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = length, RadialSegments = sides, Rings = 1 },
            MaterialOverride = mat,
            Position = pos,
            RotationDegrees = rotDeg,
        };
        parent.AddChild(mi);
        return mi;
    }

    static Node3D Sawmill()
    {
        var root = Look48.SawHall(); // 0.48
        // The saw bench along Z with a log on its rollers and the big blade.
        const float benchY = 0.85f;
        Box(root, new Vector3(0.7f, 0.1f, 2.3f), Wood, new Vector3(-0.2f, benchY, 0.05f));
        foreach (float z in new[] { -0.95f, 0f, 0.95f })
        foreach (float x in new[] { -0.47f, 0.07f })
            Box(root, new Vector3(0.1f, benchY - 0.2f, 0.1f), WoodDark, new Vector3(x, 0.2f + (benchY - 0.2f) / 2, z));
        for (int i = 0; i < 4; i++)
            Cyl(root, 0.045f, 0.62f, Iron, new Vector3(-0.2f, benchY + 0.07f, -0.85f + i * 0.55f), new Vector3(0, 0, 90));
        Cyl(root, 0.2f, 1.5f, Bark, new Vector3(-0.2f, benchY + 0.3f, 0.45f), new Vector3(90, 0, 0), 9);
        Cyl(root, 0.18f, 0.01f, Cut, new Vector3(-0.2f, benchY + 0.3f, -0.31f), new Vector3(90, 0, 0), 9);
        // Blade housing and the blade (turns about X while working).
        Box(root, new Vector3(0.12f, 0.35f, 0.7f), Iron, new Vector3(-0.2f, benchY - 0.12f, -0.55f));
        var blade = new FoodSpinner { Name = BladeName, Position = new Vector3(-0.2f, benchY + 0.12f, -0.55f), RotationDegrees = new Vector3(0, 90, 0), Speed = 9f };
        root.AddChild(blade);
        Cyl(blade, 0.42f, 0.025f, BladeMat, Vector3.Zero, new Vector3(90, 0, 0), 16);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8;
            Box(blade, new Vector3(0.07f, 0.07f, 0.04f), Iron, new Vector3(Mathf.Cos(a) * 0.42f, Mathf.Sin(a) * 0.42f, 0), new Vector3(0, 0, Mathf.RadToDeg(a) + 45));
        }
        Cyl(blade, 0.07f, 0.06f, Iron, Vector3.Zero, new Vector3(90, 0, 0), 8);
        // Logs piled at the right side (+X), cut ends towards the front.
        for (int row = 0; row < 3; row++)
            for (int i = 0; i < 3 - row; i++)
            {
                var pos = new Vector3(0.75f + i * 0.3f + row * 0.15f, 0.34f + row * 0.26f, 0.2f);
                Cyl(root, 0.14f, 1.6f, Bark, pos, new Vector3(90, 0, 0), 8);
                Cyl(root, 0.125f, 0.01f, Cut, pos + new Vector3(0, 0, -0.805f), new Vector3(90, 0, 0), 8);
            }
        // A stack of fresh planks at the front left and sawdust under the blade.
        for (int i = 0; i < 5; i++)
            Box(root, new Vector3(0.36f, 0.05f, 1.2f), i % 2 == 0 ? Cut : WoodLight, new Vector3(-1.0f, 0.24f + i * 0.055f, -0.55f), new Vector3(0, i * 2 - 4, 0));
        Box(root, new Vector3(0.6f, 0.04f, 0.5f), WoodLight, new Vector3(-0.2f, 0.22f, -0.6f), new Vector3(0, 15, 0));
        return root;
    }
}
