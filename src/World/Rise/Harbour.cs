using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look. Its model number is 927.</summary>
    static Func<Look, Node3D> HarbourRise => HarbourLevels;

    // The water lies before the front (−Z): slip, bow and crane point there. Everything that stands does so on the plot
    // (its plinth reaches down to the bed); only the jib hangs out over the water.

    /// <summary>The slip: cross boards falling to the water with two greased rails that run into the shed.</summary>
    static void HarbourSlip(Node3D root, float bx, float w, float z0, float rail, Random rng)
    {
        int n = Mathf.RoundToInt((z0 + 2.62f) / 0.205f);
        for (int i = 0; i < n; i++) Box(root, w + i % 2 * 0.08f, 0.1f, 0.19f, Pick(rng, Boards), new Vector3(bx, 0.14f - i * 0.1f / n, z0 - 0.1f - i * (z0 + 2.62f) / n));
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(bx + s * w * 0.3f, 0.16f, -2.5f), new Vector3(bx + s * w * 0.3f, 0.27f, rail), 0.12f, WoodDark);
    }

    static void HarbourPost(Node3D root, float x, float z, float s = 1f)
    {
        Cyl(root, 0.13f * s, 0.15f * s, 0.8f * s, WoodDark, new Vector3(x, 0.4f * s, z), null, 8);
        Cyl(root, 0.155f * s, 0.155f * s, 0.16f * s, Rope, new Vector3(x, 0.55f * s, z), null, 8);
        Cyl(root, 0.15f * s, 0.15f * s, 0.05f, Iron, new Vector3(x, 0.81f * s, z), null, 8);
    }

    /// <summary>Paved quay with a stone edge.</summary>
    static void HarbourQuay(Node3D root, float x0, float x1, float z0, float z1, Random rng)
    {
        Box(root, x1 - x0, 0.12f, z1 - z0, Joint, new Vector3((x0 + x1) / 2, 0.06f, (z0 + z1) / 2));
        int nx = Mathf.RoundToInt((x1 - x0) / 0.6f), nz = Mathf.RoundToInt((z1 - z0) / 0.6f);
        for (int i = 0; i < nx; i++)
        for (int k = 0; k < nz; k++)
            Box(root, (x1 - x0) / nx - 0.03f, 0.05f, (z1 - z0) / nz - 0.03f, Pick(rng, Masonry), new Vector3(x0 + (i + 0.5f) * (x1 - x0) / nx, 0.115f + (i + k) % 3 * 0.007f, z0 + (k + 0.5f) * (z1 - z0) / nz));
    }

    /// <summary>The golden anchor, hung on two rods <paramref name="rod"/> long.</summary>
    static void HarbourAnchor(Node3D root, Vector3 top, float s)
    {
        var sign = Group(root, top - new Vector3(0, 0.58f * s, 0));
        sign.Scale = Vector3.One * s;
        foreach (float q in new[] { -1f, 1f }) Cyl(sign, 0.012f, 0.012f, 0.3f, Iron, new Vector3(q * 0.08f, 0.46f, 0), null, 5);
        Ring(sign, 0.05f, 0.09f, Gold, new Vector3(0, 0.33f, 0), new Vector3(90, 0, 0), 10);
        Box(sign, 0.07f, 0.56f, 0.06f, Gold, Vector3.Zero);
        Box(sign, 0.34f, 0.06f, 0.075f, Gold, new Vector3(0, 0.19f, 0));
        for (int i = 0; i < 7; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 7;
            Box(sign, 0.065f, 0.16f, 0.055f + i % 2 * 0.012f, Gold, new Vector3(Mathf.Cos(a) * 0.27f, -0.04f - Mathf.Sin(a) * 0.25f, 0), new Vector3(0, 0, -Mathf.RadToDeg(a)));
        }
        foreach (float q in new[] { -1f, 1f }) Box(sign, 0.13f, 0.13f, 0.05f, Gold, new Vector3(q * 0.27f, -0.03f, 0), new Vector3(0, 0, 45));
    }

    static void HarbourRingBuoy(Node3D face, float x, float y)
    {
        Ring(face, 0.11f, 0.23f, Cream, new Vector3(x, y, -0.09f), new Vector3(90, 0, 0), 16);
        foreach (float a in new[] { 0f, 90f, 180f, 270f })
            Box(face, 0.13f, 0.09f, 0.135f, Red, new Vector3(x + Mathf.Cos(Mathf.DegToRad(a)) * 0.17f, y + Mathf.Sin(Mathf.DegToRad(a)) * 0.17f, -0.09f), new Vector3(0, 0, a));
    }

    /// <summary>The hull on the stocks: two cross bearers with props, keel blocks and the hull on them.</summary>
    static void HarbourStocks(Node3D root, float bx, float cz, float len, float half, float high, StandardMaterial3D[] rows, bool bare)
    {
        const float foot = 0.46f;
        foreach (float z in new[] { cz - len * 0.24f, cz + len * 0.28f })
        {
            Box(root, half * 2.1f, 0.26f, 0.2f, WoodDark, new Vector3(bx, 0.35f, z));
            foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(bx + s * (half + 0.24f), 0.2f, z), new Vector3(bx + s * half * 0.9f, foot + high * 0.6f, z), 0.08f, Wood);
        }
        ShoreHull(root, new Vector3(bx, foot, cz), 0, len, half, high, 7, rows, bare);
    }

    /// <summary>The iron quay crane of the grand harbour: lattice mast on a stone block, a long jib over the water, counterweight.</summary>
    static void HarbourIronCrane(Node3D root, Random rng)
    {
        StoneBody(root, 0.8f, 0.6f, 0.8f, 0, Masonry, rng, 0, 0, 0.2f, false);
        const float h = 4.6f, a0 = 0.28f, a1 = 0.17f;
        Vector3 P(int c, float y)
        {
            float q = Mathf.Lerp(a0, a1, (y - 0.55f) / (h - 0.55f));
            return new Vector3(c is 0 or 3 ? -q : q, y, c < 2 ? -q : q);
        }
        for (int c = 0; c < 4; c++)
        {
            Beam(root, P(c, 0.55f), P(c, h), 0.075f, Red);
            for (int i = 0; i < 5; i++)
            {
                float y0 = 0.62f + i * 0.78f;
                Beam(root, P(i % 2 == 0 ? c : (c + 1) % 4, y0), P(i % 2 == 0 ? (c + 1) % 4 : c, y0 + 0.78f), 0.04f, Red);
            }
        }
        Box(root, 0.62f, 0.14f, 0.62f, Iron, new Vector3(0, h, 0));
        Box(root, 0.5f, 0.6f, 0.56f, Cream, new Vector3(0, h + 0.36f, 0.02f)); // the cabin
        Window(Group(root, new Vector3(0, h + 0.07f, -0.26f)), 0, 0.34f, 0.3f, 0.26f, null, false);
        Frustum(root, 0.12f, 0.46f, 0.24f, Slate[0], new Vector3(0, h + 0.78f, 0.02f), 4);
        Vector3 tip = new(0, h + 1.05f, -1.36f);
        foreach (float s in new[] { -1f, 1f })
        {
            Beam(root, new Vector3(s * 0.29f, h + 0.12f, 0.75f), new Vector3(s * 0.29f, h + 0.12f, -0.2f), 0.09f, Red);
            Beam(root, new Vector3(s * 0.29f, h + 0.12f, -0.2f), tip + new Vector3(s * 0.05f, 0, 0), 0.09f, Red);
            Beam(root, new Vector3(s * 0.2f, h + 0.7f, 0.05f), tip + new Vector3(s * 0.05f, 0.03f, 0.03f), 0.03f, Iron);
        }
        for (int i = 1; i < 4; i++)
        {
            float t = i / 4f;
            Box(root, Mathf.Lerp(0.6f, 0.12f, t), 0.05f, 0.05f, Red, new Vector3(0, h + 0.12f, -0.2f).Lerp(tip, t));
        }
        Box(root, 0.66f, 0.42f, 0.34f, Iron, new Vector3(0, h + 0.1f, 0.72f));
        Cyl(root, 0.13f, 0.13f, 0.14f, Brass, tip, new Vector3(0, 0, 90), 12);
        Cyl(root, 0.018f, 0.018f, 2.5f, Iron, tip + new Vector3(0, -1.25f, -0.1f), null, 5);
        Ball(root, 0.1f, Iron, tip + new Vector3(0, -2.5f, -0.1f), null, 8);
        foreach (float s in new[] { -1f, 1f }) Beam(root, tip + new Vector3(0, -2.52f, -0.1f), tip + new Vector3(s * 0.22f, -2.92f, -0.1f), 0.025f, Rope);
        Crate(root, tip + new Vector3(0, -3.4f, -0.1f), 0.5f);
    }

    /// <summary>I: a low open boat shed with a hut under reed. II: a high boarded shed, a half-timbered harbour office and a wooden crane.
    /// III: a brick ship hall with a great front gable, an office house, an iron crane and a lighthouse at the water.</summary>
    static Node3D HarbourLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(927);
        const float y = 0.2f;
        if (k.Step <= 0)
        {
            const float bx = -0.75f, w = 2.7f, d = 2.3f, cz = 0.6f, zf = cz - d / 2, h = 1.7f;
            Box(root, w + 0.2f, y, d + 0.2f, Boards[2], new Vector3(bx, y / 2, cz));
            HarbourSlip(root, bx, 1.7f, zf - 0.1f, 1.5f, rng);
            foreach (float x in new[] { bx - w / 2, bx + w / 2 })
            foreach (float z in new[] { zf, cz + d / 2 }) Box(root, 0.18f, h, 0.18f, WoodDark, new Vector3(x, y + h / 2, z));
            foreach (var (at, yaw, len) in new[] { (new Vector3(bx, y, cz + d / 2), 180f, w), (new Vector3(bx - w / 2, y, cz), 90f, d), (new Vector3(bx + w / 2, y, cz), -90f, d) })
            {
                var face = Group(root, at, yaw);
                Slab(face, len, h, 0.07f, Boards[2]);
                BoardWall(face, len - 0.1f, h, Boards, rng, 0.24f);
            }
            Box(root, w + 0.1f, 0.16f, 0.18f, WoodDark, new Vector3(bx, y + h - 0.04f, zf - 0.02f));
            Gable(Group(root, new Vector3(bx, 0, cz)), w, d, y + h, 0.85f, 0.22f, 0.25f, 5, 0.36f, 0.09f, Thatch, Boards[0], Wood, rng, 0.12f);
            HarbourAnchor(root, new Vector3(bx + 0.86f, y + h - 0.06f, zf - 0.16f), 0.8f);
            HarbourStocks(root, bx, 0.45f, 2.1f, 0.46f, 0.62f, new[] { WoodLight, Boards[0] }, true);
            // The hut of the harbour master.
            const float hx = 1.3f, hw = 1.3f, hd = 1.6f, hz = 0.4f, hh = 1.42f;
            Box(root, hw + 0.1f, y, hd + 0.16f, Joint, new Vector3(hx + 0.02f, y / 2 - 0.01f, hz));
            ShoreBoards(root, hw, hh, hd, y - 0.01f, hx, hz, ShoreGrey, WoodDark, rng, 0.2f, 0.14f);
            Gable(Group(root, new Vector3(hx + 0.08f, 0, hz)), hw, hd, y + hh, 0.5f, 0.05f, 0.18f, 4, 0.34f, 0.08f, Thatch, ShoreGrey[0], Wood, rng);
            var f = Face(root, 0, hw, hd, y - 0.01f, hx, hz);
            Door(f, -0.14f, 0, 0.62f, 1.2f, ShoreBlue, WoodLight);
            HarbourRingBuoy(f, 0.43f, 0.85f);
            Box(root, 0.9f, 0.1f, 0.4f, Joint, new Vector3(hx - 0.14f, 0.05f, hz - hd / 2 - 0.24f)); // step
            var crane = Group(root, new Vector3(1.75f, 0, -1.55f));
            crane.Scale = Vector3.One * 0.62f;
            Crane(crane, rng);
            HarbourPost(root, bx - 1.2f, -1.95f);
            HarbourPost(root, bx + 1.2f, -1.95f);
            Barrel(root, new Vector3(0.62f, 0, -0.95f), 0.17f, 0.46f);
            Logs(root, new Vector3(2.3f, 0, 0.5f), 0, 2, 0.12f, 1.6f, rng);
            return root;
        }
        if (k.Step == 1)
        {
            const float bx = -1.0f, w = 3.6f, d = 3.2f, cz = 0.75f, zf = cz - d / 2, h = 2.5f;
            Box(root, w + 0.2f, y, d + 0.2f, StoneDark, new Vector3(bx, y / 2, cz));
            HarbourSlip(root, bx, 2.4f, zf - 0.1f, 2.0f, rng);
            foreach (float x in new[] { bx - w / 2, bx + w / 2 })
            foreach (float z in new[] { zf, cz + d / 2 }) Box(root, 0.22f, h, 0.22f, WoodDark, new Vector3(x, y + h / 2, z));
            foreach (var (at, yaw, len) in new[] { (new Vector3(bx, y, cz + d / 2), 180f, w), (new Vector3(bx - w / 2, y, cz), 90f, d), (new Vector3(bx + w / 2 - 0.035f, y, cz), -90f, d) })
            {
                var face = Group(root, at, yaw);
                Slab(face, len, h, 0.07f, Boards[2]);
                BoardWall(face, len - 0.1f, h, Boards, rng, 0.36f);
                if (yaw != -90f) foreach (float x in new[] { -0.8f, 0.8f }) Window(face, x, 1.4f, 0.6f, 0.6f, ShoreBlue);
            }
            foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(bx + s * (w / 2 - 0.05f), 1.95f, zf), new Vector3(bx + s * (w / 2 - 0.65f), 2.6f, zf), 0.12f, Wood);
            Box(root, w + 0.1f, 0.2f, 0.22f, WoodDark, new Vector3(bx, y + h - 0.02f, zf - 0.02f));
            Gable(Group(root, new Vector3(bx - 0.12f, 0, cz)), w, d, y + h, 1.45f, 0.16f, 0.3f, 6, 0.5f, 0.06f, Teal, Boards[0], WoodLight, rng, 0.14f);
            HarbourAnchor(root, new Vector3(bx, y + h - 0.1f, zf - 0.18f), 1f);
            HarbourStocks(root, bx, 0.45f, 3.0f, 0.68f, 0.95f, new[] { WoodLight, Boards[0], Cut }, true);
            // The harbour office: stone below, timber frame above, its gable to the water.
            const float hx = 1.84f, hw = 1.96f, hd = 2.5f, hz = 0.4f, h1 = 1.75f, h2 = 1.55f;
            StoneBody(root, hw, h1 + y, hd, 0, Masonry, rng, hx, hz, 0.35f);
            ShoreTimber(root, hw + 0.16f, h2, hd + 0.16f, y + h1, hx, hz, Cream, 0.14f);
            Box(root, hw + 0.28f, 0.12f, hd + 0.28f, WoodDark, new Vector3(hx, y + h1, hz));
            FrontGable(root, hx, hz, hd + 0.16f, hw + 0.16f, y + h1 + h2, 1.25f, 5, 0.46f, Teal, Cream, WoodLight, rng);
            var f = Face(root, 0, hw, hd, 0, hx, hz);
            Door(f, -0.3f, 0.14f, 0.74f, 1.4f, ShoreBlue, WoodLight);
            HarbourRingBuoy(f, 0.5f, 1.15f);
            Lantern(f, new Vector3(-0.3f, 1.72f, -0.12f), 1.4f);
            var g = Face(root, 0, hw + 0.16f, hd + 0.16f, y + h1, hx, hz);
            foreach (float x in new[] { -0.48f, 0.48f }) Window(g, x, 0.88f, 0.42f, 0.6f, ShoreBlue);
            RoundWindow(g, 0, h2 + 0.45f, 0.2f, WoodDark);
            foreach (float x in new[] { -0.6f, 0.6f }) Window(Face(root, 1, hw + 0.16f, hd + 0.16f, y + h1, hx, hz), x, 0.88f, 0.42f, 0.6f, ShoreBlue);
            Chimney(root, new Vector3(2.35f, y + h1 + h2 + 0.3f, 1.1f), 0.36f, 1.35f, Bricks, rng);
            HarbourQuay(root, 0.35f, 2.95f, -2.46f, -0.87f, rng);
            Crane(Group(root, new Vector3(2.45f, 0.1f, -1.55f)), rng);
            HarbourPost(root, bx - 1.65f, -2.2f);
            HarbourPost(root, 0.62f, -2.2f);
            Barrel(root, new Vector3(0.66f, 0.13f, -1.15f), 0.2f, 0.55f);
            Crate(root, new Vector3(1.4f, 0.13f, -2.1f), 0.42f, 14);
            for (int i = 0; i < 6; i++) Box(root, 0.2f, 0.09f, 1.9f, i % 2 == 0 ? WoodLight : Cut, new Vector3(-2.5f + i % 3 * 0.21f, 0.245f + i / 3 * 0.1f, 0.6f + i / 3 * 0.06f));
            return root;
        }
        {
            const float bx = -0.92f, w = 3.9f, d = 3.2f, cz = 0.82f, zf = cz - d / 2, zb = cz + d / 2, h = 3.0f, t = 0.34f;
            Box(root, w + 0.06f, y, d + 0.06f, StoneDark, new Vector3(bx, y / 2, cz));
            HarbourSlip(root, bx, 2.4f, zf - 0.08f, 2.0f, rng);
            // Brick hall: side and back walls, two stone piers and a lintel at the open front.
            foreach (float s in new[] { -1f, 1f }) Box(root, t, h, d, Bricks[1], new Vector3(bx + s * (w - t) / 2, y + h / 2, cz));
            Box(root, w - 2 * t + 0.02f, h, t, Bricks[1], new Vector3(bx, y + h / 2, zb - t / 2 - 0.004f));
            foreach (int s in new[] { 2, 3 })
            {
                var face = Face(root, s, w, d, y, bx, cz);
                StoneWall(face, (s == 2 ? w : d) - 0.1f, h, Bricks, rng, 0.42f, 0.5f);
                foreach (float x in new[] { -0.8f, 0.8f }) Window(face, x, 1.75f, 0.6f, 0.95f);
            }
            foreach (float s in new[] { -1f, 1f })
            {
                StoneBody(root, 0.56f, h, 0.5f, y, Masonry, rng, bx + s * (w / 2 - 0.26f), zf + 0.1f, 0.42f, false);
                Beam(root, new Vector3(bx + s * (w / 2 - 0.5f), y + h - 0.85f, zf - 0.02f), new Vector3(bx + s * (w / 2 - 1.2f), y + h - 0.12f, zf - 0.02f), 0.2f, StoneLight);
            }
            Box(root, w + 0.1f, 0.3f, 0.6f, StoneLight, new Vector3(bx, y + h - 0.02f, zf + 0.1f));
            FrontGable(root, bx, cz - 0.06f, d + 0.2f, w, y + h + 0.1f, 2.05f, 7, 0.6f, Slate, Bricks[2], Cream, rng);
            var peak = Group(root, new Vector3(bx, y + h + 0.1f, zf - 0.16f));
            RoundWindow(peak, 0, 0.95f, 0.42f, Cream);
            foreach (float x in new[] { -0.95f, 0.95f }) Window(peak, x, 0.46f, 0.34f, 0.44f);
            Box(peak, 0.16f, 0.5f, 0.1f, Cream, new Vector3(0, 1.72f, -0.01f));
            HarbourAnchor(root, new Vector3(bx, y + h - 0.12f, zf - 0.3f), 1f);
            Box(root, 0.5f, 0.08f, 0.3f, Iron, new Vector3(bx, y + h - 0.13f, zf - 0.24f)); // holds the anchor
            HarbourStocks(root, bx, 0.56f, 2.9f, 0.86f, 1.3f, new[] { Red, Cream, ShoreBlue, WoodLight }, false);
            // Office house.
            const float hx = 1.95f, hw = 1.84f, hd = 2.6f, hz = 1.08f, h1 = 1.8f, h2 = 1.6f;
            StoneBody(root, hw, h1 + y, hd, 0, Masonry, rng, hx, hz, 0.4f, false);
            ShoreTimber(root, hw + 0.08f, h2, hd + 0.08f, y + h1, hx, hz, Cream, 0.14f);
            Box(root, hw + 0.28f, 0.17f, hd + 0.28f, StoneLight, new Vector3(hx, y + h1, hz));
            FrontGable(root, hx, hz, hd + 0.08f, hw + 0.08f, y + h1 + h2, 1.15f, 4, 0.5f, Slate, Cream, Cream, rng);
            var f = Face(root, 0, hw, hd, 0, hx, hz);
            Door(f, -0.42f, 0.14f, 0.74f, 1.4f, ShoreBlue, StoneLight, true);
            HarbourRingBuoy(f, 0.4f, 1.2f);
            var g = Face(root, 0, hw + 0.08f, hd + 0.08f, y + h1, hx, hz);
            foreach (float x in new[] { -0.45f, 0.45f }) Window(g, x, 0.9f, 0.4f, 0.64f, ShoreBlue);
            foreach (float x in new[] { -0.65f, 0.65f }) Window(Face(root, 1, hw + 0.08f, hd + 0.08f, y + h1, hx, hz), x, 0.9f, 0.42f, 0.64f, ShoreBlue);
            Chimney(root, new Vector3(2.4f, y + h1 + h2 + 0.3f, 1.7f), 0.38f, 1.4f, Bricks, rng);
            // Quay, lighthouse on its stone foot, iron crane.
            HarbourQuay(root, 0.36f, 2.97f, -2.47f, -0.24f, rng);
            var light = new Vector3(2.2f, 0, -1.66f);
            Frustum(root, 0.74f, 0.8f, 0.5f, StoneLight, light + new Vector3(0, 0.25f, 0), 12);
            ShoreLight(root, light + new Vector3(0, 0.5f, 0), 0.66f, 5.2f, 6, Red, CopperTiles);
            var lf = Group(root, light + new Vector3(0, 0, -0.62f));
            foreach (float q in new[] { 2.3f, 4.0f }) Window(Group(lf, new Vector3(0, 0, q * 0.037f)), 0, q, 0.2f, 0.4f, null, false);
            HarbourIronCrane(Group(root, new Vector3(-2.55f, 0, -1.8f)), rng);
            HarbourPost(root, 0.62f, -2.2f, 1.1f);
            Barrel(root, new Vector3(0.7f, 0.13f, -1.5f), 0.2f, 0.55f);
            return root;
        }
    }
}
