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

    static StandardMaterial3D _wood, _woodDark, _stone, _stoneDark, _iron, _steel, _brass, _roof, _leather, _ember, _emberOff;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.52f, 0.51f, 0.48f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.36f, 0.35f, 0.33f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.22f, 0.22f, 0.24f), 0.5f, 0.6f);
    static StandardMaterial3D Steel => Mat(ref _steel, new Color(0.74f, 0.77f, 0.82f), 0.3f, 0.8f);
    static StandardMaterial3D Brass => Mat(ref _brass, new Color(0.72f, 0.56f, 0.24f), 0.4f, 0.6f);
    static StandardMaterial3D Roof => Mat(ref _roof, new Color(0.40f, 0.28f, 0.18f));
    static StandardMaterial3D Leather => Mat(ref _leather, new Color(0.35f, 0.23f, 0.13f));
    static StandardMaterial3D Ember => _ember ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.45f, 0.1f), EmissionEnabled = true, Emission = new Color(1f, 0.42f, 0.08f), EmissionEnergyMultiplier = 2.5f,
    };
    static StandardMaterial3D EmberOff => Mat(ref _emberOff, new Color(0.16f, 0.12f, 0.1f), 1f);

    /// <summary>Model of the Waffenwerkbank or the Waffenschmiede, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        WeaponRules.Bench or "weapon_bench" => Bench(),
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

    /// <summary>An upright bow (stave segments and a string).</summary>
    static void Bow(Node3D root, Vector3 at)
    {
        const int n = 6;
        for (int k = 0; k < n; k++)
        {
            float t = (k + 0.5f) / n;
            float y = 0.45f - 0.9f * t;
            float z = -0.12f * Mathf.Sin(Mathf.Pi * t);
            float tilt = Mathf.RadToDeg(Mathf.Atan2(-0.12f * Mathf.Pi * Mathf.Cos(Mathf.Pi * t), 0.9f));
            Box(root, new Vector3(0.03f, 0.17f, 0.03f), Wood, at + new Vector3(0, y, z), new Vector3(tilt, 0, 0));
        }
        Box(root, new Vector3(0.008f, 0.9f, 0.008f), Mat(ref _brass, new Color(0.72f, 0.56f, 0.24f)), at);
    }

    static Node3D Bench()
    {
        var root = new Node3D();
        // Bench: thick top, four legs, a lower shelf.
        Box(root, new Vector3(1.9f, 0.1f, 0.8f), Wood, new Vector3(0, 0.78f, 0));
        foreach (float x in new[] { -0.85f, 0.85f })
        foreach (float z in new[] { -0.32f, 0.32f })
            Box(root, new Vector3(0.1f, 0.74f, 0.1f), WoodDark, new Vector3(x, 0.37f, z));
        Box(root, new Vector3(1.7f, 0.05f, 0.6f), WoodDark, new Vector3(0, 0.22f, 0));
        Anvil(root, new Vector3(-0.35f, 0.98f, -0.05f), 1f);
        // Vice at the right end.
        Box(root, new Vector3(0.16f, 0.16f, 0.2f), Iron, new Vector3(0.75f, 0.91f, -0.25f));
        Cyl(root, 0.015f, 0.015f, 0.3f, Iron, new Vector3(0.75f, 0.91f, -0.42f), new Vector3(90, 0, 0), 6);
        // Rack at the back with a sword and a bow; arrows in a pot.
        Box(root, new Vector3(0.06f, 0.9f, 0.06f), WoodDark, new Vector3(-0.85f, 1.25f, 0.36f));
        Box(root, new Vector3(0.06f, 0.9f, 0.06f), WoodDark, new Vector3(0.85f, 1.25f, 0.36f));
        Box(root, new Vector3(1.8f, 0.06f, 0.06f), WoodDark, new Vector3(0, 1.66f, 0.36f));
        Sword(root, new Vector3(-0.45f, 1.55f, 0.32f), new Vector3(0, 0, -70));
        Bow(root, new Vector3(0.35f, 1.2f, 0.34f));
        Cyl(root, 0.08f, 0.07f, 0.2f, Leather, new Vector3(0.55f, 0.93f, 0.2f));
        for (int i = 0; i < 4; i++) Cyl(root, 0.008f, 0.008f, 0.4f, Wood, new Vector3(0.52f + 0.02f * i, 1.1f, 0.18f + 0.015f * i), new Vector3(4 * i - 6, 0, 3), 4);
        return root;
    }

    /// <summary>
    /// Drawn for 3×3 cells (BuildingModels.FitToFootprint scales it to the 5×5 footprint). A low closed workshop: plank
    /// walls on a stone footing, a gable roof with its ridge along X, and only the forge's chimney rises above it.
    /// </summary>
    static Node3D Smith()
    {
        const float wall = 1.45f, rise = 0.62f, half = 1.36f;
        var root = new Node3D();
        Box(root, new Vector3(3f, 0.08f, 3f), StoneDark, new Vector3(0, 0.04f, 0));
        foreach (float x in new[] { -half, half })
        foreach (float z in new[] { -half, half })
            Box(root, new Vector3(0.15f, wall, 0.15f), WoodDark, new Vector3(x, wall / 2, z));
        // Walls: a stone course at the bottom, planks above; the front (−Z) leaves the door open.
        void Wall(Vector3 size, Vector3 at)
        {
            bool side = size.X < size.Z;
            Box(root, new Vector3(size.X + 0.04f, 0.34f, size.Z + (side ? 0f : 0.04f)), Stone, new Vector3(at.X, 0.25f, at.Z));
            Box(root, new Vector3(size.X, wall - 0.4f, size.Z), Wood, new Vector3(at.X, 0.4f + (wall - 0.4f) / 2, at.Z));
        }
        Wall(new Vector3(2.6f, 0, 0.08f), new Vector3(0, 0, half));
        Wall(new Vector3(0.08f, 0, 2.6f), new Vector3(-half, 0, 0));
        Wall(new Vector3(0.08f, 0, 2.6f), new Vector3(half, 0, 0));
        Wall(new Vector3(0.88f, 0, 0.08f), new Vector3(-0.88f, 0, -half));
        Wall(new Vector3(0.88f, 0, 0.08f), new Vector3(0.88f, 0, -half));
        Box(root, new Vector3(0.9f, wall - 1.17f, 0.08f), Wood, new Vector3(0, (wall + 1.17f) / 2, -half));
        Box(root, new Vector3(0.09f, 1.18f, 0.13f), WoodDark, new Vector3(-0.46f, 0.59f, -half - 0.02f));
        Box(root, new Vector3(0.09f, 1.18f, 0.13f), WoodDark, new Vector3(0.46f, 0.59f, -half - 0.02f));
        Box(root, new Vector3(1.06f, 0.09f, 0.15f), WoodDark, new Vector3(0, 1.2f, -half - 0.02f));
        // The door stands half open: the glow of the forge shows through it.
        var door = new Node3D { Name = "Door", Position = new Vector3(0.41f, 0, -half - 0.06f), RotationDegrees = new Vector3(0, -60, 0) };
        root.AddChild(door);
        Box(door, new Vector3(0.78f, 1.06f, 0.05f), Wood, new Vector3(-0.4f, 0.62f, 0));
        foreach (float y in new[] { 0.28f, 0.95f }) Box(door, new Vector3(0.76f, 0.07f, 0.04f), Iron, new Vector3(-0.4f, y, -0.04f));
        Box(root, new Vector3(0.95f, 0.07f, 0.3f), Stone, new Vector3(0, 0.035f, -1.62f)); // step
        // Closed gable roof: a solid prism on the walls, so neither the gables nor the eaves show a gap.
        const float roofDepth = 3.3f, roofWidth = 3.1f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(roofDepth - 0.14f, rise - 0.03f, roofWidth - 0.16f) }, MaterialOverride = Wood,
            Position = new Vector3(0, wall + (rise - 0.03f) / 2, 0), RotationDegrees = new Vector3(0, 90, 0),
        });
        float slope = Mathf.RadToDeg(Mathf.Atan2(rise, roofDepth / 2)), run = Mathf.Sqrt(rise * rise + roofDepth * roofDepth / 4) + 0.04f;
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, new Vector3(roofWidth + 0.1f, 0.07f, run), Roof, new Vector3(0, wall + rise / 2 + 0.02f, s * roofDepth / 4), new Vector3(s * slope, 0, 0));
            for (int i = 0; i < 6; i++) // plank ribs
                Box(root, new Vector3(0.04f, 0.03f, run), WoodDark, new Vector3(-1.4f + i * 0.56f, wall + rise / 2 + 0.07f, s * roofDepth / 4), new Vector3(s * slope, 0, 0));
        }
        Box(root, new Vector3(roofWidth + 0.16f, 0.09f, 0.16f), WoodDark, new Vector3(0, wall + rise + 0.06f, 0));
        // A sign over the door with an anvil on it, hanging from the eaves.
        Box(root, new Vector3(0.62f, 0.26f, 0.04f), WoodDark, new Vector3(-0.98f, 1.02f, -half - 0.08f));
        Box(root, new Vector3(0.3f, 0.07f, 0.02f), Iron, new Vector3(-0.98f, 1.07f, -half - 0.11f));
        Box(root, new Vector3(0.12f, 0.1f, 0.02f), Iron, new Vector3(-0.98f, 0.98f, -half - 0.11f));
        // Forge: stone block with a glowing hearth; its hood narrows to the chimney through the roof.
        Box(root, new Vector3(1.1f, 0.62f, 0.85f), Stone, new Vector3(0.6f, 0.36f, 0.82f));
        var fire = Box(root, new Vector3(0.7f, 0.08f, 0.5f), EmberOff, new Vector3(0.6f, 0.68f, 0.76f));
        fire.Name = FireName;
        Cyl(root, 0.34f, 0.68f, 0.4f, StoneDark, new Vector3(0.6f, 1.2f, 0.86f), new Vector3(0, 45, 0), 4);
        Box(root, new Vector3(0.52f, 1.45f, 0.52f), Stone, new Vector3(0.6f, 2.05f, 0.86f));
        Box(root, new Vector3(0.64f, 0.12f, 0.64f), StoneDark, new Vector3(0.6f, 2.78f, 0.86f));
        Box(root, new Vector3(0.34f, 0.02f, 0.34f), EmberOff, new Vector3(0.6f, 2.85f, 0.86f)); // the dark flue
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
