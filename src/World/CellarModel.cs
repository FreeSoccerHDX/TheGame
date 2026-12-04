using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Model of a cellar entrance (building.cellar): a frame around the opening at ground level,
/// stairs down towards −Z (local, rotation 0) and the room below (floor, walls, ceiling beams and
/// a lamp). Origin = ground at the stairs' upper end; the room floor lies LevelRules.Height below.
/// </summary>
public static class CellarModel
{
    static StandardMaterial3D _wood, _dark, _stone, _floor;
    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f };
    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.62f, 0.45f, 0.27f));
    static StandardMaterial3D Dark => Mat(ref _dark, new Color(0.38f, 0.25f, 0.14f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.52f, 0.50f, 0.47f));
    static StandardMaterial3D Floor => Mat(ref _floor, new Color(0.42f, 0.36f, 0.30f));

    static void Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, float rotXDeg = 0f) =>
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = mat,
            Position = pos,
            RotationDegrees = new Vector3(rotXDeg, 0, 0),
        });

    public static Node3D Create(BuildingDef def)
    {
        var root = new Node3D();
        int w = def.SizeX, d = def.SizeZ;
        float h = LevelRules.Height;
        var room = CellarRules.Room(new Footprint(0, 0, w, d), 0);
        // Room bounds relative to the footprint centre.
        float x0 = room.X0 - w / 2f, x1 = room.X1 - w / 2f, z0 = room.Z0 - d / 2f, z1 = room.Z1 - d / 2f;
        float rw = x1 - x0, rd = z1 - z0, cx = (x0 + x1) / 2f, cz = (z0 + z1) / 2f;
        const float t = 0.2f;

        // Frame around the opening (ground level).
        foreach (float x in new[] { -w / 2f - 0.08f, w / 2f + 0.08f })
            Box(root, new Vector3(0.16f, 0.14f, d + 0.32f), Dark, new Vector3(x, 0.07f, 0));
        foreach (float z in new[] { -d / 2f - 0.08f, d / 2f + 0.08f })
            Box(root, new Vector3(w + 0.32f, 0.14f, 0.16f), Dark, new Vector3(0, 0.07f, z));

        // Stairs down towards −Z.
        float len = Mathf.Sqrt(d * d + h * h);
        float angle = -Mathf.RadToDeg(Mathf.Atan2(h, d));
        foreach (float x in new[] { -w / 2f + 0.06f, w / 2f - 0.06f })
            Box(root, new Vector3(0.08f, 0.22f, len), Dark, new Vector3(x, -h / 2f - 0.1f, 0), angle);
        int steps = Mathf.Max(3, Mathf.RoundToInt(h / 0.22f));
        float run = d / (float)steps;
        for (int i = 1; i <= steps; i++)
            Box(root, new Vector3(w - 0.14f, 0.06f, run + 0.05f), Wood, new Vector3(0, -h * i / steps + 0.0f, d / 2f - run * (i - 0.5f)));

        // Room: floor, four walls, ceiling beams, lamp.
        Box(root, new Vector3(rw, t, rd), Floor, new Vector3(cx, -h - t / 2f, cz));
        Box(root, new Vector3(rw + 2 * t, h, t), Stone, new Vector3(cx, -h / 2f, z0 - t / 2f));
        Box(root, new Vector3(rw + 2 * t, h, t), Stone, new Vector3(cx, -h / 2f, z1 + t / 2f));
        Box(root, new Vector3(t, h, rd), Stone, new Vector3(x0 - t / 2f, -h / 2f, cz));
        Box(root, new Vector3(t, h, rd), Stone, new Vector3(x1 + t / 2f, -h / 2f, cz));
        for (float z = z0 + 0.9f; z < z1 - 0.4f; z += 1.6f)
            Box(root, new Vector3(rw, 0.16f, 0.14f), Dark, new Vector3(cx, -0.25f, z));
        float lz = (z0 + (-d / 2f)) / 2f;
        Box(root, new Vector3(0.12f, 0.18f, 0.12f), Mat(ref _lamp, new Color(1f, 0.85f, 0.5f)), new Vector3(cx, -0.45f, lz));
        root.AddChild(new OmniLight3D
        {
            Position = new Vector3(cx, -0.7f, lz),
            LightColor = new Color(1f, 0.82f, 0.55f),
            LightEnergy = 1.6f,
            OmniRange = 6f,
            ShadowEnabled = false,
        });
        return root;
    }

    static StandardMaterial3D _lamp;
}
