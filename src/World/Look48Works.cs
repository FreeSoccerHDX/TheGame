using System;
using Godot;

namespace Gnomeworks.World;

// 0.48: third round of new looks, working buildings: storehouse, woodcutter's hut, archery range and charcoal kiln.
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

    // ---------------------------------------------------------------- storehouse (4 × 4)

    /// <summary>The open storehouse: a timber hall with a shingled lean-to roof, high in front, full of the village's goods.</summary>
    public static Node3D Storehouse()
    {
        var root = new Node3D();
        var rng = Start(540);
        const float front = 3.05f, back = 2.35f, px = 1.8f, pz = 1.75f, foot = 0.16f;
        StoneBody(root, 3.9f, foot, 3.9f, 0, Masonry, rng, 0, 0, 0.16f, false);
        for (int i = 0; i < 12; i++) Box(root, 0.31f, 0.05f, 3.76f - i % 3 * 0.03f, Pick(rng, Boards), new Vector3(-1.76f + i * 0.32f, foot + 0.012f + i % 2 * 0.007f, 0));
        foreach (float x in new[] { -px, 0f, px })
        foreach (float z in new[] { -pz, pz })
        {
            float h = z < 0 ? front : back;
            if (x == 0f && z > 0) continue;
            Box(root, 0.2f, h - foot, 0.2f, WoodDark, new Vector3(x, (h + foot) / 2, z));
            Box(root, 0.32f, 0.2f, 0.32f, StoneLight, new Vector3(x, foot + 0.08f, z));
            if (z > 0) continue;
            foreach (float s in new[] { -1f, 1f })
                if (Mathf.Abs(x + s) < px + 0.1f) Beam(root, new Vector3(x + s * 0.05f, front - 0.75f, z), new Vector3(x + s * 0.58f, front - 0.16f, z), 0.11f, Wood);
        }
        Box(root, 3.96f, 0.2f, 0.24f, WoodDark, new Vector3(0, front, -pz));
        Box(root, 3.96f, 0.2f, 0.24f, WoodDark, new Vector3(0, back, pz));
        // Boarded back, half-high sides with a rail, wind braces above.
        var rear = Group(root, new Vector3(0, foot, pz + 0.06f), 180);
        Slab(rear, 3.6f, back - foot, 0.08f, Boards[2]);
        BoardWall(rear, 3.6f, back - foot, Boards, rng, 0.24f);
        foreach (float y in new[] { 0.7f, 1.6f }) Box(root, 3.5f, 0.1f, 0.07f, WoodDark, new Vector3(0, y, pz - 0.06f));
        foreach (float s in new[] { -1f, 1f })
        {
            var side = Group(root, new Vector3(s * (px + 0.05f), foot, 0), -90 * s);
            Slab(side, 3.3f, 1.12f, 0.08f, Boards[2]);
            BoardWall(side, 3.3f, 1.12f, Boards, rng, 0.24f);
            StoneWall(Group(side, new Vector3(0, 0, -0.04f)), 3.3f, 0.36f, Masonry, rng, 0.18f, 1f);
            Box(root, 0.18f, 0.1f, 3.4f, WoodDark, new Vector3(s * (px + 0.02f), foot + 1.16f, 0));
            Box(root, 0.14f, (front + back) / 2 - 0.2f, 0.14f, WoodDark, new Vector3(s * px, (front + back) / 4 + 0.05f, 0));
            Beam(root, new Vector3(s * px, front + 0.02f, -pz), new Vector3(s * px, back + 0.02f, pz), 0.16f, WoodDark);
            foreach (float e in new[] { -1f, 1f }) Beam(root, new Vector3(s * px, 1.55f, e * 0.08f), new Vector3(s * px, e < 0 ? 2.45f : 2.2f, e * 0.85f), 0.09f, Wood);
        }
        // Shingled lean-to roof with barge boards and visible rafters.
        const float slope = (front - back) / (2 * pz), zf = -2.12f, zb = 2.12f, yf = front + 0.17f + slope * 0.37f, yb = back + 0.17f - slope * 0.37f;
        Shakes(root, new Vector3(0, yb, zb), new Vector3(0, yf, zf), 4.24f, 10, 0.34f, 0.06f, Bark, rng);
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(s * 2.15f, yb + 0.02f, zb + 0.02f), new Vector3(s * 2.15f, yf + 0.02f, zf - 0.02f), 0.08f, WoodLight, 0.18f);
        Box(root, 4.38f, 0.19f, 0.09f, WoodLight, new Vector3(0, yf - 0.03f, zf - 0.05f));
        for (int i = 0; i < 9; i++) Beam(root, new Vector3(-1.88f + i * 0.47f, yf - 0.09f, zf + 0.03f), new Vector3(-1.88f + i * 0.47f, yb - 0.09f, zb - 0.03f), 0.08f, Wood);
        // The sign: a tied sack in a wreath of iron; lanterns, a hoist at the left post.
        var sign = Group(root, new Vector3(0, 2.42f, -pz - 0.2f));
        foreach (float x in new[] { -0.2f, 0.2f }) Box(sign, 0.035f, 0.035f, 0.2f, Iron, new Vector3(x, 0.53f, 0.11f)); // 0.52.1: hooks in the beam
        foreach (float x in new[] { -0.2f, 0.2f }) Cyl(sign, 0.012f, 0.012f, 0.4f, Iron, new Vector3(x, 0.33f, 0.03f), null, 5);
        Cyl(sign, 0.3f, 0.3f, 0.05f, WoodLight, Vector3.Zero, new Vector3(90, 0, 0), 16);
        Ring(sign, 0.27f, 0.33f, Iron, new Vector3(0, 0, -0.012f), new Vector3(90, 0, 0), 16);
        Ball(sign, 0.15f, Thatch[1], new Vector3(0, -0.05f, -0.03f), new Vector3(1f, 1f, 0.3f));
        Cyl(sign, 0.075f, 0.04f, 0.08f, Thatch[1], new Vector3(0, 0.13f, -0.035f), null, 7);
        Box(sign, 0.1f, 0.025f, 0.05f, Red, new Vector3(0, 0.095f, -0.05f));
        foreach (float x in new[] { -px, px }) Lantern(root, new Vector3(x - Mathf.Sign(x) * 0.24f, 1.95f, -pz - 0.12f), 1.5f);
        foreach (float x in new[] { -px, px }) Beam(root, new Vector3(x - Mathf.Sign(x) * 0.02f, 2.16f, -pz - 0.11f), new Vector3(x - Mathf.Sign(x) * 0.3f, 2.16f, -pz - 0.12f), 0.045f, Iron);
        // Goods: logs left, planks at the back, stones and barrels right, crates and sacks in the middle.
        const float f = foot + 0.05f;
        Logs(root, new Vector3(-1.22f, f, 0.45f), 0, 4, 0.145f, 1.55f, rng);
        foreach (float z in new[] { -0.28f, 1.16f }) Box(root, 0.07f, 0.95f, 0.07f, WoodDark, new Vector3(-0.56f, f + 0.47f, z));
        for (int i = 0; i < 9; i++) Box(root, 1.35f, 0.055f, 0.19f, i % 2 == 0 ? WoodLight : Cut, new Vector3(0.15f + R(rng, -0.04f, 0.04f), f + 0.03f + i / 3 * 0.062f, 1.18f + i % 3 * 0.2f));
        Rocks(root, new Vector3(1.32f, f, 1.22f), 0.32f, 0.27f, 7, Masonry, rng);
        Rocks(root, new Vector3(1.32f, f + 0.24f, 1.25f), 0.12f, 0.24f, 3, Masonry, rng);
        Barrel(root, new Vector3(1.42f, f, 0.42f), 0.24f, 0.68f);
        Barrel(root, new Vector3(1.42f, f, -0.12f), 0.24f, 0.68f, Water);
        Barrel(root, new Vector3(0.95f, f, 0.18f), 0.22f, 0.6f, Gold);
        Crate(root, new Vector3(0.12f, f, 0.42f), 0.56f, 6);
        Crate(root, new Vector3(0.15f, f + 0.56f, 0.44f), 0.44f, -14);
        Crate(root, new Vector3(-0.24f, f, -0.32f), 0.46f, -10);
        Sack(root, new Vector3(0.72f, f, -0.72f), 0.22f, Rope);
        Sack(root, new Vector3(1.16f, f, -0.84f), 0.24f, Thatch[1]);
        Sack(root, new Vector3(0.94f, f, -0.4f), 0.2f, Rope);
        Basket(root, new Vector3(-0.72f, f, -1.12f), 0.24f, Red, rng);
        Basket(root, new Vector3(-0.22f, f, -1.2f), 0.2f, Gold, rng);
        // Outside: a hand cart's worth of bales, a step.
        Box(root, 1.3f, 0.09f, 0.26f, StoneLight, new Vector3(-0.85f, 0.045f, -2.05f));
        Box(root, 1.3f, 0.09f, 0.26f, StoneLight, new Vector3(0.85f, 0.047f, -2.05f));
        return root;
    }

    // ---------------------------------------------------------------- woodcutter's hut (4 × 4)

    /// <summary>The woodcutter's log cabin under a mossy shingle roof; axe block, saw buck and log piles in front. The door stands half open (node "Door").</summary>
    public static Node3D WoodcutterHut()
    {
        var root = new Node3D();
        var rng = Start(541);
        const float w = 3.0f, d = 2.3f, zm = 0.4f, y = 0.16f, h = 2.0f, zf = zm - d / 2;
        Box(root, 3.5f, 0.1f, 2.8f, Soil, new Vector3(0, 0.05f, zm));
        for (int i = 0; i < 26; i++) // field stones around the foot
        {
            float t = i / 26f * 4f, u = (t % 1f - 0.5f) * 2f;
            var p = (int)t switch { 0 => new Vector3(u * 1.62f, 0.11f, zf - 0.1f), 1 => new Vector3(1.6f, 0.11f, zm + u * 1.2f), 2 => new Vector3(-u * 1.62f, 0.11f, zm + d / 2 + 0.1f), _ => new Vector3(-1.6f, 0.11f, zm - u * 1.2f) };
            if ((int)t == 0 && Mathf.Abs(p.X) < 0.62f) continue;
            Ball(root, R(rng, 0.13f, 0.18f), Pick(rng, Masonry), p, new Vector3(1.2f, 0.85f, 1f), 6);
        }
        var house = Group(root, new Vector3(0, 0, zm));
        LogWalls(house, w, d, y, h, 8, 0.4f, rng);
        Gable(house, w, d, y + h, 1.2f, 0.3f, 0.34f, 7, 0.34f, 0.065f, Moss, Boards[2], WoodLight, rng, 0.24f);
        // Doorway: squared posts and lintel, the dark room, the plank door standing half open, a stone step.
        const float doorZ = zf - 0.15f;
        Box(root, 0.92f, 1.78f, 0.06f, Dark, new Vector3(0, y + 0.89f, doorZ + 0.0f));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.13f, 1.9f, 0.18f, WoodLight, new Vector3(s * 0.5f, y + 0.95f, doorZ - 0.04f));
        Box(root, 1.3f, 0.15f, 0.22f, WoodLight, new Vector3(0, y + 1.93f, doorZ - 0.05f));
        var door = Group(root, new Vector3(0.43f, y, doorZ - 0.12f), -60);
        door.Name = "Door";
        for (int k = 0; k < 4; k++) Box(door, 0.2f, 1.76f, 0.05f, Boards[k], new Vector3(-0.11f - k * 0.208f, 0.9f, 0));
        foreach (float at in new[] { 0.35f, 1.45f }) Box(door, 0.8f, 0.09f, 0.03f, Iron, new Vector3(-0.42f, at, -0.035f));
        Ball(door, 0.04f, Brass, new Vector3(-0.74f, 0.9f, -0.055f), null, 6);
        Box(root, 1.15f, 0.12f, 0.4f, StoneLight, new Vector3(0, 0.06f, doorZ - 0.32f));
        // Windows with green shutters on the front right and the sides; the two-man saw over the left front.
        var green = C(0.30f, 0.47f, 0.26f);
        Window(Group(root, new Vector3(1.06f, y, zf - 0.12f)), 0, 1.14f, 0.38f, 0.46f, green);
        foreach (float s in new[] { -1f, 1f }) Window(Group(root, new Vector3(s * (w / 2 + 0.12f), y, zm), -90 * s), 0, 1.16f, 0.5f, 0.5f, green);
        var saw = Group(root, new Vector3(-1.07f, 1.24f, zf - 0.18f));
        saw.RotationDegrees = new Vector3(0, 0, 9);
        Box(saw, 0.86f, 0.13f, 0.02f, Steel, Vector3.Zero);
        for (int i = 0; i < 9; i++) Box(saw, 0.055f, 0.055f, 0.016f, Steel, new Vector3(-0.36f + i * 0.09f, -0.065f, 0), new Vector3(0, 0, 45));
        foreach (float s in new[] { -1f, 1f }) Box(saw, 0.06f, 0.26f, 0.06f, WoodLight, new Vector3(s * 0.45f, 0.04f, 0));
        // Gable sign: two crossed axes on a wooden disc over the door, under a little roof.
        FrontGable(root, 0, zf - 0.12f, 0.95f, 1.35f, y + h + 0.02f, 0.62f, 4, 0.28f, Moss, Boards[0], WoodLight, rng);
        var sign = Group(root, new Vector3(0, y + h + 0.26f, zf - 0.6f));
        Cyl(sign, 0.2f, 0.2f, 0.04f, Cut, new Vector3(0, 0, -0.012f), new Vector3(90, 0, 0), 14);
        Ring(sign, 0.18f, 0.23f, Bark[0], new Vector3(0, 0, -0.02f), new Vector3(90, 0, 0), 14);
        foreach (float s in new[] { -1f, 1f })
        {
            float z = -0.05f - (s + 1) * 0.012f;
            Beam(sign, new Vector3(-s * 0.22f, -0.22f, z), new Vector3(s * 0.2f, 0.2f, z), 0.036f, WoodDark, 0.02f);
            Box(sign, 0.13f, 0.15f, 0.018f, Steel, new Vector3(s * 0.2f, 0.13f, z - 0.004f), new Vector3(0, 0, -s * 45));
        }
        // Stone chimney at the back right.
        Chimney(root, new Vector3(0.95f, y + h + 0.35f, zm + 0.62f), 0.44f, 1.35f, Masonry, rng);
        // Chopping block with an axe, split wood, a saw buck with a log, two piles between stakes.
        Cyl(root, 0.29f, 0.32f, 0.44f, Bark[0], new Vector3(1.2f, 0.22f, -1.5f), null, 10);
        Cyl(root, 0.25f, 0.25f, 0.45f, Cut, new Vector3(1.2f, 0.225f, -1.5f), null, 10);
        Beam(root, new Vector3(1.24f, 0.52f, -1.5f), new Vector3(1.52f, 1.05f, -1.42f), 0.055f, WoodLight);
        Box(root, 0.3f, 0.17f, 0.05f, Steel, new Vector3(1.17f, 0.52f, -1.5f), new Vector3(0, 0, 26));
        for (int k = 0; k < 6; k++)
            Box(root, 0.13f, 0.12f, 0.42f, k % 2 == 0 ? Cut : WoodLight, new Vector3(0.62f + k % 4 * 0.17f, 0.06f + k / 4 * 0.12f, -1.72f + k % 2 * 0.05f), new Vector3(0, 14 * k - 24, k * 7));
        var pile = Group(root, new Vector3(-1.3f, 0, -1.42f));
        Logs(pile, Vector3.Zero, 0, 4, 0.13f, 0.92f, rng);
        foreach (float s in new[] { -1f, 1f }) foreach (float z in new[] { -0.28f, 0.28f }) Box(pile, 0.07f, 0.72f, 0.07f, WoodDark, new Vector3(s * 0.57f, 0.36f, z));
        Logs(root, new Vector3(1.86f, 0, 0.6f), 0, 1, 0.13f, 1.3f, rng);
        Lantern(root, new Vector3(-0.68f, 1.72f, doorZ - 0.12f), 1.4f);
        foreach (var (x, z) in new[] { (-1.85f, 0.4f), (1.75f, -1.05f), (-0.5f, -1.8f), (-1.82f, 1.5f) }) Tuft(root, new Vector3(x, 0, z), 0.16f, rng);
        return root;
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

    // ---------------------------------------------------------------- charcoal kiln (4 × 4)

    /// <summary>The charcoal burner's mound: sods laid in rings over the wood, a stone collar with the smoke hole, a timbered passage. SmeltModels adds the door, the glow and the smoke (hole at y 2.7).</summary>
    public static Node3D CharcoalKiln()
    {
        var root = new Node3D();
        var rng = Start(543);
        const float R0 = 1.62f, H = 2.42f, cz = 0.25f;
        Cyl(root, 1.9f, 1.95f, 0.05f, C(0.22f, 0.19f, 0.16f), new Vector3(0, 0.025f, cz - 0.08f), null, 22); // trodden, sooty ground
        var earth = new[] { C(0.40f, 0.30f, 0.20f), C(0.35f, 0.26f, 0.17f), C(0.45f, 0.34f, 0.23f), C(0.31f, 0.23f, 0.16f) };
        Add(root, new SphereMesh { Radius = R0, Height = H, RadialSegments = 20, Rings = 8, IsHemisphere = true }, earth[1], new Vector3(0, 0, cz));
        // Rings of sods: grassy at the foot, bare and scorched towards the top.
        _detail = true;
        for (int ring = 0; ring < 9; ring++)
        {
            float t = (ring + 0.35f) / 9.2f * Mathf.Pi / 2, r = Mathf.Cos(t) * R0, y = Mathf.Sin(t) * H;
            var up = new Vector2(-Mathf.Sin(t) * R0, Mathf.Cos(t) * H).Normalized(); // along the slope: outwards, up
            float len = 0.42f;
            int n = Math.Max(5, Mathf.RoundToInt(Mathf.Tau * r / 0.46f));
            for (int i = 0; i < n; i++)
            {
                float a = Mathf.Tau * (i + ring % 2 * 0.5f) / n + R(rng, -0.03f, 0.03f);
                var side = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                if (side.Z < -0.72f && y < 1.75f) continue; // the passage
                var along = side * up.X + Vector3.Up * up.Y;
                var across = Vector3.Up.Cross(side);
                var tones = ring < 3 || ring < 5 && rng.NextDouble() < 0.4 ? Moss : earth;
                var sod = Box(root, Mathf.Tau * r / n * R(rng, 0.82f, 0.95f), len, 0.13f, Pick(rng, tones), new Vector3(0, y, cz) + side * (r + R(rng, -0.03f, 0.005f)));
                sod.Basis = new Basis(across, along, across.Cross(along));
            }
        }
        _detail = false;
        // Stakes hold the sods, stones ring the foot, tufts and a few flowers grow on it.
        for (int i = 0; i < 20; i++)
        {
            float a = Mathf.Tau * i / 20;
            var side = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            if (side.Z < -0.7f) continue;
            Ball(root, R(rng, 0.13f, 0.2f), Pick(rng, Masonry), new Vector3(0, 0.08f, cz) + side * 1.7f, new Vector3(1.15f, 0.85f, 1.1f), 6);
            if (i % 3 == 0) Tuft(root, new Vector3(0, 0.35f + i % 2 * 0.3f, cz) + side * (1.6f - i % 2 * 0.06f), 0.17f, rng);
        }
        // Stone collar round the smoke hole and vents that glow a little in the flanks.
        for (int i = 0; i < 9; i++)
        {
            float a = Mathf.Tau * i / 9;
            Box(root, 0.27f, 0.3f + i % 3 * 0.03f, 0.18f, Pick(rng, Masonry), new Vector3(Mathf.Sin(a) * 0.34f, 2.5f, cz + Mathf.Cos(a) * 0.34f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        Cyl(root, 0.28f, 0.28f, 0.3f, Dark, new Vector3(0, 2.49f, cz), null, 12);
        foreach (float a in new[] { -20f, 28f, 150f, 200f })
        {
            float q = Mathf.DegToRad(a);
            var side = new Vector3(Mathf.Cos(q), 0, Mathf.Sin(q));
            var pipe = Group(root, new Vector3(0, 1.02f, cz) + side * 1.52f, 90 - a);
            Cyl(pipe, 0.13f, 0.13f, 0.24f, StoneDark, Vector3.Zero, new Vector3(68, 0, 0), 8);
            Cyl(pipe, 0.09f, 0.09f, 0.26f, Dark, Vector3.Zero, new Vector3(68, 0, 0), 8);
        }
        // Passage: masonry cheeks, a timber roof with turf on top.
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.32f, 1.56f, 1.02f, Joint, new Vector3(s * 0.7f, 0.78f, -1.1f));
            StoneWall(Group(root, new Vector3(s * 0.86f, 0, -1.1f), -90 * s), 1.0f, 1.5f, Masonry, rng, 0.25f, 0.95f);
            StoneWall(Group(root, new Vector3(s * 0.71f, 0, -1.61f)), 0.3f, 1.5f, Masonry, rng, 0.25f, 1f);
        }
        for (int i = 0; i < 4; i++) Cyl(root, 0.1f, 0.1f, 1.95f - i % 2 * 0.08f, Bark[i % 3], new Vector3(0, 1.66f, -1.52f + i * 0.25f), new Vector3(0, 0, 90), 8);
        for (int i = 0; i < 4; i++) Cyl(root, 0.078f, 0.078f, 1.98f - i % 2 * 0.08f, Cut, new Vector3(0, 1.66f, -1.52f + i * 0.25f), new Vector3(0, 0, 90), 8);
        Box(root, 1.6f, 0.12f, 0.98f, Moss[0], new Vector3(0, 1.8f, -1.12f));
        for (int i = 0; i < 12; i++) Box(root, 0.4f, 0.09f + i % 3 * 0.02f, 0.32f, Pick(rng, Moss), new Vector3(-0.6f + i % 4 * 0.4f, 1.86f, -1.44f + i / 4 * 0.31f), new Vector3(R(rng, -4f, 4f), R(rng, -6f, 6f), 0));
        foreach (float x in new[] { -0.55f, 0.1f, 0.6f }) Tuft(root, new Vector3(x, 1.9f, -1.35f + Mathf.Abs(x) * 0.3f), 0.14f, rng);
        Box(root, 1.02f, 1.5f, 0.08f, Dark, new Vector3(0, 0.78f, -0.76f));
        // A ladder on the mound, wood waiting on the left, sacks, a basket and a heap of charcoal on the right.
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(1.86f, 0.02f, cz + 0.25f + s * 0.17f), new Vector3(0.72f, 2.55f, cz + 0.1f + s * 0.15f), 0.06f, WoodLight);
        for (int i = 0; i < 8; i++)
        {
            float t = 0.1f + i * 0.115f;
            Box(root, 0.045f, 0.045f, 0.34f, Wood, new Vector3(Mathf.Lerp(1.86f, 0.72f, t), Mathf.Lerp(0.02f, 2.55f, t), cz + 0.25f - t * 0.15f));
        }
        Logs(root, new Vector3(-1.46f, 0, -1.42f), 90, 3, 0.12f, 0.8f, rng);
        foreach (float z in new[] { -1.84f, -1.0f }) Box(root, 0.07f, 0.62f, 0.07f, WoodDark, new Vector3(-1.46f, 0.31f, z));
        Sack(root, new Vector3(1.2f, 0, -1.68f), 0.17f, Rope);
        Sack(root, new Vector3(1.55f, 0, -1.5f), 0.19f, Thatch[1]);
        Rocks(root, new Vector3(1.62f, 0, -0.98f), 0.2f, 0.14f, 9, new[] { Coal, Dark, C(0.19f, 0.18f, 0.19f) }, rng);
        Beam(root, new Vector3(1.05f, 0.03f, -1.32f), new Vector3(0.98f, 1.15f, -1.14f), 0.045f, WoodLight); // shovel
        Box(root, 0.2f, 0.26f, 0.03f, Steel, new Vector3(1.055f, 0.14f, -1.33f), new Vector3(9, 0, 3));
        Lantern(root, new Vector3(-0.7f, 1.4f, -1.76f), 1.3f);
        return root;
    }
}
