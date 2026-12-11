using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.37: 3D model of the Kriegsakademie (3×3, about 3.6 m): a stone hall with a slate gable roof, a square corner
// tower with battlements and a red banner, crossed swords over the door, a map table and a straw training dummy
// in front. Same conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z.
// Built for 3×3 cells; BuildingView/K's size rules scale it with the footprint.
public static class WarAcademyModels
{
    static StandardMaterial3D _wood, _woodDark, _stone, _stoneDark, _slate, _banner, _steel, _gold, _straw, _paper, _glass;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.50f, 0.33f, 0.19f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.28f, 0.18f, 0.10f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.66f, 0.63f, 0.57f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.42f, 0.40f, 0.37f));
    static StandardMaterial3D Slate => Mat(ref _slate, new Color(0.24f, 0.27f, 0.33f), 0.7f);
    static StandardMaterial3D Banner => Mat(ref _banner, new Color(0.70f, 0.14f, 0.12f));
    static StandardMaterial3D Steel => Mat(ref _steel, new Color(0.74f, 0.76f, 0.80f), 0.3f, 0.75f);
    static StandardMaterial3D Gold => Mat(ref _gold, new Color(0.90f, 0.72f, 0.28f), 0.4f, 0.6f);
    static StandardMaterial3D Straw => Mat(ref _straw, new Color(0.86f, 0.73f, 0.40f));
    static StandardMaterial3D Paper => Mat(ref _paper, new Color(0.90f, 0.85f, 0.70f));
    static StandardMaterial3D Glass => Mat(ref _glass, new Color(0.95f, 0.80f, 0.45f), 0.4f);

    /// <summary>Model for the Kriegsakademie id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        WarAcademyRules.WarAcademy or "war_academy" => Academy(),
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

    static Node3D Academy()
    {
        var root = new Node3D();
        // Plinth and hall.
        Box(root, new Vector3(2.9f, 0.22f, 2.9f), StoneDark, new Vector3(0, 0.11f, 0));
        const float wallY = 0.22f, wallH = 1.6f, w = 2.0f, d = 2.2f, hallX = 0.3f;
        Box(root, new Vector3(w, wallH, d), Stone, new Vector3(hallX, wallY + wallH / 2, 0.1f));
        Box(root, new Vector3(w + 0.08f, 0.1f, d + 0.08f), StoneDark, new Vector3(hallX, wallY + wallH, 0.1f));
        // Slate gable roof (ridge along Z) with a gable front.
        float baseY = wallY + wallH + 0.05f, rise = 0.9f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(w + 0.35f, rise, d + 0.35f) },
            MaterialOverride = Slate,
            Position = new Vector3(hallX, baseY + rise / 2, 0.1f),
        });
        float front = 0.1f - d / 2;
        // Arched door (dark wood) with a stone frame and two windows.
        Box(root, new Vector3(0.7f, 1.05f, 0.08f), StoneDark, new Vector3(hallX, wallY + 0.525f, front - 0.03f));
        Box(root, new Vector3(0.52f, 0.95f, 0.06f), WoodDark, new Vector3(hallX, wallY + 0.475f, front - 0.07f));
        Cyl(root, 0.26f, 0.26f, 0.06f, WoodDark, new Vector3(hallX, wallY + 0.95f, front - 0.07f), new Vector3(90, 0, 0), 12);
        foreach (var x in new[] { hallX - 0.65f, hallX + 0.65f })
            Box(root, new Vector3(0.24f, 0.42f, 0.05f), Glass, new Vector3(x, wallY + 1.05f, front - 0.03f));
        // Crossed swords with a round shield over the door.
        float swY = wallY + 1.42f, swZ = front - 0.1f;
        Cyl(root, 0.2f, 0.2f, 0.05f, Banner, new Vector3(hallX, swY, swZ + 0.02f), new Vector3(90, 0, 0), 14);
        Cyl(root, 0.08f, 0.08f, 0.06f, Gold, new Vector3(hallX, swY, swZ - 0.01f), new Vector3(90, 0, 0), 10);
        Box(root, new Vector3(0.05f, 0.62f, 0.03f), Steel, new Vector3(hallX, swY, swZ - 0.04f), new Vector3(0, 0, 40));
        Box(root, new Vector3(0.05f, 0.62f, 0.03f), Steel, new Vector3(hallX, swY, swZ - 0.04f), new Vector3(0, 0, -40));
        // Square corner tower (front left) with battlements and a banner.
        const float tx = -0.95f, tz = -0.75f, tw = 0.85f, th = 2.9f;
        Box(root, new Vector3(tw, th, tw), Stone, new Vector3(tx, wallY + th / 2, tz));
        Box(root, new Vector3(tw + 0.12f, 0.12f, tw + 0.12f), StoneDark, new Vector3(tx, wallY + th + 0.06f, tz));
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                if (i == 1 && j == 1) continue;
                float x = tx - tw / 2 + 0.06f + i * (tw - 0.12f) / 2, z = tz - tw / 2 + 0.06f + j * (tw - 0.12f) / 2;
                Box(root, new Vector3(0.18f, 0.22f, 0.18f), Stone, new Vector3(x, wallY + th + 0.23f, z));
            }
        Box(root, new Vector3(0.18f, 0.32f, 0.05f), WoodDark, new Vector3(tx, wallY + 1.6f, tz - tw / 2 - 0.02f)); // arrow slit
        Cyl(root, 0.035f, 0.045f, 1.1f, WoodDark, new Vector3(tx, wallY + th + 0.6f, tz), null, 6);
        Box(root, new Vector3(0.55f, 0.34f, 0.03f), Banner, new Vector3(tx + 0.3f, wallY + th + 0.95f, tz));
        Box(root, new Vector3(0.14f, 0.14f, 0.07f), Gold, new Vector3(tx + 0.3f, wallY + th + 0.95f, tz)); // 0.37: clearly thicker than the banner (z-fight)
        // Map table in front (right) with a paper map and a red marker.
        float mx = 0.95f, mz = -1.3f;
        Box(root, new Vector3(0.7f, 0.06f, 0.42f), Wood, new Vector3(mx, 0.62f, mz));
        foreach (var x in new[] { mx - 0.3f, mx + 0.3f })
            Box(root, new Vector3(0.06f, 0.6f, 0.06f), WoodDark, new Vector3(x, 0.3f, mz));
        Box(root, new Vector3(0.56f, 0.012f, 0.32f), Paper, new Vector3(mx, 0.66f, mz));
        Cyl(root, 0.0f, 0.04f, 0.1f, Banner, new Vector3(mx + 0.1f, 0.71f, mz - 0.05f), null, 6);
        // Straw training dummy (front left, beside the tower).
        float dx = -0.25f, dz = -1.3f;
        Cyl(root, 0.03f, 0.03f, 1.2f, WoodDark, new Vector3(dx, 0.6f, dz), null, 6);
        Box(root, new Vector3(0.6f, 0.06f, 0.06f), WoodDark, new Vector3(dx, 0.95f, dz));
        Cyl(root, 0.15f, 0.17f, 0.5f, Straw, new Vector3(dx, 0.85f, dz), null, 8);
        Cyl(root, 0.11f, 0.11f, 0.18f, Straw, new Vector3(dx, 1.22f, dz), null, 8);
        return root;
    }
}
