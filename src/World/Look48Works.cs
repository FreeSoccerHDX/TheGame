using System;
using Godot;

namespace Gnomeworks.World;

// 0.48: third round of new looks, the archery range and shared parts of working buildings.
static partial class Look48
{
    /// <summary>A bundle of leafy moss clods and grass tufts lying on the ground.</summary>
    /// <summary>A shaft with a head, leaning or lying: spears, arrows, poles.</summary>
    static void Arrow(Node3D root, Vector3 tail, Vector3 tip, float thick, Material feathers)
    {
        var dir = (tip - tail).Normalized();
        Beam(root, tail, tip, thick, WoodLight);
        Beam(root, tail + dir * 0.01f, tail + dir * 0.12f, thick * 3.2f, feathers, thick * 0.8f);
    }

    /// <summary>A strung bow standing upright against a wall face (−z outwards).</summary>
    static void WallBow(Node3D face, float x, float y, float h, Material wood)
    {
        const int n = 6;
        Vector3 P(int k)
        {
            float t = k / (float)n;
            return new Vector3(x - h * 0.24f * Mathf.Sin(Mathf.Pi * t), y + (t - 0.5f) * h, -0.09f);
        }
        for (int k = 0; k < n; k++) Beam(face, P(k), P(k + 1), k is 2 or 3 ? 0.05f : 0.034f, k is 2 or 3 ? Red : wood);
        Box(face, 0.012f, h, 0.012f, Cream, new Vector3(x, y, -0.09f));
    }

    // ---------------------------------------------------------------- archery range (4 × 3)

    /// <summary>A straw target of rings on an easel, leaning back; the painted side faces both ways.</summary>
    static void Target(Node3D root, float x, float z, float r, Random rng)
    {
        var n = Group(root, new Vector3(x, 0, z));
        foreach (float s in new[] { -1f, 1f }) Beam(n, new Vector3(s * 0.36f, 0.05f, -0.24f), new Vector3(s * 0.16f, 1.38f, 0.05f), 0.075f, WoodDark);
        Beam(n, new Vector3(0, 0.05f, 0.42f), new Vector3(0, 1.3f, 0.06f), 0.07f, WoodDark);
        Box(n, 0.7f, 0.07f, 0.07f, Wood, new Vector3(0, 0.44f, -0.15f));
        var disc = Group(n, new Vector3(0, 0.95f, -0.06f));
        disc.RotationDegrees = new Vector3(12, 0, 0);
        var lie = new Vector3(90, 0, 0);
        Cyl(disc, r, r, 0.17f, Thatch[2], Vector3.Zero, lie, 20);
        foreach (float ring in new[] { 0.98f, 0.8f }) Ring(disc, r * ring - 0.045f, r * ring + 0.03f, Thatch[1], new Vector3(0, 0, -0.07f), lie, 20);
        Material[] tones = { Cream, C(0.24f, 0.42f, 0.60f), Red, Gold };
        for (int i = 0; i < 4; i++) Cyl(disc, r * (0.78f - i * 0.2f), r * (0.78f - i * 0.2f), 0.2f + i * 0.02f, tones[i], Vector3.Zero, lie, 18);
        for (int i = 0; i < 3; i++)
        {
            float a = R(rng, 0f, Mathf.Tau), q = R(rng, 0.05f, 0.6f) * r;
            var p = new Vector3(Mathf.Cos(a) * q, Mathf.Sin(a) * q, -0.1f);
            Arrow(disc, p + new Vector3(R(rng, -0.05f, 0.05f), 0.05f, -0.4f), p, 0.02f, i == 1 ? Red : Cream);
        }
    }

    /// <summary>The archery range: a thatched shooting shed at the back, targets, hay and pennants in front. The gate leaf is the node "Door".</summary>
    public static Node3D ArcheryRange()
    {
        var root = new Node3D();
        var rng = Start(542);
        Box(root, 3.9f, 0.08f, 2.9f, C(0.50f, 0.40f, 0.26f), new Vector3(0, 0.04f, 0));
        for (int i = 0; i < 12; i++) Box(root, 0.3f, 0.04f, 0.98f, Pick(rng, Boards), new Vector3(-1.68f + i * 0.305f, 0.1f + i % 2 * 0.007f, 0.82f)); // shooting floor
        _detail = true;
        for (int i = 0; i < 26; i++) Box(root, 0.2f, 0.012f, 0.02f, Pick(rng, Thatch), new Vector3(R(rng, -1.7f, 1.7f), 0.088f + i * 0.0006f, R(rng, -1.2f, 0.2f)), new Vector3(0, R(rng, 0f, 180f), 0)); // loose straw
        _detail = false;
        // Shed: posts with braces, boarded back and sides, thatched lean-to roof.
        foreach (float x in new[] { -1.8f, 0f, 1.8f })
        {
            Box(root, 0.14f, 2.1f, 0.14f, WoodDark, new Vector3(x, 1.05f, 0.3f));
            Box(root, 0.23f, 0.15f, 0.23f, StoneLight, new Vector3(x, 0.13f, 0.3f));
            foreach (float s in new[] { -1f, 1f })
                if (Mathf.Abs(x + s) < 1.9f) Beam(root, new Vector3(x + s * 0.03f, 1.62f, 0.3f), new Vector3(x + s * 0.42f, 2.04f, 0.3f), 0.08f, Wood);
        }
        Box(root, 3.8f, 0.14f, 0.16f, WoodDark, new Vector3(0, 2.13f, 0.3f));
        var rear = Group(root, new Vector3(0, 0.08f, 1.4f), 180);
        Slab(rear, 3.7f, 1.72f, 0.08f, Boards[2]);
        BoardWall(rear, 3.7f, 1.72f, Boards, rng, 0.23f);
        BoardWall(Group(root, new Vector3(0, 0.08f, 1.32f)), 3.6f, 1.72f, Boards, rng, 0.23f);
        foreach (float s in new[] { -1f, 1f })
        {
            var side = Group(root, new Vector3(s * 1.86f, 0.08f, 0.88f), -90 * s);
            Slab(side, 1.02f, 0.82f, 0.07f, Boards[2]);
            BoardWall(side, 1.02f, 0.82f, Boards, rng, 0.2f);
            Box(root, 0.13f, 0.08f, 1.1f, WoodDark, new Vector3(s * 1.84f, 0.94f, 0.86f));
            Box(root, 0.14f, 1.75f, 0.14f, WoodDark, new Vector3(s * 1.8f, 0.9f, 1.36f));
            Beam(root, new Vector3(s * 1.8f, 2.2f, 0.26f), new Vector3(s * 1.8f, 1.8f, 1.4f), 0.12f, WoodDark);
        }
        const float ey = 1.79f, ry = 2.42f;
        Shakes(root, new Vector3(0, ey, 1.6f), new Vector3(0, ry, -0.02f), 4.0f, 6, 0.44f, 0.1f, Thatch, rng);
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(s * 2.02f, ey + 0.03f, 1.62f), new Vector3(s * 2.02f, ry + 0.03f, -0.04f), 0.07f, WoodLight, 0.15f);
        Cyl(root, 0.09f, 0.09f, 4.1f, Thatch[1], new Vector3(0, ry + 0.05f, 0.0f), new Vector3(0, 0, 90), 8);
        // Bows and quivers on the back wall, a barrel of arrows, a bench.
        var wall = Group(root, new Vector3(0, 0, 1.3f));
        for (int i = 0; i < 4; i++) WallBow(wall, -1.35f + i * 0.42f, 1.18f, 0.95f, i % 2 == 0 ? WoodLight : WoodDark);
        Box(wall, 1.7f, 0.05f, 0.09f, WoodDark, new Vector3(-0.74f, 1.5f, -0.05f));
        foreach (float x in new[] { 0.42f, 0.72f })
        {
            Cyl(wall, 0.075f, 0.055f, 0.5f, x < 0.5f ? Red : Boards[2], new Vector3(x, 1.12f, -0.12f), new Vector3(0, 0, 8), 8);
            Box(wall, 0.05f, 0.05f, 0.16f, Iron, new Vector3(x, 1.24f, -0.04f)); // 0.52.1: its hook
            for (int i = 0; i < 3; i++) Arrow(wall, new Vector3(x - 0.07f + i * 0.03f, 1.58f, -0.13f + i % 2 * 0.03f), new Vector3(x - 0.01f, 1.2f, -0.12f), 0.016f, i == 1 ? Gold : Cream);
        }
        Barrel(root, new Vector3(1.38f, 0.12f, 1.0f), 0.21f, 0.52f);
        for (int i = 0; i < 7; i++)
        {
            float a = i * 0.9f;
            Arrow(root, new Vector3(1.38f + Mathf.Cos(a) * 0.15f, 1.12f + i % 3 * 0.04f, 1.0f + Mathf.Sin(a) * 0.15f), new Vector3(1.38f + Mathf.Cos(a) * 0.07f, 0.6f, 1.0f + Mathf.Sin(a) * 0.07f), 0.018f, i % 3 == 0 ? Red : Cream);
        }
        Box(root, 0.95f, 0.06f, 0.26f, WoodLight, new Vector3(-1.1f, 0.5f, 0.95f));
        foreach (float x in new[] { -1.48f, -0.72f }) Box(root, 0.07f, 0.36f, 0.22f, WoodDark, new Vector3(x, 0.3f, 0.95f));
        // Targets with hay bales behind them.
        foreach (float x in new[] { -1.12f, 1.12f }) Target(root, x, -0.92f, 0.44f, rng);
        foreach (var (x, z, yaw) in new[] { (-1.55f, -0.28f, 6f), (1.55f, -0.3f, -9f) })
        {
            var bale = Group(root, new Vector3(x, 0.24f, z), yaw);
            Box(bale, 0.56f, 0.32f, 0.36f, Thatch[0], Vector3.Zero);
            foreach (float at in new[] { -0.15f, 0.15f }) Box(bale, 0.035f, 0.34f, 0.38f, Rope, new Vector3(at, 0, 0));
        }
        // Way in: a gate with the range's sign and two pennants, the leaf standing open, fences to the corners.
        foreach (float x in new[] { -0.46f, 0.46f })
        {
            Cyl(root, 0.065f, 0.075f, 1.66f, WoodDark, new Vector3(x, 0.83f, -1.4f), null, 8);
            Cyl(root, 0f, 0.09f, 0.11f, Gold, new Vector3(x, 1.71f, -1.4f), null, 8);
        }
        Box(root, 1.2f, 0.11f, 0.12f, WoodLight, new Vector3(0, 1.5f, -1.4f));
        var sign = Group(root, new Vector3(0, 1.78f, -1.42f));
        Cyl(sign, 0.21f, 0.21f, 0.06f, Cream, Vector3.Zero, new Vector3(90, 0, 0), 16);
        Cyl(sign, 0.14f, 0.14f, 0.08f, Red, Vector3.Zero, new Vector3(90, 0, 0), 14);
        Cyl(sign, 0.06f, 0.06f, 0.1f, Gold, Vector3.Zero, new Vector3(90, 0, 0), 10);
        Arrow(sign, new Vector3(0.3f, 0.24f, -0.2f), new Vector3(0.02f, 0.01f, -0.03f), 0.024f, Red);
        var gate = Group(root, new Vector3(0.38f, 0, -1.38f), 70);
        gate.Name = "Door";
        foreach (float y in new[] { 0.28f, 0.7f }) Box(gate, 0.7f, 0.07f, 0.04f, Wood, new Vector3(-0.35f, y, 0));
        for (int i = 0; i < 4; i++) Box(gate, 0.09f, 0.72f + i % 2 * 0.06f, 0.035f, Boards[i], new Vector3(-0.07f - i * 0.187f, 0.5f, -0.036f));
        foreach (float s in new[] { -1f, 1f })
        {
            foreach (float at in new[] { 0.3f, 0.6f })
            {
                Box(root, 1.42f, 0.07f, 0.045f, Boards[at < 0.5f ? 0 : 1], new Vector3(s * 1.17f, at, -1.4f), new Vector3(0, 0, s * (at < 0.5f ? 1.2f : -1f)));
                Box(root, 0.045f, 0.07f, 1.62f, Boards[at < 0.5f ? 1 : 0], new Vector3(s * 1.89f, at + 0.01f, -0.58f));
            }
            foreach (var (x, z) in new[] { (1.89f, -1.4f), (1.17f, -1.4f), (1.89f, -0.55f) }) Cyl(root, 0.05f, 0.065f, 0.82f, WoodDark, new Vector3(s * x, 0.41f, z), null, 7);
            Flag(Group(root, new Vector3(s * 1.89f, 0.7f, -1.4f), s > 0 ? 180 : 0), Vector3.Zero, 1.25f, 0.42f, 0.26f, s < 0 ? Red : ClanGreen, Cream);
            Tuft(root, new Vector3(s * 0.72f, 0.06f, -1.26f), 0.13f, rng);
        }
        return root;
    }
}
