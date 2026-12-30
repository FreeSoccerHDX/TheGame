using System;
using Godot;

namespace Gnomeworks.World;

// 0.48: second round of new looks: the wooden houses, the longhouse, the workshops' halls, the stable, the watchtower and the
// wooden gate. The workshop functions build the hall only; the machines, fires and lights stay in their own model classes.
static partial class Look48
{
    // ---------------------------------------------------------------- shared parts

    /// <summary>A wall of thickness <paramref name="t"/> behind a face (−z = outside).</summary>
    static void Slab(Node3D face, float w, float h, float t, Material m) => Box(face, w, h, t, m, new Vector3(0, h / 2, t / 2));

    /// <summary>A roof along X over a hall: eaves at (zf, ye) and (zb, ye), ridge at (zt, yt); solid gables, shingles, barge boards, ridge beam.</summary>
    static void HallRoof(Node3D root, float cx, float w, float over, float zf, float zt, float zb, float ye, float yt, int rowsF, int rowsB, float seg, float thick,
        StandardMaterial3D[] tones, Material gable, Material trim, Random rng)
    {
        Add(root, new PrismMesh { Size = new Vector3(zb - zf, yt - ye, w), LeftToRight = (zb - zt) / (zb - zf) }, gable, new Vector3(cx, (ye + yt) / 2, (zf + zb) / 2), new Vector3(0, 90, 0));
        HalfRoof(root, cx, w + 2 * over, zf, ye, zt, yt, rowsF, seg, thick, tones, trim, rng);
        HalfRoof(root, cx, w + 2 * over, zb, ye, zt, yt, rowsB, seg, thick, tones, trim, rng);
        Box(root, w + 2 * over + 0.14f, 0.12f, 0.15f, trim, new Vector3(cx, yt + thick * 0.9f, zt));
    }

    /// <summary>One side of a roof with its barge boards.</summary>
    static void HalfRoof(Node3D root, float cx, float width, float ze, float ye, float zt, float yt, int rows, float seg, float thick, StandardMaterial3D[] tones, Material trim, Random rng)
    {
        Shakes(root, new Vector3(cx, ye, ze), new Vector3(cx, yt, zt), width, rows, seg, thick, tones, rng);
        foreach (float s in new[] { -1f, 1f })
        {
            float x = cx + s * (width / 2 + 0.025f + (ze < zt ? 0.01f : 0f));
            Beam(root, new Vector3(x, ye + 0.02f, ze), new Vector3(x, yt + 0.02f, zt), 0.08f, trim, 0.06f);
        }
    }

    /// <summary>Walls of round logs crossing at the corners, cut ends lighter.</summary>
    static void LogWalls(Node3D root, float w, float d, float y, float h, int rows, float over, Random rng)
    {
        float r = h / rows * 0.52f, step = h / rows;
        Box(root, w - r, h, d - r, WoodDark, new Vector3(0, y + h / 2, 0));
        for (int i = 0; i < rows; i++)
        foreach (float s in new[] { -1f, 1f })
        {
            var a = new Vector3(0, y + step * (i + 0.5f), s * d / 2);
            Cyl(root, r, r, w + over, Pick(rng, Bark), a, new Vector3(0, 0, 90), 8);
            Cyl(root, r * 0.78f, r * 0.78f, w + over + 0.03f, Cut, a, new Vector3(0, 0, 90), 8);
            if (i == rows - 1) continue;
            var b = new Vector3(s * w / 2, y + step * (i + 1f), 0);
            Cyl(root, r, r, d + over, Pick(rng, Bark), b, new Vector3(90, 0, 0), 8);
            Cyl(root, r * 0.78f, r * 0.78f, d + over + 0.03f, Cut, b, new Vector3(90, 0, 0), 8);
        }
    }

    /// <summary>A box of flowers under a window.</summary>
    static void FlowerBox(Node3D face, float x, float y, float w, Material flower)
    {
        Box(face, w, 0.13f, 0.17f, Wood, new Vector3(x, y, -0.15f));
        int n = Mathf.RoundToInt(w / 0.13f);
        for (int i = 0; i < n; i++)
        {
            float at = x - w / 2 + (i + 0.5f) * w / n;
            Ball(face, 0.075f, i % 2 == 0 ? Leaf : LeafLight, new Vector3(at, y + 0.08f, -0.15f), null, 6);
            Ball(face, 0.04f, i % 3 == 2 ? Cream : flower, new Vector3(at, y + 0.15f, -0.17f - i % 2 * 0.03f), null, 5);
        }
    }

    /// <summary>A round shield with a boss on a wall face.</summary>
    static void RoundShield(Node3D face, float x, float y, float r, Material field, float z = -0.1f)
    {
        Cyl(face, r, r, 0.05f, field, new Vector3(x, y, z), new Vector3(90, 0, 0), 14);
        Box(face, r * 0.35f, r * 0.35f, 0.13f, WoodDark, new Vector3(x, y, z + 0.075f)); // 0.52.1: held by the wall
        Box(face, r * 0.4f, r * 1.8f, 0.02f, Cream, new Vector3(x, y, z - 0.024f));
        Ring(face, r * 0.88f, r * 1.1f, Iron, new Vector3(x, y, z - 0.012f), new Vector3(90, 0, 0), 14);
        Ball(face, r * 0.28f, Brass, new Vector3(x, y, z - 0.035f), null, 7);
    }

    /// <summary>A little gable roof standing out of a wall or roof towards the front (its ridge along Z).</summary>
    static void FrontGable(Node3D root, float x, float z, float depth, float width, float top, float rise, int rows, float seg, StandardMaterial3D[] tones, Material gable, Material trim, Random rng) =>
        Gable(Group(root, new Vector3(x, 0, z), 90), depth, width, top, rise, 0.06f, 0.12f, rows, seg, 0.05f, tones, gable, trim, rng);

    // ---------------------------------------------------------------- houses (4 × 4)

    /// <summary>Level 1: a log cabin under a deep thatched roof.</summary>
    public static Node3D Hut()
    {
        var root = new Node3D();
        var rng = Start(510);
        const float w = 2.8f, d = 2.5f, y = 0.14f, h = 1.72f;
        Box(root, 3.5f, 0.07f, 3.4f, Soil, new Vector3(0, 0.035f, 0));
        for (int i = 0; i < 22; i++) // field stones around the foot
        {
            float t = i / 22f * 4f, u = (t % 1f - 0.5f) * 2f;
            int side = (int)t;
            var at = side switch { 0 => new Vector3(u * 1.5f, 0.1f, -1.33f), 1 => new Vector3(1.48f, 0.1f, u * 1.35f), 2 => new Vector3(-u * 1.5f, 0.1f, 1.33f), _ => new Vector3(-1.48f, 0.1f, -u * 1.35f) };
            if (side == 0 && Mathf.Abs(at.X) < 0.6f) continue;
            Ball(root, R(rng, 0.13f, 0.18f), Pick(rng, Masonry), at, new Vector3(1.2f, 0.85f, 1f), 6);
        }
        LogWalls(root, w, d, y, h, 7, 0.34f, rng);
        Gable(root, w, d, y + h, 1.42f, 0.3f, 0.34f, 6, 0.42f, 0.09f, Thatch, Boards[2], WoodDark, rng, 0.3f);
        var front = Group(root, new Vector3(0, y, -d / 2 - 0.12f));
        Door(front, 0, 0, 0.8f, 1.45f, C(0.42f, 0.55f, 0.26f), WoodLight);
        Box(root, 1.0f, 0.1f, 0.34f, StoneLight, new Vector3(0, 0.08f, -1.6f));
        Window(Group(root, new Vector3(w / 2 + 0.12f, y, 0), -90), 0, 1.0f, 0.42f, 0.42f, C(0.42f, 0.55f, 0.26f));
        Window(Group(root, new Vector3(-w / 2 - 0.12f, y, 0), 90), 0, 1.0f, 0.42f, 0.42f, C(0.42f, 0.55f, 0.26f));
        // Smoke vent with its own little lid.
        float ridge = y + h + 1.42f;
        Box(root, 0.42f, 0.3f, 0.36f, WoodDark, new Vector3(0.55f, ridge + 0.08f, 0));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.56f, 0.05f, 0.36f, Boards[0], new Vector3(0.55f, ridge + 0.3f, s * 0.14f), new Vector3(s * 28, 0, 0));
        // Chopping block with an axe, a water barrel, firewood, herbs by the door.
        Cyl(root, 0.19f, 0.21f, 0.36f, Bark[0], new Vector3(-1.15f, 0.24f, -1.58f), null, 9);
        Cyl(root, 0.16f, 0.16f, 0.37f, Cut, new Vector3(-1.15f, 0.25f, -1.58f), null, 9);
        Box(root, 0.04f, 0.14f, 0.2f, Steel, new Vector3(-1.15f, 0.5f, -1.58f), new Vector3(-14, 30, 0));
        Beam(root, new Vector3(-1.13f, 0.56f, -1.54f), new Vector3(-0.98f, 0.64f, -1.24f), 0.045f, WoodLight);
        Barrel(root, new Vector3(1.15f, 0.07f, -1.56f), 0.2f, 0.52f, Water);
        Logs(root, new Vector3(-1.62f, 0.06f, 0.55f), 0, 2, 0.09f, 0.8f, rng);
        Plant(root, new Vector3(0.68f, 0.07f, -1.55f), 0.14f, Red, rng);
        Lantern(root, new Vector3(-0.62f, 1.35f, -1.45f), 1.2f);
        return root;
    }

    /// <summary>Level 2: a timber-framed cottage with a porch, flower boxes and a thatched roof.</summary>
    public static Node3D Cottage()
    {
        var root = new Node3D();
        var rng = Start(511);
        const float w = 3.2f, d = 2.95f, y = 0.3f, h = 2.0f;
        StoneBody(root, 3.6f, y, 3.4f, 0f, Masonry, rng, 0, 0, 0.15f);
        Box(root, w, h, d, Plaster, new Vector3(0, y + h / 2, 0));
        var green = C(0.32f, 0.50f, 0.30f);
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y);
            StoneWall(Group(face, new Vector3(0, 0, -0.015f)), len - 0.1f, 0.4f, Masonry, rng, 0.2f, 1f);
            Frame(face, len, h, 0.5f, true, 0.14f);
            if (s == 0)
            {
                Window(face, 0.85f, 1.2f, 0.52f, 0.56f, green);
                FlowerBox(face, 0.85f, 0.74f, 0.72f, Red);
            }
            else
                foreach (float x in new[] { -0.62f, 0.62f }) Window(face, x, 1.2f, 0.46f, 0.52f, s == 2 ? null : green);
        }
        Gable(root, w, d, y + h, 1.62f, 0.25f, 0.28f, 7, 0.42f, 0.09f, Thatch, Plaster, WoodDark, rng);
        foreach (int s in new[] { 1, 3 }) // timber and a loft window in the gables
        {
            var gable = Face(root, s, w, d, y + h);
            Box(gable, 0.12f, 1.4f, 0.1f, WoodDark, new Vector3(0, 0.7f, 0.012f));
            Box(gable, 1.5f, 0.11f, 0.12f, WoodDark, new Vector3(0, 0.72f, 0.02f));
            RoundWindow(gable, 0, 0.42f, 0.15f, WoodLight);
        }
        // Door under a little porch roof on two posts.
        var front = Face(root, 0, w, d, y);
        Door(front, -0.6f, 0, 0.78f, 1.5f, green, WoodDark);
        FrontGable(root, -0.6f, -1.42f, 1.05f, 1.2f, y + 1.66f, 0.5f, 3, 0.3f, Thatch, Boards[0], WoodDark, rng);
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(-0.6f + s * 0.55f, y + 1.2f, -1.52f), new Vector3(-0.6f + s * 0.55f, y + 1.68f, -1.88f), 0.07f, WoodDark);
        for (int i = 0; i < 2; i++) Box(root, 1.0f + i * 0.2f, 0.14f, 0.2f, i == 0 ? StoneLight : Stone, new Vector3(-0.6f, 0.21f - i * 0.14f, -1.74f - i * 0.14f));
        Lantern(root, new Vector3(-0.02f, y + 1.3f, -1.62f), 1.2f);
        Chimney(root, new Vector3(1.0f, y + h + 0.5f, 0.7f), 0.42f, 1.65f, Masonry, rng);
        Logs(root, new Vector3(-1.86f, 0.02f, 0.5f), 0, 3, 0.09f, 0.9f, rng);
        Barrel(root, new Vector3(1.62f, 0.3f, -1.52f), 0.14f, 0.4f, Water);
        foreach (float x in new[] { 0.3f, 1.25f }) Plant(root, new Vector3(x, 0.02f, -1.84f), 0.15f, x < 1 ? Gold : Red, rng);
        return root;
    }

    /// <summary>Level 3: stone below, a jettied timber floor above, a tiled roof with a dormer.</summary>
    public static Node3D Townhouse()
    {
        var root = new Node3D();
        var rng = Start(512);
        const float w = 3.2f, d = 2.95f, y = 0.28f, h1 = 1.9f, h2 = 1.45f, uw = w + 0.3f, ud = d + 0.3f, y2 = y + h1;
        StoneBody(root, 3.7f, y, 3.5f, 0f, Masonry, rng, 0, 0, 0.14f);
        StoneBody(root, w, h1, d, y, new[] { StoneLight, C(0.72f, 0.70f, 0.66f), C(0.65f, 0.64f, 0.61f), C(0.75f, 0.72f, 0.66f) }, rng, 0, 0, 0.24f);
        Box(root, uw, h2, ud, Plaster, new Vector3(0, y2 + h2 / 2, 0));
        var red = C(0.62f, 0.24f, 0.18f);
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? uw : ud;
            var up = Face(root, s, uw, ud, y2);
            Frame(up, len, h2, 0.34f, true, 0.13f);
            int beams = Mathf.RoundToInt(len / 0.45f);
            for (int i = 0; i < beams; i++) Box(up, 0.11f, 0.11f, 0.26f, Wood, new Vector3(-len / 2 + (i + 0.5f) * len / beams, -0.06f, 0.05f));
            foreach (float x in new[] { -0.78f, 0.78f }) Window(up, x, 0.86f, 0.42f, 0.52f, red);
            var low = Face(root, s, w, d, y);
            foreach (float x in s == 0 ? new[] { -1.05f, 1.05f } : new[] { -0.6f, 0.6f }) Window(low, x, 1.08f, 0.42f, 0.52f);
            if (s != 0) continue;
            Window(up, 0, 0.86f, 0.4f, 0.52f);
            FlowerBox(up, 0, 0.42f, 0.62f, Gold);
        }
        var front = Face(root, 0, w, d, y);
        Door(front, 0, 0, 0.82f, 1.35f, red, StoneLight, true);
        foreach (float s in new[] { -1f, 1f }) Lantern(root, new Vector3(s * 0.62f, y + 1.35f, -1.62f), 1.2f);
        for (int i = 0; i < 2; i++) Box(root, 1.2f + i * 0.2f, 0.13f, 0.17f, i == 0 ? StoneLight : Stone, new Vector3(0, 0.2f - i * 0.13f, -1.79f - i * 0.12f));
        const float eave = y2 + h2;
        Gable(root, uw, ud, eave, 1.5f, 0.15f, 0.16f, 7, 0.32f, 0.055f, RedTiles, Plaster, WoodDark, rng);
        foreach (int s in new[] { 1, 3 })
        {
            var gable = Face(root, s, uw, ud, eave);
            Box(gable, 0.12f, 1.3f, 0.1f, WoodDark, new Vector3(0, 0.65f, 0.012f));
            Box(gable, 1.5f, 0.11f, 0.12f, WoodDark, new Vector3(0, 0.66f, 0.02f));
            foreach (float x in new[] { -0.3f, 0.3f }) Window(gable, x, 0.36f, 0.22f, 0.3f, null, false);
        }
        // Dormer in the middle of the front roof.
        Box(root, 0.92f, 0.86f, 1.1f, Plaster, new Vector3(0, eave + 0.38f, -1.02f));
        var dormer = Group(root, new Vector3(0, eave - 0.05f, -1.57f));
        Frame(dormer, 0.92f, 0.86f, 0, false, 0.1f);
        Window(dormer, 0, 0.46f, 0.42f, 0.42f);
        FrontGable(root, 0, -1.05f, 1.1f, 0.92f, eave + 0.81f, 0.42f, 3, 0.28f, RedTiles, Plaster, WoodDark, rng);
        Chimney(root, new Vector3(1.15f, eave + 0.45f, 0.65f), 0.4f, 1.6f, Bricks, rng);
        Chimney(root, new Vector3(-1.2f, eave + 0.45f, 0.65f), 0.34f, 1.45f, Bricks, rng);
        foreach (float x in new[] { -1.35f, 1.35f }) Plant(root, new Vector3(x, 0.26f, -1.62f), 0.16f, x < 0 ? Red : Cream, rng);
        return root;
    }

    /// <summary>The longhouse (8 × 5): a chieftain's hall with a deep thatched roof, dragon heads, shields and a carved porch.
    /// 0.52.1 levels: 1 = shingles, dormers, a high stone socket and a chimney; 2 = walls of squared stone, slate, gilded dragons, a turret.</summary>
    public static Node3D Longhouse(int tier = 0)
    {
        var root = new Node3D();
        var rng = Start(513 + (tier > 0 ? 170 + tier : 0));
        var roof = tier switch { 0 => Thatch, 1 => Bark, _ => Slate };
        var trimWood = tier >= 2 ? Gold : WoodLight;
        const float w = 7.1f, d = 3.7f, y = 0.22f, h = 1.85f;
        StoneBody(root, 7.6f, y, 4.3f, 0f, Masonry, rng, 0, 0, 0.22f);
        Box(root, w - 0.02f, h, d - 0.02f, Boards[2], new Vector3(0, y + h / 2, 0));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y);
            if (tier < 2) BoardWall(face, len, h, Boards, rng, 0.24f);
            else StoneWall(face, len, h, Ashlars, rng, 0.26f, 1f);
            StoneWall(Group(face, new Vector3(0, 0, -0.05f)), len, tier == 1 ? 0.62f : 0.36f, Masonry, rng, 0.18f, 1f);
            Box(face, len + 0.1f, 0.15f, 0.18f, WoodDark, new Vector3(0, h - 0.08f, -0.03f - s % 2 * 0.01f));
            int posts = s % 2 == 0 ? 8 : 4;
            for (int i = 0; i <= posts; i++)
                if (s % 2 == 0 || i > 0 && i < posts) Box(face, 0.18f, h, 0.2f, WoodDark, new Vector3(-len / 2 + i * len / posts, h / 2, -0.05f));
            if (s == 0)
            {
                foreach (float x in new[] { -2.22f, 2.22f }) Window(Group(face, new Vector3(0, 0, -0.05f)), x, 1.05f, 0.46f, 0.46f);
                foreach (var (x, m) in new[] { (-3.1f, Red), (-1.33f, Gold), (1.33f, Gold), (3.1f, Red) }) RoundShield(face, x, 1.05f, 0.27f, m, -0.13f);
            }
            else if (s == 2)
                foreach (float x in new[] { -2.22f, -0.44f, 1.33f }) Window(Group(face, new Vector3(0, 0, -0.05f)), x, 1.05f, 0.46f, 0.46f);
            else
                foreach (float x in new[] { -0.46f, 0.46f }) Window(Group(face, new Vector3(0, 0, -0.05f)), x, 1.05f, 0.4f, 0.46f);
        }
        float ridge = Gable(root, w, d, y + h, 1.95f, 0.32f, 0.34f, 8, tier == 0 ? 0.52f : 0.4f, tier == 0 ? 0.1f : 0.07f, roof, tier >= 2 ? Ashlars[2] : Boards[0], WoodLight, rng);
        foreach (float s in new[] { -1f, 1f }) // dragon heads at the ends of the ridge
        {
            var head = Group(root, new Vector3(s * (w / 2 + 0.2f), ridge + 0.1f, 0), s > 0 ? 0 : 180);
            Beam(head, new Vector3(-0.1f, 0, 0), new Vector3(0.24f, 0.52f, 0), 0.17f, trimWood);
            Box(head, 0.4f, 0.17f, 0.18f, trimWood, new Vector3(0.36f, 0.56f, 0), new Vector3(0, 0, -12));
            Box(head, 0.3f, 0.06f, 0.13f, Red, new Vector3(0.39f, 0.45f, 0), new Vector3(0, 0, -26));
            foreach (float z in new[] { -1f, 1f })
            {
                Ball(head, 0.035f, Gold, new Vector3(0.36f, 0.62f, z * 0.09f), null, 5);
                Beam(head, new Vector3(0.24f, 0.62f, z * 0.06f), new Vector3(0.04f, 0.82f, z * 0.1f), 0.05f, WoodDark);
            }
            var gable = Face(root, s > 0 ? 1 : 3, w, d, y + h);
            Box(gable, 0.15f, 1.75f, 0.12f, WoodDark, new Vector3(0, 0.87f, 0.01f));
            Box(gable, 1.95f, 0.13f, 0.14f, WoodDark, new Vector3(0, 0.82f, 0.02f));
            RoundShield(gable, 0, 0.82f, 0.32f, Red, -0.09f);
        }
        // Porch on carved posts.
        var front = Face(root, 0, w, d, y);
        Door(Group(front, new Vector3(0, 0, -0.03f)), 0, 0, 1.05f, 1.42f, WoodDark, WoodLight);
        FrontGable(root, 0, -2.0f, 0.95f, 1.75f, y + h - 0.12f, 0.62f, 4, 0.36f, roof, Boards[1], WoodLight, rng);
        foreach (float s in new[] { -1f, 1f })
        {
            Cyl(root, 0.1f, 0.11f, h, WoodLight, new Vector3(s * 0.84f, h / 2, -2.38f), null, 8);
            foreach (float at in new[] { 0.35f, 0.95f, 1.5f }) Cyl(root, 0.13f, 0.13f, 0.09f, at < 0.9f ? Red : Gold, new Vector3(s * 0.84f, at, -2.38f), null, 8);
            Lantern(root, new Vector3(s * 0.67f, y + 1.3f, -2.4f), 1.3f);
        }
        Box(root, 1.5f, 0.12f, 0.32f, StoneLight, new Vector3(0, 0.12f, -2.28f));
        RoundShield(Group(root, new Vector3(0, y + h + 0.12f, -2.5f)), 0, 0, 0.17f, Red, -0.05f);
        // Smoke vents with lids, barrels, firewood and a bench.
        foreach (float x in tier == 0 ? new[] { -1.9f, 1.9f } : new float[0])
        {
            Box(root, 0.6f, 0.34f, 0.42f, WoodDark, new Vector3(x, ridge + 0.1f, 0));
            foreach (float s in new[] { -1f, 1f }) Box(root, 0.78f, 0.06f, 0.42f, Boards[0], new Vector3(x, ridge + 0.35f, s * 0.165f), new Vector3(s * 28, 0, 0));
        }
        Barrel(root, new Vector3(1.5f, 0.2f, -2.05f), 0.17f, 0.46f);
        Barrel(root, new Vector3(1.88f, 0.2f, -2.02f), 0.15f, 0.4f, Water);
        Box(root, 1.0f, 0.06f, 0.24f, WoodLight, new Vector3(-1.9f, 0.55f, -2.05f));
        foreach (float x in new[] { -2.3f, -1.5f }) Box(root, 0.07f, 0.32f, 0.2f, WoodDark, new Vector3(x, 0.37f, -2.05f));
        Logs(root, new Vector3(3.92f, 0.02f, 0.9f), 0, 2, 0.1f, 1.1f, rng);
        if (tier == 0) return root;
        var measure = new Roof(0, 0, w, y + h, 1.95f, d + 0.16f);
        foreach (float x in new[] { -2.23f, 2.23f }) Dormer(root, measure, x, 0.95f, roof, rng);
        foreach (float x in tier == 1 ? new[] { 1.3f } : new[] { -2.6f, 2.6f }) Chimney(root, new Vector3(x, measure.Y(0.75f) - 0.2f, 0.75f), 0.5f, 1.5f, Masonry, rng);
        if (tier == 1) return root;
        foreach (float x in new[] { -2.2f, 0f, 2.2f }) Dormer(root, measure, x, 0.95f, roof, rng, true);
        Cupola(root, new Vector3(0, ridge, 0), 1.35f, CopperTiles, Ashlars[1], LampGlass);
        foreach (float x in new[] { -1.78f, 1.78f }) WallBanner(Group(root, new Vector3(0, 0, -d / 2 - 0.1f)), x, y + h - 0.12f, 0.36f, 1.0f, Red);
        return root;
    }

    // ---------------------------------------------------------------- halls of the workshops

    /// <summary>The sawmill's open hall (3 × 3); SawmillModels adds the bench, blade, logs and planks.</summary>
    public static Node3D SawHall()
    {
        var root = new Node3D();
        var rng = Start(514);
        const float half = 1.33f, foot = 0.16f, top = 2.16f;
        StoneBody(root, 2.9f, foot, 2.9f, 0f, Masonry, rng, 0, 0, 0.16f, false);
        for (int i = 0; i < 8; i++) Box(root, 2.76f, 0.05f, 0.33f, Pick(rng, Boards), new Vector3(0, 0.185f, -1.21f + i * 0.345f));
        foreach (float x in new[] { -half, 0f, half })
        foreach (float z in new[] { -half, half })
        {
            Box(root, 0.16f, top - foot, 0.16f, WoodDark, new Vector3(x, (top + foot) / 2, z));
            Box(root, 0.26f, 0.12f, 0.26f, StoneLight, new Vector3(x, 0.22f, z));
            foreach (float s in new[] { -1f, 1f })
                if (Mathf.Abs(x + s) < half + 0.1f) Beam(root, new Vector3(x + s * 0.04f, 1.62f, z), new Vector3(x + s * 0.46f, 2.08f, z), 0.09f, Wood);
        }
        foreach (float x in new[] { -half, half })
        {
            foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(x, 1.62f, s * 1.28f), new Vector3(x, 2.08f, s * 0.86f), 0.09f, Wood);
            Box(root, 0.18f, 0.16f, 2.84f, WoodDark, new Vector3(x, top + 0.0f, 0));
        }
        foreach (float z in new[] { -half, half }) Box(root, 2.86f, 0.17f, 0.19f, WoodDark, new Vector3(0, top + 0.012f, z));
        // Back wall of lying boards with gaps, tools hanging on its inside.
        for (int i = 0; i < 6; i++) Box(root, 2.7f, 0.22f, 0.05f, Pick(rng, Boards), new Vector3(0, 0.36f + i * 0.26f, half + 0.02f + i % 2 * 0.012f));
        Gable(root, 2.76f, 2.7f, top + 0.09f, 0.95f, 0.22f, 0.2f, 6, 0.32f, 0.055f, Bark, Boards[0], WoodLight, rng, 0.14f);
        // The sign: a great saw blade on the front beam.
        var sign = Group(root, new Vector3(0, top - 0.34f, -1.5f));
        Cyl(sign, 0.27f, 0.27f, 0.03f, Steel, Vector3.Zero, new Vector3(90, 0, 0), 20);
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            Box(sign, 0.075f, 0.075f, 0.024f, Steel, new Vector3(Mathf.Cos(a) * 0.265f, Mathf.Sin(a) * 0.265f, 0), new Vector3(0, 0, Mathf.RadToDeg(a) + 28));
        }
        Cyl(sign, 0.08f, 0.08f, 0.06f, Brass, Vector3.Zero, new Vector3(90, 0, 0), 10);
        Lantern(root, new Vector3(-0.95f, 1.86f, -1.34f), 1.2f);
        // Hoist with rope and hook at the log side.
        Beam(root, new Vector3(1.2f, 2.3f, 0.2f), new Vector3(1.78f, 2.3f, 0.2f), 0.1f, WoodDark);
        Cyl(root, 0.014f, 0.014f, 0.8f, Rope, new Vector3(1.7f, 1.86f, 0.2f), null, 5);
        Ring(root, 0.035f, 0.065f, Iron, new Vector3(1.7f, 1.42f, 0.2f), new Vector3(90, 0, 0), 8);
        Ball(root, 0.3f, Cut, new Vector3(-0.72f, 0.16f, 0.85f), new Vector3(1.2f, 0.7f, 1f), 9); // saw dust
        return root;
    }

    /// <summary>The smelter's stone hall (5 × 5) with a bricked shaft furnace at the back right; SmeltModels adds door, fire, smoke and goods.</summary>
    public static Node3D SmelterHall()
    {
        var root = new Node3D();
        var rng = Start(515);
        const float h = 2.3f, y = 0.1f, t = 0.24f, x0 = 2.2f, zf = -1.86f, zb = 2.1f;
        Box(root, 4.8f, y, 4.6f, StoneDark, new Vector3(0, y / 2, 0.1f));
        void Wall(Vector3 at, float yaw, float w, bool full = true)
        {
            var face = Group(root, at, yaw);
            Slab(face, w, h, t, Joint);
            StoneWall(face, w, h, Masonry, rng, 0.23f, full ? 0.8f : 0.6f);
        }
        Wall(new Vector3(-1.43f, y, zf), 0, 1.54f);
        Wall(new Vector3(1.43f, y, zf), 0, 1.54f);
        var over = Group(root, new Vector3(0, y + 1.85f, zf));
        Slab(over, 1.32f, h - 1.85f, t, Joint);
        StoneWall(over, 1.32f, h - 1.85f, Masonry, rng, 0.22f, 1f);
        Wall(new Vector3(-x0, y, 0.12f), 90, 3.94f);
        Wall(new Vector3(x0, y, -0.8f), -90, 2.1f);
        Wall(new Vector3(-0.95f, y, zb), 180, 2.5f);
        foreach (float x in new[] { -x0, x0 })
            for (int i = 0; i < 7; i++)
                Box(root, i % 2 == 0 ? 0.46f : 0.32f, 0.3f, i % 2 == 0 ? 0.32f : 0.46f, StoneLight, new Vector3(x - Mathf.Sign(x) * (i % 2 == 0 ? 0.17f : 0.1f), y + 0.165f + i * 0.328f, zf + (i % 2 == 0 ? 0.1f : 0.17f)));
        // Glowing windows with iron bars left and right of the door and on the side.
        foreach (var face in new[] { Group(root, new Vector3(-1.42f, y, zf)), Group(root, new Vector3(1.42f, y, zf)), Group(root, new Vector3(-x0, y, -0.6f), 90), Group(root, new Vector3(-x0, y, 0.8f), 90) })
        {
            Window(face, 0, 1.3f, 0.46f, 0.5f);
            foreach (float x in new[] { -0.13f, 0.13f }) Box(face, 0.03f, 0.5f, 0.03f, Iron, new Vector3(x, 1.3f, -0.1f));
        }
        // Slate roof: the front over the whole hall, the back leaves out the furnace.
        const float ye = y + h - 0.02f, yt = 3.62f, zt = 0.1f, ef = -2.14f, eb = 2.36f;
        Add(root, new PrismMesh { Size = new Vector3(eb - ef, yt - ye, 2.9f), LeftToRight = (eb - zt) / (eb - ef) }, Boards[2], new Vector3(-0.83f, (ye + yt) / 2, (ef + eb) / 2), new Vector3(0, 90, 0));
        Add(root, new PrismMesh { Size = new Vector3(zt - ef, yt - ye, 1.6f), LeftToRight = 0f }, Boards[2], new Vector3(1.42f, (ye + yt) / 2, (ef + zt) / 2), new Vector3(0, 90, 0));
        HalfRoof(root, 0, 4.72f, ef, ye, zt, yt, 7, 0.36f, 0.06f, Slate, WoodDark, rng);
        HalfRoof(root, -0.89f, 2.94f, eb, ye, zt, yt, 7, 0.36f, 0.06f, Slate, WoodDark, rng);
        Box(root, 4.86f, 0.14f, 0.2f, WoodDark, new Vector3(0, yt + 0.06f, zt));
        // Furnace: stone foot, brick courses with iron bands, a collar on top.
        var f = new Vector3(1.35f, 0, 1.2f);
        StoneBody(root, 1.9f, 1.25f, 1.9f, 0.05f, Masonry, rng, f.X, f.Z, 0.25f);
        const int courses = 15, sides = 12;
        for (int c = 0; c < courses; c++)
        {
            float cy = 1.42f + c * 0.22f, r = Mathf.Lerp(0.92f, 0.6f, c / (courses - 1f));
            Cyl(root, r - 0.05f, r - 0.03f, 0.225f, C(0.47f, 0.27f, 0.20f), f + new Vector3(0, cy, 0), null, sides);
            _detail = true;
            for (int i = 0; i < sides; i++)
            {
                float a = Mathf.Tau * (i + c % 2 * 0.5f) / sides;
                Box(root, r * 0.505f, 0.195f, 0.14f, Pick(rng, Bricks), f + new Vector3(Mathf.Sin(a) * (r - 0.06f), cy, Mathf.Cos(a) * (r - 0.06f)), new Vector3(0, Mathf.RadToDeg(a), 0));
            }
            _detail = false;
        }
        foreach (float by in new[] { 2.2f, 3.2f, 4.2f })
        {
            float r = Mathf.Lerp(0.92f, 0.6f, (by - 1.42f) / 3.08f) + 0.035f;
            Cyl(root, r, r + 0.01f, 0.09f, Iron, f + new Vector3(0, by, 0), null, 20);
        }
        Cyl(root, 0.76f, 0.64f, 0.16f, StoneDark, f + new Vector3(0, 4.7f, 0), null, 12);
        Cyl(root, 0.7f, 0.7f, 0.14f, Iron, f + new Vector3(0, 4.84f, 0), null, 12);
        Cyl(root, 0.5f, 0.5f, 0.02f, Dark, f + new Vector3(0, 4.92f, 0), null, 12);
        // Arch of the tapping mouth on the right side.
        var mouth = Group(root, new Vector3(2.3f, 0.12f, 1.2f), -90);
        foreach (float s in new[] { -1f, 1f }) Box(mouth, 0.2f, 0.62f, 0.2f, StoneLight, new Vector3(s * 0.46f, 0.31f, 0));
        for (int i = 0; i < 5; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 5;
            Box(mouth, 0.2f, 0.27f, 0.21f + i % 2 * 0.02f, i == 2 ? StoneLight : Masonry[i % 3], new Vector3(Mathf.Cos(a) * 0.46f, 0.64f + Mathf.Sin(a) * 0.3f, 0), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        Box(mouth, 0.76f, 0.86f, 0.06f, Dark, new Vector3(0, 0.43f, 0.03f));
        Lantern(root, new Vector3(0.86f, 1.75f, -2.0f), 1.4f);
        return root;
    }

    /// <summary>The weaving mill's house and porch (4 × 4); CraftModels45 adds the door, the loom and the cloth.</summary>
    public static Node3D WeavingHall()
    {
        var root = new Node3D();
        var rng = Start(516);
        const float h = 2.1f, y = 0.1f, t = 0.14f, x0 = 1.74f, zf = -0.37f, zb = 1.77f;
        StoneBody(root, 3.8f, y, 3.7f, 0f, Masonry, rng, 0, 0.05f, 0.1f, false);
        for (int i = 0; i < 11; i++) Box(root, 0.31f, 0.03f, 1.28f, Pick(rng, Boards), new Vector3(-1.65f + i * 0.33f, y + 0.005f, -1.08f)); // porch floor
        var blue = C(0.26f, 0.42f, 0.58f);
        void Wall(Vector3 at, float yaw, float w, bool frame)
        {
            var face = Group(root, at, yaw);
            Slab(face, w, h, t, Plaster);
            StoneWall(Group(face, new Vector3(0, 0, -0.015f)), w - 0.08f, 0.38f, Masonry, rng, 0.19f, 1f);
            if (frame) Frame(face, w, h, 0.48f, true, 0.12f);
        }
        Wall(new Vector3(-1.13f, y, zf), 0, 1.22f, false);
        Wall(new Vector3(1.13f, y, zf), 0, 1.22f, false);
        Box(root, 1.06f, 0.3f, t, Plaster, new Vector3(0, y + h - 0.15f, zf + t / 2));
        Wall(new Vector3(-x0, y, 0.7f), 90, 2.14f, true);
        Wall(new Vector3(x0, y, 0.7f), -90, 2.14f, true);
        Wall(new Vector3(0, y, zb), 180, 3.48f, true);
        foreach (float s in new[] { -1f, 1f }) Window(Group(root, new Vector3(s * x0, y, 0.7f), -90 * s), 0, 1.2f, 0.5f, 0.55f, blue);
        foreach (float x in new[] { -0.8f, 0.8f }) Window(Group(root, new Vector3(x, y, zb), 180), 0, 1.2f, 0.46f, 0.55f, blue);
        // Porch posts with braces under a tiled roof.
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.15f, 2.05f, 0.15f, Wood, new Vector3(s * 1.7f, y + 1.02f, -1.68f));
            Box(root, 0.25f, 0.14f, 0.25f, StoneLight, new Vector3(s * 1.7f, y + 0.07f, -1.68f));
            Beam(root, new Vector3(s * 1.66f, 1.62f, -1.68f), new Vector3(s * 1.2f, 2.08f, -1.68f), 0.09f, WoodDark);
            Box(root, 0.14f, 0.13f, 1.4f, WoodDark, new Vector3(s * 1.7f, 2.17f, -1.02f));
        }
        Box(root, 3.66f, 0.15f, 0.16f, WoodDark, new Vector3(0, 2.17f, -1.68f));
        HallRoof(root, 0, 3.5f, 0.2f, -1.96f, 0.2f, 1.98f, 2.23f, 3.4f, 7, 6, 0.32f, 0.055f, RedTiles, Plaster, WoodDark, rng);
        foreach (float s in new[] { -1f, 1f })
        {
            var gable = Group(root, new Vector3(s * 1.75f, 2.23f, 0.2f), -90 * s);
            Box(gable, 0.12f, 1.0f, 0.08f, WoodDark, new Vector3(0, 0.5f, 0.012f));
            Box(gable, 1.7f, 0.11f, 0.1f, WoodDark, new Vector3(0, 0.45f, 0.02f));
        }
        // Dyed cloths drying on a line under the porch beam, a spool as the sign.
        StandardMaterial3D[] dyes = { Red, Gold, blue, C(0.46f, 0.30f, 0.52f), C(0.36f, 0.56f, 0.40f) };
        for (int i = 0; i < 5; i++) Box(root, 0.25f, 0.42f + i % 2 * 0.12f, 0.025f, dyes[i], new Vector3(0.36f + i * 0.28f, 1.91f - i % 2 * 0.06f, -1.8f - i % 2 * 0.012f), new Vector3(i % 2 * 3 - 1, 0, 0));
        Cyl(root, 0.014f, 0.014f, 1.5f, Rope, new Vector3(0.92f, 2.1f, -1.8f), new Vector3(0, 0, 90), 5);
        var spool = Group(root, new Vector3(-0.55f, 1.93f, -1.72f));
        foreach (float x in new[] { -0.2f, 0.2f }) Cyl(spool, 0.17f, 0.17f, 0.05f, WoodLight, new Vector3(x, 0, 0), new Vector3(0, 0, 90), 12);
        Cyl(spool, 0.12f, 0.12f, 0.36f, Red, Vector3.Zero, new Vector3(0, 0, 90), 12);
        Chimney(root, new Vector3(-1.05f, 2.6f, 1.05f), 0.32f, 1.15f, Bricks, rng);
        Plant(root, new Vector3(1.72f, 0.08f, -0.7f), 0.14f, blue, rng);
        return root;
    }

    /// <summary>The weapon smith's house (3 × 3) with its chimney; WeaponModels adds the door, the forge and the goods.</summary>
    public static Node3D SmithHall()
    {
        var root = new Node3D();
        var rng = Start(517);
        const float half = 1.4f, h = 1.42f, y = 0.05f, t = 0.1f;
        Box(root, 2.98f, 0.08f, 2.98f, StoneDark, new Vector3(0, 0.04f, 0));
        void Wall(Vector3 at, float yaw, float w)
        {
            var face = Group(root, at, yaw);
            Slab(face, w, h, t, Boards[2]);
            BoardWall(Group(face, new Vector3(0, 0.5f, 0)), w, h - 0.5f, Boards, rng, 0.18f);
            StoneWall(Group(face, new Vector3(0, 0, -0.03f)), w, 0.54f, Masonry, rng, 0.18f, 1f);
            Box(face, w + 0.04f, 0.1f, 0.13f, WoodDark, new Vector3(0, h - 0.05f, -0.02f));
        }
        Wall(new Vector3(-0.94f, y, -half), 0, 0.92f);
        Wall(new Vector3(0.94f, y, -half), 0, 0.92f);
        Wall(new Vector3(-half, y, 0), 90, 2.8f);
        Wall(new Vector3(half, y, 0), -90, 2.8f);
        Wall(new Vector3(0, y, half), 180, 2.8f);
        Box(root, 0.96f, 0.26f, 0.1f, Boards[1], new Vector3(0, y + h - 0.13f, -half + 0.05f));
        foreach (float x in new[] { -half, half })
        foreach (float z in new[] { -half, half }) Box(root, 0.17f, h, 0.17f, WoodDark, new Vector3(x, y + h / 2, z));
        // Door frame of stone, bright windows.
        foreach (float s in new[] { -1f, 1f })
        {
            for (int i = 0; i < 5; i++) Box(root, i % 2 == 0 ? 0.15f : 0.11f, 0.23f, 0.18f, i % 2 == 0 ? StoneLight : Stone, new Vector3(s * 0.5f, 0.17f + i * 0.237f, -half - 0.03f));
            Window(Group(root, new Vector3(s * half, y, 0.1f), -90 * s), -0.35f * s, 0.92f, 0.4f, 0.36f, C(0.45f, 0.18f, 0.14f));
        }
        Box(root, 1.2f, 0.13f, 0.2f, StoneLight, new Vector3(0, 1.31f, -half - 0.04f));
        Gable(root, 2.8f, 2.8f, y + h, 0.67f, 0.16f, 0.14f, 6, 0.27f, 0.05f, Slate, Boards[0], WoodDark, rng, 0.12f); // ridge within the height of buildings.json
        Chimney(root, new Vector3(0.6f, 1.35f, 0.86f), 0.5f, 1.42f, Bricks, rng);
        // The sign over the door: a shield with two crossed swords.
        var sign = Group(root, new Vector3(0, 1.84f, -1.6f));
        foreach (float x in new[] { -0.16f, 0.16f }) Beam(sign, new Vector3(x, -0.05f, 0.03f), new Vector3(x, -0.12f, 0.55f), 0.06f, WoodDark);
        foreach (float s in new[] { -1f, 1f })
        {
            float z = s * 0.012f;
            Beam(sign, new Vector3(-s * 0.26f, -0.26f, z), new Vector3(s * 0.4f, 0.42f, z), 0.075f, Cream, 0.022f);
            Beam(sign, new Vector3(-s * 0.4f, -0.22f, z - 0.004f), new Vector3(-s * 0.22f, -0.4f, z - 0.004f), 0.05f, Brass, 0.05f);
            Beam(sign, new Vector3(-s * 0.4f, -0.4f, z), new Vector3(-s * 0.3f, -0.3f, z), 0.05f, WoodDark, 0.04f);
        }
        Cyl(sign, 0.24f, 0.24f, 0.05f, Red, new Vector3(0, 0, -0.05f), new Vector3(90, 0, 0), 16);
        Ring(sign, 0.21f, 0.27f, Brass, new Vector3(0, 0, -0.055f), new Vector3(90, 0, 0), 16);
        Ball(sign, 0.07f, Brass, new Vector3(0, 0, -0.08f), null, 7);
        // Outside at the front: a rack of swords, a quenching barrel, a grindstone.
        Box(root, 0.62f, 0.06f, 0.2f, WoodDark, new Vector3(-0.98f, 0.82f, -half - 0.06f));
        for (int i = 0; i < 3; i++)
        {
            float x = -1.18f + i * 0.2f;
            Box(root, 0.045f, 0.62f, 0.02f, Steel, new Vector3(x, 0.52f, -half - 0.15f));
            Box(root, 0.15f, 0.035f, 0.045f, Brass, new Vector3(x, 0.86f, -half - 0.15f));
            Box(root, 0.035f, 0.16f, 0.035f, i == 1 ? Red : WoodDark, new Vector3(x, 0.95f, -half - 0.15f));
        }
        Barrel(root, new Vector3(0.94f, 0.08f, -1.32f - 0.24f), 0.14f, 0.36f, Water);
        Lantern(root, new Vector3(0.72f, 1.12f, -half - 0.16f), 1.1f);
        return root;
    }

    /// <summary>The brickworks' bottle kiln and drying shed (5 × 4); CraftModels45 adds fire, smoke and bricks. Kiln at (1.2, 0.45).</summary>
    public static Node3D BrickYard()
    {
        var root = new Node3D();
        var rng = Start(518);
        Box(root, 4.8f, 0.08f, 3.7f, StoneDark, new Vector3(0, 0.04f, 0.05f));
        for (int i = 0; i < 24; i++) // paving in front
            Box(root, 0.36f, 0.03f, 0.3f, Pick(rng, Masonry), new Vector3(-2.2f + i % 12 * 0.4f, 0.084f + R(rng, 0, 0.01f), i < 12 ? -1.6f : -1.26f));
        // Bottle kiln: stone ring, brick courses drawing in to the chimney, iron bands.
        var k = new Vector3(1.2f, 0, 0.45f);
        Cyl(root, 1.16f, 1.2f, 0.4f, Joint, k + new Vector3(0, 0.2f, 0), null, 24);
        for (int c = 0; c < 2; c++)
        for (int i = 0; i < 16; i++)
        {
            float a = Mathf.Tau * (i + c * 0.5f) / 16;
            Box(root, 0.45f, 0.18f, 0.12f, Pick(rng, Masonry), k + new Vector3(Mathf.Sin(a) * 1.15f, 0.17f + c * 0.2f, Mathf.Cos(a) * 1.15f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        const int courses = 16, sides = 14;
        for (int c = 0; c < courses; c++)
        {
            float t = c / (courses - 1f), cy = 0.51f + c * 0.215f;
            float r = c < 5 ? 1.12f : Mathf.Lerp(1.12f, 0.36f, Mathf.SmoothStep(0f, 1f, (c - 4) / 9f)); // straight, then the neck
            Cyl(root, r - 0.05f, r - 0.04f, 0.22f, C(0.47f, 0.27f, 0.20f), k + new Vector3(0, cy, 0), null, sides * 2);
            _detail = true;
            for (int i = 0; i < sides; i++)
            {
                float a = Mathf.Tau * (i + c % 2 * 0.5f) / sides;
                Box(root, r * 0.435f, 0.19f, 0.14f, Pick(rng, Bricks), k + new Vector3(Mathf.Sin(a) * (r - 0.06f), cy, Mathf.Cos(a) * (r - 0.06f)), new Vector3(0, Mathf.RadToDeg(a), 0));
            }
            _detail = false;
        }
        foreach (var (by, r) in new[] { (0.83f, 1.155f), (1.48f, 1.155f), (3.42f, 0.4f) }) Cyl(root, r, r, 0.08f, Iron, k + new Vector3(0, by, 0), null, 28);
        Cyl(root, 0.46f, 0.38f, 0.14f, StoneDark, k + new Vector3(0, 3.9f, 0), null, 12);
        Cyl(root, 0.26f, 0.26f, 0.02f, Dark, k + new Vector3(0, 3.98f, 0), null, 12);
        // Fire place with a brick arch.
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.24f, 0.72f, 0.56f, Stone, new Vector3(k.X + s * 0.46f, 0.44f, k.Z - 1.02f));
        for (int i = 0; i < 7; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 7;
            Box(root, 0.24f, 0.24f, 0.58f + i % 2 * 0.03f, i == 3 ? StoneLight : Bricks[i % 3], new Vector3(k.X + Mathf.Cos(a) * 0.46f, 0.8f + Mathf.Sin(a) * 0.32f, k.Z - 1.02f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        Box(root, 0.7f, 0.95f, 0.4f, Dark, new Vector3(k.X, 0.56f, k.Z - 1.0f));
        // Drying shed on posts with braces, a boarded back and a tiled roof.
        foreach (float x in new[] { -2.2f, -0.12f })
        foreach (float z in new[] { -1.35f, 1.6f })
        {
            Box(root, 0.16f, 2.12f, 0.16f, WoodDark, new Vector3(x, 1.1f, z));
            Box(root, 0.27f, 0.16f, 0.27f, StoneLight, new Vector3(x, 0.15f, z));
            float s = x < -1 ? 1f : -1f;
            Beam(root, new Vector3(x + s * 0.04f, 1.66f, z), new Vector3(x + s * 0.48f, 2.12f, z), 0.09f, Wood);
        }
        var back = Group(root, new Vector3(-1.16f, 0.08f, 1.7f), 180);
        Slab(back, 2.1f, 2.0f, 0.05f, Boards[2]);
        BoardWall(back, 2.1f, 2.0f, Boards, rng, 0.2f);
        foreach (float z in new[] { -1.35f, 1.6f }) Box(root, 2.42f, 0.16f, 0.18f, WoodDark, new Vector3(-1.16f, 2.19f, z));
        HallRoof(root, -1.16f, 2.34f, 0.14f, -1.66f, 0.12f, 1.9f, 2.25f, 3.08f, 6, 6, 0.32f, 0.055f, RedTiles, Boards[0], WoodDark, rng);
        Lantern(root, new Vector3(-0.12f, 1.42f, -1.5f), 1.3f);
        Barrel(root, new Vector3(-0.42f, 0.09f, -0.9f), 0.17f, 0.44f, Water);
        return root;
    }

    /// <summary>The stable's boxes along the back (5 × 4); StableModels adds the horse, hay, trough and paddock.</summary>
    public static Node3D StableHall()
    {
        var root = new Node3D();
        var rng = Start(519);
        const float h = 2.24f, y = 0.1f, x0 = 2.42f, zb = 1.9f, zf = 0.1f;
        StoneBody(root, 4.9f, y, 1.96f, 0f, Masonry, rng, 0, 0.94f, 0.1f, false);
        StandardMaterial3D[] barn = { C(0.52f, 0.22f, 0.15f), C(0.58f, 0.26f, 0.17f), C(0.47f, 0.19f, 0.13f) };
        void Wall(Vector3 at, float yaw, float w)
        {
            var face = Group(root, at, yaw);
            Slab(face, w, h, 0.1f, barn[2]);
            BoardWall(face, w, h, barn, rng, 0.2f);
            StoneWall(Group(face, new Vector3(0, 0, -0.045f)), w, 0.4f, Masonry, rng, 0.2f, 1f);
            Box(face, w, 0.1f, 0.05f, Cream, new Vector3(0, 1.3f, -0.05f));
        }
        Wall(new Vector3(0, y, zb), 180, 4.84f);
        Wall(new Vector3(-x0, y, 1.0f), 90, 1.8f);
        Wall(new Vector3(x0, y, 1.0f), -90, 1.8f);
        foreach (float x in new[] { -x0, x0 }) Box(root, 0.15f, h, 0.15f, Cream, new Vector3(x, y + h / 2, zb));
        foreach (float x in new[] { -2.36f, -0.8f, 0.8f, 2.36f })
        {
            Box(root, 0.17f, h, 0.17f, Cream, new Vector3(x, y + h / 2, zf));
            if (Mathf.Abs(x) < 1) Box(root, 0.08f, 1.3f, 1.6f, Boards[1], new Vector3(x, 0.76f, 1.0f));
            foreach (float s in new[] { -1f, 1f })
                if (Mathf.Abs(x + s) < 2.4f) Beam(root, new Vector3(x + s * 0.05f, 1.86f, zf), new Vector3(x + s * 0.4f, 2.2f, zf), 0.08f, Cream);
        }
        foreach (float x in new[] { -1.58f, 0f, 1.58f }) // half doors with a white cross
        {
            var door = Group(root, new Vector3(x, 0.14f, zf - 0.02f));
            Slab(door, 1.38f, 0.92f, 0.04f, barn[2]);
            foreach (float at in new[] { 0.2f, 0.72f }) Box(door, 1.5f, 0.06f, 0.03f, Iron, new Vector3(0, at, 0.025f)); // 0.52.1: hinges to the posts
            BoardWall(door, 1.38f, 0.92f, barn, rng, 0.23f);
            foreach (float at in new[] { 0.06f, 0.86f }) Box(door, 1.38f, 0.1f, 0.05f, Cream, new Vector3(0, at, -0.05f));
            foreach (float s in new[] { -1f, 1f })
            {
                Box(door, 0.1f, 0.92f, 0.055f, Cream, new Vector3(s * 0.64f, 0.46f, -0.05f));
                Beam(door, new Vector3(-s * 0.58f, 0.1f, -0.045f - s * 0.006f), new Vector3(s * 0.58f, 0.82f, -0.045f - s * 0.006f), 0.08f, Cream, 0.04f);
            }
        }
        // Low roof falling to the front, a loft hatch with a hoist and a lantern turret with a golden horseshoe.
        const float ef = -0.36f, et = 2.14f, ye = 2.3f, yt = 2.98f;
        Add(root, new PrismMesh { Size = new Vector3(et - ef, yt - ye, 4.86f), LeftToRight = 0f }, barn[0], new Vector3(0, (ye + yt) / 2, (ef + et) / 2), new Vector3(0, 90, 0));
        HalfRoof(root, 0, 5.1f, ef, ye, et, yt, 6, 0.38f, 0.06f, Bark, Cream, rng);
        Box(root, 5.2f, 0.12f, 0.12f, Cream, new Vector3(0, yt + 0.04f, et));
        Box(root, 0.62f, 0.62f, 0.62f, barn[1], new Vector3(0, 3.0f, 1.0f));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, 0.62f, 0.62f, 2.82f, 0, 1.0f);
            for (int i = 0; i < 3; i++) Box(face, 0.4f, 0.045f, 0.04f, Cream, new Vector3(0, 0.16f + i * 0.09f, -0.012f), new Vector3(-20, 0, 0));
        }
        foreach (float x in new[] { -0.31f, 0.31f })
        foreach (float z in new[] { 0.69f, 1.31f }) Box(root, 0.08f, 0.6f, 0.08f, Cream, new Vector3(x, 3.0f, z));
        Spire(root, new Vector3(0, 3.28f, 1.0f), 0.62f, 0.03f, 0.46f, 3, 4, Bark);
        Ball(root, 0.055f, Brass, new Vector3(0, 3.78f, 1.0f), null, 7);
        for (int i = 0; i < 7; i++) // horseshoe over the middle box
        {
            float a = Mathf.Pi * (0.85f + i * 1.3f / 6f);
            Box(root, 0.05f, 0.085f, 0.035f, Brass, new Vector3(Mathf.Cos(a) * 0.14f, 2.2f - Mathf.Sin(a + Mathf.Pi) * 0.14f, -0.02f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        Barrel(root, new Vector3(-2.12f, 0.02f, -0.28f), 0.16f, 0.42f, Water);
        foreach (float x in new[] { -0.8f, 0.8f }) Lantern(root, new Vector3(x, 1.7f, -0.06f), 1.1f);
        return root;
    }

    // ---------------------------------------------------------------- wooden defence

    /// <summary>The watchtower without ladder and archer (DefenseModels); the deck is at 0.64 of the height.</summary>
    public static Node3D WatchtowerBody(float height)
    {
        var root = new Node3D();
        var rng = Start(520);
        float deck = height * 0.64f;
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
        {
            Beam(root, new Vector3(x * 0.84f, -0.3f, z * 0.84f), new Vector3(x * 0.72f, deck, z * 0.72f), 0.2f, Pick(rng, Bark));
            Box(root, 0.42f, 0.36f, 0.42f, Pick(rng, Masonry), new Vector3(x * 0.83f, 0.06f, z * 0.83f));
            foreach (float t in new[] { 0.46f, 0.92f }) Box(root, 0.24f, 0.13f, 0.24f, Rope, new Vector3(x * (0.835f - 0.1f * t), deck * t, z * (0.835f - 0.1f * t)));
        }
        for (int side = 0; side < 4; side++)
        {
            var face = Group(root, Vector3.Zero, side * 90);
            float z0 = -0.8f - side % 2 * 0.012f;
            foreach (float s in new[] { -1f, 1f })
                Beam(face, new Vector3(-s * 0.76f, 0.35f, z0 - s * 0.045f), new Vector3(s * 0.7f, deck * 0.9f, z0 + 0.08f - s * 0.045f), 0.08f, Wood);
            Box(face, 1.62f, 0.11f, 0.11f, WoodDark, new Vector3(0, deck * 0.46f, z0 + 0.02f));
            Beam(face, new Vector3(-0.74f, deck - 0.5f, -0.76f), new Vector3(-0.74f, deck - 0.04f, -1.04f), 0.08f, WoodDark);
            Beam(face, new Vector3(0.74f, deck - 0.5f, -0.76f), new Vector3(0.74f, deck - 0.04f, -1.04f), 0.08f, WoodDark);
        }
        // Deck of planks on two beams.
        foreach (float z in new[] { -0.74f, 0.74f }) Box(root, 2.2f, 0.12f, 0.16f, WoodDark, new Vector3(0, deck - 0.07f, z));
        Box(root, 2.06f, 0.06f, 2.1f, WoodDark, new Vector3(0, deck + 0.02f, 0));
        for (int i = 0; i < 8; i++) Box(root, 0.262f, 0.05f, 2.16f, Pick(rng, Boards), new Vector3(-0.945f + i * 0.27f, deck + 0.055f + i % 2 * 0.006f, 0));
        // Parapet of upright boards with pointed tops between rails; the front leaves the ladder's opening.
        for (int side = 0; side < 4; side++)
        {
            var wall = Group(root, Vector3.Zero, side * 90);
            for (int i = 0; i < 9; i++)
            {
                float x = -0.9f + i * 0.225f, top = 0.56f + i % 2 * 0.05f;
                if (side == 0 && Mathf.Abs(x) < 0.34f) continue;
                Box(wall, 0.2f, top, 0.05f, Pick(rng, Boards), new Vector3(x, deck + 0.06f + top / 2, -1.0f));
                Add(wall, new PrismMesh { Size = new Vector3(0.2f, 0.1f, 0.05f) }, WoodLight, new Vector3(x, deck + 0.11f + top, -1.0f));
            }
            foreach (float s in side == 0 ? new[] { -1f, 1f } : new[] { 0f })
                foreach (float at in new[] { 0.2f, 0.46f }) Box(wall, s == 0 ? 2.0f : 0.68f, 0.08f, 0.07f, WoodDark, new Vector3(s * 0.67f, deck + at, -0.955f));
            if (side != 0) RoundShield(Group(wall, new Vector3(0, deck + 0.36f, -1.0f)), 0, 0, 0.22f, side == 2 ? Gold : Red, -0.06f);
        }
        // Corner posts and a pointed shingle roof with a flag.
        float eave = height - 0.95f;
        foreach (float x in new[] { -0.9f, 0.9f })
        foreach (float z in new[] { -0.9f, 0.9f }) Box(root, 0.12f, eave - deck + 0.06f, 0.12f, WoodDark, new Vector3(x, (deck + eave) / 2 + 0.05f, z));
        for (int side = 0; side < 4; side++) Box(Group(root, Vector3.Zero, side * 90), 1.92f, 0.1f, 0.11f, WoodDark, new Vector3(0, eave + 0.03f, -0.9f + side % 2 * 0.01f));
        Spire(root, new Vector3(0, eave, 0), 1.72f, 0.05f, 0.95f, 5, 4, RedTiles);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Beam(root, new Vector3(x * 1.2f, eave + 0.05f, z * 1.2f), new Vector3(x * 0.03f, height + 0.02f, z * 0.03f), 0.09f, WoodDark);
        Ball(root, 0.08f, Brass, new Vector3(0, height + 0.05f, 0), null, 7);
        Lantern(root, new Vector3(0.62f, eave - 0.22f, -0.92f), 1.3f);
        return root;
    }

    /// <summary>Posts, lintel and roof of the wooden gate (3 m wide); DefenseModels adds the two leaves.</summary>
    public static Node3D GateFrame()
    {
        var root = new Node3D();
        var rng = Start(521);
        foreach (float s in new[] { -1f, 1f })
        {
            float x = s * 1.36f;
            Cyl(root, 0.19f, 0.22f, 3.2f, Bark[s < 0 ? 0 : 1], new Vector3(x, 0.93f, 0), null, 9);
            Cyl(root, 0.01f, 0.19f, 0.34f, Cut, new Vector3(x, 2.7f, 0), null, 9);
            foreach (float at in new[] { 0.35f, 1.9f }) Cyl(root, 0.235f, 0.235f, 0.1f, Iron, new Vector3(x, at, 0), null, 12);
            Cyl(root, 0.24f, 0.24f, 0.2f, Rope, new Vector3(x, 2.27f, 0), null, 10);
            Box(root, 0.3f, 0.5f, 0.6f, Stone, new Vector3(x + s * 0.04f, 0.0f, 0));
            RoundShield(Group(root, new Vector3(x, 1.25f, -0.22f)), 0, 0, 0.2f, s < 0 ? Red : Gold, -0.02f);
            Lantern(root, new Vector3(s * 1.08f, 2.02f, -0.24f), 1.1f);
        }
        Box(root, 2.96f, 0.2f, 0.28f, WoodDark, new Vector3(0, 2.32f, 0));
        Box(root, 2.5f, 0.08f, 0.34f, WoodLight, new Vector3(0, 2.26f, 0));
        foreach (float x in new[] { -0.85f, 0f, 0.85f }) Box(root, 0.1f, 0.12f, 0.72f, Wood, new Vector3(x, 2.44f, 0));
        Gable(root, 2.3f, 0.5f, 2.48f, 0.3f, 0.08f, 0.1f, 2, 0.26f, 0.045f, Bark, Boards[0], WoodDark, rng);
        return root;
    }

    /// <summary>One leaf of the wooden gate hanging at its pivot, reaching along <paramref name="dir"/>; iron bands and studs on both sides.</summary>
    public static void GateLeaf(Node3D pivot, float dir)
    {
        for (int i = 0; i < 5; i++)
            Box(pivot, 0.222f, 2.0f - i % 2 * 0.06f, 0.1f, Boards[(i * 2 + (dir > 0 ? 0 : 1)) % Boards.Length], new Vector3(dir * (0.12f + i * 0.235f), 1.08f, i % 2 * 0.008f));
        foreach (float y in new[] { 0.48f, 1.68f })
        {
            Box(pivot, 1.14f, 0.11f, 0.15f, Iron, new Vector3(dir * 0.59f, y, 0.004f));
            for (int i = 0; i < 5; i++)
            foreach (float z in new[] { -0.075f, 0.083f }) Box(pivot, 0.045f, 0.045f, 0.03f, Steel, new Vector3(dir * (0.12f + i * 0.235f), y, z), new Vector3(0, 0, 45));
        }
        foreach (float z in new[] { -0.075f, 0.085f }) Beam(pivot, new Vector3(dir * 0.1f, 0.56f, z), new Vector3(dir * 1.08f, 1.6f, z), 0.1f, WoodDark, 0.05f);
        Box(pivot, 0.09f, 0.2f, 0.19f, Brass, new Vector3(dir * 1.06f, 1.08f, 0.004f));
    }
}
