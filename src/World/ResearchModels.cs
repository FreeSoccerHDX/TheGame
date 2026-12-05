using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 3D models of the 0.15 research buildings: Kaserne (3×3 timber hall with battlements, a banner and a
// spear rack) and Labor (3×3 stone house with a copper roof, round windows, a chimney and flasks). Same
// conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z.
// Hooked into BuildingModels.Create.
public static class ResearchModels
{
    static StandardMaterial3D _wood, _woodDark, _stone, _stoneDark, _copper, _banner, _glass, _steel, _flask;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.50f, 0.33f, 0.19f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.28f, 0.18f, 0.10f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.60f, 0.59f, 0.56f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.40f, 0.39f, 0.37f));
    static StandardMaterial3D Copper => Mat(ref _copper, new Color(0.78f, 0.47f, 0.25f), 0.55f, 0.4f);
    static StandardMaterial3D Banner => Mat(ref _banner, new Color(0.68f, 0.16f, 0.12f));
    static StandardMaterial3D Glass => Mat(ref _glass, new Color(0.95f, 0.80f, 0.45f), 0.4f);
    static StandardMaterial3D Steel => Mat(ref _steel, new Color(0.70f, 0.72f, 0.76f), 0.35f, 0.7f);
    static StandardMaterial3D Flask => Mat(ref _flask, new Color(0.35f, 0.80f, 0.62f), 0.3f);

    /// <summary>Model for a research building id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        "building.barracks" or "barracks" => Barracks(),
        "building.laboratory" or "laboratory" => Laboratory(),
        _ => null,
    };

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

    // ---------------------------------------------------------------- Kaserne (3×3, about 3 m)

    static Node3D Barracks()
    {
        var root = new Node3D();
        Box(root, new Vector3(2.9f, 0.25f, 2.9f), StoneDark, new Vector3(0, 0.125f, 0));
        const float wallY = 0.25f, wallH = 1.75f, w = 2.6f, d = 2.4f;
        Box(root, new Vector3(w, wallH, d), Wood, new Vector3(0, wallY + wallH / 2, 0));
        foreach (var x in new[] { -w / 2, -w / 6, w / 6, w / 2 })
            Box(root, new Vector3(0.12f, wallH, 0.06f), WoodDark, new Vector3(x, wallY + wallH / 2, -d / 2 - 0.03f));
        // Wide gate at the front.
        Box(root, new Vector3(0.9f, 1.15f, 0.06f), WoodDark, new Vector3(0, wallY + 0.575f, -d / 2 - 0.05f));
        Box(root, new Vector3(0.95f, 0.08f, 0.08f), Steel, new Vector3(0, wallY + 0.6f, -d / 2 - 0.09f));
        // Stone parapet with battlements on the flat roof.
        float roofY = wallY + wallH;
        Box(root, new Vector3(w + 0.2f, 0.14f, d + 0.2f), Stone, new Vector3(0, roofY + 0.07f, 0));
        for (int i = 0; i < 5; i++)
        {
            float x = -w / 2 + i * w / 4;
            Box(root, new Vector3(0.28f, 0.3f, 0.2f), Stone, new Vector3(x, roofY + 0.29f, -d / 2 - 0.02f));
            Box(root, new Vector3(0.28f, 0.3f, 0.2f), Stone, new Vector3(x, roofY + 0.29f, d / 2 + 0.02f));
        }
        for (int i = 1; i < 4; i++)
        {
            float z = -d / 2 + i * d / 4;
            Box(root, new Vector3(0.2f, 0.3f, 0.28f), Stone, new Vector3(-w / 2 - 0.02f, roofY + 0.29f, z));
            Box(root, new Vector3(0.2f, 0.3f, 0.28f), Stone, new Vector3(w / 2 + 0.02f, roofY + 0.29f, z));
        }
        // Flag pole with a red banner.
        Cyl(root, 0.04f, 0.05f, 1.3f, WoodDark, new Vector3(0.8f, roofY + 0.8f, 0.6f), null, 6);
        Box(root, new Vector3(0.6f, 0.38f, 0.03f), Banner, new Vector3(1.12f, roofY + 1.25f, 0.6f));
        // Spear rack beside the gate.
        Box(root, new Vector3(0.7f, 0.08f, 0.08f), WoodDark, new Vector3(-1.0f, 0.75f, -1.45f));
        for (int i = 0; i < 3; i++)
        {
            float x = -1.25f + i * 0.25f;
            Cyl(root, 0.025f, 0.025f, 1.3f, Wood, new Vector3(x, 0.7f, -1.42f), new Vector3(-8, 0, 0), 5);
            Cyl(root, 0f, 0.05f, 0.16f, Steel, new Vector3(x, 1.42f, -1.52f), new Vector3(-8, 0, 0), 4);
        }
        return root;
    }

    // ---------------------------------------------------------------- Labor (3×3, about 3.4 m)

    static Node3D Laboratory()
    {
        var root = new Node3D();
        Box(root, new Vector3(2.9f, 0.25f, 2.9f), StoneDark, new Vector3(0, 0.125f, 0));
        const float wallY = 0.25f, wallH = 1.5f, w = 2.5f, d = 2.3f;
        Box(root, new Vector3(w, wallH, d), Stone, new Vector3(0, wallY + wallH / 2, 0));
        Box(root, new Vector3(w + 0.08f, 0.12f, d + 0.08f), StoneDark, new Vector3(0, wallY + wallH, 0));
        Box(root, new Vector3(0.6f, 1.0f, 0.06f), WoodDark, new Vector3(0, wallY + 0.5f, -d / 2 - 0.03f));
        // Round windows (cylinders turned to face the front and the sides).
        foreach (var x in new[] { -0.8f, 0.8f })
            Cyl(root, 0.2f, 0.2f, 0.05f, Glass, new Vector3(x, wallY + 0.95f, -d / 2 - 0.03f), new Vector3(90, 0, 0), 12);
        foreach (var s in new[] { -1f, 1f })
            Cyl(root, 0.2f, 0.2f, 0.05f, Glass, new Vector3(s * (w / 2 + 0.03f), wallY + 0.95f, 0), new Vector3(0, 0, 90), 12);
        // Copper gable roof.
        float baseY = wallY + wallH + 0.06f, rise = 0.95f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(d + 0.5f, rise, w + 0.4f) },
            MaterialOverride = Copper,
            Position = new Vector3(0, baseY + rise / 2, 0),
            RotationDegrees = new Vector3(0, 90, 0),
        });
        // Chimney with a copper cap.
        Box(root, new Vector3(0.38f, 1.4f, 0.38f), StoneDark, new Vector3(0.75f, baseY + 0.55f, 0.55f));
        Cyl(root, 0.26f, 0.22f, 0.12f, Copper, new Vector3(0.75f, baseY + 1.3f, 0.55f), null, 8);
        // Table with flasks in front.
        Box(root, new Vector3(0.8f, 0.06f, 0.4f), Wood, new Vector3(-0.95f, 0.62f, -1.45f));
        foreach (var x in new[] { -1.3f, -0.6f })
            Box(root, new Vector3(0.06f, 0.6f, 0.06f), WoodDark, new Vector3(x, 0.3f, -1.45f));
        Cyl(root, 0.03f, 0.13f, 0.24f, Flask, new Vector3(-1.1f, 0.77f, -1.45f), null, 10);
        Cyl(root, 0.05f, 0.08f, 0.3f, Glass, new Vector3(-0.8f, 0.8f, -1.45f), null, 8);
        return root;
    }
}
