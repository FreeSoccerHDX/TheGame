using System;
using Gnomeworks.Game;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: the mine. Its rock, tunnel, portal and rails come from MineExterior (fitted to the cliff in the world); what the upgrades
// build in front and on top of it is drawn here as the "works" and put on both the plain model and the fitted exterior (MineModels.Fit).
// Three strips side by side: left (−X) the winding house and in the middle the portal with the headframe behind it (Ausbau), right (+X)
// the ore washing (Fokus). Everything stands on the yard with deep footings or in the rock, so it fits every cliff; the tunnel
// (|x| < 0.9 below 2.35 m) stays free.
static partial class Look48
{
    const float MineSide = 1.88f, MineSideW = 1.16f; // the side strips: centre and width

    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 906.</summary>
    static Func<Look, Node3D> MineRise => MineLevels;

    static Node3D MineLevels(Look k)
    {
        var root = MineModels.PlainFor(k);
        root.AddChild(MineWorks(k, k.Focus > 0 ? VeinKind.Iron : VeinKind.None));
        return root;
    }

    /// <summary>The works of a placed mine, for the exterior that is fitted to its cliff.</summary>
    public static Node3D MineWorksOf(Look k, VeinKind ore)
    {
        Dress(k.Key);
        try { return MineWorks(k, ore); }
        finally { Undress(); }
    }

    static Node3D MineWorks(Look k, VeinKind ore)
    {
        var rng = Start(906);
        var root = new Node3D();
        if (k.Step == 1)
        {
            MineWindingHut(root, rng);
            MinePorch(root, rng);
            MineHeadframe(root, 0f, 0.35f, 2.7f, 6.0f, 0.8f, 0.34f, 0.52f, WoodDark, Wood, 1, new Vector3(-1.62f, 4.2f, -0.35f));
        }
        else if (k.Step >= 2)
        {
            MineWindingTower(root, rng);
            MineGatehouse(root, rng);
            MineHeadframe(root, 0f, 0.95f, 2.9f, 7.3f, 0.95f, 0.45f, 0.72f, Iron, Iron, 2, new Vector3(-1.75f, 5.6f, -0.1f));
        }
        if (k.Focus == 1) MineWash(root, ore, rng);
        else if (k.Focus >= 2) MineSorting(root, ore, k.Focus >= 3, rng);
        return root;
    }

    /// <summary>A front gable: ridge along Z.</summary>
    static float MineGable(Node3D root, float cx, float cz, float width, float depth, float top, float rise, float overSide, float overFront, int rows, StandardMaterial3D[] tones, Material gable, Random rng)
    {
        var roof = Group(root, new Vector3(cx, 0, cz), 90);
        float ridge = Gable(roof, depth, width, top, rise, overFront, overSide, rows, 0.5f, 0.05f, tones, gable, WoodDark, rng);
        // The tiles of neighbouring rows do not end in one plane, where they would flicker.
        int tile = 0;
        foreach (var c in roof.GetChildren())
            if (c is MeshInstance3D { Mesh: BoxMesh { Size: { Y: < 0.051f, X: < 0.9f } } } t) t.Basis = t.Basis.ScaledLocal(new Vector3(1f - tile++ % 5 * 0.016f, 1f, 1f));
        return ridge;
    }

    /// <summary>Stone ground floor of a side strip, from below the yard up: courses and corner stones only where one sees them (front, outside).</summary>
    static void MineMasonry(Node3D root, float w, float h, float d, float x, float z, float course, Random rng)
    {
        const float y = -0.6f, stones = -0.05f; // the stones start at the yard: none ends level with the ground, whatever its height at the cliff
        float sh = h + y - stones;
        float o = Mathf.Sign(x);
        Box(root, w, h, d, Joint, new Vector3(x, y + h / 2, z));
        StoneWall(Face(root, 0, w, d, stones, x, z), w - 0.52f, sh, Masonry, rng, course);
        StoneWall(Face(root, o > 0 ? 1 : 3, w, d, stones, x, z), d - 0.52f, sh, Masonry, rng, course);
        int n = Mathf.RoundToInt(sh / 0.32f);
        foreach (var (sx, sz) in new[] { (o, -1f), (-o, -1f), (o, 1f) })
            for (int i = 0; i < n; i++)
            {
                bool wide = i % 2 == 0;
                Box(root, wide ? 0.28f : 0.18f, sh / n - 0.02f, wide ? 0.18f : 0.28f, StoneLight,
                    new Vector3(x + sx * (w / 2 - (wide ? 0.1f : 0.05f)), stones + (i + 0.5f) * sh / n, z + sz * (d / 2 - (wide ? 0.05f : 0.1f))));
            }
    }

    // ---------------------------------------------------------------- Ausbau

    /// <summary>Tower over the shaft with rope wheels that face the front; one rope goes down the shaft, one to the winding house.</summary>
    static void MineHeadframe(Node3D root, float cx, float cz, float y0, float y1, float foot, float head, float wheel, Material leg, Material brace, int wheels, Vector3 winch)
    {
        float t = 0.17f;
        Vector3 Leg(int sx, int sz, float y)
        {
            float r = Mathf.Lerp(foot, head, (y - y0) / (y1 - y0));
            return new Vector3(cx + sx * r, y, cz + sz * r * 0.8f);
        }
        var c = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) };
        foreach (var (sx, sz) in c) Beam(root, Leg(sx, sz, y0), Leg(sx, sz, y1), t, leg);
        int fields = wheels + 1;
        for (int i = 0; i < fields; i++)
        {
            float a = Mathf.Lerp(y0 + 1.5f, y1 - 0.1f, i / (float)fields), b = Mathf.Lerp(y0 + 1.5f, y1 - 0.1f, (i + 1f) / fields);
            for (int s = 0; s < 4; s++)
            {
                var (ax, az) = c[s];
                var (bx, bz) = c[(s + 1) % 4];
                Beam(root, Leg(ax, az, a), Leg(bx, bz, a), 0.11f, brace);
                Beam(root, Leg(ax, az, a), Leg(bx, bz, b), 0.075f, brace);
                Beam(root, Leg(bx, bz, a), Leg(ax, az, b), 0.07f, brace);
            }
        }
        Box(root, 2 * head + 0.4f, 0.14f, 1.6f * head + 0.4f, leg, new Vector3(cx, y1 + 0.05f, cz));
        float yw = y1 + 0.22f + wheel * 0.75f;
        for (int w = 0; w < wheels; w++)
        {
            float z = cz + (wheels == 1 ? 0f : (w - 0.5f) * 0.42f);
            Ring(root, wheel - 0.1f, wheel, Brass, new Vector3(cx, yw, z), new Vector3(90, 0, 0), 20);
            for (int s = 0; s < 4; s++) Box(root, 2 * wheel - 0.12f, 0.07f, 0.05f, Brass, new Vector3(cx, yw, z), new Vector3(0, 0, s * 45 + 10 * w));
            Cyl(root, 0.11f, 0.11f, 0.2f, Iron, new Vector3(cx, yw, z), new Vector3(90, 0, 0), 10);
            // The ropes: down the shaft on the right, over to the winding house on the left.
            Beam(root, new Vector3(cx + wheel - 0.05f, yw, z), new Vector3(cx + wheel * 0.5f, y0, z), 0.045f, Rope);
            Beam(root, new Vector3(cx - wheel * 0.7f, yw + wheel * 0.7f, z), winch + new Vector3(0, 0, w * 0.25f), 0.045f, Rope);
        }
        float zf = cz - 0.8f * head - 0.05f, zb = cz + 0.8f * head + 0.05f;
        foreach (float z in new[] { zf, zb }) // the bearings
        {
            Beam(root, new Vector3(cx - head, y1 + 0.1f, z), new Vector3(cx, yw + 0.08f, z), 0.11f, leg);
            Beam(root, new Vector3(cx + head, y1 + 0.1f, z), new Vector3(cx, yw + 0.08f, z), 0.1f, leg);
        }
        Cyl(root, 0.05f, 0.05f, zb - zf + 0.14f, Iron, new Vector3(cx, yw, cz), new Vector3(90, 0, 0), 8);
    }

    /// <summary>Level 2, left: a hut of two storeys, stone below, boards above.</summary>
    static void MineWindingHut(Node3D root, Random rng)
    {
        const float x = -MineSide, w = MineSideW, d = 2.1f, z = -0.87f;
        MineMasonry(root, w, 2.4f, d, x, z, 0.3f, rng);
        Door(Face(root, 0, w, d, 0, x, z), 0, 0, 0.58f, 1.3f, Wood, WoodDark);
        Box(root, w + 0.06f, 2.0f, d + 0.06f, Wood, new Vector3(x, 2.8f, z));
        for (int s = 0; s < 4; s++)
        {
            var f = Face(root, s, w + 0.06f, d + 0.06f, 1.8f, x, z);
            float fw = s % 2 == 0 ? w : d;
            BoardWall(f, fw, 2.0f, Boards, rng, 0.22f);
            Frame(f, fw, 2.0f, 0f, false, 0.16f);
            if (s != 2) Window(f, 0, 1.05f, 0.42f, 0.5f);
        }
        MineGable(root, x, z, w + 0.06f, d + 0.06f, 3.8f, 0.85f, 0.1f, 0.16f, 3, RedTiles, Wood, rng);
        Box(root, 0.34f, 0.5f, 0.5f, WoodDark, new Vector3(-1.62f, 4.2f, -0.35f)); // where the rope comes in
    }

    /// <summary>Level 2, middle: a tiled roof on strong posts over the way into the tunnel.</summary>
    static void MinePorch(Node3D root, Random rng)
    {
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.3f, 0.7f, 0.3f, Stone, new Vector3(s * 1.06f, -0.1f, -1.81f));
            Box(root, 0.2f, 2.5f, 0.2f, WoodDark, new Vector3(s * 1.06f, 1.45f, -1.81f));
            Beam(root, new Vector3(s * 1.04f, 2.1f, -1.81f), new Vector3(s * 0.6f, 2.68f, -1.81f), 0.12f, Wood);
            Box(root, 0.17f, 0.18f, 1.3f, Wood, new Vector3(s * 1.06f, 2.77f, -1.43f));
        }
        Box(root, 2.4f, 0.22f, 0.22f, WoodDark, new Vector3(0, 2.76f, -1.82f));
        MineGable(root, 0, -1.4f, 2.2f, 1.1f, 2.87f, 0.95f, 0.08f, 0.14f, 4, RedTiles, Wood, rng);
        MineTools(root, new Vector3(0, 3.22f, -2.0f), 0.85f);
    }

    /// <summary>Crossed hammer and pick.</summary>
    static void MineTools(Node3D root, Vector3 at, float s)
    {
        Cyl(root, 0.3f * s, 0.3f * s, 0.06f, WoodDark, at, new Vector3(90, 0, 0), 12);
        foreach (float d in new[] { -1f, 1f })
        {
            Box(root, 0.05f * s, 0.56f * s, 0.04f, WoodLight, at + new Vector3(0, 0, -0.045f - 0.01f * d), new Vector3(0, 0, 45 * d));
            Box(root, 0.24f * s, 0.09f * s, 0.05f, Steel, at + new Vector3(-0.18f * d * s, 0.18f * s, -0.055f - 0.012f * d), new Vector3(0, 0, 45 * d));
        }
    }

    /// <summary>Level 3, left: the engine house, a stone tower with a timbered top, a steep roof and the chimney of the winding engine.</summary>
    static void MineWindingTower(Node3D root, Random rng)
    {
        const float x = -MineSide, w = MineSideW, d = 2.3f, z = -0.79f;
        MineMasonry(root, w, 4.2f, d, x, z, 0.42f, rng);
        var front = Face(root, 0, w, d, 0, x, z);
        Door(front, 0, 0, 0.6f, 1.4f, Red, StoneLight, true);
        Window(front, 0, 2.5f, 0.44f, 0.7f);
        Box(root, w + 0.12f, 0.14f, d + 0.12f, StoneLight, new Vector3(x, 3.62f, z));
        Box(root, w + 0.04f, 1.6f, d + 0.04f, Plaster, new Vector3(x, 4.45f, z));
        for (int s = 0; s < 4; s++)
        {
            var f = Face(root, s, w + 0.04f, d + 0.04f, 3.69f, x, z);
            Frame(f, s % 2 == 0 ? w : d, 1.56f, 0.5f, s % 2 == 1);
            if (s != 2) Window(f, 0, 0.92f, 0.44f, 0.6f);
        }
        MineGable(root, x, z, w + 0.04f, d + 0.04f, 5.25f, 1.15f, 0.1f, 0.16f, 4, Slate, Plaster, rng);
        // The chimney of the engine, up out of the rock behind the tower.
        Box(root, 0.6f, 4.6f, 0.6f, Bricks[0], new Vector3(-2.05f, 4.7f, 0.75f));
        for (int s = 0; s < 4; s++) StoneWall(Face(root, s, 0.6f, 0.6f, 2.6f, -2.05f, 0.75f), 0.58f, 4.3f, Bricks, rng, 0.36f, 0.6f);
        Box(root, 0.76f, 0.16f, 0.76f, StoneLight, new Vector3(-2.05f, 7.0f, 0.75f));
        Box(root, 0.4f, 0.1f, 0.4f, Dark, new Vector3(-2.05f, 7.09f, 0.75f));
        Box(root, 0.34f, 0.5f, 0.75f, WoodDark, new Vector3(-1.75f, 5.6f, 0.02f));
    }

    /// <summary>Level 3, middle: a gate of dressed stone with a timbered storey over the rails.</summary>
    static void MineGatehouse(Node3D root, Random rng)
    {
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.36f, 2.95f, 0.62f, StoneLight, new Vector3(s * 1.05f, 0.88f, -1.63f));
            for (int i = 0; i < 6; i++) // blocks of the pier
                Box(root, i % 2 == 0 ? 0.42f : 0.39f, 0.36f, i % 2 == 0 ? 0.68f : 0.65f, i % 2 == 0 ? Stone : StoneLight, new Vector3(s * 1.05f, 0.19f + i * 0.385f, -1.63f));
        }
        Box(root, 2.4f, 0.66f, 0.62f, Joint, new Vector3(0, 2.68f, -1.63f));
        for (int i = -3; i <= 3; i++) // the arch stones over the gate
            Box(root, 0.31f, i == 0 ? 0.74f : 0.56f, i == 0 ? 0.16f : 0.1f, i % 2 == 0 ? StoneLight : Stone, new Vector3(i * 0.335f, 2.66f + (i == 0 ? 0.04f : 0f), -1.96f), new Vector3(0, 0, -i * 5f));
        Box(root, 2.5f, 0.12f, 1.98f, StoneLight, new Vector3(0, 3.05f, -1.03f));
        const float w = 2.36f, d = 1.86f, z = -1.03f, y = 3.11f;
        Box(root, w, 1.55f, d, Plaster, new Vector3(0, y + 0.775f, z));
        for (int s = 0; s < 4; s++)
        {
            var f = Face(root, s, w, d, y, 0, z);
            Frame(f, (s % 2 == 0 ? w : d) - 0.06f, 1.55f, 0.42f, s != 2);
            if (s == 0) foreach (float x in new[] { -0.5f, 0.5f }) Window(f, x, 0.9f, 0.46f, 0.62f, Red);
        }
        MineGable(root, 0, z, w, d, y + 1.55f, 1.2f, 0.03f, 0.18f, 4, Slate, Plaster, rng);
        MineTools(root, new Vector3(0, y + 2.02f, -2.03f), 1.15f);
        Lantern(root, new Vector3(0, 2.13f, -1.63f), 0.9f);
    }

    // ---------------------------------------------------------------- Fokus

    static StandardMaterial3D[] MineOres(VeinKind ore) => ore switch
    {
        VeinKind.Coal => new[] { Coal, C(0.22f, 0.23f, 0.27f), C(0.72f, 0.70f, 0.64f) },
        VeinKind.Iron => new[] { C(0.76f, 0.32f, 0.15f), C(0.88f, 0.55f, 0.20f), C(0.72f, 0.70f, 0.64f) },
        _ => new[] { C(0.72f, 0.70f, 0.64f), Stone, StoneLight },
    };

    static void MineHeap(Node3D root, Vector3 foot, float r, float h, StandardMaterial3D ore, Random rng)
    {
        Frustum(root, r * 0.8f, r * 1.05f, h * 0.5f + 0.1f, ore, foot + new Vector3(0, h * 0.25f - 0.05f, 0), 8);
        Frustum(root, r * 0.28f, r * 0.8f, h * 0.5f, ore, foot + new Vector3(0, h * 0.75f - 0.01f, 0), 8);
        for (int i = 0; i < 6; i++)
        {
            float a = i * 1.05f + R(rng, 0, 0.5f), u = R(rng, 0.35f, 0.75f);
            float s = R(rng, 0.14f, 0.22f);
            Box(root, s, s, s, ore, foot + new Vector3(Mathf.Cos(a) * r * u, h * Mathf.Sqrt(1f - u * u) - 0.02f, Mathf.Sin(a) * r * u), new Vector3(20 * i, 37 * i, 15));
        }
    }

    /// <summary>A round water tank with hoops on a stand in the rock.</summary>
    static void MineTank(Node3D root, float x, float z, float y, float r, float h, Material body, bool lid, float footing)
    {
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sz in new[] { -1f, 1f })
            Box(root, 0.13f, y - footing, 0.13f, WoodDark, new Vector3(x + sx * r * 0.62f, (y + footing) / 2, z + sz * r * 0.62f));
        Box(root, 2 * r, 0.1f, 2 * r, WoodDark, new Vector3(x, y, z));
        Cyl(root, r, r * 1.04f, h, body, new Vector3(x, y + 0.05f + h / 2, z), null, 14);
        foreach (float t in new[] { 0.18f, 0.8f }) Cyl(root, r + 0.035f, r + 0.035f, 0.07f, Iron, new Vector3(x, y + 0.05f + h * t, z), null, 14);
        if (lid) Frustum(root, 0.05f, r + 0.1f, r * 0.8f, Teal[0], new Vector3(x, y + 0.05f + h + r * 0.4f, z), 14);
        else Cyl(root, r - 0.07f, r - 0.07f, 0.04f, Water, new Vector3(x, y + 0.05f + h + 0.005f, z), null, 14);
    }

    /// <summary>Fokus 1: water runs from a tank on the rock through a flume into a washing trough; a heap of washed ore.</summary>
    static void MineWash(Node3D root, VeinKind ore, Random rng)
    {
        var ores = MineOres(ore);
        const float x = 1.62f;
        MineTank(root, 1.78f, 0.45f, 3.85f, 0.52f, 0.85f, Wood, false, 2.0f);
        Vector3 a = new(x, 3.85f, 0.1f), b = new(x, 2.45f, -1.72f);
        Beam(root, a, b, 0.4f, WoodLight, 0.07f);
        var up = new Vector3(0, 0.09f, 0);
        foreach (float s in new[] { -0.2f, 0.2f }) Beam(root, a + up + new Vector3(s, 0, 0), b + up + new Vector3(s, 0, 0), 0.06f, Wood, 0.24f);
        Beam(root, a + up * 0.7f, b + up * 0.7f, 0.34f, Water, 0.05f);
        foreach (float s in new[] { -0.26f, 0.26f }) Box(root, 0.11f, 2.95f, 0.11f, WoodDark, new Vector3(x + s, 1.08f, -1.62f));
        Box(root, 0.62f, 0.1f, 0.12f, WoodDark, new Vector3(x, 2.42f, -1.62f));
        Box(root, 0.3f, 1.95f, 0.06f, Water, new Vector3(x, 1.5f, -1.78f)); // the fall
        Box(root, 0.66f, 1.0f, 0.82f, Wood, new Vector3(x, 0.06f, -1.53f));
        Box(root, 0.5f, 0.04f, 0.66f, Water, new Vector3(x, 0.56f, -1.53f));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.08f, 0.2f, 0.86f, WoodLight, new Vector3(x + s * 0.3f, 0.56f, -1.53f));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.52f, 0.2f, 0.08f, WoodLight, new Vector3(x, 0.56f, -1.53f + s * 0.39f));
        MineHeap(root, new Vector3(2.26f, 0, -1.55f), 0.5f, 0.75f, ores[0], rng);
    }

    /// <summary>Fokus 2 and 3: the sorting house over open bays with heaps by kind; the biggest is of stone, with a bucket lift and a tower.</summary>
    static void MineSorting(Node3D root, VeinKind ore, bool grand, Random rng)
    {
        var ores = MineOres(ore);
        const float x = MineSide, lx = MineSide - 0.26f, w = MineSideW, zf = -1.96f, zb = 0.45f, floor = 1.75f;
        float d = zb - zf, z = (zf + zb) / 2, h = grand ? 2.6f : 1.75f;
        // The back stands on masonry in the rock, the front on posts over the bays.
        MineMasonry(root, w, floor + 0.6f, 1.5f, x, zb - 0.75f, 0.42f, rng);
        foreach (float s in new[] { -1f, 0f, 1f })
        {
            Box(root, grand ? 0.2f : 0.15f, floor + 0.5f, grand ? 0.2f : 0.15f, grand ? StoneLight : WoodDark, new Vector3(x + s * (w / 2 - 0.1f), floor / 2 - 0.25f, zf + 0.12f));
            Box(root, 0.07f, 0.9f, 0.86f, WoodLight, new Vector3(x + s * (w / 2 - 0.1f), 0.2f, -1.48f));
        }
        Box(root, w + 0.1f, 0.16f, d + 0.06f, WoodDark, new Vector3(x, floor, z));
        for (int i = 0; i < 2; i++)
        {
            float hx = x + (i - 0.5f) * 0.48f;
            if (grand && i == 0) continue; // the lift stands in this bay
            MineHeap(root, new Vector3(hx, 0, -1.55f), 0.38f, 0.85f, ores[i], rng);
            MineHeap(root, new Vector3(hx, 0, -1.97f), 0.34f, 0.42f, ores[i], rng);
            Box(root, 0.24f, 0.75f, 0.2f, Iron, new Vector3(hx, floor - 0.3f, -1.5f), new Vector3(-12, 0, 0)); // the chute
        }
        // The house: light boards or, at last, brick between timber.
        Box(root, w, h, d, grand ? Bricks[0] : WoodLight, new Vector3(x, floor + 0.08f + h / 2, z));
        for (int s = 0; s < 4; s++)
        {
            var f = Face(root, s, w, d, floor + 0.08f, x, z);
            float fw = s % 2 == 0 ? w : d;
            if (grand) StoneWall(f, fw - 0.1f, h, Bricks, rng, 0.37f, 0.6f);
            else BoardWall(f, fw, h, new[] { WoodLight, Cut, C(0.70f, 0.54f, 0.34f) }, rng, 0.24f);
            Frame(f, fw - 0.02f, h, grand ? 1.15f : 0f, false, 0.16f);
            if (s == 0 && grand) continue;
            if (s != 2) Window(f, s == 0 ? 0 : 0.35f, grand ? 1.8f : 0.95f, 0.5f, 0.5f);
        }
        float top = floor + 0.08f + h;
        float ridge = MineGable(root, x, z, w, d, top, 0.7f, 0.08f, 0.16f, 3, Teal, grand ? Bricks[0] : WoodLight, rng);
        if (!grand)
        {
            MineTank(root, x, 1.1f, 4.1f, 0.5f, 1.0f, Wood, true, 2.0f);
            return;
        }
        // Its heap at the foot of the lift.
        MineHeap(root, new Vector3(lx + 0.02f, 0, -1.75f), 0.4f, 0.6f, ores[0], rng);
        // The lift: buckets of ore up the front into a head house on the roof.
        float lift = ridge + 0.55f;
        foreach (float s in new[] { -0.17f, 0.17f }) Box(root, 0.07f, lift - 0.3f, 0.09f, Iron, new Vector3(lx + s, (lift + 0.3f) / 2, zf - 0.13f));
        for (float y = 0.6f; y < lift - 0.2f; y += 0.55f)
        {
            Box(root, 0.27f, 0.2f, 0.17f, Copper, new Vector3(lx, y, zf - 0.13f));
            Box(root, 0.2f, 0.09f, 0.12f, ores[0], new Vector3(lx, y + 0.12f, zf - 0.13f), new Vector3(0, 12, 0));
        }
        float ht = ridge - 0.45f, hhx = x - 0.14f;
        Box(root, 0.8f, 1.35f, 1.0f, WoodLight, new Vector3(hhx, ht + 0.675f, zf + 0.44f));
        for (int s = 0; s < 4; s++)
        {
            var f = Face(root, s, 0.8f, 1.0f, ht, hhx, zf + 0.44f);
            Frame(f, s % 2 == 0 ? 0.76f : 0.96f, 1.35f, 0f, false, 0.09f);
            if (s % 2 == 1) Window(f, 0, 0.92f, 0.4f, 0.36f);
        }
        MineGable(root, hhx, zf + 0.44f, 0.8f, 1.0f, ht + 1.35f, 0.5f, 0.1f, 0.16f, 3, Teal, WoodLight, rng);
        MineTank(root, x, 1.1f, 4.6f, 0.56f, 1.35f, Copper, true, 2.0f);
    }
}
