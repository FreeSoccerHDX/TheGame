using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.34 weapons (agent D): 3D models of the Waffenwerkbank (2×1: heavy bench with anvil, vice and a rack with a sword and a
// bow) and the Waffenschmiede (a low closed workshop with a stone forge, its chimney rising through the roof).
// The forge fire glows while the smith works (Refresh, from UpgradeDecor.Refresh like the sawmill blade). Same
// conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z.
public static class WeaponModels
{
    public const string FireName = "ForgeFire";

    static StandardMaterial3D _wood, _woodDark, _stone, _stoneDark, _iron, _steel, _brass, _leather, _ember, _emberOff;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.52f, 0.51f, 0.48f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.36f, 0.35f, 0.33f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.22f, 0.22f, 0.24f), 0.5f, 0.6f);
    static StandardMaterial3D Steel => Mat(ref _steel, new Color(0.74f, 0.77f, 0.82f), 0.3f, 0.8f);
    static StandardMaterial3D Brass => Mat(ref _brass, new Color(0.72f, 0.56f, 0.24f), 0.4f, 0.6f);
    static StandardMaterial3D Leather => Mat(ref _leather, new Color(0.35f, 0.23f, 0.13f));
    static StandardMaterial3D Ember => _ember ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.45f, 0.1f), EmissionEnabled = true, Emission = new Color(1f, 0.42f, 0.08f), EmissionEnergyMultiplier = 2.5f,
    };
    static StandardMaterial3D EmberOff => Mat(ref _emberOff, new Color(0.16f, 0.12f, 0.1f), 1f);

    /// <summary>0.52.1: the forge without fire, for the models of Look48.WeaponSmithLevels.</summary>
    internal static Material ColdFire => EmberOff;

    /// <summary>Model of the Waffenwerkbank or the Waffenschmiede, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        WeaponRules.Bench or "weapon_bench" => Look48.WeaponBench(),
        WeaponRules.Smith or "weapon_smith" => Smith(),
        _ => null,
    };

    /// <summary>The forge glows while the smith works.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (b?.Def != WeaponRules.Smith || model?.GetNodeOrNull<MeshInstance3D>(FireName) is not { } fire) return;
        bool on = b.Food?.Working == true;
        fire.MaterialOverride = on ? Ember : EmberOff;
        if (model.GetNodeOrNull<OmniLight3D>("ForgeLight") is { } light) light.Visible = on;
    }

    /// <summary>True while the forge of a building node glows (tests).</summary>
    public static bool FireOn(Node3D buildingNode) =>
        buildingNode?.GetNodeOrNull<Node3D>("Model")?.GetNodeOrNull<MeshInstance3D>(FireName)?.MaterialOverride == _ember && _ember != null;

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

    /// <summary>An anvil with its horn towards +X at height y.</summary>
    static void Anvil(Node3D root, Vector3 at, float scale)
    {
        Box(root, new Vector3(0.42f, 0.1f, 0.18f) * scale, Iron, at + new Vector3(0, 0.05f, 0) * scale);
        Box(root, new Vector3(0.2f, 0.12f, 0.12f) * scale, Iron, at + new Vector3(0, -0.06f, 0) * scale);
        Box(root, new Vector3(0.3f, 0.05f, 0.2f) * scale, Iron, at + new Vector3(0, -0.14f, 0) * scale);
        Cyl(root, 0.0f, 0.05f * scale, 0.16f * scale, Iron, at + new Vector3(0.28f, 0.06f, 0) * scale, new Vector3(0, 0, 90), 6);
    }

    /// <summary>A sword lying or hanging: blade along +X from its grip.</summary>
    static void Sword(Node3D root, Vector3 at, Vector3 rotDeg)
    {
        var s = new Node3D { Position = at, RotationDegrees = rotDeg };
        root.AddChild(s);
        Box(s, new Vector3(0.12f, 0.035f, 0.035f), Leather, new Vector3(-0.06f, 0, 0));
        Box(s, new Vector3(0.03f, 0.03f, 0.16f), Brass, new Vector3(0.01f, 0, 0));
        Box(s, new Vector3(0.6f, 0.012f, 0.05f), Steel, new Vector3(0.32f, 0, 0));
    }

    /// <summary>
    /// Drawn for 3×3 cells (BuildingModels.FitToFootprint scales it to the 5×5 footprint). A low closed workshop: plank
    /// walls on a stone footing, a gable roof with its ridge along X, and only the forge's chimney rises above it.
    /// </summary>
    static Node3D Smith()
    {
        const float half = 1.36f;
        var root = Look48.SmithHall(); // 0.48
        // The door stands half open: the glow of the forge shows through it.
        var door = new Node3D { Name = "Door", Position = new Vector3(0.41f, 0, -half - 0.06f), RotationDegrees = new Vector3(0, -60, 0) };
        root.AddChild(door);
        Box(door, new Vector3(0.78f, 1.06f, 0.05f), Wood, new Vector3(-0.4f, 0.62f, 0));
        foreach (float y in new[] { 0.28f, 0.95f }) Box(door, new Vector3(0.76f, 0.07f, 0.04f), Iron, new Vector3(-0.4f, y, -0.04f));
        Box(root, new Vector3(0.95f, 0.07f, 0.3f), Stone, new Vector3(0, 0.035f, -1.62f)); // step
        // Forge: stone block with a glowing hearth; its hood narrows to the chimney through the roof.
        Box(root, new Vector3(1.1f, 0.62f, 0.85f), Stone, new Vector3(0.6f, 0.36f, 0.82f));
        var fire = Box(root, new Vector3(0.7f, 0.08f, 0.5f), EmberOff, new Vector3(0.6f, 0.68f, 0.76f));
        fire.Name = FireName;
        Cyl(root, 0.34f, 0.68f, 0.4f, StoneDark, new Vector3(0.6f, 1.2f, 0.86f), new Vector3(0, 45, 0), 4);
        root.AddChild(new OmniLight3D { Name = "ForgeLight", Position = new Vector3(0.5f, 0.95f, 0.45f), LightColor = new Color(1f, 0.55f, 0.2f), OmniRange = 4f, LightEnergy = 1.4f, Visible = false });
        // What the open door shows: anvil on a log with a sword, iron bars, coal.
        Cyl(root, 0.2f, 0.22f, 0.36f, WoodDark, new Vector3(-0.3f, 0.24f, -0.35f));
        Anvil(root, new Vector3(-0.3f, 0.6f, -0.35f), 1.15f);
        Sword(root, new Vector3(-0.5f, 0.74f, -0.37f), new Vector3(0, 10, 0));
        for (int i = 0; i < 3; i++) Box(root, new Vector3(0.3f, 0.07f, 0.1f), Iron, new Vector3(0.9f, 0.13f + 0.07f * i, -0.75f + (i % 2) * 0.05f));
        Cyl(root, 0.05f, 0.35f, 0.25f, EmberOff, new Vector3(0.95f, 0.2f, -0.3f), null, 7);
        return root;
    }
}
