using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1 Weberei (4 × 4). Level 1: a low thatched weaver's hut with the loom under its porch. Level 2: a second, timber-framed
// floor over the porch under red tiles. Level 3: a cloth hall of dressed stone with a corner tower, a high slate roof and long banners.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 925.</summary>
    static Func<Look, Node3D> WeavingMillRise => WeavingLevels;

    static Node3D WeavingLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(925);
        if (k.Step <= 0) WeavingHut(root, rng);
        else WeavingHouse(root, k.Step >= 2, rng);
        return root;
    }

    static StandardMaterial3D[] WeavingDyes => new[] { Red, Gold, C(0.26f, 0.42f, 0.58f), C(0.46f, 0.30f, 0.52f), C(0.36f, 0.56f, 0.40f) };

    static void WeavingHut(Node3D root, Random rng)
    {
        const float w = 2.95f, y = 0.1f, h = 1.75f, zf = 0.05f, zb = 1.4f, d = zb - zf, zc = (zf + zb) / 2;
        Box(root, 3.5f, 0.05f, 3.4f, Soil, new Vector3(0, 0.025f, 0));
        StoneBody(root, 3.2f, y, 2.95f, 0f, Masonry, rng, 0, 0.03f, 0.1f, false);
        for (int i = 0; i < 9; i++) Box(root, 0.32f, 0.03f, 1.35f, Pick(rng, Boards), new Vector3(-1.32f + i * 0.33f, y + 0.005f, -0.68f)); // porch floor
        Box(root, w, h, d, Boards[2], new Vector3(0, y + h / 2, zc));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y, 0, zc);
            BoardWall(face, len, h, Boards, rng, 0.24f);
            StoneWall(Group(face, new Vector3(0, 0, -0.03f)), len, 0.3f, Masonry, rng, 0.16f, 1f);
            foreach (float x in new[] { -1f, 1f }) Box(face, 0.13f, h, 0.13f, WoodDark, new Vector3(x * len / 2, h / 2, 0.01f + s % 2 * 0.01f));
            if (s > 0) Window(Group(face, new Vector3(0, 0, -0.03f)), 0, 1.05f, 0.42f, 0.42f);
        }
        Box(root, 0.8f, 1.5f, 0.06f, Dark, new Vector3(0, 0.85f, zf - 0.05f));
        SmeltModels.Door(root, zf - 0.1f, 0.8f, 1.5f);
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.13f, 1.85f, 0.13f, Wood, new Vector3(s * 1.42f, y + 0.92f, -1.28f));
            Beam(root, new Vector3(s * 1.4f, 1.5f, -1.28f), new Vector3(s * 1.0f, 1.92f, -1.28f), 0.08f, WoodDark);
        }
        Box(root, 3.0f, 0.13f, 0.14f, WoodDark, new Vector3(0, 1.98f, -1.28f));
        HallRoof(root, 0, 2.95f, 0.16f, -1.58f, 0.1f, 1.65f, 1.86f, 2.8f, 5, 5, 0.42f, 0.09f, Thatch, Boards[0], WoodDark, rng);
        CraftModels45.AddLoom(root, new Vector3(-0.92f, y, -0.75f));
        Basket(root, new Vector3(0.95f, y, -1.0f), 0.27f, Cream, rng);
        WeavingLine(root, 0.35f, 1.3f, 1.9f, -1.38f, 3, 0.5f);
    }

    /// <summary>Levels 2 and 3: porch, ground floor and a wide upper floor; the grand one with stone walls, a tower and banners.</summary>
    static void WeavingHouse(Node3D root, bool grand, Random rng)
    {
        const float y = 0.1f, h1 = 2.05f, zf = -0.3f, zb = 1.7f, d = zb - zf, zc = (zf + zb) / 2, w = 3.4f;
        float y2 = y + h1 + 0.12f, h2 = grand ? 1.45f : 1.15f, uw = grand ? 3.72f : 3.56f, uf = -1.72f, ub = 1.82f, ud = ub - uf, uz = (uf + ub) / 2, eave = y2 + h2;
        var blue = C(0.26f, 0.42f, 0.58f);
        StoneBody(root, 3.9f, y, 3.85f, 0f, grand ? Ashlars : Masonry, rng, 0, 0, 0.1f, false);
        for (int i = 0; i < 11; i++) Box(root, 0.31f, 0.03f, 1.38f, grand ? Pick(rng, Ashlars) : Pick(rng, Boards), new Vector3(-1.65f + i * 0.33f, y + 0.005f, -1.1f));
        Box(root, w, h1, d, grand ? Joint : Plaster, new Vector3(0, y + h1 / 2, zc));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y, 0, zc);
            if (grand) StoneWall(face, len, h1, Ashlars, rng, 0.35f, 0.7f);
            else
            {
                StoneWall(Group(face, new Vector3(0, 0, -0.015f)), len - 0.08f, 0.4f, Masonry, rng, 0.2f, 1f);
                if (s > 0) Frame(face, len, h1, 0.5f, true, 0.12f);
            }
            if (s > 0) foreach (float x in s == 2 ? new[] { -0.9f, 0.9f } : new[] { 0f }) Window(face, x, 1.2f, 0.5f, 0.56f, blue);
        }
        Box(root, 0.85f, 1.75f, 0.06f, Dark, new Vector3(0, 0.98f, zf - 0.05f));
        SmeltModels.Door(root, zf - 0.14f, 0.85f, 1.75f);
        // Posts or stone columns carry the upper floor over the porch.
        foreach (float x in grand ? new[] { -1.7f, -0.5f } : new[] { -1.65f, 1.65f })
        {
            if (grand)
            {
                Cyl(root, 0.13f, 0.15f, h1 - 0.2f, StoneLight, new Vector3(x, y + h1 / 2, -1.58f), null, 10);
                foreach (float at in new[] { y + 0.07f, y + h1 - 0.08f }) Box(root, 0.38f, 0.16f, 0.38f, Ashlars[1], new Vector3(x, at, -1.58f));
                continue;
            }
            Box(root, 0.16f, h1, 0.16f, Wood, new Vector3(x, y + h1 / 2, -1.58f));
            Box(root, 0.27f, 0.16f, 0.27f, StoneLight, new Vector3(x, y + 0.07f, -1.58f));
            Beam(root, new Vector3(x * 0.98f, 1.6f, -1.58f), new Vector3(x * 0.7f, 2.12f, -1.58f), 0.09f, WoodDark);
        }
        Box(root, uw + 0.04f, 0.16f, ud + 0.04f, WoodDark, new Vector3(0, y2 - 0.06f, uz));
        Box(root, uw, h2, ud, Plaster, new Vector3(0, y2 + h2 / 2, uz));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? uw : ud;
            var up = Face(root, s, uw, ud, y2, 0, uz);
            Frame(up, len, h2, 0.32f, true, 0.13f);
            foreach (float x in s == 0 && grand ? new[] { -1.12f, 0.12f } : new[] { -1.0f, 0f, 1.0f }) Window(up, x, h2 * 0.6f, 0.44f, 0.56f, grand ? null : blue);
        }
        CraftModels45.AddLoom(root, new Vector3(-1.06f, y, -0.95f));
        var tiles = grand ? Slate[..] : RedTiles[..];
        float rise = grand ? 1.6f : 1.2f;
        var top = Group(root, new Vector3(0, 0, uz));
        float ridge = Gable(top, uw, ud, eave, rise, 0.12f, 0.14f, grand ? 6 : 7, grand ? 0.52f : 0.45f, 0.055f, tiles, Plaster, WoodDark, rng);
        foreach (int s in new[] { 1, 3 })
        {
            var gable = Face(root, s, uw, ud, eave, 0, uz);
            Box(gable, 0.12f, rise * 0.85f, 0.08f, WoodDark, new Vector3(0, rise * 0.42f, 0.012f));
            Box(gable, ud * 0.5f, 0.11f, 0.1f, WoodDark, new Vector3(0, rise * 0.42f, 0.02f));
        }
        Chimney(root, new Vector3(-1.1f, eave + rise * 0.25f, 0.9f), 0.36f, rise * 0.75f + 0.55f, Bricks, rng);
        if (!grand)
        {
            Basket(root, new Vector3(0.8f, y, -1.25f), 0.28f, Cream, rng);
            WeavingRolls(root, 1.2f, y, -0.6f);
            WeavingLine(root, 0.4f, 1.5f, 2.05f, -1.68f, 4, 0.55f);
            return;
        }
        // A great gable in the front roof with the hoist for the bales.
        FrontGable(root, -0.5f, uf + 0.62f, 1.3f, 1.7f, eave - 0.02f, 1.1f, 5, 0.36f, tiles, Plaster, WoodDark, rng);
        var loft = Group(root, new Vector3(-0.5f, eave, uf - 0.03f));
        Window(loft, 0, 0.4f, 0.44f, 0.44f, null, false);
        // Round tower on the corner beside the door.
        var t = new Vector3(1.4f, 0, -1.36f);
        float th = eave + 0.75f;
        Frustum(root, 0.62f, 0.64f, th, Ashlars[4], t + new Vector3(0, th / 2, 0));
        for (int i = 0; i < 8; i++)
        {
            var side = Group(root, t, i * 45f).AddFace(0.6f);
            StoneWall(side, 0.42f, th - 0.1f, Ashlars, rng, 0.4f, 0.4f);
            if (i is 0 or 1 or 7)
            {
                Window(side, 0, 1.2f, 0.22f, 0.46f, null, false);
                Window(side, 0, th - 0.55f, 0.24f, 0.5f, null, false);
            }
        }
        foreach (float at in new[] { y2 - 0.05f, th - 0.02f }) Frustum(root, 0.72f, 0.68f, 0.14f, StoneLight, t + new Vector3(0, at, 0));
        Spire(root, t + new Vector3(0, th + 0.05f, 0), 0.82f, 0.03f, 1.35f, 5, 8, CopperTiles[..]);
        Ball(root, 0.09f, Brass, t + new Vector3(0, th + 1.43f, 0), null, 8);
        // Long dyed cloths hang from the upper floor.
        var front = Face(root, 0, uw, ud, 0, 0, uz);
        var dyes = WeavingDyes;
        float[] places = { -1.62f, -0.5f, 0.55f };
        for (int i = 0; i < 3; i++)
        {
            float bar = eave - 0.1f;
            Box(front, 0.44f, 0.06f, 0.06f, WoodDark, new Vector3(places[i], bar, -0.16f));
            foreach (float s in new[] { -1f, 1f }) Box(front, 0.04f, 0.04f, 0.16f, Iron, new Vector3(places[i] + s * 0.17f, bar, -0.09f));
            Box(front, 0.38f, 1.55f, 0.03f, dyes[i], new Vector3(places[i], bar - 0.78f, -0.16f));
            foreach (float at in new[] { 0.3f, 1.35f }) Box(front, 0.38f, 0.09f, 0.04f, i == 1 ? Red : Gold, new Vector3(places[i], bar - at, -0.16f));
        }
        Basket(root, new Vector3(0.58f, y, -0.75f), 0.18f, Cream, rng);
    }

    /// <summary>Dyed cloths on a line between two points at height <paramref name="top"/>, under a beam.</summary>
    static void WeavingLine(Node3D root, float x0, float x1, float top, float z, int n, float len)
    {
        var dyes = WeavingDyes;
        Cyl(root, 0.018f, 0.018f, x1 - x0 + 0.1f, Rope, new Vector3((x0 + x1) / 2, top, z), new Vector3(0, 0, 90), 5);
        foreach (float x in new[] { x0, x1 }) Box(root, 0.04f, 0.06f, 0.16f, WoodDark, new Vector3(x, top + 0.02f, z + 0.06f));
        for (int i = 0; i < n; i++)
        {
            float l = len + i % 2 * 0.12f, step = (x1 - x0) / n;
            Box(root, step - 0.04f, l, 0.025f, dyes[i], new Vector3(x0 + (i + 0.5f) * step, top - l / 2, z - i % 2 * 0.012f));
        }
    }

    static void WeavingRolls(Node3D root, float x, float y, float z)
    {
        var dyes = WeavingDyes;
        foreach (float s in new[] { -0.4f, 0.4f }) Box(root, 0.08f, 1.2f, 0.4f, WoodDark, new Vector3(x + s, y + 0.6f, z));
        for (int i = 0; i < 3; i++)
        {
            Box(root, 0.8f, 0.05f, 0.36f, Wood, new Vector3(x, y + 0.3f + i * 0.36f, z));
            Cyl(root, 0.12f, 0.12f, 0.62f, dyes[i], new Vector3(x, y + 0.44f + i * 0.36f, z - 0.03f), new Vector3(0, 0, 90), 10);
        }
    }
}
