using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.39 (agent B): 3D models of the Schmelze (5×5: stone hall with a tiled roof and a tall tapered shaft furnace) and the
// Köhlerei (4×4: an earth-covered charcoal mound with a timber door frame, log pile and filled sacks). Drawn at full size.
// While a worker works the fire glows and smoke rises (Animate, called by PowerView every frame). Same conventions as
// BuildingModels: origin at the footprint centre on the ground, front with the door towards −Z.
public static class SmeltModels
{
    internal const string LightName = "FireLight";

    static StandardMaterial3D _wood, _woodDark, _stone, _stoneDark, _brick, _roof, _iron, _ore, _coal;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.95f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    internal static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    internal static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    internal static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.55f, 0.53f, 0.49f));
    internal static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.37f, 0.36f, 0.34f));
    internal static StandardMaterial3D Brick => Mat(ref _brick, new Color(0.58f, 0.31f, 0.22f));
    internal static StandardMaterial3D Roof => Mat(ref _roof, new Color(0.43f, 0.24f, 0.18f));
    internal static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.42f, 0.43f, 0.47f), 0.45f, 0.6f);
    static StandardMaterial3D Ore => Mat(ref _ore, new Color(0.50f, 0.27f, 0.18f));
    internal static StandardMaterial3D CoalMat => Mat(ref _coal, new Color(0.10f, 0.10f, 0.11f));

    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        SmeltRules.Smelter or "smelter" => Smelter(),
        SmeltRules.Kiln or "charcoal_kiln" => Kiln(),
        _ => null,
    };

    /// <summary>Every frame (PowerView): fire, smoke and light follow the worker.</summary>
    public static void Animate(Node3D model, bool working, double delta)
    {
        SteamModels.Animate(model, working, delta);
        if (model?.GetNodeOrNull<OmniLight3D>(LightName) is { } light) light.Visible = working;
    }

    internal static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    internal static MeshInstance3D Cyl(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 10)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = height, RadialSegments = sides, Rings = 1 },
            MaterialOverride = mat, Position = pos,
        };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    /// <summary>Door frame, half-open plank door and a step in the middle of the front at depth <paramref name="z"/>.</summary>
    internal static void Door(Node3D root, float z, float width, float height)
    {
        foreach (float s in new[] { -1f, 1f })
            Box(root, new Vector3(0.14f, height, 0.24f), WoodDark, new Vector3(s * (width / 2 + 0.07f), height / 2, z));
        Box(root, new Vector3(width + 0.36f, 0.16f, 0.28f), WoodDark, new Vector3(0, height + 0.08f, z));
        var door = new Node3D { Name = "Door", Position = new Vector3(width / 2, 0, z - 0.06f), RotationDegrees = new Vector3(0, -55, 0) };
        root.AddChild(door);
        Box(door, new Vector3(width, height - 0.08f, 0.06f), Wood, new Vector3(-width / 2, height / 2, 0));
        foreach (float y in new[] { 0.35f, height - 0.4f }) Box(door, new Vector3(width - 0.04f, 0.1f, 0.04f), Iron, new Vector3(-width / 2, y, -0.05f));
        Box(root, new Vector3(width + 0.3f, 0.08f, 0.4f), StoneDark, new Vector3(0, 0.04f, z - 0.2f));
    }

    static Node3D Smelter()
    {
        var root = Look48.SmelterHall(); // 0.48
        Door(root, -1.98f, 1.1f, 1.8f);
        // The tapping mouth on the right side glows while a worker smelts.
        var fire = Box(root, new Vector3(0.1f, 0.6f, 0.66f), CoalMat, new Vector3(2.39f, 0.55f, 1.2f));
        fire.Name = SteamModels.FireName;
        root.AddChild(new OmniLight3D { Name = LightName, Position = new Vector3(0.2f, 1.5f, -0.9f), LightColor = new Color(1f, 0.55f, 0.2f), OmniRange = 5f, LightEnergy = 1.6f, Visible = false });
        SteamModels.AddSmoke(root, new Vector3(1.35f, 4.95f, 1.2f));
        // Ore heap and coal crate left of the door, bars stacked on the right.
        for (int i = 0; i < 9; i++)
        {
            float a = i * 2.4f, r = i == 0 ? 0f : 0.16f + 0.028f * i;
            Box(root, new Vector3(0.26f, 0.22f, 0.24f), i % 3 == 0 ? StoneDark : Ore,
                new Vector3(-1.75f + r * Mathf.Cos(a), 0.36f - 0.025f * i, -2.12f + 0.4f * r * Mathf.Sin(a)), new Vector3(20 * i, 37 * i, 0));
        }
        Box(root, new Vector3(0.55f, 0.35f, 0.4f), Wood, new Vector3(-0.98f, 0.28f, -2.12f));
        Box(root, new Vector3(0.45f, 0.08f, 0.3f), CoalMat, new Vector3(-0.98f, 0.46f, -2.12f), new Vector3(0, 8, 4));
        for (int y = 0; y < 3; y++)
        for (int i = 0; i < 3 - y; i++)
            Box(root, new Vector3(0.18f, 0.1f, 0.42f), Iron, new Vector3(1.35f + i * 0.24f + y * 0.12f, 0.16f + y * 0.11f, -2.12f));
        return root;
    }

    static Node3D Kiln()
    {
        var root = Look48.CharcoalKiln(); // 0.48
        var centre = new Vector3(0, 0, 0.25f);
        var fire = Cyl(root, 0.22f, 0.22f, 0.06f, CoalMat, centre + new Vector3(0, 2.68f, 0));
        fire.Name = SteamModels.FireName;
        SteamModels.AddSmoke(root, centre + new Vector3(0, 2.75f, 0));
        root.AddChild(new OmniLight3D { Name = LightName, Position = new Vector3(0, 1.1f, -1.2f), LightColor = new Color(1f, 0.5f, 0.2f), OmniRange = 3.5f, LightEnergy = 1.3f, Visible = false });
        Door(root, -1.6f, 0.95f, 1.5f);
        return root;
    }
}
