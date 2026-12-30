using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 905.</summary>
    static Func<Look, Node3D> WoodcutterRise => WoodcutterLevels;

    static readonly StandardMaterial3D WoodcutterShutter = C(0.62f, 0.22f, 0.16f);
    static readonly StandardMaterial3D[] WoodcutterBrown = { C(0.44f, 0.29f, 0.19f), C(0.38f, 0.25f, 0.16f), C(0.50f, 0.34f, 0.22f) };

    /// <summary>
    /// The woodcutter (4 × 4): log walls, trunks and saws. I: a low log cabin with one pile. II: a higher cabin with a chimney and an
    /// open sawing shed. III: a two-storeyed lodge of stone and logs, its gable to the front with a hoist, and a sawing hall with a
    /// big circular saw. The door stands half open (node "Door").
    /// </summary>
    static Node3D WoodcutterLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(905);
        Box(root, 3.9f, 0.04f, 3.9f, Soil, new Vector3(0, 0.02f, 0));
        if (k.Step <= 0) WoodcutterOne(root, rng);
        else if (k.Step == 1) WoodcutterTwo(root, rng);
        else WoodcutterThree(root, rng);
        return root;
    }

    static void WoodcutterOne(Node3D root, Random rng)
    {
        const float w = 2.2f, d = 1.7f, x = -0.2f, z = 0.6f, y = 0.12f, h = 1.66f, front = z - d / 2;
        WoodcutterFoot(root, x, z, w, d, 0.2f, rng);
        LogWalls(Group(root, new Vector3(x, 0, z)), w, d, y, h, 6, 0.36f, rng);
        Gable(Group(root, new Vector3(x, 0, z)), w, d, y + h, 0.8f, 0.24f, 0.24f, 4, 0.5f, 0.07f, WoodcutterBrown, Boards[2], WoodLight, rng, 0.2f);
        WoodcutterDoor(root, 0.1f, y, front - 0.14f, 0.7f, 1.2f);
        Window(Group(root, new Vector3(-0.82f, y, front - 0.12f)), 0, 0.88f, 0.3f, 0.34f);
        WoodcutterBlock(root, new Vector3(1.4f, 0.03f, -1.0f), rng);
        WoodcutterPile(root, new Vector3(-1.3f, 0.03f, -1.15f), 3, 0.14f, 1.0f, rng);
    }

    static void WoodcutterTwo(Node3D root, Random rng)
    {
        const float w = 2.3f, d = 2.2f, x = -0.56f, z = 0.55f, y = 0.16f, h = 2.0f, front = z - d / 2;
        WoodcutterFoot(root, x, z, w, d, 0.24f, rng);
        LogWalls(Group(root, new Vector3(x, 0, z)), w, d, y, h, 8, 0.36f, rng);
        Gable(Group(root, new Vector3(x, 0, z)), w, d, y + h, 1.3f, 0.2f, 0.26f, 7, 0.34f, 0.065f, WoodcutterBrown, Boards[2], WoodLight, rng, 0.24f);
        Chimney(root, new Vector3(x - 0.7f, y + h + 0.45f, z + 0.5f), 0.44f, 1.35f, Masonry, rng);
        WoodcutterDoor(root, -0.2f, y, front - 0.15f, 0.8f, 1.6f);
        Window(Group(root, new Vector3(-1.2f, y, front - 0.12f)), 0, 1.1f, 0.36f, 0.44f, WoodcutterShutter);
        Window(Group(root, new Vector3(x - w / 2 - 0.12f, y, z), 90), 0, 1.16f, 0.5f, 0.5f, WoodcutterShutter);
        FrontGable(root, -0.2f, front - 0.12f, 0.8f, 1.2f, y + h - 0.02f, 0.6f, 4, 0.28f, WoodcutterBrown, Boards[0], WoodLight, rng);
        WoodcutterAxes(root, new Vector3(-0.2f, y + h + 0.2f, front - 0.54f));
        // The open sawing shed leans against the cabin: a trunk on two bucks, half sawn through.
        WoodcutterLean(root, 0.62f, 1.9f, -0.62f, 1.72f, 2.3f, 1.62f, WoodcutterBrown, rng);
        WoodcutterBuck(root, new Vector3(1.3f, 0.03f, -0.1f), rng);
        Logs(root, new Vector3(1.28f, 0.03f, 1.18f), 0, 4, 0.13f, 0.9f, rng);
        WoodcutterPile(root, new Vector3(-1.3f, 0.03f, -1.36f), 4, 0.13f, 0.95f, rng);
        WoodcutterBlock(root, new Vector3(1.4f, 0.03f, -1.4f), rng);
    }

    static void WoodcutterThree(Node3D root, Random rng)
    {
        // Stone below, logs above, a steep slate roof with its gable to the front.
        const float w = 2.36f, d = 2.6f, x = -0.6f, z = 0.52f, stone = 1.86f, y2 = 2.0f, h2 = 1.16f, front = z - d / 2, w2 = w + 0.12f, d2 = d + 0.12f, front2 = z - d2 / 2;
        StoneBody(root, w, stone, d, 0f, Masonry, rng, x, z, 0.26f);
        Box(root, w2 + 0.2f, 0.16f, d2 + 0.2f, WoodDark, new Vector3(x, stone + 0.06f, z));
        LogWalls(Group(root, new Vector3(x, 0, z)), w2, d2, y2, h2, 5, 0.3f, rng);
        Gable(Group(root, new Vector3(x, 0, z), 90), d2, w2, y2 + h2, 1.5f, 0.3f, 0.2f, 8, 0.34f, 0.065f, Slate, Boards[2], WoodLight, rng, 0.28f);
        Chimney(root, new Vector3(x - 0.62f, y2 + h2 + 0.5f, z + 0.72f), 0.5f, 1.4f, Masonry, rng);
        WoodcutterDoor(root, -0.35f, 0.08f, front - 0.03f, 0.84f, 1.5f);
        Window(Group(root, new Vector3(-1.32f, 0, front)), 0, 1.1f, 0.4f, 0.5f, WoodcutterShutter);
        foreach (float wz in new[] { -0.55f, 0.6f }) Window(Group(root, new Vector3(x - w / 2, 0, z + wz), 90), 0, 1.1f, 0.4f, 0.5f, WoodcutterShutter);
        foreach (float s in new[] { -0.72f, 0.72f }) Window(Group(root, new Vector3(x + s, y2, front2 - 0.12f)), 0, 0.62f, 0.34f, 0.46f, WoodcutterShutter);
        // Loft door with the hoist: a trunk on its way up.
        var gable = Group(root, new Vector3(x, y2 + h2, front2 + 0.0f));
        Door(gable, 0, 0.12f, 0.5f, 0.66f, Boards[1], WoodLight);
        Box(root, 0.15f, 0.17f, 1.5f, WoodDark, new Vector3(x, y2 + h2 + 1.0f, front2 - 0.35f));
        Cyl(root, 0.12f, 0.12f, 0.08f, Iron, new Vector3(x, y2 + h2 + 0.88f, front2 - 0.95f), new Vector3(0, 0, 90), 10);
        float end = front2 - 0.95f, hang = 2.5f;
        Beam(root, new Vector3(x, y2 + h2 + 0.88f, end), new Vector3(x, hang + 0.5f, end), 0.035f, Rope);
        foreach (float s in new[] { -0.42f, 0.42f }) Beam(root, new Vector3(x, hang + 0.52f, end), new Vector3(x + s, hang + 0.13f, end), 0.035f, Rope);
        Cyl(root, 0.15f, 0.15f, 1.3f, Bark[0], new Vector3(x, hang, end), new Vector3(0, 0, 90), 10);
        Cyl(root, 0.12f, 0.12f, 1.33f, Cut, new Vector3(x, hang, end), new Vector3(0, 0, 90), 10);
        // The sawing hall with the circular saw.
        WoodcutterLean(root, 0.6f, 2.0f, -1.24f, 1.82f, 2.75f, 1.95f, Slate, rng);
        WoodcutterSaw(root, new Vector3(1.3f, 0.03f, -0.42f), rng);
        Logs(root, new Vector3(1.28f, 0.03f, 1.22f), 0, 4, 0.14f, 0.96f, rng);
        // A high pile beside the way and the chopping block.
        WoodcutterPile(root, new Vector3(-1.42f, 0.03f, -1.42f), 4, 0.13f, 0.95f, rng);
        WoodcutterBlock(root, new Vector3(0.62f, 0.03f, -1.62f), rng, false);
    }

    static void WoodcutterFoot(Node3D root, float x, float z, float w, float d, float gap, Random rng)
    {
        Box(root, w + 0.3f, 0.12f, d + 0.3f, StoneDark, new Vector3(x, 0.08f, z));
        int nx = Mathf.RoundToInt(w / 0.3f), nz = Mathf.RoundToInt(d / 0.3f);
        foreach (float s in new[] { -1f, 1f })
        {
            for (int i = 0; i <= nx; i++)
                if (s > 0) Ball(root, R(rng, 0.13f, 0.17f), Pick(rng, Masonry), new Vector3(x + (i / (float)nx - 0.5f) * (w + gap), 0.11f, z + s * (d + gap) / 2), new Vector3(1.2f, 0.85f, 1f), 6);
            for (int i = 0; i <= nz; i++)
                Ball(root, R(rng, 0.13f, 0.17f), Pick(rng, Masonry), new Vector3(x + s * (w + gap) / 2, 0.11f, z + (i / (float)nz - 0.5f) * (d + gap)), new Vector3(1f, 0.85f, 1.2f), 6);
        }
    }

    /// <summary>Doorway with a dark room behind; the leaf (node "Door") stands half open; a stone step.</summary>
    static void WoodcutterDoor(Node3D root, float x, float y, float z, float w, float h)
    {
        Box(root, w, h, 0.06f, Dark, new Vector3(x, y + h / 2, z));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.13f, h + 0.1f, 0.18f, WoodLight, new Vector3(x + s * (w / 2 + 0.05f), y + h / 2 + 0.04f, z - 0.04f));
        Box(root, w + 0.42f, 0.15f, 0.22f, WoodLight, new Vector3(x, y + h + 0.13f, z - 0.05f));
        var door = Group(root, new Vector3(x + w / 2 - 0.02f, y, z - 0.12f), -60);
        door.Name = "Door";
        float b = (w - 0.06f) / 4;
        for (int i = 0; i < 4; i++) Box(door, b - 0.01f, h - 0.03f, 0.05f, Boards[i], new Vector3(-0.03f - (i + 0.5f) * b, h / 2 + 0.01f, 0));
        foreach (float at in new[] { 0.2f, 0.82f }) Box(door, w - 0.12f, 0.09f, 0.03f, Iron, new Vector3(-w / 2, at * h, -0.035f));
        Ball(door, 0.04f, Brass, new Vector3(-w + 0.12f, h * 0.5f, -0.055f), null, 6);
        Box(root, w + 0.24f, y, 0.42f, StoneLight, new Vector3(x, y / 2 + 0.01f, z - 0.27f));
    }

    /// <summary>Crossed axes on a slice of a trunk.</summary>
    static void WoodcutterAxes(Node3D root, Vector3 at)
    {
        var sign = Group(root, at);
        Cyl(sign, 0.2f, 0.2f, 0.06f, Cut, new Vector3(0, 0, -0.012f), new Vector3(90, 0, 0), 14);
        Ring(sign, 0.18f, 0.23f, Bark[0], new Vector3(0, 0, -0.02f), new Vector3(90, 0, 0), 14);
        foreach (float s in new[] { -1f, 1f })
        {
            float z = -0.06f - (s + 1) * 0.012f;
            Beam(sign, new Vector3(-s * 0.22f, -0.22f, z), new Vector3(s * 0.2f, 0.2f, z), 0.036f, WoodDark, 0.02f);
            Box(sign, 0.13f, 0.15f, 0.018f, Steel, new Vector3(s * 0.2f, 0.13f, z - 0.004f), new Vector3(0, 0, -s * 45));
        }
    }

    static void WoodcutterBlock(Node3D root, Vector3 at, Random rng, bool split = true)
    {
        var n = Group(root, at);
        Cyl(n, 0.27f, 0.3f, 0.42f, Bark[0], new Vector3(0, 0.21f, 0), null, 10);
        Cyl(n, 0.23f, 0.23f, 0.43f, Cut, new Vector3(0, 0.215f, 0), null, 10);
        Beam(n, new Vector3(0.04f, 0.5f, 0), new Vector3(0.3f, 0.98f, 0.08f), 0.055f, WoodLight);
        Box(n, 0.3f, 0.17f, 0.05f, Steel, new Vector3(-0.03f, 0.5f, 0), new Vector3(0, 0, 26));
        if (!split) return;
        for (int i = 0; i < 5; i++) Box(n, 0.13f, 0.12f, 0.4f, i % 2 == 0 ? Cut : WoodLight, new Vector3(-0.42f - i % 3 * 0.15f, 0.06f + i / 3 * 0.12f, -0.1f), new Vector3(0, 12 * i - 20, 0));
    }

    /// <summary>A pile of trunks between stakes.</summary>
    static void WoodcutterPile(Node3D root, Vector3 at, int bottom, float r, float len, Random rng)
    {
        Logs(root, at, 0, bottom, r, len, rng);
        float side = bottom * r * 1.02f + 0.04f;
        foreach (float s in new[] { -1f, 1f })
        foreach (float z in new[] { -0.3f, 0.3f }) Box(root, 0.07f, r * 5f, 0.07f, WoodDark, at + new Vector3(s * side, r * 2.5f, z * len));
    }

    /// <summary>An open lean-to from the wall at x0 out to x1: posts, beams, a roof.</summary>
    static void WoodcutterLean(Node3D root, float x0, float x1, float z0, float z1, float high, float low, StandardMaterial3D[] tones, Random rng)
    {
        float len = z1 - z0, mid = (z0 + z1) / 2, slope = (high - low) / (x1 - x0);
        for (int i = 0; i < 3; i++)
        {
            float z = Mathf.Lerp(z0 + 0.1f, z1 - 0.1f, i / 2f);
            Box(root, 0.14f, low - 0.04f, 0.14f, WoodDark, new Vector3(x1 - 0.12f, low / 2 - 0.02f, z));
            Beam(root, new Vector3(x1 + 0.04f, low - 0.09f, z), new Vector3(x0, high - 0.09f - slope * 0.04f, z), 0.1f, Wood);
        }
        Box(root, 0.12f, 0.12f, len, WoodDark, new Vector3(x1 - 0.12f, low - 0.06f, mid));
        Shakes(Group(root, new Vector3(0, 0, mid), 90), new Vector3(0, low - slope * 0.12f, x1 + 0.12f), new Vector3(0, high, x0), len + 0.2f, 4, 0.36f, 0.06f, tones, rng);
    }

    /// <summary>A trunk on two saw bucks with a frame saw in the cut.</summary>
    static void WoodcutterBuck(Node3D root, Vector3 at, Random rng)
    {
        var n = Group(root, at);
        foreach (float z in new[] { -0.42f, 0.42f })
        foreach (float s in new[] { -1f, 1f }) Beam(n, new Vector3(s * 0.28f, 0, z + s * 0.03f), new Vector3(-s * 0.2f, 0.86f, z + s * 0.03f), 0.07f, WoodLight);
        Cyl(n, 0.16f, 0.16f, 1.4f, Bark[1], new Vector3(0, 0.72f, 0), new Vector3(90, 0, 0), 10);
        Cyl(n, 0.13f, 0.13f, 1.43f, Cut, new Vector3(0, 0.72f, 0), new Vector3(90, 0, 0), 10);
        Box(n, 0.86f, 0.12f, 0.02f, Steel, new Vector3(0, 0.84f, -0.12f));
        foreach (float s in new[] { -1f, 1f }) Box(n, 0.05f, 0.42f, 0.05f, WoodDark, new Vector3(s * 0.43f, 0.95f, -0.12f));
        Box(n, 0.84f, 0.04f, 0.04f, WoodDark, new Vector3(0, 1.08f, -0.12f));
    }

    /// <summary>The saw bench: a big blade, a trunk on the sledge, boards beside it.</summary>
    static void WoodcutterSaw(Node3D root, Vector3 at, Random rng)
    {
        var n = Group(root, at);
        foreach (float x in new[] { -0.3f, 0.3f })
        foreach (float z in new[] { -0.6f, 0.6f }) Box(n, 0.1f, 0.6f, 0.1f, WoodDark, new Vector3(x, 0.3f, z));
        Box(n, 0.8f, 0.09f, 1.44f, WoodLight, new Vector3(0, 0.64f, 0));
        Cyl(n, 0.42f, 0.42f, 0.03f, Steel, new Vector3(0.06f, 0.78f, 0.1f), new Vector3(0, 0, 90), 20);
        for (int i = 0; i < 16; i++)
        {
            float a = Mathf.Tau * i / 16;
            Box(n, 0.024f, 0.1f, 0.1f, Steel, new Vector3(0.06f, 0.78f + Mathf.Sin(a) * 0.41f, 0.1f + Mathf.Cos(a) * 0.41f), new Vector3(Mathf.RadToDeg(-a) + 20, 0, 0));
        }
        Cyl(n, 0.07f, 0.07f, 0.1f, Brass, new Vector3(0.06f, 0.78f, 0.1f), new Vector3(0, 0, 90), 8);
        Cyl(n, 0.15f, 0.15f, 1.1f, Bark[0], new Vector3(-0.16f, 0.83f, -0.2f), new Vector3(90, 0, 0), 10);
        Cyl(n, 0.12f, 0.12f, 1.13f, Cut, new Vector3(-0.16f, 0.83f, -0.2f), new Vector3(90, 0, 0), 10);
        for (int i = 0; i < 3; i++) Box(n, 0.2f, 0.04f, 1.2f, i % 2 == 0 ? Cut : WoodLight, new Vector3(0.27f, 0.71f + i * 0.045f, -0.05f), new Vector3(0, i * 2 - 2, 0));
    }
}
