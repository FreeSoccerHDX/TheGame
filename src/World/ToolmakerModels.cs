using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 3D model of the Werkzeugmacher (0.15 toolmaking, ToolMakingRules.Toolmaker, 2×2): an open lean-to shed on
// four posts with a plank roof, a stone-topped work bench with a hammer and a half-made axe head, a chopping
// block with a hatchet, a rack of finished tools on the back wall and a small stone heap. Same conventions as
// BuildingModels: origin at the footprint centre on the ground, front towards −Z. Hooked into BuildingModels.Create.
// 0.39: the toolmaker works inside: plank walls with a door in the front wall under the roof, a window that is lit while
// he works; the chopping block, logs and stones lie in front of the wall beside the door.
public static class ToolmakerModels
{
    static StandardMaterial3D _wood, _woodDark, _woodLight, _stone, _stoneLight, _roof, _dark, _lit;

    const string WindowName = "WorkWindow";

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.74f, 0.57f, 0.36f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.50f, 0.49f, 0.46f));
    static StandardMaterial3D StoneLight => Mat(ref _stoneLight, new Color(0.68f, 0.66f, 0.61f));
    static StandardMaterial3D Roof => Mat(ref _roof, new Color(0.42f, 0.30f, 0.19f));

    /// <summary>Model of the Werkzeugmacher, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is ToolMakingRules.Toolmaker or "toolmaker" ? Toolmaker() : null;

    static StandardMaterial3D Dark => Mat(ref _dark, new Color(0.1f, 0.08f, 0.07f), 1f);
    static StandardMaterial3D Lit => _lit ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.78f, 0.4f), EmissionEnabled = true, Emission = new Color(1f, 0.68f, 0.3f), EmissionEnergyMultiplier = 1.4f,
    };

    /// <summary>0.39: the window is lit while the toolmaker works inside.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (b?.Def != ToolMakingRules.Toolmaker || model?.GetNodeOrNull<MeshInstance3D>(WindowName) is not { } window) return;
        window.MaterialOverride = b.Food?.Working == true ? Lit : Dark;
    }

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Cyl(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 10)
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

    /// <summary>A tool hanging on the rack: handle and head (axe or pickaxe or rake).</summary>
    static void RackTool(Node3D root, float x, int kind)
    {
        const float z = 0.78f;
        Box(root, new Vector3(0.05f, 0.85f, 0.05f), WoodLight, new Vector3(x, 1.25f, z));
        switch (kind)
        {
            case 0: Box(root, new Vector3(0.2f, 0.14f, 0.06f), Stone, new Vector3(x + 0.08f, 1.6f, z)); break; // axe
            case 1: Box(root, new Vector3(0.36f, 0.07f, 0.07f), Stone, new Vector3(x, 1.63f, z), new Vector3(0, 0, 8)); break; // pickaxe
            default: // rake
                Box(root, new Vector3(0.32f, 0.05f, 0.065f), WoodDark, new Vector3(x, 1.66f, z)); // 0.32: thicker than the handle (flush faces flickered)
                for (int i = 0; i < 4; i++) Box(root, new Vector3(0.025f, 0.1f, 0.025f), StoneLight, new Vector3(x - 0.12f + i * 0.08f, 1.6f, z - 0.03f));
                break;
        }
    }

    static Node3D Toolmaker()
    {
        var root = new Node3D();
        // Packed earth floor and the four posts of the lean-to (higher at the back).
        Box(root, new Vector3(1.9f, 0.09f, 1.9f), WoodDark, new Vector3(0, 0.045f, 0)); // 0.40: 9 cm, clear of the contact shadow on the ground
        foreach (float x in new[] { -0.88f, 0.88f })
        {
            Box(root, new Vector3(0.12f, 1.9f, 0.12f), Wood, new Vector3(x, 0.95f, -0.85f));
            Box(root, new Vector3(0.12f, 2.35f, 0.12f), Wood, new Vector3(x, 1.18f, 0.85f));
        }
        // Back wall of planks and the sloping plank roof.
        Box(root, new Vector3(1.76f, 1.7f, 0.06f), WoodLight, new Vector3(0, 1.0f, 0.86f));
        for (int i = 0; i < 4; i++) Box(root, new Vector3(1.76f, 0.03f, 0.07f), WoodDark, new Vector3(0, 0.35f + i * 0.42f, 0.82f));
        Box(root, new Vector3(2.15f, 0.08f, 2.2f), Roof, new Vector3(0, 2.2f, 0), new Vector3(-13, 0, 0));
        Box(root, new Vector3(2.19f, 0.06f, 0.08f), WoodDark, new Vector3(0, 1.97f, -1.07f)); // 0.40: 2 cm beyond the roof's sides
        // 0.39: side walls and the front wall with the door (half open) and a window; the roof reaches over the yard in front.
        const float front = -0.22f;
        foreach (float x in new[] { -0.88f, 0.88f }) Box(root, new Vector3(0.06f, 1.95f, 1.06f), WoodLight, new Vector3(x, 1.0f, 0.3f));
        Box(root, new Vector3(0.52f, 1.95f, 0.06f), WoodLight, new Vector3(-0.59f, 1.0f, front));
        Box(root, new Vector3(0.52f, 1.95f, 0.06f), WoodLight, new Vector3(0.59f, 1.0f, front));
        Box(root, new Vector3(0.68f, 0.6f, 0.06f), WoodLight, new Vector3(0, 1.67f, front));
        foreach (float x in new[] { -0.35f, 0.35f }) Box(root, new Vector3(0.08f, 1.4f, 0.1f), WoodDark, new Vector3(x, 0.7f, front - 0.03f));
        Box(root, new Vector3(0.82f, 0.09f, 0.12f), WoodDark, new Vector3(0, 1.4f, front - 0.02f));
        var door = new Node3D { Name = "Door", Position = new Vector3(0.31f, 0, front - 0.05f), RotationDegrees = new Vector3(0, -60, 0) };
        root.AddChild(door);
        Box(door, new Vector3(0.6f, 1.28f, 0.04f), Wood, new Vector3(-0.31f, 0.7f, 0));
        foreach (float y in new[] { 0.3f, 1.1f }) Box(door, new Vector3(0.56f, 0.07f, 0.03f), WoodDark, new Vector3(-0.31f, y, -0.03f));
        Box(root, new Vector3(0.3f, 0.28f, 0.03f), Dark, new Vector3(-0.63f, 1.2f, front - 0.04f)).Name = WindowName;
        Box(root, new Vector3(0.36f, 0.05f, 0.05f), WoodDark, new Vector3(-0.63f, 1.04f, front - 0.05f));
        Box(root, new Vector3(0.36f, 0.05f, 0.05f), WoodDark, new Vector3(-0.63f, 1.36f, front - 0.05f));
        // A sign with an axe over the door.
        Box(root, new Vector3(0.5f, 0.28f, 0.03f), WoodDark, new Vector3(0, 1.66f, front - 0.06f));
        Box(root, new Vector3(0.32f, 0.04f, 0.02f), WoodLight, new Vector3(0, 1.66f, front - 0.085f), new Vector3(0, 0, 25));
        Box(root, new Vector3(0.1f, 0.15f, 0.025f), StoneLight, new Vector3(0.11f, 1.72f, front - 0.09f), new Vector3(0, 0, 25));
        // Rack with finished tools (axe, pickaxe, rake) on the back wall.
        Box(root, new Vector3(1.4f, 0.06f, 0.08f), WoodDark, new Vector3(0, 1.72f, 0.8f));
        RackTool(root, -0.5f, 0);
        RackTool(root, 0f, 1);
        RackTool(root, 0.5f, 2);
        // Work bench with a stone slab, a hammer and a half-made axe head.
        foreach (float x in new[] { -0.6f, 0.1f })
        foreach (float z in new[] { 0.15f, 0.5f })
            Box(root, new Vector3(0.08f, 0.62f, 0.08f), WoodDark, new Vector3(x, 0.31f, z));
        Box(root, new Vector3(0.9f, 0.08f, 0.5f), Wood, new Vector3(-0.25f, 0.66f, 0.33f));
        Box(root, new Vector3(0.4f, 0.06f, 0.32f), StoneLight, new Vector3(-0.35f, 0.73f, 0.32f));
        Box(root, new Vector3(0.04f, 0.04f, 0.3f), WoodLight, new Vector3(0.05f, 0.72f, 0.28f), new Vector3(0, 25, 0));
        Box(root, new Vector3(0.1f, 0.07f, 0.07f), Stone, new Vector3(0.1f, 0.73f, 0.15f), new Vector3(0, 25, 0));
        Box(root, new Vector3(0.16f, 0.05f, 0.1f), Stone, new Vector3(-0.38f, 0.79f, 0.3f));
        // Chopping block with a hatchet stuck in it (front right).
        Cyl(root, 0.2f, 0.22f, 0.45f, WoodLight, new Vector3(0.62f, 0.225f, -0.6f));
        Box(root, new Vector3(0.04f, 0.04f, 0.36f), Wood, new Vector3(0.62f, 0.55f, -0.7f), new Vector3(-35, 0, 0));
        Box(root, new Vector3(0.14f, 0.09f, 0.04f), Stone, new Vector3(0.62f, 0.46f, -0.58f), new Vector3(-35, 0, 0));
        // A small heap of stones and two logs (front left).
        foreach (var (x, z, r) in new[] { (-0.66f, -0.72f, 0.13f), (-0.48f, -0.78f, 0.1f), (-0.5f, -0.62f, 0.09f) })
            root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = r, Height = r * 1.4f, RadialSegments = 6, Rings = 3 }, MaterialOverride = Stone, Position = new Vector3(x, r * 0.55f, z) });
        Cyl(root, 0.08f, 0.08f, 0.5f, Wood, new Vector3(-0.64f, 0.1f, -0.4f), new Vector3(0, 0, 90), 8);
        Cyl(root, 0.07f, 0.07f, 0.46f, WoodLight, new Vector3(-0.65f, 0.24f, -0.4f), new Vector3(0, 0, 90), 8);
        return root;
    }
}
