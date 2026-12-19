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

    static StandardMaterial3D _wood, _woodDark, _bark, _cut, _stone, _stoneDark, _brick, _roof, _iron, _ore, _coal, _earth, _grass, _sack;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.95f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    internal static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    internal static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D Bark => Mat(ref _bark, new Color(0.33f, 0.22f, 0.14f));
    static StandardMaterial3D Cut => Mat(ref _cut, new Color(0.76f, 0.58f, 0.36f));
    internal static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.55f, 0.53f, 0.49f));
    internal static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.37f, 0.36f, 0.34f));
    internal static StandardMaterial3D Brick => Mat(ref _brick, new Color(0.58f, 0.31f, 0.22f));
    internal static StandardMaterial3D Roof => Mat(ref _roof, new Color(0.43f, 0.24f, 0.18f));
    internal static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.42f, 0.43f, 0.47f), 0.45f, 0.6f);
    static StandardMaterial3D Ore => Mat(ref _ore, new Color(0.50f, 0.27f, 0.18f));
    internal static StandardMaterial3D CoalMat => Mat(ref _coal, new Color(0.10f, 0.10f, 0.11f));
    static StandardMaterial3D Earth => Mat(ref _earth, new Color(0.36f, 0.27f, 0.19f));
    static StandardMaterial3D Grass => Mat(ref _grass, new Color(0.33f, 0.40f, 0.20f));
    static StandardMaterial3D Sack => Mat(ref _sack, new Color(0.62f, 0.53f, 0.36f));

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

    /// <summary>A log lying along X with light cut ends.</summary>
    internal static void Log(Node3D root, float radius, float length, Vector3 pos)
    {
        Cyl(root, radius, radius, length, Bark, pos, new Vector3(0, 0, 90), 8);
        Cyl(root, radius * 0.86f, radius * 0.86f, length + 0.02f, Cut, pos, new Vector3(0, 0, 90), 8);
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
        var root = new Node3D();
        Box(root, new Vector3(4.8f, 0.1f, 4.6f), StoneDark, new Vector3(0, 0.05f, 0.1f));
        // Hall: stone walls, the front one with the door in its middle.
        const float wall = 2.4f;
        Box(root, new Vector3(0.24f, wall, 3.9f), Stone, new Vector3(-2.1f, wall / 2, 0.15f));
        Box(root, new Vector3(4.4f, wall, 0.24f), Stone, new Vector3(0, wall / 2, 2.0f));
        Box(root, new Vector3(0.24f, wall, 2.2f), Stone, new Vector3(2.1f, wall / 2, -0.75f));
        Box(root, new Vector3(1.55f, wall, 0.24f), Stone, new Vector3(-1.43f, wall / 2, -1.75f));
        Box(root, new Vector3(1.55f, wall, 0.24f), Stone, new Vector3(1.43f, wall / 2, -1.75f));
        Box(root, new Vector3(1.4f, 0.5f, 0.24f), Stone, new Vector3(0, wall - 0.25f, -1.75f));
        foreach (float x in new[] { -2.1f, 2.1f })
            for (int i = 0; i < 4; i++) // rough corner stones
                Box(root, new Vector3(0.42f - 0.06f * (i % 2), 0.4f, 0.42f - 0.06f * ((i + 1) % 2)), StoneDark, new Vector3(x, 0.3f + i * 0.6f, -1.75f));
        Door(root, -1.9f, 1.1f, 1.8f);
        // Gable roof along X, open at the back right where the furnace shaft stands.
        Box(root, new Vector3(4.9f, 0.14f, 2.55f), Roof, new Vector3(0, 2.95f, -1.0f), new Vector3(-28, 0, 0));
        Box(root, new Vector3(3.0f, 0.14f, 2.55f), Roof, new Vector3(-0.95f, 2.95f, 1.2f), new Vector3(28, 0, 0));
        Box(root, new Vector3(5.0f, 0.16f, 0.22f), WoodDark, new Vector3(0, 3.55f, 0.1f));
        foreach (float x in new[] { -2.1f, 2.1f })
            Box(root, new Vector3(0.18f, 0.8f, 1.5f), Wood, new Vector3(x, 2.7f, 0.0f));
        // Shaft furnace: stone foot, brick shaft with iron bands, chimney rim.
        Box(root, new Vector3(1.9f, 1.3f, 1.9f), StoneDark, new Vector3(1.35f, 0.65f, 1.2f));
        Cyl(root, 0.62f, 0.95f, 3.6f, Brick, new Vector3(1.35f, 3.0f, 1.2f), null, 12);
        foreach (float y in new[] { 1.9f, 3.0f, 4.1f })
            Cyl(root, 0.95f - (y - 1.2f) * 0.092f, 0.97f - (y - 1.2f) * 0.092f, 0.14f, Iron, new Vector3(1.35f, y, 1.2f), null, 12);
        Cyl(root, 0.72f, 0.72f, 0.22f, StoneDark, new Vector3(1.35f, 4.85f, 1.2f), null, 12);
        // Tapping mouth on the right side, seen from outside; it glows while a worker smelts.
        Box(root, new Vector3(0.12f, 0.9f, 1.0f), Stone, new Vector3(2.34f, 0.6f, 1.2f));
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
        var root = new Node3D();
        // The mound: an earth dome with grass at its foot and a smoke hole on top.
        var centre = new Vector3(0, 0, 0.25f);
        root.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 1.65f, Height = 2.5f, RadialSegments = 14, Rings = 5, IsHemisphere = true }, MaterialOverride = Earth, Position = centre,
        });
        for (int i = 0; i < 12; i++)
        {
            float a = i * Mathf.Tau / 12;
            if (Mathf.Sin(a) < -0.75f) continue; // not in front of the door
            Box(root, new Vector3(0.7f, 0.45f, 0.35f), i % 2 == 0 ? Grass : Earth, centre + new Vector3(1.5f * Mathf.Cos(a), 0.2f, 1.5f * Mathf.Sin(a)), new Vector3(12, 90 - Mathf.RadToDeg(a), 6));
        }
        Cyl(root, 0.3f, 0.42f, 0.35f, StoneDark, centre + new Vector3(0, 2.5f, 0));
        var fire = Cyl(root, 0.22f, 0.22f, 0.06f, CoalMat, centre + new Vector3(0, 2.68f, 0));
        fire.Name = SteamModels.FireName;
        SteamModels.AddSmoke(root, centre + new Vector3(0, 2.75f, 0));
        root.AddChild(new OmniLight3D { Name = LightName, Position = new Vector3(0, 1.1f, -1.2f), LightColor = new Color(1f, 0.5f, 0.2f), OmniRange = 3.5f, LightEnergy = 1.3f, Visible = false });
        // Entrance: a short timber passage with earth on its roof.
        foreach (float s in new[] { -1f, 1f }) Box(root, new Vector3(0.3f, 1.55f, 1.0f), Stone, new Vector3(s * 0.68f, 0.78f, -1.1f));
        Box(root, new Vector3(1.75f, 0.2f, 1.1f), WoodDark, new Vector3(0, 1.66f, -1.1f));
        Box(root, new Vector3(1.55f, 0.16f, 0.95f), Grass, new Vector3(0, 1.82f, -1.05f));
        Box(root, new Vector3(1.0f, 1.5f, 0.08f), CoalMat, new Vector3(0, 0.75f, -0.75f));
        Door(root, -1.6f, 0.95f, 1.5f);
        // Log pile left, sacks of charcoal right.
        for (int y = 0; y < 3; y++)
        for (int i = 0; i < 3 - y; i++)
            Log(root, 0.13f, 0.85f, new Vector3(-1.42f, 0.14f + y * 0.23f, -1.72f + i * 0.27f + y * 0.135f));
        foreach (var (x, z) in new[] { (1.25f, -1.6f), (1.62f, -1.45f) })
        {
            Cyl(root, 0.14f, 0.2f, 0.45f, Sack, new Vector3(x, 0.23f, z), null, 8);
            Cyl(root, 0.1f, 0.14f, 0.08f, CoalMat, new Vector3(x, 0.48f, z), null, 7);
        }
        return root;
    }
}
