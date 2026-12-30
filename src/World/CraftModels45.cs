using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.45: brick stacks of the Ziegelei and the loom of the Weberei, which weaves while a weaver works (both buildings are drawn
// in src/World/Rise).
public static class CraftModels45
{
    const string LoomName = "Loom", BeaterName = "Beater", ShuttleName = "Shuttle", ClothName = "Cloth";

    static StandardMaterial3D _clothRed, _clothOchre, _yarn, _brickLight;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c) => slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.95f };

    static StandardMaterial3D ClothRed => Mat(ref _clothRed, new Color(0.62f, 0.20f, 0.20f));
    static StandardMaterial3D ClothOchre => Mat(ref _clothOchre, new Color(0.76f, 0.56f, 0.22f));
    static StandardMaterial3D Yarn => Mat(ref _yarn, new Color(0.90f, 0.86f, 0.74f));
    static StandardMaterial3D BrickLight => Mat(ref _brickLight, new Color(0.70f, 0.40f, 0.28f));

    /// <summary>Every frame (PowerView): the beater swings, the shuttle runs and the cloth grows while the weaver works.</summary>
    public static void AnimateLoom(Node3D model, bool working, double delta)
    {
        if (!working || model?.Part<Node3D>(LoomName) is not { } loom) return;
        double t = (loom.HasMeta("t") ? loom.GetMeta("t").AsDouble() : 0) + delta;
        loom.SetMeta("t", t);
        if (loom.Part<Node3D>(BeaterName) is { } beater) beater.RotationDegrees = new Vector3(14f * Mathf.Sin((float)t * 4f), 0, 0);
        if (loom.Part<Node3D>(ShuttleName) is { } shuttle) shuttle.Position = new Vector3(0.36f * Mathf.Sin((float)t * 2f), shuttle.Position.Y, shuttle.Position.Z);
        if (loom.Part<Node3D>(ClothName) is { } cloth) cloth.Scale = new Vector3(1, 0.35f + 0.65f * (float)(t / 15 % 1), 1);
    }

    /// <summary>The loom has been weaving (tests).</summary>
    public static double LoomTime(Node3D model) => model?.GetNodeOrNull<Node3D>(LoomName) is { } loom && loom.HasMeta("t") ? loom.GetMeta("t").AsDouble() : 0;

    static MeshInstance3D Box(Node3D p, float w, float h, float d, Material m, float x, float y, float z, Vector3? rot = null) =>
        SmeltModels.Box(p, new Vector3(w, h, d), m, new Vector3(x, y, z), rot);

    /// <summary>Rows of bricks with gaps: <paramref name="n"/> long, <paramref name="rows"/> high.</summary>
    internal static void BrickStack(Node3D root, float x, float y, float z, int n, int rows)
    {
        for (int r = 0; r < rows; r++)
            for (int i = 0; i < n; i++)
                Box(root, 0.19f, 0.1f, 0.34f, (i + r) % 3 == 0 ? BrickLight : SmeltModels.Brick, x + i * 0.22f + (r % 2) * 0.05f, y + r * 0.11f, z);
    }

    /// <summary>The loom with its moving parts (0.52.1: every level of the Weberei has it, src/World/Rise/WeavingMill.cs).</summary>
    internal static void AddLoom(Node3D root, Vector3 at)
    {
        var loom = new Node3D { Name = LoomName, Position = at };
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
    }
}
