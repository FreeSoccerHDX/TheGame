using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.52.1 chicken coop: 1 = a little board hutch on stilts with a rough fence, 2 = a long red henhouse with a tiled roof,
// 3 = a stone-based hen barn with a dovecote tower, a gallery and a long ramp. The hens (HerdView) walk in the run in front,
// z −1.2 … 0, at every level; "Ground" is coloured by the view.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 910.</summary>
    static Func<Look, Node3D> CoopRise => CoopLevels;

    static readonly StandardMaterial3D[] CoopRed = { C(0.60f, 0.22f, 0.16f), C(0.66f, 0.26f, 0.18f), C(0.55f, 0.20f, 0.15f) };

    static Node3D CoopLevels(Look k)
    {
        var rng = Start(910);
        var root = new Node3D();
        var herd = HerdRules.Chickens;
        float size = k.Step <= 0 ? 2.72f : 2.9f, e = size / 2 - 0.05f;
        Add(root, new BoxMesh { Size = new Vector3(size, 0.08f, size) }, new StandardMaterial3D { AlbedoColor = HerdView.RunColor(1f), Roughness = 1f }, new Vector3(0, 0.04f, 0)).Name = HerdView.GroundName;
        if (k.Step <= 0) CoopHutch(root, rng, e);
        else if (k.Step == 1) CoopHenhouse(root, rng, e);
        else CoopBarn(root, rng, e);
        // Feed trough in the run.
        var trough = new Vector3((float)herd.TroughX, 0.08f, (float)herd.TroughZ);
        Box(root, 0.5f, 0.12f, 0.22f, Wood, trough + new Vector3(0, 0.06f, 0));
        Box(root, 0.42f, 0.03f, 0.15f, Thatch[2], trough + new Vector3(0, 0.12f, 0));
        root.AddChild(new HerdView(herd) { Name = HerdModels.ViewName });
        return root;
    }

    /// <summary>The fence round the run: front and both sides up to <paramref name="back"/>.</summary>
    static void CoopFence(Node3D root, float e, float back, float h, int posts, Material post, Material rail, float railH, float thick, bool caps = false)
    {
        void Side(Vector3 a, Vector3 b, int n, bool last)
        {
            for (int i = 0; i < (last ? n + 1 : n); i++)
            {
                var p = a.Lerp(b, i / (float)n);
                Box(root, thick, h, thick, post, p + new Vector3(0, h / 2, 0));
                if (caps) Box(root, thick + 0.06f, 0.05f, thick + 0.06f, StoneLight, p + new Vector3(0, h + 0.02f, 0));
            }
            foreach (float y in new[] { h * 0.42f, h * 0.82f }) Beam(root, a + new Vector3(0, y, 0), b + new Vector3(0, y, 0), railH, rail, 0.045f);
        }
        Side(new Vector3(-e, 0, back), new Vector3(-e, 0, -e), 2, false);
        Side(new Vector3(-e, 0, -e), new Vector3(e, 0, -e), posts, false);
        Side(new Vector3(e, 0, -e), new Vector3(e, 0, back), 2, true);
    }

    /// <summary>A hens' door (dark hole with a light frame) on a face.</summary>
    static void CoopHole(Node3D face, float x, float y, float w, float h, Material frame)
    {
        Box(face, w, h, 0.05f, Dark, new Vector3(x, y + h / 2, -0.035f));
        foreach (float s in new[] { -1f, 1f }) Box(face, 0.05f, h + 0.04f, 0.09f, frame, new Vector3(x + s * (w / 2 + 0.02f), y + h / 2, -0.035f));
        Box(face, w + 0.12f, 0.05f, 0.1f, frame, new Vector3(x, y + h + 0.02f, -0.035f));
    }

    /// <summary>A ramp with rungs between two points.</summary>
    static void CoopRamp(Node3D root, Vector3 low, Vector3 high, float width, int rungs)
    {
        var dir = (high - low).Normalized();
        var side = dir.Cross(Vector3.Up).Normalized();
        var up = side.Cross(dir);
        var basis = new Basis(side, up, -dir);
        Box(root, width, 0.04f, low.DistanceTo(high), WoodLight, (low + high) / 2).Basis = basis;
        for (int i = 0; i < rungs; i++) Box(root, width - 0.03f, 0.035f, 0.035f, WoodDark, low.Lerp(high, (i + 0.5f) / rungs) + up * 0.03f).Basis = basis;
    }

    static void CoopCock(Node3D root, Vector3 foot, float s)
    {
        var n = Group(root, foot);
        Cyl(n, 0.018f * s, 0.024f * s, 0.5f * s, Iron, new Vector3(0, 0.2f * s, 0), null, 5);
        Box(n, 0.36f * s, 0.025f * s, 0.025f * s, Iron, new Vector3(0, 0.24f * s, 0));
        Ball(n, 0.09f * s, Brass, new Vector3(0, 0.48f * s, 0), new Vector3(1.3f, 0.9f, 0.45f), 7);
        Ball(n, 0.052f * s, Brass, new Vector3(-0.1f * s, 0.58f * s, 0), new Vector3(1, 1.2f, 0.6f), 6);
        Add(n, new PrismMesh { Size = new Vector3(0.16f, 0.19f, 0.03f) * s }, Brass, new Vector3(0.12f * s, 0.55f * s, 0), new Vector3(0, 0, -35));
        Box(n, 0.06f * s, 0.05f * s, 0.026f * s, Red, new Vector3(-0.1f * s, 0.655f * s, 0));
    }

    static void CoopHutch(Node3D root, Random rng, float e)
    {
        CoopFence(root, e, 0.25f, 0.42f, 3, Bark[0], Bark[2], 0.05f, 0.09f);
        const float w = 1.3f, d = 0.75f, cx = 0.3f, cz = 0.75f, y = 0.42f, h = 0.52f, rise = 0.24f;
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Cyl(root, 0.055f, 0.065f, y, Bark[1], new Vector3(cx + x * 0.55f, y / 2, cz + z * 0.28f), null, 7);
        Box(root, w + 0.1f, 0.07f, d + 0.1f, WoodDark, new Vector3(cx, y - 0.02f, cz));
        Box(root, w, h, d, Boards[2], new Vector3(cx, y + h / 2, cz));
        Add(root, new PrismMesh { Size = new Vector3(d, rise, w), LeftToRight = 1f }, Boards[2], new Vector3(cx, y + h + rise / 2, cz), new Vector3(0, 90, 0));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, w, d, y, cx, cz), s % 2 == 0 ? w : d, s == 0 ? h + rise - 0.03f : h, Boards, rng, 0.18f);
        const float slope = rise / d;
        HalfRoof(root, cx, w + 0.26f, cz + d / 2 + 0.16f, y + h - 0.16f * slope + 0.02f, cz - d / 2 - 0.2f, y + h + rise + 0.2f * slope + 0.02f, 3, 0.3f, 0.06f, Thatch, WoodDark, rng);
        var f = Face(root, 0, w, d, y, cx, cz);
        CoopHole(f, -0.3f, 0.03f, 0.3f, 0.38f, WoodLight);
        CoopHole(f, 0.3f, 0.24f, 0.24f, 0.2f, WoodLight);
        CoopRamp(root, new Vector3(cx - 0.3f, 0.08f, -0.25f), new Vector3(cx - 0.3f, y + 0.01f, cz - d / 2 - 0.04f), 0.28f, 5);
        // Straw heap and a barrel of grain beside the hutch.
        Ball(root, 0.34f, Thatch[0], new Vector3(-0.88f, 0.1f, 0.95f), new Vector3(1f, 0.95f, 1f), 9);
        Barrel(root, new Vector3(-0.72f, 0.08f, 0.42f), 0.15f, 0.36f, Thatch[2]);
    }

    static void CoopHenhouse(Node3D root, Random rng, float e)
    {
        CoopFence(root, e, 0.2f, 0.55f, 4, Cream, Cream, 0.05f, 0.1f);
        const float w = 2.44f, d = 1.05f, cz = 0.8f, y = 0.45f, h = 0.82f;
        foreach (float x in new[] { -1.12f, 0f, 1.12f })
        foreach (float z in new[] { -0.42f, 0.42f })
        {
            Box(root, 0.14f, 0.38f, 0.14f, WoodDark, new Vector3(x, 0.2f, cz + z));
            Box(root, 0.23f, 0.12f, 0.23f, Stone, new Vector3(x, 0.12f, cz + z));
        }
        Box(root, w + 0.16f, 0.09f, d + 0.16f, WoodDark, new Vector3(0, y - 0.04f, cz));
        Box(root, w - 0.02f, h, d - 0.02f, CoopRed[2], new Vector3(0, y + h / 2, cz));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, w, d, y, 0, cz), s % 2 == 0 ? w : d, h, CoopRed, rng, 0.18f);
        foreach (float x in new[] { -w / 2, w / 2 })
        foreach (float z in new[] { -d / 2, d / 2 }) Box(root, 0.12f, h, 0.12f, Cream, new Vector3(x, y + h / 2, cz + z));
        var body = Group(root, new Vector3(0, 0, cz));
        float ridge = Gable(body, w, d, y + h, 0.78f, 0.15f, 0.14f, 5, 0.32f, 0.055f, RedTiles, CoopRed[0], Cream, rng);
        var f = Face(root, 0, w, d, y, 0, cz);
        CoopHole(f, -0.72f, 0.02f, 0.32f, 0.42f, Cream);
        CoopRamp(root, new Vector3(-0.72f, 0.08f, -0.45f), new Vector3(-0.72f, y + 0.01f, cz - d / 2 - 0.06f), 0.3f, 7);
        Window(f, 0f, 0.45f, 0.32f, 0.32f);
        Box(f, 0.72f, 0.36f, 0.24f, Boards[1], new Vector3(0.74f, 0.27f, -0.12f)); // nest boxes with a flap
        Box(f, 0.8f, 0.04f, 0.34f, WoodDark, new Vector3(0.74f, 0.48f, -0.14f), new Vector3(-14, 0, 0));
        for (int i = 0; i < 2; i++) Cyl(f, 0.09f, 0.09f, 0.03f, Dark, new Vector3(0.57f + i * 0.34f, 0.29f, -0.24f), new Vector3(90, 0, 0), 10);
        CoopCock(root, new Vector3(0.8f, ridge + 0.05f, cz), 0.9f);
    }

    static void CoopBarn(Node3D root, Random rng, float e)
    {
        CoopFence(root, e, 0.15f, 0.62f, 4, StoneLight, WoodDark, 0.07f, 0.17f, true);
        const float w = 2.7f, d = 1.16f, cz = 0.82f, y = 0.55f, h = 0.8f, top = y + h;
        StoneBody(root, w + 0.06f, y, d + 0.06f, 0f, Masonry, rng, 0, cz, 0.18f, false);
        Box(root, w, h, d, Cream, new Vector3(0, y + h / 2, cz));
        for (int s = 0; s < 4; s++) Frame(Face(root, s, w, d, y, 0, cz), s % 2 == 0 ? w : d, h, 0.36f, true, 0.1f);
        var body = Group(root, new Vector3(0, 0, cz));
        Gable(body, w, d, top, 0.82f, 0.1f, 0.12f, 5, 0.32f, 0.055f, Slate, CoopRed[0], Cream, rng);
        // The dovecote tower in the middle.
        const float t = 1.04f, tz = 0.72f, th = 2.42f;
        Box(root, t, th - 0.3f, t, CoopRed[2], new Vector3(0, 0.3f + (th - 0.3f) / 2, tz));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, t, t, s == 0 ? y : top, 0, tz), t, s == 0 ? th - y : th - top, CoopRed, rng, 0.17f);
        foreach (float x in new[] { -t / 2, t / 2 })
        foreach (float z in new[] { -t / 2, t / 2 }) Box(root, 0.12f, th, 0.12f, Cream, new Vector3(x, th / 2, tz + z));
        Box(root, t + 0.2f, 0.1f, t + 0.2f, Cream, new Vector3(0, th + 0.02f, tz));
        Spire(root, new Vector3(0, th + 0.06f, tz), 0.95f, 0.04f, 0.86f, 5, 4, Slate);
        CoopCock(root, new Vector3(0, th + 0.92f, tz), 1.1f);
        var f = Face(root, 0, t, t, 0, 0, tz);
        CoopHole(f, 0f, y + 0.02f, 0.36f, 0.46f, Cream);
        CoopRamp(root, new Vector3(0, 0.08f, -0.62f), new Vector3(0, y + 0.01f, tz - t / 2 - 0.05f), 0.34f, 7);
        // The gallery before the upper hole, reached by a long ramp along the front.
        const float gy = 1.38f, gz = 0.0f;
        Box(root, t + 0.16f, 0.07f, 0.42f, WoodDark, new Vector3(0, gy, gz));
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(s * 0.4f, 1.02f, tz - t / 2), new Vector3(s * 0.4f, gy - 0.02f, gz - 0.12f), 0.07f, WoodDark);
        CoopHole(f, 0f, gy + 0.05f, 0.3f, 0.36f, Cream);
        foreach (int side in new[] { 0, 1, 3 })
        for (int i = 0; i < 3; i++) Cyl(Face(root, side, t, t, 0, 0, tz), 0.075f, 0.075f, 0.04f, Dark, new Vector3((i - 1) * 0.28f, 2.12f, -0.045f), new Vector3(90, 0, 0), 10);
        CoopRamp(root, new Vector3(1.28f, 0.08f, gz), new Vector3(0.56f, gy + 0.02f, gz), 0.26f, 9);
        foreach (float s in new[] { -1f, 1f }) Window(Face(root, 0, w, d, y, 0, cz), s * 0.93f, 0.55f, 0.36f, 0.3f, null, false);
    }
}
