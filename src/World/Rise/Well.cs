using System;
using Godot;

namespace Gnomeworks.World;

// The well on 2 × 2: an open draw well, a roofed well on a round step, a stone well house with a copper spire.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look. Its model number is 908.</summary>
    static Func<Look, Node3D> WellRise => WellLevels;

    static Node3D WellLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(908);
        switch (Mathf.Clamp(k.Step, 0, 2))
        {
            case 0: WellOpen(root, rng); break;
            case 1: WellRoofed(root, rng); break;
            default: WellHouse(root, rng); break;
        }
        return root;
    }

    /// <summary>A round shaft of single stones with a rim and water inside.</summary>
    static void WellShaft(Node3D root, float y, float r, int courses, int stones, Random rng)
    {
        const float course = 0.17f;
        float h = courses * course, wide = Mathf.Tau * r / stones;
        Cyl(root, r + 0.02f, r + 0.04f, h - 0.05f, Joint, new Vector3(0, y + h / 2 - 0.025f, 0), null, 16);
        for (int c = 0; c < courses; c++)
        for (int i = 0; i < stones; i++)
        {
            float a = Mathf.Tau * (i + c % 2 * 0.5f) / stones;
            Box(root, wide * 1.04f, course - 0.012f, 0.15f, Pick(rng, Masonry), new Vector3(Mathf.Sin(a) * r, y + (c + 0.5f) * course, Mathf.Cos(a) * r), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        Cyl(root, r - 0.03f, r - 0.03f, 0.02f, Water, new Vector3(0, y + h - 0.03f, 0), null, 16);
        for (int i = 0; i < 10; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 10;
            Box(root, r * 0.68f, 0.09f, 0.22f, i % 2 == 0 ? StoneLight : Stone, new Vector3(Mathf.Sin(a) * r, y + h + 0.04f + i % 2 * 0.009f, Mathf.Cos(a) * r), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
    }

    static void WellBucket(Node3D root, Vector3 at)
    {
        Cyl(root, 0.125f, 0.095f, 0.19f, WoodLight, at + new Vector3(0, 0.095f, 0), null, 10);
        Cyl(root, 0.129f, 0.118f, 0.03f, Iron, at + new Vector3(0, 0.14f, 0), null, 10);
        Cyl(root, 0.105f, 0.105f, 0.012f, Water, at + new Vector3(0, 0.19f, 0), null, 10);
    }

    /// <summary>Winch between two posts at ±x: drum with rope, crank at the right, the bucket on its rope.</summary>
    static void WellWinch(Node3D root, float x, float y, float bucket)
    {
        Cyl(root, 0.05f, 0.05f, x * 2 + 0.2f, WoodDark, new Vector3(0.03f, y, 0), new Vector3(0, 0, 90), 8);
        Cyl(root, 0.1f, 0.1f, 0.44f, Rope, new Vector3(0, y, 0), new Vector3(0, 0, 90), 10);
        Box(root, 0.04f, 0.28f, 0.05f, Iron, new Vector3(x + 0.13f, y - 0.11f, 0));
        Cyl(root, 0.028f, 0.028f, 0.16f, WoodLight, new Vector3(x + 0.19f, y - 0.23f, 0), new Vector3(0, 0, 90), 6);
        Cyl(root, 0.014f, 0.014f, y - bucket - 0.15f, Rope, new Vector3(0, (y + bucket + 0.15f) / 2, -0.095f), null, 5);
        WellBucket(root, new Vector3(0, bucket, -0.095f));
    }

    /// <summary>0: a low ring of field stones, two forked posts, a winch.</summary>
    static void WellOpen(Node3D root, Random rng)
    {
        Cyl(root, 0.86f, 0.9f, 0.04f, Soil, new Vector3(0, 0.02f, 0), null, 14);
        WellShaft(root, 0.02f, 0.44f, 2, 10, rng);
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.11f, 1.12f, 0.12f, Wood, new Vector3(s * 0.62f, 0.56f, 0));
        WellWinch(root, 0.62f, 1.0f, 0.5f);
        WellBucket(root, new Vector3(-0.45f, 0.04f, -0.62f));
        Rocks(root, new Vector3(0.6f, 0.03f, -0.52f), 0.12f, 0.12f, 3, Masonry, rng);
    }

    /// <summary>1: a high shaft on a round step under a tiled roof, a bucket and flowers on it.</summary>
    static void WellRoofed(Node3D root, Random rng)
    {
        Cyl(root, 0.95f, 0.97f, 0.12f, StoneDark, new Vector3(0, 0.06f, 0), null, 16);
        for (int i = 0; i < 14; i++)
        {
            float a = Mathf.Tau * i / 14;
            Box(root, 0.36f, 0.05f, 0.24f, Pick(rng, Masonry), new Vector3(Mathf.Sin(a) * 0.82f, 0.115f + R(rng, 0, 0.012f), Mathf.Cos(a) * 0.82f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        WellShaft(root, 0.12f, 0.54f, 4, 12, rng);
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.14f, 1.78f, 0.16f, Wood, new Vector3(s * 0.75f, 1.0f, 0));
            foreach (float z in new[] { -1f, 1f }) Beam(root, new Vector3(s * 0.75f, 1.45f, z * 0.05f), new Vector3(s * 0.75f, 1.84f, z * 0.42f), 0.08f, WoodDark);
            Box(root, 0.19f, 0.1f, 1.2f, WoodDark, new Vector3(s * 0.75f, 1.87f, 0));
        }
        WellWinch(root, 0.75f, 1.52f, 0.98f);
        Gable(Group(root, Vector3.Zero), 1.52f, 1.14f, 1.93f, 0.72f, 0.16f, 0.14f, 5, 0.24f, 0.045f, RedTiles[..], Wood, WoodDark, rng);
        WellBucket(root, new Vector3(-0.4f, 0.14f, -0.78f));
        Plant(root, new Vector3(0.62f, 0.14f, -0.62f), 0.13f, C(0.62f, 0.44f, 0.78f), rng);
    }

    /// <summary>2: a well house of dressed stone: eight columns on two steps, a copper roof with a lantern, basins on three sides.</summary>
    static void WellHouse(Node3D root, Random rng)
    {
        Frustum(root, 1.03f, 1.06f, 0.14f, StoneDark, new Vector3(0, 0.07f, 0));
        Frustum(root, 0.94f, 0.96f, 0.14f, StoneLight, new Vector3(0, 0.2f, 0));
        const float y = 0.27f, rc = 0.78f, top = 1.78f;
        WellShaft(root, y, 0.46f, 3, 11, rng);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 8;
            var at = new Vector3(Mathf.Sin(a) * rc, 0, Mathf.Cos(a) * rc);
            Box(root, 0.22f, 0.14f, 0.22f, Stone, at + new Vector3(0, y + 0.07f, 0), new Vector3(0, Mathf.RadToDeg(a), 0));
            Cyl(root, 0.07f, 0.085f, top - y - 0.1f, StoneLight, at + new Vector3(0, (top + y) / 2, 0), null, 10);
            Box(root, 0.2f, 0.12f, 0.2f, Stone, at + new Vector3(0, top - 0.05f, 0), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        // Ring beam, copper roof, an open lantern with a second little roof.
        Frustum(root, 0.93f, 0.9f, 0.2f, StoneLight, new Vector3(0, top + 0.1f, 0));
        Frustum(root, 0.99f, 0.97f, 0.07f, Brass, new Vector3(0, top + 0.22f, 0));
        Spire(root, new Vector3(0, top + 0.25f, 0), 1.02f, 0.26f, 0.56f, 4, 8, CopperTiles);
        const float up = top + 0.78f;
        Frustum(root, 0.24f, 0.28f, 0.1f, StoneLight, new Vector3(0, up + 0.05f, 0));
        Frustum(root, 0.15f, 0.15f, 0.24f, LampGlass, new Vector3(0, up + 0.2f, 0));
        for (int i = 0; i < 8; i += 2)
        {
            float a = Mathf.Tau * (i + 0.5f) / 8;
            Box(root, 0.045f, 0.26f, 0.045f, Brass, new Vector3(Mathf.Sin(a) * 0.17f, up + 0.21f, Mathf.Cos(a) * 0.2f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        Spire(root, new Vector3(0, up + 0.32f, 0), 0.28f, 0.03f, 0.34f, 3, 8, CopperTiles);
        Ball(root, 0.06f, Brass, new Vector3(0, up + 0.69f, 0), null, 8);
        // The rope runs over a wheel under the roof.
        Box(root, 1.4f, 0.1f, 0.1f, WoodDark, new Vector3(0, top - 0.02f, 0));
        Cyl(root, 0.13f, 0.13f, 0.06f, Brass, new Vector3(0, top - 0.18f, -0.08f), new Vector3(0, 0, 90), 14);
        Box(root, 0.1f, 0.2f, 0.05f, Iron, new Vector3(0, top - 0.13f, -0.05f));
        Cyl(root, 0.016f, 0.016f, top - 0.18f - 1.15f, Rope, new Vector3(0, (top - 0.18f + 1.15f) / 2, -0.21f), null, 5);
        WellBucket(root, new Vector3(0, 0.98f, -0.21f));
        // Basins with spouts at the two sides and the back; the front stays free.
        for (int s = 1; s < 4; s++)
        {
            var n = Group(root, Vector3.Zero, s switch { 1 => -90, 2 => 180, _ => 90 });
            Box(n, 0.5f, 0.62f, 0.12f, StoneLight, new Vector3(0, y + 0.31f, -0.72f));
            Cyl(n, 0.035f, 0.035f, 0.14f, Brass, new Vector3(0, y + 0.42f, -0.83f), new Vector3(90, 0, 0), 8);
            Box(n, 0.03f, 0.3f, 0.03f, Water, new Vector3(0, y + 0.27f, -0.89f));
            Box(n, 0.56f, 0.36f, 0.26f, Stone, new Vector3(0, 0.27f, -0.9f));
            Box(n, 0.46f, 0.03f, 0.17f, Water, new Vector3(0, 0.45f, -0.9f));
        }
    }
}
