using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

// 0.52.1 Ziegelei (5 × 4). Level 1: a low beehive kiln and a thatched drying roof in a clay yard. Level 2: a tall bottle kiln and
// a tiled drying shed. Level 3: a brick works hall over the whole width with an open drying loft, two bottle kilns, a great stack.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 924.</summary>
    static Func<Look, Node3D> BrickworksRise => BrickworksLevels;

    static Node3D BrickworksLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(924);
        if (k.Step <= 0) BrickworksYard(root, rng);
        else if (k.Step == 1) BrickworksShed(root, rng);
        else BrickworksHall(root, rng);
        return root;
    }

    static void BrickworksYard(Node3D root, Random rng)
    {
        Box(root, 4.0f, 0.06f, 3.3f, Soil, new Vector3(0, 0.03f, 0.05f));
        var fire = BrickworksKiln(root, new Vector3(0.88f, 0, 0.4f), 0.9f, 0.3f, 1.35f, 0.3f, 12, false, 0.8f, rng);
        Cyl(root, 0.27f, 0.31f, 0.55f, Bricks[1], new Vector3(0.88f, 1.95f, 0.4f), null, 10);
        Cyl(root, 0.35f, 0.31f, 0.12f, StoneDark, new Vector3(0.88f, 2.26f, 0.4f), null, 10);
        Cyl(root, 0.2f, 0.2f, 0.02f, Dark, new Vector3(0.88f, 2.33f, 0.4f), null, 10);
        KilnFires(root, fire);
        KilnLight(root, fire.At, 3.2f);
        SteamModels.AddSmoke(root, new Vector3(0.88f, 2.4f, 0.4f));
        // Drying roof of thatch on four posts, one shelf of bricks.
        BrickworksPosts(root, new[] { -1.8f, -0.38f }, new[] { -0.45f, 1.35f }, 0.06f, 1.42f, rng);
        HallRoof(root, -1.09f, 1.6f, 0.1f, -0.75f, 0.45f, 1.6f, 1.36f, 2.0f, 4, 4, 0.4f, 0.09f, Thatch, Boards[0], WoodDark, rng);
        BrickworksShelves(root, -1.09f, 0.95f, 1.36f, 0.06f, 0.5f, 2, 5);
        // The yard: clay heap with a shovel, moulding bench, a few finished bricks.
        Rocks(root, new Vector3(-1.45f, 0.04f, -1.1f), 0.32f, 0.27f, 8, new[] { C(0.62f, 0.40f, 0.26f), C(0.56f, 0.35f, 0.23f), C(0.68f, 0.45f, 0.30f) }, rng);
        Beam(root, new Vector3(-1.02f, 0.05f, -1.15f), new Vector3(-1.12f, 0.95f, -1.05f), 0.05f, WoodLight);
        CraftModels45.BrickStack(root, 1.4f, 0.11f, -1.2f, 2, 3);
    }

    static void BrickworksShed(Node3D root, Random rng)
    {
        Box(root, 4.8f, 0.08f, 3.7f, StoneDark, new Vector3(0, 0.04f, 0.05f));
        for (int i = 0; i < 24; i++) // paving in front
            Box(root, 0.36f, 0.03f, 0.3f, Pick(rng, Masonry), new Vector3(-2.2f + i % 12 * 0.4f, 0.084f + R(rng, 0, 0.01f), i < 12 ? -1.6f : -1.26f));
        var fire = BrickworksKiln(root, new Vector3(1.2f, 0, 0.45f), 1.12f, 0.4f, 3.2f, 0.36f, 14, true, 1f, rng);
        KilnFires(root, fire);
        KilnLight(root, fire.At, 4f);
        SteamModels.AddSmoke(root, new Vector3(1.2f, 3.85f, 0.45f));
        BrickworksPosts(root, new[] { -2.2f, -0.12f }, new[] { -1.35f, 1.6f }, 0.08f, 2.16f, rng);
        var back = Group(root, new Vector3(-1.16f, 0.08f, 1.7f), 180);
        Slab(back, 2.1f, 2.0f, 0.05f, Boards[2]);
        BoardWall(back, 2.1f, 2.0f, Boards, rng, 0.2f);
        HallRoof(root, -1.16f, 2.34f, 0.14f, -1.66f, 0.12f, 1.9f, 2.25f, 3.15f, 6, 6, 0.32f, 0.055f, RedTiles[..], Boards[0], WoodDark, rng);
        BrickworksShelves(root, -1.16f, 1.8f, 1.35f, 0.08f, 0.5f, 3, 7);
        Box(root, 1.0f, 0.08f, 0.6f, Wood, new Vector3(-1.6f, 0.75f, -0.55f)); // moulding table
        foreach (float x in new[] { -2.0f, -1.2f }) Box(root, 0.1f, 0.66f, 0.45f, WoodDark, new Vector3(x, 0.4f, -0.55f));
        for (int i = 0; i < 3; i++) Box(root, 0.22f, 0.1f, 0.34f, Bricks[2], new Vector3(-1.9f + i * 0.28f, 0.835f, -0.55f));
        CraftModels45.BrickStack(root, 1.9f, 0.15f, -1.5f, 3, 5);
        CraftModels45.BrickStack(root, 0.3f, 0.15f, -1.5f, 2, 4);
        Lantern(root, new Vector3(-0.12f, 1.42f, -1.48f), 1.3f);
    }

    static void BrickworksHall(Node3D root, Random rng)
    {
        const float w = 4.66f, d = 1.5f, z = 1.08f, y = 0.1f, h1 = 1.65f, loft = y + h1 + 0.14f, h2 = 1.05f, top = loft + h2;
        Box(root, 4.95f, y, 3.9f, StoneDark, new Vector3(0, y / 2, 0));
        for (int i = 0; i < 9; i++) Box(root, 0.36f, 0.03f, 0.36f, Pick(rng, Ashlars), new Vector3(-0.4f + i % 3 * 0.4f, y + 0.008f, -1.72f + i / 3 * 0.4f));
        // Ground floor of brick with stone corners, windows at the ends.
        Box(root, w, h1, d, Bricks[1], new Vector3(0, y + h1 / 2, z));
        for (int s = 0; s < 4; s++) StoneWall(Face(root, s, w, d, y, 0, z), (s % 2 == 0 ? w : d) - 0.3f, h1, Bricks, rng, 0.33f, s == 0 ? 0.3f : 0.55f);
        foreach (float x in new[] { -1f, 1f })
        foreach (float c in new[] { -1f, 1f })
            for (int i = 0; i < 5; i++)
                Box(root, i % 2 == 0 ? 0.36f : 0.24f, h1 / 5 - 0.06f, i % 2 == 0 ? 0.24f : 0.36f, StoneLight,
                    new Vector3(x * (w / 2 - (i % 2 == 0 ? 0.14f : 0.08f)), y + (i + 0.5f) * h1 / 5, z + c * (d / 2 - (i % 2 == 0 ? 0.08f : 0.14f))));
        foreach (int s in new[] { 1, 3 }) Window(Face(root, s, w, d, y, 0, z), 0, 0.95f, 0.5f, 0.6f);
        foreach (float x in new[] { -1.5f, 0f, 1.5f }) Window(Face(root, 2, w, d, y, 0, z), x, 0.95f, 0.5f, 0.6f);
        // Open drying loft: floor, posts, a boarded back, rows of bricks behind the posts.
        Box(root, w + 0.16f, 0.14f, d + 0.16f, WoodDark, new Vector3(0, y + h1 + 0.07f, z));
        for (int i = 0; i < 7; i++)
        foreach (float c in new[] { -1f, 1f })
            Box(root, 0.13f, h2, 0.13f, WoodDark, new Vector3(-w / 2 + 0.07f + i * (w - 0.14f) / 6, loft + h2 / 2, z + c * (d / 2 - 0.07f)));
        Box(root, w - 0.1f, h2, 0.06f, Boards[2], new Vector3(0, loft + h2 / 2, z + 0.62f));
        foreach (float x in new[] { -1.52f, 1.52f })
        {
            Box(root, 1.5f, 0.05f, 0.5f, Wood, new Vector3(x, loft + 0.52f, z - 0.3f));
            foreach (float at in new[] { -0.7f, 0f, 0.7f }) Box(root, 0.06f, 0.5f, 0.4f, WoodDark, new Vector3(x + at, loft + 0.25f, z - 0.3f));
            foreach (float at in new[] { 0.055f, 0.6f }) CraftModels45.BrickStack(root, x - 0.62f, loft + at, z - 0.32f, 6, 2);
        }
        HallRoof(root, 0, w, 0.14f, z - d / 2 - 0.25f, z, z + d / 2 + 0.2f, top - 0.04f, top + 0.95f, 5, 4, 0.5f, 0.06f, Slate[..], Boards[0], WoodDark, rng);
        // Gatehouse in the middle with a stone arch and its own gable.
        const float gz = -0.28f, gd = 0.8f;
        Box(root, 1.22f, top - y, gd, Bricks[1], new Vector3(0, (top + y) / 2, gz + gd / 2));
        var gate = Group(root, new Vector3(0, y, gz));
        StoneWall(gate, 1.0f, top - y, Bricks, rng, 0.33f, 0.5f);
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.18f, top - y, 0.18f, StoneLight, new Vector3(s * 0.57f, (top + y) / 2, gz + 0.03f));
        Door(Group(gate, new Vector3(0, 0, -0.02f)), 0, 0, 0.72f, 1.2f, WoodDark, StoneLight, true);
        Window(gate, 0, 2.15f, 0.46f, 0.6f);
        FrontGable(root, 0, 0.35f, 1.3f, 1.22f, top - 0.02f, 0.72f, 4, 0.34f, Slate[..], Bricks[1], WoodDark, rng);
        // The great stack behind it, standing on the loft floor over the drying ovens.
        Chimney(root, new Vector3(0, loft - 0.05f, z + 0.28f), 0.62f, 3.3f, Bricks, rng);
        foreach (float at in new[] { 4.35f, 4.8f }) Box(root, 0.7f, 0.08f, 0.7f, Iron, new Vector3(0, at, z + 0.28f));
        SteamModels.AddSmoke(root, new Vector3(0, loft + 3.4f, z + 0.28f));
        // Two bottle kilns in front, both burning.
        var right = BrickworksKiln(root, new Vector3(1.56f, 0, -0.68f), 0.86f, 0.42f, 2.75f, 0.3f, 10, true, 0.9f, rng);
        var left = BrickworksKiln(root, new Vector3(-1.56f, 0, -0.68f), 0.86f, 0.42f, 2.75f, 0.3f, 10, true, 0.9f, rng);
        KilnFires(root, right, left);
        KilnLight(root, new Vector3(0, 0.45f, right.At.Z), 5f);
        foreach (float s in new[] { -1f, 1f }) Lantern(root, new Vector3(s * 0.56f, 1.45f, gz - 0.12f), 1.3f);
        CraftModels45.BrickStack(root, 0.6f, y + 0.05f, -1.64f, 2, 5);
        CraftModels45.BrickStack(root, -0.85f, y + 0.05f, -1.64f, 2, 4);
    }

    /// <summary>A round brick kiln on a stone ring with its fire place at the front: a beehive or a bottle whose neck is the chimney. Returns the place of the fire.</summary>
    static (Vector3 At, Vector3 Size) BrickworksKiln(Node3D root, Vector3 k, float R0, float foot, float height, float neck, int sides, bool bottle, float mouth, Random rng)
    {
        Cyl(root, R0 + 0.04f, R0 + 0.08f, foot, Joint, k + new Vector3(0, foot / 2, 0), null, 24);
        for (int i = 0; i < 14; i++)
        {
            float a = Mathf.Tau * i / 14;
            Box(root, R0 * 0.42f, foot * 0.8f, 0.12f, Pick(rng, Masonry), k + new Vector3(Mathf.Sin(a) * (R0 + 0.03f), foot * 0.5f, Mathf.Cos(a) * (R0 + 0.03f)), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        int courses = Mathf.RoundToInt(height / 0.23f);
        float step = height / courses;
        float Radius(float t) => bottle ? Mathf.Lerp(R0, neck, Mathf.SmoothStep(0.26f, 0.86f, t))
            : t < 0.3f ? R0 : Mathf.Max(neck, R0 * Mathf.Sqrt(Mathf.Max(0f, 1f - (t - 0.3f) * (t - 0.3f) / 0.56f)));
        for (int c = 0; c < courses; c++)
        {
            float r = Radius(c / (courses - 1f)), cy = foot + (c + 0.5f) * step;
            Cyl(root, r - 0.05f, r - 0.04f, step + 0.005f, C(0.47f, 0.27f, 0.20f), k + new Vector3(0, cy, 0), null, sides * 2);
            _detail = true;
            for (int i = 0; i < sides; i++)
            {
                float a = Mathf.Tau * (i + c % 2 * 0.5f) / sides;
                Box(root, r * 6.1f / sides, step - 0.025f, 0.14f, Pick(rng, Bricks), k + new Vector3(Mathf.Sin(a) * (r - 0.06f), cy, Mathf.Cos(a) * (r - 0.06f)), new Vector3(0, Mathf.RadToDeg(a), 0));
            }
            _detail = false;
        }
        if (bottle)
        {
            foreach (float at in new[] { 0.12f, 0.25f, 0.9f }) Cyl(root, Radius(at) + 0.05f, Radius(at) + 0.05f, 0.08f, Iron, k + new Vector3(0, foot + at * height, 0), null, 24);
            Cyl(root, neck + 0.1f, neck + 0.02f, 0.14f, StoneDark, k + new Vector3(0, foot + height + 0.05f, 0), null, 12);
            Cyl(root, neck * 0.72f, neck * 0.72f, 0.02f, Dark, k + new Vector3(0, foot + height + 0.13f, 0), null, 12);
        }
        // Fire place with an arch.
        float m = mouth, z = k.Z - R0;
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.24f * m, 0.74f * m, 0.56f, Stone, new Vector3(k.X + s * 0.46f * m, 0.06f + 0.37f * m, z + 0.1f));
        for (int i = 0; i < 7; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 7;
            Box(root, 0.24f * m, 0.24f * m, 0.58f + i % 2 * 0.03f, i == 3 ? StoneLight : Bricks[i % 3], new Vector3(k.X + Mathf.Cos(a) * 0.46f * m, 0.06f + (0.74f + Mathf.Sin(a) * 0.32f) * m, z + 0.1f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        Box(root, 0.7f * m, 0.95f * m, 0.4f, Dark, new Vector3(k.X, 0.06f + 0.49f * m, z + 0.12f));
        return (new Vector3(k.X, 0.08f + 0.31f * m, z - 0.09f), new Vector3(0.62f * m, 0.6f * m, 0.06f));
    }

    static void BrickworksPosts(Node3D root, float[] xs, float[] zs, float y, float top, Random rng)
    {
        foreach (float x in xs)
        foreach (float z in zs)
        {
            float s = x < xs[1] ? 1f : -1f;
            Box(root, 0.15f, top - y, 0.15f, WoodDark, new Vector3(x, (top + y) / 2, z));
            Box(root, 0.27f, 0.16f, 0.27f, StoneLight, new Vector3(x, y + 0.07f, z));
            Beam(root, new Vector3(x + s * 0.04f, top - 0.46f, z), new Vector3(x + s * 0.44f, top, z), 0.08f, Wood);
        }
        foreach (float z in zs) Box(root, xs[1] - xs[0] + 0.3f, 0.15f, 0.17f, WoodDark, new Vector3((xs[0] + xs[1]) / 2, top + 0.02f, z));
    }

    /// <summary>A rack of drying bricks: boards between two uprights.</summary>
    static void BrickworksShelves(Node3D root, float x, float w, float z, float y, float step, int shelves, int bricks)
    {
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.07f, shelves * step + 0.1f, 0.4f, WoodDark, new Vector3(x + s * (w / 2 + 0.03f), y + (shelves * step + 0.1f) / 2, z - 0.1f));
        for (int i = 0; i < shelves; i++)
        {
            Box(root, w, 0.05f, 0.46f, Wood, new Vector3(x, y + 0.3f + i * step, z - 0.1f));
            CraftModels45.BrickStack(root, x - (bricks - 1) * 0.11f - 0.02f, y + 0.375f + i * step, z - 0.1f, bricks, 2);
        }
    }

    // ---------------------------------------------------------------- fires, also for the charcoal kiln

    /// <summary>The glow of all mouths in one mesh: the game looks for one node "Fire" and changes its material.</summary>
    static void KilnFires(Node3D root, params (Vector3 At, Vector3 Size)[] fires)
    {
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        foreach (var (at, size) in fires)
            foreach (var o in new[] { Vector3.Up, Vector3.Down, Vector3.Left, Vector3.Right, Vector3.Forward, Vector3.Back })
            {
                var u = o.Y != 0 ? Vector3.Right : Vector3.Up.Cross(o);
                var w = o.Cross(u);
                Vector3 P(float a, float b) => at + (o + u * a + w * b) * size / 2;
                foreach (var p in new[] { P(-1, -1), P(1, 1), P(1, -1), P(-1, -1), P(-1, 1), P(1, 1) })
                {
                    v.Add(p);
                    n.Add(o);
                }
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        Vector3[] vertices = v.ToArray(), normals = n.ToArray();
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        MeshShapes.Remember(mesh, vertices, normals);
        root.AddChild(new MeshInstance3D { Name = SteamModels.FireName, Mesh = mesh, MaterialOverride = SmeltModels.CoalMat });
    }

    static void KilnLight(Node3D root, Vector3 fire, float range) => root.AddChild(new OmniLight3D
    {
        Name = SmeltModels.LightName, Position = fire + new Vector3(0, 0.4f, -0.45f), LightColor = new Color(1f, 0.55f, 0.2f), OmniRange = range, LightEnergy = 1.5f, Visible = false,
    });
}
