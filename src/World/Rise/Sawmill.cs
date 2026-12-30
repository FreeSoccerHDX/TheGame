using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1 sawmill: 1 = a saw bench under a small lean-to between log pile and planks, 2 = a timber-framed hall with a loft and a
// log shed at its side, 3 = a two-storey stone and timber mill with a front gable, a hoist and a steam boiler with a brick chimney.
// The node "Blade" (SawmillModels.Refresh) turns at every level; the third level has two blades on one shaft.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 915.</summary>
    static Func<Look, Node3D> SawmillRise => SawmillLevels;

    static Node3D SawmillLevels(Look k)
    {
        var rng = Start(915);
        var root = new Node3D();
        if (k.Step <= 0) SawmillShed(root, rng);
        else if (k.Step == 1) SawmillHall(root, rng);
        else SawmillWorks(root, rng);
        return root;
    }

    /// <summary>The bench along Z with rollers, a log and the turning blade (or two of them).</summary>
    static void SawmillBench(Node3D root, float x, float floor, float z0, float z1, float bladeZ, float r, int blades)
    {
        float top = floor + 0.66f, len = z1 - z0, w = 0.7f + 0.12f * (blades - 1), log = 0.2f + 0.03f * (blades - 1);
        Box(root, w, 0.1f, len, Wood, new Vector3(x, top, (z0 + z1) / 2));
        foreach (float z in new[] { z0 + 0.14f, (z0 + z1) / 2, z1 - 0.14f })
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.1f, top - floor - 0.04f, 0.1f, WoodDark, new Vector3(x + s * (w / 2 - 0.08f), (floor + top - 0.04f) / 2, z));
        int rollers = Mathf.RoundToInt(len / 0.5f);
        for (int i = 0; i < rollers; i++)
        {
            float z = z0 + (i + 0.5f) * len / rollers;
            if (Mathf.Abs(z - bladeZ) > 0.1f) Cyl(root, 0.045f, 0.045f, w - 0.08f, Iron, new Vector3(x, top + 0.07f, z), new Vector3(0, 0, 90), 8);
        }
        float from = bladeZ + r * 0.35f, end = z1 - 0.05f;
        Cyl(root, log, log, end - from, Bark[0], new Vector3(x, top + 0.1f + log, (from + end) / 2), new Vector3(90, 0, 0), 9);
        Cyl(root, log * 0.88f, log * 0.88f, end - from + 0.03f, Cut, new Vector3(x, top + 0.1f + log, (from + end) / 2), new Vector3(90, 0, 0), 9);
        Box(root, 0.14f + 0.24f * (blades - 1), 0.4f, r * 1.7f, Iron, new Vector3(x, top - 0.13f, bladeZ));
        var blade = new FoodSpinner { Name = "Blade", Position = new Vector3(x, top + 0.14f, bladeZ), RotationDegrees = new Vector3(0, 90, 0), Speed = 9f };
        root.AddChild(blade);
        for (int b = 0; b < blades; b++)
        {
            float at = (b - (blades - 1) / 2f) * 0.26f;
            Cyl(blade, r, r, 0.03f, Steel, new Vector3(0, 0, at), new Vector3(90, 0, 0), 18);
            for (int i = 0; i < 10; i++)
            {
                float a = Mathf.Tau * i / 10;
                Box(blade, 0.09f, 0.09f, 0.042f, Steel, new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, at), new Vector3(0, 0, Mathf.RadToDeg(a) + 28));
            }
        }
        Cyl(blade, 0.07f, 0.07f, 0.08f + 0.26f * (blades - 1), Iron, Vector3.Zero, new Vector3(90, 0, 0), 8);
        Ball(root, 0.24f, Cut, new Vector3(x - w / 2 - 0.05f, floor + 0.01f, bladeZ), new Vector3(1.1f, 0.6f, 1.3f), 9); // saw dust
    }

    /// <summary>Layers of fresh planks on two sleepers, lying along Z.</summary>
    static void SawmillPlanks(Node3D root, Vector3 foot, float w, float len, int layers)
    {
        foreach (float s in new[] { -1f, 1f }) Box(root, w, 0.07f, 0.09f, WoodDark, foot + new Vector3(0, 0.035f, s * len * 0.32f));
        int row = Mathf.Max(2, Mathf.RoundToInt(w / 0.2f));
        for (int l = 0; l < layers; l++)
        for (int i = 0; i < row; i++)
            Box(root, w / row - 0.02f, 0.062f, len - (l + i) % 2 * 0.07f, (l + i) % 3 == 0 ? WoodLight : Cut, foot + new Vector3((i - (row - 1) / 2f) * w / row, 0.1f + l * 0.07f, 0));
    }

    /// <summary>The craft's sign: a great saw blade, <paramref name="z"/> in front of the face.</summary>
    static void SawmillSign(Node3D face, float x, float y, float r, float z = -0.1f)
    {
        Cyl(face, r, r, 0.04f, Steel, new Vector3(x, y, z), new Vector3(90, 0, 0), 20);
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            Box(face, r * 0.27f, r * 0.27f, 0.032f, Steel, new Vector3(x + Mathf.Cos(a) * r, y + Mathf.Sin(a) * r, z), new Vector3(0, 0, Mathf.RadToDeg(a) + 28));
        }
        Cyl(face, r * 0.27f, r * 0.27f, 0.07f - z, Brass, new Vector3(x, y, (z - 0.05f) / 2 + 0.01f), new Vector3(90, 0, 0), 12);
    }

    static void SawmillShed(Node3D root, Random rng)
    {
        Box(root, 2.84f, 0.06f, 2.84f, C(0.47f, 0.38f, 0.26f), new Vector3(0, 0.03f, 0));
        const float x0 = -1.2f, x1 = 0.5f, zf = -0.3f, zb = 1.1f, hf = 1.72f, hb = 1.3f, cx = (x0 + x1) / 2;
        foreach (float x in new[] { x0, x1 })
        {
            Cyl(root, 0.065f, 0.08f, hf, Bark[0], new Vector3(x, hf / 2, zf), null, 7);
            Cyl(root, 0.065f, 0.08f, hb, Bark[1], new Vector3(x, hb / 2, zb), null, 7);
            Beam(root, new Vector3(x, hf - 0.03f, zf - 0.12f), new Vector3(x, hb - 0.05f, zb + 0.1f), 0.09f, WoodDark);
        }
        Box(root, x1 - x0 + 0.24f, 0.11f, 0.11f, WoodDark, new Vector3(cx, hf - 0.04f, zf));
        Box(root, x1 - x0 + 0.24f, 0.11f, 0.11f, WoodDark, new Vector3(cx, hb - 0.03f, zb));
        for (int i = 0; i < 4; i++) Box(root, x1 - x0 + 0.1f, 0.2f, 0.045f, Pick(rng, Boards), new Vector3(cx, 0.2f + i * 0.25f, zb + 0.09f));
        HalfRoof(root, cx, x1 - x0 + 0.4f, zb + 0.25f, hb - 0.03f, zf - 0.25f, hf + 0.09f, 5, 0.34f, 0.05f, Bark, WoodDark, rng);
        SawmillBench(root, -0.35f, 0.06f, -1.1f, 0.85f, -0.72f, 0.42f, 1);
        Logs(root, new Vector3(1.02f, 0.06f, 0.1f), 0, 3, 0.135f, 1.7f, rng);
        SawmillPlanks(root, new Vector3(-1.08f, 0.06f, -0.8f), 0.4f, 0.95f, 3);
    }

    static void SawmillHall(Node3D root, Random rng)
    {
        const float foot = 0.16f, x0 = -1.36f, x1 = 0.66f, zf = -0.85f, zb = 1.34f, top = 1.98f, cx = (x0 + x1) / 2, cz = (zf + zb) / 2, w = x1 - x0, d = zb - zf;
        StoneBody(root, 2.88f, foot, 2.88f, 0f, Masonry, rng, 0, 0, 0.16f, false);
        for (int i = 0; i < 8; i++) Box(root, 2.74f, 0.05f, 0.33f, Pick(rng, Boards), new Vector3(0, 0.185f, -1.2f + i * 0.343f));
        // Closed at the back and the outer side (plaster between timber), open to the front and the log shed.
        foreach (int side in new[] { 2, 3 })
        {
            var f = Face(root, side, w, d, foot, cx, cz);
            float len = side == 2 ? w : d;
            Slab(f, len, top - foot - 0.02f, 0.14f, Plaster);
            Frame(f, len, top - foot, 0.85f, true);
            Window(f, 0, 1.25f, 0.5f, 0.42f);
        }
        foreach (float x in new[] { x0, x1 })
        {
            Box(root, 0.17f, top - foot, 0.17f, WoodDark, new Vector3(x, (top + foot) / 2, zf));
            Box(root, 0.28f, 0.16f, 0.28f, StoneLight, new Vector3(x, 0.27f, zf));
            float s = x < cx ? 1 : -1;
            Beam(root, new Vector3(x + s * 0.04f, 1.42f, zf), new Vector3(x + s * 0.5f, 1.92f, zf), 0.1f, Wood);
        }
        Box(root, 0.17f, top - foot, 0.17f, WoodDark, new Vector3(x1, (top + foot) / 2, zb - 0.02f));
        Box(root, w + 0.24f, 0.2f, 0.2f, WoodDark, new Vector3(cx, top, zf));
        Box(root, 0.19f, 0.18f, d, WoodDark, new Vector3(x1, top - 0.01f, cz));
        Box(root, w - 0.1f, 0.06f, d - 0.1f, Boards[2], new Vector3(cx, top + 0.03f, cz)); // the loft's floor
        var hall = Group(root, new Vector3(cx, 0, cz));
        Gable(hall, w, d, top + 0.09f, 1.05f, 0.18f, 0.2f, 6, 0.32f, 0.055f, RedTiles, Boards[0], WoodLight, rng, 0.12f);
        Dormer(hall, new Roof(0, 0, w, top + 0.09f, 1.05f, d + 0.16f), 0f, 0.85f, RedTiles, rng);
        // The log shed at the side, stacked to the roof.
        const float ox = 1.38f;
        foreach (float z in new[] { zf + 0.15f, zb - 0.08f }) Box(root, 0.12f, 1.3f - foot, 0.12f, WoodDark, new Vector3(ox - 0.05f, (1.3f + foot) / 2, z));
        Box(root, 0.12f, 0.12f, d - 0.1f, WoodDark, new Vector3(ox - 0.05f, 1.3f, cz + 0.03f));
        var turned = Group(root, new Vector3(0, 0, cz + 0.03f), 90); // eave along Z
        HalfRoof(turned, 0, d + 0.12f, ox + 0.18f, 1.29f, x1 + 0.06f, 1.76f, 3, 0.32f, 0.05f, RedTiles, WoodLight, rng);
        for (int row = 0; row < 4; row++)
        for (int i = 0; i < 2; i++)
        {
            var at = new Vector3(0.88f + i * 0.27f, foot + 0.18f + row * 0.255f, 0.2f + R(rng, -0.04f, 0.04f));
            Cyl(root, 0.13f, 0.13f, 1.95f, Pick(rng, Bark), at, new Vector3(90, 0, 0), 8);
            Cyl(root, 0.105f, 0.105f, 1.98f, Cut, at, new Vector3(90, 0, 0), 8);
        }
        SawmillBench(root, -0.2f, 0.21f, -1.32f, 0.95f, -0.92f, 0.5f, 1);
        SawmillPlanks(root, new Vector3(-1.05f, 0.21f, -0.5f), 0.44f, 1.35f, 6);
    }

    static void SawmillWorks(Node3D root, Random rng)
    {
        const float foot = 0.18f, x0 = -0.72f, x1 = 1.4f, zf = -0.7f, zb = 1.4f, first = 1.86f, cx = (x0 + x1) / 2, cz = (zf + zb) / 2, w = x1 - x0, d = zb - zf;
        StoneBody(root, 2.94f, foot, 2.94f, 0f, Ashlars, rng, 0, 0, 0.18f, false);
        for (int i = 0; i < 8; i++) Box(root, 2.78f, 0.05f, 0.335f, Pick(rng, Boards), new Vector3(0, 0.205f, -1.215f + i * 0.347f));
        // Ground floor of dressed stone, a wide opening to the front.
        for (int side = 1; side < 4; side++)
        {
            var f = Face(root, side, w, d, foot, cx, cz);
            float len = side == 2 ? w : d;
            Slab(f, len, first - foot, 0.2f, Joint);
            StoneWall(f, len, first - foot, Ashlars, rng, 0.24f, 0.8f);
        }
        foreach (float x in new[] { x0 + 0.15f, x1 - 0.15f })
        for (int i = 0; i < 6; i++)
            Box(root, i % 2 == 0 ? 0.36f : 0.31f, (first - foot) / 6 - 0.012f, i % 2 == 0 ? 0.36f : 0.31f, i % 2 == 0 ? StoneLight : Ashlars[1], new Vector3(x, foot + (i + 0.5f) * (first - foot) / 6, zf + 0.14f));
        Box(root, w + 0.1f, 0.24f, 0.34f, WoodDark, new Vector3(cx, first - 0.05f, zf + 0.12f));
        // Timber-framed upper floor, a little wider, under a steep slate roof with its gable to the front.
        const float uw = w + 0.14f, ud = d + 0.14f, up = 0.92f;
        Box(root, uw, up, ud, Plaster, new Vector3(cx, first + up / 2, cz));
        for (int side = 0; side < 4; side++)
        {
            var f = Face(root, side, uw, ud, first, cx, cz);
            float len = side % 2 == 0 ? uw : ud;
            Frame(f, len, up, 0.3f, true);
            foreach (float s in new[] { -1f, 1f }) Window(f, s * 0.44f, 0.56f, 0.4f, 0.42f, null, false);
            Box(f, 0.11f, up, 0.12f, WoodDark, new Vector3(0, up / 2, 0.015f));
        }
        var roof = Group(root, new Vector3(cx, 0, cz), 90); // ridge along Z
        float ridge = Gable(roof, ud, uw, first + up, 1.3f, 0.16f, 0.16f, 7, 0.32f, 0.055f, Slate, Plaster, WoodDark, rng, 0.1f);
        var gable = Face(root, 0, uw, ud, first + up, cx, cz);
        Box(gable, uw * 0.94f, 0.13f, 0.12f, WoodDark, new Vector3(0, 0.05f, -0.01f));
        foreach (float s in new[] { -1f, 1f }) Beam(gable, new Vector3(s * 0.8f, 0.08f, 0f), new Vector3(s * 0.22f, 0.92f, 0f), 0.1f, WoodDark);
        SawmillSign(gable, 0, 0.47f, 0.36f, -0.12f);
        // The hoist under the ridge lifts a trunk.
        float hy = ridge - 0.24f;
        Box(root, 0.13f, 0.13f, 1.1f, WoodDark, new Vector3(cx, hy, zf - 0.22f));
        foreach (float s in new[] { -1f, 1f })
        {
            Cyl(root, 0.016f, 0.016f, hy - 1.95f, Rope, new Vector3(cx + s * 0.02f + s * 0.17f, (hy + 1.95f) / 2 - 0.02f, zf - 0.68f), new Vector3(0, 0, s * 12), 5);
        }
        Cyl(root, 0.15f, 0.15f, 1.15f, Bark[0], new Vector3(cx, 1.92f, zf - 0.68f), new Vector3(0, 0, 90), 9);
        Cyl(root, 0.125f, 0.125f, 1.18f, Cut, new Vector3(cx, 1.92f, zf - 0.68f), new Vector3(0, 0, 90), 9);
        // The boiler house of brick, its tall chimney at the back.
        const float bx0 = -1.42f, bz0 = 0.05f, bh = 1.3f, bw = x0 - bx0, bd = zb - bz0, bcx = (bx0 + x0) / 2, bcz = (bz0 + zb) / 2;
        Box(root, bw, bh, bd, Bricks[1], new Vector3(bcx, foot + bh / 2, bcz));
        StoneWall(Face(root, 0, bw, bd, foot, bcx, bcz), bw, bh, Bricks, rng, 0.13f, 0.7f);
        StoneWall(Face(root, 3, bw, bd, foot, bcx, bcz), bd, bh, Bricks, rng, 0.16f, 0.6f);
        var side3 = Group(root, new Vector3(0, 0, bcz), 90);
        HalfRoof(side3, 0, bd + 0.16f, bx0 - 0.14f, foot + bh - 0.04f, x0 - 0.03f, foot + bh + 0.3f, 3, 0.3f, 0.05f, Slate, WoodDark, rng);
        var fire = Face(root, 0, bw, bd, foot, bcx, bcz);
        Box(fire, 0.4f, 0.4f, 0.07f, Iron, new Vector3(0, 0.42f, -0.03f));
        Box(fire, 0.24f, 0.2f, 0.05f, LampGlass, new Vector3(0, 0.42f, -0.05f));
        Chimney(root, new Vector3(bcx, foot, zb - 0.32f), 0.4f, 4.0f, Bricks, rng);
        foreach (float y in new[] { 2.6f, 3.7f }) Box(root, 0.47f, 0.07f, 0.47f, Iron, new Vector3(bcx, y, zb - 0.32f));
        SawmillBench(root, 0.3f, 0.23f, -1.36f, 1.05f, -1.0f, 0.46f, 2);
        SawmillPlanks(root, new Vector3(-1.08f, 0.23f, -0.66f), 0.56f, 1.2f, 10);
        Logs(root, new Vector3(1.05f, 0.23f, -1.08f), 0, 3, 0.115f, 0.66f, rng);
    }
}
