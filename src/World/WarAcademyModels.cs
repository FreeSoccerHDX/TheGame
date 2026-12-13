using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.37: 3D model of the Kriegsakademie (0.39: 6×6, about 7 m): a stone hall with a slate gable roof, a square corner
// tower with battlements and a red banner, crossed swords in the gable, a drill yard with straw dummies, a weapon rack
// and a map table in front. Same conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z.
// Drawn for 6×6 cells; BuildingSizeRules.ModelScale scales it for other footprints.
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

    /// <summary>A leaded window (frame, glass, cross bars) on a wall facing −Z; yaw 90° / −90° = on a side wall.</summary>
    static void Window(Node3D root, Vector3 at, float yaw = 0f)
    {
        var n = new Node3D { Position = at, RotationDegrees = new Vector3(0, yaw, 0) };
        root.AddChild(n);
        Box(n, new Vector3(0.66f, 1.12f, 0.1f), StoneDark, Vector3.Zero);
        Box(n, new Vector3(0.48f, 0.94f, 0.14f), Glass, Vector3.Zero);
        Box(n, new Vector3(0.05f, 0.95f, 0.17f), WoodDark, Vector3.Zero); // 0.40: 5 mm longer than the glass
        Box(n, new Vector3(0.49f, 0.05f, 0.17f), WoodDark, new Vector3(0, 0.12f, 0));
        Box(n, new Vector3(0.78f, 0.09f, 0.22f), StoneDark, new Vector3(0, -0.6f, 0));
    }

    /// <summary>A straw training dummy on a post, as tall as a figure.</summary>
    static void Dummy(Node3D root, float x, float z, float yaw)
    {
        var n = new Node3D { Position = new Vector3(x, 0.12f, z), RotationDegrees = new Vector3(0, yaw, 0) };
        root.AddChild(n);
        Cyl(n, 0.04f, 0.05f, 1.7f, WoodDark, new Vector3(0, 0.85f, 0), null, 6);
        Box(n, new Vector3(0.9f, 0.08f, 0.08f), WoodDark, new Vector3(0, 1.22f, 0));
        Cyl(n, 0.2f, 0.23f, 0.65f, Straw, new Vector3(0, 1.08f, 0), null, 8);
        Cyl(n, 0.15f, 0.15f, 0.25f, Straw, new Vector3(0, 1.6f, 0), null, 8);
        Cyl(n, 0.13f, 0.13f, 0.04f, Banner, new Vector3(0, 1.1f, -0.22f), new Vector3(90, 0, 0), 12); // the mark to hit
    }

    // 0.39: drawn anew for 6×6 (was 3×3): doors, dummies and tables keep the size of a figure, the hall and the tower grew.
    static Node3D Academy()
    {
        var root = new Node3D();
        // Paved drill yard over the whole footprint, the hall on its plinth at the back, a lane of slabs to the door.
        Box(root, new Vector3(5.9f, 0.12f, 5.9f), StoneDark, new Vector3(0, 0.06f, 0));
        for (int i = 0; i < 3; i++) Box(root, new Vector3(1.3f, 0.04f, 0.5f), Stone, new Vector3(0, 0.13f, -2.62f + i * 0.56f));
        const float wallY = 0.35f, wallH = 2.8f, w = 4.6f, d = 3.7f, hallX = 0.45f, hallZ = 0.95f;
        const float front = hallZ - d / 2; // −0.9
        Box(root, new Vector3(w + 0.2f, 0.35f, d + 0.2f), StoneDark, new Vector3(hallX, 0.175f, hallZ));
        Box(root, new Vector3(w, wallH, d), Stone, new Vector3(hallX, wallY + wallH / 2, hallZ));
        // Buttresses at the corners and between the side windows, a cornice under the roof.
        foreach (var x in new[] { hallX - w / 2, hallX + w / 2 })
            foreach (var z in new[] { front + 0.07f, hallZ, hallZ + d / 2 - 0.05f })
                Box(root, new Vector3(0.26f, wallH, 0.3f), StoneDark, new Vector3(x, wallY + wallH / 2, z));
        Box(root, new Vector3(w + 0.22f, 0.16f, d + 0.22f), StoneDark, new Vector3(hallX, wallY + wallH, hallZ));
        // Slate gable roof (ridge along Z) with a ridge beam.
        const float baseY = wallY + wallH + 0.08f, rise = 1.75f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(w + 0.5f, rise, d + 0.4f) },
            MaterialOverride = Slate,
            Position = new Vector3(hallX, baseY + rise / 2, hallZ),
        });
        Box(root, new Vector3(0.16f, 0.12f, d + 0.5f), WoodDark, new Vector3(hallX, baseY + rise, hallZ));
        // Arched double door in the middle of the footprint (where the entrance cells are), two steps, banners beside it.
        Box(root, new Vector3(1.6f, 0.12f, 0.75f), Stone, new Vector3(0, 0.18f, front - 0.4f));
        Box(root, new Vector3(1.6f, 0.21f, 0.4f), Stone, new Vector3(0, 0.225f, front - 0.22f)); // 0.40: 2 cm below the plinth (was in its plane)
        Box(root, new Vector3(1.4f, 1.75f, 0.12f), StoneDark, new Vector3(0, wallY + 0.875f, front - 0.04f));
        Cyl(root, 0.7f, 0.7f, 0.12f, StoneDark, new Vector3(0, wallY + 1.7f, front - 0.04f), new Vector3(90, 0, 0), 18);
        Box(root, new Vector3(1.1f, 1.7f, 0.1f), WoodDark, new Vector3(0, wallY + 0.85f, front - 0.09f));
        Cyl(root, 0.55f, 0.55f, 0.1f, WoodDark, new Vector3(0, wallY + 1.7f, front - 0.09f), new Vector3(90, 0, 0), 18);
        Box(root, new Vector3(0.04f, 2.1f, 0.03f), StoneDark, new Vector3(0, wallY + 1.1f, front - 0.15f)); // gap between the wings
        foreach (var x in new[] { -0.3f, 0.3f })
            foreach (var y in new[] { 0.45f, 1.35f })
                Box(root, new Vector3(0.42f, 0.07f, 0.03f), Steel, new Vector3(x, wallY + y, front - 0.15f)); // iron bands
        foreach (var x in new[] { -0.12f, 0.12f })
            Cyl(root, 0.05f, 0.05f, 0.06f, Gold, new Vector3(x, wallY + 0.9f, front - 0.17f), new Vector3(90, 0, 0), 10);
        Box(root, new Vector3(0.42f, 1.35f, 0.04f), Banner, new Vector3(1.05f, wallY + 1.75f, front - 0.06f));
        Box(root, new Vector3(0.54f, 0.06f, 0.08f), WoodDark, new Vector3(1.05f, wallY + 2.45f, front - 0.06f));
        Window(root, new Vector3(1.95f, wallY + 1.55f, front));
        foreach (var z in new[] { hallZ - 0.92f, hallZ + 0.92f })
        {
            Window(root, new Vector3(hallX + w / 2, wallY + 1.55f, z), 90f);
            Window(root, new Vector3(hallX - w / 2, wallY + 1.55f, z), 90f);
        }
        // Crossed swords with a round shield in the gable.
        float swX = hallX, swY = baseY + 0.62f, swZ = hallZ - (d + 0.4f) / 2 - 0.04f;
        Cyl(root, 0.36f, 0.36f, 0.08f, Banner, new Vector3(swX, swY, swZ), new Vector3(90, 0, 0), 18);
        Cyl(root, 0.13f, 0.13f, 0.12f, Gold, new Vector3(swX, swY, swZ - 0.02f), new Vector3(90, 0, 0), 12);
        foreach (var s in new[] { -1f, 1f })
        {
            var sword = new Node3D { Position = new Vector3(swX, swY, swZ - 0.08f - 0.01f * s), RotationDegrees = new Vector3(0, 0, 42 * s) };
            root.AddChild(sword);
            Box(sword, new Vector3(0.07f, 0.95f, 0.03f), Steel, new Vector3(0, 0.1f, 0));
            Box(sword, new Vector3(0.26f, 0.06f, 0.05f), Gold, new Vector3(0, -0.38f, 0));
            Box(sword, new Vector3(0.05f, 0.18f, 0.05f), WoodDark, new Vector3(0, -0.5f, 0));
        }
        // Square corner tower (front left) with string courses, arrow slits, battlements and a flag.
        const float tx = -1.95f, tz = -1.45f, tw = 1.5f, th = 4.85f;
        Box(root, new Vector3(tw + 0.2f, 0.4f, tw + 0.2f), StoneDark, new Vector3(tx, 0.2f, tz));
        Box(root, new Vector3(tw, th, tw), Stone, new Vector3(tx, wallY + th / 2, tz));
        foreach (var y in new[] { 1.75f, 3.35f })
            Box(root, new Vector3(tw + 0.1f, 0.1f, tw + 0.1f), StoneDark, new Vector3(tx, wallY + y, tz));
        Box(root, new Vector3(tw + 0.24f, 0.2f, tw + 0.24f), StoneDark, new Vector3(tx, wallY + th + 0.1f, tz));
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++)
            {
                if (i is 1 or 2 && j is 1 or 2) continue;
                float off = (tw + 0.24f - 0.26f) / 3f, o0 = -(tw + 0.24f) / 2 + 0.13f;
                Box(root, new Vector3(0.26f, 0.36f, 0.26f), Stone, new Vector3(tx + o0 + i * off, wallY + th + 0.38f, tz + o0 + j * off));
            }
        foreach (var y in new[] { 2.55f, 4.1f })
        {
            Box(root, new Vector3(0.16f, 0.6f, 0.06f), WoodDark, new Vector3(tx, wallY + y, tz - tw / 2 - 0.01f));
            Box(root, new Vector3(0.06f, 0.6f, 0.16f), WoodDark, new Vector3(tx - tw / 2 - 0.01f, wallY + y, tz));
            Box(root, new Vector3(0.06f, 0.6f, 0.16f), WoodDark, new Vector3(tx + tw / 2 + 0.01f, wallY + y, tz));
        }
        Cyl(root, 0.04f, 0.05f, 1.7f, WoodDark, new Vector3(tx, wallY + th + 0.95f, tz), null, 6);
        Box(root, new Vector3(0.9f, 0.55f, 0.04f), Banner, new Vector3(tx + 0.47f, wallY + th + 1.47f, tz));
        Box(root, new Vector3(0.22f, 0.22f, 0.09f), Gold, new Vector3(tx + 0.47f, wallY + th + 1.47f, tz)); // clearly thicker than the flag (z-fight)
        // Drill yard (front right): two straw dummies, a weapon rack at the hall, a map table.
        Dummy(root, 1.25f, -2.35f, -8f);
        Dummy(root, 2.4f, -2.3f, 10f);
        const float rx = 2.15f, rz = -1.2f;
        foreach (var x in new[] { rx - 0.5f, rx + 0.5f })
            Box(root, new Vector3(0.08f, 0.95f, 0.08f), WoodDark, new Vector3(x, 0.6f, rz));
        foreach (var y in new[] { 0.45f, 0.95f })
            Box(root, new Vector3(1.1f, 0.07f, 0.1f), Wood, new Vector3(rx, y, rz));
        for (int i = 0; i < 4; i++)
        {
            float x = rx - 0.36f + i * 0.24f;
            Box(root, new Vector3(0.05f, 1.05f, 0.03f), Steel, new Vector3(x, 0.75f, rz - 0.08f));
            Box(root, new Vector3(0.16f, 0.05f, 0.05f), Gold, new Vector3(x, 1.02f, rz - 0.08f));
        }
        const float mx = -1.5f, mz = -2.62f;
        Box(root, new Vector3(0.95f, 0.07f, 0.45f), Wood, new Vector3(mx, 0.9f, mz));
        foreach (var x in new[] { mx - 0.4f, mx + 0.4f })
            Box(root, new Vector3(0.08f, 0.78f, 0.36f), WoodDark, new Vector3(x, 0.5f, mz));
        Box(root, new Vector3(0.74f, 0.014f, 0.34f), Paper, new Vector3(mx, 0.945f, mz));
        Cyl(root, 0.0f, 0.05f, 0.14f, Banner, new Vector3(mx + 0.15f, 1.01f, mz - 0.04f), null, 6);
        Cyl(root, 0.0f, 0.05f, 0.14f, Gold, new Vector3(mx - 0.18f, 1.01f, mz + 0.06f), null, 6);
        return root;
    }
}
