using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.33 military (stage 54): 3D model of the Stall (5×4): a timber stable along the back with a shingle roof and three
// stalls (a horse looks out of one), hay bales and a water trough, a fenced paddock in front. Same conventions as
// BuildingModels: origin at the footprint centre on the ground, front towards −Z. Hooked into BuildingModels.Create.
public static class StableModels
{
    static StandardMaterial3D _wood, _woodDark, _roof, _hay, _coat, _mane, _water, _stone;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.32f, 0.21f, 0.12f));
    static StandardMaterial3D Roof => Mat(ref _roof, new Color(0.4f, 0.26f, 0.19f));
    static StandardMaterial3D Hay => Mat(ref _hay, new Color(0.84f, 0.72f, 0.36f));
    static StandardMaterial3D Coat => Mat(ref _coat, new Color(0.42f, 0.27f, 0.16f));
    static StandardMaterial3D Mane => Mat(ref _mane, new Color(0.12f, 0.09f, 0.07f));
    static StandardMaterial3D Water => Mat(ref _water, new Color(0.25f, 0.45f, 0.6f), 0.2f);
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.55f, 0.54f, 0.5f));

    /// <summary>Model for the Stall, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        MilitaryRules.Stable or "stable" => Stable(),
        _ => null,
    };

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static void Cyl(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 10)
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

    static Node3D Stable()
    {
        var root = new Node3D();
        // Stable along the back (+Z): floor, back and side walls, front posts, three stalls.
        Box(root, new Vector3(4.84f, 0.1f, 1.9f), WoodDark, new Vector3(0, 0.05f, 0.95f)); // 0.33: inside the side walls (no shared face, no flicker)
        Box(root, new Vector3(4.8f, 2.3f, 0.14f), Wood, new Vector3(0, 1.15f, 1.85f));
        foreach (var x in new[] { -2.38f, 2.38f })
            Box(root, new Vector3(0.14f, 2.3f, 1.8f), Wood, new Vector3(x, 1.15f, 0.98f));
        foreach (var x in new[] { -2.3f, -0.8f, 0.8f, 2.3f })
            Box(root, new Vector3(0.16f, 2.3f, 0.16f), WoodDark, new Vector3(x, 1.15f, 0.1f));
        foreach (var x in new[] { -0.8f, 0.8f })
            Box(root, new Vector3(0.08f, 1.3f, 1.6f), Wood, new Vector3(x, 0.7f, 1.0f)); // stall dividers
        foreach (var x in new[] { -1.55f, 0f, 1.55f })
            Box(root, new Vector3(1.4f, 0.9f, 0.08f), Wood, new Vector3(x, 0.55f, 0.1f)); // half doors
        Box(root, new Vector3(4.8f, 0.14f, 0.16f), WoodDark, new Vector3(0, 2.28f, 0.1f)); // lintel
        // Roof: one slope down to the front, overhanging.
        Box(root, new Vector3(5.2f, 0.12f, 2.5f), Roof, new Vector3(0, 2.55f, 0.95f), new Vector3(-12, 0, 0));
        for (int i = 0; i < 5; i++)
            {
                // 0.40: battens lying on the sloping roof, 2 cm proud (they climbed at another angle than the roof and dipped into its plane: flicker).
                float s = -1.1f + i * 0.55f, tilt = Mathf.DegToRad(12f);
                Box(root, new Vector3(5.22f, 0.06f, 0.08f), WoodDark, new Vector3(0, 2.55f + s * Mathf.Sin(tilt) + 0.05f * Mathf.Cos(tilt), 0.95f + s * Mathf.Cos(tilt) - 0.05f * Mathf.Sin(tilt)), new Vector3(-12, 0, 0));
            }
        // A horse looks over the middle door.
        var head = new Node3D { Position = new Vector3(0f, 1.25f, 0.05f) };
        root.AddChild(head);
        Cyl(head, 0.13f, 0.15f, 0.6f, Coat, new Vector3(0, 0.05f, 0.1f), new Vector3(-35, 0, 0));
        Box(head, new Vector3(0.2f, 0.22f, 0.5f), Coat, new Vector3(0, 0.25f, -0.2f), new Vector3(15, 0, 0));
        Box(head, new Vector3(0.06f, 0.4f, 0.1f), Mane, new Vector3(0, 0.25f, 0.25f), new Vector3(-35, 0, 0));
        foreach (var x in new[] { -0.07f, 0.07f })
            Cyl(head, 0f, 0.04f, 0.14f, Coat, new Vector3(x, 0.44f, -0.02f));
        // Hay inside and a bale outside, a water trough at the side.
        Box(root, new Vector3(1.0f, 0.35f, 0.7f), Hay, new Vector3(-1.55f, 0.27f, 1.4f));
        Box(root, new Vector3(1.0f, 0.35f, 0.7f), Hay, new Vector3(1.55f, 0.27f, 1.4f));
        Box(root, new Vector3(0.8f, 0.45f, 0.55f), Hay, new Vector3(-1.9f, 0.23f, -0.55f), new Vector3(0, 12, 0));
        Box(root, new Vector3(1.3f, 0.4f, 0.45f), Stone, new Vector3(1.7f, 0.2f, -0.6f));
        Box(root, new Vector3(1.15f, 0.04f, 0.32f), Water, new Vector3(1.7f, 0.39f, -0.6f));
        // Paddock fence in front (−Z) with a gap in the middle.
        foreach (var x in new[] { -2.4f, -1.2f, 1.2f, 2.4f })
            Box(root, new Vector3(0.12f, 1.0f, 0.12f), WoodDark, new Vector3(x, 0.5f, -1.9f));
        foreach (var x in new[] { -2.4f, 2.4f })
            Box(root, new Vector3(0.12f, 1.0f, 0.12f), WoodDark, new Vector3(x, 0.5f, -0.95f));
        foreach (var y in new[] { 0.45f, 0.85f })
        {
            Box(root, new Vector3(1.2f, 0.07f, 0.06f), Wood, new Vector3(-1.8f, y, -1.9f));
            Box(root, new Vector3(1.2f, 0.07f, 0.06f), Wood, new Vector3(1.8f, y, -1.9f));
            foreach (var x in new[] { -2.4f, 2.4f })
                Box(root, new Vector3(0.06f, 0.07f, 1.0f), Wood, new Vector3(x, y, -1.42f));
        }
        return root;
    }
}
