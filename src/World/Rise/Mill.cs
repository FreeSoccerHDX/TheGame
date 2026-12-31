using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: the mill (drawn for 3x3): a little wooden post mill on its trestle, a smock mill of plaster and timber with a grain
// store beside it, a high tower mill of stone with a gallery and a granary with a hoist. The sails grow with it.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 900.</summary>
    static Func<Look, Node3D> MillRise => MillLevels;

    static readonly StandardMaterial3D MillCloth = C(0.90f, 0.86f, 0.76f), MillEarth = C(0.55f, 0.45f, 0.30f);

    static Node3D MillLevels(Look k)
    {
        var rng = Start(900);
        var root = new Node3D();
        if (k.Step <= 0) MillPost(root, rng);
        else if (k.Step == 1) MillSmock(root, rng);
        else MillStone(root, rng);
        return root;
    }

    // ---------------------------------------------------------------- level 1

    static void MillPost(Node3D root, Random rng)
    {
        const float cx = 0.15f, cz = 0.1f, w = 1.2f, d = 1.3f, floor = 0.95f, h = 1.2f;
        Frustum(root, 1.3f, 1.36f, 0.05f, MillEarth, new Vector3(0, 0.025f, 0), 10);
        // Trestle: crossed sleepers on stones, the post and its four braces.
        Box(root, 1.7f, 0.15f, 0.17f, WoodDark, new Vector3(cx, 0.275f, cz));
        Box(root, 0.17f, 0.15f, 1.7f, WoodDark, new Vector3(cx, 0.30f, cz));
        Frustum(root, 0.12f, 0.15f, 0.75f, Wood, new Vector3(cx, 0.62f, cz), 8);
        foreach (var way in new[] { Vector3.Left, Vector3.Right, Vector3.Forward, Vector3.Back })
        {
            var at = new Vector3(cx, 0, cz) + way * 0.72f;
            Box(root, 0.3f, 0.19f, 0.3f, Stone, at + new Vector3(0, 0.125f, 0), new Vector3(0, 8, 0));
            Beam(root, at + new Vector3(0, 0.34f, 0), new Vector3(cx, 0.93f, cz) + way * 0.14f, 0.12f, Wood);
        }
        // The body that turns on the post, all of boards.
        Box(root, w + 0.1f, 0.12f, d + 0.1f, WoodDark, new Vector3(cx, floor, cz));
        Box(root, w, h, d, Wood, new Vector3(cx, floor + h / 2 + 0.02f, cz));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, w, d, floor + 0.05f, cx, cz), s % 2 == 0 ? w : d, h - 0.06f, Boards, rng, 0.17f);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Box(root, 0.11f, h, 0.11f, WoodDark, new Vector3(cx + x * w / 2, floor + h / 2 + 0.02f, cz + z * d / 2));
        var roof = Group(root, new Vector3(cx, 0, cz), 90);
        Gable(roof, d, w, floor + h, 0.62f, 0.12f, 0.13f, 4, 0.24f, 0.05f, Thatch, Wood, WoodDark, rng);
        Window(Face(root, 1, w, d, floor, cx, cz), 0, 0.68f, 0.28f, 0.3f);
        // Side door with a landing and steps down to the front.
        Door(Face(root, 3, w, d, floor + 0.06f, cx, cz), -0.3f, 0, 0.42f, 0.78f, Bricks[1], WoodDark);
        const float sx = -0.73f, land = 0.14f;
        Box(root, 0.5f, 0.07f, 0.56f, WoodLight, new Vector3(sx, floor + 0.01f, land + 0.27f));
        foreach (float z in new[] { land + 0.05f, land + 0.49f }) Box(root, 0.08f, floor - 0.02f, 0.08f, WoodDark, new Vector3(sx - 0.18f, floor / 2, z));
        foreach (float x in new[] { -0.2f, 0.2f }) Beam(root, new Vector3(sx + x, 0.04f, -0.92f), new Vector3(sx + x, floor - 0.03f, land + 0.02f), 0.06f, WoodDark, 0.1f);
        for (int i = 1; i < 7; i++) Box(root, 0.52f, 0.045f, 0.17f, WoodLight, new Vector3(sx, i * 0.135f + 0.04f, Mathf.Lerp(-0.92f, land, i / 7f)));
        Beam(root, new Vector3(sx - 0.22f, 0.4f, -0.8f), new Vector3(sx - 0.22f, floor + 0.4f, land + 0.05f), 0.05f, Wood);
        foreach (var (y, z) in new[] { (0.1f, -0.8f), (floor, land + 0.05f) }) Box(root, 0.05f, 0.42f, 0.05f, Wood, new Vector3(sx - 0.22f, y + 0.2f, z));
        // Tail pole that turns the body into the wind.
        Beam(root, new Vector3(cx, floor + 0.05f, cz + d / 2 - 0.1f), new Vector3(cx, 0.12f, 1.36f), 0.1f, Wood);
        Cyl(root, 0.13f, 0.13f, 0.07f, WoodDark, new Vector3(cx + 0.09f, 0.16f, 1.32f), new Vector3(0, 0, 90), 12);
        // Sheaves and sacks wait beside it, a bit of fence at the back.
        foreach (var (x, z) in new[] { (1.13f, -0.72f), (1.24f, -0.42f), (0.98f, -0.98f) }) MillSheaf(root, new Vector3(x, 0.04f, z));
        Sack(root, new Vector3(0.62f, 0.05f, -0.98f), 0.15f, Rope);
        Sack(root, new Vector3(0.36f, 0.05f, -1.06f), 0.14f, Cream);
        for (int i = 0; i < 4; i++) Box(root, 0.08f, 0.44f, 0.08f, WoodDark, new Vector3(1.4f, 0.22f, -0.1f + i * 0.5f));
        foreach (float y in new[] { 0.2f, 0.36f }) Box(root, 0.04f, 0.06f, 1.62f, Wood, new Vector3(1.4f, y, 0.65f));

        MillSails(root, new Vector3(cx, 2.02f, -0.88f), cz - d / 2 + 0.1f, 1.42f, 0.32f, 3, null);
    }

    // ---------------------------------------------------------------- level 2

    static void MillSmock(Node3D root, Random rng)
    {
        const float cx = 0.36f, cz = 0.02f, top = 3.02f;
        Box(root, 2.84f, 0.1f, 2.6f, StoneDark, new Vector3(0, 0.05f, 0.05f));
        // Stone foot and the slim plastered shaft between dark timbers.
        MillTier(root, cx, cz, 0.08f, 1.04f, 0.98f, 1.0f, Masonry, 0.2f, rng);
        Frustum(root, 1.08f, 1.08f, 0.1f, WoodDark, new Vector3(cx, 1.12f, cz), 8);
        Frustum(root, 0.68f, 0.95f, top - 1.15f, Plaster, new Vector3(cx, (top + 1.15f) / 2, cz), 8);
        for (int i = 0; i < 8; i++)
        {
            Vector3 P(float r, float y, float turn = 0.5f) => new(cx + Mathf.Sin(Mathf.Tau * (i + turn) / 8) * r, y, cz + Mathf.Cos(Mathf.Tau * (i + turn) / 8) * r);
            Beam(root, P(0.95f, 1.16f), P(0.685f, top), 0.1f, WoodDark);
            Beam(root, P(0.81f, 2.14f), P(0.81f, 2.14f, 1.5f), 0.07f, WoodDark);
        }
        MillCap(root, cx, cz, top, 0.84f, 0.92f, Slate);
        MillFantail(root, cx, cz + 0.62f, top + 0.2f, 0.32f);
        Door(Group(root, new Vector3(cx, 0.1f, cz - 0.96f)), 0, 0, 0.54f, 0.82f, Bricks[1], WoodDark);
        Box(root, 0.8f, 0.06f, 0.3f, StoneLight, new Vector3(cx, 0.1f, -1.12f));
        MillWindow(root, cx, cz, 1.72f, 0.855f, 0, 0.3f);
        MillWindow(root, cx, cz, 1.72f, 0.855f, 2, 0.3f);
        MillWindow(root, cx, cz, 2.55f, 0.735f, 2, 0.24f);

        // Grain store of half timber on the left.
        const float ax = -0.86f, az = 0.22f, w = 1.12f, d = 2.05f, wall = 1.0f;
        StoneBody(root, w + 0.15f, 0.24f, d + 0.15f, 0.08f, Masonry, rng, ax, az, 0.12f, false);
        Box(root, w, wall, d, Plaster, new Vector3(ax, 0.3f + wall / 2, az));
        for (int s = 0; s < 4; s++)
            if (s != 1) Frame(Face(root, s, w, d, 0.3f, ax, az), s % 2 == 0 ? w : d, wall, 0.5f, s != 0, 0.1f);
        Gable(Group(root, new Vector3(ax, 0, az), 90), d, w, 0.3f + wall, 0.62f, 0.13f, 0.13f, 4, 0.22f, 0.045f, Slate, Plaster, WoodDark, rng);
        var front = Face(root, 0, w, d, 0, ax, az);
        Door(front, -0.02f, 0.1f, 0.6f, 0.86f, Wood, WoodDark);
        Window(front, 0, 1.5f, 0.24f, 0.24f, null, false);
        Window(Face(root, 3, w, d, 0.3f, ax, az), 0.02f, 0.72f, 0.34f, 0.3f, Teal[0]);
        Sack(root, new Vector3(-1.28f, 0.1f, -1.02f), 0.16f, Rope);
        Sack(root, new Vector3(-0.28f, 0.1f, -1.08f), 0.15f, Cream);
        MillGrindstone(root, new Vector3(1.14f, 0.36f, -0.98f));

        MillSails(root, new Vector3(cx, 3.2f, -1.16f), cz - 0.4f, 1.85f, 0.42f, 4, null);
    }

    // ---------------------------------------------------------------- level 3

    static void MillStone(Node3D root, Random rng)
    {
        const float cx = 0.32f, cz = 0f, deck = 2.08f, top = 4.2f;
        StoneBody(root, 2.94f, 0.16f, 2.94f, 0f, Masonry, rng, 0, 0, 0.16f);
        // The tower: a broad foot with the gallery on it, the shaft above, string courses of light stone.
        MillTier(root, cx, cz, 0.14f, 1.12f, 0.97f, deck - 0.14f, Masonry, 0.27f, rng);
        MillTier(root, cx, cz, deck, 0.92f, 0.74f, top - deck, new[] { StoneLight, C(0.75f, 0.72f, 0.66f), Masonry[1] }, 0.27f, rng);
        Frustum(root, 1.15f, 1.17f, 0.12f, StoneLight, new Vector3(cx, 0.2f, cz), 8);
        Frustum(root, 0.87f, 0.88f, 0.1f, StoneLight, new Vector3(cx, 3.2f, cz), 8);
        const float rail = 1.3f;
        Frustum(root, 1.38f, 1.38f, 0.09f, Wood, new Vector3(cx, deck, cz), 8);
        for (int i = 0; i < 8; i++)
        {
            Vector3 P(float r, float y, float turn = 0.5f) => new(cx + Mathf.Sin(Mathf.Tau * (i + turn) / 8) * r, y, cz + Mathf.Cos(Mathf.Tau * (i + turn) / 8) * r);
            if (P(1, 0).X > cx) Beam(root, P(0.99f, 1.55f), P(1.28f, deck - 0.04f), 0.1f, WoodDark);
            else Beam(root, P(0.98f, 1.84f), P(1.2f, deck - 0.04f), 0.1f, WoodDark);
            Box(root, 0.07f, 0.34f, 0.07f, WoodDark, P(rail, deck + 0.2f));
            foreach (float y in new[] { 0.19f, 0.34f }) Beam(root, P(rail, deck + y), P(rail, deck + y, 1.5f), 0.045f, WoodLight);
        }
        MillCap(root, cx, cz, top, 0.94f, 1.2f, CopperTiles);
        MillFantail(root, cx, cz + 0.7f, top + 0.25f, 0.46f);
        Door(Group(root, new Vector3(cx, 0.16f, cz - 1.04f)), 0, 0, 0.6f, 0.92f, Bricks[1], StoneLight, true);
        foreach (float x in new[] { -0.48f, 0.48f }) Lantern(root, new Vector3(cx + x, 0.98f, -1.06f), 1.2f);
        MillWindow(root, cx, cz, 1.6f, 1.0f, 2, 0.34f);
        foreach (int side in new[] { 0, 2, 6 }) MillWindow(root, cx, cz, 2.82f, 0.86f, side, 0.32f);
        foreach (int side in new[] { 2, 6 }) MillWindow(root, cx, cz, 3.65f, 0.79f, side, 0.26f);

        // Granary of stone with a hoist in the gable.
        const float ax = -0.88f, az = 0.2f, w = 1.14f, d = 2.4f, wall = 1.28f;
        StoneBody(root, w, wall, d, 0.14f, Masonry, rng, ax, az, 0.23f);
        Gable(Group(root, new Vector3(ax, 0, az), 90), d, w, 0.14f + wall, 0.5f, 0.1f, 0.1f, 4, 0.22f, 0.045f, CopperTiles, Plaster, WoodDark, rng);
        var front = Face(root, 0, w, d, 0, ax, az);
        Door(front, -0.04f, 0.16f, 0.62f, 0.8f, Teal[0], WoodDark);
        Box(front, 0.36f, 0.36f, 0.06f, WoodDark, new Vector3(-0.04f, 1.36f, -0.03f));
        Box(front, 0.27f, 0.29f, 0.05f, Dark, new Vector3(-0.04f, 1.36f, -0.05f));
        Box(root, 0.08f, 0.08f, 0.5f, WoodDark, new Vector3(ax - 0.04f, 1.65f, az - d / 2 - 0.05f));
        Cyl(root, 0.014f, 0.014f, 0.32f, Rope, new Vector3(ax - 0.04f, 1.47f, az - d / 2 - 0.25f), null, 5);
        Sack(root, new Vector3(ax - 0.04f, 1.05f, az - d / 2 - 0.25f), 0.13f, Cream);
        foreach (float x in new[] { -0.7f, 0f, 0.7f }) Window(Face(root, 3, w, d, 0.14f, ax, az), x, 0.78f, 0.3f, 0.38f, Teal[0]);
        Sack(root, new Vector3(-1.3f, 0.16f, -1.24f), 0.16f, Rope);
        Sack(root, new Vector3(-0.32f, 0.16f, -1.2f), 0.16f, Rope);
        MillGrindstone(root, new Vector3(1.24f, 0.42f, -1.05f));
        Barrel(root, new Vector3(1.22f, 0.16f, 1.18f), 0.17f, 0.42f);

        MillSails(root, new Vector3(cx, 4.52f, -1.27f), cz - 0.45f, 2.02f, 0.58f, 5, Red);
    }

    // ---------------------------------------------------------------- parts

    /// <summary>One storey of an eight-sided stone tower.</summary>
    static void MillTier(Node3D root, float cx, float cz, float y, float bottom, float top, float h, StandardMaterial3D[] tones, float course, Random rng)
    {
        float cos = Mathf.Cos(Mathf.Pi / 8), side = 2 * Mathf.Sin(Mathf.Pi / 8), lean = Mathf.RadToDeg(Mathf.Atan2((bottom - top) * cos, h));
        Frustum(root, top, bottom, h, Joint, new Vector3(cx, y + h / 2, cz), 8);
        int parts = h > 1.5f ? 2 : 1;
        for (int i = 0; i < 8; i++)
        for (int p = 0; p < parts; p++)
        {
            float a = Mathf.Tau * i / 8, r = Mathf.Lerp(bottom, top, p / (float)parts), next = Mathf.Lerp(bottom, top, (p + 1f) / parts);
            var face = Group(root, new Vector3(cx + Mathf.Sin(a) * r * cos, y + p * h / parts, cz + Mathf.Cos(a) * r * cos));
            face.RotationDegrees = new Vector3(lean, Mathf.RadToDeg(a) + 180, 0);
            StoneWall(face, (r + next) / 2 * side, h / parts, tones, rng, course, 0.8f);
        }
    }

    /// <summary>A window on side <paramref name="side"/> (0 = front, 2 = right, 6 = left) of an eight-sided shaft with corner radius <paramref name="r"/> there.</summary>
    static void MillWindow(Node3D root, float cx, float cz, float y, float r, int side, float w)
    {
        float a = Mathf.Tau * side / 8, q = r * Mathf.Cos(Mathf.Pi / 8);
        Window(Group(root, new Vector3(cx + Mathf.Sin(a) * q, y, cz - Mathf.Cos(a) * q), -Mathf.RadToDeg(a)), 0, 0, w, w * 1.25f);
    }

    static void MillCap(Node3D root, float cx, float cz, float y, float r, float h, StandardMaterial3D[] tones)
    {
        Frustum(root, r * 0.93f, r * 0.9f, 0.14f, WoodDark, new Vector3(cx, y + 0.05f, cz), 8);
        Spire(root, new Vector3(cx, y + 0.1f, cz), r, r * 0.62f, h * 0.55f, 2, 8, tones);
        Spire(root, new Vector3(cx, y + 0.1f + h * 0.55f, cz), r * 0.66f, 0.05f, h * 0.45f, 2, 8, tones);
        Ball(root, 0.09f, Brass, new Vector3(cx, y + 0.14f + h, cz));
    }

    /// <summary>The little wheel at the back that turns the cap into the wind.</summary>
    static void MillFantail(Node3D root, float cx, float z, float y, float r)
    {
        var hub = new Vector3(cx, y + 0.45f, z + 0.5f);
        Beam(root, new Vector3(cx, y + 0.1f, z - 0.25f), hub, 0.1f, WoodDark);
        Beam(root, new Vector3(cx, y - 0.1f, z - 0.1f), hub + new Vector3(0, -0.04f, -0.05f), 0.07f, WoodDark);
        Cyl(root, 0.07f, 0.07f, 0.2f, Brass, hub, new Vector3(90, 0, 0), 8);
        for (int i = 0; i < 3; i++) Box(root, r * 2f, 0.035f, 0.035f, WoodDark, hub + new Vector3(0, 0, 0.045f), new Vector3(0, 0, 60 * i));
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Tau * i / 6;
            Box(root, r * 0.9f, r * 0.38f, 0.025f, i % 2 == 0 ? Cream : Red, hub + new Vector3(Mathf.Cos(a) * r * 0.72f, Mathf.Sin(a) * r * 0.72f, i % 2 * 0.03f + 0.03f), new Vector3(20, 0, 60 * i));
        }
    }

    static void MillSheaf(Node3D root, Vector3 foot)
    {
        Frustum(root, 0.07f, 0.15f, 0.26f, Thatch[1], foot + new Vector3(0, 0.13f, 0), 7);
        Frustum(root, 0.16f, 0.07f, 0.2f, Thatch[2], foot + new Vector3(0, 0.35f, 0), 7);
        Cyl(root, 0.085f, 0.085f, 0.05f, WoodDark, foot + new Vector3(0, 0.26f, 0), null, 7);
    }

    static void MillGrindstone(Node3D root, Vector3 at)
    {
        Cyl(root, 0.28f, 0.28f, 0.12f, StoneLight, at, new Vector3(72, -20, 0), 14);
        Cyl(root, 0.07f, 0.07f, 0.15f, Dark, at, new Vector3(72, -20, 0), 8);
    }

    /// <summary>The shaft from <paramref name="from"/> (z inside the mill) to the hub and four sails that turn while the mill works (FoodModels.Refresh).</summary>
    static void MillSails(Node3D root, Vector3 hub, float from, float len, float wide, int fields, Material tip)
    {
        float t = 0.05f + len * 0.015f;
        Cyl(root, t * 1.4f, t * 1.4f, from - hub.Z, WoodDark, new Vector3(hub.X, hub.Y, (from + hub.Z) / 2), new Vector3(90, 0, 0), 8);
        var sails = new FoodSpinner { Name = "Sails", Position = hub };
        root.AddChild(sails);
        Cyl(sails, t * 2f, t * 2f, 0.15f, WoodDark, Vector3.Zero, new Vector3(90, 0, 0), 8);
        Ball(sails, t * 1.2f, tip == null ? Iron : Brass, new Vector3(0, 0, -0.09f), null, 7);
        float low = len * 0.24f, cloth = len - low - 0.04f;
        for (int i = 0; i < 4; i++)
        {
            var arm = new Node3D { RotationDegrees = new Vector3(0, 0, 45 + i * 90) };
            sails.AddChild(arm);
            Box(arm, t, len, t * 0.8f, Wood, new Vector3(0, len / 2, 0));
            float x = wide / 2 + t * 0.4f;
            for (int f = 0; f < fields; f++)
                Box(arm, wide, cloth / fields - 0.01f, 0.03f, tip != null && f == fields - 1 ? tip : MillCloth, new Vector3(x, low + (f + 0.5f) * cloth / fields, 0.025f));
            for (int f = 0; f <= fields; f++) Box(arm, wide + 0.05f, 0.035f, 0.09f, WoodLight, new Vector3(x, low + f * cloth / fields, 0.012f));
        }
        StaticBatch.BakePart(sails, FormattableString.Invariant($"sails:{len}:{wide}:{fields}:{tip != null}")); // turn as one
    }
}
