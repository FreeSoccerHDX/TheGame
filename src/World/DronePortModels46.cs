using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.46: the Drohnenhafen (building.drone_port, 7×6): a stone deck with round landing pads, behind it a brick hall under a
/// copper barrel roof and a brass control tower with a glowing dome. Two more pads and a bigger aerial per upgrade level
/// ("Level2", "Level3", UpgradeDecor.Refresh). Origin at the footprint centre on the ground, front towards −Z; the pads lie
/// where DroneRules.PadLocal says.
/// </summary>
public static class DronePortModels46
{
    const string Level2Name = "Level2", Level3Name = "Level3";

    static StandardMaterial3D _stone, _plank, _brick, _iron, _brass, _copper, _dark, _pad, _glow;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.85f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.50f, 0.49f, 0.46f));
    static StandardMaterial3D Plank => Mat(ref _plank, new Color(0.46f, 0.33f, 0.21f));
    static StandardMaterial3D Brick => Mat(ref _brick, new Color(0.52f, 0.26f, 0.19f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.25f, 0.26f, 0.29f), 0.5f, 0.6f);
    static StandardMaterial3D Brass => Mat(ref _brass, new Color(0.80f, 0.61f, 0.26f), 0.35f, 0.75f);
    static StandardMaterial3D Copper => Mat(ref _copper, new Color(0.68f, 0.38f, 0.23f), 0.45f, 0.7f);
    static StandardMaterial3D Dark => Mat(ref _dark, new Color(0.12f, 0.12f, 0.13f), 0.7f);
    static StandardMaterial3D Pad => Mat(ref _pad, new Color(0.36f, 0.37f, 0.40f), 0.6f, 0.4f);
    static StandardMaterial3D Glow => _glow ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.55f, 0.95f, 1f), EmissionEnabled = true, Emission = new Color(0.30f, 0.85f, 1f), EmissionEnergyMultiplier = 1.8f,
    };

    public static Node3D Create(string id, BuildingDef def) => id is DroneRules.Port or "drone_port" ? Port() : null;

    /// <summary>Shows the parts of the upgrade levels.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (model == null || b?.Def != DroneRules.Port) return;
        int tier = b.Construction == null ? UpgradeRules.Tier(b) : 0;
        if (model.GetNodeOrNull<Node3D>(Level2Name) is { } two) two.Visible = tier >= 1;
        if (model.GetNodeOrNull<Node3D>(Level3Name) is { } three) three.Visible = tier >= 2;
    }

    static void Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
        parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos, RotationDegrees = rotDeg ?? Vector3.Zero });

    static void Box(Node3D parent, float x, float y, float z, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
        Add(parent, new BoxMesh { Size = new Vector3(x, y, z) }, mat, pos, rotDeg);

    static void Cyl(Node3D parent, float radius, float length, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 16, float top = -1) =>
        Add(parent, new CylinderMesh { TopRadius = top < 0 ? radius : top, BottomRadius = radius, Height = length, RadialSegments = sides, Rings = 1 }, mat, pos, rotDeg);

    static void Ring(Node3D parent, float inner, float outer, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
        Add(parent, new TorusMesh { InnerRadius = inner, OuterRadius = outer, Rings = 20, RingSegments = 8 }, mat, pos, rotDeg);

    /// <summary>Landing pads of the drones from..to-1.</summary>
    static void Pads(Node3D parent, int from, int to)
    {
        for (int i = from; i < to; i++)
        {
            var (x, z) = DroneRules.PadLocal(i);
            Cyl(parent, 0.66f, 0.2f, Brass, new Vector3(x, 0.42f, z), null, 20);
            Cyl(parent, 0.58f, 0.28f, Pad, new Vector3(x, 0.46f, z), null, 20); // its top carries the skids (DroneRules.PadHeight)
            Ring(parent, 0.40f, 0.46f, Glow, new Vector3(x, 0.6f, z));
        }
    }

    static Node3D Level(Node3D root, string name)
    {
        var n = new Node3D { Name = name, Visible = false };
        root.AddChild(n);
        return n;
    }

    static Node3D Port()
    {
        var root = new Node3D();
        Box(root, 6.8f, 0.26f, 5.8f, Stone, new Vector3(0f, 0.13f, 0f));
        Box(root, 6.5f, 0.1f, 3.3f, Plank, new Vector3(0f, 0.31f, -1.12f)); // deck
        foreach (float x in new[] { -3.2f, 3.2f }) Box(root, 0.14f, 0.2f, 3.4f, Iron, new Vector3(x, 0.35f, -1.12f));
        Box(root, 6.54f, 0.2f, 0.14f, Iron, new Vector3(0f, 0.35f, -2.8f));
        Pads(root, 0, DroneRules.BaseDrones);

        // The hall: brick, barrel roof with hoops, a wide gate towards the pads, a chimney.
        Box(root, 4.2f, 2.1f, 1.7f, Brick, new Vector3(-1.1f, 1.25f, 1.72f));
        Box(root, 4.34f, 0.24f, 1.84f, Stone, new Vector3(-1.1f, 0.38f, 1.72f));
        Cyl(root, 0.98f, 4.36f, Copper, new Vector3(-1.1f, 2.1f, 1.72f), new Vector3(0f, 0f, 90f), 20);
        foreach (float x in new[] { -3.0f, -1.75f, -0.45f, 0.8f }) Cyl(root, 1.03f, 0.1f, Brass, new Vector3(x, 2.1f, 1.72f), new Vector3(0f, 0f, 90f), 20);
        Box(root, 2.0f, 1.3f, 0.1f, Dark, new Vector3(-1.1f, 1.15f, 0.85f));
        Box(root, 2.2f, 0.14f, 0.16f, Brass, new Vector3(-1.1f, 1.87f, 0.84f));
        foreach (float x in new[] { -2.17f, -0.03f }) Box(root, 0.14f, 1.42f, 0.16f, Brass, new Vector3(x, 1.1f, 0.84f));
        Cyl(root, 0.16f, 1.5f, Iron, new Vector3(-2.6f, 3.4f, 2.0f), null, 12);
        Cyl(root, 0.21f, 0.12f, Copper, new Vector3(-2.6f, 4.18f, 2.0f), null, 12);

        // The control tower with its dome, a gear and the aerial.
        Cyl(root, 0.78f, 0.5f, Stone, new Vector3(2.2f, 0.5f, 1.75f), null, 8);
        Cyl(root, 0.62f, 2.9f, Brass, new Vector3(2.2f, 2.0f, 1.75f), null, 8, 0.54f);
        foreach (float y in new[] { 1.3f, 2.2f, 3.1f }) Cyl(root, 0.66f, 0.1f, Iron, new Vector3(2.2f, y, 1.75f), null, 8);
        Cyl(root, 0.84f, 0.14f, Iron, new Vector3(2.2f, 3.5f, 1.75f), null, 16);
        Add(root, new SphereMesh { Radius = 0.62f, Height = 1.24f, RadialSegments = 16, Rings = 8 }, Glow, new Vector3(2.2f, 3.62f, 1.75f));
        for (int i = 0; i < 4; i++)
            Box(root, 0.07f, 0.8f, 0.07f, Copper, new Vector3(2.2f + 0.66f * Mathf.Cos(Mathf.Pi * (i / 2f + 0.25f)), 3.92f, 1.75f + 0.66f * Mathf.Sin(Mathf.Pi * (i / 2f + 0.25f))));
        Cyl(root, 0.76f, 0.1f, Copper, new Vector3(2.2f, 4.36f, 1.75f), null, 16, 0.5f);
        Cyl(root, 0.045f, 1.3f, Iron, new Vector3(2.2f, 5.0f, 1.75f), null, 8);
        Ring(root, 0.2f, 0.27f, Brass, new Vector3(2.2f, 5.1f, 1.75f));
        Cyl(root, 0.34f, 0.1f, Copper, new Vector3(2.2f, 1.75f, 1.09f), new Vector3(90f, 0f, 0f), 16);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8;
            Box(root, 0.13f, 0.12f, 0.08f, Copper, new Vector3(2.2f + Mathf.Cos(a) * 0.37f, 1.75f + Mathf.Sin(a) * 0.37f, 1.09f), new Vector3(0f, 0f, Mathf.RadToDeg(a)));
        }

        var two = Level(root, Level2Name);
        Pads(two, DroneRules.BaseDrones, DroneRules.BaseDrones + DroneRules.DronesPerLevel);
        Ring(two, 0.3f, 0.38f, Copper, new Vector3(2.2f, 5.32f, 1.75f));
        var three = Level(root, Level3Name);
        Pads(three, DroneRules.BaseDrones + DroneRules.DronesPerLevel, DroneRules.MaxDrones);
        Ring(three, 0.12f, 0.18f, Glow, new Vector3(2.2f, 5.5f, 1.75f));
        Add(three, new SphereMesh { Radius = 0.13f, Height = 0.26f, RadialSegments = 10, Rings = 6 }, Glow, new Vector3(2.2f, 5.72f, 1.75f));
        return root;
    }
}
