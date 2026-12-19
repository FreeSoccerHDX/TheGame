using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.45 (agent F): 3D models of the Ziegelei (5x4: a domed brick kiln with a chimney beside an open drying shed with rows of
// bricks) and the Weberei (4x4: a half-timbered house, a loom under its porch). Origin at the footprint centre on the ground,
// front with the door towards -Z. The kiln burns like the Schmelze (SmeltModels.Animate); the loom weaves while a weaver works.
public static class CraftModels45
{
    const string LoomName = "Loom", BeaterName = "Beater", ShuttleName = "Shuttle", ClothName = "Cloth";

    static StandardMaterial3D _plaster, _clothRed, _clothBlue, _clothOchre, _yarn, _wool, _brickLight, _wicker;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c) => slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.95f };

    static StandardMaterial3D Plaster => Mat(ref _plaster, new Color(0.80f, 0.74f, 0.62f));
    static StandardMaterial3D ClothRed => Mat(ref _clothRed, new Color(0.62f, 0.20f, 0.20f));
    static StandardMaterial3D ClothBlue => Mat(ref _clothBlue, new Color(0.22f, 0.36f, 0.52f));
    static StandardMaterial3D ClothOchre => Mat(ref _clothOchre, new Color(0.76f, 0.56f, 0.22f));
    static StandardMaterial3D Yarn => Mat(ref _yarn, new Color(0.90f, 0.86f, 0.74f));
    static StandardMaterial3D Wool => Mat(ref _wool, new Color(0.93f, 0.91f, 0.85f));
    static StandardMaterial3D BrickLight => Mat(ref _brickLight, new Color(0.70f, 0.40f, 0.28f));
    static StandardMaterial3D Wicker => Mat(ref _wicker, new Color(0.60f, 0.45f, 0.26f));

    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        CraftRules45.Brickworks or "brickworks" => Brickworks(),
        CraftRules45.Weaving or "weaving_mill" => WeavingMill(),
        _ => null,
    };

    /// <summary>Every frame (PowerView): the beater swings, the shuttle runs and the cloth grows while the weaver works.</summary>
    public static void AnimateLoom(Node3D model, bool working, double delta)
    {
        if (!working || model?.GetNodeOrNull<Node3D>(LoomName) is not { } loom) return;
        double t = (loom.HasMeta("t") ? loom.GetMeta("t").AsDouble() : 0) + delta;
        loom.SetMeta("t", t);
        if (loom.GetNodeOrNull<Node3D>(BeaterName) is { } beater) beater.RotationDegrees = new Vector3(14f * Mathf.Sin((float)t * 4f), 0, 0);
        if (loom.GetNodeOrNull<Node3D>(ShuttleName) is { } shuttle) shuttle.Position = new Vector3(0.36f * Mathf.Sin((float)t * 2f), shuttle.Position.Y, shuttle.Position.Z);
        if (loom.GetNodeOrNull<Node3D>(ClothName) is { } cloth) cloth.Scale = new Vector3(1, 0.35f + 0.65f * (float)(t / 15 % 1), 1);
    }

    /// <summary>The loom has been weaving (tests).</summary>
    public static double LoomTime(Node3D model) => model?.GetNodeOrNull<Node3D>(LoomName) is { } loom && loom.HasMeta("t") ? loom.GetMeta("t").AsDouble() : 0;

    static MeshInstance3D Box(Node3D p, float w, float h, float d, Material m, float x, float y, float z, Vector3? rot = null) =>
        SmeltModels.Box(p, new Vector3(w, h, d), m, new Vector3(x, y, z), rot);

    /// <summary>Rows of bricks with gaps: <paramref name="n"/> long, <paramref name="rows"/> high.</summary>
    static void BrickStack(Node3D root, float x, float y, float z, int n, int rows)
    {
        for (int r = 0; r < rows; r++)
            for (int i = 0; i < n; i++)
                Box(root, 0.19f, 0.1f, 0.34f, (i + r) % 3 == 0 ? BrickLight : SmeltModels.Brick, x + i * 0.22f + (r % 2) * 0.05f, y + r * 0.11f, z);
    }

    static Node3D Brickworks()
    {
        var root = new Node3D();
        Box(root, 4.8f, 0.08f, 3.7f, SmeltModels.StoneDark, 0, 0.04f, 0.05f);
        // Kiln on the right: a round brick body with iron bands, a dome and the chimney; its mouth glows towards the front.
        var k = new Vector3(1.2f, 0, 0.45f);
        SmeltModels.Cyl(root, 1.18f, 1.25f, 0.5f, SmeltModels.StoneDark, k + new Vector3(0, 0.25f, 0), null, 16);
        SmeltModels.Cyl(root, 1.05f, 1.15f, 1.3f, SmeltModels.Brick, k + new Vector3(0, 1.1f, 0), null, 16);
        foreach (float y in new[] { 0.95f, 1.6f }) SmeltModels.Cyl(root, 1.12f, 1.14f, 0.09f, SmeltModels.Iron, k + new Vector3(0, y, 0), null, 16);
        root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 1.08f, Height = 1.7f, RadialSegments = 16, Rings = 5, IsHemisphere = true }, MaterialOverride = BrickLight, Position = k + new Vector3(0, 1.72f, 0) });
        SmeltModels.Cyl(root, 0.26f, 0.38f, 1.5f, SmeltModels.Brick, k + new Vector3(0, 3.1f, 0), null, 10);
        SmeltModels.Cyl(root, 0.34f, 0.34f, 0.14f, SmeltModels.StoneDark, k + new Vector3(0, 3.85f, 0), null, 10);
        SteamModels.AddSmoke(root, k + new Vector3(0, 3.95f, 0));
        Box(root, 1.15f, 1.15f, 0.5f, SmeltModels.Stone, k.X, 0.58f, k.Z - 1.0f);
        Box(root, 1.3f, 0.16f, 0.6f, SmeltModels.StoneDark, k.X, 1.2f, k.Z - 1.0f);
        Box(root, 0.7f, 0.78f, 0.06f, SmeltModels.CoalMat, k.X, 0.5f, k.Z - 1.25f);
        var fire = Box(root, 0.52f, 0.5f, 0.06f, SmeltModels.CoalMat, k.X, 0.42f, k.Z - 1.28f);
        fire.Name = SteamModels.FireName;
        root.AddChild(new OmniLight3D { Name = SmeltModels.LightName, Position = new Vector3(k.X, 0.8f, k.Z - 1.7f), LightColor = new Color(1f, 0.55f, 0.2f), OmniRange = 4f, LightEnergy = 1.5f, Visible = false });
        // Drying shed on the left: posts, a tiled roof, a plank back wall and shelves of bricks; the way in is in the middle.
        foreach (float x in new[] { -2.2f, -0.1f })
            foreach (float z in new[] { -1.35f, 1.6f }) Box(root, 0.16f, 2.2f, 0.16f, SmeltModels.WoodDark, x, 1.1f, z);
        Box(root, 2.2f, 2.0f, 0.08f, SmeltModels.Wood, -1.15f, 1.05f, 1.62f);
        foreach (float z in new[] { -1.35f, 1.6f }) Box(root, 2.5f, 0.14f, 0.16f, SmeltModels.WoodDark, -1.15f, 2.2f, z);
        Box(root, 2.75f, 0.1f, 1.95f, SmeltModels.Roof, -1.15f, 2.62f, -0.72f, new Vector3(-24, 0, 0));
        Box(root, 2.75f, 0.1f, 1.95f, SmeltModels.Roof, -1.15f, 2.62f, 0.98f, new Vector3(24, 0, 0));
        Box(root, 2.8f, 0.14f, 0.18f, SmeltModels.WoodDark, -1.15f, 3.02f, 0.13f);
        for (int s = 0; s < 3; s++)
        {
            Box(root, 1.7f, 0.05f, 0.5f, SmeltModels.Wood, -1.25f, 0.45f + s * 0.55f, 1.25f);
            BrickStack(root, -1.95f, 0.53f + s * 0.55f, 1.25f, 7, 2);
        }
        // Moulding table with wet bricks, a heap of stone, finished bricks at the front.
        Box(root, 1.0f, 0.08f, 0.6f, SmeltModels.Wood, -1.75f, 0.75f, -0.55f);
        foreach (float x in new[] { -2.15f, -1.35f }) Box(root, 0.1f, 0.72f, 0.45f, SmeltModels.WoodDark, x, 0.38f, -0.55f);
        for (int i = 0; i < 3; i++) Box(root, 0.22f, 0.1f, 0.34f, BrickLight, -2.05f + i * 0.28f, 0.84f, -0.55f);
        for (int i = 0; i < 8; i++)
        {
            float a = i * 2.4f, r = i == 0 ? 0 : 0.14f + 0.03f * i;
            Box(root, 0.28f, 0.24f, 0.26f, i % 3 == 0 ? SmeltModels.StoneDark : SmeltModels.Stone, -1.75f + r * Mathf.Cos(a), 0.34f - 0.022f * i, -1.4f + 0.5f * r * Mathf.Sin(a), new Vector3(20 * i, 37 * i, 0));
        }
        BrickStack(root, 1.85f, 0.14f, -1.5f, 3, 5);
        BrickStack(root, 0.35f, 0.14f, -1.55f, 2, 3);
        return root;
    }

    static Node3D WeavingMill()
    {
        var root = new Node3D();
        Box(root, 3.8f, 0.1f, 3.7f, SmeltModels.StoneDark, 0, 0.05f, 0.05f);
        // House: plaster between dark timber, the front wall at z = -0.3 with the door in its middle.
        const float wall = 2.1f, front = -0.3f;
        foreach (float x in new[] { -1.7f, 1.7f }) Box(root, 0.14f, wall, 2.0f, Plaster, x, 0.1f + wall / 2, 0.7f);
        Box(root, 3.4f, wall, 0.14f, Plaster, 0, 0.1f + wall / 2, 1.7f);
        foreach (float s in new[] { -1f, 1f }) Box(root, 1.2f, wall, 0.14f, Plaster, s * 1.1f, 0.1f + wall / 2, front);
        Box(root, 1.1f, 0.3f, 0.14f, Plaster, 0, wall - 0.05f, front);
        foreach (float x in new[] { -1.7f, 1.7f })
            foreach (float z in new[] { front, 1.7f }) Box(root, 0.2f, wall + 0.03f, 0.2f, SmeltModels.WoodDark, x, 0.1f + (wall + 0.03f) / 2, z); // a little above the plaster
        foreach (float x in new[] { -1.78f, 1.78f })
        {
            Box(root, 0.06f, 0.12f, 2.0f, SmeltModels.WoodDark, x, 1.1f, 0.7f);
            Box(root, 0.06f, 0.12f, 1.7f, SmeltModels.WoodDark, x, 1.6f, 0.7f, new Vector3(38, 0, 0));
        }
        Box(root, 3.5f, 0.12f, 0.06f, SmeltModels.WoodDark, 0, 1.1f, 1.8f);
        SmeltModels.Door(root, front - 0.04f, 0.85f, 1.75f);
        // Roof along X, drawn forward over the porch on two posts.
        Box(root, 4.0f, 0.12f, 2.5f, SmeltModels.Roof, 0, 2.72f, -0.85f, new Vector3(-26, 0, 0));
        Box(root, 4.0f, 0.12f, 1.9f, SmeltModels.Roof, 0, 2.85f, 1.08f, new Vector3(30, 0, 0));
        Box(root, 4.05f, 0.14f, 0.2f, SmeltModels.WoodDark, 0, 3.3f, 0.27f);
        foreach (float x in new[] { -1.72f, 1.72f })
        {
            Box(root, 0.14f, 2.0f, 0.14f, SmeltModels.WoodDark, x, 1.05f, -1.72f);
            Box(root, 0.1f, 0.95f, 1.5f, Plaster, x * 0.985f, 2.5f, 0.4f);
        }
        Box(root, 3.7f, 0.12f, 0.14f, SmeltModels.WoodDark, 0, 2.1f, -1.72f);
        // Loom under the porch on the left.
        var loom = new Node3D { Name = LoomName, Position = new Vector3(-1.08f, 0.1f, -1.1f) };
        root.AddChild(loom);
        foreach (float x in new[] { -0.55f, 0.55f })
        {
            Box(loom, 0.09f, 1.6f, 0.1f, SmeltModels.Wood, x, 0.8f, 0.1f);
            Box(loom, 0.09f, 0.1f, 0.6f, SmeltModels.Wood, x, 0.35f, -0.12f);
            Box(loom, 0.09f, 0.4f, 0.1f, SmeltModels.Wood, x, 0.2f, -0.38f);
        }
        SmeltModels.Cyl(loom, 0.07f, 0.07f, 1.25f, SmeltModels.WoodDark, new Vector3(0, 1.52f, 0.02f), new Vector3(0, 0, 90), 8);
        SmeltModels.Cyl(loom, 0.08f, 0.08f, 1.0f, ClothRed, new Vector3(0, 0.4f, -0.02f), new Vector3(0, 0, 90), 8);
        for (int i = 0; i < 12; i++) Box(loom, 0.012f, 1.1f, 0.012f, Yarn, -0.44f + i * 0.08f, 0.96f, 0.02f);
        // The woven cloth grows upwards from the lower beam: its node sits at the beam and is scaled.
        var cloth = new Node3D { Name = ClothName, Position = new Vector3(0, 0.42f, -0.01f), Scale = new Vector3(1, 0.6f, 1) };
        loom.AddChild(cloth);
        Box(cloth, 0.94f, 0.7f, 0.03f, ClothRed, 0, 0.35f, 0);
        foreach (float y in new[] { 0.15f, 0.45f }) Box(cloth, 0.96f, 0.05f, 0.044f, ClothOchre, 0, y, 0);
        var beater = new Node3D { Name = BeaterName, Position = new Vector3(0, 1.5f, -0.06f) };
        loom.AddChild(beater);
        foreach (float x in new[] { -0.5f, 0.5f }) Box(beater, 0.05f, 0.36f, 0.05f, SmeltModels.WoodDark, x, -0.18f, 0);
        Box(beater, 1.05f, 0.1f, 0.06f, SmeltModels.WoodDark, 0, -0.36f, 0);
        var shuttle = Box(loom, 0.24f, 0.06f, 0.07f, SmeltModels.Wood, 0, 1.06f, -0.07f);
        shuttle.Name = ShuttleName;
        // Wool in a basket and rolls of cloth on a rack on the right.
        SmeltModels.Cyl(root, 0.3f, 0.23f, 0.36f, Wicker, new Vector3(0.95f, 0.28f, -1.5f), null, 10);
        foreach (var (x, y, z) in new[] { (0.87f, 0.5f, -1.5f), (1.04f, 0.5f, -1.42f), (0.97f, 0.56f, -1.58f) })
            root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f, Height = 0.26f, RadialSegments = 8, Rings = 4 }, MaterialOverride = Wool, Position = new Vector3(x, y, z) });
        foreach (float x in new[] { 0.75f, 1.55f }) Box(root, 0.08f, 1.2f, 0.4f, SmeltModels.WoodDark, x, 0.7f, -0.65f);
        var rolls = new[] { ClothRed, ClothBlue, ClothOchre };
        for (int i = 0; i < 3; i++)
        {
            float y = 0.4f + i * 0.36f;
            Box(root, 0.8f, 0.05f, 0.36f, SmeltModels.Wood, 1.15f, y, -0.65f);
            SmeltModels.Cyl(root, 0.12f, 0.12f, 0.62f, rolls[i], new Vector3(1.15f, y + 0.15f, -0.68f), new Vector3(0, 0, 90), 10);
        }
        return root;
    }
}
