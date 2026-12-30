using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.39: fire, light and smoke of the Schmelze, the Köhlerei and every building that burns like them (Animate, called by
// PowerView every frame while a worker works), and parts they share. The buildings are drawn in src/World/Rise.
public static class SmeltModels
{
    internal const string LightName = "FireLight";

    static StandardMaterial3D _wood, _woodDark, _stoneDark, _brick, _iron, _coal;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.95f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    internal static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    internal static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    internal static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.37f, 0.36f, 0.34f));
    internal static StandardMaterial3D Brick => Mat(ref _brick, new Color(0.58f, 0.31f, 0.22f));
    internal static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.42f, 0.43f, 0.47f), 0.45f, 0.6f);
    internal static StandardMaterial3D CoalMat => Mat(ref _coal, new Color(0.10f, 0.10f, 0.11f));

    /// <summary>Every frame (PowerView): fire, smoke and light follow the worker.</summary>
    public static void Animate(Node3D model, bool working, double delta)
    {
        SteamModels.Animate(model, working, delta);
        if (model?.Part<OmniLight3D>(LightName) is { } light) light.Visible = working;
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
}
