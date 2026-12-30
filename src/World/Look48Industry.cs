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

    // ---------------------------------------------------------------- mechanics' workshop (4 × 4)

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
