using System;
using Godot;

namespace Gnomeworks.World;

// 0.48: new looks of the small things: the ten deco objects, the two workbenches and the waypoint post. DecoModels hands in
// the glowing and the transparent materials, WaypointModels adds the pennant in the waypoint's colour.
static partial class Look48
{
    static readonly StandardMaterial3D Violet = C(0.56f, 0.36f, 0.78f), Pink = C(0.93f, 0.52f, 0.62f), Blue = C(0.26f, 0.42f, 0.66f), BlueDark = C(0.19f, 0.31f, 0.51f),
        Yellow = C(0.97f, 0.80f, 0.22f), Orange = C(0.90f, 0.49f, 0.15f), OrangeDark = C(0.80f, 0.40f, 0.12f), Sackcloth = C(0.80f, 0.68f, 0.46f), Ginger = C(0.86f, 0.53f, 0.24f),
        Feather = C(0.14f, 0.14f, 0.18f), Marble = C(0.80f, 0.78f, 0.74f), MarbleDark = C(0.68f, 0.66f, 0.62f), Lichen = C(0.45f, 0.52f, 0.30f);

    // ---------------------------------------------------------------- shared parts

    /// <summary>A cask of single bulging staves with four hoops; its foot at the group's origin, standing.</summary>
    static void Cask(Node3D n, float r, float h, Random rng)
    {
        const int staves = 12;
        float belly = r * 0.82f, end = r * 0.95f, tilt = Mathf.RadToDeg(Mathf.Atan((r - belly) / (h * 0.36f)));
        for (int i = 0; i < 2; i++) Cyl(n, i == 0 ? r * 0.97f : belly * 0.97f, i == 0 ? belly * 0.97f : r * 0.97f, h * 0.48f, WoodDark, new Vector3(0, h * (i == 0 ? 0.25f : 0.73f), 0), null, staves);
        for (int i = 0; i < staves; i++)
        {
            var stave = Group(n, Vector3.Zero, 360f * i / staves);
            var tone = Pick(rng, Boards);
            float w = 2 * r * Mathf.Tan(Mathf.Pi / staves);
            Box(stave, w - 0.012f, h * 0.34f, 0.035f, tone, new Vector3(0, h / 2, -r + 0.012f));
            foreach (float s in new[] { -1f, 1f })
                Box(stave, w * 0.93f - 0.012f, h * 0.35f, 0.035f, tone, new Vector3(0, h * (0.5f + s * 0.325f), -(r + belly) / 2 + 0.01f), new Vector3(s * tilt, 0, 0));
        }
        foreach (float y in new[] { 0.06f, 0.3f, 0.7f, 0.94f })
        {
            float q = Mathf.Lerp(end, r * 1.09f, y is > 0.2f and < 0.8f ? 1f : 0f);
            Cyl(n, q, q, h * 0.055f, Iron, new Vector3(0, h * y, 0), null, 24);
        }
    }

    /// <summary>A flower on its stem: 0 = daisy, 1 = tulip, 2 = lavender, 3 = sunflower.</summary>
    static void Bloom(Node3D root, Vector3 foot, float h, int kind, Material petal, Random rng)
    {
        bool was = _detail;
        _detail = true;
        var top = foot + new Vector3(R(rng, -0.03f, 0.03f), h, R(rng, -0.05f, 0.0f));
        Beam(root, foot, top, kind == 3 ? 0.022f : 0.014f, Leaf);
        var leaf = foot.Lerp(top, 0.45f);
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.07f, 0.012f, 0.03f, LeafLight, leaf + new Vector3(s * 0.035f, 0.01f * s, 0), new Vector3(0, s * 25, s * 32));
        switch (kind)
        {
            case 1:
                Cyl(root, 0.05f, 0.028f, 0.075f, petal, top + new Vector3(0, 0.03f, 0), null, 6);
                for (int i = 0; i < 3; i++) Cyl(root, 0f, 0.024f, 0.045f, petal, top + new Vector3(Mathf.Cos(i * 2.1f) * 0.026f, 0.085f, Mathf.Sin(i * 2.1f) * 0.026f), null, 4);
                break;
            case 2:
                for (int i = 0; i < 4; i++) Ball(root, 0.026f - i * 0.004f, petal, top + new Vector3(i % 2 * 0.01f, -0.02f + i * 0.032f, 0), null, 5);
                break;
            default:
                float r = kind == 3 ? 0.085f : 0.045f;
                var face = Group(root, top);
                face.RotationDegrees = new Vector3(kind == 3 ? 62 : 28, R(rng, -30, 30), 0);
                int n = kind == 3 ? 10 : 6;
                for (int i = 0; i < n; i++)
                {
                    float a = Mathf.Tau * i / n;
                    Box(face, r * 0.95f, 0.012f + i % 2 * 0.006f, r * 0.5f, petal, new Vector3(Mathf.Cos(a) * r * 0.85f, 0, Mathf.Sin(a) * r * 0.85f), new Vector3(0, -Mathf.RadToDeg(a), 0));
                }
                Cyl(face, r * 0.5f, r * 0.6f, 0.035f, kind == 3 ? WoodDark : Yellow, new Vector3(0, 0.01f, 0), null, 8);
                break;
        }
        _detail = was;
    }

    static void Anvil(Node3D root, Vector3 foot, float s)
    {
        Box(root, 0.3f * s, 0.05f * s, 0.2f * s, Iron, foot + new Vector3(0, 0.025f, 0) * s);
        Box(root, 0.18f * s, 0.12f * s, 0.12f * s, Iron, foot + new Vector3(0, 0.105f, 0) * s);
        Box(root, 0.4f * s, 0.09f * s, 0.18f * s, Iron, foot + new Vector3(0, 0.205f, 0) * s);
        Box(root, 0.38f * s, 0.012f * s, 0.165f * s, Steel, foot + new Vector3(0, 0.254f, 0) * s);
        Cyl(root, 0f, 0.055f * s, 0.18f * s, Iron, foot + new Vector3(0.28f, 0.215f, 0) * s, new Vector3(0, 0, -90), 8);
    }

    /// <summary>A pumpkin of six ribs.</summary>
    static void Pumpkin(Node3D root, Vector3 foot, float r)
    {
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Tau * i / 6;
            Ball(root, r * 0.62f, i % 2 == 0 ? Orange : OrangeDark, foot + new Vector3(Mathf.Cos(a) * r * 0.45f, r * 0.62f, Mathf.Sin(a) * r * 0.45f), new Vector3(1, 1.05f, 1), 7);
        }
        Beam(root, foot + new Vector3(0, r * 1.05f, 0), foot + new Vector3(r * 0.15f, r * 1.55f, 0), r * 0.2f, Leaf);
    }

    // ---------------------------------------------------------------- deco

    /// <summary>2×1: a flower bed in a ring of field stones: sunflowers behind, tulips, daisies and lavender in front, a watering can.</summary>
    public static Node3D FlowerBed()
    {
        var root = new Node3D();
        var rng = Start(560);
        Box(root, 1.76f, 0.14f, 0.76f, Soil, new Vector3(0, 0.07f, 0));
        Ball(root, 0.5f, Soil, new Vector3(0, 0.1f, 0.05f), new Vector3(1.6f, 0.2f, 0.62f), 12);
        void Edge(Vector3 at)
        {
            float r = R(rng, 0.085f, 0.12f);
            Ball(root, r, Pick(rng, Masonry), at + new Vector3(R(rng, -0.015f, 0.015f), r * 0.55f, R(rng, -0.015f, 0.015f)), new Vector3(1.15f, 0.85f, 1f), 7);
            if (rng.NextDouble() < 0.3) Ball(root, r * 0.5f, Lichen, at + new Vector3(0.02f, r * 1.2f, 0), new Vector3(1.2f, 0.4f, 1), 6);
        }
        for (int i = 0; i < 10; i++) foreach (float z in new[] { -0.4f, 0.4f }) Edge(new Vector3(-0.83f + i * 0.184f, 0, z));
        for (int i = 0; i < 4; i++) foreach (float x in new[] { -0.89f, 0.89f }) Edge(new Vector3(x, 0, -0.27f + i * 0.18f));
        for (int i = 0; i < 14; i++) // low green
            Ball(root, R(rng, 0.07f, 0.11f), i % 3 == 0 ? LeafLight : Leaf, new Vector3(-0.76f + i % 7 * 0.25f + R(rng, -0.04f, 0.04f), 0.18f, i < 7 ? -0.2f : 0.2f), new Vector3(1.1f, 0.75f, 1f), 7);
        foreach (float x in new[] { -0.6f, -0.08f, 0.5f }) Bloom(root, new Vector3(x, 0.15f, 0.22f), R(rng, 0.48f, 0.6f), 3, Yellow, rng);
        for (int i = 0; i < 7; i++) Bloom(root, new Vector3(-0.74f + i * 0.245f, 0.15f, R(rng, 0.02f, 0.1f)), R(rng, 0.25f, 0.33f), 1, i % 3 == 0 ? Red : i % 3 == 1 ? Pink : Yellow, rng);
        for (int i = 0; i < 9; i++) Bloom(root, new Vector3(-0.76f + i * 0.19f, 0.15f, -0.12f + i % 2 * 0.05f), R(rng, 0.2f, 0.26f), i % 3 == 2 ? 2 : 0, i % 3 == 2 ? Violet : i % 2 == 0 ? Cream : Pink, rng);
        for (int i = 0; i < 7; i++) Bloom(root, new Vector3(-0.66f + i * 0.21f, 0.14f, -0.27f), R(rng, 0.12f, 0.16f), i % 2 == 0 ? 2 : 0, i % 2 == 0 ? Violet : i % 4 == 1 ? Cream : Red, rng);
        // A butterfly on the tallest flower.
        var fly = Group(root, new Vector3(0.24f, 0.55f, -0.08f), 30);
        Beam(fly, new Vector3(0, 0, -0.04f), new Vector3(0, 0.012f, 0.04f), 0.012f, Dark);
        foreach (float s in new[] { -1f, 1f }) Box(fly, 0.065f, 0.008f, 0.07f, Blue, new Vector3(s * 0.034f, 0.028f, 0), new Vector3(0, 0, s * 38));
        return root;
    }

    /// <summary>2×1: a garden bench with turned posts, a slatted back with a carved heart and a sleeping cat.</summary>
    public static Node3D GardenBench()
    {
        var root = new Node3D();
        var rng = Start(561);
        foreach (float x in new[] { -0.76f, 0.76f })
        {
            Box(root, 0.09f, 0.42f, 0.09f, WoodDark, new Vector3(x, 0.21f, -0.18f), new Vector3(5, 0, 0));
            Beam(root, new Vector3(x, 0, 0.26f), new Vector3(x, 0.46f, 0.2f), 0.09f, WoodDark);
            Beam(root, new Vector3(x, 0.42f, 0.2f), new Vector3(x, 1.0f, 0.31f), 0.085f, WoodDark);
            Ball(root, 0.055f, Wood, new Vector3(x, 1.03f, 0.315f), null, 8);
            Box(root, 0.075f, 0.075f, 0.46f, WoodDark, new Vector3(x, 0.4f, 0.01f));
            Box(root, 0.06f, 0.24f, 0.06f, WoodDark, new Vector3(x, 0.58f, -0.2f));
            Box(root, 0.11f, 0.045f, 0.5f, Wood, new Vector3(x, 0.71f, 0.0f)); // arm rest
            Cyl(root, 0.06f, 0.06f, 0.05f, Wood, new Vector3(x, 0.7f, -0.25f), null, 10);
        }
        Box(root, 1.46f, 0.06f, 0.05f, WoodDark, new Vector3(0, 0.355f, 0.02f)); // 0.52.1: joins the side rails
        for (int i = 0; i < 4; i++) Box(root, 1.78f, 0.045f, 0.105f, Boards[(i + 1) % 4], new Vector3(R(rng, -0.01f, 0.01f), 0.46f + i % 2 * 0.004f, -0.2f + i * 0.118f));
        foreach (float y in new[] { 0.6f, 0.94f }) Box(root, 1.5f, 0.09f, 0.04f, WoodLight, new Vector3(0, y, 0.225f + (y - 0.55f) * 0.19f), new Vector3(11, 0, 0));
        for (int i = 0; i < 9; i++)
            if (i != 4) Box(root, 0.085f, 0.28f, 0.028f, Boards[i % 4], new Vector3(-0.64f + i * 0.16f, 0.77f, 0.267f), new Vector3(11, 0, 0));
        Box(root, 0.24f, 0.28f, 0.034f, WoodLight, new Vector3(0, 0.77f, 0.265f), new Vector3(11, 0, 0));
        var heart = Group(root, new Vector3(0, 0.77f, 0.242f));
        foreach (float s in new[] { -1f, 1f })
        {
            Cyl(heart, 0.036f, 0.036f, 0.02f, Red, new Vector3(s * 0.027f, 0.026f, 0), new Vector3(90, 0, 0), 10);
            Box(heart, 0.074f, 0.074f, 0.018f + s * 0.002f, Red, new Vector3(0, -0.004f, 0), new Vector3(0, 0, 45));
        }
        // The cat.
        var cat = Group(root, new Vector3(0.42f, 0.485f, -0.02f), 18);
        Ball(cat, 0.12f, Ginger, new Vector3(0, 0.075f, 0), new Vector3(1.35f, 0.8f, 1f), 10);
        for (int i = 0; i < 3; i++) Box(cat, 0.035f, 0.02f, 0.13f, OrangeDark, new Vector3(-0.05f + i * 0.065f, 0.165f - Mathf.Abs(i - 1) * 0.008f, 0));
        Ball(cat, 0.07f, Ginger, new Vector3(-0.15f, 0.085f, -0.06f), null, 9);
        foreach (float s in new[] { -1f, 1f }) Cyl(cat, 0f, 0.026f, 0.055f, OrangeDark, new Vector3(-0.15f + s * 0.036f, 0.16f, -0.055f), null, 4);
        Ball(cat, 0.028f, Cream, new Vector3(-0.17f, 0.07f, -0.12f), null, 6);
        for (int i = 0; i < 5; i++) Ball(cat, 0.028f, i == 4 ? Cream : Ginger, new Vector3(0.15f - i * 0.05f, 0.03f, -0.06f - Mathf.Sin(i * 0.8f) * 0.065f), null, 6);
        return root;
    }

    /// <summary>1×1: a street lantern on a stone foot, wrought-iron arm and a hanging flower basket. It lights up at night.</summary>
    public static Node3D StreetLantern()
    {
        var root = new Node3D();
        var rng = Start(562);
        Frustum(root, 0.24f, 0.3f, 0.12f, StoneDark, new Vector3(0, 0.06f, 0));
        Frustum(root, 0.17f, 0.23f, 0.14f, StoneLight, new Vector3(0, 0.19f, 0));
        Frustum(root, 0.055f, 0.08f, 1.9f, WoodDark, new Vector3(0, 1.2f, 0));
        foreach (var (y, r) in new[] { (0.32f, 0.1f), (1.0f, 0.082f), (1.98f, 0.08f) }) Frustum(root, r, r, 0.06f, Brass, new Vector3(0, y, 0));
        Frustum(root, 0f, 0.1f, 0.13f, Iron, new Vector3(0, 2.2f, 0));
        // Arm to the front with a scroll, the lantern on a chain.
        Beam(root, new Vector3(0, 2.05f, 0.05f), new Vector3(0, 2.05f, -0.44f), 0.04f, Iron);
        for (int i = 0; i < 4; i++) // the scroll
        {
            float a0 = i * 0.52f, a1 = a0 + 0.55f;
            Beam(root, new Vector3(0, 1.72f + Mathf.Sin(a0) * 0.32f, -0.04f - (1 - Mathf.Cos(a0)) * 0.32f), new Vector3(0, 1.72f + Mathf.Sin(a1) * 0.32f, -0.04f - (1 - Mathf.Cos(a1)) * 0.32f), 0.028f, Iron);
        }
        Ball(root, 0.035f, Brass, new Vector3(0, 2.05f, -0.46f), null, 7);
        var lamp = Group(root, new Vector3(0, 1.72f, -0.38f));
        Ring(lamp, 0.018f, 0.035f, Iron, new Vector3(0, 0.29f, 0), new Vector3(90, 0, 0), 8);
        Frustum(lamp, 0.02f, 0.05f, 0.05f, Brass, new Vector3(0, 0.235f, 0), 6);
        Frustum(lamp, 0.045f, 0.15f, 0.1f, Iron, new Vector3(0, 0.17f, 0), 6);
        Frustum(lamp, 0.1f, 0.075f, 0.23f, LampGlass, new Vector3(0, 0.01f, 0), 6);
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 6;
            Beam(lamp, new Vector3(Mathf.Sin(a) * 0.08f, -0.1f, Mathf.Cos(a) * 0.08f), new Vector3(Mathf.Sin(a) * 0.107f, 0.125f, Mathf.Cos(a) * 0.107f), 0.018f, Iron);
        }
        Frustum(lamp, 0.1f, 0.07f, 0.035f, Iron, new Vector3(0, -0.115f, 0), 6);
        Ball(lamp, 0.022f, Brass, new Vector3(0, -0.145f, 0), null, 6);
        // Flower basket at the back.
        Beam(root, new Vector3(0, 1.6f, 0.03f), new Vector3(0, 1.6f, 0.3f), 0.03f, Iron);
        var basket = Group(root, new Vector3(0, 1.36f, 0.27f));
        foreach (float s in new[] { -1f, 1f }) Beam(basket, new Vector3(s * 0.09f, 0.02f, 0), new Vector3(0, 0.24f, 0), 0.012f, Rope);
        Cyl(basket, 0.12f, 0.07f, 0.11f, Thatch[1], Vector3.Zero, null, 9);
        for (int i = 0; i < 7; i++)
        {
            float a = i * 0.9f;
            Ball(basket, 0.05f, i % 2 == 0 ? Leaf : LeafLight, new Vector3(Mathf.Cos(a) * 0.09f, 0.07f, Mathf.Sin(a) * 0.09f), null, 6);
            Ball(basket, 0.028f, i % 3 == 0 ? Cream : Red, new Vector3(Mathf.Cos(a) * 0.105f, 0.105f, Mathf.Sin(a) * 0.105f), null, 5);
        }
        Tuft(root, new Vector3(0.27f, 0, 0.12f), 0.16f, rng);
        Tuft(root, new Vector3(-0.24f, 0, -0.18f), 0.13f, rng);
        return root;
    }

    /// <summary>1×1: a bearded gnome guardian of light stone with spear and round shield on a stepped plinth.</summary>
    public static Node3D GuardianStatue()
    {
        var root = new Node3D();
        var rng = Start(563);
        Box(root, 0.92f, 0.13f, 0.92f, StoneDark, new Vector3(0, 0.065f, 0));
        Box(root, 0.8f, 0.08f, 0.8f, Stone, new Vector3(0, 0.165f, 0));
        StoneBody(root, 0.66f, 0.26f, 0.66f, 0.2f, Masonry, rng, 0, 0, 0.13f, false);
        Box(root, 0.76f, 0.06f, 0.76f, StoneLight, new Vector3(0, 0.485f, 0));
        Box(root, 0.34f, 0.15f, 0.03f, Brass, new Vector3(0, 0.33f, -0.36f));
        foreach (float y in new[] { 0.3f, 0.35f }) Box(root, 0.24f, 0.016f, 0.012f, WoodDark, new Vector3(0, y, -0.378f));
        var g = Group(root, new Vector3(0, 0.51f, 0));
        foreach (float s in new[] { -1f, 1f })
        {
            Ball(g, 0.1f, MarbleDark, new Vector3(s * 0.11f, 0.055f, -0.05f), new Vector3(0.95f, 0.75f, 1.45f), 9); // boots
            Cyl(g, 0.075f, 0.085f, 0.16f, Marble, new Vector3(s * 0.105f, 0.16f, 0), null, 8);
        }
        Cyl(g, 0.17f, 0.265f, 0.42f, Marble, new Vector3(0, 0.42f, 0), null, 12); // coat
        Cyl(g, 0.275f, 0.28f, 0.045f, MarbleDark, new Vector3(0, 0.23f, 0), null, 12);
        Cyl(g, 0.232f, 0.24f, 0.06f, MarbleDark, new Vector3(0, 0.41f, 0), null, 12); // belt
        Box(g, 0.09f, 0.09f, 0.03f, Marble, new Vector3(0, 0.41f, -0.24f));
        Ball(g, 0.19f, Marble, new Vector3(0, 0.62f, 0), new Vector3(1.15f, 0.72f, 1f), 10); // shoulders
        Ball(g, 0.135f, Marble, new Vector3(0, 0.8f, -0.01f), null, 10);
        for (int i = 0; i < 9; i++) // beard
        {
            float x = (i % 3 - 1) * (0.075f - i / 3 * 0.018f), y = 0.74f - i / 3 * 0.075f;
            Ball(g, 0.056f - i / 3 * 0.006f, MarbleDark, new Vector3(x, y, -0.13f - i / 3 * 0.022f), new Vector3(0.9f, 1.45f, 0.8f), 6);
        }
        Ball(g, 0.036f, Marble, new Vector3(0, 0.815f, -0.15f), null, 7); // nose
        foreach (float s in new[] { -1f, 1f }) Box(g, 0.06f, 0.022f, 0.03f, MarbleDark, new Vector3(s * 0.055f, 0.855f, -0.125f), new Vector3(0, s * 15, s * 12));
        Cyl(g, 0.17f, 0.18f, 0.05f, MarbleDark, new Vector3(0, 0.89f, 0), null, 12); // pointed hat with a bend
        Cyl(g, 0.085f, 0.155f, 0.2f, Marble, new Vector3(0, 1.0f, 0.01f), new Vector3(4, 0, 0), 10);
        Cyl(g, 0.02f, 0.085f, 0.2f, Marble, new Vector3(0, 1.17f, 0.045f), new Vector3(20, 0, 0), 9);
        // Right arm with the spear, left arm behind the shield.
        Beam(g, new Vector3(0.19f, 0.64f, 0), new Vector3(0.31f, 0.48f, -0.1f), 0.085f, Marble);
        Beam(g, new Vector3(0.31f, 0.48f, -0.1f), new Vector3(0.33f, 0.58f, -0.2f), 0.075f, Marble);
        Ball(g, 0.055f, MarbleDark, new Vector3(0.33f, 0.6f, -0.21f), null, 7);
        Cyl(g, 0.02f, 0.02f, 1.38f, Stone, new Vector3(0.33f, 0.69f, -0.23f), null, 7);
        Cyl(g, 0f, 0.05f, 0.17f, StoneDark, new Vector3(0.33f, 1.45f, -0.23f), null, 4);
        Beam(g, new Vector3(-0.19f, 0.64f, 0), new Vector3(-0.27f, 0.46f, -0.16f), 0.085f, Marble);
        var shield = Group(g, new Vector3(-0.23f, 0.44f, -0.25f), 14);
        Cyl(shield, 0.19f, 0.19f, 0.04f, MarbleDark, Vector3.Zero, new Vector3(90, 0, 0), 16);
        Ring(shield, 0.165f, 0.205f, Marble, new Vector3(0, 0, -0.015f), new Vector3(90, 0, 0), 16);
        Ball(shield, 0.05f, Marble, new Vector3(0, 0, -0.03f), null, 8);
        for (int i = 0; i < 6; i++) Ball(shield, 0.015f, Marble, new Vector3(Mathf.Cos(i * 1.047f) * 0.12f, Mathf.Sin(i * 1.047f) * 0.12f, -0.025f), null, 5);
        // Moss and flowers at the foot.
        foreach (var (x, y, z) in new[] { (0.35f, 0.52f, 0.28f), (-0.36f, 0.2f, 0.37f), (0.42f, 0.13f, -0.38f) }) Ball(root, 0.075f, Lichen, new Vector3(x, y, z), new Vector3(1.4f, 0.4f, 1f), 7);
        for (int i = 0; i < 5; i++) Bloom(root, new Vector3(-0.4f + i * 0.06f, 0.12f, -0.4f), R(rng, 0.09f, 0.15f), 0, i % 2 == 0 ? Red : Cream, rng);
        return root;
    }

    /// <summary>2×2: a fountain of three tiers with a stone fish on top; <paramref name="water"/> = transparent water.</summary>
    public static Node3D Fountain(Material water)
    {
        var root = new Node3D();
        var rng = Start(564);
        Frustum(root, 0.93f, 0.96f, 0.1f, StoneDark, new Vector3(0, 0.05f, 0), 12);
        const int n = 12;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.Tau / n;
            var side = Group(root, Vector3.Zero, Mathf.RadToDeg(a));
            Box(side, 0.415f, 0.3f, 0.13f, Joint, new Vector3(0, 0.24f, 0.775f));
            for (int c = 0; c < 2; c++)
            {
                float split = c == 0 ? -0.05f : 0.06f;
                Box(side, 0.2f + split - 0.015f, 0.12f, 0.05f, Pick(rng, Masonry), new Vector3(-0.2f + (0.2f + split) / 2, 0.165f + c * 0.135f, 0.835f + R(rng, 0, 0.012f)));
                Box(side, 0.2f - split - 0.015f, 0.12f, 0.05f, Pick(rng, Masonry), new Vector3(0.2f - (0.2f - split) / 2, 0.165f + c * 0.135f, 0.835f + R(rng, 0, 0.012f)));
            }
            Box(side, 0.468f - i % 2 * 0.012f, 0.075f, 0.2f, i % 3 == 0 ? Ashlars[1] : StoneLight, new Vector3(0, 0.42f + i % 2 * 0.006f, 0.775f)); // rim
        }
        Cyl(root, 0.74f, 0.74f, 0.04f, C(0.18f, 0.36f, 0.48f), new Vector3(0, 0.12f, 0), null, 12); // the ground below the water
        Cyl(root, 0.73f, 0.73f, 0.03f, water, new Vector3(0, 0.34f, 0), null, 20);
        // Pillar, big bowl, small bowl.
        Frustum(root, 0.2f, 0.26f, 0.22f, StoneLight, new Vector3(0, 0.24f, 0));
        Frustum(root, 0.1f, 0.15f, 0.5f, Marble, new Vector3(0, 0.6f, 0));
        foreach (float y in new[] { 0.38f, 0.8f }) Cyl(root, 0.15f, 0.15f, 0.045f, StoneLight, new Vector3(0, y, 0), null, 14);
        Cyl(root, 0.43f, 0.15f, 0.14f, Marble, new Vector3(0, 0.9f, 0), null, 18);
        Ring(root, 0.38f, 0.46f, StoneLight, new Vector3(0, 0.975f, 0), null, 18);
        Cyl(root, 0.39f, 0.39f, 0.02f, water, new Vector3(0, 0.98f, 0), null, 18);
        Cyl(root, 0.065f, 0.09f, 0.26f, Marble, new Vector3(0, 1.08f, 0), null, 10);
        Cyl(root, 0.23f, 0.08f, 0.09f, Marble, new Vector3(0, 1.24f, 0), null, 14);
        Ring(root, 0.195f, 0.245f, StoneLight, new Vector3(0, 1.29f, 0), null, 14);
        Cyl(root, 0.2f, 0.2f, 0.02f, water, new Vector3(0, 1.295f, 0), null, 14);
        // The fish, head up, tail curled.
        var fish = Group(root, new Vector3(0, 1.28f, 0), 20);
        Ball(fish, 0.085f, MarbleDark, new Vector3(0, 0.08f, 0), new Vector3(0.9f, 1.25f, 1.1f), 9);
        Cyl(fish, 0.045f, 0.08f, 0.13f, MarbleDark, new Vector3(0, 0.2f, -0.025f), new Vector3(-16, 0, 0), 9);
        Ring(fish, 0.022f, 0.056f, Marble, new Vector3(0, 0.265f, -0.045f), new Vector3(-16, 0, 0), 9);
        foreach (float s in new[] { -1f, 1f })
        {
            Ball(fish, 0.018f, Dark, new Vector3(s * 0.052f, 0.215f, -0.055f), null, 5);
            Box(fish, 0.09f, 0.06f, 0.016f, Marble, new Vector3(s * 0.105f, 0.09f, 0), new Vector3(0, s * -20, s * 28));
            Box(fish, 0.075f, 0.1f, 0.018f, Marble, new Vector3(s * 0.035f, 0.13f, 0.135f), new Vector3(-30, 0, s * -30));
        }
        // Water: a jet, veils over the rims, arcs into the basin.
        void Arc(Vector3 from, float yaw, float reach, float up, float drop, float thick, int steps)
        {
            var arm = Group(root, from, yaw);
            Vector3 P(float t) => new(0, up * 4 * t * (1 - t) - drop * t * t, -reach * t);
            for (int i = 0; i < steps; i++) Beam(arm, P(i / (float)steps), P((i + 1.1f) / steps), thick * (1f - i * 0.05f), water);
        }
        for (int i = 0; i < 3; i++) Arc(new Vector3(0, 1.54f, 0), 20 + i * 120, 0.13f, 0.06f, 0.24f, 0.022f, 4);
        for (int i = 0; i < 6; i++) Arc(new Vector3(0, 1.3f, 0), i * 60, 0.31f, 0.05f, 0.33f, 0.026f, 5);
        for (int i = 0; i < 8; i++) Arc(new Vector3(Mathf.Sin(-i * Mathf.Pi / 4) * -0.4f, 1.0f, Mathf.Cos(i * Mathf.Pi / 4) * -0.4f), -i * 45, 0.18f, 0.03f, 0.66f, 0.032f, 5);
        // Water lilies.
        foreach (var (a, r) in new[] { (0.5f, 0.52f), (2.6f, 0.5f), (4.4f, 0.55f) })
        {
            var at = new Vector3(Mathf.Cos(a) * r, 0.362f, Mathf.Sin(a) * r);
            Cyl(root, 0.075f, 0.075f, 0.012f, Leaf, at, null, 9);
            Cyl(root, 0.05f, 0.05f, 0.012f, LeafLight, at + new Vector3(0.1f, 0.003f, 0.05f), null, 8);
            for (int i = 0; i < 5; i++) Ball(root, 0.02f, Pink, at + new Vector3(Mathf.Cos(i * 1.26f) * 0.022f, 0.025f, Mathf.Sin(i * 1.26f) * 0.022f), new Vector3(1, 1.5f, 1), 5);
            Ball(root, 0.014f, Yellow, at + new Vector3(0, 0.045f, 0), null, 5);
        }
        foreach (var (a, y) in new[] { (1.1f, 0.12f), (3.3f, 0.45f), (5.2f, 0.12f) }) Ball(root, 0.07f, Lichen, new Vector3(Mathf.Cos(a) * 0.86f, y, Mathf.Sin(a) * 0.86f), new Vector3(1.2f, 0.45f, 1.2f), 7);
        return root;
    }

    /// <summary>1×1: three round hay bales, a pitchfork and a hen that has settled on top.</summary>
    public static Node3D HayBales()
    {
        var root = new Node3D();
        var rng = Start(565);
        void Bale(Vector3 pos, float yaw)
        {
            var b = Group(root, pos, yaw);
            var lie = new Vector3(0, 0, 90);
            Cyl(b, 0.205f, 0.205f, 0.4f, Thatch[1], Vector3.Zero, lie, 14);
            for (int i = 0; i < 14; i++) // bundles of straw round the bale
            {
                float a = Mathf.Tau * i / 14, r = 0.2f + R(rng, 0, 0.012f);
                Box(b, 0.41f + R(rng, -0.02f, 0.02f), 0.1f, 0.04f, Pick(rng, Thatch), new Vector3(0, Mathf.Sin(a) * r, Mathf.Cos(a) * r), new Vector3(-Mathf.RadToDeg(a), 0, 0));
            }
            for (int i = 0; i < 3; i++) Cyl(b, 0.165f - i * 0.05f, 0.165f - i * 0.05f, 0.424f + i * 0.012f, Thatch[(i + 2) % 3], Vector3.Zero, lie, 14); // the winding
            foreach (float x in new[] { -0.12f, 0.12f }) Cyl(b, 0.244f, 0.244f, 0.024f, WoodDark, new Vector3(x, 0, 0), lie, 24);
            for (int i = 0; i < 8; i++) // stalks sticking out
            {
                float a = R(rng, 0, Mathf.Tau), x = R(rng, -0.17f, 0.17f);
                var from = new Vector3(x, Mathf.Sin(a) * 0.2f, Mathf.Cos(a) * 0.2f);
                Beam(b, from, new Vector3(x + R(rng, -0.05f, 0.05f), from.Y * 1.38f, from.Z * 1.38f), 0.012f, Thatch[2]);
            }
        }
        Bale(new Vector3(-0.235f, 0.232f, 0.06f), 82);
        Bale(new Vector3(0.235f, 0.232f, 0.03f), 97);
        Bale(new Vector3(0.0f, 0.62f, 0.05f), 86);
        for (int i = 0; i < 16; i++) // loose straw
        {
            float x = R(rng, -0.42f, 0.42f), z = R(rng, -0.44f, -0.22f);
            Box(root, R(rng, 0.12f, 0.24f), 0.014f, 0.02f, Pick(rng, Thatch), new Vector3(x, 0.014f + i % 4 * 0.008f, z), new Vector3(0, R(rng, 0, 180), R(rng, -5, 5)));
        }
        // Pitchfork leaning at the right.
        var foot = new Vector3(0.44f, 0.04f, -0.36f);
        var end = new Vector3(0.36f, 1.12f, 0.2f);
        Beam(root, foot.Lerp(end, 0.24f), end, 0.028f, WoodLight);
        Beam(root, foot.Lerp(end, 0.23f) + new Vector3(-0.08f, 0, 0), foot.Lerp(end, 0.23f) + new Vector3(0.08f, 0, 0), 0.022f, Iron);
        for (int i = -1; i <= 1; i++) Beam(root, foot.Lerp(end, 0.23f) + new Vector3(i * 0.075f, 0, 0), foot + new Vector3(i * 0.07f, 0, -0.03f), 0.016f, Iron);
        // The hen.
        var hen = Group(root, new Vector3(0.0f, 0.86f, 0.05f), 38);
        for (int i = 0; i < 9; i++) Beam(hen, new Vector3(Mathf.Cos(i * 0.7f) * 0.05f, -0.01f, Mathf.Sin(i * 0.7f) * 0.05f), new Vector3(Mathf.Cos(i * 0.7f) * 0.15f, 0.03f, Mathf.Sin(i * 0.7f) * 0.15f), 0.018f, Thatch[i % 3]); // nest
        Ball(hen, 0.1f, Cream, new Vector3(0, 0.085f, 0), new Vector3(0.9f, 0.85f, 1.25f), 10);
        foreach (float s in new[] { -1f, 1f }) Ball(hen, 0.065f, C(0.85f, 0.79f, 0.67f), new Vector3(s * 0.066f, 0.095f, 0.02f), new Vector3(0.5f, 0.75f, 1.35f), 8);
        for (int i = -1; i <= 1; i++) Beam(hen, new Vector3(0, 0.1f, 0.09f), new Vector3(i * 0.035f, 0.21f, 0.165f), 0.035f, C(0.85f, 0.79f, 0.67f));
        Cyl(hen, 0.035f, 0.06f, 0.11f, Cream, new Vector3(0, 0.17f, -0.085f), new Vector3(-14, 0, 0), 8);
        Ball(hen, 0.046f, Cream, new Vector3(0, 0.235f, -0.1f), null, 8);
        Cyl(hen, 0f, 0.016f, 0.045f, Orange, new Vector3(0, 0.23f, -0.155f), new Vector3(-90, 0, 0), 5);
        for (int i = 0; i < 3; i++) Ball(hen, 0.017f, Red, new Vector3(0, 0.285f - Mathf.Abs(i - 1) * 0.008f, -0.13f + i * 0.026f), null, 5);
        Ball(hen, 0.014f, Red, new Vector3(0, 0.195f, -0.145f), new Vector3(1, 1.5f, 1), 5);
        foreach (float s in new[] { -1f, 1f }) Ball(hen, 0.008f, Dark, new Vector3(s * 0.041f, 0.245f, -0.118f), null, 5);
        return root;
    }

    /// <summary>1×1: two standing casks, one of them full of apples, and a lying one with a tap over a mug.</summary>
    public static Node3D Casks()
    {
        var root = new Node3D();
        var rng = Start(566);
        var a = Group(root, new Vector3(-0.23f, 0, 0.21f));
        Cask(a, 0.2f, 0.6f, rng);
        Cyl(a, 0.155f, 0.155f, 0.02f, WoodLight, new Vector3(0, 0.575f, 0), null, 14);
        Box(a, 0.29f, 0.022f, 0.03f, Wood, new Vector3(0, 0.583f, 0), new Vector3(0, 25, 0));
        Cyl(a, 0.022f, 0.022f, 0.035f, Cut, new Vector3(0.07f, 0.59f, -0.05f), null, 8); // bung
        var b = Group(root, new Vector3(0.22f, 0, 0.24f), 15);
        Cask(b, 0.19f, 0.52f, rng);
        for (int i = 0; i < 8; i++)
        {
            float q = i == 7 ? 0f : 0.095f, at = i * 0.9f;
            var p = new Vector3(Mathf.Cos(at) * q, i == 7 ? 0.585f : 0.53f + i % 2 * 0.012f, Mathf.Sin(at) * q);
            Ball(b, 0.056f, i % 3 == 1 ? LeafLight : Red, p, null, 8);
            Beam(b, p + new Vector3(0, 0.045f, 0), p + new Vector3(0.01f, 0.078f, 0), 0.01f, WoodDark);
        }
        // The lying cask on a cradle, its head towards the front.
        foreach (float z in new[] { -0.32f, -0.06f })
        {
            Box(root, 0.34f, 0.05f, 0.06f, WoodDark, new Vector3(0.0f, 0.035f, z));
            foreach (float s in new[] { -1f, 1f }) Box(root, 0.09f, 0.09f, 0.055f, Wood, new Vector3(s * 0.125f, 0.09f, z), new Vector3(0, 0, s * 40));
        }
        var c = Group(root, new Vector3(0, 0.235f, 0.03f));
        c.RotationDegrees = new Vector3(-90, 0, 0);
        Cask(c, 0.172f, 0.48f, rng);
        var head = Group(root, new Vector3(0, 0.235f, -0.45f));
        Cyl(head, 0.137f, 0.137f, 0.03f, WoodLight, new Vector3(0, 0, 0.012f), new Vector3(90, 0, 0), 14);
        Box(head, 0.25f, 0.03f, 0.02f, Wood, new Vector3(0, 0.045f, -0.004f));
        Cyl(head, 0.016f, 0.016f, 0.075f, Brass, new Vector3(0, -0.05f, -0.035f), new Vector3(90, 0, 0), 8);
        Cyl(head, 0.014f, 0.014f, 0.05f, Brass, new Vector3(0, -0.07f, -0.066f), null, 8);
        Box(head, 0.05f, 0.014f, 0.016f, Brass, new Vector3(0, -0.022f, -0.05f));
        // Mug with foam under the tap, a rope coil beside it.
        var mug = Group(root, new Vector3(-0.27f, 0, -0.33f), 30);
        Cyl(mug, 0.05f, 0.056f, 0.12f, Boards[1], new Vector3(0, 0.06f, 0), null, 10);
        foreach (float y in new[] { 0.025f, 0.095f }) Cyl(mug, 0.059f, 0.059f, 0.014f, Brass, new Vector3(0, y, 0), null, 10);
        for (int i = 0; i < 4; i++) Ball(mug, 0.027f, Cream, new Vector3(Mathf.Cos(i * 1.6f) * 0.024f, 0.128f, Mathf.Sin(i * 1.6f) * 0.024f), null, 6);
        Ring(mug, 0.022f, 0.038f, WoodDark, new Vector3(0.07f, 0.062f, 0), new Vector3(90, 0, 0), 8);
        for (int i = 0; i < 3; i++) Ring(root, 0.055f - i * 0.006f, 0.095f - i * 0.006f, Rope, new Vector3(0.31f, 0.022f + i * 0.032f, -0.27f), null, 14);
        return root;
    }

    /// <summary>1×1: a signpost with three carved arrow boards, a shingled cap, a climbing plant and a little lantern.</summary>
    public static Node3D SignPost()
    {
        var root = new Node3D();
        var rng = Start(567);
        Rocks(root, new Vector3(0, 0, 0), 0.17f, 0.12f, 8, Masonry, rng);
        Frustum(root, 0.06f, 0.08f, 2.0f, Boards[0], new Vector3(0, 1.0f, 0), 6);
        foreach (float y in new[] { 0.62f, 1.96f }) Frustum(root, 0.088f, 0.088f, 0.045f, WoodDark, new Vector3(0, y, 0), 6);
        Spire(root, new Vector3(0, 1.98f, 0), 0.2f, 0.01f, 0.2f, 3, 4, RedTiles);
        Ball(root, 0.032f, Brass, new Vector3(0, 2.2f, 0), null, 7);
        var boards = new (float Y, float Yaw, StandardMaterial3D M, StandardMaterial3D Mark)[] { (1.76f, 25f, WoodLight, Red), (1.5f, 158f, Boards[1], BlueDark), (1.24f, -62f, WoodLight, Leaf) };
        foreach (var (y, yaw, m, mark) in boards)
        {
            var arm = Group(root, new Vector3(0, y, 0), yaw);
            arm.RotationDegrees = new Vector3(0, yaw, R(rng, -4f, 4f));
            Box(arm, 0.52f, 0.17f, 0.04f, m, new Vector3(0.24f, 0, -0.075f));
            Add(arm, new PrismMesh { Size = new Vector3(0.17f, 0.12f, 0.04f) }, m, new Vector3(0.558f, 0, -0.075f), new Vector3(0, 0, -90));
            foreach (float s in new[] { -1f, 1f })
            {
                Box(arm, 0.5f, 0.014f, 0.052f, WoodDark, new Vector3(0.24f, s * 0.068f, -0.075f));
                Ball(arm, 0.014f, Iron, new Vector3(0.0f + s * 0.02f, s * 0.04f, -0.1f), null, 5);
            }
            float x = 0.1f; // carved letters
            for (int i = 0; i < 4; i++)
            {
                float w = 0.045f + (i * 7 + (int)(y * 10)) % 3 * 0.018f;
                Box(arm, w, 0.05f - i % 2 * 0.015f, 0.054f, WoodDark, new Vector3(x + w / 2, i % 2 * -0.006f, -0.075f));
                x += w + 0.024f;
            }
            Cyl(arm, 0.025f, 0.025f, 0.054f, mark, new Vector3(0.47f, 0, -0.075f), new Vector3(90, 0, 0), 9);
        }
        for (int i = 0; i < 16; i++) // climbing plant round the post
        {
            float t = i / 15f, an = t * 9f, r = 0.085f - t * 0.012f;
            Ball(root, 0.036f, i % 3 == 0 ? LeafLight : Leaf, new Vector3(Mathf.Cos(an) * r, 0.1f + t * 0.95f, Mathf.Sin(an) * r), new Vector3(1, 0.8f, 1), 5);
            if (i % 4 == 2) Ball(root, 0.024f, Violet, new Vector3(Mathf.Cos(an) * (r + 0.03f), 0.12f + t * 0.95f, Mathf.Sin(an) * (r + 0.03f)), null, 5);
        }
        for (int i = 0; i < 3; i++) Tuft(root, new Vector3(Mathf.Cos(i * 2.2f + 0.4f) * 0.28f, 0, Mathf.Sin(i * 2.2f + 0.4f) * 0.28f), 0.15f, rng);
        return root;
    }

    /// <summary>1×1: a scarecrow in a patched coat with a stitched smile, a crow that is not impressed and pumpkins at its foot.</summary>
    public static Node3D Scarecrow()
    {
        var root = new Node3D();
        var rng = Start(568);
        Ball(root, 0.2f, Soil, new Vector3(0, 0.0f, 0), new Vector3(1.4f, 0.4f, 1.2f), 9);
        Frustum(root, 0.035f, 0.045f, 1.8f, WoodDark, new Vector3(0, 0.9f, 0), 6);
        // Everything above leans a little to one side.
        var f = Group(root, new Vector3(0, 0.95f, 0), -6);
        f.RotationDegrees = new Vector3(0, -6, 3);
        Beam(f, new Vector3(-0.56f, 0.46f, 0), new Vector3(0.56f, 0.4f, 0), 0.05f, Wood);
        Frustum(f, 0.17f, 0.23f, 0.46f, Blue, new Vector3(0, 0.25f, 0), 8);
        Ball(f, 0.17f, Blue, new Vector3(0, 0.45f, 0), new Vector3(1.2f, 0.55f, 0.95f), 9);
        Cyl(f, 0.235f, 0.25f, 0.05f, BlueDark, new Vector3(0, 0.05f, 0), null, 8);
        foreach (float s in new[] { -1f, 1f })
        {
            float y0 = 0.43f - s * 0.015f;
            Cyl(f, 0.075f, 0.105f, 0.32f, Blue, new Vector3(s * 0.28f, y0, 0), new Vector3(0, 0, -s * 90 - 3), 8);
            Cyl(f, 0.09f, 0.085f, 0.04f, BlueDark, new Vector3(s * 0.44f, y0 - s * 0.012f, 0), new Vector3(0, 0, -s * 90 - 3), 8);
            for (int i = 0; i < 9; i++) // straw hands
            {
                float a = i * 0.7f;
                Beam(f, new Vector3(s * 0.44f, y0 - s * 0.012f, 0), new Vector3(s * R(rng, 0.56f, 0.64f), y0 + Mathf.Sin(a) * 0.075f - 0.03f, Mathf.Cos(a) * 0.075f), 0.018f, Thatch[i % 3]);
            }
        }
        for (int i = 0; i < 18; i++) // straw below the coat
        {
            float a = Mathf.Tau * i / 18;
            Beam(f, new Vector3(Mathf.Cos(a) * 0.19f, 0.06f, Mathf.Sin(a) * 0.19f), new Vector3(Mathf.Cos(a) * R(rng, 0.15f, 0.26f), R(rng, -0.17f, -0.09f), Mathf.Sin(a) * R(rng, 0.15f, 0.26f)), 0.024f, Thatch[i % 3]);
        }
        Cyl(f, 0.21f, 0.215f, 0.035f, Rope, new Vector3(0, 0.16f, 0), null, 10);
        Beam(f, new Vector3(0.05f, 0.16f, -0.21f), new Vector3(0.08f, 0.03f, -0.25f), 0.022f, Rope);
        Box(f, 0.11f, 0.11f, 0.02f, Red, new Vector3(0.075f, 0.3f, -0.185f), new Vector3(7, -14, 8)); // patches
        Box(f, 0.09f, 0.08f, 0.02f, Gold, new Vector3(-0.1f, 0.12f, -0.212f), new Vector3(7, 20, -10));
        foreach (float y in new[] { 0.24f, 0.36f }) Cyl(f, 0.018f, 0.018f, 0.03f, Brass, new Vector3(-0.02f, y, -0.19f), new Vector3(90, 0, 0), 7);
        // Scarf, sack head with button eyes and a stitched smile, hat.
        Cyl(f, 0.1f, 0.125f, 0.07f, Red, new Vector3(0, 0.555f, 0), null, 9);
        Beam(f, new Vector3(-0.07f, 0.55f, -0.1f), new Vector3(-0.12f, 0.33f, -0.19f), 0.07f, Red, 0.022f);
        Ball(f, 0.145f, Sackcloth, new Vector3(0, 0.7f, 0), new Vector3(1, 1.02f, 0.95f), 11);
        foreach (float s in new[] { -1f, 1f })
        {
            Cyl(f, 0.026f, 0.026f, 0.02f, Dark, new Vector3(s * 0.053f, 0.725f, -0.13f), new Vector3(90, -s * 20, 0), 9);
            Ball(f, 0.028f, Pink, new Vector3(s * 0.085f, 0.672f, -0.108f), new Vector3(1, 0.7f, 0.5f), 6);
        }
        Cyl(f, 0f, 0.022f, 0.08f, Orange, new Vector3(0, 0.695f, -0.17f), new Vector3(-90, 0, 0), 6);
        for (int i = 0; i < 5; i++)
        {
            float x = (i - 2) * 0.026f;
            Box(f, 0.03f, 0.01f, 0.012f, WoodDark, new Vector3(x, 0.638f + x * x * 7f, -0.127f + x * x * 3f), new Vector3(0, 0, x * 650));
            if (i % 2 == 1) Box(f, 0.008f, 0.03f, 0.014f, WoodDark, new Vector3(x, 0.638f + x * x * 7f, -0.129f + x * x * 3f));
        }
        var hat = Group(f, new Vector3(0, 0.8f, 0.01f));
        hat.RotationDegrees = new Vector3(4, 0, -7);
        Cyl(hat, 0.29f, 0.31f, 0.025f, Thatch[1], Vector3.Zero, null, 14);
        for (int i = 0; i < 12; i++) Beam(hat, new Vector3(Mathf.Cos(i * 0.52f) * 0.25f, 0.004f, Mathf.Sin(i * 0.52f) * 0.25f), new Vector3(Mathf.Cos(i * 0.52f + 0.06f) * R(rng, 0.33f, 0.36f), -0.02f, Mathf.Sin(i * 0.52f + 0.06f) * R(rng, 0.33f, 0.36f)), 0.022f, Thatch[i % 3]);
        Cyl(hat, 0.115f, 0.155f, 0.12f, Thatch[2], new Vector3(0, 0.065f, 0), null, 11);
        Cyl(hat, 0.03f, 0.115f, 0.09f, Thatch[0], new Vector3(0.012f, 0.165f, 0), new Vector3(0, 0, -8), 10);
        Cyl(hat, 0.152f, 0.163f, 0.04f, Red, new Vector3(0, 0.035f, 0), null, 11);
        for (int i = 0; i < 5; i++) Box(hat, 0.026f, 0.008f, 0.024f, Yellow, new Vector3(0.09f + Mathf.Cos(i * 1.26f) * 0.026f, 0.045f + Mathf.Sin(i * 1.26f) * 0.026f, -0.138f), new Vector3(90, 0, 0));
        // The crow on the arm.
        var crow = Group(f, new Vector3(0.47f, 0.585f, 0), 35);
        Ball(crow, 0.07f, Feather, Vector3.Zero, new Vector3(0.85f, 0.9f, 1.35f), 8);
        Beam(crow, new Vector3(0, 0.0f, 0.06f), new Vector3(0, -0.035f, 0.19f), 0.06f, Feather, 0.02f);
        Ball(crow, 0.045f, Feather, new Vector3(0, 0.075f, -0.07f), null, 8);
        Cyl(crow, 0f, 0.018f, 0.07f, Orange, new Vector3(0, 0.07f, -0.14f), new Vector3(-90, 0, 0), 5);
        foreach (float s in new[] { -1f, 1f })
        {
            Ball(crow, 0.011f, Cream, new Vector3(s * 0.033f, 0.09f, -0.095f), null, 5);
            Beam(crow, new Vector3(s * 0.025f, -0.05f, 0), new Vector3(s * 0.025f, -0.115f, -0.01f), 0.012f, Orange);
        }
        Pumpkin(root, new Vector3(0.27f, 0, -0.2f), 0.125f);
        Pumpkin(root, new Vector3(-0.24f, 0, -0.26f), 0.09f);
        Tuft(root, new Vector3(-0.26f, 0, 0.18f), 0.2f, rng);
        return root;
    }

    /// <summary>1×1: a tall mast on a masonry foot with a waving flag in red and blue; brass knob, halyard and flowers.</summary>
    public static Node3D FlagPole()
    {
        var root = new Node3D();
        var rng = Start(569);
        Box(root, 0.8f, 0.1f, 0.8f, StoneDark, new Vector3(0, 0.05f, 0));
        StoneBody(root, 0.6f, 0.24f, 0.6f, 0.1f, Masonry, rng, 0, 0, 0.12f, false);
        Box(root, 0.7f, 0.06f, 0.7f, StoneLight, new Vector3(0, 0.37f, 0));
        Frustum(root, 0.1f, 0.17f, 0.12f, StoneLight, new Vector3(0, 0.46f, 0));
        Frustum(root, 0.045f, 0.07f, 3.9f, WoodLight, new Vector3(0, 2.4f, 0));
        foreach (float y in new[] { 0.6f, 1.5f, 3.3f, 4.2f }) Frustum(root, 0.076f, 0.076f, 0.05f, y is > 1 and < 4 ? Red : Brass, new Vector3(0, y, 0));
        Ball(root, 0.085f, Gold, new Vector3(0, 4.42f, 0), null, 9);
        // The cloth: upright strips along a wave, a swallow tail at the end, gold seams.
        const int n = 8;
        const float top = 4.15f, h = 0.74f, len = 1.25f;
        Vector3 W(float t) => new(0.06f + t * len, -0.09f * t * t, Mathf.Sin(t * 5.6f) * 0.09f * (0.35f + t));
        for (int i = 0; i < n; i++)
        {
            Vector3 a = W(i / (float)n), b = W((i + 1f) / n), mid = (a + b) / 2;
            float yaw = -Mathf.RadToDeg(Mathf.Atan2(b.Z - a.Z, b.X - a.X)), w = new Vector2(b.X - a.X, b.Z - a.Z).Length() + 0.012f;
            float gap = i < n - 2 ? 0f : i == n - 2 ? 0.1f : 0.21f; // the tail
            foreach (float s in new[] { 1f, -1f })
            {
                float part = h / 2 - gap;
                Box(root, w, part, 0.022f, s > 0 ? Red : Blue, new Vector3(mid.X, top - h / 2 + mid.Y + s * (gap + part / 2), mid.Z), new Vector3(0, yaw, 0));
                Box(root, w, 0.04f, 0.034f, Gold, new Vector3(mid.X, top - h / 2 + mid.Y + s * (h / 2 - 0.02f), mid.Z), new Vector3(0, yaw, 0));
            }
        }
        var sun = W(0.36f) + new Vector3(0, top - h / 2, 0); // the emblem: a brass gear on both sides
        foreach (float s in new[] { -1f, 1f })
        {
            var g = Group(root, sun + new Vector3(0, 0, s * 0.03f), 0);
            Cyl(g, 0.13f, 0.13f, 0.03f, Gold, Vector3.Zero, new Vector3(90, 0, 0), 14);
            for (int i = 0; i < 8; i++) Box(g, 0.055f, 0.055f, 0.026f, Gold, new Vector3(Mathf.Cos(i * 0.785f) * 0.145f, Mathf.Sin(i * 0.785f) * 0.145f, 0), new Vector3(0, 0, i * 45));
            Cyl(g, 0.06f, 0.06f, 0.044f, Cream, Vector3.Zero, new Vector3(90, 0, 0), 12);
        }
        Beam(root, new Vector3(0.08f, 4.2f, -0.05f), new Vector3(0.1f, 1.25f, -0.06f), 0.012f, Rope);
        Box(root, 0.035f, 0.16f, 0.04f, Iron, new Vector3(0.0f, 1.25f, -0.09f));
        for (int i = 0; i < 3; i++) Ring(root, 0.022f, 0.045f, Rope, new Vector3(0.05f, 1.2f + i * 0.03f, -0.09f), new Vector3(90, 0, 0), 9);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 8;
            var at = new Vector3(Mathf.Cos(a) * 0.45f, 0.0f, Mathf.Sin(a) * 0.45f);
            if (i % 2 == 0) Bloom(root, at, 0.2f, 0, i % 4 == 0 ? Red : Cream, rng); else Tuft(root, at, 0.15f, rng);
        }
        return root;
    }

    // ---------------------------------------------------------------- benches (2 × 1)

    /// <summary>The joiner's workbench: thick planks, drawers, a wooden vice, plane, saw, mallet and shavings.</summary>
    public static Node3D Workbench()
    {
        var root = new Node3D();
        var rng = Start(570);
        const float len = 1.8f, depth = 0.78f, top = 0.94f;
        for (int i = 0; i < 4; i++) Box(root, len + i % 2 * 0.02f, 0.1f, depth / 4 - 0.01f, i == 3 ? WoodLight : Boards[(i + 1) % 4], new Vector3(0, top - 0.05f + i % 2 * 0.004f, -depth / 2 + (i + 0.5f) * depth / 4));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.09f, 0.115f, depth + 0.02f, Wood, new Vector3(s * (len / 2 - 0.02f), top - 0.052f, 0)); // breadboard ends
        for (int i = 0; i < 5; i++) Cyl(root, 0.018f, 0.018f, 0.012f, Dark, new Vector3(-0.72f + i * 0.17f, top + 0.004f, -0.29f), null, 8); // dog holes
        foreach (float x in new[] { -0.76f, 0.76f })
        {
            foreach (float z in new[] { -0.29f, 0.29f })
            {
                Box(root, 0.12f, 0.84f, 0.12f, WoodDark, new Vector3(x, 0.42f, z));
                Box(root, 0.16f, 0.07f, 0.16f, Wood, new Vector3(x, 0.035f, z));
            }
            Box(root, 0.08f, 0.09f, 0.5f, Wood, new Vector3(x, 0.26f, 0));
        }
        Box(root, 1.42f, 0.17f, 0.56f, Boards[2], new Vector3(0, 0.755f, 0.02f)); // drawers
        foreach (float x in new[] { -0.36f, 0.36f })
        {
            Box(root, 0.6f, 0.125f, 0.04f, WoodLight, new Vector3(x, 0.755f, -0.27f));
            Ball(root, 0.024f, Brass, new Vector3(x, 0.755f, -0.305f), null, 7);
        }
        for (int i = 0; i < 4; i++) Box(root, 1.6f, 0.035f, 0.135f, Pick(rng, Boards), new Vector3(0, 0.325f, -0.22f + i * 0.146f)); // shelf
        Crate(root, new Vector3(-0.47f, 0.343f, 0.02f), 0.28f, 8);
        for (int i = 0; i < 5; i++) Box(root, 0.82f, 0.035f, 0.12f, i % 2 == 0 ? WoodLight : Cut, new Vector3(0.24f + R(rng, -0.03f, 0.03f), 0.362f + i / 2 * 0.037f, -0.06f + i % 2 * 0.135f), new Vector3(0, R(rng, -2, 2), 0));
        // Wooden vice at the right of the front with its screw and handle.
        Box(root, 0.34f, 0.2f, 0.08f, Wood, new Vector3(0.56f, 0.87f, -0.47f));
        foreach (float x in new[] { -0.11f, 0.11f }) Cyl(root, 0.014f, 0.014f, 0.12f, Steel, new Vector3(0.56f + x, 0.84f, -0.42f), new Vector3(90, 0, 0), 7);
        Cyl(root, 0.028f, 0.028f, 0.11f, WoodDark, new Vector3(0.56f, 0.86f, -0.55f), new Vector3(90, 0, 0), 9);
        Beam(root, new Vector3(0.46f, 0.8f, -0.585f), new Vector3(0.66f, 0.92f, -0.585f), 0.022f, WoodLight);
        // The work piece with the plane on it and curls of shavings.
        var work = Group(root, new Vector3(-0.3f, top, 0.06f), 7);
        Box(work, 0.95f, 0.045f, 0.2f, Cut, new Vector3(0, 0.024f, 0));
        var plane = Group(work, new Vector3(0.12f, 0.048f, 0));
        Box(plane, 0.3f, 0.075f, 0.085f, Boards[0], new Vector3(0, 0.038f, 0));
        Box(plane, 0.012f, 0.13f, 0.055f, Steel, new Vector3(0.02f, 0.1f, 0), new Vector3(0, 0, 28));
        Box(plane, 0.05f, 0.05f, 0.05f, WoodDark, new Vector3(0.0f, 0.085f, 0), new Vector3(0, 0, 28));
        Cyl(plane, 0.018f, 0.024f, 0.06f, WoodDark, new Vector3(-0.1f, 0.1f, 0), null, 7);
        Box(plane, 0.035f, 0.09f, 0.03f, WoodDark, new Vector3(0.115f, 0.11f, 0), new Vector3(0, 0, -20));
        for (int i = 0; i < 9; i++) Ring(root, 0.014f, 0.027f, i % 2 == 0 ? Cut : WoodLight, new Vector3(-0.68f + i * 0.085f, top + 0.02f, -0.14f - i % 3 * 0.045f), new Vector3(i * 23 % 40, i * 47, 0), 7);
        foreach (var (x, z) in new[] { (-0.35f, -0.36f), (-0.1f, -0.42f), (0.12f, -0.38f) }) Ring(root, 0.016f, 0.03f, Cut, new Vector3(x, 0.018f, z - 0.05f), new Vector3(12, x * 200, 0), 7);
        // Mallet, jar of brushes, square, candle.
        var mallet = Group(root, new Vector3(0.42f, top + 0.05f, -0.12f), 32);
        Box(mallet, 0.11f, 0.1f, 0.19f, Wood, Vector3.Zero);
        foreach (float s in new[] { -1f, 1f }) Box(mallet, 0.116f, 0.106f, 0.02f, WoodDark, new Vector3(0, 0, s * 0.075f));
        Beam(mallet, new Vector3(0.05f, -0.01f, 0), new Vector3(0.32f, -0.03f, 0), 0.032f, WoodLight);
        Cyl(root, 0.055f, 0.048f, 0.11f, C(0.55f, 0.34f, 0.24f), new Vector3(0.72f, top + 0.055f, 0.22f), null, 10);
        for (int i = 0; i < 4; i++)
        {
            var tip = new Vector3(0.72f + (i - 1.5f) * 0.035f, top + 0.23f + i % 2 * 0.03f, 0.22f + i % 2 * 0.03f);
            Beam(root, new Vector3(0.72f + (i - 1.5f) * 0.015f, top + 0.05f, 0.22f), tip, 0.014f, WoodLight);
            Box(root, 0.022f, 0.045f, 0.02f, i % 2 == 0 ? Steel : Red, tip);
        }
        Box(root, 0.28f, 0.012f, 0.035f, Steel, new Vector3(0.42f, top + 0.012f, 0.24f), new Vector3(0, -10, 0));
        Box(root, 0.035f, 0.022f, 0.17f, WoodDark, new Vector3(0.29f, top + 0.014f, 0.17f), new Vector3(0, -10, 0));
        // The saw hanging on the right side.
        var saw = Group(root, new Vector3(len / 2 + 0.045f, 0.66f, 0.02f));
        Beam(root, new Vector3(len / 2 - 0.1f, 0.73f, 0.25f), new Vector3(len / 2 + 0.07f, 0.73f, 0.25f), 0.03f, WoodDark); // 0.52.1: its peg
        Beam(saw, new Vector3(0, 0.04f, 0.2f), new Vector3(0, -0.12f, -0.2f), 0.012f, Steel, 0.13f);
        for (int i = 0; i < 8; i++) Box(saw, 0.013f, 0.028f, 0.028f, Steel, new Vector3(0, -0.04f - i * 0.0185f, 0.19f - i * 0.046f), new Vector3(24, 0, 0));
        Ring(saw, 0.032f, 0.06f, Wood, new Vector3(0, 0.07f, 0.23f), new Vector3(0, 0, 90), 9);
        return root;
    }

    /// <summary>The weapon bench: anvil, vice and grindstone in front of a rack with swords, axe, shield, bow and arrows.</summary>
    public static Node3D WeaponBench()
    {
        var root = new Node3D();
        var rng = Start(571);
        const float top = 0.84f;
        for (int i = 0; i < 4; i++) Box(root, 1.88f, 0.1f, 0.19f, Boards[(i + 2) % 4], new Vector3(0, top - 0.05f + i % 2 * 0.004f, -0.295f + i * 0.197f));
        Box(root, 1.92f, 0.06f, 0.03f, Iron, new Vector3(0, top - 0.055f, -0.4f));
        for (int i = 0; i < 7; i++) Ball(root, 0.016f, Steel, new Vector3(-0.84f + i * 0.28f, top - 0.055f, -0.416f), null, 5);
        foreach (float x in new[] { -0.82f, 0.82f })
        {
            foreach (float z in new[] { -0.28f, 0.28f })
            {
                Box(root, 0.13f, 0.76f, 0.13f, WoodDark, new Vector3(x, 0.38f, z));
                Box(root, 0.15f, 0.07f, 0.15f, Iron, new Vector3(x, 0.04f, z));
            }
            Beam(root, new Vector3(x, 0.16f, -0.24f), new Vector3(x, 0.7f, 0.24f), 0.07f, Wood);
        }
        for (int i = 0; i < 4; i++) Box(root, 1.6f, 0.04f, 0.14f, Pick(rng, Boards), new Vector3(0, 0.2f, -0.225f + i * 0.15f));
        // On the shelf: a crate, bars of iron and a coal sack.
        Crate(root, new Vector3(-0.5f, 0.22f, 0), 0.34f, -7);
        for (int i = 0; i < 6; i++) Box(root, 0.42f, 0.055f, 0.08f, i % 2 == 0 ? Steel : Iron, new Vector3(0.05f + i / 3 * 0.02f, 0.25f + i / 3 * 0.057f, -0.1f + i % 3 * 0.095f));
        Sack(root, new Vector3(0.55f, 0.21f, 0), 0.13f, C(0.55f, 0.46f, 0.33f));
        // Rack: two posts, a boarded back, a cap beam.
        foreach (float x in new[] { -0.86f, 0.86f })
        {
            Box(root, 0.09f, 0.88f, 0.09f, WoodDark, new Vector3(x, 1.27f, 0.36f));
            Ball(root, 0.05f, Brass, new Vector3(x, 1.76f, 0.36f), null, 8);
        }
        Box(root, 1.72f, 0.62f, 0.03f, Boards[2], new Vector3(0, 1.33f, 0.385f));
        BoardWall(Group(root, new Vector3(0, 1.02f, 0.37f)), 1.7f, 0.62f, Boards, rng, 0.17f);
        Box(root, 1.86f, 0.09f, 0.12f, WoodDark, new Vector3(0, 1.68f, 0.36f));
        // On the rack: shield over two crossed swords in the middle, an axe left, a bow right.
        var arms = Group(root, new Vector3(-0.08f, 1.33f, 0.325f));
        foreach (float s in new[] { -1f, 1f })
        {
            float z = -s * 0.012f;
            Beam(arms, new Vector3(-s * 0.2f, -0.16f, z), new Vector3(s * 0.31f, 0.27f, z), 0.055f, Steel, 0.016f);
            Beam(arms, new Vector3(-s * 0.25f, -0.1f, z - 0.003f), new Vector3(-s * 0.15f, -0.22f, z - 0.003f), 0.035f, Brass, 0.035f);
            Beam(arms, new Vector3(-s * 0.28f, -0.23f, z), new Vector3(-s * 0.2f, -0.16f, z), 0.035f, s > 0 ? Red : WoodDark, 0.03f);
        }
        RoundShield(arms, 0, 0.02f, 0.155f, BlueDark, -0.055f);
        var axe = Group(root, new Vector3(-0.62f, 1.32f, 0.31f));
        axe.RotationDegrees = new Vector3(0, 0, 8);
        Beam(axe, new Vector3(0, -0.28f, 0), new Vector3(0, 0.27f, 0), 0.032f, WoodLight);
        foreach (float s in new[] { -1f, 1f }) Cyl(axe, 0.1f, 0.03f, 0.12f, Steel, new Vector3(s * 0.065f, 0.17f, 0), new Vector3(0, 0, -s * 90), 8).Scale = new Vector3(1, 1, 0.2f);
        Box(axe, 0.05f, 0.07f, 0.045f, Iron, new Vector3(0, 0.17f, 0));
        var bow = Group(root, new Vector3(0.56f, 1.33f, 0.31f));
        for (int i = 0; i < 7; i++)
        {
            Vector3 P(float t) => new(0.17f * Mathf.Sin(Mathf.Pi * t) - 0.03f, 0.3f - 0.6f * t, 0);
            Beam(bow, P(i / 7f), P((i + 1.08f) / 7f), 0.032f - Mathf.Abs(i - 3) * 0.004f, i == 3 ? Red : WoodLight);
        }
        Beam(bow, new Vector3(-0.03f, 0.3f, 0), new Vector3(-0.03f, -0.3f, 0), 0.008f, Cream);
        // On the bench: anvil with a glowing-hot blade's blank, hammer, vice, grindstone, quiver.
        Anvil(root, new Vector3(-0.33f, top, -0.1f), 1f);
        Beam(root, new Vector3(-0.52f, top + 0.275f, -0.12f), new Vector3(-0.12f, top + 0.275f, -0.06f), 0.05f, Orange, 0.016f);
        var hammer = Group(root, new Vector3(0.08f, top + 0.035f, -0.24f), -28);
        Box(hammer, 0.07f, 0.065f, 0.14f, Iron, Vector3.Zero);
        Beam(hammer, new Vector3(-0.03f, 0, 0), new Vector3(-0.32f, -0.012f, 0), 0.028f, WoodLight);
        var wheel = Group(root, new Vector3(0.42f, top, -0.02f));
        foreach (float s in new[] { -1f, 1f }) Beam(wheel, new Vector3(s * 0.075f, 0, 0), new Vector3(s * 0.075f, 0.19f, 0), 0.04f, WoodDark);
        Cyl(wheel, 0.145f, 0.145f, 0.075f, StoneLight, new Vector3(0, 0.17f, 0), new Vector3(0, 0, 90), 18);
        Cyl(wheel, 0.05f, 0.05f, 0.1f, StoneDark, new Vector3(0, 0.17f, 0), new Vector3(0, 0, 90), 10);
        Cyl(wheel, 0.014f, 0.014f, 0.25f, Iron, new Vector3(0.03f, 0.17f, 0), new Vector3(0, 0, 90), 7);
        Beam(wheel, new Vector3(0.15f, 0.17f, 0), new Vector3(0.15f, 0.08f, -0.04f), 0.022f, Iron);
        Box(root, 0.15f, 0.08f, 0.16f, Iron, new Vector3(0.8f, top + 0.04f, -0.24f)); // vice
        foreach (float z in new[] { -0.36f, -0.27f }) Box(root, 0.17f, 0.09f, 0.045f, Iron, new Vector3(0.8f, top + 0.115f, z));
        Cyl(root, 0.018f, 0.018f, 0.16f, Steel, new Vector3(0.8f, top + 0.06f, -0.42f), new Vector3(90, 0, 0), 7);
        Box(root, 0.16f, 0.018f, 0.018f, Steel, new Vector3(0.8f, top + 0.06f, -0.49f), new Vector3(0, 0, 30));
        Cyl(root, 0.07f, 0.055f, 0.24f, C(0.45f, 0.25f, 0.15f), new Vector3(-0.78f, top + 0.12f, 0.18f), null, 9);
        Cyl(root, 0.075f, 0.075f, 0.03f, Brass, new Vector3(-0.78f, top + 0.23f, 0.18f), null, 9);
        for (int i = 0; i < 5; i++)
        {
            var tip = new Vector3(-0.78f + Mathf.Cos(i * 1.26f) * 0.05f, top + 0.42f + i % 2 * 0.03f, 0.18f + Mathf.Sin(i * 1.26f) * 0.05f);
            Beam(root, new Vector3(-0.78f, top + 0.18f, 0.18f), tip, 0.011f, WoodLight);
            Box(root, 0.034f, 0.07f, 0.008f, i % 2 == 0 ? Red : Cream, tip + new Vector3(0, -0.03f, 0), new Vector3(0, i * 40, 0));
        }
        return root;
    }

    // ---------------------------------------------------------------- waypoint (1 × 1)

    /// <summary>The waypoint's post (2.2 m) with map board, lantern and a stone ring; WaypointModels adds the pennant.</summary>
    public static Node3D WaypointPost()
    {
        var root = new Node3D();
        var rng = Start(572);
        for (int i = 0; i < 9; i++)
        {
            float a = Mathf.Tau * i / 9, r = R(rng, 0.09f, 0.135f);
            Ball(root, r, Pick(rng, Masonry), new Vector3(Mathf.Cos(a) * 0.24f, r * 0.5f, Mathf.Sin(a) * 0.24f), new Vector3(1.15f, 0.85f, 1f), 7);
        }
        Ball(root, 0.2f, Soil, new Vector3(0, 0.03f, 0), new Vector3(1.1f, 0.5f, 1.1f), 8);
        Frustum(root, 0.06f, 0.078f, 2.2f, Boards[0], new Vector3(0, 1.1f, 0));
        foreach (var (y, m) in new[] { (0.5f, Red), (0.57f, Gold), (1.55f, Gold), (2.16f, Red) }) Frustum(root, 0.09f, 0.09f, 0.055f, m, new Vector3(0, y, 0));
        Frustum(root, 0.1f, 0.075f, 0.05f, WoodDark, new Vector3(0, 2.215f, 0));
        Ball(root, 0.062f, Brass, new Vector3(0, 2.28f, 0), null, 9);
        // Map board under a little roof on the front.
        var board = Group(root, new Vector3(0, 1.22f, -0.1f));
        Box(board, 0.58f, 0.36f, 0.035f, Boards[1], Vector3.Zero);
        foreach (float s in new[] { -1f, 1f })
        {
            Box(board, 0.045f, 0.42f, 0.055f, WoodDark, new Vector3(s * 0.285f, 0, 0));
            Box(board, 0.62f, 0.04f, 0.05f, WoodDark, new Vector3(0, s * 0.18f, 0));
            Box(board, 0.37f, 0.035f, 0.17f, RedTiles[s > 0 ? 0 : 1], new Vector3(s * 0.165f, 0.265f, -0.02f), new Vector3(0, 0, -s * 20));
        }
        Box(board, 0.72f - 0.24f, 0.26f, 0.012f, Cream, new Vector3(0, 0, -0.024f), new Vector3(0, 0, 2));
        foreach (var (x, y, w, h, m) in new[] { (-0.12f, 0.05f, 0.13f, 0.09f, LeafLight), (0.13f, -0.05f, 0.14f, 0.08f, Leaf), (0.12f, 0.07f, 0.09f, 0.05f, Water) }) Box(board, w, h, 0.012f, m, new Vector3(x, y, -0.03f));
        for (int i = 0; i < 5; i++) Box(board, 0.034f, 0.014f, 0.012f, Red, new Vector3(-0.17f + i * 0.065f, -0.07f + i * 0.02f + i % 2 * 0.02f, -0.036f), new Vector3(0, 0, 20 + i % 2 * 30));
        foreach (float s in new[] { -1f, 1f }) Box(board, 0.055f, 0.014f, 0.012f, Red, new Vector3(0.17f, 0.04f, -0.037f - s * 0.001f), new Vector3(0, 0, s * 45)); // the cross
        // Lantern on an iron arm at the left, grass and flowers.
        Beam(root, new Vector3(0, 1.72f, 0), new Vector3(-0.3f, 1.72f, 0), 0.03f, Iron);
        Beam(root, new Vector3(-0.03f, 1.55f, 0), new Vector3(-0.19f, 1.71f, 0), 0.022f, Iron);
        Beam(root, new Vector3(-0.28f, 1.72f, 0), new Vector3(-0.28f, 1.64f, 0), 0.014f, Iron);
        Lantern(root, new Vector3(-0.28f, 1.5f, 0), 1.25f);
        for (int i = 0; i < 4; i++)
        {
            float a = i * 1.57f + 0.5f;
            var at = new Vector3(Mathf.Cos(a) * 0.38f, 0, Mathf.Sin(a) * 0.38f);
            if (i % 2 == 0) Tuft(root, at, 0.18f, rng); else Bloom(root, at, 0.18f, 0, i == 1 ? Yellow : Cream, rng);
        }
        return root;
    }
}
