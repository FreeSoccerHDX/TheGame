using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1 Köhlerei (4 × 4). Level 1: a low mound of sods with a small door. Level 2: a mound on a stone ring with a chimney, a
// second small kiln and a wood shed. Level 3: a great domed kiln of dressed stone and brick with a high stack between two small ones.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 919.</summary>
    static Func<Look, Node3D> CharcoalKilnRise => CharcoalLevels;

    static Node3D CharcoalLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(919);
        var soot = C(0.22f, 0.19f, 0.16f);
        StandardMaterial3D[] coals = { Coal, Dark, C(0.19f, 0.18f, 0.19f) };
        if (k.Step <= 0)
        {
            var c = new Vector3(0, 0, 0.4f);
            Cyl(root, 1.5f, 1.55f, 0.05f, soot, new Vector3(0, 0.025f, 0.05f), null, 20);
            CharcoalMound(root, c, 1.22f, 1.75f, 7, 1.2f, true, rng);
            CharcoalStones(root, c, 1.28f, 15, rng);
            CharcoalCollar(root, c + new Vector3(0, 1.7f, 0), 0.24f, 0.28f, rng);
            CharcoalPassage(root, -1.05f, 0.85f, 0.8f, 1.2f, true, rng);
            KilnFires(root, (c + new Vector3(0, 1.85f, 0), new Vector3(0.24f, 0.05f, 0.24f)));
            SteamModels.AddSmoke(root, c + new Vector3(0, 1.95f, 0));
            KilnLight(root, new Vector3(0, 0.6f, -1.05f), 3f);
            Logs(root, new Vector3(-1.35f, 0, -0.95f), 90, 3, 0.12f, 0.7f, rng);
            foreach (float z in new[] { -1.37f, -0.53f }) Box(root, 0.07f, 0.55f, 0.07f, WoodDark, new Vector3(-1.35f, 0.27f, z));
            Rocks(root, new Vector3(1.25f, 0, -0.95f), 0.22f, 0.15f, 9, coals, rng);
            return root;
        }
        if (k.Step == 1)
        {
            var c = new Vector3(0, 0, 0.5f);
            Cyl(root, 1.9f, 1.95f, 0.05f, soot, new Vector3(0, 0.025f, 0), null, 22);
            CharcoalDrum(root, c, 1.4f, 0.95f, Masonry, 18, 4, rng);
            CharcoalMound(root, c + new Vector3(0, 0.9f, 0), 1.4f, 1.6f, 7, 0.8f, false, rng);
            CharcoalCollar(root, c + new Vector3(0, 2.42f, 0), 0.3f, 0.3f, rng);
            Cyl(root, 0.24f, 0.29f, 0.8f, Stone, c + new Vector3(0, 2.95f, 0), null, 10);
            Cyl(root, 0.32f, 0.27f, 0.13f, StoneLight, c + new Vector3(0, 3.36f, 0), null, 10);
            Cyl(root, 0.18f, 0.18f, 0.02f, Dark, c + new Vector3(0, 3.43f, 0), null, 10);
            CharcoalPassage(root, -1.5f, 1.1f, 0.95f, 1.45f, true, rng);
            var small = CharcoalSmall(root, new Vector3(1.32f, 0, -1.0f), 0.6f, 0.3f, 0.95f, rng);
            KilnFires(root, small);
            KilnLight(root, new Vector3(0.7f, 0.6f, -1.6f), 3.5f);
            SteamModels.AddSmoke(root, c + new Vector3(0, 3.5f, 0));
            // Wood under a roof on the other side.
            foreach (float x in new[] { -1.9f, -1.0f })
            foreach (float z in new[] { -1.72f, -0.62f }) Box(root, 0.1f, x < -1.5f ? 1.25f : 1.5f, 0.1f, WoodDark, new Vector3(x, x < -1.5f ? 0.62f : 0.75f, z));
            Box(root, 1.2f, 0.07f, 1.45f, Boards[1], new Vector3(-1.45f, 1.43f, -1.17f), new Vector3(0, 0, 15.5f));
            for (int i = 0; i < 4; i++) Box(root, 0.29f, 0.05f, 1.55f, Boards[i % 2 * 2], new Vector3(-1.88f + i * 0.285f, 1.37f + i * 0.079f, -1.17f), new Vector3(0, 0, 13f));
            Logs(root, new Vector3(-1.45f, 0, -1.17f), 0, 3, 0.125f, 1.0f, rng);
            return root;
        }
        {
            var c = new Vector3(0, 0, 0.52f);
            const float r0 = 1.4f, drum = 1.75f;
            Box(root, 3.95f, 0.06f, 3.95f, StoneDark, new Vector3(0, 0.03f, 0));
            CharcoalDrum(root, c, r0, drum, Ashlars, 18, 6, rng);
            foreach (float at in new[] { 0.62f, drum }) Cyl(root, r0 + 0.09f, r0 + 0.09f, 0.1f, Iron, c + new Vector3(0, at, 0), null, 28);
            // Dome of brick courses drawing in to the stack.
            for (int i = 0; i < 6; i++)
            {
                float a0 = i / 6f * 1.3f, a1 = (i + 1) / 6f * 1.3f, r = Mathf.Cos(a0) * r0, y0 = drum + 0.04f + Mathf.Sin(a0) * 1.15f, y1 = drum + 0.04f + Mathf.Sin(a1) * 1.15f;
                Cyl(root, Mathf.Cos(a1) * r0 + 0.02f, r - 0.03f, y1 - y0 + 0.01f, Bricks[1], c + new Vector3(0, (y0 + y1) / 2, 0), null, 28);
                int n = Math.Max(8, 16 - i * 2);
                float lean = Mathf.RadToDeg(Mathf.Atan2(r - Mathf.Cos(a1) * r0, y1 - y0));
                _detail = true;
                for (int j = 0; j < n; j++)
                {
                    float q = Mathf.Tau * (j + i % 2 * 0.5f) / n, mid = (r + Mathf.Cos(a1) * r0) / 2;
                    Box(root, mid * 5.9f / n, new Vector2(r - Mathf.Cos(a1) * r0, y1 - y0).Length() * 0.94f, 0.12f, Pick(rng, Bricks),
                        c + new Vector3(Mathf.Sin(q) * mid, (y0 + y1) / 2, Mathf.Cos(q) * mid), new Vector3(-lean, Mathf.RadToDeg(q), 0));
                }
                _detail = false;
            }
            for (int i = 0; i < 9; i++) Cyl(root, 0.4f - i * 0.012f, 0.41f - i * 0.012f, 0.2f, Bricks[i % 4], c + new Vector3(0, 2.86f + i * 0.2f, 0), null, 12);
            foreach (float at in new[] { 3.3f, 4.1f }) Cyl(root, 0.42f, 0.42f, 0.08f, Iron, c + new Vector3(0, at, 0), null, 14);
            Cyl(root, 0.46f, 0.36f, 0.18f, StoneLight, c + new Vector3(0, 4.63f, 0), null, 12);
            Cyl(root, 0.25f, 0.25f, 0.02f, Dark, c + new Vector3(0, 4.73f, 0), null, 12);
            SteamModels.AddSmoke(root, c + new Vector3(0, 4.8f, 0));
            CharcoalPassage(root, -1.48f, 1.06f, 0.95f, 1.5f, false, rng);
            var left = CharcoalSmall(root, new Vector3(-1.36f, 0.04f, -1.05f), 0.6f, 0.55f, 0.9f, rng);
            var right = CharcoalSmall(root, new Vector3(1.36f, 0.04f, -1.05f), 0.6f, 0.55f, 0.9f, rng);
            KilnFires(root, left, right);
            KilnLight(root, new Vector3(0, 0.6f, -1.75f), 4.2f);
            return root;
        }
    }

    /// <summary>A dome of sods laid in rings; <paramref name="gap"/> = height of the passage at the front, which stays bare.</summary>
    static void CharcoalMound(Node3D root, Vector3 c, float R0, float H, int rings, float gap, bool grass, Random rng, float sod = 0.46f)
    {
        var earth = new[] { C(0.40f, 0.30f, 0.20f), C(0.35f, 0.26f, 0.17f), C(0.45f, 0.34f, 0.23f), C(0.31f, 0.23f, 0.16f) };
        Add(root, new SphereMesh { Radius = R0, Height = H, RadialSegments = 20, Rings = 8, IsHemisphere = true }, earth[1], c);
        _detail = true;
        for (int ring = 0; ring < rings; ring++)
        {
            float t = (ring + 0.35f) / (rings + 0.2f) * Mathf.Pi / 2, r = Mathf.Cos(t) * R0, y = Mathf.Sin(t) * H;
            var up = new Vector2(-Mathf.Sin(t) * R0, Mathf.Cos(t) * H).Normalized(); // along the slope: outwards, up
            float len = (R0 + H) / 2 * Mathf.Pi / 2 / rings * 1.35f;
            int n = Math.Max(5, Mathf.RoundToInt(Mathf.Tau * r / sod));
            for (int i = 0; i < n; i++)
            {
                float a = Mathf.Tau * (i + ring % 2 * 0.5f) / n + R(rng, -0.03f, 0.03f);
                var side = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                if (side.Z < -0.75f && y < gap) continue;
                var along = side * up.X + Vector3.Up * up.Y;
                var across = Vector3.Up.Cross(side);
                var tones = ring < rings * (grass ? 0.55f : 0.3f) ? Moss : earth;
                var box = Box(root, Mathf.Tau * r / n * R(rng, 0.84f, 0.96f), len, 0.12f, Pick(rng, tones), c + new Vector3(0, y, 0) + side * (r + R(rng, -0.03f, 0.005f)));
                box.Basis = new Basis(across, along, across.Cross(along));
            }
        }
        _detail = false;
    }

    static void CharcoalStones(Node3D root, Vector3 c, float r, int n, Random rng)
    {
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.Tau * i / n;
            if (Mathf.Sin(a) < -0.7f) continue;
            Ball(root, R(rng, 0.13f, 0.19f), Pick(rng, Masonry), c + new Vector3(Mathf.Cos(a) * r, 0.08f, Mathf.Sin(a) * r), new Vector3(1.15f, 0.85f, 1.1f), 6);
        }
    }

    /// <summary>A round wall of single stones.</summary>
    static void CharcoalDrum(Node3D root, Vector3 c, float r, float h, StandardMaterial3D[] tones, int n, int rows, Random rng)
    {
        Cyl(root, r, r + 0.02f, h, Joint, c + new Vector3(0, h / 2, 0), null, 28);
        _detail = true;
        for (int row = 0; row < rows; row++)
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.Tau * (i + row % 2 * 0.5f) / n;
            if (Mathf.Cos(a) < -0.9f) continue; // behind the passage
            Box(root, r * 6.3f / n - 0.03f, h / rows - 0.03f, 0.1f, Pick(rng, tones), c + new Vector3(Mathf.Sin(a) * r, (row + 0.5f) * h / rows, Mathf.Cos(a) * r), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        _detail = false;
    }

    static void CharcoalCollar(Node3D root, Vector3 at, float r, float h, Random rng)
    {
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8;
            Box(root, r * 0.9f, h + i % 3 * 0.03f, 0.17f, Pick(rng, Masonry), at + new Vector3(Mathf.Sin(a) * (r + 0.05f), 0, Mathf.Cos(a) * (r + 0.05f)), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        Cyl(root, r, r, h, Dark, at, null, 12);
    }

    /// <summary>The way in: masonry cheeks, the door and a roof of logs and turf, or a tiled gable. zf = front of the cheeks.</summary>
    static void CharcoalPassage(Node3D root, float zf, float depth, float w, float h, bool turf, Random rng)
    {
        float zc = zf + depth / 2, x0 = w / 2 + 0.23f;
        var tones = turf ? Masonry : Ashlars;
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.32f, h + 0.06f, depth, Joint, new Vector3(s * x0, h / 2 + 0.03f, zc));
            StoneWall(Group(root, new Vector3(s * (x0 + 0.16f), 0, zc), -90 * s), depth, h, tones, rng, 0.25f, 0.95f);
            StoneWall(Group(root, new Vector3(s * x0, 0, zf)), 0.3f, h, tones, rng, 0.25f, 1f);
        }
        Box(root, w + 0.1f, h, 0.08f, Dark, new Vector3(0, h / 2 + 0.03f, zf + 0.35f));
        SmeltModels.Door(root, zf + 0.01f, w, h);
        if (turf)
        {
            int n = Mathf.RoundToInt(depth / 0.25f);
            for (int i = 0; i < n; i++)
            {
                var at = new Vector3(0, h + 0.16f, zf + 0.1f + i * 0.25f);
                Cyl(root, 0.1f, 0.1f, w + 1.0f - i % 2 * 0.08f, Bark[i % 3], at, new Vector3(0, 0, 90), 8);
                Cyl(root, 0.078f, 0.078f, w + 1.03f - i % 2 * 0.08f, Cut, at, new Vector3(0, 0, 90), 8);
            }
            Box(root, w + 0.66f, 0.12f, depth, Moss[0], new Vector3(0, h + 0.3f, zc));
            for (int i = 0; i < 9; i++) Box(root, (w + 0.6f) / 3, 0.09f + i % 3 * 0.02f, depth / 3, Pick(rng, Moss), new Vector3((i % 3 - 1) * (w + 0.62f) / 3, h + 0.36f, zf + (i / 3 + 0.5f) * depth / 3), new Vector3(R(rng, -4f, 4f), R(rng, -6f, 6f), 0));
        }
        else
        {
            Box(root, w + 0.9f, 0.2f, depth, StoneLight, new Vector3(0, h + 0.18f, zc));
            FrontGable(root, 0, zc, depth, w + 0.75f, h + 0.27f, 0.62f, 4, 0.34f, Slate[..], Ashlars[1], WoodDark, rng);
        }
        Lantern(root, new Vector3(-x0, h - 0.12f, zf - 0.12f), 1.3f);
    }

    /// <summary>A small kiln: stone ring, sods, a short chimney and a glowing mouth at the front. Returns the place of the fire.</summary>
    static (Vector3 At, Vector3 Size) CharcoalSmall(Node3D root, Vector3 c, float r, float drum, float h, Random rng)
    {
        CharcoalDrum(root, c, r, drum, Masonry, 11, Math.Max(1, Mathf.RoundToInt(drum / 0.24f)), rng);
        CharcoalMound(root, c + new Vector3(0, drum - 0.03f, 0), r, h, 4, 0.2f, false, rng, 0.4f);
        Cyl(root, 0.14f, 0.17f, 0.4f, Stone, c + new Vector3(0, drum + h + 0.08f, 0), null, 9);
        Cyl(root, 0.19f, 0.16f, 0.08f, StoneLight, c + new Vector3(0, drum + h + 0.3f, 0), null, 9);
        Cyl(root, 0.1f, 0.1f, 0.02f, Dark, c + new Vector3(0, drum + h + 0.35f, 0), null, 9);
        float z = c.Z - r;
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.16f, 0.46f, 0.36f, StoneLight, new Vector3(c.X + s * 0.27f, 0.25f, z + 0.06f));
        Box(root, 0.76f, 0.16f, 0.4f, StoneLight, new Vector3(c.X, 0.55f, z + 0.06f));
        Box(root, 0.4f, 0.44f, 0.3f, Dark, new Vector3(c.X, 0.25f, z + 0.1f));
        return (new Vector3(c.X, 0.24f, z - 0.06f), new Vector3(0.38f, 0.36f, 0.05f));
    }
}
