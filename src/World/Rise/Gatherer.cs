using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 903.</summary>
    static Func<Look, Node3D> GathererRise => GathererLevels;

    static readonly StandardMaterial3D GathererWattle = C(0.80f, 0.70f, 0.52f), GathererDoor = C(0.42f, 0.55f, 0.26f), GathererBerry = C(0.32f, 0.27f, 0.62f), GathererLilac = C(0.60f, 0.42f, 0.66f);
    /// <summary>Straw of its own: stays straw on every level (Look48.Dress would swap Thatch).</summary>
    static readonly StandardMaterial3D[] GathererStraw = { C(0.77f, 0.62f, 0.31f), C(0.71f, 0.56f, 0.27f), C(0.82f, 0.67f, 0.36f) };
    static readonly StandardMaterial3D[] GathererHoney = { C(0.80f, 0.47f, 0.18f), C(0.73f, 0.41f, 0.15f), C(0.86f, 0.54f, 0.23f) };

    /// <summary>
    /// The gatherer (2 × 2): round huts under pointed roofs with herbs drying in the air. I: one tiny wattle hut and a drying rack.
    /// II: a bigger hut and a drying loft on stilts. III: a stone round tower with an open drying gallery all around under a
    /// tall honey-coloured roof, and two smaller round houses beside it.
    /// </summary>
    static Node3D GathererLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(903);
        Box(root, 1.94f, 0.03f, 1.94f, Soil, new Vector3(0, 0.015f, 0));
        if (k.Step <= 0) GathererOne(root, rng);
        else if (k.Step == 1) GathererTwo(root, rng);
        else GathererThree(root, rng);
        return root;
    }

    static void GathererOne(Node3D root, Random rng)
    {
        var hut = Group(root, new Vector3(-0.2f, 0, 0.3f));
        GathererRound(hut, 0.5f, 0.92f, rng);
        Spire(hut, new Vector3(0, 0.9f, 0), 0.72f, 0.08f, 0.7f, 4, 10, GathererStraw);
        Cyl(hut, 0.03f, 0.09f, 0.16f, WoodDark, new Vector3(0, 1.64f, 0), null, 7);
        Door(Group(hut, new Vector3(0, 0.08f, -0.48f)), 0, 0, 0.36f, 0.72f, GathererDoor, WoodDark);
        // The drying rack: two pairs of crossed poles with a bar full of herbs.
        foreach (float z in new[] { -0.62f, 0.3f })
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(0.68f + s * 0.17f, 0, z), new Vector3(0.68f - s * 0.05f, 0.82f, z + s * 0.018f), 0.04f, Wood);
        Cyl(root, 0.022f, 0.022f, 1.1f, WoodLight, new Vector3(0.68f, 0.77f, -0.16f), new Vector3(90, 0, 0), 6);
        for (int i = 0; i < 5; i++) GathererHerb(root, new Vector3(0.68f, 0.76f, -0.5f + i * 0.17f), 1f, i);
        Basket(root, new Vector3(0.28f, 0.03f, -0.72f), 0.15f, Red, rng);
        Basket(root, new Vector3(-0.72f, 0.03f, -0.55f), 0.14f, GathererBerry, rng);
        Plant(root, new Vector3(0.72f, 0.02f, 0.74f), 0.19f, Red, rng);
    }

    static void GathererTwo(Node3D root, Random rng)
    {
        var hut = Group(root, new Vector3(-0.36f, 0, 0.24f));
        GathererRound(hut, 0.58f, 1.12f, rng);
        Spire(hut, new Vector3(0, 1.1f, 0), 0.8f, 0.09f, 1.02f, 5, 10, GathererStraw);
        Cyl(hut, 0.04f, 0.11f, 0.2f, WoodDark, new Vector3(0, 2.16f, 0), null, 7);
        GathererPorch(hut, -0.55f, 0.12f, 0.95f, GathererStraw, rng);
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.Pi + (i < 2 ? -1.35f + i * 0.4f : 0.95f + (i - 2) * 0.4f);
            GathererHerb(hut, new Vector3(Mathf.Sin(a) * 0.67f, 1.2f, Mathf.Cos(a) * 0.67f), 1.05f, i);
        }
        // The drying loft: an open floor on stilts under its own roof, herbs below and above, reached by a ladder.
        var loft = Group(root, new Vector3(0.68f, 0, 0.36f));
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
        {
            Ball(loft, 0.075f, Pick(rng, Masonry), new Vector3(x * 0.25f, 0.05f, z * 0.38f), null, 6);
            Box(loft, 0.065f, 1.66f, 0.065f, WoodDark, new Vector3(x * 0.25f, 0.85f, z * 0.38f));
        }
        Box(loft, 0.66f, 0.06f, 0.92f, WoodLight, new Vector3(0, 0.95f, 0));
        foreach (float x in new[] { -1f, 1f }) Box(loft, 0.04f, 0.05f, 0.8f, Wood, new Vector3(x * 0.25f, 1.2f, 0));
        Box(loft, 0.5f, 0.05f, 0.04f, Wood, new Vector3(0, 1.2f, 0.38f));
        foreach (float z in new[] { -0.38f, 0.38f }) Box(loft, 0.62f, 0.06f, 0.06f, WoodDark, new Vector3(0, 1.66f, z));
        var top = Group(loft, Vector3.Zero, 90);
        Gable(top, 0.84f, 0.5f, 1.66f, 0.42f, 0.08f, 0.1f, 4, 0.24f, 0.05f, GathererStraw, WoodLight, WoodDark, rng);
        Cyl(loft, 0.02f, 0.02f, 0.78f, WoodLight, new Vector3(0, 0.86f, 0), new Vector3(90, 0, 0), 6);
        foreach (float z in new[] { -0.38f, 0.38f }) Box(loft, 0.52f, 0.05f, 0.05f, WoodDark, new Vector3(0, 0.88f, z));
        for (int i = 0; i < 5; i++) GathererHerb(loft, new Vector3(0, 0.86f, -0.3f + i * 0.15f), 1.05f, i);
        Basket(loft, new Vector3(0, 0.98f, -0.22f), 0.15f, Red, rng);
        Basket(loft, new Vector3(0, 0.98f, 0.14f), 0.15f, Gold, rng);
        foreach (float x in new[] { -0.11f, 0.11f }) Beam(loft, new Vector3(x, 0, -0.82f), new Vector3(x, 1.12f, -0.47f), 0.04f, Wood);
        for (int i = 1; i < 6; i++) Box(loft, 0.2f, 0.035f, 0.035f, WoodLight, new Vector3(0, i * 0.17f, -0.82f + i * 0.053f));
        Basket(root, new Vector3(0.22f, 0.03f, -0.74f), 0.16f, Red, rng);
        Basket(root, new Vector3(-0.8f, 0.03f, -0.66f), 0.15f, GathererBerry, rng);
        Plant(root, new Vector3(0.84f, 0.02f, -0.76f), 0.16f, GathererBerry, rng);
    }

    static void GathererThree(Node3D root, Random rng)
    {
        const float floor = 1.12f, eave = 1.84f;
        var tower = Group(root, new Vector3(-0.26f, 0, 0.26f));
        // Ground floor of dressed stone.
        Frustum(tower, 0.68f, 0.72f, 0.1f, StoneDark, new Vector3(0, 0.06f, 0), 10);
        RoundCourses(tower, new Vector3(0, 0.1f, 0), floor - 0.1f, 5, 10, _ => 0.6f, Joint, Masonry, rng);
        // The drying gallery runs all around the timbered upper room.
        for (int i = 0; i < 10; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 10;
            var o = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
            Beam(tower, o * 0.57f + new Vector3(0, floor - 0.26f, 0), o * 0.76f + new Vector3(0, floor, 0), 0.05f, WoodDark);
            Box(tower, 0.055f, eave - floor + 0.08f, 0.055f, WoodDark, o * 0.76f + new Vector3(0, (eave + floor) / 2 + 0.04f, 0), new Vector3(0, Mathf.RadToDeg(a), 0));
            Box(tower, 0.05f, eave - floor, 0.05f, WoodDark, o * 0.465f + new Vector3(0, (eave + floor) / 2, 0), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        Frustum(tower, 0.83f, 0.83f, 0.08f, WoodLight, new Vector3(0, floor + 0.02f, 0), 10);
        Frustum(tower, 0.46f, 0.46f, eave - floor + 0.1f, Plaster, new Vector3(0, (eave + floor) / 2 + 0.05f, 0), 10);
        for (int i = 0; i < 10; i++)
        {
            float a = Mathf.Tau * i / 10, deg = Mathf.RadToDeg(a);
            var o = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * 0.723f;
            Box(tower, 0.46f, 0.045f, 0.04f, Wood, o + new Vector3(0, floor + 0.27f, 0), new Vector3(0, deg, 0));
            Box(tower, 0.46f, 0.05f, 0.045f, WoodDark, o + new Vector3(0, eave - 0.05f, 0), new Vector3(0, deg, 0));
            var along = new Vector3(Mathf.Cos(a), 0, -Mathf.Sin(a));
            foreach (float s in new[] { -0.11f, 0.11f }) GathererHerb(tower, o + along * s + new Vector3(0, eave - 0.05f, 0), 1.15f, i + (s > 0 ? 1 : 0));
        }
        Spire(tower, new Vector3(0, eave, 0), 0.97f, 0.16f, 0.9f, 5, 10, GathererHoney);
        // A lantern room for the warm air to leave.
        Frustum(tower, 0.15f, 0.15f, 0.26f, Dark, new Vector3(0, eave + 0.98f, 0), 6);
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 6;
            Box(tower, 0.04f, 0.26f, 0.04f, WoodLight, new Vector3(Mathf.Sin(a) * 0.15f, eave + 0.98f, Mathf.Cos(a) * 0.15f));
        }
        Spire(tower, new Vector3(0, eave + 1.1f, 0), 0.27f, 0.02f, 0.3f, 2, 6, GathererHoney);
        Ball(tower, 0.05f, Brass, new Vector3(0, eave + 1.42f, 0), null, 7);
        GathererPorch(tower, -0.59f, 0.12f, 0.88f, GathererHoney, rng);
        // Two round store houses: apples in front, herbs behind.
        foreach (var (x, z, r, h, rise) in new[] { (0.68f, -0.4f, 0.31f, 0.92f, 0.66f), (0.72f, 0.56f, 0.32f, 0.72f, 0.56f) })
        {
            var store = Group(root, new Vector3(x, 0, z));
            GathererRound(store, r, h, rng);
            Spire(store, new Vector3(0, h - 0.02f, 0), r + 0.14f, 0.05f, rise, 4, 10, GathererStraw);
            Ball(store, 0.05f, WoodDark, new Vector3(0, h + rise, 0), null, 6);
        }
        Door(Group(root, new Vector3(0.68f, 0.08f, -0.695f)), 0, 0, 0.26f, 0.66f, GathererDoor, WoodDark);
        Basket(root, new Vector3(0.24f, 0.03f, -0.84f), 0.13f, Red, rng);
        Basket(root, new Vector3(-0.84f, 0.03f, -0.52f), 0.16f, Red, rng);
        Basket(root, new Vector3(-0.8f, 0.03f, -0.84f), 0.13f, GathererBerry, rng);
    }

    /// <summary>A round wattle wall on field stones, its top at <paramref name="top"/>.</summary>
    static void GathererRound(Node3D at, float r, float top, Random rng)
    {
        Frustum(at, r + 0.09f, r + 0.13f, 0.1f, StoneDark, new Vector3(0, 0.05f, 0), 10);
        int stones = Mathf.RoundToInt(r * 26);
        for (int i = 0; i < stones; i++)
        {
            float a = Mathf.Tau * i / stones;
            if (Mathf.Abs(a - Mathf.Pi) < 0.2f / r) continue; // the door
            Ball(at, 0.095f, Pick(rng, Masonry), new Vector3(Mathf.Sin(a) * (r + 0.06f), 0.09f, Mathf.Cos(a) * (r + 0.06f)), new Vector3(1.05f, 0.9f, 0.9f), 6);
        }
        Frustum(at, r, r, top - 0.06f, GathererWattle, new Vector3(0, 0.06f + (top - 0.06f) / 2, 0), 10);
        for (int i = 0; i < 10; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 10;
            Cyl(at, 0.038f, 0.045f, top - 0.04f, WoodDark, new Vector3(Mathf.Sin(a) * r, 0.04f + (top - 0.04f) / 2, Mathf.Cos(a) * r), null, 6);
        }
        for (int i = 0; i < 3; i++) Frustum(at, r + 0.02f, r + 0.02f, 0.045f, i % 2 == 0 ? WoodLight : Wood, new Vector3(0, 0.25f + i * 0.13f, 0), 10);
    }

    /// <summary>Door and gabled porch on two posts before a round wall at local z = <paramref name="z"/>.</summary>
    static void GathererPorch(Node3D hut, float z, float y, float top, StandardMaterial3D[] tones, Random rng)
    {
        var front = Group(hut, new Vector3(0, y, z));
        Door(front, 0, 0, 0.42f, 0.76f, GathererDoor, WoodDark);
        Box(front, 0.74f, 0.1f, 0.44f, StoneLight, new Vector3(0, -0.055f, -0.2f));
        foreach (float s in new[] { -1f, 1f }) Cyl(front, 0.032f, 0.038f, top - 0.02f, Wood, new Vector3(s * 0.32f, (top - 0.02f) / 2 - 0.01f, -0.33f), null, 6);
        Gable(Group(front, new Vector3(0, 0, -0.14f), 90), 0.44f, 0.56f, top - 0.04f, 0.28f, 0.05f, 0.08f, 3, 0.2f, 0.045f, tones, WoodLight, WoodDark, rng);
    }

    /// <summary>A bundle of herbs hanging from <paramref name="at"/>.</summary>
    static void GathererHerb(Node3D parent, Vector3 at, float s, int kind)
    {
        Beam(parent, at, at + new Vector3(0, -0.12f * s, 0), 0.016f, Rope);
        Cyl(parent, 0.03f * s, 0.08f * s, 0.24f * s, (kind % 4) switch { 0 => Leaf, 1 => GathererLilac, 2 => LeafLight, _ => Gold }, at + new Vector3(0, -0.2f * s, 0), null, 6);
    }
}
