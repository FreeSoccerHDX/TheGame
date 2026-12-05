using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 3D model of the well (0.13, VillageRules.Well, 2×2): a round stone shaft with water inside, two
// wooden posts carrying a winch beam with rope and bucket and a small shingle roof. Same conventions as
// BuildingModels: origin at the footprint centre on the ground, front towards −Z. Hooked into
// BuildingModels.Create.
public static class WellModels
{
    static StandardMaterial3D _stone, _stoneDark, _wood, _woodDark, _roof, _water, _rope;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.58f, 0.57f, 0.54f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.42f, 0.41f, 0.39f));
    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D Roof => Mat(ref _roof, new Color(0.45f, 0.26f, 0.16f));
    static StandardMaterial3D Water => Mat(ref _water, new Color(0.22f, 0.45f, 0.62f), 0.15f);
    static StandardMaterial3D Rope => Mat(ref _rope, new Color(0.78f, 0.68f, 0.48f));

    /// <summary>Model of the well, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is VillageRules.Well or "well" ? Well() : null;

    static MeshInstance3D Cyl(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 12)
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

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static Node3D Well()
    {
        var root = new Node3D();
        // Paved ground and the round stone shaft with a darker rim.
        Cyl(root, 0.95f, 0.98f, 0.08f, StoneDark, new Vector3(0, 0.04f, 0), sides: 10);
        var shaft = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.62f, BottomRadius = 0.66f, Height = 0.75f, RadialSegments = 12, Rings = 1, CapTop = false },
            MaterialOverride = Stone,
            Position = new Vector3(0, 0.45f, 0),
        };
        root.AddChild(shaft);
        // Stone courses (slightly wider rings) for a masonry look.
        Cyl(root, 0.67f, 0.67f, 0.06f, StoneDark, new Vector3(0, 0.32f, 0));
        Cyl(root, 0.68f, 0.68f, 0.1f, StoneDark, new Vector3(0, 0.85f, 0));
        // Inner wall and water surface.
        var inner = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.7f, RadialSegments = 12, Rings = 1, CapTop = false, CapBottom = false, FlipFaces = true },
            MaterialOverride = StoneDark,
            Position = new Vector3(0, 0.55f, 0),
        };
        root.AddChild(inner);
        Cyl(root, 0.5f, 0.5f, 0.02f, Water, new Vector3(0, 0.62f, 0));
        // Posts, winch beam with crank, rope and bucket.
        foreach (float x in new[] { -0.72f, 0.72f })
            Box(root, new Vector3(0.12f, 1.75f, 0.12f), Wood, new Vector3(x, 0.95f, 0));
        Cyl(root, 0.07f, 0.07f, 1.6f, WoodDark, new Vector3(0, 1.55f, 0), new Vector3(0, 0, 90), 8);
        Cyl(root, 0.12f, 0.12f, 0.5f, Rope, new Vector3(0, 1.55f, 0), new Vector3(0, 0, 90), 10);
        Box(root, new Vector3(0.05f, 0.05f, 0.3f), WoodDark, new Vector3(0.86f, 1.55f, -0.15f));
        Box(root, new Vector3(0.18f, 0.05f, 0.05f), WoodDark, new Vector3(0.93f, 1.55f, -0.3f));
        Cyl(root, 0.015f, 0.015f, 0.55f, Rope, new Vector3(0, 1.2f, -0.1f));
        Cyl(root, 0.13f, 0.1f, 0.18f, Wood, new Vector3(0, 0.92f, -0.1f), sides: 10);
        // Small gable roof (ridge along X).
        root.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(1.3f, 0.45f, 1.85f) },
            MaterialOverride = Roof,
            Position = new Vector3(0, 2.05f, 0),
            RotationDegrees = new Vector3(0, 90, 0),
        });
        Box(root, new Vector3(1.9f, 0.07f, 0.07f), WoodDark, new Vector3(0, 2.28f, 0));
        return root;
    }
}
