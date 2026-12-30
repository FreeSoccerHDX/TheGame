using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look. Its model number is 902.</summary>
    static Func<Look, Node3D> HunterRise => HunterLevels;

    static readonly StandardMaterial3D HunterFur = C(0.60f, 0.40f, 0.23f);

    /// <summary>Walls of round logs crossing at the corners.</summary>
    static void HunterLogs(Node3D root, float w, float d, float y, float cx, float cz, int n, float r, Random rng)
    {
        float h = n * r * 1.95f;
        Box(root, w - 0.1f, h, d - 0.1f, WoodDark, new Vector3(cx, y + h / 2, cz));
        for (int i = 0; i < n; i++)
        {
            float ly = y + r + i * r * 1.95f;
            foreach (float s in new[] { -1f, 1f })
            {
                var a = new Vector3(cx, ly, cz + s * (d / 2 - 0.04f));
                Cyl(root, r, r, w + 0.22f, Pick(rng, Bark), a, new Vector3(0, 0, 90), 8);
                Cyl(root, r * 0.78f, r * 0.78f, w + 0.245f, Cut, a, new Vector3(0, 0, 90), 8);
                if (i == n - 1) continue; // the side logs lie half a log higher, the last ones would pierce the roof
                var b = new Vector3(cx + s * (w / 2 - 0.04f), ly + r * 0.95f, cz);
                Cyl(root, r, r, d + 0.2f, Pick(rng, Bark), b, new Vector3(90, 0, 0), 8);
                Cyl(root, r * 0.78f, r * 0.78f, d + 0.225f, Cut, b, new Vector3(90, 0, 0), 8);
            }
        }
    }

    /// <summary>A skull with antlers on a wall face.</summary>
    static void HunterAntlers(Node3D face, float x, float y, float s)
    {
        var head = Group(face, new Vector3(x, y, -0.07f));
        Ball(head, 0.085f * s, Cream, Vector3.Zero, new Vector3(0.8f, 1.2f, 0.9f), 7);
        foreach (float q in new[] { -s, s })
        {
            Beam(head, new Vector3(q * 0.04f, 0.07f * s, 0), new Vector3(q * 0.2f, 0.17f * s, 0), 0.036f * s, Cream);
            Beam(head, new Vector3(q * 0.19f, 0.15f * s, 0.004f), new Vector3(q * 0.27f, 0.38f * s, 0.004f), 0.032f * s, Cream);
            Beam(head, new Vector3(q * 0.13f, 0.12f * s, -0.004f), new Vector3(q * 0.14f, 0.32f * s, -0.004f), 0.028f * s, Cream);
        }
    }

    /// <summary>A pelt stretched on a leaning frame.</summary>
    static void HunterPelt(Node3D root, float x, float z, float s, StandardMaterial3D fur)
    {
        var n = Group(root, new Vector3(x, 0, z));
        n.RotationDegrees = new Vector3(7, 0, 0);
        n.Scale = Vector3.One * s;
        foreach (float q in new[] { -0.28f, 0.28f }) Box(n, 0.05f, 1.0f, 0.05f, Wood, new Vector3(q, 0.5f, 0));
        foreach (float t in new[] { 0.18f, 0.94f }) Box(n, 0.68f, 0.045f, 0.06f, Wood, new Vector3(0, t, 0));
        Box(n, 0.3f, 0.52f, 0.03f, fur, new Vector3(0, 0.56f, 0));
        Box(n, 0.17f, 0.4f, 0.045f, C(0.74f, 0.55f, 0.36f), new Vector3(0, 0.56f, 0));
        foreach (float a in new[] { -1f, 1f })
        foreach (float b in new[] { -1f, 1f })
            Beam(n, new Vector3(a * 0.1f, 0.56f + b * 0.18f, 0.003f), new Vector3(a * 0.26f, 0.56f + b * 0.35f, 0.003f), 0.075f, fur, 0.026f);
    }

    static void HunterBlock(Node3D root, Vector3 at)
    {
        Cyl(root, 0.15f, 0.17f, 0.32f, Bark[0], at + new Vector3(0, 0.16f, 0), null, 9);
        Cyl(root, 0.125f, 0.125f, 0.33f, Cut, at + new Vector3(0, 0.166f, 0), null, 9);
        Box(root, 0.035f, 0.13f, 0.17f, Steel, at + new Vector3(0, 0.38f, 0), new Vector3(-12, 25, 0));
        Beam(root, at + new Vector3(0.02f, 0.43f, 0.05f), at + new Vector3(0.1f, 0.5f, 0.22f), 0.035f, WoodLight);
    }

    /// <summary>I: a low log cabin under a mossy roof. II: a tall log lodge with an upper floor, a porch and a stone chimney stack.
    /// III: a stone and timber hunting lodge with a big antlered gable and a lookout tower.</summary>
    static Node3D HunterLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(902);
        const float y = 0.14f;
        if (k.Step <= 0)
        {
            const float w = 1.06f, d = 0.84f, cx = -0.16f, cz = 0.3f, r = 0.085f, h = 5 * r * 1.95f;
            StoneBody(root, w + 0.16f, y + 0.01f, d + 0.16f, 0, Masonry, rng, cx, cz, 0.15f, false);
            HunterLogs(root, w, d, y, cx, cz, 5, r, rng);
            Gable(Group(root, new Vector3(cx, 0, cz)), w, d, y + h, 0.5f, 0.15f, 0.17f, 4, 0.26f, 0.06f, Moss, Boards[2], Wood, rng, 0.12f);
            var f = Group(Face(root, 0, w, d, y, cx, cz), new Vector3(0, 0, -0.045f));
            Door(f, -0.06f, 0, 0.4f, 0.68f, WoodDark, WoodLight);
            Window(f, 0.34f, 0.46f, 0.17f, 0.18f, null, false);
            HunterPelt(root, 0.62f, -0.62f, 0.78f, HunterFur);
            HunterBlock(root, new Vector3(-0.62f, 0, -0.6f));
            Logs(root, new Vector3(0.72f, 0, 0.3f), 0, 3, 0.07f, 0.6f, rng);
            return root;
        }
        if (k.Step == 1)
        {
            const float w = 1.36f, d = 1.02f, cx = -0.12f, cz = 0.36f, r = 0.085f, h = 6 * r * 1.95f, up = 0.72f;
            StoneBody(root, w + 0.2f, y + 0.01f, d + 0.2f, 0, Masonry, rng, cx, cz, 0.15f, false);
            HunterLogs(root, w, d, y, cx, cz, 6, r, rng);
            float y1 = y + h;
            Box(root, w + 0.24f, 0.09f, d + 0.24f, WoodDark, new Vector3(cx, y1 + 0.02f, cz));
            ShoreBoards(root, w + 0.1f, up, d + 0.1f, y1 + 0.06f, cx, cz, Boards, WoodDark, rng);
            float top = y1 + 0.06f + up;
            Gable(Group(root, new Vector3(cx, 0, cz)), w + 0.1f, d + 0.1f, top, 0.94f, 0.09f, 0.15f, 7, 0.26f, 0.055f, Bark, Boards[2], WoodLight, rng, 0.2f);
            var f = Group(Face(root, 0, w, d, y, cx, cz), new Vector3(0, 0, -0.045f));
            Door(f, -0.12f, 0, 0.44f, 0.8f, WoodDark, WoodLight);
            Window(f, 0.38f, 0.58f, 0.24f, 0.26f);
            var g = Face(root, 0, w + 0.1f, d + 0.1f, y1 + 0.06f, cx, cz);
            foreach (float x in new[] { -0.4f, 0.4f }) Window(g, x, 0.3f, 0.22f, 0.26f, Moss[0]);
            HunterAntlers(Face(root, 3, w + 0.1f, d + 0.1f, top, cx, cz), 0, 0.24f, 0.8f);
            // The stone chimney stack grows out of the ground beside the house.
            StoneBody(root, 0.3f, 1.1f, 0.5f, 0, Masonry, rng, 0.78f, 0.42f, 0.16f, false);
            Chimney(root, new Vector3(0.79f, 1.08f, 0.42f), 0.26f, 1.95f, Masonry, rng);
            // Porch before the door.
            Box(root, 1.2f, 0.1f, 0.42f, Boards[1], new Vector3(cx - 0.12f, 0.06f, -0.4f));
            HunterPelt(root, 0.66f, -0.66f, 0.95f, HunterFur);
            HunterBlock(root, new Vector3(-0.78f, 0, -0.76f));
            Logs(root, new Vector3(-0.92f, 0, 0.36f), 0, 1, 0.08f, 0.8f, rng);
            return root;
        }
        {
            const float w = 1.3f, d = 1.16f, cx = -0.26f, cz = 0.34f, h = 1.0f, up = 0.82f;
            StoneBody(root, 1.94f, y, 1.5f, 0, Masonry, rng, 0, 0.22f, 0.14f, false);
            StoneBody(root, w, h, d, y, Masonry, rng, cx, cz, 0.17f);
            ShoreTimber(root, w + 0.12f, up, d + 0.12f, y + h, cx, cz, Plaster);
            Box(root, w + 0.22f, 0.09f, d + 0.22f, WoodDark, new Vector3(cx, y + h, cz));
            float top = y + h + up;
            Gable(Group(root, new Vector3(cx, 0, cz)), w + 0.12f, d + 0.12f, top, 1.1f, 0.05f, 0.14f, 7, 0.26f, 0.055f, RedTiles, Plaster, WoodLight, rng, 0.2f);
            // The great front gable on two trunks before the door.
            const float px = -0.3f, pw = 0.86f, pf = -0.5f;
            float back = cz - 0.06f, pd = back - pf;
            foreach (float s in new[] { -1f, 1f })
            {
                Cyl(root, 0.06f, 0.075f, h + 0.02f, Bark[1], new Vector3(px + s * (pw / 2 - 0.06f), y + h / 2, pf + 0.07f), null, 8);
                Beam(root, new Vector3(px + s * (pw / 2 - 0.06f), y + h - 0.24f, pf + 0.07f), new Vector3(px + s * 0.14f, y + h, pf + 0.07f), 0.06f, WoodDark);
            }
            Box(root, pw, up + 0.05f, pd, Plaster, new Vector3(px, y + h + up / 2 + 0.025f, (pf + back) / 2));
            var loft = Group(root, new Vector3(px, y + h, pf));
            Frame(loft, pw, up + 0.05f, 0.2f, false, 0.09f);
            foreach (float x in new[] { -0.19f, 0.19f }) Window(loft, x, up * 0.58f, 0.22f, 0.34f);
            FrontGable(root, px, (pf + back) / 2, pd, pw, top + 0.05f, 0.76f, 5, 0.24f, RedTiles, Plaster, WoodLight, rng);
            Box(root, 0.26f, 0.3f, 0.16f, WoodDark, new Vector3(px, top + 0.24f, pf - 0.07f)); // the board holds the antlers before the barge boards
            HunterAntlers(Group(root, new Vector3(px, top, pf - 0.12f)), 0, 0.24f, 1.25f);
            var f = Face(root, 0, w, d, y, cx, cz);
            Door(f, px - cx, 0, 0.46f, 0.8f, WoodDark, WoodLight, true);
            Window(f, 0.46f, 0.58f, 0.2f, 0.3f);
            foreach (float x in new[] { -0.28f, 0.28f }) Window(Face(root, 3, w + 0.12f, d + 0.12f, y + h, cx, cz), x, up * 0.62f, 0.24f, 0.3f);
            Chimney(root, new Vector3(-0.66f, top + 0.4f, 0.62f), 0.27f, 1.15f, Masonry, rng);
            // The lookout: stone foot, timber shaft, an open platform under a pointed roof.
            const float tx = 0.68f, tz = 0.56f, tw = 0.52f;
            StoneBody(root, tw, 1.2f, tw, y, Masonry, rng, tx, tz, 0.17f);
            ShoreBoards(root, tw - 0.04f, 1.25f, tw - 0.04f, y + 1.2f, tx, tz, Boards, WoodDark, rng, 0.14f, 0.13f);
            float deck = y + 2.45f;
            Box(root, tw + 0.2f, 0.09f, tw + 0.2f, WoodDark, new Vector3(tx, deck + 0.03f, tz));
            foreach (float a in new[] { -1f, 1f })
            foreach (float b in new[] { -1f, 1f }) Box(root, 0.07f, 0.72f, 0.07f, WoodDark, new Vector3(tx + a * 0.29f, deck + 0.42f, tz + b * 0.29f));
            for (int s = 0; s < 4; s++) Box(Face(root, s, 0.6f, 0.6f, deck, tx, tz), 0.54f, 0.2f, 0.04f, Boards[s], new Vector3(0, 0.22f, 0.012f));
            Spire(root, new Vector3(tx, deck + 0.76f, tz), 0.6f, 0.03f, 0.78f, 4, 4, RedTiles);
            Vane(root, new Vector3(tx, deck + 1.5f, tz), 0.6f);
            Window(Face(root, 0, tw - 0.04f, tw - 0.04f, y + 1.2f, tx, tz), 0, 0.72f, 0.18f, 0.3f);
            WallBanner(Face(root, 0, tw, tw, y, tx, tz), 0, 1.75f, 0.2f, 0.4f, C(0.25f, 0.42f, 0.24f));
            HunterPelt(root, 0.7f, -0.42f, 1f, HunterFur);
            HunterPelt(root, 0.6f, -0.78f, 0.7f, StoneDark);
            HunterBlock(root, new Vector3(-0.8f, 0, -0.78f));
            return root;
        }
    }
}
