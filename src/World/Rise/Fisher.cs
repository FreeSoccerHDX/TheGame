using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look. Its model number is 901.</summary>
    static Func<Look, Node3D> FisherRise => FisherLevels;

    static readonly StandardMaterial3D ShoreBlue = C(0.24f, 0.44f, 0.52f), ShoreFish = C(0.55f, 0.66f, 0.74f);
    static readonly StandardMaterial3D[] ShoreGrey = { C(0.50f, 0.52f, 0.50f), C(0.56f, 0.57f, 0.53f), C(0.45f, 0.48f, 0.47f), C(0.53f, 0.50f, 0.44f) },
        ShoreWhite = { Cream, C(0.88f, 0.86f, 0.78f), C(0.96f, 0.93f, 0.85f) };

    // ---------------------------------------------------------------- parts shared by fisher, hunter and harbour

    /// <summary>A body with boards on all sides and corner posts.</summary>
    static void ShoreBoards(Node3D root, float w, float h, float d, float y, float cx, float cz, StandardMaterial3D[] tones, Material corner, Random rng, float board = 0.17f, float post = 0.12f)
    {
        Box(root, w - 0.02f, h, d - 0.02f, tones[0], new Vector3(cx, y + h / 2, cz));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, w, d, y, cx, cz), s % 2 == 0 ? w : d, h, tones, rng, board);
        foreach (float x in new[] { -w / 2, w / 2 })
        foreach (float z in new[] { -d / 2, d / 2 }) Box(root, post, h - 0.02f, post, corner, new Vector3(cx + x, y + h / 2 - 0.01f, cz + z));
    }

    /// <summary>A half-timbered storey.</summary>
    static void ShoreTimber(Node3D root, float w, float h, float d, float y, float cx, float cz, Material fill, float t = 0.1f)
    {
        Box(root, w, h, d, fill, new Vector3(cx, y + h / 2, cz));
        for (int s = 0; s < 4; s++) Frame(Face(root, s, w, d, y, cx, cz), s % 2 == 0 ? w : d, h, h * 0.4f, true, t);
    }

    /// <summary>A plank hull, bow towards −Z, keel at the foot; <paramref name="bare"/> = the ribs of the stern half still show.</summary>
    static void ShoreHull(Node3D root, Vector3 foot, float yaw, float len, float half, float high, int st, StandardMaterial3D[] rows, bool bare)
    {
        var g = Group(root, foot, yaw);
        float z0 = -len / 2, t = high * 0.05f + 0.012f, row = high * 0.72f / rows.Length;
        float Half(float a) => half * (0.12f + 0.88f * Mathf.Pow(Mathf.Sin(Mathf.Pi * Mathf.Clamp(0.06f + a * 0.76f, 0, 1)), 0.75f));
        float Out(int k) => 0.72f + 0.28f * (k + 1f) / rows.Length;
        Box(g, t * 2.4f, high * 0.16f, len, WoodLight, new Vector3(0, high * 0.08f, 0));
        Beam(g, new Vector3(0, high * 0.05f, z0 + 0.02f), new Vector3(0, high * 1.18f, z0 - len * 0.07f), t * 2.4f, WoodLight);
        for (int i = 0; i <= st; i++)
        {
            float a = i / (float)st, z = Mathf.Lerp(z0, -z0, a), q = Half(a);
            if (i == st) Box(g, 2 * q * 0.92f, high * 0.72f, t * 1.3f, Boards[2], new Vector3(0, high * 0.58f, z)); // transom
            else
            {
                float a1 = (i + 1f) / st, zn = Mathf.Lerp(z0, -z0, a1), q1 = Half(a1);
                Box(g, (q + q1) * 0.72f, high * 0.1f, len / st + 0.01f, Boards[i % 2 + 1], new Vector3(0, high * (0.2f + i % 2 * 0.012f), (z + zn) / 2));
                foreach (float s in new[] { -1f, 1f })
                    for (int k = 0; k < rows.Length; k++)
                    {
                        if (bare && k == rows.Length - 1 && i >= st / 2) continue;
                        float up = high * 0.22f + row * (k + 0.5f);
                        Strake(g, new Vector3(s * q * Out(k), up, z), new Vector3(s * q1 * Out(k), up, zn), row * 1.06f, t, rows[k]);
                    }
            }
            if (!bare || i == 0) continue;
            foreach (float s in new[] { -1f, 1f })
                Beam(g, new Vector3(s * q * 0.62f, high * 0.2f, z + 0.01f), new Vector3(s * q * 0.93f, high * 1.05f, z + 0.01f), t * 1.5f, Cut);
        }
    }

    /// <summary>A round striped light tower with gallery, lamp room and pointed cap. Returns the height of the tip.</summary>
    static float ShoreLight(Node3D root, Vector3 foot, float r, float h, int bands, StandardMaterial3D stripe, StandardMaterial3D[] cap)
    {
        float Rad(float a) => Mathf.Lerp(r, r * 0.68f, a);
        for (int i = 0; i < bands; i++)
            Frustum(root, Rad((i + 1f) / bands), Rad(i / (float)bands), h / bands, i % 2 == 0 ? Cream : stripe, foot + new Vector3(0, h * (i + 0.5f) / bands, 0), 12);
        float top = Rad(1), y = h;
        Cyl(root, top * 1.55f, top * 1.1f, r * 0.2f, StoneDark, foot + new Vector3(0, y + r * 0.08f, 0), null, 12);
        y += r * 0.18f;
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 8, b = Mathf.Tau * (i + 1.5f) / 8, q = top * 1.42f;
            Vector3 p = foot + new Vector3(Mathf.Cos(a) * q, y, Mathf.Sin(a) * q), n = foot + new Vector3(Mathf.Cos(b) * q, y, Mathf.Sin(b) * q), up = new(0, r * 0.42f, 0);
            Beam(root, p, p + up, r * 0.06f, Iron);
            Beam(root, p + up, n + up, r * 0.06f, Iron);
        }
        Cyl(root, top * 0.78f, top * 0.78f, r * 0.95f, LampGlass, foot + new Vector3(0, y + r * 0.47f, 0), null, 10);
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Tau * i / 6;
            Box(root, r * 0.08f, r * 0.95f, r * 0.08f, Iron, foot + new Vector3(Mathf.Cos(a) * top * 0.8f, y + r * 0.47f, Mathf.Sin(a) * top * 0.8f));
        }
        y += r * 0.93f;
        Spire(root, foot + new Vector3(0, y, 0), top * 1.3f, r * 0.05f, r * 1.0f, 3, 12, cap);
        Ball(root, r * 0.12f, Brass, foot + new Vector3(0, y + r * 1.06f, 0), null, 8);
        return foot.Y + y + r * 1.18f;
    }

    // ---------------------------------------------------------------- fisher

    /// <summary>A drying rack with fish hanging from its pole.</summary>
    static void FisherRack(Node3D root, float x0, float x1, float z, float y, float h, int fish)
    {
        foreach (float x in new[] { x0, x1 })
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(x + s * 0.004f, y - 0.03f, z + s * 0.14f), new Vector3(x + s * 0.004f, y + h, z - s * 0.012f), 0.045f, WoodDark);
        Cyl(root, 0.025f, 0.025f, x1 - x0 + 0.14f, Wood, new Vector3((x0 + x1) / 2, y + h - 0.04f, z), new Vector3(0, 0, 90), 6);
        for (int i = 0; i < fish; i++)
        {
            float x = Mathf.Lerp(x0, x1, (i + 0.8f) / (fish + 0.6f));
            Ball(root, 0.13f, i % 2 == 0 ? ShoreFish : C(0.66f, 0.72f, 0.74f), new Vector3(x, y + h - 0.18f, z), new Vector3(0.36f, 1f, 0.22f), 6);
            Add(root, new PrismMesh { Size = new Vector3(0.09f, 0.08f, 0.02f) }, ShoreFish, new Vector3(x, y + h - 0.32f, z));
        }
    }

    static void FisherDeck(Node3D root, float x0, float x1, float z0, float z1, Random rng)
    {
        foreach (float x in new[] { x0 + 0.1f, (x0 + x1) / 2, x1 - 0.1f })
        foreach (float z in new[] { z0 + 0.08f, (z0 + z1) / 2, z1 - 0.08f }) Cyl(root, 0.07f, 0.08f, 0.22f, WoodDark, new Vector3(x, 0.11f, z), null, 7);
        int n = Mathf.RoundToInt((x1 - x0) / 0.21f);
        for (int i = 0; i < n; i++) Box(root, (x1 - x0) / n - 0.014f, 0.06f, z1 - z0, Pick(rng, Boards), new Vector3(x0 + (i + 0.5f) * (x1 - x0) / n, 0.23f + i % 2 * 0.009f, (z0 + z1) / 2));
    }

    static void FisherOars(Node3D face, float s0)
    {
        foreach (float s in new[] { -1f, 1f })
        {
            float z = -0.075f - s * 0.012f;
            Beam(face, new Vector3(s * s0, 0.04f, z), new Vector3(-s * s0 * 0.7f, 0.86f, z), 0.035f, WoodLight);
            Beam(face, new Vector3(s * s0, 0.04f, z), new Vector3(s * s0 * 0.7f, 0.2f, z), 0.11f, Red, 0.05f);
        }
    }

    static void FisherMooring(Node3D root, float x0, float x1, float z)
    {
        foreach (float x in new[] { x0, x1 }) Cyl(root, 0.055f, 0.065f, 0.52f, WoodDark, new Vector3(x, 0.44f, z), null, 7);
        var mid = new Vector3((x0 + x1) / 2, 0.43f, z);
        Beam(root, new Vector3(x0, 0.55f, z), mid, 0.025f, Rope);
        Beam(root, mid, new Vector3(x1, 0.55f, z), 0.025f, Rope);
    }

    /// <summary>I: a low reed-roofed hut on a small deck. II: a two-storeyed boarded house with a brick smokehouse. III: a stone and timber
    /// fishing hall with a cross gable, a big smokehouse and a blue striped light tower.</summary>
    static Node3D FisherLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(901);
        const float y = 0.265f;
        if (k.Step <= 0)
        {
            const float w = 1.05f, d = 0.82f, h = 0.86f, cx = -0.16f, cz = 0.34f;
            FisherDeck(root, -0.76f, 0.44f, -0.72f, 0.8f, rng);
            ShoreBoards(root, w, h, d, y, cx, cz, ShoreGrey, WoodDark, rng);
            Gable(Group(root, new Vector3(cx, 0, cz)), w, d, y + h, 0.48f, 0.12f, 0.16f, 4, 0.24f, 0.06f, Thatch, ShoreGrey[0], Wood, rng);
            var f = Face(root, 0, w, d, y, cx, cz);
            Door(f, -0.12f, 0, 0.4f, 0.7f, ShoreBlue, WoodLight);
            Window(f, 0.32f, 0.5f, 0.18f, 0.2f, null, false);
            FisherOars(Face(root, 3, w, d, y, cx, cz), 0.3f);
            FisherMooring(root, -0.68f, 0.3f, -0.66f);
            // The rowing boat lies ashore beside the deck, a rack stands before it.
            ShoreHull(root, new Vector3(0.7f, 0, 0.26f), 0, 0.95f, 0.21f, 0.27f, 4, new[] { ShoreBlue, Cream }, false);
            Box(root, 0.34f, 0.03f, 0.1f, WoodLight, new Vector3(0.7f, 0.2f, 0.36f));
            FisherRack(root, 0.5f, 0.88f, -0.56f, 0.02f, 0.78f, 3);
            Barrel(root, new Vector3(0.26f, y, -0.36f), 0.11f, 0.28f, Water);
            return root;
        }
        if (k.Step == 1)
        {
            const float w = 1.34f, d = 1.08f, cx = -0.22f, cz = 0.36f, h = 0.96f, up = 0.72f;
            FisherDeck(root, -0.96f, 0.96f, -0.94f, 0.96f, rng);
            ShoreBoards(root, w, h, d, y, cx, cz, ShoreGrey, Cream, rng);
            ShoreBoards(root, w + 0.12f, up, d + 0.12f, y + h, cx, cz, ShoreWhite, ShoreBlue, rng);
            Box(root, w + 0.22f, 0.08f, d + 0.22f, WoodDark, new Vector3(cx, y + h, cz));
            var r = new Roof(cx, cz, w + 0.12f, y + h + up, 0.78f, d + 0.28f);
            Gable(Group(root, new Vector3(cx, 0, cz)), w + 0.12f, d + 0.12f, r.Base, r.Rise, 0.1f, 0.14f, 6, 0.24f, 0.045f, Teal, ShoreWhite[1], Cream, rng);
            var f = Face(root, 0, w, d, y, cx, cz);
            Door(f, -0.05f, 0, 0.44f, 0.8f, ShoreBlue, Cream);
            Window(f, 0.42f, 0.55f, 0.22f, 0.26f);
            Lantern(root, new Vector3(cx - 0.4f, y + 0.72f, cz - d / 2 - 0.1f));
            var g = Face(root, 0, w + 0.12f, d + 0.12f, y + h, cx, cz);
            foreach (float x in new[] { -0.36f, 0.36f }) Window(g, x, 0.33f, 0.24f, 0.28f, ShoreBlue);
            Window(Face(root, 3, w + 0.12f, d + 0.12f, y + h, cx, cz), 0, 0.33f, 0.26f, 0.28f, ShoreBlue);
            FisherOars(Face(root, 3, w, d, y, cx, cz), 0.4f);
            FisherSmokehouse(root, 0.69f, 0.42f, 0.46f, 0.84f, y, 0.86f, 1.75f, rng);
            FisherRack(root, 0.3f, 0.86f, -0.62f, y, 0.86f, 4);
            FisherMooring(root, -0.88f, 0.16f, -0.86f);
            Barrel(root, new Vector3(-0.8f, y, -0.42f), 0.13f, 0.34f, Water);
            return root;
        }
        {
            const float w = 1.36f, d = 1.12f, cx = -0.24f, cz = 0.36f, h = 1.0f, up = 0.84f;
            StoneBody(root, 1.96f, 0.24f, 1.34f, 0, Masonry, rng, 0, 0.3f, 0.12f, false);
            FisherDeck(root, -0.98f, 0.98f, -0.98f, -0.3f, rng);
            Box(root, 1.9f, 0.03f, 1.28f, StoneLight, new Vector3(0, 0.25f, 0.3f));
            StoneBody(root, w, h, d, y, Masonry, rng, cx, cz, 0.17f);
            ShoreTimber(root, w + 0.14f, up, d + 0.14f, y + h, cx, cz, Cream);
            Box(root, w + 0.24f, 0.09f, d + 0.24f, WoodDark, new Vector3(cx, y + h, cz));
            var r = new Roof(cx, cz, w + 0.14f, y + h + up, 1.0f, d + 0.3f);
            Gable(Group(root, new Vector3(cx, 0, cz)), w + 0.14f, d + 0.14f, r.Base, r.Rise, 0.06f, 0.14f, 7, 0.24f, 0.045f, Slate, Cream, Cream, rng);
            // The cross gable stands on two posts before the door: loft with a hoist for the catch.
            const float px = -0.36f, pw = 0.74f, pf = -0.52f;
            float back = cz - 0.1f, pd = back - pf;
            foreach (float s in new[] { -1f, 1f })
            {
                Box(root, 0.09f, h + 0.02f, 0.09f, WoodDark, new Vector3(px + s * (pw / 2 - 0.05f), y + h / 2, pf + 0.06f));
                Beam(root, new Vector3(px + s * (pw / 2 - 0.05f), y + h - 0.24f, pf + 0.07f), new Vector3(px + s * 0.12f, y + h, pf + 0.07f), 0.06f, WoodDark);
            }
            Box(root, pw, up + 0.05f, pd, Cream, new Vector3(px, y + h + up / 2 + 0.025f, (pf + back) / 2));
            var loft = Group(root, new Vector3(px, y + h, pf));
            Frame(loft, pw, up + 0.05f, 0, false, 0.09f);
            Window(loft, 0, up * 0.52f, 0.34f, 0.4f, ShoreBlue);
            FrontGable(root, px, (pf + back) / 2, pd, pw, r.Base + 0.05f, 0.56f, 4, 0.22f, Slate, Cream, Cream, rng);
            var fishSign = Group(root, new Vector3(px, r.Base + 0.26f, pf - 0.04f)); // a golden fish in the gable
            Ball(fishSign, 0.14f, Gold, Vector3.Zero, new Vector3(1f, 0.55f, 0.35f), 8);
            Add(fishSign, new PrismMesh { Size = new Vector3(0.16f, 0.12f, 0.04f) }, Gold, new Vector3(0.16f, 0, 0), new Vector3(0, 0, 90));
            var f = Face(root, 0, w, d, y, cx, cz);
            Door(f, px - cx, 0, 0.44f, 0.8f, ShoreBlue, WoodLight);
            Window(f, 0.42f, 0.56f, 0.24f, 0.3f);
            Window(Face(root, 0, w + 0.14f, d + 0.14f, y + h, cx, cz), 0.5f, up * 0.55f, 0.24f, 0.32f);
            Window(Face(root, 3, w + 0.14f, d + 0.14f, y + h, cx, cz), 0, up * 0.55f, 0.3f, 0.32f, ShoreBlue);
            // The light for the boats at the back corner, the smokehouse before it.
            ShoreLight(root, new Vector3(0.7f, y, 0.66f), 0.29f, 2.75f, 5, ShoreBlue, CopperTiles);
            FisherSmokehouse(root, 0.7f, 0.0f, 0.46f, 0.66f, y, 0.92f, 1.55f, rng);
            FisherRack(root, 0.34f, 0.9f, -0.72f, y, 0.9f, 5);
            FisherMooring(root, -0.9f, 0.1f, -0.9f);
            Barrel(root, new Vector3(-0.84f, y, -0.5f), 0.12f, 0.32f, Water);
            Basket(root, new Vector3(0.12f, y, -0.42f), 0.1f, ShoreFish, rng);
            return root;
        }
    }

    /// <summary>A brick smokehouse with a lean-to roof falling to the front and its chimney at the back.</summary>
    static void FisherSmokehouse(Node3D root, float cx, float cz, float w, float d, float y, float h, float stack, Random rng)
    {
        Box(root, w, h, d, Bricks[1], new Vector3(cx, y + h / 2, cz));
        foreach (int s in new[] { 0, 1, 2 }) StoneWall(Face(root, s, w, d, y, cx, cz), s % 2 == 0 ? w : d, h, Bricks, rng, 0.12f, 0.7f);
        Shakes(root, new Vector3(cx, y + h + 0.02f, cz - d / 2 - 0.1f), new Vector3(cx, y + h + 0.26f, cz + d / 2 - 0.12f), w + 0.1f, 3, 0.2f, 0.045f, RedTiles, rng);
        Box(root, w - 0.02f, 0.22f, 0.3f, Bricks[1], new Vector3(cx, y + h + 0.08f, cz + d / 2 - 0.12f));
        Chimney(root, new Vector3(cx, y + h - 0.02f, cz + d / 2 - 0.14f), 0.22f, stack - h, Bricks, rng);
        var f = Face(root, 0, w, d, y, cx, cz);
        Box(f, 0.28f, 0.44f, 0.05f, Iron, new Vector3(0, 0.3f, -0.03f)); // iron door with a glow below
        Box(f, 0.2f, 0.06f, 0.05f, C(0.95f, 0.45f, 0.12f), new Vector3(0, 0.16f, -0.042f));
    }
}
