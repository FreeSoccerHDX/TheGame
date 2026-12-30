using System;
using Godot;

namespace Gnomeworks.World;

// 0.48: third round of new looks, the stone buildings: tower, cannon tower, castle, stone house and war academy. The model
// classes add what moves (archers, the cannon, portcullis lights).
static partial class Look48
{
    static readonly StandardMaterial3D[] Ashlars = { StoneLight, C(0.72f, 0.70f, 0.66f), C(0.65f, 0.64f, 0.61f), C(0.75f, 0.72f, 0.66f), C(0.61f, 0.59f, 0.55f) };
    static readonly StandardMaterial3D ClanGreen = C(0.25f, 0.45f, 0.30f), ClanGreenDark = C(0.18f, 0.33f, 0.23f);

    // ---------------------------------------------------------------- shared parts

    /// <summary>A round (many-sided) wall of single stones in courses round a plain core; the radius of a course comes from <paramref name="radius"/> (0 = bottom … 1 = top).</summary>
    static void RoundCourses(Node3D root, Vector3 at, float height, int courses, int sides, Func<float, float> radius, Material core, StandardMaterial3D[] tones, Random rng)
    {
        float step = height / courses;
        for (int c = 0; c < courses; c++)
        {
            float cy = (c + 0.5f) * step, r = radius(c / Math.Max(1f, courses - 1f));
            Cyl(root, r - 0.045f, r - 0.035f, step + 0.004f, core, at + new Vector3(0, cy, 0), null, sides * 2);
            _detail = true;
            for (int i = 0; i < sides; i++)
            {
                float a = Mathf.Tau * (i + c % 2 * 0.5f) / sides, q = r - 0.065f + R(rng, 0f, 0.018f);
                Box(root, 2f * r * Mathf.Tan(Mathf.Pi / sides) - 0.025f, step - 0.025f - i % 2 * 0.012f, 0.14f, Pick(rng, tones), at + new Vector3(Mathf.Sin(a) * q, cy, Mathf.Cos(a) * q), new Vector3(0, Mathf.RadToDeg(a), 0));
            }
            _detail = false;
        }
    }

    /// <summary>Battlements round a circle: blocks with a dark cap.</summary>
    static void RoundMerlons(Node3D root, Vector3 at, float r, int n, float w, float h, float t)
    {
        for (int i = 0; i < n; i++)
        {
            float a = (i + 0.5f) * Mathf.Tau / n;
            var turn = new Vector3(0, Mathf.RadToDeg(a), 0);
            var p = at + new Vector3(Mathf.Sin(a) * r, h / 2, Mathf.Cos(a) * r);
            Box(root, w, h, t, Ashlars[i % 4], p, turn);
            Box(root, w + 0.05f, 0.06f, t + 0.05f, StoneDark, p + new Vector3(0, h / 2 + 0.02f, 0), turn);
        }
    }

    /// <summary>Battlements along a wall face from −w/2 to w/2 (−z outwards), standing on y = 0.</summary>
    static void Merlons(Node3D face, float w, int n, float h, float t, float z = 0f)
    {
        float pitch = w / n;
        for (int i = 0; i < n; i++)
        {
            float x = -w / 2 + (i + 0.5f) * pitch;
            Box(face, pitch * 0.6f, h, t, Ashlars[i % 4], new Vector3(x, h / 2, z));
            Box(face, pitch * 0.6f + 0.05f, 0.06f, t + 0.05f, StoneDark, new Vector3(x, h + 0.02f, z));
        }
    }

    /// <summary>An arrow slit: a dark cross in a light stone frame.</summary>
    static void Slit(Node3D face, float x, float y, float h = 0.55f)
    {
        Box(face, 0.26f, h + 0.18f, 0.06f, StoneLight, new Vector3(x, y, -0.02f));
        Box(face, 0.08f, h, 0.05f, Dark, new Vector3(x, y, -0.036f));
        Box(face, 0.18f, 0.07f, 0.045f, Dark, new Vector3(x, y + h * 0.12f, -0.034f));
    }

    /// <summary>Ivy climbing a wall face from its foot.</summary>
    static void Ivy(Node3D face, float x, float w, float h, Random rng)
    {
        int n = Mathf.RoundToInt(w * h * 14);
        for (int i = 0; i < n; i++)
        {
            float t = (i + 0.5f) / n;
            Ball(face, R(rng, 0.07f, 0.13f), i % 3 == 0 ? LeafLight : Leaf, new Vector3(x + R(rng, -0.5f, 0.5f) * w * (1.1f - t), t * h, -0.02f), new Vector3(1f, 1f, 0.45f), 6);
        }
    }

    /// <summary>A burning torch in an iron holder on a wall face.</summary>
    static void Torch(Node3D face, float x, float y)
    {
        Beam(face, new Vector3(x, y - 0.26f, 0.05f), new Vector3(x, y + 0.1f, -0.14f), 0.045f, WoodDark);
        Cyl(face, 0.06f, 0.035f, 0.09f, Iron, new Vector3(x, y + 0.11f, -0.145f), null, 7);
        Cyl(face, 0f, 0.05f, 0.17f, Glass, new Vector3(x, y + 0.23f, -0.145f), null, 6);
    }

    /// <summary>A square stone tower body that narrows a little: courses of single stones with corner stones round a plain core.</summary>
    static void SquareTower(Node3D root, float cx, float cz, float y, float height, int courses, float half0, float half1, Random rng)
    {
        float step = height / courses;
        for (int c = 0; c < courses; c++)
        {
            float half = Mathf.Lerp(half0, half1, c / (courses - 1f)), cy = y + (c + 0.5f) * step;
            Box(root, 2 * half - 0.05f, step + 0.004f, 2 * half - 0.05f, Joint, new Vector3(cx, cy, cz));
            for (int k = 0; k < 4; k++)
            {
                float sx = k % 2 == 0 ? -1 : 1, sz = k < 2 ? -1 : 1;
                bool wide = (c + k + k / 2) % 2 == 0;
                float wx = wide ? 0.42f : 0.28f, wz = wide ? 0.28f : 0.42f;
                Box(root, wx, step - 0.02f, wz, c % 3 == 0 ? Ashlars[1] : StoneLight, new Vector3(cx + sx * (half - wx / 2 + 0.018f), cy, cz + sz * (half - wz / 2 + 0.018f)));
            }
            _detail = true;
            for (int s = 0; s < 4; s++)
            {
                var face = Face(root, s, 2 * half, 2 * half, 0, cx, cz);
                float x = -half + 0.36f + R(rng, 0f, 0.1f);
                while (x < half - 0.45f)
                {
                    float len = Math.Min(R(rng, 0.28f, 0.52f), half - 0.34f - x);
                    if (rng.NextDouble() < 0.86) Box(face, len - 0.03f, step - 0.03f, 0.06f, Pick(rng, Masonry), new Vector3(x + len / 2, cy, 0.02f - R(rng, 0f, 0.014f)));
                    x += len;
                }
            }
            _detail = false;
        }
    }

    // ---------------------------------------------------------------- stone tower (2 × 2)

    /// <summary>The stone tower without its archer; the deck lies at height − 1.3 m.</summary>
    public static Node3D StoneTowerBody(float height)
    {
        var root = new Node3D();
        var rng = Start(530);
        float deck = height - 1.3f;
        Box(root, 1.9f, 0.9f, 1.9f, StoneDark, new Vector3(0, -0.42f, 0)); // in the ground, for slopes
        for (int i = 0; i < 2; i++) Box(root, 2.16f - i * 0.05f, 0.2f, 2.16f - i * 0.05f, i == 0 ? StoneDark : Stone, new Vector3(0, 0.1f + i * 0.19f, 0));
        SquareTower(root, 0, 0, 0.36f, deck - 0.5f, Mathf.RoundToInt((deck - 0.5f) / 0.3f), 0.965f, 0.9f, rng);
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, 1.88f, 1.88f, 0);
            Slit(face, 0, deck * 0.76f);
            if (s != 0) Slit(Group(face, new Vector3(0, 0, -0.035f)), 0, deck * 0.3f, 0.45f);
            for (int i = 0; i < 5; i++) // corbels under the platform
            {
                float x = -0.8f + i * 0.4f;
                Box(face, 0.16f, 0.17f, 0.2f, StoneLight, new Vector3(x, deck - 0.24f, 0.0f));
                Box(face, 0.14f, 0.15f, 0.12f, Stone, new Vector3(x, deck - 0.39f, 0.02f));
            }
            var top = Face(root, s, 2.28f, 2.28f, deck + 0.12f);
            Box(top, 2.28f - s % 2 * 0.4f, 0.42f, 0.2f, Joint, new Vector3(0, 0.21f, 0.1f));
            StoneWall(top, 2.24f, 0.42f, Ashlars, rng, 0.21f, 0.9f);
            Merlons(Group(top, new Vector3(0, 0.42f, 0)), 2.28f, 4, 0.4f, 0.2f, 0.1f);
        }
        Box(root, 2.24f, 0.26f, 2.24f, StoneDark, new Vector3(0, deck, 0));
        for (int i = 0; i < 6; i++) Box(root, 1.86f, 0.03f, 0.29f, Pick(rng, Boards), new Vector3(0, deck + 0.14f, -0.775f + i * 0.31f));
        // Arched door with steps, torches, the clan's cloth and ivy on the corner.
        var front = Face(root, 0, 2.02f, 2.02f, 0);
        Door(front, 0, 0.36f, 0.66f, 1.15f, WoodDark, StoneLight, true);
        for (int i = 0; i < 2; i++) Box(root, 1.0f + i * 0.2f, 0.18f, 0.18f, i == 0 ? StoneLight : Stone, new Vector3(0, 0.27f - i * 0.18f, -1.12f - i * 0.12f));
        foreach (float x in new[] { -0.62f, 0.62f }) Torch(front, x, 1.35f);
        WallBanner(Face(root, 0, 1.86f, 1.86f, 0), 0, deck * 0.62f, 0.5f, 0.85f, ClanGreen);
        Ivy(Face(root, 1, 1.98f, 1.98f, 0.1f), 0.5f, 0.6f, 2.3f, rng);
        Flag(root, new Vector3(0.78f, deck + 0.14f, 0.78f), 1.9f, 0.7f, 0.4f, ClanGreen, Gold);
        return root;
    }

    // ---------------------------------------------------------------- cannon tower (2 × 2)

    /// <summary>The cannon tower's drum; LateTowerModels46 adds the cannon and the gunner on its deck (4.8 m).</summary>
    public static Node3D CannonTowerBody()
    {
        var root = new Node3D();
        var rng = Start(531);
        Cyl(root, 0.97f, 0.99f, 0.8f, StoneDark, new Vector3(0, -0.3f, 0), null, 24);
        RoundCourses(root, new Vector3(0, 0.0f, 0), 0.5f, 2, 12, _ => 1.03f, StoneDark, Masonry, rng);
        RoundCourses(root, new Vector3(0, 0.5f, 0), 3.8f, 14, 11, t => Mathf.Lerp(0.95f, 0.84f, t), Joint, Ashlars, rng);
        foreach (var (y, r) in new[] { (1.72f, 0.985f), (3.35f, 0.935f) })
        {
            Cyl(root, r, r + 0.01f, 0.17f, Brass, new Vector3(0, y, 0), null, 24);
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.Tau / 12;
                Ball(root, 0.035f, Iron, new Vector3(Mathf.Sin(a) * (r + 0.01f), y, Mathf.Cos(a) * (r + 0.01f)), null, 5);
            }
        }
        // The deck on corbels, planks, battlements.
        for (int i = 0; i < 12; i++)
        {
            float a = i * Mathf.Tau / 12;
            Box(root, 0.16f, 0.24f, 0.3f, StoneLight, new Vector3(Mathf.Sin(a) * 0.93f, 4.34f, Mathf.Cos(a) * 0.93f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        Cyl(root, 1.1f, 0.98f, 0.14f, Stone, new Vector3(0, 4.52f, 0), null, 24);
        Cyl(root, 1.15f, 1.15f, 0.2f, StoneDark, new Vector3(0, 4.69f, 0), null, 24);
        Cyl(root, 0.9f, 0.9f, 0.03f, Boards[1], new Vector3(0, 4.8f, 0), null, 20);
        RoundMerlons(root, new Vector3(0, 4.76f, 0), 1.03f, 8, 0.5f, 0.42f, 0.2f);
        // Door in a brass-bound frame, loopholes, powder hoist at the back.
        var front = Group(root, new Vector3(0, 0, -0.96f));
        Door(front, 0, 0.12f, 0.62f, 1.15f, WoodDark, StoneLight, true);
        Box(root, 0.95f, 0.13f, 0.24f, StoneLight, new Vector3(0, 0.065f, -1.12f));
        foreach (float s in new[] { -1f, 1f }) Slit(Group(root, new Vector3(s * 0.9f, 0, 0), -90 * s), 0, 2.5f);
        Slit(Group(root, new Vector3(0, 0, -0.92f)), 0, 2.5f);
        Beam(root, new Vector3(0, 4.2f, 0.8f), new Vector3(0, 4.2f, 1.3f), 0.1f, WoodDark);
        Cyl(root, 0.1f, 0.1f, 0.1f, Brass, new Vector3(0, 4.12f, 1.22f), new Vector3(0, 0, 90), 10);
        Cyl(root, 0.014f, 0.014f, 2.85f, Rope, new Vector3(0, 2.675f, 1.31f), null, 5);
        Barrel(root, new Vector3(0, 1.1f, 1.31f), 0.15f, 0.36f);
        foreach (var (x, z, y) in new[] { (-0.78f, 1.02f, 0.0f), (-0.55f, 1.08f, 0.0f), (-0.67f, 1.05f, 0.18f) }) Ball(root, 0.12f, Iron, new Vector3(x, y + 0.11f, z), null, 9);
        Barrel(root, new Vector3(0.75f, 0, 0.98f), 0.16f, 0.42f);
        Torch(Group(root, new Vector3(0.44f, 0, -0.88f), -22), 0, 1.25f);
        return root;
    }

    // ---------------------------------------------------------------- castle (8 × 8)

    /// <summary>The castle; its archers stand on the corner towers (5 m). CastleModel adds them.</summary>
    public static Node3D CastleBody(float height)
    {
        var root = new Node3D();
        var rng = Start(532);
        const float half = 3.0f, wall = 3.3f, tower = 5.0f, keepZ = 0.5f;
        Box(root, 6.9f, 0.7f, 6.9f, StoneDark, new Vector3(0, -0.24f, 0));
        for (int i = 0; i < 26; i++) // paving of the yard
            Box(root, R(rng, 0.4f, 0.7f), 0.03f, R(rng, 0.4f, 0.6f), Pick(rng, Masonry), new Vector3(-2.2f + i % 7 * 0.72f, 0.115f + i % 3 * 0.006f, i < 13 ? -2.3f + i / 7 * 0.6f : 2.1f + (i - 13) / 7 * 0.55f));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, 2 * half + 0.65f, 2 * half + 0.65f, 0);
            Slab(face, 5.4f, wall, 0.65f, Joint);
            StoneWall(face, 5.0f, wall - 0.1f, Masonry, rng, 0.33f, 0.72f);
            Box(face, 5.4f, 0.42f, 0.2f, StoneDark, new Vector3(0, 0.21f, 0.0f)); // battered foot
            Box(face, 5.4f, 0.13f, 0.16f, StoneLight, new Vector3(0, wall - 0.12f, -0.02f));
            Merlons(Group(face, new Vector3(0, wall, 0)), 4.6f, 7, 0.48f, 0.24f, 0.09f);
            Box(face, 5.2f, 0.05f, 0.42f, Boards[1], new Vector3(0, wall + 0.02f, 0.45f)); // wall walk
            if (s == 0) continue;
            foreach (float x in new[] { -1.3f, 0f, 1.3f }) Slit(Group(face, new Vector3(0, 0, -0.012f)), x, 1.95f, 0.65f);
            WallBanner(face, s == 2 ? 0.65f : -0.65f, 2.9f, 0.42f, 0.8f, ClanGreen);
        }
        // Gatehouse: two square towers, an arch with a portcullis, a plank bridge.
        const float gz = -half - 0.1f;
        foreach (float x in new[] { -1.08f, 1.08f })
        {
            StoneBody(root, 0.82f, wall + 1.0f, 1.3f, 0, Masonry, rng, x, gz, 0.3f);
            Box(root, 0.96f, 0.14f, 1.44f, StoneDark, new Vector3(x, wall + 1.05f, gz));
            var gate = Group(root, new Vector3(x, 0, gz - 0.65f));
            Slit(gate, 0, wall + 0.35f, 0.4f);
            WallBanner(gate, 0, 3.05f, 0.42f, 1.05f, ClanGreen);
            Torch(gate, 0, 1.55f);
            Spire(root, new Vector3(x, wall + 1.1f, gz), 0.72f, 0.02f, 1.05f, 5, 4, Slate);
        }
        Box(root, 1.4f, 1.75f, 1.12f, Joint, new Vector3(0, wall - 0.12f, gz));
        StoneWall(Group(root, new Vector3(0, 2.75f, gz - 0.56f)), 1.32f, 1.05f, Ashlars, rng, 0.26f, 0.9f);
        Merlons(Group(root, new Vector3(0, wall + 0.75f, gz - 0.5f)), 1.34f, 3, 0.34f, 0.2f, 0.08f);
        Box(root, 1.34f, 2.5f, 0.16f, Dark, new Vector3(0, 1.3f, gz - 0.3f));
        for (int i = 0; i < 7; i++) // the arch
        {
            float a = Mathf.Pi * (i + 0.5f) / 7;
            Box(root, 0.3f, 0.36f, 0.22f, i == 3 ? Ashlars[1] : Ashlars[i % 2 * 4], new Vector3(Mathf.Cos(a) * 0.7f, 2.12f + Mathf.Sin(a) * 0.62f, gz - 0.58f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        foreach (float x in new[] { -0.5f, -0.25f, 0f, 0.25f, 0.5f }) Box(root, 0.06f, 2.3f, 0.06f, Iron, new Vector3(x, 1.35f, gz - 0.46f));
        foreach (float y in new[] { 0.7f, 1.3f, 1.9f, 2.45f }) Box(root, 1.3f, 0.06f, 0.045f, Iron, new Vector3(0, y, gz - 0.46f));
        for (int i = 0; i < 5; i++) Box(root, 1.24f, 0.08f, 0.15f, Boards[i % 4], new Vector3(0, 0.1f - i * 0.012f, gz - 0.6f - i * 0.16f)); // bridge
        foreach (float x in new[] { -0.6f, 0.6f }) Beam(root, new Vector3(x, 0.16f, gz - 1.25f), new Vector3(x, 1.75f, gz - 0.62f), 0.035f, Iron);
        // Keep with lit windows, corner turrets, battlements and the flag.
        float keep = height - 2.2f;
        StoneBody(root, 2.8f, keep - 0.1f, 2.8f, 0, Masonry, rng, 0, keepZ, 0.34f);
        Box(root, 3.12f, 0.5f, 3.12f, StoneDark, new Vector3(0, 0.25f, keepZ));
        Box(root, 3.0f, 0.14f, 3.0f, StoneLight, new Vector3(0, keep - 1.75f, keepZ));
        Box(root, 3.24f, 0.26f, 3.24f, StoneDark, new Vector3(0, keep, keepZ));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, 2.8f, 2.8f, 0, 0, keepZ);
            foreach (float x in new[] { -0.62f, 0.62f })
            {
                Window(face, x, keep - 0.95f, 0.36f, 0.6f, null, false);
                Slit(Group(face, new Vector3(0, 0, -0.012f)), x, keep - 2.6f, 0.5f);
            }
            for (int i = 0; i < 7; i++) Box(face, 0.17f, 0.18f, 0.2f, StoneLight, new Vector3(-1.2f + i * 0.4f, keep - 0.23f, -0.03f));
            var top = Face(root, s, 3.24f, 3.24f, keep + 0.13f, 0, keepZ);
            Merlons(top, 2.4f, 4, 0.5f, 0.24f, 0.13f);
        }
        WallBanner(Face(root, 0, 2.8f, 2.8f, 0, 0, keepZ), 0, keep - 0.5f, 0.55f, 1.5f, ClanGreen);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
        {
            var at = new Vector3(x * 1.5f, keep - 0.75f, keepZ + z * 1.5f);
            Cyl(root, 0.4f, 0.12f, 0.5f, StoneDark, at + new Vector3(0, -0.25f, 0), null, 12);
            RoundCourses(root, at, 1.5f, 5, 8, _ => 0.44f, Joint, Ashlars, rng);
            Cyl(root, 0.52f, 0.46f, 0.1f, StoneDark, at + new Vector3(0, 1.54f, 0), null, 14);
            Spire(root, at + new Vector3(0, 1.58f, 0), 0.58f, 0.02f, 1.0f, 5, 8, Slate);
            Ball(root, 0.06f, Gold, at + new Vector3(0, 2.6f, 0), null, 6);
        }
        Flag(root, new Vector3(0, keep + 0.1f, keepZ), 2.2f, 1.15f, 0.62f, ClanGreen, Gold);
        // Corner towers: open in front for the archers, roofed at the back.
        for (int i = 0; i < 4; i++)
        {
            var at = new Vector3(i % 2 == 0 ? -half : half, 0, i < 2 ? -half : half);
            Cyl(root, 0.94f, 0.96f, 0.8f, StoneDark, at + new Vector3(0, -0.3f, 0), null, 20);
            RoundCourses(root, at, 0.6f, 2, 10, _ => 0.98f, StoneDark, Masonry, rng);
            RoundCourses(root, at + new Vector3(0, 0.6f, 0), tower - 0.75f, 13, 10, t => Mathf.Lerp(0.9f, 0.82f, t), Joint, Masonry, rng);
            Cyl(root, 0.93f, 0.93f, 0.12f, StoneLight, at + new Vector3(0, 2.75f, 0), null, 20);
            Cyl(root, 1.0f, 0.82f, 0.26f, Stone, at + new Vector3(0, tower - 0.05f, 0), null, 20);
            Cyl(root, 1.03f, 1.03f, 0.14f, StoneDark, at + new Vector3(0, tower + 0.14f, 0), null, 20);
            RoundMerlons(root, at + new Vector3(0, tower + 0.2f, 0), 0.92f, 8, 0.4f, 0.42f, 0.18f);
            foreach (float a in new[] { 0f, 90f, 180f, 270f })
            {
                var side = Group(root, at, a);
                Slit(Group(side, new Vector3(0, 0, -0.87f)), 0, 3.7f, 0.5f);
            }
            if (i < 2) continue;
            foreach (float a in new[] { 45f, 135f, 225f, 315f })
                Box(root, 0.11f, 1.3f, 0.11f, WoodDark, at + new Vector3(Mathf.Sin(Mathf.DegToRad(a)) * 0.68f, tower + 0.84f, Mathf.Cos(Mathf.DegToRad(a)) * 0.68f), new Vector3(0, a, 0));
            Spire(root, at + new Vector3(0, tower + 1.44f, 0), 1.16f, 0.03f, 1.75f, 7, 10, Slate);
            Ball(root, 0.08f, Gold, at + new Vector3(0, tower + 3.24f, 0), null, 7);
        }
        // Yard: a barrel, crates and hay by the walls outside, ivy.
        Ivy(Face(root, 1, 6.65f, 6.65f, 0.1f), 1.2f, 1.0f, 2.2f, rng);
        Ivy(Face(root, 0, 6.65f, 6.65f, 0.1f), -2.0f, 0.5f, 1.6f, rng);
        Barrel(root, new Vector3(1.95f, 0.05f, -3.62f), 0.2f, 0.52f);
        Crate(root, new Vector3(2.3f, 0.05f, -3.85f), 0.36f, 18);
        return root;
    }

    // ---------------------------------------------------------------- stone house (6 × 6)

    /// <summary>The stone house: two storeys of light stone, a gabled middle, a slate roof with two chimneys.
    /// 0.52.1 levels: 1 = dormers, a round bay tower at the left corner; 2 = towers at both corners, copper roofs, a lantern on the ridge.</summary>
    public static Node3D StoneHouse(int tier = 0)
    {
        var root = new Node3D();
        var rng = Start(533 + (tier > 0 ? 160 + tier : 0));
        var roof = tier >= 2 ? CopperTiles : Slate;
        const float w = 5.1f, d = 4.6f, y = 0.35f, h1 = 2.2f, h2 = 1.9f, eave = y + h1 + h2;
        var blue = C(0.25f, 0.39f, 0.52f);
        StoneBody(root, 5.7f, y, 5.3f, 0, Masonry, rng, 0, 0, 0.18f);
        StoneBody(root, w, h1, d, y, Ashlars, rng, 0, 0, 0.28f);
        StoneBody(root, w - 0.04f, h2, d - 0.04f, y + h1, Ashlars, rng, 0, 0, 0.28f);
        Box(root, w + 0.18f, 0.14f, d + 0.18f, StoneLight, new Vector3(0, y + h1, 0));
        Box(root, w + 0.22f, 0.16f, d + 0.22f, StoneLight, new Vector3(0, eave - 0.06f, 0));
        for (int s = 0; s < 4; s++)
        {
            var face = Group(Face(root, s, w, d, y), new Vector3(0, 0, -0.012f));
            foreach (float x in s % 2 == 0 ? new[] { -1.75f, 1.75f } : new[] { -1.15f, 1.15f })
            {
                Window(face, x, 1.2f, 0.56f, 0.78f, blue);
                Window(face, x, h1 + 0.98f, 0.52f, 0.72f, blue);
                if (s == 0) FlowerBox(face, x, 0.64f, 0.8f, x < 0 ? Red : Gold);
            }
            if (s == 2) Window(face, 0, h1 + 0.98f, 0.52f, 0.72f, blue);
        }
        // The middle of the front stands out under its own gable, with the door and a balcony.
        StoneBody(root, 1.9f, h1 + h2 + 0.2f, 0.5f, y, Ashlars, rng, 0, -d / 2 - 0.02f, 0.28f);
        var front = Group(root, new Vector3(0, y, -d / 2 - 0.28f));
        Door(front, 0, 0, 0.92f, 1.5f, blue, StoneLight, true);
        foreach (float x in new[] { -0.72f, 0.72f }) Lantern(front, new Vector3(x, 1.5f, -0.12f), 1.7f);
        Window(front, 0, h1 + 1.0f, 0.6f, 0.95f, blue);
        Box(front, 1.6f, 0.1f, 0.5f, StoneLight, new Vector3(0, h1 + 0.12f, -0.22f));
        for (int i = 0; i < 9; i++) Box(front, 0.035f, 0.42f, 0.035f, Iron, new Vector3(-0.74f + i * 0.185f, h1 + 0.37f, -0.44f));
        Box(front, 1.6f, 0.05f, 0.06f, Iron, new Vector3(0, h1 + 0.6f, -0.44f));
        foreach (float x in new[] { -0.6f, 0.6f }) Beam(front, new Vector3(x, h1 - 0.24f, -0.02f), new Vector3(x, h1 + 0.08f, -0.36f), 0.09f, StoneLight);
        for (int i = 0; i < 2; i++) Box(root, 1.5f + i * 0.3f, 0.17f, 0.24f, i == 0 ? StoneLight : Stone, new Vector3(0, 0.25f - i * 0.17f, -2.74f - i * 0.16f));
        Gable(root, w, d, eave, 2.05f, 0.16f, 0.2f, 9, 0.36f, 0.06f, roof, Ashlars[2], WoodDark, rng);
        FrontGable(root, 0, -1.55f, 2.1f, 1.9f, eave + 0.18f, 0.95f, 5, 0.3f, roof, Ashlars[2], WoodDark, rng);
        RoundWindow(Group(root, new Vector3(0, eave + 0.3f, -2.6f)), 0, 0.22f, 0.2f, WoodLight);
        foreach (int s in new[] { 1, 3 }) foreach (float x in new[] { -0.45f, 0.45f }) Window(Face(root, s, w, d, eave), x, 0.6f, 0.34f, 0.5f, null, false);
        foreach (float x in new[] { -1.75f, 1.75f }) Chimney(root, new Vector3(x, eave + 0.9f, 0.75f), 0.52f, 1.75f, Masonry, rng);
        Ivy(Face(root, 0, w, d, y), 2.35f, 0.45f, 2.4f, rng);
        foreach (float x in new[] { -2.4f, -1.2f, 1.2f, 2.4f }) Plant(root, new Vector3(x, 0.02f, -2.82f), 0.2f, Mathf.Abs(x) > 2 ? Cream : Red, rng);
        Barrel(root, new Vector3(-2.35f, 0.02f, 2.78f), 0.18f, 0.5f, Water);
        if (tier == 0) return root;
        var measure = new Roof(0, 0, w, eave, 2.05f, d + 0.16f);
        foreach (float x in new[] { -1.72f, 1.72f }) Dormer(root, measure, x, 0.8f, roof, rng);
        foreach (float x in new[] { -1.3f, 0f, 1.3f }) Dormer(root, measure, x, 0.8f, roof, rng, true);
        foreach (float s in tier == 1 ? new[] { 1f } : new[] { -1f, 1f }) // corner towers
        {
            var at = new Vector3(s * 2.42f, 0, -2.18f);
            float high = eave + (tier == 1 ? 0.45f : 0.8f);
            Cyl(root, 0.56f, 0.6f, high, Ashlars[1], at + new Vector3(0, high / 2, 0), null, 14);
            foreach (float at_ in new[] { 0.3f, y + h1, eave - 0.05f }) Cyl(root, 0.66f, 0.66f, 0.13f, StoneLight, at + new Vector3(0, at_, 0), null, 14);
            foreach (float a in new[] { s * -90f, s * -45f, 0f })
                foreach (float wy in new[] { 1.35f, y + h1 + 0.95f }) Window(Group(root, at + Turn(-90 - a, 0.55f), a), 0, wy, 0.26f, 0.62f, null, false);
            Cyl(root, 0.68f, 0.68f, 0.12f, StoneLight, at + new Vector3(0, high, 0), null, 14);
            Spire(root, at + new Vector3(0, high + 0.05f, 0), 0.78f, 0.03f, 1.55f, 6, 14, roof);
            Ball(root, 0.09f, Brass, at + new Vector3(0, high + 1.64f, 0), null, 8);
        }
        if (tier == 1) return root;
        Cupola(root, new Vector3(0, measure.Ridge, 0), 1.3f, CopperTiles, Ashlars[1], LampGlass);
        Crest(root, measure with { X = -1.5f, W = 1.6f });
        Crest(root, measure with { X = 1.5f, W = 1.6f });
        return root;
    }

    // ---------------------------------------------------------------- war academy (6 × 6)

    /// <summary>A straw training dummy on a post, as tall as a figure.</summary>
    static void Dummy(Node3D root, float x, float z, float yaw)
    {
        var n = Group(root, new Vector3(x, 0.12f, z), yaw);
        Cyl(n, 0.045f, 0.055f, 1.75f, WoodDark, new Vector3(0, 0.87f, 0), null, 6);
        Beam(n, new Vector3(-0.48f, 1.26f, 0), new Vector3(0.48f, 1.26f, 0), 0.08f, WoodDark);
        Cyl(n, 0.23f, 0.19f, 0.62f, Thatch[2], new Vector3(0, 1.08f, 0), null, 9);
        foreach (float y in new[] { 0.9f, 1.26f }) Cyl(n, 0.235f, 0.235f, 0.05f, Rope, new Vector3(0, y, 0), null, 9);
        Ball(n, 0.16f, Thatch[0], new Vector3(0, 1.58f, 0), null, 8);
        Cyl(n, 0.02f, 0.19f, 0.16f, Iron, new Vector3(0, 1.72f, 0), null, 9);
        Cyl(n, 0.14f, 0.14f, 0.04f, Red, new Vector3(0, 1.08f, -0.215f), new Vector3(90, 0, 0), 12);
        Cyl(n, 0.07f, 0.07f, 0.05f, Cream, new Vector3(0, 1.08f, -0.222f), new Vector3(90, 0, 0), 10);
        foreach (float s in new[] { -1f, 1f }) Cyl(n, 0.09f, 0.05f, 0.16f, Thatch[1], new Vector3(s * 0.45f, 1.26f, 0), new Vector3(0, 0, s * 90), 7);
        RoundShield(n, 0.42f, 1.12f, 0.17f, Red, -0.09f);
    }

    /// <summary>The war academy: a gabled stone hall with a keep-like corner tower and the drill yard in front.</summary>
    public static Node3D Academy()
    {
        var root = new Node3D();
        var rng = Start(534);
        const float y = 0.35f, h = 2.8f, w = 4.6f, d = 3.7f, hx = 0.45f, hz = 0.95f, front = hz - d / 2;
        Box(root, 5.9f, 0.1f, 5.9f, StoneDark, new Vector3(0, 0.05f, 0));
        for (int ix = 0; ix < 10; ix++) // paved yard, a lane of light slabs to the door
        for (int iz = 0; iz < 4; iz++)
        {
            float x = -2.63f + ix * 0.585f;
            Box(root, 0.55f, 0.03f, 0.47f, Mathf.Abs(x) < 0.5f ? StoneLight : Pick(rng, Masonry), new Vector3(x, 0.105f + R(rng, 0f, 0.01f), -2.66f + iz * 0.5f));
        }
        StoneBody(root, w + 0.24f, y, d + 0.24f, 0, Masonry, rng, hx, hz, 0.18f);
        StoneBody(root, w, h, d, y, Ashlars, rng, hx, hz, 0.28f);
        foreach (float x in new[] { hx - w / 2, hx + w / 2 }) // buttresses
        foreach (float z in new[] { hz - 1.1f, hz + 0.05f, hz + 1.2f })
        {
            Box(root, 0.34f, h * 0.72f, 0.32f, StoneLight, new Vector3(x, y + h * 0.36f, z));
            Box(root, 0.24f, h * 0.24f, 0.26f, Stone, new Vector3(x, y + h * 0.83f, z));
        }
        Box(root, w + 0.2f, 0.15f, d + 0.2f, StoneDark, new Vector3(hx, y + h - 0.02f, hz));
        var turned = Group(root, new Vector3(hx, 0, hz), 90); // ridge along Z
        float ridge = Gable(turned, d, w, y + h, 1.95f, 0.18f, 0.2f, 8, 0.36f, 0.06f, Slate, Ashlars[2], WoodDark, rng, 0.16f);
        // Arched double door, steps, torches, banners; the emblem of the academy in the gable.
        var face = Group(root, new Vector3(0, y, front));
        Door(face, 0, 0, 1.1f, 1.6f, C(0.45f, 0.16f, 0.13f), StoneLight, true);
        foreach (float x in new[] { -0.85f, 0.85f }) Torch(face, x, 1.5f);
        for (int i = 0; i < 2; i++) Box(root, 1.6f + i * 0.3f, 0.12f, 0.24f, i == 0 ? StoneLight : Stone, new Vector3(0, 0.27f - i * 0.12f, front - 0.24f - i * 0.2f));
        WallBanner(face, 1.35f, 2.5f, 0.46f, 1.25f, Red);
        Window(face, 2.1f, 1.45f, 0.5f, 0.9f);
        for (int s = 1; s < 4; s++)
            foreach (float x in s == 2 ? new[] { -1.4f, 0f, 1.4f } : new[] { -0.55f, 0.6f }) Window(Face(root, s, w, d, y, hx, hz), x, 1.45f, 0.48f, 0.9f);
        var gable = Group(root, new Vector3(hx, y + h + 0.72f, front - 0.02f));
        foreach (float s in new[] { -1f, 1f })
        {
            float z = -0.09f - s * 0.014f;
            Beam(gable, new Vector3(-s * 0.36f, -0.36f, z), new Vector3(s * 0.56f, 0.56f, z), 0.09f, Steel, 0.024f);
            Beam(gable, new Vector3(-s * 0.46f, -0.2f, z - 0.004f), new Vector3(-s * 0.2f, -0.46f, z - 0.004f), 0.06f, Gold, 0.05f);
            Beam(gable, new Vector3(-s * 0.5f, -0.5f, z), new Vector3(-s * 0.36f, -0.36f, z), 0.06f, WoodDark, 0.05f);
        }
        RoundShield(gable, 0, 0, 0.36f, Red, -0.14f);
        // Corner tower with battlements and the flag.
        const float tx = -1.95f, tz = -1.45f, tw = 1.5f, top = 5.1f;
        Box(root, tw + 0.2f, 0.42f, tw + 0.2f, StoneDark, new Vector3(tx, 0.21f, tz));
        SquareTower(root, tx, tz, 0.4f, top - 0.4f, 15, tw / 2, tw / 2 - 0.05f, rng);
        Box(root, tw + 0.22f, 0.2f, tw + 0.22f, StoneDark, new Vector3(tx, top + 0.06f, tz));
        for (int s = 0; s < 4; s++)
        {
            var side = Face(root, s, tw - 0.02f, tw - 0.02f, 0, tx, tz);
            foreach (float at in new[] { 2.6f, 4.15f }) Slit(side, 0, at);
            for (int i = 0; i < 4; i++) Box(side, 0.15f, 0.17f, 0.18f, StoneLight, new Vector3(-0.57f + i * 0.38f, top - 0.12f, 0));
            Merlons(Face(root, s, tw + 0.22f, tw + 0.22f, top + 0.16f, tx, tz), 1.36f, 3, 0.4f, 0.2f, 0.11f);
        }
        WallBanner(Face(root, 0, tw, tw, 0, tx, tz), 0, 2.1f, 0.5f, 1.05f, Red);
        Flag(root, new Vector3(tx, top + 0.1f, tz), 1.75f, 0.95f, 0.55f, Red, Gold);
        // Drill yard: two dummies, a weapon rack, the map table.
        Dummy(root, 1.25f, -2.35f, -8);
        Dummy(root, 2.4f, -2.3f, 10);
        const float rx = 2.1f, rz = -1.28f;
        foreach (float x in new[] { rx - 0.56f, rx + 0.56f }) Box(root, 0.09f, 1.05f, 0.09f, WoodDark, new Vector3(x, 0.62f, rz));
        foreach (float at in new[] { 0.45f, 1.02f }) Box(root, 1.22f, 0.07f, 0.1f, Wood, new Vector3(rx, at, rz));
        for (int i = 0; i < 4; i++)
        {
            float x = rx - 0.38f + i * 0.25f;
            Box(root, 0.055f, 0.8f, 0.03f, Steel, new Vector3(x, 0.62f, rz - 0.08f));
            Box(root, 0.18f, 0.04f, 0.06f, Gold, new Vector3(x, 1.05f, rz - 0.08f));
            Box(root, 0.045f, 0.18f, 0.045f, i % 2 == 0 ? Red : WoodDark, new Vector3(x, 1.16f, rz - 0.08f));
        }
        const float mx = -1.75f, mz = -2.6f;
        Box(root, 0.98f, 0.07f, 0.46f, Wood, new Vector3(mx, 0.9f, mz));
        foreach (float x in new[] { mx - 0.4f, mx + 0.4f }) Box(root, 0.08f, 0.76f, 0.36f, WoodDark, new Vector3(x, 0.49f, mz));
        Box(root, 0.72f, 0.02f, 0.34f, Cream, new Vector3(mx, 0.945f, mz), new Vector3(0, 6, 0));
        Box(root, 0.3f, 0.02f, 0.05f, Red, new Vector3(mx + 0.05f, 0.96f, mz), new Vector3(0, 30, 0));
        foreach (float x in new[] { -0.3f, 0.32f }) Cyl(root, 0.03f, 0.04f, 0.1f, x < 0 ? Red : ClanGreen, new Vector3(mx + x, 0.99f, mz + 0.06f), null, 6);
        return root;
    }

    // ---------------------------------------------------------------- walls

    /// <summary>
    /// Single stones on the open long side of a stone wall (local +z outwards, face at z = <paramref name="face"/>) from x0 to x1.
    /// The walls are baked per join mask (DefenseModels), so these parts take no shifts: the depths are laid out by hand.
    /// </summary>
    public static void WallStones(Node3D side, float x0, float x1, float y0, float y1, float face)
    {
        _settle = null;
        int rows = Math.Max(1, Mathf.RoundToInt((y1 - y0) / 0.3f)), seed = Mathf.RoundToInt((x0 + 5) * 7);
        float step = (y1 - y0) / rows, gap = face < 0.45f ? 0.044f : 0.03f; // diagonal pieces lead into the straight ones: tops not in one plane
        for (int r = 0; r < rows; r++)
        {
            float x = x0;
            for (int k = 0; x < x1 - 0.02f; k++)
            {
                float len = 0.26f + (seed + r * 5 + k * 3) % 4 * 0.07f;
                if (r % 2 == 1 && k == 0) len *= 0.6f;
                if (x1 - x - len < 0.16f) len = x1 - x;
                int tone = (seed + r * 7 + k * 3 + r * k) % Ashlars.Length;
                float proud = 0.012f + (r * 3 + k * 5 + seed) % 4 * 0.006f;
                Box(side, len - 0.03f, step - gap, proud, Ashlars[tone], new Vector3(x + len / 2, y0 + (r + 0.5f) * step, face + proud / 2));
                x += len;
            }
        }
    }

    /// <summary>What dresses one long side of the stone gate (+z outwards): shields and torches on the pillars, brackets under the lintel. No shifts, as above.</summary>
    public static void GateTrim(Node3D side, float open, float half, float lintel, float face)
    {
        _settle = null;
        var front = Group(side, new Vector3(0, 0, face + 0.035f), 180);
        foreach (float s in new[] { -1f, 1f })
        {
            float x = s * (open + half) / 2;
            WallBanner(front, x, lintel - 0.2f, 0.34f, 0.55f, ClanGreen);
            Torch(front, x, 0.85f);
            Beam(front, new Vector3(s * (open - 0.02f), lintel - 0.42f, 0.13f), new Vector3(s * (open - 0.4f), lintel - 0.02f, 0.13f), 0.14f, StoneLight, 0.16f);
        }
        RoundShield(front, 0, lintel + 0.42f, 0.24f, ClanGreen, -0.12f);
    }
}
