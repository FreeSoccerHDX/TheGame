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
        // Walls of stacked logs (front and back run along X, sides along Z). 0.38 (playtest "kein Eingang"): the front
        // wall (−Z, the side EntranceRules keeps free) has a door opening in the middle; the top log is the lintel.
        const float doorHalf = 0.24f;
        for (int i = 0; i < 5; i++)
        {
            float y = 0.12f + i * 0.24f;
            if (i < 4)
            {
                float len = 0.8f - doorHalf; // from the door post to the outer end
                Cyl(root, 0.12f, len, bark, new Vector3(-(doorHalf + len * 0.5f), y, -0.55f), new Vector3(0, 0, 90));
                Cyl(root, 0.12f, len, bark, new Vector3(doorHalf + len * 0.5f, y, -0.55f), new Vector3(0, 0, 90));
            }
            else Cyl(root, 0.12f, 1.6f, bark, new Vector3(0, y, -0.55f), new Vector3(0, 0, 90));
            Cyl(root, 0.12f, 1.6f, bark, new Vector3(0, y, 0.65f), new Vector3(0, 0, 90));
            Cyl(root, 0.12f, 1.3f, log, new Vector3(-0.7f, y + 0.12f, 0.05f), new Vector3(90, 0, 0));
            Cyl(root, 0.12f, 1.3f, log, new Vector3(0.7f, y + 0.12f, 0.05f), new Vector3(90, 0, 0));
        }
        // Door: a frame of squared posts and a lintel board, a dark opening, the plank door standing half open, a step.
        var frame = Mat(ref _frame, new Color(0.42f, 0.29f, 0.17f));
        var dark = Mat(ref _dark, new Color(0.10f, 0.07f, 0.05f), 1f);
        Box(root, new Vector3(0.09f, 1.0f, 0.12f), frame, new Vector3(-doorHalf, 0.5f, -0.62f));
        Box(root, new Vector3(0.09f, 1.0f, 0.12f), frame, new Vector3(doorHalf, 0.5f, -0.62f));
        Box(root, new Vector3(doorHalf * 2f + 0.2f, 0.09f, 0.14f), frame, new Vector3(0, 1.0f, -0.62f));
        Box(root, new Vector3(doorHalf * 2f - 0.06f, 0.94f, 0.02f), dark, new Vector3(0, 0.49f, -0.47f)); // the room behind the door
        var door = new Node3D { Name = "Door", Position = new Vector3(doorHalf - 0.05f, 0, -0.62f), RotationDegrees = new Vector3(0, -55, 0) };
        root.AddChild(door);
        for (int k = 0; k < 3; k++) Box(door, new Vector3(0.13f, 0.9f, 0.04f), log, new Vector3(-0.07f - k * 0.135f, 0.48f, 0));
        Box(door, new Vector3(0.38f, 0.07f, 0.05f), bark, new Vector3(-0.21f, 0.75f, -0.01f));
        Box(door, new Vector3(0.38f, 0.07f, 0.05f), bark, new Vector3(-0.21f, 0.22f, -0.01f));
        Box(door, new Vector3(0.05f, 0.05f, 0.05f), iron, new Vector3(-0.36f, 0.5f, -0.04f)); // handle
        Box(root, new Vector3(0.62f, 0.07f, 0.26f), Mat(ref _step, new Color(0.47f, 0.46f, 0.43f)), new Vector3(0, 0.035f, -0.78f)); // stone step
        // A pitched roof of two boards.
        Box(root, new Vector3(1.9f, 0.08f, 0.85f), roof, new Vector3(0, 1.5f, -0.2f), new Vector3(-28, 0, 0));
        Box(root, new Vector3(1.9f, 0.08f, 0.85f), roof, new Vector3(0, 1.5f, 0.3f), new Vector3(28, 0, 0));
        // Chopping block with an axe at the front, right of the door.
        Cyl(root, 0.2f, 0.35f, log, new Vector3(0.6f, 0.17f, -0.92f));
        Box(root, new Vector3(0.05f, 0.5f, 0.05f), bark, new Vector3(0.6f, 0.55f, -0.92f), new Vector3(0, 0, 20));
        Box(root, new Vector3(0.18f, 0.12f, 0.03f), iron, new Vector3(0.53f, 0.38f, -0.92f));
        // Stack of logs left of the door.
        for (int i = 0; i < 3; i++)
            Cyl(root, 0.1f, 0.9f, log, new Vector3(-0.76f + i * 0.2f, 0.1f, -0.95f), new Vector3(90, 0, 0));
        Cyl(root, 0.1f, 0.9f, log, new Vector3(-0.66f, 0.28f, -0.95f), new Vector3(90, 0, 0));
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
