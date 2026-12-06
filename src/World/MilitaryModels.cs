using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.30 military: 3D model of the Schießstand (4×3): an open timber shed with a slanted roof at the back
// (bows on a rack, a barrel of arrows), two straw targets with painted rings in front and a low fence
// on the sides. Same conventions as BuildingModels: origin at the footprint centre on the ground, front
// towards −Z. Hooked into BuildingModels.Create.
public static class MilitaryModels
{
    static StandardMaterial3D _wood, _woodDark, _straw, _red, _white, _roof;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.52f, 0.35f, 0.2f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.3f, 0.2f, 0.11f));
    static StandardMaterial3D Straw => Mat(ref _straw, new Color(0.86f, 0.72f, 0.38f));
    static StandardMaterial3D Red => Mat(ref _red, new Color(0.75f, 0.16f, 0.12f));
    static StandardMaterial3D White => Mat(ref _white, new Color(0.93f, 0.91f, 0.86f));
    static StandardMaterial3D Roof => Mat(ref _roof, new Color(0.42f, 0.28f, 0.2f));

    /// <summary>Model for a military building id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        MilitaryRules.ArcheryRange or "archery_range" => ArcheryRange(),
        _ => null,
    };

    static void Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
    }

    static void Cyl(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 12)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = height, RadialSegments = sides, Rings = 1 },
            MaterialOverride = mat,
            Position = pos,
        };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
    }

    static Node3D ArcheryRange()
    {
        var root = new Node3D();
        // Packed earth floor.
        Box(root, new Vector3(3.9f, 0.08f, 2.9f), WoodDark, new Vector3(0, 0.04f, 0));
        // Shed at the back (+Z): four posts, back wall, slanted roof.
        foreach (var x in new[] { -1.8f, 1.8f })
        {
            Box(root, new Vector3(0.14f, 2.3f, 0.14f), Wood, new Vector3(x, 1.15f, 1.3f));
            Box(root, new Vector3(0.14f, 1.9f, 0.14f), Wood, new Vector3(x, 0.95f, 0.3f));
        }
        Box(root, new Vector3(3.7f, 1.9f, 0.1f), Wood, new Vector3(0, 0.95f, 1.35f));
        Box(root, new Vector3(4.0f, 0.1f, 1.5f), Roof, new Vector3(0, 2.12f, 0.8f), new Vector3(-14, 0, 0));
        // Bows on the back wall and a barrel of arrows.
        for (int i = 0; i < 3; i++)
        {
            float x = -1.2f + i * 0.5f;
            Cyl(root, 0.02f, 0.02f, 0.95f, WoodDark, new Vector3(x, 1.25f, 1.25f), new Vector3(0, 0, 8), 5);
            Cyl(root, 0.006f, 0.006f, 0.9f, White, new Vector3(x + 0.08f, 1.25f, 1.25f), null, 4);
        }
        Cyl(root, 0.22f, 0.25f, 0.55f, Wood, new Vector3(1.2f, 0.33f, 1.0f));
        for (int i = 0; i < 5; i++)
            Cyl(root, 0.012f, 0.012f, 0.5f, WoodDark, new Vector3(1.12f + (i % 3) * 0.08f, 0.8f, 0.95f + (i / 3) * 0.1f), new Vector3(0, 0, -6 + i * 3), 4);
        // Two straw targets in front (−Z), facing the shed.
        foreach (var x in new[] { -1.0f, 1.0f })
        {
            Box(root, new Vector3(0.08f, 1.0f, 0.08f), WoodDark, new Vector3(x - 0.3f, 0.5f, -1.15f), new Vector3(12, 0, 0));
            Box(root, new Vector3(0.08f, 1.0f, 0.08f), WoodDark, new Vector3(x + 0.3f, 0.5f, -1.15f), new Vector3(12, 0, 0));
            Cyl(root, 0.42f, 0.42f, 0.18f, Straw, new Vector3(x, 0.95f, -1.1f), new Vector3(90 - 12, 0, 0), 16);
            Cyl(root, 0.3f, 0.3f, 0.19f, Red, new Vector3(x, 0.95f, -1.1f), new Vector3(90 - 12, 0, 0), 16);
            Cyl(root, 0.18f, 0.18f, 0.2f, White, new Vector3(x, 0.95f, -1.1f), new Vector3(90 - 12, 0, 0), 14);
            Cyl(root, 0.07f, 0.07f, 0.21f, Red, new Vector3(x, 0.95f, -1.1f), new Vector3(90 - 12, 0, 0), 10);
        }
        // Low fence along the sides.
        foreach (var x in new[] { -1.9f, 1.9f })
        {
            Box(root, new Vector3(0.06f, 0.06f, 1.58f), Wood, new Vector3(x, 0.55f, -0.59f)); // 0.32: ends inside the post (flush ends flickered)
            Box(root, new Vector3(0.1f, 0.7f, 0.1f), WoodDark, new Vector3(x, 0.35f, -1.35f));
        }
        return root;
    }
}
