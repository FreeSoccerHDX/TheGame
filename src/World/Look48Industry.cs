using System;
using Godot;

namespace Gnomeworks.World;

// 0.48: third round of new looks, industry and harbour: blast furnace, steam engine, mechanics' workshop, harbour. The model
// classes add what moves, glows or belongs to a level (hoist skip, flywheel, gears, fire, smoke, lamps).
static partial class Look48
{
    static readonly StandardMaterial3D BoilerGreen = Metal(0.17f, 0.38f, 0.32f), BoilerDark = Metal(0.12f, 0.27f, 0.23f), BrickJoint = C(0.44f, 0.25f, 0.19f);

    // ---------------------------------------------------------------- shared parts

    /// <summary>Brick courses on a wall face.</summary>
    static void BrickWall(Node3D face, float w, float h, Random rng) => StoneWall(face, w, h, Bricks, rng, 0.13f, 0.88f);

    /// <summary>A brick body with a plain core of the joints' colour.</summary>
    static void BrickBody(Node3D root, float w, float h, float d, float y, float cx, float cz, Random rng)
    {
        Box(root, w, h, d, BrickJoint, new Vector3(cx, y + h / 2, cz));
        for (int s = 0; s < 4; s++) BrickWall(Face(root, s, w, d, y, cx, cz), s % 2 == 0 ? w : d, h, rng);
    }

    /// <summary>A paved yard: a dark slab with single flags along its front.</summary>
    static void Yard(Node3D root, float w, float d, float cz, float y, float paved, Random rng)
    {
        Box(root, w, y, d, StoneDark, new Vector3(0, y / 2, cz));
        int nx = Mathf.RoundToInt(w / 0.42f), nz = Math.Max(1, Mathf.RoundToInt(paved / 0.4f));
        _detail = true;
        for (int iz = 0; iz < nz; iz++)
        for (int ix = 0; ix < nx; ix++)
            if (rng.NextDouble() < 0.85)
                Box(root, w / nx - 0.04f, 0.03f, paved / nz - 0.04f, Pick(rng, Masonry), new Vector3(-w / 2 + (ix + 0.5f) * w / nx, y + R(rng, 0f, 0.009f), cz - d / 2 + (iz + 0.5f) * paved / nz));
        _detail = false;
    }

    /// <summary>Rivets round a pipe or boiler: a circle of n balls about <paramref name="axis"/> (0 = X, 1 = Y).</summary>
    static void Rivets(Node3D root, Vector3 at, float r, int n, int axis, float size, Material mat)
    {
        _detail = true;
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.Tau * i / n, c = Mathf.Cos(a) * r, s = Mathf.Sin(a) * r;
            Ball(root, size, mat, at + (axis == 0 ? new Vector3(0, c, s) : new Vector3(c, 0, s)), null, 5);
        }
        _detail = false;
    }

    /// <summary>A pressure gauge on a face (−z outwards).</summary>
    static void Gauge(Node3D root, Vector3 at, float r)
    {
        Cyl(root, r, r, 0.05f, Brass, at, new Vector3(90, 0, 0), 14);
        Cyl(root, r * 0.78f, r * 0.78f, 0.02f, Cream, at + new Vector3(0, 0, -0.024f), new Vector3(90, 0, 0), 14);
        Beam(root, at + new Vector3(0, 0, -0.038f), at + new Vector3(r * 0.45f, r * 0.45f, -0.038f), r * 0.14f, Red, 0.01f);
    }

    /// <summary>A heap of lumps.</summary>
    static void Heap(Node3D root, Vector3 at, float spread, float lump, int n, StandardMaterial3D[] tones, Random rng)
    {
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)n, a = i * 2.4f, q = spread * (1f - t) * Mathf.Sqrt(R(rng, 0.45f, 1f));
            float s = lump * R(rng, 0.75f, 1.1f);
            Box(root, s, s * 0.85f, s * 0.95f, Pick(rng, tones), at + new Vector3(Mathf.Cos(a) * q, s * 0.35f + t * spread * 0.62f, Mathf.Sin(a) * q), new Vector3(R(rng, 0, 90), R(rng, 0, 90), 0));
        }
    }

    // ---------------------------------------------------------------- blast furnace (5 × 4)

    /// <summary>
    /// The blast furnace without its fire, lamps and moving parts: shaft at (1.15, 0.55) on a masonry hearth, casting bed, the
    /// hoist's rails from <paramref name="low"/> to <paramref name="high"/> on trestles, the winch house.
    /// </summary>
    public static Node3D BlastFurnace(Vector3 low, Vector3 high)
    {
        var root = new Node3D();
        var rng = Start(550);
        const float kx = 1.15f, kz = 0.55f;
        Yard(root, 4.8f, 3.7f, 0.05f, 0.08f, 1.59f, rng);
        // The shaft: masonry hearth, brick courses, iron bands on posts, a brass throat and the gas pipe.
        RoundCourses(root, new Vector3(kx, 0.08f, kz), 0.78f, 3, 14, t => Mathf.Lerp(1.22f, 1.14f, t), Joint, Masonry, rng);
        Cyl(root, 1.17f, 1.2f, 0.09f, StoneDark, new Vector3(kx, 0.9f, kz), null, 28);
        RoundCourses(root, new Vector3(kx, 0.92f, kz), 2.84f, 15, 14, t => Mathf.Lerp(1.05f, 0.74f, t), BrickJoint, Bricks, rng);
        foreach (var (y, r) in new[] { (1.1f, 1.06f), (1.95f, 0.97f), (2.8f, 0.88f), (3.62f, 0.79f) })
        {
            Cyl(root, r, r + 0.01f, 0.11f, Iron, new Vector3(kx, y, kz), null, 28);
            Rivets(root, new Vector3(kx, y, kz), r + 0.012f, 14, 1, 0.032f, Steel);
        }
        for (int i = 0; i < 6; i++) // stays from the hearth to the throat
        {
            float a = Mathf.Tau * (i + 0.5f) / 6;
            Vector3 At(float r, float y) => new(kx + Mathf.Sin(a) * r, y, kz + Mathf.Cos(a) * r);
            Beam(root, At(1.13f, 0.92f), At(0.86f, 3.78f), 0.08f, Iron);
        }
        Cyl(root, 0.97f, 0.8f, 0.3f, Brass, new Vector3(kx, 3.9f, kz), null, 24);
        Cyl(root, 1.02f, 1.02f, 0.08f, Copper, new Vector3(kx, 4.07f, kz), null, 24);
        for (int i = 0; i < 12; i++) // railing of the charging platform
        {
            float a = Mathf.Tau * i / 12;
            Cyl(root, 0.018f, 0.018f, 0.34f, Iron, new Vector3(kx + Mathf.Cos(a) * 0.97f, 4.27f, kz + Mathf.Sin(a) * 0.97f), null, 5);
        }
        Ring(root, 0.95f, 0.99f, Brass, new Vector3(kx, 4.44f, kz), null, 24);
        Cyl(root, 0.42f, 0.56f, 0.62f, Iron, new Vector3(kx, 4.4f, kz), null, 14);
        Cyl(root, 0.5f, 0.5f, 0.12f, Iron, new Vector3(kx, 4.79f, kz), null, 14);
        Cyl(root, 0.46f, 0.46f, 0.05f, Copper, new Vector3(kx, 4.68f, kz), null, 14);
        Cyl(root, 0.34f, 0.34f, 0.02f, Dark, new Vector3(kx, 4.855f, kz), null, 12);
        var pipe = new[] { new Vector3(kx + 0.25f, 4.42f, kz + 0.25f), new Vector3(kx + 0.95f, 4.42f, kz + 0.78f), new Vector3(kx + 0.95f, 0.3f, kz + 0.98f) };
        PipeRun(root, 0.1f, Copper, pipe);
        // Tap hole: a masonry front with an arch, the runner to the casting bed.
        foreach (float s in new[] { -1f, 1f }) StoneBody(root, 0.26f, 0.86f, 0.56f, 0.08f, Masonry, rng, kx + s * 0.4f, kz - 1.02f, 0.2f, false);
        Box(root, 0.6f, 0.9f, 0.3f, Dark, new Vector3(kx, 0.5f, kz - 0.98f));
        for (int i = 0; i < 7; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 7;
            Box(root, 0.21f, 0.2f, 0.6f + i % 2 * 0.03f, i == 3 ? StoneLight : Bricks[i % 3], new Vector3(kx + Mathf.Cos(a) * 0.36f, 0.86f + Mathf.Sin(a) * 0.27f, kz - 1.03f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        Box(root, 1.0f, 0.13f, 0.86f, Joint, new Vector3(kx, 0.145f, -1.28f));
        foreach (float s in new[] { -1f, 1f })
            for (int i = 0; i < 3; i++) Box(root, 0.14f, 0.2f, 0.28f, Pick(rng, Ashlars), new Vector3(kx + s * 0.46f, 0.19f, -1.57f + i * 0.29f));
        for (int i = 0; i < 3; i++) Box(root, 0.29f, 0.2f, 0.13f, Pick(rng, Ashlars), new Vector3(kx - 0.31f + i * 0.31f, 0.18f, -1.69f));
        // The hoist: two rails with sleepers on braced trestles, the top wheel.
        var dir = (high - low).Normalized();
        var n = new Vector3(-dir.Y, dir.X, 0);
        Vector3 from = low - dir * 0.2f - n * 0.24f, to = high + dir * 0.32f - n * 0.24f;
        foreach (float z in new[] { -0.2f, 0.2f })
        {
            Beam(root, from + new Vector3(0, 0, z), to + new Vector3(0, 0, z), 0.09f, Wood);
            Beam(root, from + n * 0.055f + new Vector3(0, 0, z), to + n * 0.055f + new Vector3(0, 0, z), 0.03f, Steel);
        }
        for (int i = 0; i < 9; i++) Box(root, 0.09f, 0.06f, 0.62f, WoodDark, from.Lerp(to, (i + 0.4f) / 9f) - n * 0.07f, new Vector3(0, 0, Mathf.RadToDeg(Mathf.Atan2(dir.Y, dir.X))));
        foreach (float x in new[] { -1.2f, -0.45f, 0.1f })
        {
            float h = from.Y + (x - from.X) / dir.X * dir.Y - 0.12f;
            foreach (float s in new[] { -1f, 1f })
            {
                Beam(root, new Vector3(x, 0.08f, low.Z + s * 0.42f), new Vector3(x, h, low.Z + s * 0.26f), 0.11f, WoodDark);
                Box(root, 0.24f, 0.12f, 0.24f, StoneLight, new Vector3(x, 0.13f, low.Z + s * 0.42f));
                if (h > 1.5f) Beam(root, new Vector3(x, 0.35f, low.Z - s * 0.39f), new Vector3(x + s * 0.012f, h - 0.3f, low.Z + s * 0.28f), 0.06f, Wood);
            }
            Box(root, 0.12f, 0.1f, 0.72f, WoodDark, new Vector3(x, h, low.Z));
        }
        Cyl(root, 0.17f, 0.17f, 0.08f, Brass, to + n * 0.2f, new Vector3(90, 0, 0), 14);
        Beam(root, to + n * 0.3f, from + n * 0.32f, 0.018f, Rope);
        // Winch house under a little roof (the gear stands in front of it).
        Box(root, 0.56f, 0.72f, 0.5f, Boards[2], new Vector3(-2.02f, 0.44f, 0.14f));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, 0.56f, 0.5f, 0.08f, -2.02f, 0.14f), s % 2 == 0 ? 0.56f : 0.5f, 0.7f, Boards, rng, 0.14f);
        Gable(Group(root, new Vector3(-2.02f, 0, 0.14f)), 0.56f, 0.5f, 0.8f, 0.28f, 0.08f, 0.08f, 3, 0.2f, 0.04f, Slate, Boards[1], WoodDark, rng);
        // Coal bay of planks, a stack of steel, a slag barrow.
        foreach (var (x, z, w, d) in new[] { (-1.78f, -0.72f, 1.05f, 0.07f), (-2.29f, -1.1f, 0.07f, 0.72f), (-1.27f, -1.1f, 0.07f, 0.72f) })
            for (int i = 0; i < 2; i++) Box(root, w, 0.17f, d, Boards[i + 1], new Vector3(x, 0.17f + i * 0.18f, z));
        Heap(root, new Vector3(-1.78f, 0.08f, -1.12f), 0.42f, 0.24f, 20, new[] { Coal, Coal, C(0.19f, 0.19f, 0.21f) }, rng);
        for (int row = 0; row < 3; row++)
        for (int i = 0; i < 4 - row; i++)
            Box(root, 0.16f, 0.1f, 0.62f, i % 2 == 0 ? Steel : Metal(0.63f, 0.66f, 0.71f), new Vector3(-0.72f + i * 0.19f + row * 0.095f, 0.17f + row * 0.115f, -1.36f + (i + row) % 2 * 0.03f));
        foreach (float z in new[] { -1.55f, -1.15f }) Box(root, 0.86f, 0.05f, 0.08f, WoodDark, new Vector3(-0.43f, 0.105f, z));
        Barrel(root, new Vector3(0.28f, 0.08f, -0.62f), 0.17f, 0.46f, Water);
        Lantern(root, new Vector3(kx - 0.62f, 1.2f, kz - 1.18f), 1.4f);
        return root;
    }

    /// <summary>A pipe through several points with collars at the bends.</summary>
    static void PipeRun(Node3D root, float r, Material mat, Vector3[] p)
    {
        for (int i = 0; i + 1 < p.Length; i++)
        {
            var y = (p[i + 1] - p[i]).Normalized();
            var x = Mathf.Abs(y.Dot(Vector3.Back)) > 0.9f ? Vector3.Right : y.Cross(Vector3.Back).Normalized();
            Cyl(root, r, r, p[i].DistanceTo(p[i + 1]), mat, (p[i] + p[i + 1]) / 2, null, 10).Basis = new Basis(x, y, x.Cross(y));
            if (i > 0) Ball(root, r * 1.22f, Brass, p[i], null, 8);
        }
    }

    // ---------------------------------------------------------------- steam engine (3 × 2)

    /// <summary>The steam engine without flywheel, fire and smoke: firebox left, boiler along X, chimney at the back right.</summary>
    public static Node3D SteamEngine()
    {
        var root = new Node3D();
        var rng = Start(551);
        const float bz = 0.05f, by = 1.05f;
        StoneBody(root, 2.94f, 0.22f, 1.94f, 0f, Masonry, rng, 0, 0, 0.2f, false);
        for (int i = 0; i < 6; i++)
        for (int k = 0; k < 4; k++) Box(root, 0.47f, 0.03f, 0.46f, Pick(rng, Masonry), new Vector3(-1.21f + i * 0.485f, 0.222f + (i + k) % 3 * 0.007f, -0.72f + k * 0.48f));
        // Brick firebox with a stone cap and an iron door frame.
        BrickBody(root, 0.9f, 1.18f, 1.4f, 0.24f, -0.95f, bz, rng);
        Box(root, 1.02f, 0.11f, 1.5f, StoneLight, new Vector3(-0.95f, 1.47f, bz));
        Box(root, 0.84f, 0.09f, 1.3f, StoneDark, new Vector3(-0.95f, 1.56f, bz));
        Box(root, 0.62f, 0.08f, 0.1f, Iron, new Vector3(-0.95f, 0.87f, -0.685f));
        Box(root, 0.62f, 0.07f, 0.12f, Iron, new Vector3(-0.95f, 0.43f, -0.69f));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.09f, 0.42f, 0.09f, Iron, new Vector3(-0.95f + s * 0.265f, 0.65f, -0.68f));
        var leaf = Group(root, new Vector3(-1.23f, 0.65f, -0.72f), 118); // the fire door stands open
        Box(leaf, 0.44f, 0.38f, 0.035f, Iron, new Vector3(-0.22f, 0, 0));
        foreach (float y in new[] { -0.1f, 0.1f }) Box(leaf, 0.4f, 0.04f, 0.055f, Brass, new Vector3(-0.21f, y, 0));
        for (int i = 0; i < 5; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 5;
            Box(root, 0.15f, 0.17f, 0.07f, i == 2 ? StoneLight : Bricks[i % 3], new Vector3(-0.95f + Mathf.Cos(a) * 0.32f, 0.93f + Mathf.Sin(a) * 0.2f, -0.67f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        // Boiler on cradles: bands with rivets, a domed end, the steam dome and a safety valve.
        Cyl(root, 0.55f, 0.55f, 1.62f, BoilerGreen, new Vector3(0.29f, by, bz), new Vector3(0, 0, 90), 24);
        Ball(root, 0.54f, BoilerDark, new Vector3(1.1f, by, bz), new Vector3(0.26f, 1f, 1f), 18);
        foreach (float x in new[] { -0.4f, 0.12f, 0.64f, 1.06f })
        {
            Cyl(root, 0.572f, 0.572f, 0.08f, x > 1 ? Iron : Brass, new Vector3(x, by, bz), new Vector3(0, 0, 90), 24);
            Rivets(root, new Vector3(x, by, bz), 0.578f, 16, 0, 0.022f, x > 1 ? Steel : Copper);
        }
        foreach (float x in new[] { -0.18f, 0.86f })
        {
            StoneBody(root, 0.24f, 0.42f, 0.96f, 0.24f, Masonry, rng, x, bz, 0.14f, false);
            foreach (float s in new[] { -1f, 1f }) Box(root, 0.26f, 0.22f, 0.16f, StoneLight, new Vector3(x, 0.72f, bz + s * 0.42f), new Vector3(s * -38, 0, 0));
        }
        Cyl(root, 0.17f, 0.2f, 0.26f, Brass, new Vector3(0.38f, 1.68f, bz), null, 14);
        Ball(root, 0.17f, Brass, new Vector3(0.38f, 1.8f, bz), new Vector3(1f, 0.75f, 1f), 12);
        Cyl(root, 0.23f, 0.24f, 0.05f, Copper, new Vector3(0.38f, 1.59f, bz), null, 14);
        Cyl(root, 0.045f, 0.05f, 0.24f, Copper, new Vector3(-0.14f, 1.7f, bz), null, 8);
        Beam(root, new Vector3(-0.3f, 1.83f, bz), new Vector3(0.06f, 1.87f, bz), 0.035f, Iron);
        Ball(root, 0.05f, Red, new Vector3(0.07f, 1.87f, bz), null, 7);
        // Chimney: riveted iron with copper rings and a crown, held by stays.
        var c = new Vector3(1.05f, 0, 0.55f);
        Cyl(root, 0.27f, 0.32f, 0.32f, StoneDark, c + new Vector3(0, 1.4f, 0), null, 14);
        Box(root, 0.5f, 1.05f, 0.5f, BrickJoint, c + new Vector3(0, 0.75f, 0));
        for (int s = 0; s < 4; s++) BrickWall(Face(root, s, 0.5f, 0.5f, 0.24f, c.X, c.Z), 0.5f, 1.0f, rng);
        Cyl(root, 0.17f, 0.215f, 2.3f, Iron, c + new Vector3(0, 2.65f, 0), null, 14);
        foreach (var (y, r) in new[] { (1.75f, 0.225f), (2.5f, 0.21f), (3.25f, 0.195f) })
        {
            Cyl(root, r, r, 0.07f, Copper, c + new Vector3(0, y, 0), null, 14);
            Rivets(root, c + new Vector3(0, y, 0), r + 0.004f, 8, 1, 0.02f, Brass);
        }
        Cyl(root, 0.29f, 0.19f, 0.2f, Iron, c + new Vector3(0, 3.79f, 0), null, 14);
        Cyl(root, 0.3f, 0.3f, 0.05f, Copper, c + new Vector3(0, 3.9f, 0), null, 14);
        Cyl(root, 0.2f, 0.2f, 0.015f, Dark, c + new Vector3(0, 3.93f, 0), null, 12);
        Beam(root, c + new Vector3(0, 2.52f, 0), new Vector3(-0.7f, 1.6f, 0.6f), 0.022f, Iron);
        // Cylinder and piston rod towards the flywheel, the steam pipe from the dome.
        foreach (float x in new[] { 0.62f, 0.98f }) Box(root, 0.1f, 0.34f, 0.22f, Iron, new Vector3(x, 1.53f, -0.35f));
        Cyl(root, 0.145f, 0.145f, 0.6f, Brass, new Vector3(0.8f, 1.72f, -0.35f), new Vector3(0, 0, 90), 14);
        foreach (float x in new[] { 0.5f, 1.1f }) Cyl(root, 0.18f, 0.18f, 0.06f, Copper, new Vector3(x, 1.72f, -0.35f), new Vector3(0, 0, 90), 14);
        Cyl(root, 0.035f, 0.035f, 0.42f, Steel, new Vector3(1.26f, 1.72f, -0.35f), new Vector3(0, 0, 90), 8);
        PipeRun(root, 0.045f, Copper, new[] { new Vector3(0.38f, 1.86f, bz), new Vector3(0.38f, 2.04f, bz), new Vector3(0.72f, 2.04f, -0.35f), new Vector3(0.72f, 1.84f, -0.35f) });
        Gauge(root, new Vector3(-0.68f, 1.76f, -0.4f), 0.13f);
        Cyl(root, 0.025f, 0.025f, 0.2f, Copper, new Vector3(-0.68f, 1.62f, -0.36f), null, 6);
        // Bearing block of the flywheel.
        Box(root, 0.16f, 0.72f, 0.3f, Stone, new Vector3(1.38f, 0.58f, -0.35f));
        Box(root, 0.2f, 0.14f, 0.24f, Iron, new Vector3(1.38f, 0.99f, -0.35f));
        // Firewood, a coal heap with a shovel.
        Logs(root, new Vector3(0.05f, 0.24f, -0.72f), 90, 3, 0.09f, 0.72f, rng);
        Heap(root, new Vector3(-1.2f, 0.23f, -0.86f), 0.16f, 0.13f, 8, new[] { Coal, C(0.19f, 0.19f, 0.21f) }, rng);
        Beam(root, new Vector3(-0.62f, 0.26f, -0.9f), new Vector3(-0.52f, 0.95f, -0.72f), 0.035f, WoodLight);
        Box(root, 0.16f, 0.2f, 0.03f, Steel, new Vector3(-0.63f, 0.33f, -0.89f), new Vector3(-14, 8, 0));
        return root;
    }

    // ---------------------------------------------------------------- mechanics' workshop (4 × 4)

    /// <summary>The mechanics' house (front wall at z = −0.45, walls 2.3 m); IndustryModels46 adds door, gears, bench goods and levels.</summary>
    public static Node3D MechanicsHall()
    {
        var root = new Node3D();
        var rng = Start(552);
        const float w = 3.2f, d = 2.2f, cz = 0.65f, y = 0.1f, h = 2.2f, front = cz - d / 2;
        Yard(root, 3.8f, 3.7f, 0.05f, 0.09f, 1.3f, rng);
        var blue = C(0.24f, 0.44f, 0.48f);
        Box(root, w, h, d, Plaster, new Vector3(0, y + h / 2, cz));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y, 0, cz);
            var foot = Group(face, new Vector3(0, 0, -0.03f));
            if (s == 0)
                foreach (float q in new[] { -1f, 1f }) BrickFoot(Group(foot, new Vector3(q * 1.1f, 0, 0)), 0.94f, 0.52f, rng);
            else BrickFoot(foot, len, 0.52f, rng);
            Frame(face, len, h, s == 0 ? 0 : 0.62f, s != 0, 0.15f);
            if (s == 0)
            {
                foreach (float q in new[] { -1f, 1f })
                {
                    Box(face, 0.12f, h, 0.12f, WoodDark, new Vector3(q * 0.68f, h / 2, 0.012f));
                    Window(face, q * 1.12f, 1.3f, 0.46f, 0.6f);
                    foreach (float bar in new[] { -0.12f, 0.12f }) Box(face, 0.46f, 0.025f, 0.03f, WoodDark, new Vector3(q * 1.12f, 1.3f + bar, -0.085f));
                }
                Box(face, 0.98f, 1.76f, 0.05f, Dark, new Vector3(0, 0.8f, -0.012f)); // the room behind the half-open door
            }
            else if (s == 2) foreach (float x in new[] { -0.8f, 0.8f }) Window(face, x, 1.35f, 0.5f, 0.55f, blue);
            else Window(face, 0, 1.35f, 0.62f, 0.55f, blue);
        }
        // Slate roof with its gable to the front, timber in the gable.
        float ridge = Gable(Group(root, new Vector3(0, 0, cz), 90), d, w, y + h, 1.15f, 0.24f, 0.2f, 6, 0.32f, 0.055f, CopperTiles, Plaster, WoodDark, rng, 0.12f);
        foreach (int s in new[] { 0, 2 })
        {
            var gable = Face(root, s, w, d, y + h, 0, cz);
            Box(gable, 0.13f, 1.05f, 0.09f, WoodDark, new Vector3(0, 0.52f, 0.012f));
            foreach (float q in new[] { -1f, 1f }) Beam(gable, new Vector3(q * 1.1f, 0.06f, 0.016f), new Vector3(q * 0.42f, 0.72f, 0.016f), 0.1f, WoodDark, 0.09f);
        }
        // Brick chimney at the back, a brass pipe down the right wall.
        Chimney(root, new Vector3(-0.95f, y + h + 0.25f, 1.25f), 0.38f, 1.25f, Bricks, rng);
        PipeRun(root, 0.055f, Copper, new[] { new Vector3(1.62f, 1.95f, 1.35f), new Vector3(1.8f, 1.95f, 1.35f), new Vector3(1.8f, 0.12f, 1.35f) });
        foreach (float at in new[] { 0.5f, 1.4f }) Cyl(root, 0.075f, 0.075f, 0.06f, Brass, new Vector3(1.8f, at, 1.35f), null, 10);
        foreach (float x in new[] { -0.72f, 0.72f }) Lantern(root, new Vector3(x, 1.95f, front - 0.16f), 1.4f);
        // Workbench on the left (goods lie at 0.9 m), a tool board, vice.
        for (int i = 0; i < 3; i++) Box(root, 1.1f, 0.08f, 0.195f, Boards[i], new Vector3(-1.25f, 0.86f, -1.45f + i * 0.2f));
        foreach (float x in new[] { -1.68f, -0.82f })
        {
            foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(x, 0.09f, -1.25f + s * 0.25f), new Vector3(x, 0.82f, -1.25f + s * 0.19f), 0.09f, WoodDark);
            Box(root, 0.07f, 0.07f, 0.46f, WoodDark, new Vector3(x, 0.32f, -1.25f));
        }
        Box(root, 0.92f, 0.04f, 0.4f, Boards[3], new Vector3(-1.25f, 0.37f, -1.25f));
        Barrel(root, new Vector3(-1.45f, 0.39f, -1.25f), 0.09f, 0.22f);
        Crate(root, new Vector3(-1.1f, 0.39f, -1.25f), 0.24f, 10);
        // Crate of iron bars on the right.
        Box(root, 0.8f, 0.3f, 0.5f, WoodLight, new Vector3(1.2f, 0.27f, -1.5f));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.86f, 0.08f, 0.06f, Wood, new Vector3(1.2f, 0.4f, -1.5f + s * 0.25f));
            Box(root, 0.86f, 0.08f, 0.06f, Wood, new Vector3(1.2f, 0.17f, -1.5f + s * 0.25f));
            Box(root, 0.07f, 0.36f, 0.57f, Wood, new Vector3(1.2f + s * 0.38f, 0.28f, -1.5f));
        }
        for (int i = 0; i < 4; i++) Box(root, 0.12f, 0.1f, 0.42f, i % 2 == 0 ? Steel : Iron, new Vector3(0.96f + i * 0.16f, 0.45f + i % 2 * 0.025f, -1.5f));
        Barrel(root, new Vector3(-1.68f, 0.09f, -0.72f), 0.15f, 0.42f, Water);
        return root;
    }

    static void BrickFoot(Node3D face, float w, float h, Random rng)
    {
        Box(face, w, h, 0.08f, BrickJoint, new Vector3(0, h / 2, 0.03f));
        BrickWall(Group(face, new Vector3(0, 0, -0.012f)), w, h, rng);
        Box(face, w, 0.06f, 0.14f, StoneLight, new Vector3(0, h + 0.02f, 0.0f));
    }

    // ---------------------------------------------------------------- harbour (6 × 5)

    /// <summary>A board along a hull from a to b, <paramref name="h"/> high.</summary>
    static void Strake(Node3D root, Vector3 a, Vector3 b, float h, float t, Material mat)
    {
        var z = (b - a).Normalized();
        var x = Vector3.Up.Cross(z).Normalized();
        Box(root, t, h, a.DistanceTo(b) + 0.02f, mat, (a + b) / 2).Basis = new Basis(x, z.Cross(x), z);
    }

    /// <summary>The boat shed: stone quay, a timber slip out of the open front with a hull on the stocks, a tiled roof, the crane on the right.</summary>
    public static Node3D HarbourShed()
    {
        var root = new Node3D();
        var rng = Start(553);
        const float w = 5.5f, cz = 0.8f, d = 3.0f, y = 0.2f, h = 2.45f, zf = cz - d / 2, bx = -0.75f;
        StoneBody(root, 5.86f, 0.62f, 3.26f, -0.42f, Masonry, rng, 0, cz, 0.2f, false);
        for (int i = 0; i < 14; i++) Box(root, 0.39f, 0.04f, 3.1f, Pick(rng, Boards), new Vector3(-2.63f + i * 0.405f, 0.2f + i % 3 * 0.007f, cz));
        // The slip: cross boards falling to the water, greased rails.
        for (int i = 0; i < 9; i++) Box(root, 2.5f + i % 2 * 0.08f, 0.1f, 0.19f, Pick(rng, Boards), new Vector3(bx, 0.12f - i * 0.012f, -0.92f - i * 0.205f));
        foreach (float x in new[] { bx - 0.75f, bx + 0.75f }) Box(root, 0.14f, 0.12f, 4.5f, WoodDark, new Vector3(x, 0.24f, -0.15f), new Vector3(-1.6f, 0, 0));
        // Posts with braces, boarded walls; the front is open on the left.
        foreach (float x in new[] { -2.75f, 0.95f, 2.75f })
        foreach (float z in new[] { zf, zf + d })
        {
            Box(root, 0.2f, h, 0.2f, WoodDark, new Vector3(x, y + h / 2, z));
            Box(root, 0.3f, 0.14f, 0.3f, StoneLight, new Vector3(x, 0.26f, z));
        }
        foreach (var (at, yaw, len) in new[] { (new Vector3(0, y, zf + d), 180f, w), (new Vector3(-w / 2, y, cz), 90f, d), (new Vector3(w / 2, y, cz), -90f, d), (new Vector3(1.85f, y, zf), 0f, 1.8f) })
        {
            var face = Group(root, at, yaw);
            Slab(face, len, h, 0.07f, Boards[2]);
            BoardWall(face, len - 0.1f, h, Boards, rng, 0.22f);
            Box(face, len, 0.12f, 0.12f, WoodDark, new Vector3(0, h - 0.06f, -0.02f));
            if (yaw is 90f or -90f) Window(face, 0, 1.35f, 0.62f, 0.55f, C(0.28f, 0.46f, 0.56f));
            if (yaw == 180f) foreach (float x in new[] { -1.4f, 1.4f }) Window(face, x, 1.35f, 0.6f, 0.55f, C(0.28f, 0.46f, 0.56f));
        }
        foreach (var (x, s) in new[] { (-2.75f, 1f), (0.95f, -1f) }) Beam(root, new Vector3(x + s * 0.05f, 1.95f, zf), new Vector3(x + s * 0.62f, 2.55f, zf), 0.12f, Wood);
        Box(root, 3.9f, 0.18f, 0.2f, WoodDark, new Vector3(-0.9f, y + h - 0.02f, zf - 0.02f));
        float ridge = Gable(Group(root, new Vector3(0, 0, cz)), w, d, y + h, 1.42f, 0.3f, 0.36f, 7, 0.36f, 0.06f, Teal, Boards[0], WoodLight, rng, 0.16f);
        foreach (float s in new[] { -1f, 1f }) // round windows in the gables
        {
            var gable = Group(root, new Vector3(s * w / 2, y + h, cz), -90 * s);
            Box(gable, 0.13f, 1.25f, 0.09f, WoodDark, new Vector3(0, 0.62f, 0.012f));
            RoundWindow(gable, 0, 0.5f, 0.2f, Cream);
        }
        // Door with a lamp and a life belt beside it.
        var wall = Group(root, new Vector3(1.85f, y, zf - 0.02f));
        Door(wall, -0.18f, 0, 0.76f, 1.55f, C(0.28f, 0.46f, 0.56f), WoodLight);
        Lantern(wall, new Vector3(-0.18f, 1.86f, -0.14f), 1.5f);
        Ring(wall, 0.11f, 0.23f, Cream, new Vector3(0.58f, 1.3f, -0.09f), new Vector3(90, 0, 0), 16);
        foreach (float a in new[] { 0f, 90f, 180f, 270f })
            Box(wall, 0.13f, 0.09f, 0.135f, Red, new Vector3(0.58f + Mathf.Cos(Mathf.DegToRad(a)) * 0.17f, 1.3f + Mathf.Sin(Mathf.DegToRad(a)) * 0.17f, -0.09f), new Vector3(0, 0, a));
        // A golden anchor hangs from the eave as the sign.
        var sign = Group(root, new Vector3(bx, 1.84f, zf - 0.55f));
        foreach (float s in new[] { -1f, 1f }) Cyl(sign, 0.012f, 0.012f, 0.24f, Iron, new Vector3(s * 0.1f, 0.46f, 0), null, 5);
        Ring(sign, 0.05f, 0.09f, Gold, new Vector3(0, 0.33f, 0), new Vector3(90, 0, 0), 10);
        Box(sign, 0.07f, 0.56f, 0.06f, Gold, Vector3.Zero);
        Box(sign, 0.34f, 0.06f, 0.075f, Gold, new Vector3(0, 0.19f, 0));
        for (int i = 0; i < 7; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 7;
            Box(sign, 0.065f, 0.16f, 0.055f + i % 2 * 0.012f, Gold, new Vector3(Mathf.Cos(a) * 0.27f, -0.04f - Mathf.Sin(a) * 0.25f, 0), new Vector3(0, 0, -Mathf.RadToDeg(a)));
        }
        foreach (float s in new[] { -1f, 1f }) Box(sign, 0.13f, 0.13f, 0.05f, Gold, new Vector3(s * 0.27f, -0.03f, 0), new Vector3(0, 0, 45));
        // The hull on the stocks: keel, ribs, three strakes on the way up, a stem post.
        const float z0 = -1.35f, z1 = 1.95f;
        const int st = 8;
        float Half(float t) => 0.12f + 0.66f * Mathf.Pow(Mathf.Sin(Mathf.Pi * Mathf.Clamp(0.1f + t * 0.8f, 0, 1)), 0.75f) - (t < 0.5f ? 0.14f * (0.5f - t) : 0f);
        Box(root, 0.13f, 0.16f, z1 - z0, WoodLight, new Vector3(bx, 0.55f, (z0 + z1) / 2));
        Beam(root, new Vector3(bx, 0.52f, z0 + 0.05f), new Vector3(bx, 1.62f, z0 - 0.28f), 0.12f, WoodLight);
        Beam(root, new Vector3(bx, 0.52f, z1), new Vector3(bx, 1.4f, z1 + 0.08f), 0.12f, WoodLight);
        foreach (float z in new[] { -0.7f, 1.2f })
        {
            Box(root, 1.35f, 0.14f, 0.2f, WoodDark, new Vector3(bx, 0.38f, z));
            foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(bx + s * 0.95f, 0.24f, z), new Vector3(bx + s * 0.66f, 0.98f, z), 0.08f, Wood);
        }
        for (int i = 0; i <= st; i++)
        {
            float t = i / (float)st, z = Mathf.Lerp(z0 + 0.1f, z1 - 0.05f, t), q = Half(t);
            foreach (float s in new[] { -1f, 1f })
            {
                Beam(root, new Vector3(bx, 0.6f, z), new Vector3(bx + s * q * 0.78f, 0.78f, z), 0.065f, Cut);
                Beam(root, new Vector3(bx + s * q * 0.78f, 0.75f, z), new Vector3(bx + s * q * 0.94f, 1.42f, z), 0.065f, Cut);
                if (i == st) continue;
                float t1 = (i + 1f) / st, zn = Mathf.Lerp(z0 + 0.1f, z1 - 0.05f, t1), q1 = Half(t1);
                for (int k = 0; k < 3; k++)
                {
                    float up = 0.8f + k * 0.18f, f = 0.86f + k * 0.045f;
                    if (k == 2 && i > 4) continue; // the third strake is not finished
                    Strake(root, new Vector3(bx + s * q * f, up, z), new Vector3(bx + s * q1 * f, up, zn), 0.2f, 0.04f, Boards[(i + k) % 4]);
                }
            }
        }
        // Timber, barrels, crates, rope, oars, nets drying at the closed front.
        for (int i = 0; i < 6; i++) Box(root, 0.2f, 0.08f, 2.0f, i % 2 == 0 ? WoodLight : Cut, new Vector3(-2.42f + i % 3 * 0.22f, 0.29f + i / 3 * 0.09f, 0.55f + i / 3 * 0.06f));
        foreach (var (x, z, r) in new[] { (1.5f, 1.8f, 0.22f), (2.1f, 1.85f, 0.22f), (1.8f, 1.35f, 0.2f) }) Barrel(root, new Vector3(x, 0.22f, z), r, 0.6f);
        for (int i = 0; i < 3; i++) Ring(root, 0.13f - i * 0.012f, 0.25f - i * 0.012f, i == 1 ? Thatch[1] : Rope, new Vector3(0.82f, 0.14f + i * 0.075f, -1.42f), null, 14);
        Box(root, 0.9f, 0.14f, 1.4f, Joint, new Vector3(1.0f, 0.02f, -1.45f)); // quay in front of the door
        Box(root, 1.6f, 0.13f, 1.4f, Joint, new Vector3(2.15f, 0.015f, -1.45f));
        for (int i = 0; i < 6; i++)
        for (int k = 0; k < 3; k++) Box(root, 0.36f, 0.03f, 0.42f, Pick(rng, Masonry), new Vector3(0.78f + i * 0.39f, 0.092f + (i + k) % 3 * 0.007f, -1.0f - k * 0.45f));
        Barrel(root, new Vector3(1.22f, 0.1f, -1.02f), 0.17f, 0.46f);
        Crate(root, new Vector3(1.32f, 0.1f, -1.72f), 0.36f, 14);
        Basket(root, new Vector3(1.75f, 0.1f, -1.82f), 0.17f, C(0.62f, 0.70f, 0.76f), rng);
        foreach (float x in new[] { -2.58f, 0.58f }) // mooring posts with rope
        {
            Cyl(root, 0.13f, 0.15f, 1.5f, WoodDark, new Vector3(x, 0.05f, -2.25f), null, 8);
            Cyl(root, 0.155f, 0.155f, 0.16f, Rope, new Vector3(x, 0.55f, -2.25f), null, 8);
            Cyl(root, 0.15f, 0.15f, 0.05f, Iron, new Vector3(x, 0.81f, -2.25f), null, 8);
        }
        foreach (var (x, lean) in new[] { (-2.92f, 0.1f), (-2.94f, 0.28f) }) // oars on the left wall
        {
            Beam(root, new Vector3(x, 0.15f, 0.2f + lean), new Vector3(x + 0.03f, 1.75f, 0.0f + lean), 0.045f, WoodLight);
            Box(root, 0.035f, 0.5f, 0.15f, Cream, new Vector3(x + 0.03f, 1.9f, -0.02f + lean), new Vector3(-7, 0, 0));
        }
        // A gull on the ridge.
        var gull = Group(root, new Vector3(1.7f, ridge + 0.12f, cz), 30);
        Ball(gull, 0.09f, Cream, new Vector3(0, 0.05f, 0), new Vector3(1.6f, 0.9f, 0.9f), 8);
        Ball(gull, 0.06f, Cream, new Vector3(0.13f, 0.14f, 0), null, 7);
        Box(gull, 0.2f, 0.03f, 0.17f, Stone, new Vector3(-0.05f, 0.1f, 0), new Vector3(0, 0, 8));
        Box(gull, 0.07f, 0.025f, 0.025f, Gold, new Vector3(0.21f, 0.135f, 0));
        Crane(Group(root, new Vector3(2.35f, 0, -1.55f)), rng);
        return root;
    }

    /// <summary>The quay crane: a braced mast on a stone block, a jib over the water with block, hook and a sling load, a crank winch.</summary>
    static void Crane(Node3D root, Random rng)
    {
        StoneBody(root, 0.72f, 0.3f, 0.72f, 0, Masonry, rng, 0, 0, 0.15f, false);
        Box(root, 0.22f, 3.1f, 0.22f, WoodDark, new Vector3(0, 1.75f, 0));
        foreach (float y in new[] { 0.45f, 1.7f, 3.05f }) Box(root, 0.27f, 0.09f, 0.27f, Iron, new Vector3(0, y, 0));
        foreach (float a in new[] { 0f, 90f, 180f, 270f }) Beam(Group(root, Vector3.Zero, a), new Vector3(0, 0.3f, 0.32f), new Vector3(0, 0.85f, 0.09f), 0.09f, Wood);
        Vector3 back = new(0.05f, 3.1f, 0.36f), tip = new(-0.25f, 3.8f, -1.75f);
        Beam(root, back, tip, 0.17f, Wood);
        Beam(root, new Vector3(0, 1.95f, -0.05f), new Vector3(-0.12f, 3.42f, -0.8f), 0.12f, Wood);
        Box(root, 0.21f, 0.1f, 0.1f, Iron, tip);
        Cyl(root, 0.13f, 0.13f, 0.07f, Brass, tip + new Vector3(0, -0.12f, 0.06f), new Vector3(0, 0, 90), 14);
        Cyl(root, 0.016f, 0.016f, 1.75f, Rope, new Vector3(-0.25f, 2.78f, -1.77f), null, 5);
        Beam(root, new Vector3(-0.24f, 3.78f, -1.62f), new Vector3(0.0f, 1.05f, 0.24f), 0.022f, Rope);
        Ball(root, 0.09f, Iron, new Vector3(-0.25f, 1.92f, -1.77f), null, 8);
        Ring(root, 0.045f, 0.085f, Steel, new Vector3(-0.25f, 1.79f, -1.77f), new Vector3(90, 0, 0), 10);
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(-0.25f, 1.76f, -1.77f), new Vector3(-0.25f + s * 0.2f, 1.46f, -1.77f), 0.022f, Rope);
        Crate(root, new Vector3(-0.25f, 1.05f, -1.77f), 0.42f, 0);
        // Winch.
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.06f, 0.46f, 0.3f, WoodDark, new Vector3(s * 0.24f, 0.98f, 0.24f));
        Cyl(root, 0.12f, 0.12f, 0.42f, Rope, new Vector3(0, 1.0f, 0.26f), new Vector3(0, 0, 90), 10);
        Cyl(root, 0.17f, 0.17f, 0.045f, Brass, new Vector3(0.3f, 1.0f, 0.26f), new Vector3(0, 0, 90), 12);
        Beam(root, new Vector3(0.36f, 1.0f, 0.26f), new Vector3(0.36f, 1.24f, 0.36f), 0.035f, Iron);
        Cyl(root, 0.03f, 0.03f, 0.16f, WoodLight, new Vector3(0.44f, 1.24f, 0.36f), new Vector3(0, 0, 90), 7);
    }
}
