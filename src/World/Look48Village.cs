using System;
using Godot;

namespace Gnomeworks.World;

// 0.48 looks of the public buildings: town centre (drawn for 4×4), school, barracks, laboratory and mill (3×3), well and
// toolmaker (2×2). Conventions as in BuildingModels: origin at the footprint centre on the ground, front towards −Z.
static partial class Look48
{
    public static Node3D TownCenter()
    {
        var root = new Node3D();
        var rng = Start(490);
        // Stone terrace with a wide stair.
        StoneBody(root, 3.84f, 0.38f, 3.84f, 0f, Masonry, rng, 0, 0, 0.19f);
        Box(root, 3.7f, 0.08f, 3.7f, StoneLight, new Vector3(0, 0.41f, 0));
        for (int i = 0; i < 3; i++) Box(root, 1.3f + i * 0.14f, 0.13f, 0.16f, i % 2 == 0 ? StoneLight : Stone, new Vector3(0, 0.345f - i * 0.13f + 0.02f, -1.93f - i * 0.12f));
        // Hall: stone socket, plaster and timber frame.
        const float y = 0.45f, w = 3.0f, h = 1.55f;
        Box(root, w, h, w, Plaster, new Vector3(0, y + h / 2, 0));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, w, w, y);
            StoneWall(Group(face, new Vector3(0, 0, -0.015f)), w - 0.1f, 0.42f, Masonry, rng, 0.2f, 1f);
            Frame(face, w, h, 0.5f, true, 0.14f);
            if (s != 0) Box(face, 0.12f, h - 0.5f, 0.12f, WoodDark, new Vector3(0, 0.5f + (h - 0.5f) / 2, 0.026f));
            foreach (float x in s == 0 ? new[] { -1.02f, 1.02f } : new[] { -0.62f, 0.62f }) Window(face, x, 0.98f, 0.36f, 0.48f, C(0.60f, 0.22f, 0.17f));
        }
        // Hipped roof in shingle steps.
        const float eave = y + h - 0.04f;
        Spire(root, new Vector3(0, eave, 0), 2.62f, 0.72f, 1.0f, 6, 4, RedTiles);
        Box(root, 1.02f, 0.1f, 1.02f, WoodDark, new Vector3(0, eave + 1.02f, 0));
        // Belfry: four posts, a bell, clock gables and a spire with a golden ball.
        float by = eave + 1.07f;
        foreach (float x in new[] { -0.38f, 0.38f })
        foreach (float z in new[] { -0.38f, 0.38f }) Box(root, 0.13f, 0.72f, 0.13f, WoodDark, new Vector3(x, by + 0.36f, z));
        for (int s = 0; s < 4; s++)
        {
            var side = Face(root, s, 0.76f, 0.76f, by);
            Box(side, 0.72f, 0.07f, 0.07f, WoodLight, new Vector3(0, 0.24f, 0));
            foreach (float x in new[] { -0.2f, 0f, 0.2f }) Box(side, 0.045f, 0.22f, 0.045f, WoodLight, new Vector3(x, 0.11f, 0));
        }
        Cyl(root, 0.06f, 0.17f, 0.24f, Brass, new Vector3(0, by + 0.5f, 0), null, 10);
        Cyl(root, 0.19f, 0.19f, 0.03f, Brass, new Vector3(0, by + 0.38f, 0), null, 10);
        Ball(root, 0.045f, Iron, new Vector3(0, by + 0.34f, 0), null, 6);
        Box(root, 0.07f, 0.14f, 0.07f, WoodDark, new Vector3(0, by + 0.67f, 0)); // 0.52.1: the bell hangs from the roof beam
        Box(root, 0.98f, 0.09f, 0.98f, WoodDark, new Vector3(0, by + 0.75f, 0));
        Spire(root, new Vector3(0, by + 0.79f, 0), 0.84f, 0.03f, 0.78f, 4, 4, RedTiles);
        Cyl(root, 0.02f, 0.03f, 0.32f, Iron, new Vector3(0, by + 1.68f, 0), null, 5);
        Ball(root, 0.075f, Brass, new Vector3(0, by + 1.7f, 0));
        // Entrance porch on two columns with its own gable, a double door behind.
        var front = Face(root, 0, w, w, y);
        Door(front, 0, 0, 0.78f, 1.05f, WoodDark, StoneLight, true);
        foreach (float s in new[] { -1f, 1f })
        {
            Cyl(root, 0.075f, 0.09f, 1.3f, StoneLight, new Vector3(s * 0.62f, y + 0.65f, -1.8f), null, 10);
            foreach (float cy in new[] { 0.05f, 1.27f }) Box(root, 0.25f, 0.1f, 0.25f, Stone, new Vector3(s * 0.62f, y + cy, -1.8f));
            Box(root, 0.11f, 0.11f, 0.5f, WoodDark, new Vector3(s * 0.62f, y + 1.37f, -1.62f));
            Lantern(root, new Vector3(s * 0.62f, y + 1.02f, -1.94f), 1.1f);
        }
        var porch = Group(root, new Vector3(0, 0, -1.56f), 90);
        Gable(porch, 0.66f, 1.36f, y + 1.42f, 0.55f, 0.05f, 0.12f, 4, 0.24f, 0.05f, RedTiles, Plaster, WoodDark, rng);
        // Town arms: a golden cog on the porch gable.
        Cyl(root, 0.13f, 0.13f, 0.06f, Brass, new Vector3(0, y + 1.6f, -1.91f), new Vector3(90, 0, 0), 12);
        for (int i = 0; i < 4; i++) Box(root, 0.055f, 0.34f, 0.05f, Brass, new Vector3(0, y + 1.6f, -1.912f), new Vector3(0, 0, i * 45));
        Cyl(root, 0.055f, 0.055f, 0.08f, WoodDark, new Vector3(0, y + 1.6f, -1.92f), new Vector3(90, 0, 0), 8);
        // Banner pole, crates, barrel, flower tubs.
        Flag(root, new Vector3(1.7f, y, -1.7f), 2.9f, 0.75f, 0.46f, Red, Gold);
        Crate(root, new Vector3(-1.62f, y, -1.68f), 0.32f, 8);
        Crate(root, new Vector3(-1.6f, y + 0.32f, -1.69f), 0.24f, -18);
        Barrel(root, new Vector3(-1.24f, y, -1.72f), 0.14f, 0.36f);
        foreach (float x in new[] { -0.95f, 0.95f })
        {
            Box(root, 0.28f, 0.17f, 0.24f, Wood, new Vector3(x, y + 0.085f, -1.74f));
            Plant(root, new Vector3(x, y + 0.15f, -1.74f), 0.13f, x < 0 ? Red : Gold, rng);
        }
        return root;
    }

    public static Node3D School()
    {
        var root = new Node3D();
        var rng = Start(491);
        StoneBody(root, 2.8f, 0.27f, 2.7f, 0f, Masonry, rng, 0, 0.08f, 0.135f);
        foreach (int i in new[] { 0, 1 }) Box(root, 0.9f + i * 0.16f, 0.13f, 0.16f, i == 0 ? StoneLight : Stone, new Vector3(0, 0.2f - i * 0.13f, -1.33f - i * 0.12f));
        const float y = 0.26f, w = 2.45f, d = 2.1f, h = 1.4f, cz = 0.14f;
        Box(root, w, h, d, Plaster, new Vector3(0, y + h / 2, cz));
        var blue = C(0.25f, 0.42f, 0.58f);
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y, 0, cz);
            StoneWall(Group(face, new Vector3(0, 0, -0.015f)), len - 0.1f, 0.3f, Bricks, rng, 0.1f, 1f);
            Frame(face, len, h, 0.36f, s != 0);
            foreach (float x in s == 0 ? new[] { -0.84f, 0.84f } : new[] { -0.42f, 0.42f }) Window(face, x, 0.84f, 0.3f, 0.58f, s == 0 ? blue : null);
        }
        var roof = Group(root, new Vector3(0, 0, cz));
        float ridge = Gable(roof, w, d, y + h, 0.95f, 0.17f, 0.18f, 6, 0.27f, 0.05f, Slate, Plaster, WoodDark, rng);
        RoundWindow(Face(root, 1, w, d, y + h, 0, cz), 0, 0.36f, 0.14f, WoodDark);
        RoundWindow(Face(root, 3, w, d, y + h, 0, cz), 0, 0.36f, 0.14f, WoodDark);
        // Bell tower in the middle of the front, with the clock over the door.
        const float tw = 0.86f, tz = -0.92f;
        float th = 2.35f;
        Box(root, tw, th, 0.7f, Plaster, new Vector3(0, y + th / 2, tz + 0.15f));
        var tower = Face(root, 0, tw, 0.7f, y, 0, tz + 0.15f);
        for (int s = 0; s < 4; s++) Frame(Face(root, s, tw, 0.7f, y, 0, tz + 0.15f), s % 2 == 0 ? tw : 0.7f, th, 1.32f, false, 0.1f);
        Door(tower, 0, 0, 0.48f, 0.92f, blue, StoneLight, true);
        Cyl(tower, 0.25f, 0.25f, 0.06f, Cream, new Vector3(0, 1.82f, -0.045f), new Vector3(90, 0, 0), 18);
        Ring(tower, 0.235f, 0.3f, Brass, new Vector3(0, 1.82f, -0.06f), new Vector3(90, 0, 0), 18);
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            Box(tower, 0.018f, i % 3 == 0 ? 0.055f : 0.03f, 0.02f, Dark, new Vector3(Mathf.Sin(a) * 0.19f, 1.82f + Mathf.Cos(a) * 0.19f, -0.078f), new Vector3(0, 0, -Mathf.RadToDeg(a)));
        }
        Beam(tower, new Vector3(0, 1.82f, -0.082f), new Vector3(-0.09f, 1.9f, -0.082f), 0.026f, Dark, 0.012f);
        Beam(tower, new Vector3(0, 1.82f, -0.094f), new Vector3(0.05f, 1.97f, -0.094f), 0.02f, Dark, 0.012f);
        // Open belfry.
        float by = y + th;
        Box(root, tw + 0.14f, 0.08f, 0.84f, WoodDark, new Vector3(0, by + 0.03f, tz + 0.15f));
        foreach (float x in new[] { -0.34f, 0.34f })
        foreach (float z in new[] { -0.26f, 0.26f }) Box(root, 0.09f, 0.46f, 0.09f, WoodDark, new Vector3(x, by + 0.29f, tz + 0.15f + z));
        Cyl(root, 0.05f, 0.14f, 0.2f, Brass, new Vector3(0, by + 0.34f, tz + 0.15f), null, 10);
        Box(root, 0.7f, 0.05f, 0.06f, WoodDark, new Vector3(0, by + 0.46f, tz + 0.15f));
        Spire(root, new Vector3(0, by + 0.52f, tz + 0.15f), 0.72f, 0.02f, 0.8f, 4, 4, Slate);
        Ball(root, 0.055f, Brass, new Vector3(0, by + 1.35f, tz + 0.15f), null, 7);
        Chimney(root, new Vector3(0.8f, ridge - 0.5f, cz + 0.42f), 0.26f, 0.72f, Bricks, rng);
        // Slate on an easel, a bench with books, flower beds.
        var easel = Group(root, new Vector3(-1.02f, 0.27f, -1.12f), 12);
        easel.RotationDegrees = new Vector3(8, 12, 0);
        foreach (float s in new[] { -1f, 1f }) Beam(easel, new Vector3(s * 0.22f, -0.02f, 0), new Vector3(s * 0.1f, 0.68f, 0.02f), 0.035f, Wood);
        Box(easel, 0.5f, 0.35f, 0.03f, WoodLight, new Vector3(0, 0.4f, -0.02f));
        Box(easel, 0.44f, 0.29f, 0.03f, C(0.16f, 0.27f, 0.22f), new Vector3(0, 0.4f, -0.03f));
        foreach (var (lx, ly, ll) in new[] { (-0.06f, 0.47f, 0.24f), (-0.02f, 0.4f, 0.32f), (-0.08f, 0.33f, 0.2f) }) Box(easel, ll, 0.016f, 0.02f, Cream, new Vector3(lx, ly, -0.04f));
        Box(root, 0.56f, 0.05f, 0.2f, WoodLight, new Vector3(0.98f, 0.46f, -1.13f));
        foreach (float x in new[] { 0.76f, 1.2f }) Box(root, 0.06f, 0.18f, 0.17f, WoodDark, new Vector3(x, 0.35f, -1.13f));
        Box(root, 0.16f, 0.04f, 0.12f, Red, new Vector3(0.9f, 0.505f, -1.13f), new Vector3(0, 15, 0));
        Box(root, 0.15f, 0.035f, 0.11f, blue, new Vector3(0.905f, 0.543f, -1.13f), new Vector3(0, -8, 0));
        return root;
    }

    public static Node3D Barracks()
    {
        var root = new Node3D();
        var rng = Start(492);
        Box(root, 2.9f, 0.1f, 2.9f, StoneDark, new Vector3(0, 0.05f, 0));
        for (int i = 0; i < 16; i++) // paving of the yard in front
            Box(root, 0.32f, 0.03f, 0.27f, Pick(rng, Masonry), new Vector3(-1.23f + i % 8 * 0.35f, 0.106f + R(rng, 0, 0.008f), i < 8 ? -1.28f : -0.98f));
        // Stone ground floor, projecting timber upper floor.
        const float w = 2.55f, d = 1.95f, cz = 0.33f, y = 0.1f, h = 1.05f;
        StoneBody(root, w, h, d, y, Masonry, rng, 0, cz, 0.21f);
        const float uw = w + 0.2f, ud = d + 0.2f, uy = y + h, uh = 0.72f;
        Box(root, uw - 0.02f, uh, ud - 0.02f, Boards[2], new Vector3(0, uy + uh / 2, cz));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? uw : ud;
            var face = Face(root, s, uw, ud, uy, 0, cz);
            BoardWall(Group(face, new Vector3(0, 0.05f, 0)), len, uh - 0.05f, Boards, rng, 0.19f);
            Box(face, len + 0.06f, 0.12f, 0.12f, WoodDark, new Vector3(0, 0.05f, -0.012f - s % 2 * 0.01f));
            int beams = Mathf.RoundToInt(len / 0.4f);
            for (int i = 0; i < beams; i++) Box(face, 0.09f, 0.09f, 0.2f, Wood, new Vector3(-len / 2 + (i + 0.5f) * len / beams, -0.055f, 0.02f));
        }
        // Slate roof.
        var roof = Group(root, new Vector3(0, 0, cz));
        Gable(roof, uw, ud, uy + uh, 0.78f, 0.12f, 0.15f, 5, 0.28f, 0.05f, Slate, Boards[2], WoodDark, rng);
        // Watch tower at the front left, with battlements and a flag.
        const float tx = 0.95f, tz = -0.55f, t = 0.86f, th = 2.5f;
        StoneBody(root, t, th, t, y, Masonry, rng, tx, tz, 0.21f);
        Box(root, t + 0.2f, 0.14f, t + 0.2f, StoneDark, new Vector3(tx, y + th + 0.05f, tz));
        for (int s = 0; s < 4; s++)
        {
            var top = Face(root, s, t + 0.12f, t + 0.12f, y + th + 0.12f, tx, tz);
            foreach (float x in new[] { -0.4f, 0f, 0.4f })
                if (s % 2 == 0 || x == 0f) Box(top, 0.21f, 0.26f, 0.15f, StoneLight, new Vector3(x, 0.13f, 0));
            var body = Face(root, s, t, t, y, tx, tz);
            Box(body, 0.1f, 0.34f, 0.05f, Dark, new Vector3(0, 1.75f, -0.02f));
            foreach (float x in new[] { -0.085f, 0.085f }) Box(body, 0.06f, 0.42f, 0.09f, StoneLight, new Vector3(x, 1.75f, -0.01f));
            foreach (float cx in new[] { -0.32f, 0f, 0.32f }) Box(body, 0.1f, 0.12f, 0.1f, Stone, new Vector3(cx, th - 0.08f, -0.03f));
        }
        Flag(root, new Vector3(tx, y + th + 0.1f, tz), 1.05f, 0.62f, 0.4f, Red, Gold);
        // Gate with an arch, banners, windows, shield with swords.
        var front = Face(root, 0, w, d, y, 0, cz);
        Door(front, -0.35f, 0, 0.72f, 0.82f, WoodDark, StoneLight, true);
        WallBanner(Face(root, 0, t, t, y, tx, tz), 0, 1.38f, 0.34f, 0.62f, Red);
        var upper = Face(root, 0, uw, ud, uy, 0, cz);
        foreach (float x in new[] { -1.0f, 0.2f }) Window(upper, x, 0.38f, 0.26f, 0.28f);
        var arms = Group(upper, new Vector3(-0.36f, 0.4f, -0.08f));
        foreach (float s in new[] { -1f, 1f }) Beam(arms, new Vector3(-s * 0.21f, -0.23f, s * 0.01f), new Vector3(s * 0.21f, 0.25f, s * 0.01f), 0.04f, Steel, 0.02f);
        Cyl(arms, 0.15f, 0.15f, 0.05f, Red, new Vector3(0, 0, -0.045f), new Vector3(90, 0, 0), 14);
        Ring(arms, 0.13f, 0.175f, Brass, new Vector3(0, 0, -0.05f), new Vector3(90, 0, 0));
        Ball(arms, 0.045f, Brass, new Vector3(0, 0, -0.075f), null, 7);
        foreach (int side in new[] { 1, 2, 3 })
        foreach (float x in new[] { -0.5f, 0.5f }) Window(Face(root, side, uw, ud, uy, 0, cz), x, 0.38f, 0.26f, 0.28f);
        // Spear rack and a training dummy in the yard.
        Box(root, 0.62f, 0.06f, 0.06f, WoodDark, new Vector3(-1.02f, 0.72f, -0.86f));
        Box(root, 0.62f, 0.05f, 0.14f, WoodDark, new Vector3(-1.02f, 0.13f, -0.9f));
        foreach (float x in new[] { -1.3f, -0.74f }) Box(root, 0.06f, 0.78f, 0.06f, WoodDark, new Vector3(x, 0.48f, -0.84f));
        for (int i = 0; i < 4; i++)
        {
            float x = -1.21f + i * 0.125f;
            Cyl(root, 0.018f, 0.018f, 1.12f, WoodLight, new Vector3(x, 0.68f, -0.91f), new Vector3(4, 0, 0), 5);
            Cyl(root, 0f, 0.045f, 0.17f, Steel, new Vector3(x, 1.31f, -0.865f), new Vector3(4, 0, 0), 4);
        }
        Cyl(root, 0.035f, 0.04f, 0.8f, WoodDark, new Vector3(0.2f, 0.5f, -1.15f), null, 6);
        Box(root, 0.5f, 0.05f, 0.05f, WoodDark, new Vector3(0.2f, 0.72f, -1.15f));
        Cyl(root, 0.12f, 0.1f, 0.34f, Thatch[0], new Vector3(0.2f, 0.62f, -1.15f), null, 8);
        Ball(root, 0.09f, Thatch[2], new Vector3(0.2f, 0.92f, -1.15f));
        Cyl(root, 0.08f, 0.1f, 0.05f, Iron, new Vector3(0.2f, 0.97f, -1.15f), null, 8);
        return root;
    }

    public static Node3D Laboratory()
    {
        var root = new Node3D();
        var rng = Start(493);
        StoneBody(root, 2.84f, 0.24f, 2.7f, 0f, Masonry, rng, 0, 0.06f, 0.12f);
        const float y = 0.24f, w = 2.4f, d = 1.95f, h = 1.4f, cz = 0.26f;
        StoneBody(root, w, h, d, y, new[] { StoneLight, C(0.72f, 0.70f, 0.66f), C(0.65f, 0.64f, 0.61f), C(0.75f, 0.72f, 0.66f) }, rng, 0, cz, 0.2f);
        Box(root, w + 0.12f, 0.1f, d + 0.12f, StoneDark, new Vector3(0, y + h, cz));
        var roof = Group(root, new Vector3(0, 0, cz));
        float ridge = Gable(roof, w, d, y + h + 0.04f, 0.88f, 0.05f, 0.07f, 5, 0.3f, 0.045f, CopperTiles, StoneLight, Brass, rng);
        // Observatory: a round tower at the front right with a copper dome and a telescope.
        const float tx = -0.78f, tz = -0.62f, tr = 0.56f;
        var tower = Group(root, new Vector3(tx, 0.2f, tz));
        Frustum(tower, tr, tr + 0.04f, 2.2f, StoneLight, new Vector3(0, 1.1f, 0), 12);
        for (int ring = 0; ring < 9; ring++)
            for (int i = 0; i < 12; i++)
            {
                if (rng.NextDouble() < 0.45) continue;
                float a = Mathf.Tau * i / 12, q = (tr + 0.04f - ring * 0.0045f) * Mathf.Cos(Mathf.Pi / 12);
                Box(tower, 0.24f, 0.19f, 0.05f, Pick(rng, Masonry), new Vector3(Mathf.Sin(a) * q, 0.18f + ring * 0.23f, Mathf.Cos(a) * q), new Vector3(0, Mathf.RadToDeg(a), 0));
            }
        Frustum(tower, tr + 0.1f, tr + 0.04f, 0.12f, StoneDark, new Vector3(0, 2.24f, 0), 12);
        Cyl(tower, tr + 0.02f, tr + 0.02f, 0.1f, Brass, new Vector3(0, 2.34f, 0), null, 16);
        Ball(tower, tr, Copper, new Vector3(0, 2.38f, 0), new Vector3(1, 0.95f, 1), 16);
        for (int i = 0; i < 4; i++) Ring(tower, tr - 0.012f, tr + 0.022f, Brass, new Vector3(0, 2.38f, 0), new Vector3(90, 22 + i * 45, 0), 20);
        var scope = Group(tower, new Vector3(0.05f, 2.775f, -0.53f));
        scope.Basis = Basis.LookingAt(new Vector3(0.1f, 0.45f, -0.66f), Vector3.Up);
        Cyl(scope, 0.125f, 0.125f, 0.74f, Brass, new Vector3(0, 0, -0.04f), new Vector3(90, 0, 0), 12);
        Cyl(scope, 0.155f, 0.155f, 0.09f, Iron, new Vector3(0, 0, -0.42f), new Vector3(90, 0, 0), 12);
        Cyl(scope, 0.115f, 0.115f, 0.03f, C(0.55f, 0.80f, 0.90f), new Vector3(0, 0, -0.46f), new Vector3(90, 0, 0), 12);
        RoundWindow(Group(tower, new Vector3(0, 1.55f, -tr + 0.005f)), 0, 0, 0.17f, Brass);
        RoundWindow(Group(tower, new Vector3(tr - 0.005f, 1.55f, 0), -90), 0, 0, 0.17f, Brass);
        // Door and round windows in brass rims.
        var front = Face(root, 0, w, d, y, 0, cz);
        Door(front, 0.12f, 0, 0.5f, 0.88f, C(0.22f, 0.42f, 0.40f), StoneDark, true);
        RoundWindow(front, 0.82f, 0.88f, 0.2f, Brass);
        foreach (int s in new[] { 1, 2, 3 })
        foreach (float x in new[] { -0.45f, 0.45f }) RoundWindow(Face(root, s, w, d, y, 0, cz), x, 0.88f, 0.18f, Brass);
        for (int i = 0; i < 2; i++) Box(root, 0.74f + i * 0.14f, 0.11f, 0.15f, i == 0 ? StoneLight : Stone, new Vector3(0.12f, 0.17f - i * 0.11f, -1.33f - i * 0.1f));
        // Still on the side wall: copper kettle, pipes into the roof, a gauge; the chimney.
        var side = Face(root, 1, w, d, y, 0, cz);
        Cyl(root, 0.17f, 0.2f, 0.42f, Copper, new Vector3(1.24f, 0.45f, -0.88f), null, 12);
        Ball(root, 0.18f, Copper, new Vector3(1.24f, 0.67f, -0.88f), new Vector3(1, 0.7f, 1), 12);
        Beam(root, new Vector3(1.24f, 0.72f, -0.88f), new Vector3(1.24f, 1.72f, -0.88f), 0.07f, Brass);
        Beam(root, new Vector3(1.24f, 1.7f, -0.9f), new Vector3(1.24f, 1.7f, 0.1f), 0.065f, Brass);
        Beam(root, new Vector3(1.245f, 1.7f, 0.1f), new Vector3(1.0f, 2.0f, 0.1f), 0.065f, Brass);
        foreach (float gy in new[] { 0.32f, 0.58f }) Cyl(root, 0.205f, 0.205f, 0.035f, Brass, new Vector3(1.24f, gy, -0.88f), null, 12);
        Chimney(root, new Vector3(0.72f, ridge - 0.55f, cz + 0.35f), 0.28f, 0.85f, Bricks, rng);
        // Work table with flasks.
        Box(root, 0.72f, 0.05f, 0.3f, WoodLight, new Vector3(0.86f, 0.68f, -1.14f));
        foreach (float x in new[] { 0.56f, 1.16f }) Box(root, 0.05f, 0.44f, 0.24f, WoodDark, new Vector3(x, 0.45f, -1.14f));
        foreach (var (x, m) in new[] { (0.62f, C(0.36f, 0.86f, 0.66f)), (0.84f, C(0.78f, 0.42f, 0.86f)), (1.06f, C(0.98f, 0.66f, 0.26f)) })
        {
            Ball(root, 0.075f, m, new Vector3(x, 0.775f, -1.14f));
            Cyl(root, 0.022f, 0.028f, 0.13f, Cream, new Vector3(x, 0.88f, -1.14f), null, 7);
        }
        return root;
    }

    /// <summary>The mill's tower without its sails (hub at y 3.4, z −1.2: FoodModels adds them).</summary>
    public static Node3D MillTower()
    {
        var root = new Node3D();
        var rng = Start(494);
        StoneBody(root, 2.76f, 0.26f, 2.76f, 0f, Masonry, rng, 0, 0, 0.13f);
        // Stone foot, plastered shaft with timber edges, gallery.
        const int sides = 8;
        float cos = Mathf.Cos(Mathf.Pi / sides);
        Frustum(root, 1.14f, 1.28f, 1.05f, StoneDark, new Vector3(0, 0.78f, 0), sides);
        for (int i = 0; i < sides; i++)
        {
            float a = Mathf.Tau * i / sides;
            var face = Group(root, new Vector3(Mathf.Sin(a) * 1.21f * cos, 0.26f, Mathf.Cos(a) * 1.21f * cos), Mathf.RadToDeg(a) + 180);
            face.RotationDegrees = new Vector3(-7f, Mathf.RadToDeg(a) + 180, 0);
            StoneWall(Group(face, new Vector3(0, 0, 0.01f)), 0.88f, 1.0f, Masonry, rng, 0.2f, 0.85f);
        }
        Frustum(root, 0.84f, 1.08f, 2.3f, Plaster, new Vector3(0, 2.42f, 0), sides);
        for (int i = 0; i < sides; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / sides;
            Vector3 P(float r, float y) => new(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r);
            Beam(root, P(1.08f, 1.32f), P(0.85f, 3.55f), 0.1f, WoodDark);
            Beam(root, P(1.12f, 1.0f), P(1.42f, 1.36f), 0.07f, WoodDark); // struts of the gallery
            Box(root, 0.05f, 0.42f, 0.05f, WoodDark, P(1.42f, 1.62f));
        }
        Frustum(root, 1.52f, 1.52f, 0.08f, Wood, new Vector3(0, 1.4f, 0), sides);
        for (int i = 0; i < sides; i++)
        {
            float a = Mathf.Tau * i / sides, q = 1.42f * cos;
            foreach (float ry in new[] { 1.62f, 1.81f }) Box(root, 1.09f, 0.045f, 0.045f, WoodLight, new Vector3(Mathf.Sin(a) * q, ry, Mathf.Cos(a) * q), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        // Cap: beam ring, shingled dome, tail pole.
        Frustum(root, 0.97f, 0.97f, 0.13f, WoodDark, new Vector3(0, 3.6f, 0), sides);
        Spire(root, new Vector3(0, 3.64f, 0), 1.1f, 0.62f, 0.55f, 2, sides, RedTiles);
        Spire(root, new Vector3(0, 4.18f, 0), 0.68f, 0.05f, 0.5f, 2, sides, RedTiles);
        Ball(root, 0.08f, Brass, new Vector3(0, 4.74f, 0));
        Box(root, 0.36f, 0.34f, 0.5f, WoodDark, new Vector3(0, 3.42f, -0.86f)); // housing of the shaft
        Beam(root, new Vector3(0, 3.6f, 0.85f), new Vector3(0, 1.5f, 1.36f), 0.09f, Wood);
        // Door, windows, sacks, a millstone.
        var front = Group(root, new Vector3(0, 0.26f, -1.17f));
        Door(front, 0, 0, 0.56f, 0.86f, Bricks[1], WoodDark);
        Window(Group(root, new Vector3(0, 0, -0.92f)), 0, 2.35f, 0.3f, 0.36f);
        foreach (float s in new[] { -1f, 1f }) Window(Group(root, new Vector3(s * 0.92f, 0, 0), -90 * s), 0, 2.35f, 0.3f, 0.36f);
        Sack(root, new Vector3(0.82f, 0.26f, -1.14f), 0.16f, Rope);
        Sack(root, new Vector3(1.12f, 0.26f, -0.98f), 0.17f, Cream);
        Sack(root, new Vector3(1.2f, 0.26f, -0.62f), 0.15f, Rope);
        Cyl(root, 0.29f, 0.29f, 0.12f, StoneLight, new Vector3(-0.88f, 0.54f, -1.1f), new Vector3(72, 20, 0), 14);
        Cyl(root, 0.07f, 0.07f, 0.14f, Dark, new Vector3(-0.88f, 0.54f, -1.1f), new Vector3(72, 20, 0), 8);
        return root;
    }

    public static Node3D Well()
    {
        var root = new Node3D();
        var rng = Start(495);
        // Paved ring of flat stones.
        Cyl(root, 0.94f, 0.96f, 0.05f, StoneDark, new Vector3(0, 0.025f, 0), null, 16);
        for (int i = 0; i < 14; i++)
        {
            float a = Mathf.Tau * i / 14;
            Box(root, 0.35f, 0.05f, 0.24f, Pick(rng, Masonry), new Vector3(Mathf.Sin(a) * 0.82f, 0.045f + R(rng, 0, 0.012f), Mathf.Cos(a) * 0.82f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        // Shaft of single stones in staggered courses, a rim of wide slabs, dark inside with water.
        Cyl(root, 0.6f, 0.62f, 0.6f, Joint, new Vector3(0, 0.3f, 0), null, 16);
        for (int r = 0; r < 4; r++)
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * (i + r % 2 * 0.5f) / 12;
            Box(root, 0.31f, 0.175f, 0.16f, Pick(rng, Masonry), new Vector3(Mathf.Sin(a) * 0.57f, 0.14f + r * 0.185f, Mathf.Cos(a) * 0.57f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        for (int i = 0; i < 10; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 10;
            Box(root, 0.39f, 0.09f, 0.25f, i % 2 == 0 ? StoneLight : Stone, new Vector3(Mathf.Sin(a) * 0.57f, 0.84f + i % 2 * 0.009f, Mathf.Cos(a) * 0.57f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        Cyl(root, 0.52f, 0.52f, 0.02f, Water, new Vector3(0, 0.63f, 0), null, 16);
        // Posts with braces, winch with crank, rope and bucket.
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.13f, 1.8f, 0.15f, Wood, new Vector3(s * 0.76f, 0.94f, 0));
            foreach (float z in new[] { -1f, 1f }) Beam(root, new Vector3(s * 0.76f, 1.45f, z * 0.05f), new Vector3(s * 0.76f, 1.8f, z * 0.38f), 0.07f, WoodDark);
            Box(root, 0.18f, 0.09f, 1.0f, WoodDark, new Vector3(s * 0.76f, 1.83f, 0));
        }
        Cyl(root, 0.06f, 0.06f, 1.75f, WoodDark, new Vector3(0.03f, 1.5f, 0), new Vector3(0, 0, 90), 8);
        Cyl(root, 0.11f, 0.11f, 0.52f, Rope, new Vector3(0, 1.5f, 0), new Vector3(0, 0, 90), 10);
        for (int i = 0; i < 5; i++) Ring(root, 0.095f, 0.128f, Thatch[1], new Vector3(-0.2f + i * 0.1f, 1.5f, 0), new Vector3(0, 0, 90), 10);
        Box(root, 0.04f, 0.3f, 0.05f, Iron, new Vector3(0.9f, 1.38f, 0));
        Cyl(root, 0.028f, 0.028f, 0.16f, WoodLight, new Vector3(0.96f, 1.25f, 0), new Vector3(0, 0, 90), 6);
        Cyl(root, 0.014f, 0.014f, 0.5f, Rope, new Vector3(0, 1.22f, -0.11f), null, 5);
        void Bucket(Vector3 at)
        {
            Cyl(root, 0.135f, 0.1f, 0.2f, WoodLight, at, null, 10);
            Cyl(root, 0.138f, 0.126f, 0.03f, Iron, at + new Vector3(0, 0.05f, 0), null, 10);
            Cyl(root, 0.112f, 0.112f, 0.012f, Water, at + new Vector3(0, 0.102f, 0), null, 10);
        }
        Bucket(new Vector3(0, 0.95f, -0.11f));
        Bucket(new Vector3(-0.42f, 0.17f, -0.78f));
        var roof = Group(root, Vector3.Zero);
        Gable(roof, 1.5f, 0.92f, 1.88f, 0.42f, 0.14f, 0.12f, 4, 0.22f, 0.04f, RedTiles, Wood, WoodDark, rng);
        Plant(root, new Vector3(0.7f, 0.04f, -0.62f), 0.13f, C(0.62f, 0.44f, 0.78f), rng);
        Plant(root, new Vector3(0.52f, 0.04f, -0.78f), 0.1f, Cream, rng);
        return root;
    }

    /// <summary>The toolmaker's shed without the door leaf, window pane, sign and tools (ToolmakerModels adds them; front wall at z −0.22).</summary>
    public static Node3D ToolShed()
    {
        var root = new Node3D();
        var rng = Start(496);
        Box(root, 1.92f, 0.08f, 1.92f, StoneDark, new Vector3(0, 0.04f, 0));
        for (int x = 0; x < 6; x++) // flagstones of the yard
        for (int z = 0; z < 2; z++)
            Box(root, 0.29f, 0.04f, 0.3f, Pick(rng, Masonry), new Vector3(-0.78f + x * 0.312f, 0.078f + R(rng, 0, 0.012f), -0.78f + z * 0.33f));
        // Two posts with braces carry the front of the lean-to roof.
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.13f, 1.86f, 0.13f, Wood, new Vector3(s * 0.86f, 0.95f, -0.84f));
            Box(root, 0.22f, 0.16f, 0.22f, StoneLight, new Vector3(s * 0.86f, 0.12f, -0.84f));
            Beam(root, new Vector3(s * 0.82f, 1.45f, -0.84f), new Vector3(s * 0.5f, 1.84f, -0.84f), 0.07f, WoodDark);
            Beam(root, new Vector3(s * 0.86f, 1.45f, -0.8f), new Vector3(s * 0.86f, 1.88f, -0.45f), 0.07f, WoodDark);
        }
        Box(root, 2.0f, 0.12f, 0.12f, WoodDark, new Vector3(0, 1.89f, -0.84f));
        // Stone socket and board walls: back, sides, front left and right of the door (x ±0.31).
        const float front = -0.22f;
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.08f, 2.05f, 1.1f, Boards[2], new Vector3(s * 0.84f, 1.03f, 0.32f));
            var side = Group(root, new Vector3(s * 0.88f, 0.08f, 0.32f), -90 * s);
            BoardWall(side, 1.1f, 1.98f, Boards, rng, 0.18f);
            StoneWall(Group(side, new Vector3(0, 0, -0.05f)), 1.12f, 0.36f, Masonry, rng, 0.18f, 1f);
            var wall = Group(root, new Vector3(s * 0.6f, 0.08f, front + 0.025f));
            Box(wall, 0.5f, 1.92f, 0.03f, Boards[2], new Vector3(0, 0.96f, 0.014f)); // behind the boards
            BoardWall(wall, 0.5f, 1.92f, Boards, rng, 0.17f);
            StoneWall(Group(wall, new Vector3(0, 0, -0.045f)), 0.44f, 0.36f, Masonry, rng, 0.18f, 1f);
        }
        Box(root, 1.7f, 2.2f, 0.08f, Boards[2], new Vector3(0, 1.15f, 0.84f));
        BoardWall(Group(root, new Vector3(0, 0.08f, 0.88f), 180), 1.76f, 2.2f, Boards, rng, 0.18f);
        StoneWall(Group(root, new Vector3(0, 0.08f, 0.93f), 180), 1.76f, 0.36f, Masonry, rng, 0.18f, 1f);
        Box(root, 0.7f, 0.62f, 0.05f, Boards[2], new Vector3(0, 1.72f, front + 0.02f));
        // Mossy shingle roof, sloping down to the front.
        Vector3 eave = new(0, 1.92f, -1.1f), top = new(0, 2.5f, 1.08f);
        Beam(root, eave + new Vector3(0, -0.03f, 0), top + new Vector3(0, -0.03f, 0), 2.08f, WoodDark, 0.05f);
        Shakes(root, eave, top, 2.16f, 8, 0.27f, 0.045f, Bark, rng);
        foreach (float s in new[] { -1f, 1f }) Beam(root, eave + new Vector3(s * 1.11f, 0.03f, -0.01f), top + new Vector3(s * 1.11f, 0.03f, 0.01f), 0.06f, WoodLight, 0.15f);
        Chimney(root, new Vector3(-0.52f, 2.25f, 0.52f), 0.25f, 0.62f, Bricks, rng);
        // Grindstone at the right, a tool barrel at the left, a lantern under the eave.
        Cyl(root, 0.19f, 0.19f, 0.08f, StoneLight, new Vector3(-0.62f, 0.45f, -0.62f), new Vector3(0, 0, 90), 16);
        Cyl(root, 0.022f, 0.022f, 0.34f, Iron, new Vector3(-0.62f, 0.45f, -0.62f), new Vector3(0, 0, 90), 6);
        foreach (float s in new[] { -1f, 1f })
        {
            Beam(root, new Vector3(-0.62f + s * 0.1f, 0.08f, -0.8f), new Vector3(-0.62f + s * 0.1f, 0.47f, -0.6f), 0.045f, WoodDark);
            Beam(root, new Vector3(-0.62f + s * 0.11f, 0.08f, -0.44f), new Vector3(-0.62f + s * 0.11f, 0.47f, -0.64f), 0.045f, WoodDark);
        }
        Lantern(root, new Vector3(0.43f, 1.52f, -0.36f));
        return root;
    }
}
