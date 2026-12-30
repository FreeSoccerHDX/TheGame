using System;
using Godot;

namespace Gnomeworks.World;

// 0.48 looks of the four village huts (drawn for 2×2) and the chicken coop's henhouse: each has its own outline now
// (fisher: boat house with a deck, hunter: log cabin with horned gables, gatherer: round thatched hut, forester: green
// half-timbered lodge). Conventions as in BuildingModels: origin at the footprint centre, front towards −Z.
static partial class Look48
{
    public static Node3D Fisher()
    {
        var root = new Node3D();
        var rng = Start(481);
        StandardMaterial3D[] weathered = { C(0.50f, 0.52f, 0.50f), C(0.56f, 0.57f, 0.53f), C(0.45f, 0.48f, 0.47f), C(0.53f, 0.50f, 0.44f) };
        // Deck on short piles, reaching out in front of the hut.
        foreach (float x in new[] { -0.85f, 0f, 0.85f })
        foreach (float z in new[] { -0.88f, 0f, 0.86f })
            Cyl(root, 0.07f, 0.08f, 0.24f, WoodDark, new Vector3(x, 0.12f, z), null, 7);
        for (int i = 0; i < 9; i++) Box(root, 0.2f, 0.06f, 1.92f, Pick(rng, Boards), new Vector3(-0.856f + i * 0.214f, 0.23f + i % 2 * 0.009f, 0));
        const float y = 0.265f, w = 1.4f, d = 1.15f, h = 1.05f, cz = 0.28f;
        Box(root, w - 0.02f, h, d - 0.02f, weathered[2], new Vector3(0, y + h / 2, cz));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, w, d, y, 0, cz), s % 2 == 0 ? w : d, h, weathered, rng, 0.17f);
        foreach (float x in new[] { -w / 2, w / 2 })
        foreach (float z in new[] { -d / 2, d / 2 }) Box(root, 0.12f, h - 0.02f, 0.12f, Cream, new Vector3(x, y + h / 2 - 0.01f, cz + z));
        var roof = Group(root, new Vector3(0, 0, cz));
        Gable(roof, w, d, y + h, 0.78f, 0.16f, 0.2f, 6, 0.24f, 0.045f, Teal, weathered[0], Cream, rng);
        var front = Face(root, 0, w, d, y, 0, cz);
        Door(front, -0.25f, 0, 0.44f, 0.84f, C(0.24f, 0.44f, 0.52f), Cream);
        Window(front, 0.36f, 0.62f, 0.26f, 0.28f);
        Window(Face(root, 1, w, d, y, 0, cz), 0, 0.62f, 0.3f, 0.3f, C(0.24f, 0.44f, 0.52f));
        // Life ring on the gable side, crossed oars on the other.
        var left = Face(root, 3, w, d, y, 0, cz);
        foreach (float s in new[] { -1f, 1f })
        {
            Beam(left, new Vector3(s * 0.42f, 0.06f, -0.07f - s * 0.012f), new Vector3(-s * 0.3f, 0.92f, -0.07f - s * 0.012f), 0.035f, WoodLight);
            Beam(left, new Vector3(s * 0.42f, 0.06f, -0.07f - s * 0.012f), new Vector3(s * 0.29f, 0.22f, -0.07f - s * 0.012f), 0.11f, Red, 0.03f);
        }
        var ring = Face(root, 1, w, d, y + h, 0, cz);
        Ring(ring, 0.09f, 0.17f, Red, new Vector3(0, 0.3f, -0.05f), new Vector3(90, 0, 0));
        foreach (float a in new[] { 45f, 135f }) Box(ring, 0.05f, 0.35f, 0.085f, Cream, new Vector3(0, 0.3f, -0.05f), new Vector3(0, 0, a)); // white bands across the ring
        // Drying rack with fish.
        var fish = C(0.55f, 0.66f, 0.74f);
        foreach (float x in new[] { 0.3f, 0.88f })
        {
            Beam(root, new Vector3(x, 0.24f, -0.92f), new Vector3(x, 1.12f, -0.76f), 0.045f, WoodDark);
            Beam(root, new Vector3(x + 0.006f, 0.24f, -0.62f), new Vector3(x + 0.006f, 1.12f, -0.78f), 0.045f, WoodDark);
        }
        Cyl(root, 0.025f, 0.025f, 0.74f, Wood, new Vector3(0.59f, 1.08f, -0.77f), new Vector3(0, 0, 90), 6);
        for (int i = 0; i < 4; i++)
        {
            float x = 0.4f + i * 0.125f;
            Ball(root, 0.13f, i % 2 == 0 ? fish : C(0.66f, 0.72f, 0.74f), new Vector3(x, 0.94f, -0.77f), new Vector3(0.36f, 1f, 0.22f), 6);
            Add(root, new PrismMesh { Size = new Vector3(0.09f, 0.08f, 0.02f) }, fish, new Vector3(x, 0.8f, -0.77f));
        }
        // Mooring posts with a rope, a barrel, a bucket of water, a rod in the corner.
        foreach (float x in new[] { -0.9f, 0.14f }) Cyl(root, 0.055f, 0.065f, 0.5f, WoodDark, new Vector3(x, 0.44f, -0.9f), null, 7);
        Ring(root, 0.05f, 0.085f, Rope, new Vector3(-0.9f, 0.52f, -0.9f), null, 8);
        Beam(root, new Vector3(-0.9f, 0.53f, -0.9f), new Vector3(-0.38f, 0.42f, -0.9f), 0.025f, Rope);
        Beam(root, new Vector3(-0.38f, 0.42f, -0.9f), new Vector3(0.14f, 0.53f, -0.9f), 0.025f, Rope);
        Barrel(root, new Vector3(-0.8f, y, -0.5f), 0.13f, 0.34f, Water);
        Cyl(root, 0.012f, 0.022f, 1.5f, WoodLight, new Vector3(-0.9f, 1.0f, -0.68f), new Vector3(-3, 0, 5), 5);
        Lantern(root, new Vector3(0.08f, 0.93f, cz - d / 2 - 0.11f));
        return root;
    }

    public static Node3D Hunter()
    {
        var root = new Node3D();
        var rng = Start(482);
        const float w = 1.5f, d = 1.25f, cz = 0.22f, y = 0.16f;
        StoneBody(root, w + 0.2f, 0.18f, d + 0.2f, 0f, Masonry, rng, 0, cz, 0.18f, false);
        // Log walls: round logs crossing at the corners.
        Box(root, w - 0.1f, 1.15f, d - 0.1f, WoodDark, new Vector3(0, y + 0.58f, cz));
        const float r = 0.085f;
        for (int i = 0; i < 6; i++)
        {
            float ly = y + r + i * r * 1.95f;
            foreach (float s in new[] { -1f, 1f })
            {
                var a = new Vector3(0, ly, cz + s * (d / 2 - 0.04f));
                Cyl(root, r, r, w + 0.26f, Pick(rng, Bark), a, new Vector3(0, 0, 90), 8);
                Cyl(root, r * 0.78f, r * 0.78f, w + 0.285f, Cut, a, new Vector3(0, 0, 90), 8);
                var b = new Vector3(s * (w / 2 - 0.04f), ly + r * 0.95f, cz);
                Cyl(root, r, r, d + 0.24f, Pick(rng, Bark), b, new Vector3(90, 0, 0), 8);
                Cyl(root, r * 0.78f, r * 0.78f, d + 0.265f, Cut, b, new Vector3(90, 0, 0), 8);
            }
        }
        var roof = Group(root, new Vector3(0, 0, cz));
        Gable(roof, w, d, y + 1.14f, 1.0f, 0.18f, 0.2f, 6, 0.3f, 0.055f, Bark, Boards[2], WoodLight, rng, 0.26f);
        var front = Face(root, 0, w, d, y, 0, cz);
        Door(Group(front, new Vector3(0, 0, -0.045f)), -0.28f, 0, 0.44f, 0.84f, WoodDark, WoodLight);
        Window(Group(front, new Vector3(0, 0, -0.045f)), 0.36f, 0.66f, 0.26f, 0.26f);
        // Skull with antlers on both gables.
        foreach (int side in new[] { 1, 3 })
        {
            var head = Group(Face(root, side, w, d, y + 1.14f, 0, cz), new Vector3(0, 0.3f, -0.07f));
            Ball(head, 0.085f, Cream, Vector3.Zero, new Vector3(0.8f, 1.2f, 0.7f), 7);
            foreach (float s in new[] { -1f, 1f })
            {
                Beam(head, new Vector3(s * 0.04f, 0.07f, 0), new Vector3(s * 0.2f, 0.17f, 0), 0.032f, Cream);
                Beam(head, new Vector3(s * 0.19f, 0.15f, 0.004f), new Vector3(s * 0.27f, 0.36f, 0.004f), 0.028f, Cream);
                Beam(head, new Vector3(s * 0.13f, 0.12f, -0.004f), new Vector3(s * 0.14f, 0.3f, -0.004f), 0.024f, Cream);
            }
        }
        // Pelt stretched on a frame.
        foreach (float x in new[] { 0.36f, 0.92f }) Beam(root, new Vector3(x, 0, -0.86f), new Vector3(x, 1.0f, -0.74f), 0.05f, Wood);
        foreach (float t in new[] { 0.18f, 0.96f }) Beam(root, new Vector3(0.3f, t, -0.85f + t * 0.12f), new Vector3(0.98f, t, -0.85f + t * 0.12f), 0.045f, Wood);
        var pelt = Group(root, new Vector3(0.64f, 0.57f, -0.795f));
        pelt.RotationDegrees = new Vector3(7, 0, 0);
        var fur = C(0.60f, 0.40f, 0.23f);
        Box(pelt, 0.3f, 0.52f, 0.03f, fur, Vector3.Zero);
        Box(pelt, 0.17f, 0.4f, 0.034f, C(0.74f, 0.55f, 0.36f), new Vector3(0, 0, -0.006f));
        foreach (float a in new[] { -1f, 1f })
        foreach (float b in new[] { -1f, 1f })
            Beam(pelt, new Vector3(a * 0.1f, b * 0.18f, 0.003f), new Vector3(a * 0.25f, b * 0.33f, 0.003f), 0.075f, fur, 0.026f);
        // Fire wood, chopping block with a cleaver, meat on the eave.
        Logs(root, new Vector3(-0.9f, 0, 0.45f), 0, 2, 0.075f, 0.6f, rng);
        Cyl(root, 0.15f, 0.17f, 0.32f, Bark[0], new Vector3(-0.78f, 0.16f, -0.72f), null, 9);
        Cyl(root, 0.125f, 0.125f, 0.33f, Cut, new Vector3(-0.78f, 0.166f, -0.72f), null, 9);
        Box(root, 0.035f, 0.13f, 0.17f, Steel, new Vector3(-0.78f, 0.38f, -0.72f), new Vector3(-12, 25, 0));
        Beam(root, new Vector3(-0.76f, 0.43f, -0.67f), new Vector3(-0.68f, 0.5f, -0.5f), 0.035f, WoodLight);
        for (int i = 0; i < 2; i++)
        {
            Cyl(root, 0.01f, 0.01f, 0.14f, Rope, new Vector3(0.01f + i * 0.13f, 0.98f, -0.52f), null, 4);
            Ball(root, 0.075f, C(0.62f, 0.25f, 0.18f), new Vector3(0.01f + i * 0.13f, 0.86f, -0.52f), new Vector3(0.75f, 1.25f, 0.75f), 7);
        }
        return root;
    }

    public static Node3D Gatherer()
    {
        var root = new Node3D();
        var rng = Start(483);
        // Round wattle hut under a deep thatched cone.
        const float cx = -0.14f, cz = 0.2f;
        var hut = Group(root, new Vector3(cx, 0, cz));
        Frustum(hut, 0.82f, 0.86f, 0.14f, StoneDark, new Vector3(0, 0.07f, 0), 10);
        for (int i = 0; i < 20; i++)
        {
            float a = Mathf.Tau * i / 20;
            Ball(hut, 0.115f, Pick(rng, Masonry), new Vector3(Mathf.Sin(a) * 0.79f, 0.1f, Mathf.Cos(a) * 0.79f), new Vector3(1.05f, 0.9f, 0.9f), 6);
        }
        Frustum(hut, 0.7f, 0.7f, 1.0f, C(0.80f, 0.70f, 0.52f), new Vector3(0, 0.62f, 0), 10);
        for (int i = 0; i < 10; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 10;
            Cyl(hut, 0.05f, 0.055f, 1.06f, WoodDark, new Vector3(Mathf.Sin(a) * 0.7f, 0.64f, Mathf.Cos(a) * 0.7f), null, 6);
        }
        for (int k = 0; k < 4; k++) Frustum(hut, 0.725f, 0.725f, 0.045f, k % 2 == 0 ? WoodLight : Wood, new Vector3(0, 0.27f + k * 0.13f, 0), 10); // woven rods
        Spire(hut, new Vector3(0, 0.98f, 0), 1.03f, 0.1f, 1.1f, 5, 10, Thatch);
        Cyl(hut, 0.05f, 0.13f, 0.2f, WoodDark, new Vector3(0, 2.13f, 0), null, 7);
        // Little porch with the door.
        var front = Group(hut, new Vector3(0, 0.12f, -0.68f));
        Door(front, 0, 0, 0.44f, 0.8f, C(0.42f, 0.55f, 0.26f), WoodDark);
        foreach (float s in new[] { -1f, 1f }) Cyl(front, 0.035f, 0.04f, 0.98f, Wood, new Vector3(s * 0.36f, 0.42f, -0.33f), null, 6);
        var porch = Group(front, new Vector3(0, 0, -0.14f), 90);
        Gable(porch, 0.44f, 0.62f, 0.93f, 0.26f, 0.06f, 0.1f, 3, 0.2f, 0.045f, Thatch, WoodLight, WoodDark, rng);
        // Herbs and mushrooms drying under the eave.
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Pi + (i < 3 ? -1.55f + i * 0.3f : 0.95f + (i - 3) * 0.3f);
            var at = new Vector3(Mathf.Sin(a) * 0.84f, 0.8f, Mathf.Cos(a) * 0.84f);
            Beam(hut, at + new Vector3(0, 0.1f, 0), at + new Vector3(0, 0.36f, 0), 0.015f, Rope); // 0.52.1: tied to the eave
            Cyl(hut, 0.03f, 0.075f, 0.24f, i % 3 == 0 ? Leaf : i % 3 == 1 ? C(0.60f, 0.42f, 0.66f) : LeafLight, at, null, 6);
            Cyl(hut, 0.034f, 0.034f, 0.04f, Rope, at + new Vector3(0, 0.1f, 0), null, 6);
        }
        // Harvest in front: apples, mushrooms, berries; a berry bush and a ladder.
        Basket(root, new Vector3(0.62f, 0, -0.62f), 0.18f, Red, rng);
        Basket(root, new Vector3(0.83f, 0, -0.26f), 0.15f, C(0.32f, 0.27f, 0.62f), rng);
        Basket(root, new Vector3(0.3f, 0, -0.86f), 0.13f, Gold, rng);
        Plant(root, new Vector3(0.8f, 0, 0.72f), 0.2f, Red, rng);
        Plant(root, new Vector3(-0.85f, 0, -0.62f), 0.17f, C(0.32f, 0.27f, 0.62f), rng);
        foreach (var (x, z, s) in new[] { (-0.62f, -0.82f, 1f), (-0.74f, -0.88f, 0.7f) })
        {
            Cyl(root, 0.025f * s, 0.035f * s, 0.12f * s, Cream, new Vector3(x, 0.06f * s, z), null, 6);
            Ball(root, 0.075f * s, Red, new Vector3(x, 0.125f * s, z), new Vector3(1, 0.6f, 1), 8);
        }
        foreach (float z in new[] { 0.16f, 0.4f }) Beam(root, new Vector3(0.94f, 0, z), new Vector3(0.6f, 1.3f, z), 0.045f, WoodLight);
        for (int k = 1; k < 6; k++) Box(root, 0.035f, 0.035f, 0.24f, Wood, new Vector3(0.94f - k * 0.056f, k * 0.215f, 0.28f));
        return root;
    }

    public static Node3D Forester()
    {
        var root = new Node3D();
        var rng = Start(484);
        const float w = 1.45f, d = 1.2f, cz = 0.3f;
        // Stone ground wall, half-timbered above, a mossy roof.
        StoneBody(root, w, 0.5f, d, 0f, Masonry, rng, 0, cz, 0.16f);
        Box(root, w - 0.06f, 0.95f, d - 0.06f, Plaster, new Vector3(0, 0.95f, cz));
        for (int s = 0; s < 4; s++) Frame(Face(root, s, w - 0.06f, d - 0.06f, 0.48f, 0, cz), s % 2 == 0 ? w - 0.06f : d - 0.06f, 0.93f, 0.07f, s != 0, 0.1f);
        var roof = Group(root, new Vector3(0, 0, cz));
        Gable(roof, w, d, 1.42f, 0.95f, 0.17f, 0.18f, 6, 0.26f, 0.05f, Moss, Boards[0], WoodDark, rng, 0.12f);
        Chimney(root, new Vector3(0.42f, 1.5f, cz + 0.28f), 0.24f, 0.95f, Masonry, rng);
        var front = Face(root, 0, w, d, 0f, 0, cz);
        Door(front, -0.3f, 0.03f, 0.44f, 0.92f, C(0.30f, 0.45f, 0.25f), WoodDark);
        Window(front, 0.34f, 0.9f, 0.3f, 0.32f, C(0.30f, 0.45f, 0.25f));
        Window(Face(root, 1, w, d, 0f, 0, cz), 0, 0.95f, 0.3f, 0.32f);
        Window(Face(root, 3, w, d, 0f, 0, cz), 0, 0.95f, 0.3f, 0.32f);
        // Carved tree on the gable.
        var gable = Face(root, 1, w, d, 1.42f, 0, cz);
        for (int k = 0; k < 3; k++) Add(gable, new PrismMesh { Size = new Vector3(0.3f - k * 0.07f, 0.2f, 0.05f) }, Leaf, new Vector3(0, 0.24f + k * 0.12f, -0.02f - k * 0.009f));
        // Nursery bed with saplings, edged with logs, two potted ones.
        Box(root, 1.18f, 0.1f, 0.38f, Soil, new Vector3(0.32f, 0.05f, -0.72f));
        foreach (float z in new[] { -0.93f, -0.51f }) Cyl(root, 0.045f, 0.045f, 1.3f, Bark[2], new Vector3(0.32f, 0.07f, z), new Vector3(0, 0, 90), 6);
        foreach (float x in new[] { -0.3f, 0.94f }) Cyl(root, 0.045f, 0.045f, 0.44f, Bark[0], new Vector3(x, 0.075f, -0.72f), new Vector3(90, 0, 0), 6);
        foreach (var (x, s) in new[] { (-0.1f, 0.4f), (0.18f, 0.52f), (0.46f, 0.36f), (0.74f, 0.48f) }) FoodModels.Sapling(root, new Vector3(x, 0.09f, -0.72f), s);
        Cyl(root, 0.11f, 0.08f, 0.17f, RedTiles[0], new Vector3(-0.78f, 0.085f, -0.5f), null, 9);
        FoodModels.Sapling(root, new Vector3(-0.78f, 0.14f, -0.5f), 0.5f);
        // Logs at the side, spade and axe on the wall, a watering can.
        Logs(root, new Vector3(0.87f, 0, 0.4f), 0, 2, 0.065f, 0.85f, rng);
        var left = Face(root, 3, w, d, 0f, 0, cz);
        Beam(left, new Vector3(0.42f, 0.02f, -0.14f), new Vector3(0.42f, 0.86f, -0.08f), 0.035f, WoodLight);
        Box(left, 0.14f, 0.2f, 0.025f, Steel, new Vector3(0.42f, 0.13f, -0.15f), new Vector3(4, 0, 0));
        Cyl(root, 0.075f, 0.09f, 0.15f, Copper, new Vector3(-0.6f, 0.075f, -0.8f), null, 9);
        Beam(root, new Vector3(-0.56f, 0.04f, -0.8f), new Vector3(-0.42f, 0.17f, -0.8f), 0.03f, Copper);
        return root;
    }

    /// <summary>The henhouse of the coop (2.6 × 1.2 m on stilts, its door at x = −0.6 over the ramp).</summary>
    public static void Henhouse(Node3D house)
    {
        var rng = Start(485);
        foreach (var (x, z) in new[] { (-1.15f, -0.46f), (1.15f, -0.46f), (-1.15f, 0.46f), (1.15f, 0.46f), (0f, 0.46f), (0f, -0.46f) })
        {
            Box(house, 0.13f, 0.35f, 0.13f, WoodDark, new Vector3(x, 0.175f, z));
            Box(house, 0.22f, 0.1f, 0.22f, Stone, new Vector3(x, 0.1f, z));
        }
        Box(house, 2.62f, 0.09f, 1.22f, WoodDark, new Vector3(0, 0.385f, 0));
        const float w = 2.45f, d = 1.05f, y = 0.43f, h = 0.72f;
        StandardMaterial3D[] barn = { C(0.60f, 0.22f, 0.16f), C(0.66f, 0.26f, 0.18f), C(0.55f, 0.20f, 0.15f) };
        Box(house, w - 0.02f, h, d - 0.02f, barn[2], new Vector3(0, y + h / 2, 0));
        for (int s = 0; s < 4; s++) BoardWall(Face(house, s, w, d, y), s % 2 == 0 ? w : d, h, barn, rng, 0.18f);
        foreach (float x in new[] { -w / 2, w / 2 })
        foreach (float z in new[] { -d / 2, d / 2 }) Box(house, 0.11f, h + 0.03f, 0.11f, Cream, new Vector3(x, y + h / 2, z));
        Gable(house, w, d, y + h, 0.58f, 0.17f, 0.16f, 4, 0.34f, 0.055f, Thatch, barn[0], Cream, rng);
        var front = Face(house, 0, w, d, y);
        // Hens' door, window with a cross, nest boxes with a flap.
        Box(front, 0.32f, 0.4f, 0.05f, Dark, new Vector3(-0.6f, 0.2f, -0.03f));
        foreach (float s in new[] { -1f, 1f }) Box(front, 0.05f, 0.44f, 0.08f, Cream, new Vector3(-0.6f + s * 0.18f, 0.22f, -0.03f));
        Box(front, 0.42f, 0.05f, 0.09f, Cream, new Vector3(-0.6f, 0.43f, -0.03f));
        Window(front, 0.08f, 0.4f, 0.26f, 0.26f);
        Box(front, 0.62f, 0.3f, 0.2f, Boards[1], new Vector3(0.78f, 0.27f, -0.1f));
        Box(front, 0.7f, 0.035f, 0.28f, WoodDark, new Vector3(0.78f, 0.45f, -0.13f), new Vector3(-14, 0, 0));
        for (int i = 0; i < 2; i++) Cyl(front, 0.075f, 0.075f, 0.03f, Dark, new Vector3(0.63f + i * 0.3f, 0.29f, -0.2f), new Vector3(90, 0, 0), 10);
        // Ramp with rungs.
        var ramp = Group(house, new Vector3(-0.6f, 0.24f, -0.92f));
        ramp.RotationDegrees = new Vector3(-28, 0, 0);
        Box(ramp, 0.3f, 0.035f, 0.8f, WoodLight, Vector3.Zero);
        for (int i = 0; i < 6; i++) Box(ramp, 0.28f, 0.03f, 0.03f, WoodDark, new Vector3(0, 0.025f, -0.32f + i * 0.125f));
        // Weathercock on the ridge.
        var cock = Group(house, new Vector3(0.75f, y + h + 0.62f, 0));
        Cyl(cock, 0.015f, 0.02f, 0.4f, Iron, new Vector3(0, 0.2f, 0), null, 5);
        Box(cock, 0.34f, 0.02f, 0.02f, Iron, new Vector3(0, 0.24f, 0));
        Ball(cock, 0.08f, Brass, new Vector3(0, 0.45f, 0), new Vector3(1.3f, 0.9f, 0.4f), 7);
        Ball(cock, 0.045f, Brass, new Vector3(-0.09f, 0.54f, 0), new Vector3(1, 1.2f, 0.5f), 6);
        Add(cock, new PrismMesh { Size = new Vector3(0.14f, 0.16f, 0.025f) }, Brass, new Vector3(0.11f, 0.52f, 0), new Vector3(0, 0, -35));
        Box(cock, 0.05f, 0.04f, 0.022f, Red, new Vector3(-0.09f, 0.605f, 0));
    }
}
