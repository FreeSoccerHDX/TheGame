using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 912.</summary>
    static Func<Look, Node3D> StoneTowerRise => StoneTowerLevels;

    /// <summary>A squat keep, a high tower with a round stair turret, a great tower with corner turrets and a spired lookout.</summary>
    static Node3D StoneTowerLevels(Look k)
    {
        var rng = Start(912);
        var root = new Node3D();
        var (deck, foot, head, crown) = k.Step switch { 0 => (2.75f, 0.76f, 0.7f, 0.84f), 1 => (4.5f, 0.92f, 0.83f, 1.04f), _ => (5.9f, 1.0f, 0.88f, 1.16f) };
        StoneTowerShaft(root, k.Step, deck, foot, head, rng);
        StoneTowerCrown(root, k.Step, deck, crown, rng);
        switch (k.Step)
        {
            case 0: // building stones left over, a pennant
                foreach (var (x, y, z, yaw) in new[] { (0.93f, 0.12f, -0.1f, 8f), (0.95f, 0.12f, 0.3f, -12f), (0.93f, 0.34f, 0.1f, 20f) }) Box(root, 0.24f, 0.24f, 0.34f, Pick(rng, Ashlars), new Vector3(x, y, z), new Vector3(0, yaw, 0));
                Flag(root, new Vector3(0.5f, deck + 0.14f, 0.5f), 1.45f, 0.5f, 0.3f, ClanGreen, Gold);
                break;
            case 1: StoneTowerStair(root, deck, rng); break;
            default: StoneTowerLookout(root, deck, rng); break;
        }
        DefenseModels.Archer(root, new Vector3(k.Step == 1 ? -0.15f : 0, deck + 0.15f, k.Step == 0 ? 0 : k.Step == 1 ? -0.15f : -0.42f), true);
        return root;
    }

    static void StoneTowerShaft(Node3D root, int step, float deck, float foot, float head, Random rng)
    {
        Box(root, foot * 2, 0.9f, foot * 2, StoneDark, new Vector3(0, -0.42f, 0)); // in the ground, for slopes
        if (step == 0) Cyl(root, 1.0f, 1.02f, 0.06f, Soil, new Vector3(0, 0, 0), null, 14);
        for (int i = 0; i < 2; i++) Box(root, foot * 2 + 0.16f - i * 0.05f, 0.2f, foot * 2 + 0.16f - i * 0.05f, i == 0 ? StoneDark : Stone, new Vector3(0, 0.1f + i * 0.19f, 0));
        float rise = deck - 0.5f;
        SquareTower(root, 0, 0, 0.36f, rise, Mathf.RoundToInt(rise / 0.36f), foot, head, rng);
        float At(float y) => Mathf.Lerp(foot, head, Mathf.Clamp((y - 0.36f) / rise, 0f, 1f)) * 2 - 0.03f;
        for (int s = 0; s < 4; s++)
        {
            float high = deck * 0.77f, low = deck * 0.42f;
            Slit(Face(root, s, At(high), At(high), 0), 0, high);
            if (s != 0 && step > 0) Slit(Face(root, s, At(low), At(low), 0), 0, low, 0.45f);
            if (step == 2) // a belt of light stone and lit windows
            {
                var belt = Face(root, s, At(3.0f), At(3.0f), 3.0f);
                Box(belt, At(3.0f) + 0.16f - s % 2 * 0.02f, 0.16f, 0.12f, StoneLight, new Vector3(0, 0, -0.01f));
            }
        }
        var front = Face(root, 0, foot * 2 + 0.06f, foot * 2 + 0.06f, 0);
        Door(front, 0, 0.36f, step == 0 ? 0.56f : 0.68f, step == 0 ? 0.95f : 1.15f, WoodDark, StoneLight, true);
        for (int i = 0; i < 2; i++) Box(root, 0.9f + i * 0.2f, 0.18f, 0.16f, i == 0 ? StoneLight : Stone, new Vector3(0, 0.27f - i * 0.18f, -foot - 0.14f - i * 0.12f));
        if (step > 0) foreach (float x in new[] { -0.62f, 0.62f }) Torch(front, x, 1.35f);
        if (step > 0) WallBanner(Face(root, 0, At(deck * 0.6f), At(deck * 0.6f), 0), 0, step == 1 ? deck * 0.63f : 4.0f, 0.5f + step * 0.06f, step == 1 ? 0.8f : 1.1f, ClanGreen);
    }

    static void StoneTowerCrown(Node3D root, int step, float deck, float half, Random rng)
    {
        float wide = half * 2;
        int corbels = 3 + step * 2;
        for (int s = 0; s < 4; s++)
        {
            var under = Face(root, s, wide - 0.4f, wide - 0.4f, 0);
            for (int i = 0; i < corbels; i++)
            {
                float x = (i - (corbels - 1) / 2f) * (wide - 0.6f) / (corbels - 1);
                Box(under, 0.17f, 0.19f, 0.34f, StoneLight, new Vector3(x, deck - 0.22f, 0.02f));
                if (step > 0) Box(under, 0.15f, 0.17f, 0.2f, Stone, new Vector3(x, deck - 0.39f, 0.07f));
            }
            var top = Face(root, s, wide, wide, deck + 0.12f);
            Box(top, wide - s % 2 * 0.4f, 0.42f, 0.2f, Joint, new Vector3(0, 0.21f, 0.1f));
            StoneWall(top, wide - 0.04f, 0.42f, Ashlars, rng, 0.21f, 0.9f);
            Merlons(Group(top, new Vector3(0, 0.42f, 0)), wide, 3 + (step + 1) / 2, 0.36f, 0.2f, 0.1f);
        }
        Box(root, wide - 0.04f, 0.26f, wide - 0.04f, StoneDark, new Vector3(0, deck, 0));
        float inside = wide - 0.42f;
        for (int i = 0; i < 6; i++) Box(root, inside, 0.03f, inside / 6 - 0.015f, Pick(rng, Boards), new Vector3(0, deck + 0.14f, (i - 2.5f) * inside / 6));
    }

    /// <summary>Level 2: a round stair turret at the back corner, from the ground to above the platform.</summary>
    static void StoneTowerStair(Node3D root, float deck, Random rng)
    {
        var at = new Vector3(0.72f, 0, 0.72f);
        const float r = 0.5f;
        float top = deck + 1.75f;
        Cyl(root, r + 0.04f, r + 0.06f, 0.8f, StoneDark, at + new Vector3(0, -0.1f, 0), null, 16);
        RoundCourses(root, at + new Vector3(0, 0.3f, 0), top - 0.3f, 14, 8, _ => r, Joint, Masonry, rng);
        Cyl(root, r + 0.07f, r + 0.02f, 0.14f, StoneLight, at + new Vector3(0, top + 0.02f, 0), null, 16);
        foreach (float yaw in new[] { 20f, -110f, 180f }) Slit(Group(Group(root, at, yaw), new Vector3(0, 0, -r)), 0, top - 0.42f, 0.4f);
        Spire(root, at + new Vector3(0, top + 0.08f, 0), 0.63f, 0.03f, 1.05f, 4, 8, Slate);
        Flag(root, at + new Vector3(0, top + 1.05f, 0), 0.7f, 0.5f, 0.3f, ClanGreen, Gold);
    }

    /// <summary>Level 3: four corner turrets under spires and a high lookout at the back of the platform.</summary>
    static void StoneTowerLookout(Node3D root, float deck, Random rng)
    {
        foreach (float x in new[] { -0.98f, 0.98f })
        foreach (float z in new[] { -0.98f, 0.98f })
        {
            var at = new Vector3(x, 0, z);
            Cyl(root, 0.3f, 0.06f, 0.55f, Stone, at + new Vector3(0, deck - 0.4f, 0), null, 12);
            RoundCourses(root, at + new Vector3(0, deck - 0.13f, 0), 1.25f, 3, 6, _ => 0.31f, Joint, Ashlars, rng);
            Cyl(root, 0.35f, 0.32f, 0.09f, StoneLight, at + new Vector3(0, deck + 1.15f, 0), null, 12);
            Spire(root, at + new Vector3(0, deck + 1.19f, 0), 0.38f, 0.02f, 0.85f, 3, 8, Slate);
            Ball(root, 0.05f, Brass, at + new Vector3(0, deck + 2.06f, 0), null, 7);
        }
        const float w = 0.92f, h = 1.95f, z0 = 0.36f;
        StoneBody(root, w, h, w, deck + 0.13f, Ashlars, rng, 0, z0, 0.28f);
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, w + 0.04f, w + 0.04f, deck + 0.13f, 0, z0);
            if (s == 0) Door(face, 0, 0.02f, 0.42f, 0.82f, WoodDark, StoneLight);
            Window(face, 0, h - 0.42f, 0.34f, 0.42f);
        }
        float eave = deck + 0.13f + h;
        Box(root, w + 0.22f, 0.13f, w + 0.22f, StoneLight, new Vector3(0, eave + 0.03f, z0));
        Spire(root, new Vector3(0, eave + 0.09f, z0), 0.92f, 0.03f, 1.6f, 5, 4, Slate);
        Flag(root, new Vector3(0, eave + 1.62f, z0), 0.95f, 0.75f, 0.42f, ClanGreen, Gold);
    }
}
