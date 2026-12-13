using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.36 Holzfällerhütte (agent F): a small log hut with a chopping block, an axe in it and a stack of logs.
// 0.38: a door in the front wall (frame, half-open plank door, stone step) – front = −Z like every building model.
public static class WoodcutterModels
{
    static StandardMaterial3D _log, _bark, _roof, _iron, _frame, _dark, _step;

    static StandardMaterial3D Mat(ref StandardMaterial3D m, Color c, float rough = 0.9f) =>
        m ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    /// <summary>Model of the woodcutter hut, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is ForestryRules.WoodcutterHut or "woodcutter_hut" ? Hut() : null;

    static Node3D Hut()
    {
        var log = Mat(ref _log, new Color(0.55f, 0.38f, 0.22f));
        var bark = Mat(ref _bark, new Color(0.36f, 0.25f, 0.15f));
        var roof = Mat(ref _roof, new Color(0.30f, 0.22f, 0.16f));
        var iron = Mat(ref _iron, new Color(0.55f, 0.57f, 0.60f), 0.4f);
        var root = new Node3D();
        // 0.39: drawn anew for 4×4 (was 2×2). Walls of stacked logs (front and back run along X, sides along Z) on a row of
        // field stones. The front wall (−Z, the side EntranceRules keeps free) has a door a figure fits through in the
        // middle; the top logs are the lintel.
        var stone = Mat(ref _step, new Color(0.47f, 0.46f, 0.43f));
        var dark = Mat(ref _dark, new Color(0.10f, 0.07f, 0.05f), 1f);
        var frame = Mat(ref _frame, new Color(0.42f, 0.29f, 0.17f));
        const float w = 3.0f, zf = -0.75f, zb = 1.55f, r = 0.14f, doorHalf = 0.5f, baseY = 0.15f;
        const float zm = (zf + zb) / 2, depth = zb - zf;
        Box(root, new Vector3(w + 0.3f, baseY, depth + 0.3f), stone, new Vector3(0, baseY / 2, zm));
        const int rows = 8;
        for (int i = 0; i < rows; i++)
        {
            float y = baseY + r + i * 2 * r * 0.95f;
            if (i < rows - 1)
            {
                float len = w / 2 + 0.2f - doorHalf; // from the door post to the outer end
                Cyl(root, r, len, bark, new Vector3(-(doorHalf + len * 0.5f), y, zf), new Vector3(0, 0, 90));
                Cyl(root, r, len, bark, new Vector3(doorHalf + len * 0.5f, y, zf), new Vector3(0, 0, 90));
            }
            else Cyl(root, r, w + 0.4f, bark, new Vector3(0, y, zf), new Vector3(0, 0, 90));
            Cyl(root, r, w + 0.4f, bark, new Vector3(0, y, zb), new Vector3(0, 0, 90));
            if (i == rows - 1) continue;
            foreach (var x in new[] { -w / 2, w / 2 })
                Cyl(root, r, depth + 0.4f, log, new Vector3(x, y + r, zm), new Vector3(90, 0, 0));
        }
        const float top = baseY + rows * 2 * r * 0.95f; // about 2.3 m
        // Door: a frame of squared posts and a lintel board, a dark opening, the plank door standing half open, a step.
        foreach (var x in new[] { -doorHalf, doorHalf })
            Box(root, new Vector3(0.12f, 1.95f, 0.34f), frame, new Vector3(x, baseY + 0.97f, zf - 0.04f));
        Box(root, new Vector3(doorHalf * 2f + 0.3f, 0.13f, 0.38f), frame, new Vector3(0, baseY + 1.95f, zf - 0.04f));
        Box(root, new Vector3(doorHalf * 2f - 0.1f, 1.9f, 0.03f), dark, new Vector3(0, baseY + 0.95f, zf + 0.1f)); // the room behind the door
        var door = new Node3D { Name = "Door", Position = new Vector3(doorHalf - 0.07f, baseY, zf - 0.2f), RotationDegrees = new Vector3(0, -60, 0) };
        root.AddChild(door);
        for (int k = 0; k < 4; k++) Box(door, new Vector3(0.2f, 1.82f, 0.05f), log, new Vector3(-0.11f - k * 0.21f, 0.94f, 0));
        foreach (var y in new[] { 0.35f, 1.5f })
            Box(door, new Vector3(0.82f, 0.11f, 0.05f), bark, new Vector3(-0.435f, y, -0.03f)); // 0.40: not flush with the planks' edge
        Box(door, new Vector3(0.06f, 0.14f, 0.08f), iron, new Vector3(-0.76f, 0.95f, -0.05f)); // handle
        Box(root, new Vector3(1.15f, 0.1f, 0.4f), stone, new Vector3(0, 0.05f, zf - 0.45f)); // stone step
        // A shuttered window in each side wall, a hung two-man saw on the front wall.
        foreach (var s in new[] { -1f, 1f })
        {
            Box(root, new Vector3(0.36f, 0.62f, 0.7f), frame, new Vector3(s * w / 2, 1.4f, zm));
            Box(root, new Vector3(0.4f, 0.46f, 0.54f), dark, new Vector3(s * w / 2, 1.4f, zm));
            Box(root, new Vector3(0.05f, 0.5f, 0.3f), log, new Vector3(s * (w / 2 + 0.21f), 1.4f, zm + 0.52f));
        }
        Box(root, new Vector3(0.8f, 0.14f, 0.02f), iron, new Vector3(-1.08f, 1.55f, zf - r - 0.03f), new Vector3(0, 0, 8));
        foreach (var x in new[] { -0.42f, 0.42f })
            Box(root, new Vector3(0.06f, 0.24f, 0.05f), log, new Vector3(-1.08f + x, 1.6f + x * 0.14f, zf - r - 0.03f));
        // A pitched roof (ridge along X) of two board slopes with battens, log gables and a ridge beam.
        const float pitch = 35f, over = 0.4f;
        float run = depth / 2 + over, rad = Mathf.DegToRad(pitch), slope = run / Mathf.Cos(rad), rise = depth / 2 * Mathf.Tan(rad);
        foreach (var s in new[] { -1f, 1f })
        {
            var side = new Node3D { Position = new Vector3(0, top + rise + 0.06f, zm), RotationDegrees = new Vector3(s * pitch, 0, 0) };
            root.AddChild(side);
            Box(side, new Vector3(w + 0.75f, 0.1f, slope), roof, new Vector3(0, 0, s * slope / 2));
            for (int k = 0; k < 3; k++)
                Box(side, new Vector3(w + 0.8f, 0.05f, 0.1f), bark, new Vector3(0, 0.07f, s * (0.35f + k * slope / 3.2f)));
        }
        Cyl(root, 0.1f, w + 0.95f, log, new Vector3(0, top + rise + 0.13f, zm), new Vector3(0, 0, 90));
        for (int k = 0; k < 5; k++)
        {
            float len = depth + 0.15f - k * (depth / 4.6f);
            foreach (var x in new[] { -w / 2, w / 2 })
                Cyl(root, r * 0.95f, len, log, new Vector3(x, top + 0.02f + k * rise / 5.2f, zm), new Vector3(90, 0, 0));
        }
        // Chopping block with an axe at the front, right of the door; split wood beside it.
        Cyl(root, 0.3f, 0.5f, log, new Vector3(1.25f, 0.25f, -1.5f));
        Box(root, new Vector3(0.06f, 0.75f, 0.06f), bark, new Vector3(1.32f, 0.85f, -1.5f), new Vector3(0, 0, -20));
        Box(root, new Vector3(0.28f, 0.17f, 0.05f), iron, new Vector3(1.2f, 0.56f, -1.5f), new Vector3(0, 0, -20));
        for (int k = 0; k < 3; k++)
            Box(root, new Vector3(0.14f, 0.12f, 0.4f), log, new Vector3(0.75f + k * 0.2f, 0.06f, -1.85f + (k % 2) * 0.08f), new Vector3(0, 20 * k, 0));
        // Stack of logs left of the door between two stakes.
        for (int row = 0; row < 3; row++)
            for (int k = 0; k < 3 - row; k++)
                Cyl(root, 0.15f, 0.95f, row % 2 == 0 ? log : bark, new Vector3(-1.62f + k * 0.31f + row * 0.155f, 0.15f + row * 0.26f, -1.45f), new Vector3(90, 0, 0));
        foreach (var x in new[] { -1.84f, -0.78f })
            Box(root, new Vector3(0.07f, 0.8f, 0.07f), bark, new Vector3(x, 0.4f, -1.45f));
        return root;
    }

    static void Cyl(Node3D parent, float r, float h, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = h, RadialSegments = 7 },
            MaterialOverride = mat, Position = pos, RotationDegrees = rotDeg ?? Vector3.Zero,
        });

    static void Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
        parent.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos, RotationDegrees = rotDeg ?? Vector3.Zero });
}
