using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.48: third round of new looks, what lies on the ground: field, pasture, platform and stairs. The model classes add what
// changes with the building (crop, herd) and the metadata of the support posts.
static partial class Look48
{
    /// <summary>A tuft of grass blades.</summary>
    static void Tuft(Node3D parent, Vector3 foot, float h, Random rng)
    {
        bool was = _detail;
        _detail = true;
        for (int i = 0; i < 4; i++)
        {
            float a = i * 1.6f + R(rng, 0f, 0.8f);
            var tip = new Vector3(Mathf.Cos(a) * h * 0.4f, h * R(rng, 0.75f, 1f), Mathf.Sin(a) * h * 0.4f);
            var root = foot + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (0.018f + i * 0.004f); // no two blades in one plane
            Beam(parent, root + tip * -0.08f, foot + tip, 0.028f, i % 2 == 0 ? Leaf : LeafLight, 0.018f);
        }
        _detail = was;
    }

    // ---------------------------------------------------------------- field

    /// <summary>The soil of a field: rounded ridges with clods in a border of logs; FoodModels adds the crop on the ridges.</summary>
    public static Node3D FieldBed(float w, float d, int rows)
    {
        var root = new Node3D();
        var rng = Start(580);
        StandardMaterial3D earth = C(0.29f, 0.20f, 0.13f), ridge = C(0.42f, 0.30f, 0.19f), ridge2 = C(0.38f, 0.27f, 0.17f), clod = C(0.48f, 0.35f, 0.23f);
        Box(root, w * 0.98f, 0.1f, d * 0.98f, earth, new Vector3(0, 0.03f, 0));
        float pitch = d / rows;
        for (int i = 0; i < rows; i++)
        {
            float z = -d / 2 + (i + 0.5f) * pitch;
            var mound = Cyl(root, 0.15f, 0.15f, w * 0.93f, i % 2 == 0 ? ridge : ridge2, new Vector3(0, 0.03f, z), new Vector3(0, 0, 90), 8);
            mound.Scale = new Vector3(0.9f, 1f, 1.15f); // a little flatter than round
            _detail = true;
            for (int k = 0; k < 7; k++)
                Ball(root, R(rng, 0.035f, 0.06f), k % 3 == 0 ? earth : clod, new Vector3(R(rng, -0.45f, 0.45f) * w, R(rng, 0.11f, 0.15f), z + R(rng, -0.09f, 0.09f)), new Vector3(1.3f, 0.7f, 1f), 5);
            _detail = false;
        }
        // Border: thin logs between short posts, stones and grass at the corners.
        float ex = w / 2 - 0.07f, ez = d / 2 - 0.07f;
        foreach (float s in new[] { -1f, 1f })
        {
            foreach (float h in new[] { -0.5f, 0.5f })
            {
                Cyl(root, 0.045f, 0.055f, ex - 0.06f, Pick(rng, Bark), new Vector3(h * ex, 0.13f, s * ez), new Vector3(0, R(rng, -1f, 1f), 90), 7);
                Cyl(root, 0.045f, 0.055f, ez - 0.06f, Pick(rng, Bark), new Vector3(s * ex, 0.13f, h * ez), new Vector3(90, R(rng, -1f, 1f), 0), 7);
            }
            foreach (float x in new[] { -1f, 0f, 1f }) Post(root, new Vector3(x * ex, 0, s * ez), x == 0 ? 0.34f : 0.44f, 0.055f, rng);
            Post(root, new Vector3(s * ex, 0, 0), 0.34f, 0.055f, rng);
        }
        _detail = true;
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
        {
            Ball(root, 0.09f, Pick(rng, Masonry), new Vector3(x * (ex - 0.17f), 0.1f, z * (ez - 0.03f)), new Vector3(1.2f, 0.8f, 1f), 6);
            Tuft(root, new Vector3(x * (ex - 0.02f), 0.08f, z * (ez - 0.2f)), 0.24f, rng);
        }
        _detail = false;
        return root;
    }

    /// <summary>A short round post with a light cut top, its foot 10 cm in the ground.</summary>
    static void Post(Node3D root, Vector3 at, float h, float r, Random rng)
    {
        Cyl(root, r, r * 1.12f, h + 0.1f, Pick(rng, Bark), at + new Vector3(0, h / 2 - 0.05f, 0), null, 7);
        Cyl(root, r * 0.55f, r * 0.94f, 0.05f, Cut, at + new Vector3(0, h + 0.025f, 0), null, 7);
    }

    static ArrayMesh _stalk, _ear;

    /// <summary>One plant of the field, 1 m high about its middle: a stem and three bent leaves (scaled by the crop's stage).</summary>
    public static ArrayMesh Stalk => _stalk ??= Flat(tri =>
    {
        for (int i = 0; i < 3; i++) // stem
        {
            Vector3 P(int k, float r, float y) => new(Mathf.Sin(k * Mathf.Tau / 3) * r, y, Mathf.Cos(k * Mathf.Tau / 3) * r);
            tri(P(i, 0.026f, -0.5f), P(i + 1, 0.026f, -0.5f), P(i, 0.014f, 0.5f));
            tri(P(i + 1, 0.026f, -0.5f), P(i + 1, 0.014f, 0.5f), P(i, 0.014f, 0.5f));
        }
        for (int i = 0; i < 3; i++) // leaves
        {
            float a = i * 2.1f + 0.4f, y = -0.42f + i * 0.2f;
            Vector3 outw = new(Mathf.Sin(a), 0, Mathf.Cos(a)), wide = new Vector3(outw.Z, 0, -outw.X) * 0.032f;
            Vector3 root = new Vector3(0, y, 0), knee = outw * 0.085f + new Vector3(0, y + 0.42f, 0), tip = outw * 0.19f + new Vector3(0, y + 0.52f, 0);
            foreach (float s in new[] { 1f, -1f }) // both faces
            {
                tri(root, knee + wide * s, knee - wide * s);
                tri(knee - wide * s, knee + wide * s, tip);
            }
        }
    });

    /// <summary>The ear on a ripe plant.</summary>
    public static ArrayMesh Ear => _ear ??= Flat(tri =>
    {
        Vector3 P(int k, float r, float y) => new(Mathf.Sin(k * Mathf.Tau / 4) * r, y, Mathf.Cos(k * Mathf.Tau / 4) * r);
        for (int i = 0; i < 4; i++)
        {
            Vector3 a0 = P(i, 0.05f, -0.08f), a1 = P(i + 1, 0.05f, -0.08f), b0 = P(i, 0.042f, 0.12f), b1 = P(i + 1, 0.042f, 0.12f);
            tri(new Vector3(0, -0.18f, 0), a1, a0);
            tri(a0, a1, b0);
            tri(a1, b1, b0);
            tri(b0, b1, new Vector3(0, 0.26f, 0));
        }
    });

    /// <summary>A mesh of flat shaded triangles (corners counter-clockwise seen from outside).</summary>
    static ArrayMesh Flat(Action<Action<Vector3, Vector3, Vector3>> draw)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        draw((a, b, c) =>
        {
            st.SetNormal((b - a).Cross(c - a).Normalized());
            foreach (var v in new[] { a, c, b }) st.AddVertex(v);
        });
        return st.Commit();
    }

    // ---------------------------------------------------------------- pasture (8 × 8)

    /// <summary>
    /// The pasture's fence with its gate, trough and hay; HerdModels adds the ground and the herd. The sheep walk within ±3.3 m,
    /// so everything else stands along the fence.
    /// </summary>
    public static Node3D PastureFence(Vector3 trough)
    {
        var root = new Node3D();
        var rng = Start(581);
        const float e = 3.82f, h = 0.95f, gate = 0.8f;
        void Run(Vector2 a, Vector2 b)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(a.DistanceTo(b) / 1.27f));
            for (int i = 0; i < n; i++)
            {
                Vector2 p = a.Lerp(b, i / (float)n), q = a.Lerp(b, (i + 1f) / n), way = (q - p).Normalized();
                if (i > 0) Post(root, new Vector3(p.X, 0, p.Y), h + R(rng, -0.05f, 0.08f), 0.075f, rng);
                foreach (float y in new[] { 0.3f, 0.6f, 0.86f }) // rails of split wood, their ends reach past the posts
                {
                    float over = R(rng, 0.05f, 0.12f), s = (i + (y > 0.5f ? 1 : 0)) % 2 == 0 ? 0.03f : -0.03f;
                    Beam(root, new Vector3(p.X - way.X * over + way.Y * s, y + R(rng, -0.03f, 0.03f), p.Y - way.Y * over + way.X * s),
                        new Vector3(q.X + way.X * over + way.Y * s, y + R(rng, -0.03f, 0.03f), q.Y + way.Y * over + way.X * s), 0.075f, Pick(rng, Boards), 0.055f);
                }
            }
        }
        Run(new Vector2(-e, e), new Vector2(e, e));
        Run(new Vector2(-e, -e), new Vector2(-e, e));
        Run(new Vector2(e, -e), new Vector2(e, e));
        Run(new Vector2(-e, -e), new Vector2(-gate, -e));
        Run(new Vector2(gate, -e), new Vector2(e, -e));
        foreach (float x in new[] { -e, e })
        foreach (float z in new[] { -e, e })
        {
            Post(root, new Vector3(x, 0, z), h + 0.2f, 0.11f, rng);
            Cyl(root, 0.128f, 0.128f, 0.1f, Rope, new Vector3(x, 0.86f, z), null, 8);
        }
        // The way in: two tall posts with a beam and a board showing a sheep.
        foreach (float s in new[] { -1f, 1f })
        {
            Post(root, new Vector3(s * gate, 0, -e), 2.35f, 0.095f, rng);
            Beam(root, new Vector3(s * gate, 1.85f, -e), new Vector3(s * (gate - 0.4f), 2.22f, -e), 0.07f, Wood);
            Cyl(root, 0.125f, 0.125f, 0.1f, Rope, new Vector3(s * gate, 2.24f, -e), null, 8);
            Rocks(root, new Vector3(s * (gate + 0.05f), 0.08f, -e), 0.2f, 0.13f, 3, Masonry, rng);
        }
        Cyl(root, 0.07f, 0.08f, 2.3f, Bark[2], new Vector3(0, 2.26f, -e), new Vector3(0, 0, 90), 8);
        var sign = Group(root, new Vector3(0, 2.62f, -e - 0.02f));
        foreach (float x in new[] { -0.3f, 0.3f }) Box(sign, 0.05f, 0.42f, 0.05f, WoodDark, new Vector3(x, -0.1f, 0.03f));
        for (int i = 0; i < 3; i++) Box(sign, 0.9f - i % 2 * 0.06f, 0.15f, 0.05f, Boards[i], new Vector3(0, -0.12f + i * 0.158f, -0.02f));
        Ball(sign, 0.15f, Cream, new Vector3(0.03f, 0.07f, -0.05f), new Vector3(1.25f, 0.85f, 0.35f), 9);
        Ball(sign, 0.075f, Dark, new Vector3(-0.19f, 0.13f, -0.07f), new Vector3(1.1f, 0.9f, 0.5f), 7);
        foreach (float x in new[] { -0.07f, 0.12f }) Box(sign, 0.03f, 0.13f, 0.03f, Dark, new Vector3(x, -0.09f, -0.05f));
        // The gate, swung half open inwards.
        var leaf = Group(root, new Vector3(-gate + 0.09f, 0, -e + 0.02f), -35);
        foreach (float y in new[] { 0.28f, 0.55f, 0.82f }) Box(leaf, 1.4f, 0.09f, 0.045f, WoodLight, new Vector3(0.74f, y, 0));
        foreach (float x in new[] { 0.09f, 1.39f }) Box(leaf, 0.09f, 0.74f, 0.06f, Wood, new Vector3(x, 0.55f, 0.012f));
        Beam(leaf, new Vector3(0.14f, 0.3f, -0.03f), new Vector3(1.34f, 0.8f, -0.03f), 0.07f, WoodLight, 0.04f);
        foreach (float y in new[] { 0.28f, 0.82f }) Box(leaf, 0.3f, 0.045f, 0.075f, Iron, new Vector3(0.08f, y, 0));
        // Trough hollowed from a log with grain in it.
        var box = Group(root, trough);
        Box(box, 1.16f, 0.06f, 0.4f, Boards[2], new Vector3(0, 0.2f, 0));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(box, 1.24f, 0.24f, 0.06f, Boards[1], new Vector3(0, 0.31f, s * 0.21f), new Vector3(s * 14, 0, 0));
            Box(box, 0.07f, 0.26f, 0.42f, Wood, new Vector3(s * 0.55f, 0.29f, 0));
            foreach (float z in new[] { -1f, 1f }) Beam(box, new Vector3(s * 0.42f, 0.02f, z * 0.2f), new Vector3(s * 0.42f, 0.24f, z * 0.08f), 0.07f, WoodDark);
        }
        Box(box, 1.04f, 0.05f, 0.32f, Thatch[2], new Vector3(0, 0.34f, 0));
        for (int i = 0; i < 6; i++) Ball(box, 0.08f, Thatch[i % 3], new Vector3(-0.42f + i * 0.17f, 0.36f, i % 2 * 0.1f - 0.05f), new Vector3(1.2f, 0.5f, 1f), 6);
        // Hay stack on a pole in the back left corner with a pitchfork, a bucket beside it.
        var hay = new Vector3(-3.15f, 0.08f, 3.12f);
        for (int i = 0; i < 4; i++) Cyl(root, 0.52f - i * 0.13f, 0.62f - i * 0.12f, 0.25f, Thatch[(i + 1) % 3], hay + new Vector3(0, 0.12f + i * 0.23f, 0), new Vector3(R(rng, -4, 4), i * 25, R(rng, -4, 4)), 9);
        Cyl(root, 0.03f, 0.03f, 1.3f, WoodDark, hay + new Vector3(0, 0.65f, 0), null, 6);
        _detail = true;
        for (int i = 0; i < 22; i++) // loose straws
        {
            float a = R(rng, 0, Mathf.Tau), t = R(rng, 0f, 0.8f), r = 0.6f - t * 0.5f;
            var p = hay + new Vector3(Mathf.Cos(a) * r, 0.05f + t, Mathf.Sin(a) * r);
            Beam(root, p, p + new Vector3(Mathf.Cos(a + 0.6f) * 0.12f, -0.16f, Mathf.Sin(a + 0.6f) * 0.12f), 0.025f, Thatch[i % 3]);
        }
        _detail = false;
        Beam(root, hay + new Vector3(0.52f, 0.12f, -0.38f), hay + new Vector3(0.18f, 1.3f, -0.16f), 0.04f, WoodLight);
        foreach (float x in new[] { -0.07f, 0f, 0.07f }) Beam(root, hay + new Vector3(0.18f + x, 1.3f, -0.16f), hay + new Vector3(0.12f + x * 1.2f, 1.56f, -0.12f), 0.022f, Iron);
        Box(root, 0.18f, 0.03f, 0.03f, Iron, hay + new Vector3(0.18f, 1.3f, -0.16f));
        Cyl(root, 0.15f, 0.11f, 0.24f, Wood, new Vector3(1.75f, 0.2f, 3.42f), null, 10);
        Cyl(root, 0.125f, 0.125f, 0.02f, Water, new Vector3(1.75f, 0.315f, 3.42f), null, 10);
        Cyl(root, 0.147f, 0.143f, 0.04f, Iron, new Vector3(1.75f, 0.25f, 3.42f), null, 10);
        // A few low flowers on the meadow; grass, flowers and stones along the inside of the fence.
        _detail = true;
        for (int i = 0; i < 26; i++)
        {
            var p = new Vector3(R(rng, -3.1f, 3.1f), 0.1f, R(rng, -3.1f, 3.1f));
            Ball(root, 0.09f, i % 2 == 0 ? Leaf : LeafLight, p, new Vector3(1.3f, 0.3f, 1f), 6);
            for (int k = 0; k < 2; k++) Ball(root, 0.035f, (i % 3) switch { 0 => Cream, 1 => Gold, _ => C(0.66f, 0.44f, 0.72f) }, p + new Vector3(k * 0.09f - 0.05f, 0.045f, k * 0.05f), new Vector3(1f, 0.6f, 1f), 5);
        }
        _detail = false;
        for (int i = 0; i < 34; i++)
        {
            float u = R(rng, -3.6f, 3.6f), v = R(rng, 3.55f, 3.78f);
            var p = (i % 4) switch { 0 => new Vector3(u, 0.1f, v), 1 => new Vector3(-v, 0.1f, u), 2 => new Vector3(v, 0.1f, u), _ => new Vector3(u, 0.1f, -v) };
            if (i % 4 == 3 && Mathf.Abs(u) < 1.2f) continue;
            if (i % 5 == 4) Ball(root, R(rng, 0.07f, 0.13f), Pick(rng, Masonry), p, new Vector3(1.2f, 0.7f, 1f), 6);
            else
            {
                Tuft(root, p, R(rng, 0.2f, 0.32f), rng);
                if (i % 3 == 0) Ball(root, 0.045f, i % 2 == 0 ? Cream : i % 9 == 3 ? Red : Gold, p + new Vector3(0.03f, 0.27f, 0.02f), new Vector3(1f, 0.6f, 1f), 6);
            }
        }
        return root;
    }

    // ---------------------------------------------------------------- platform and stairs

    /// <summary>A support post that BuildingView stretches down to the ground (always a plain box with its metadata, never detail).</summary>
    static void Support(Node3D root, float side, float length, Vector3 at) => Box(root, side, length, side, WoodDark, at).SetMeta(LevelModels.PostMeta, true);

    /// <summary>The wooden platform: its floor lies at y = 0, the posts reach down.</summary>
    public static Node3D Platform(int w, int d)
    {
        var root = new Node3D();
        var rng = Start(582);
        int planks = Math.Max(1, Mathf.RoundToInt(d / 0.25f));
        float pitch = d / (float)planks;
        for (int i = 0; i < planks; i++)
        {
            float z = -d / 2f + pitch * (i + 0.5f), cut = i % 2 == 0 ? w / 2f : R(rng, 0.3f, 0.7f) * w - w / 2f; // every other row of two pieces
            foreach (var (a, b) in i % 2 == 0 ? new[] { (-w / 2f, cut) } : new[] { (-w / 2f, cut), (cut, w / 2f) })
            {
                Box(root, b - a - 0.02f, 0.06f, pitch - 0.022f, Pick(rng, new[] { WoodLight, Boards[1], C(0.67f, 0.50f, 0.31f), C(0.70f, 0.53f, 0.33f) }), new Vector3((a + b) / 2, -0.03f, z));
                _detail = true;
                foreach (float x in new[] { a + 0.08f, b - 0.08f })
                foreach (float n in new[] { -0.06f, 0.06f }) Box(root, 0.026f, 0.012f, 0.026f, Iron, new Vector3(x, 0.001f, z + n));
                _detail = false;
            }
        }
        float px = w / 2f - 0.12f, pz = d / 2f - 0.12f;
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, w, 0.17f, 0.14f, Wood, new Vector3(0, -0.145f, s * pz));
            Box(root, 0.14f, 0.13f, d - 0.1f, Boards[2], new Vector3(s * px, -0.27f, 0));
            Box(root, w, 0.11f, 0.05f, Wood, new Vector3(0, 0.055f, s * (d / 2f - 0.03f))); // low edge boards
        }
        Box(root, 0.12f, 0.12f, d - 0.3f, Boards[2], new Vector3(0, -0.125f, 0));
        float len = LevelRules.Height + 1.4f;
        foreach (float x in new[] { -px, px })
        foreach (float z in new[] { -pz, pz })
        {
            Support(root, 0.17f, len, new Vector3(x, -0.065f - len / 2, z));
            Box(root, 0.21f, 0.09f, 0.21f, Rope, new Vector3(x, -0.4f, z));
            float sx = -Mathf.Sign(x), sz = -Mathf.Sign(z);
            Beam(root, new Vector3(x + sx * 0.03f, -0.88f, z), new Vector3(x + sx * 0.52f, -0.25f, z), 0.09f, Wood);
            Beam(root, new Vector3(x, -0.88f, z + sz * 0.03f), new Vector3(x, -0.34f, z + sz * 0.46f), 0.085f, Wood);
        }
        return root;
    }

    /// <summary>The wooden stairs: from y = 0 at the back (+Z) to <see cref="LevelRules.Height"/> at the front (−Z).</summary>
    public static Node3D Stairs(int w, int d)
    {
        var root = new Node3D();
        var rng = Start(583);
        float h = LevelRules.Height, side = w / 2f - 0.06f;
        foreach (float x in new[] { -side, side })
        {
            Beam(root, new Vector3(x, -0.08f, d / 2f), new Vector3(x, h - 0.08f, -d / 2f), 0.08f, Wood, 0.24f);
            Support(root, 0.13f, h, new Vector3(x, h / 2f - 0.1f, -d / 2f + 0.1f));
            Support(root, 0.12f, h / 2f, new Vector3(x, h / 4f - 0.1f, -0.05f));
            foreach (var (y, z) in new[] { (h - 0.34f, -d / 2f + 0.1f), (h / 2f - 0.32f, -0.05f) }) Box(root, 0.17f, 0.08f, 0.17f, Rope, new Vector3(x, y, z));
            Beam(root, new Vector3(x, h * 0.42f, -d / 2f + 0.12f), new Vector3(x, h * 0.72f, -d / 2f + 0.72f), 0.075f, Wood);
        }
        // Cross braces between the tall posts.
        Beam(root, new Vector3(-side, h * 0.3f, -d / 2f + 0.07f), new Vector3(side, h * 0.8f, -d / 2f + 0.07f), 0.07f, Boards[1], 0.05f);
        Beam(root, new Vector3(side, h * 0.3f, -d / 2f + 0.13f), new Vector3(-side, h * 0.8f, -d / 2f + 0.13f), 0.07f, Boards[2], 0.05f);
        int steps = Math.Max(3, Mathf.RoundToInt(h / 0.22f));
        float run = d / (float)steps;
        StandardMaterial3D[] treads = { WoodLight, C(0.67f, 0.50f, 0.31f), C(0.70f, 0.53f, 0.33f) };
        for (int i = 1; i <= steps; i++)
        {
            float y = h * i / steps, z = d / 2f - run * (i - 0.5f);
            Box(root, w - 0.05f, 0.055f, run + 0.04f, Pick(rng, treads), new Vector3(0, y - 0.0325f, z));
            Box(root, w - 0.11f, 0.05f, 0.035f, Wood, new Vector3(0, y - 0.08f, z + run / 2 - 0.035f)); // under the nose
            _detail = true;
            foreach (float x in new[] { -side, side })
            {
                Box(root, 0.026f, 0.012f, 0.026f, Iron, new Vector3(x, y - 0.004f, z + 0.05f));
                Box(root, 0.026f, 0.012f, 0.026f, Iron, new Vector3(x, y - 0.004f, z - 0.05f));
                Box(root, 0.05f, 0.05f, run * 0.8f, WoodDark, new Vector3(x - Mathf.Sign(x) * 0.055f, y - 0.09f, z)); // cleats
            }
            _detail = false;
        }
        return root;
    }

    /// <summary>The stone stairs: solid steps with worn slabs between masonry side walls under a sloping coping.</summary>
    public static Node3D StoneStairs(int w, int d)
    {
        var root = new Node3D();
        var rng = Start(584);
        float h = LevelRules.Height, side = w / 2f - 0.11f;
        const float bottom = -1.2f;
        int steps = Math.Max(4, Mathf.RoundToInt(d / 0.4f));
        float run = d / (float)steps, rise = h / steps, inner = w - 0.4f;
        for (int i = 1; i <= steps; i++)
        {
            float top = rise * i, z = d / 2f - run * (i - 0.5f);
            Box(root, inner + 0.02f, top - 0.05f - bottom, run + 0.004f, Joint, new Vector3(0, (top - 0.05f + bottom) / 2, z));
            // Two or three slabs per step, their noses over the edge.
            float x = -inner / 2;
            for (int k = 0; x < inner / 2 - 0.02f; k++)
            {
                float len = Math.Min(R(rng, 0.45f, 0.85f), inner / 2 - x);
                if (inner / 2 - x - len < 0.25f) len = inner / 2 - x;
                Box(root, len - 0.015f, 0.055f, run + 0.03f, Pick(rng, Ashlars), new Vector3(x + len / 2, top - 0.0275f, z + 0.028f));
                x += len;
            }
            foreach (float s in new[] { -1f, 1f }) // core of the side walls, up into the coping
                Box(root, 0.18f, top + 0.28f - bottom, run + 0.004f, Joint, new Vector3(s * side, (top + 0.28f + bottom) / 2, z));
        }
        // Single stones on the outside, under the slope.
        const float course = 0.26f;
        foreach (float s in new[] { -1f, 1f })
        {
            _detail = true;
            for (float y = -0.4f; y < h + 0.1f; y += course)
            {
                float z = -d / 2f + 0.01f, end = Math.Min(d / 2f, d / 2f - (y + course - 0.3f) / h * d);
                for (int k = 0; z < end - 0.08f; k++)
                {
                    float len = Math.Min(R(rng, 0.3f, 0.6f), end - z);
                    if (rng.NextDouble() < 0.88) Box(root, 0.05f, course - 0.03f, len - 0.03f, Pick(rng, Masonry), new Vector3(s * (w / 2f - 0.034f + R(rng, 0f, 0.012f)), y + course / 2, z + len / 2));
                    z += len;
                }
            }
            _detail = false;
            // Coping of long stones up the slope, a post with a cap at the foot.
            const int pieces = 7;
            Vector3 low = new(s * side, 0.39f, d / 2f - 0.02f), high = new(s * side, h + 0.39f, -d / 2f);
            for (int i = 0; i < pieces; i++)
                Beam(root, low.Lerp(high, i / (float)pieces + 0.002f), low.Lerp(high, (i + 1f) / pieces - 0.002f), 0.22f, Ashlars[(i + (s > 0 ? 2 : 0)) % 4], 0.17f + i % 2 * 0.012f);
            Box(root, 0.22f, 0.95f, 0.26f, StoneLight, new Vector3(s * side, 0.2f, d / 2f - 0.13f));
            Box(root, 0.22f, 0.08f, 0.3f, StoneDark, new Vector3(s * side, 0.7f, d / 2f - 0.13f));
            Ball(root, 0.1f, StoneLight, new Vector3(s * side, 0.81f, d / 2f - 0.13f), null, 9);
            _detail = true;
            for (int i = 0; i < 5; i++) Ball(root, R(rng, 0.05f, 0.09f), Moss[i % 4], new Vector3(s * (w / 2f - 0.02f), R(rng, 0.02f, 0.3f), R(rng, -0.4f, 0.4f) * d), new Vector3(0.4f, 0.8f, 1.5f), 6);
            _detail = false;
        }
        // The high end shows masonry when no platform stands against it.
        var back = Group(root, new Vector3(0, -0.4f, -d / 2f + 0.012f));
        StoneWall(back, w - 0.06f, h + 0.3f, Masonry, rng, course, 0.85f);
        return root;
    }
}
