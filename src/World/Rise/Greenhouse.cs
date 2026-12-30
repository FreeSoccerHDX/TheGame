using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: the greenhouse (6x6): a low glass hut of timber among garden beds, a brass glass hall with a raised ridge and a brick boiler
// house, a palm house with a high curved nave, two aisles and a glass lantern. Tubes marked "Glow" shine and the wheel "Spin0"
// turns while somebody works (IndustryModels46.Animate).
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 926.</summary>
    static Func<Look, Node3D> GreenhouseRise => GreenhouseLevels;

    static readonly StandardMaterial3D GreenhouseGlass = new()
    {
        AlbedoColor = new Color(0.72f, 0.92f, 0.94f, 0.26f), Roughness = 0.08f, Metallic = 0.1f,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };
    static readonly StandardMaterial3D GreenhouseTubeOff = C(0.34f, 0.52f, 0.56f), GreenhouseEarth = C(0.55f, 0.45f, 0.30f), GreenhouseWhite = C(0.93f, 0.93f, 0.88f),
        GreenhouseApple = C(0.82f, 0.16f, 0.12f);

    static Node3D GreenhouseLevels(Look k)
    {
        var rng = Start(926);
        var root = new Node3D();
        for (int i = 2; i <= k.Step + 1; i++) root.AddChild(new Node3D { Name = $"Level{i}" }); // the level a test reads (IndustryModels46.LevelShown)
        if (k.Step <= 0) GreenhouseHut(root, rng);
        else if (k.Step == 1) GreenhouseHall(root, rng);
        else GreenhousePalace(root, rng);
        return root;
    }

    // ---------------------------------------------------------------- level 1

    static void GreenhouseHut(Node3D root, Random rng)
    {
        const float half = 1.6f, z0 = -1.5f, z1 = 2.3f, mid = (z0 + z1) / 2, foot = 0.4f;
        Box(root, 5.2f, 0.05f, 5.2f, GreenhouseEarth, new Vector3(0, 0.025f, 0));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.16f, foot, z1 - z0 + 0.16f, Wood, new Vector3(s * half, foot / 2 + 0.02f, mid));
            Box(root, half - 0.5f, foot - 0.01f, 0.16f, Wood, new Vector3(s * (half + 0.5f) / 2, foot / 2 + 0.02f, z0));
        }
        Box(root, half * 2 - 0.1f, foot - 0.01f, 0.16f, Wood, new Vector3(0, foot / 2 + 0.02f, z1));
        GreenhouseShell(root, new Vector2[] { new(-half, foot), new(-half, 1.4f), new(0, 2.5f), new(half, 1.4f), new(half, foot) }, z0, z1, 3, foot, 0.5f, 1.4f, WoodLight, 0.1f);
        GreenhouseDoor(root, 0, z0, 0.5f, 1.4f, 0.03f, WoodLight);
        foreach (float s in new[] { -1f, 1f })
        {
            GreenhouseBed(root, s * 0.98f, mid, 0.95f, z1 - z0 - 0.4f, 0.04f);
            for (int i = 0; i < 3; i++) GreenhouseTree(root, new Vector3(s * 0.98f, 0.3f, z0 + 0.75f + i * 1.15f), 0.35f + 0.08f * ((i + (s > 0 ? 1 : 0)) % 2), 0.32f, i);
        }
        // One warm tube on two ties.
        GreenhouseTube(root, 0, 1.49f, z0 + 0.5f, z1 - 0.5f);
        foreach (float z in new[] { z0 + (z1 - z0) / 3, z0 + (z1 - z0) * 2 / 3 }) Box(root, half * 2, 0.07f, 0.07f, WoodLight, new Vector3(0, 1.4f, z));
        // Garden beds along the sides, a rain barrel, basket and can.
        foreach (float s in new[] { -1f, 1f })
        {
            GreenhouseBed(root, s * 2.2f, 0.75f, 0.62f, 2.9f, 0.04f);
            for (int i = 0; i < 5; i++) Plant(root, new Vector3(s * 2.2f, 0.28f, -0.42f + i * 0.58f), 0.19f, s < 0 ? null : i % 2 == 0 ? Red : Gold, rng);
        }
        Barrel(root, new Vector3(1.95f, 0.05f, -1.35f), 0.3f, 0.75f, Water);
        GreenhouseBasket(root, new Vector3(-1.25f, 0.05f, -2.0f));
        GreenhouseCan(root, new Vector3(1.05f, 0.05f, -2.0f));
    }

    // ---------------------------------------------------------------- level 2

    static void GreenhouseHall(Node3D root, Random rng)
    {
        const float half = 2.0f, cx = 0.75f, z0 = -2.0f, z1 = 2.65f, mid = (z0 + z1) / 2, foot = 0.55f, eaves = 2.15f;
        Box(root, 5.75f, 0.1f, 5.75f, StoneDark, new Vector3(0, 0.05f, 0));
        var hall = Group(root, new Vector3(cx, 0, 0));
        foreach (float s in new[] { -1f, 1f })
        {
            GreenhouseWall(hall, s * half, mid, 0.24f, z1 - z0 + 0.24f, foot, Bricks, rng);
            GreenhouseWall(hall, s * (half + 0.62f) / 2, z0, half - 0.62f - 0.2f, 0.24f, foot, Bricks, rng);
        }
        GreenhouseWall(hall, 0, z1, half * 2 - 0.2f, 0.24f, foot, Bricks, rng);
        // The ridge is raised: warm air leaves through its upright flaps.
        GreenhouseShell(hall, new Vector2[] { new(-half, foot), new(-half, eaves), new(-0.6f, 3.2f), new(-0.6f, 3.65f), new(0, 4.05f), new(0.6f, 3.65f), new(0.6f, 3.2f), new(half, eaves), new(half, foot) },
            z0, z1, 4, foot, 0.62f, 1.85f, Brass, 0.09f);
        GreenhouseDoor(hall, 0, z0, 0.62f, 1.85f, 0.1f, Brass);
        Box(hall, 1.0f, 0.03f, z1 - z0 - 0.3f, StoneLight, new Vector3(0, 0.115f, mid));
        foreach (float s in new[] { -1f, 1f })
        {
            GreenhouseBed(hall, s * 1.2f, mid, 1.2f, z1 - z0 - 0.5f, 0.09f);
            for (int i = 0; i < 4; i++) GreenhouseTree(hall, new Vector3(s * 1.2f, 0.36f, z0 + 0.75f + i * 1.05f), 0.62f + 0.13f * ((i + (s > 0 ? 1 : 0)) % 3), 0.45f, i);
            GreenhouseTube(hall, s * 0.95f, eaves + 0.085f, z0 + 0.4f, z1 - 0.4f);
        }
        for (int i = 1; i < 4; i++) Box(hall, half * 2, 0.07f, 0.07f, Brass, new Vector3(0, eaves, z0 + (z1 - z0) * i / 4));
        GreenhouseFan(hall, new Vector3(0, 2.75f, z0 - 0.1f), 0.36f);
        Lantern(hall, new Vector3(0.62f, 2.05f, z0 - 0.1f), 1.6f);

        // Boiler house of brick with its chimney; a pipe carries the warm water into the hall.
        const float bx = -2.05f, bz = 1.35f, bw = 1.4f, bd = 2.6f, wall = 1.75f;
        Box(root, bw, wall, bd, Bricks[1], new Vector3(bx, 0.08f + wall / 2, bz));
        foreach (int s in new[] { 0, 2, 3 }) StoneWall(Face(root, s, bw, bd, 0.08f, bx, bz), s == 3 ? bd : bw, wall, Bricks, rng, 0.19f, 0.8f);
        Gable(Group(root, new Vector3(bx, 0, bz), 90), bd, bw, 0.08f + wall, 0.7f, 0.12f, 0.12f, 4, 0.26f, 0.05f, CopperTiles, Bricks[0], WoodDark, rng);
        Door(Face(root, 0, bw, bd, 0.1f, bx, bz), 0, 0, 0.62f, 1.25f, Teal[0], WoodDark);
        Window(Face(root, 3, bw, bd, 0, bx, bz), 0, 1.1f, 0.5f, 0.5f);
        Chimney(root, new Vector3(bx - 0.25f, 1.9f, bz + 0.7f), 0.46f, 2.3f, Bricks, rng);
        // Water tank in front of it.
        var tank = new Vector3(-2.1f, 0.1f, -1.35f);
        Cyl(root, 0.58f, 0.58f, 1.5f, Teal[1], tank + new Vector3(0, 0.75f, 0), null, 16);
        foreach (float y in new[] { 0.2f, 0.75f, 1.35f }) Cyl(root, 0.61f, 0.61f, 0.08f, Brass, tank + new Vector3(0, y, 0), null, 16);
        Spire(root, tank + new Vector3(0, 1.5f, 0), 0.64f, 0.06f, 0.4f, 2, 10, CopperTiles);
        Beam(root, tank + new Vector3(0, 0.45f, 0.5f), new Vector3(tank.X, 0.55f, bz - bd / 2 + 0.05f), 0.11f, Copper);
        Beam(root, tank + new Vector3(0.5f, 0.8f, 0.1f), new Vector3(cx - half + 0.05f, 0.9f, tank.Z + 0.1f), 0.11f, Copper);
        GreenhouseBasket(root, new Vector3(-0.65f, 0.1f, -2.48f));
        GreenhouseCan(root, new Vector3(1.95f, 0.1f, -2.48f));
    }

    // ---------------------------------------------------------------- level 3

    static void GreenhousePalace(Node3D root, Random rng)
    {
        const float half = 1.6f, z0 = -2.2f, z1 = 2.7f, mid = (z0 + z1) / 2, outer = 2.72f, a0 = -1.75f, a1 = 2.55f, amid = (a0 + a1) / 2, foot = 0.6f, spring = 3.1f, crown = 4.5f;
        Box(root, 5.9f, 0.12f, 5.9f, StoneLight, new Vector3(0, 0.06f, 0));
        foreach (float s in new[] { -1f, 1f })
        {
            GreenhouseWall(root, s * outer, amid, 0.26f, a1 - a0 + 0.26f, foot, Masonry, rng);
            GreenhouseWall(root, s * (outer + half) / 2, a0, outer - half - 0.2f, 0.26f, foot, Masonry, rng);
            GreenhouseWall(root, s * (outer + half) / 2, a1, outer - half - 0.2f, 0.26f, foot, Masonry, rng);
            GreenhouseWall(root, s * (half + 0.72f) / 2, z0, half - 0.72f, 0.3f, foot, Masonry, rng);
            // Aisles with curved roofs that lean on the nave.
            var aisle = new Vector2[] { new(outer, foot), new(outer, 1.75f), new(2.45f, 2.2f), new(2.05f, 2.5f), new(half, 2.62f) };
            GreenhouseShell(root, s > 0 ? aisle : aisle.Select(p => new Vector2(-p.X, p.Y)).Reverse().ToArray(), a0, a1, 4, foot, 0, 0, GreenhouseWhite, 0.09f);
            GreenhouseBed(root, s * 2.16f, amid, 0.7f, a1 - a0 - 0.4f, 0.11f);
            for (int i = 0; i < 6; i++) Plant(root, new Vector3(s * 2.16f, 0.36f, a0 + 0.55f + i * 0.64f), 0.27f, i % 3 == 0 ? Red : i % 3 == 1 ? Gold : Cream, rng);
            GreenhouseTube(root, s * 2.1f, 2.36f, a0 + 0.1f, a1 - 0.1f);
            // The nave: slender pillars, a bed of high trees on each side.
            GreenhouseBed(root, s * 1.02f, mid, 0.85f, z1 - z0 - 0.6f, 0.11f);
            for (int i = 0; i < 4; i++) GreenhouseTree(root, new Vector3(s * 1.0f, 0.38f, z0 + 0.8f + i * 1.12f), 1.35f + 0.28f * ((i + (s > 0 ? 1 : 0)) % 3), 0.52f, i);
            GreenhouseTube(root, s * 0.85f, spring + 0.09f, z0 + 0.4f, z1 - 0.4f);
        }
        GreenhouseWall(root, 0, z1, half * 2 + 0.2f, 0.26f, foot, Masonry, rng);
        var nave = new List<Vector2> { new(-half, foot), new(-half, spring) };
        for (int i = 1; i < 6; i++) nave.Add(new Vector2(-Mathf.Cos(Mathf.Pi * i / 6) * half, spring + Mathf.Sin(Mathf.Pi * i / 6) * (crown - spring)));
        nave.Add(new Vector2(half, spring));
        nave.Add(new Vector2(half, foot));
        GreenhouseShell(root, nave.ToArray(), z0, z1, 5, foot, 0.72f, 2.1f, GreenhouseWhite, 0.1f);
        for (int i = 1; i < 5; i++) Box(root, half * 2, 0.08f, 0.08f, GreenhouseWhite, new Vector3(0, spring, z0 + (z1 - z0) * i / 5));
        GreenhouseDoor(root, 0, z0, 0.72f, 2.1f, 0.12f, GreenhouseWhite);
        Box(root, 1.1f, 0.03f, z1 - z0 - 0.3f, StoneDark, new Vector3(0, 0.135f, mid));
        // Portal: stone pillars with a copper roof; the wheel of the fan in the arch above.
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.24f, 2.2f, 0.24f, StoneLight, new Vector3(s * 0.95f, 1.2f, -2.72f));
            Box(root, 0.34f, 0.16f, 0.34f, Stone, new Vector3(s * 0.95f, 0.2f, -2.72f));
            Lantern(root, new Vector3(s * 0.95f, 1.6f, -2.9f), 1.6f);
        }
        Box(root, 2.3f, 0.16f, 0.72f, GreenhouseWhite, new Vector3(0, 2.38f, -2.56f));
        Gable(Group(root, new Vector3(0, 0, -2.54f), 90), 0.62f, 2.1f, 2.44f, 0.42f, 0.04f, 0.04f, 3, 0.3f, 0.04f, CopperTiles, GreenhouseWhite, Copper, rng);
        GreenhouseFan(root, new Vector3(0, 3.55f, z0 - 0.1f), 0.42f);
        // Glass lantern on the crown.
        var up = new Vector3(0, crown, mid);
        Frustum(root, 0.78f, 0.86f, 0.3f, GreenhouseWhite, up + new Vector3(0, 0.03f, 0), 8);
        for (int i = 0; i < 8; i++)
        {
            Vector3 P(float r, float y, float t = 0.5f) => up + new Vector3(Mathf.Sin(Mathf.Tau * (i + t) / 8) * r, y, Mathf.Cos(Mathf.Tau * (i + t) / 8) * r);
            Beam(root, P(0.66f, 0.15f), P(0.66f, 0.72f), 0.08f, GreenhouseWhite);
            GreenhousePane(root, P(0.66f, 0.17f), P(0.66f, 0.17f, 1.5f), P(0.66f, 0.72f, 1.5f), P(0.66f, 0.72f));
        }
        Spire(root, up + new Vector3(0, 0.7f, 0), 0.82f, 0.05f, 0.62f, 3, 8, CopperTiles);
        Ball(root, 0.1f, Brass, up + new Vector3(0, 1.36f, 0));
        foreach (float z in new[] { z0, z1 }) Ball(root, 0.12f, Brass, new Vector3(0, crown + 0.14f, z));
        foreach (float s in new[] { -1f, 1f }) // flower tubs beside the way
        {
            Frustum(root, 0.36f, 0.28f, 0.42f, Copper, new Vector3(s * 1.75f, 0.32f, -2.45f), 8);
            Plant(root, new Vector3(s * 1.75f, 0.5f, -2.45f), 0.33f, Red, rng);
        }
        GreenhouseBasket(root, new Vector3(-2.5f, 0.12f, -2.3f));
        GreenhouseCan(root, new Vector3(2.4f, 0.12f, -2.35f));
    }

    // ---------------------------------------------------------------- parts

    /// <summary>
    /// A glass house: the outline <paramref name="p"/> (x rising or upright, from foot to foot) drawn out from z0 to z1, with a rib at every bay, bars along its
    /// corners and closed ends. <paramref name="door"/> = half width of the opening in the front, 0 = none.
    /// </summary>
    static void GreenhouseShell(Node3D parent, Vector2[] p, float z0, float z1, int bays, float foot, float door, float doorTop, Material frame, float t)
    {
        static Vector3 V(Vector2 q, float z) => new(q.X, q.Y, z);
        for (int i = 0; i + 1 < p.Length; i++)
        {
            GreenhousePane(parent, V(p[i], z0), V(p[i], z1), V(p[i + 1], z1), V(p[i + 1], z0));
            for (int b = 0; b <= bays; b++) Beam(parent, V(p[i], Mathf.Lerp(z0, z1, b / (float)bays)), V(p[i + 1], Mathf.Lerp(z0, z1, b / (float)bays)), t, frame, t * 0.96f);
            if (i > 0) Box(parent, t * 1.15f, t * 1.15f, z1 - z0 + t * 1.6f, frame, V(p[i], (z0 + z1) / 2));
        }
        if (p[^1].Y > foot + 0.01f) Box(parent, t * 1.15f, t * 1.15f, z1 - z0 + t * 1.6f, frame, V(p[^1], (z0 + z1) / 2));
        if (p[0].Y > foot + 0.01f) Box(parent, t * 1.15f, t * 1.15f, z1 - z0 + t * 1.6f, frame, V(p[0], (z0 + z1) / 2));

        float Top(float x)
        {
            float y = foot;
            for (int i = 0; i + 1 < p.Length; i++)
            {
                float a = Math.Min(p[i].X, p[i + 1].X), b = Math.Max(p[i].X, p[i + 1].X);
                if (x < a - 0.001f || x > b + 0.001f) continue;
                y = Math.Max(y, b - a < 0.001f ? Math.Max(p[i].Y, p[i + 1].Y) : Mathf.Lerp(p[i].Y, p[i + 1].Y, (x - p[i].X) / (p[i + 1].X - p[i].X)));
            }
            return y;
        }
        foreach (bool front in new[] { true, false })
        {
            float z = front ? z0 : z1, half = front ? door : 0;
            var xs = p.Select(q => q.X).ToList();
            if (half > 0) xs.AddRange(new[] { -half, half });
            xs = xs.OrderBy(x => x).ToList();
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                float a = xs[i], b = xs[i + 1];
                if (b - a < 0.02f) continue;
                float low = half > 0 && Math.Abs((a + b) / 2) < half ? doorTop : foot;
                // Just inside an upright step of the outline the lower height counts.
                float e = 0.002f;
                GreenhousePane(parent, new Vector3(a, low, z), new Vector3(b, low, z), new Vector3(b, Top(b - e), z), new Vector3(a, Top(a + e), z));
                if (i > 0 && Math.Abs(Math.Abs(a) - half) > 0.02f)
                {
                    float from = half > 0 && Math.Abs(a) < half ? doorTop : foot;
                    Box(parent, t * 0.6f, Top(a) - from, t * 0.6f, frame, new Vector3(a, (Top(a) + from) / 2, z));
                }
            }
        }
    }

    static void GreenhousePane(Node3D parent, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var normal = (c - a).Cross(b - a).Normalized();
        Vector3[] vertices = { a, b, c, a, c, d }, normals = { normal, normal, normal, normal, normal, normal };
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        MeshShapes.Remember(mesh, vertices, normals);
        Add(parent, mesh, GreenhouseGlass, Vector3.Zero);
    }

    /// <summary>Door frame and two glass leaves that stand open.</summary>
    static void GreenhouseDoor(Node3D parent, float x, float z, float half, float h, float y, Material frame)
    {
        Box(parent, half * 2 + 0.14f, 0.12f, 0.15f, frame, new Vector3(x, h, z));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(parent, 0.12f, h - y + 0.02f, 0.2f, frame, new Vector3(x + s * half, (h + y) / 2, z));
            var leaf = Group(parent, new Vector3(x + s * (half - 0.02f), y, z - 0.06f), s * 72);
            float w = half - 0.08f, dir = -s;
            GreenhousePane(leaf, new Vector3(0, 0.05f, -0.03f), new Vector3(dir * w, 0.05f, -0.03f), new Vector3(dir * w, h - y - 0.1f, -0.03f), new Vector3(0, h - y - 0.1f, -0.03f));
            foreach (float q in new[] { 0.02f, w }) Box(leaf, 0.06f, h - y - 0.1f, 0.05f, frame, new Vector3(dir * q, (h - y) / 2, -0.03f));
            foreach (float q in new[] { 0.06f, (h - y) * 0.45f, h - y - 0.08f }) Box(leaf, w, 0.06f, 0.045f, frame, new Vector3(dir * w / 2, q, -0.03f));
        }
    }

    static void GreenhouseWall(Node3D parent, float x, float z, float w, float d, float top, StandardMaterial3D[] tones, Random rng)
    {
        const float y = 0.08f;
        Box(parent, w, top - y, d, tones[0], new Vector3(x, (top + y) / 2, z));
        for (int s = 0; s < 4; s++)
            if ((s % 2 == 0 ? w : d) > 0.4f) StoneWall(Face(parent, s, w, d, y, x, z), s % 2 == 0 ? w : d, top - y - 0.02f, tones, rng, 0.23f, 0.8f);
        Box(parent, w + 0.08f, 0.07f, d + 0.08f, StoneLight, new Vector3(x, top, z));
    }

    static void GreenhouseBed(Node3D parent, float x, float z, float w, float d, float y)
    {
        Box(parent, w, 0.24f, d, Wood, new Vector3(x, y + 0.12f, z));
        Box(parent, w - 0.12f, 0.05f, d - 0.12f, Soil, new Vector3(x, y + 0.24f, z));
    }

    static void GreenhouseTree(Node3D parent, Vector3 foot, float stem, float r, int i)
    {
        Cyl(parent, r * 0.12f, r * 0.17f, stem + r * 0.3f, WoodDark, foot + new Vector3(0, (stem + r * 0.3f) / 2 - 0.03f, 0), null, 6);
        var crown = foot + new Vector3(0, stem + r * 0.7f, 0);
        Ball(parent, r, i % 2 == 0 ? Leaf : LeafLight, crown, new Vector3(1, 0.9f, 1), 9);
        for (int k = 0; k < 5; k++)
        {
            float a = k * 1.257f + i * 0.6f + 0.4f, h = 0.1f + 0.35f * (k % 2);
            Ball(parent, r * 0.2f, GreenhouseApple, crown + new Vector3(Mathf.Cos(a) * r * 0.9f, h * r, Mathf.Sin(a) * r * 0.9f), null, 6);
        }
    }

    /// <summary>A warm tube that glows while somebody works.</summary>
    static void GreenhouseTube(Node3D parent, float x, float y, float z0, float z1) =>
        Cyl(parent, 0.065f, 0.065f, z1 - z0, GreenhouseTubeOff, new Vector3(x, y, (z0 + z1) / 2), new Vector3(90, 0, 0), 8).SetMeta("Glow", "coil");

    /// <summary>The fan in the front gable; turns while somebody works.</summary>
    static void GreenhouseFan(Node3D parent, Vector3 at, float r)
    {
        Ring(parent, r, r * 1.2f, Brass, at, new Vector3(90, 0, 0), 20);
        Box(parent, r * 2.1f, 0.05f, 0.05f, Iron, at + new Vector3(0, 0, 0.05f));
        var fan = Group(parent.GetParentOrNull<Node3D>() ?? parent, at + (parent.GetParentOrNull<Node3D>() != null ? parent.Position : Vector3.Zero)); // a child of the model itself: Animate looks there
        fan.Name = "Spin0";
        fan.SetMeta("speed", 1.4f);
        Cyl(fan, r * 0.2f, r * 0.2f, 0.12f, Iron, Vector3.Zero, new Vector3(90, 0, 0), 8);
        for (int i = 0; i < 5; i++)
        {
            float a = Mathf.Tau * i / 5;
            Box(fan, r * 0.8f, r * 0.34f, 0.03f, Copper, new Vector3(Mathf.Cos(a) * r * 0.52f, Mathf.Sin(a) * r * 0.52f, 0), new Vector3(0, 0, 72 * i));
        }
    }

    static void GreenhouseBasket(Node3D parent, Vector3 foot)
    {
        Cyl(parent, 0.3f, 0.23f, 0.34f, WoodDark, foot + new Vector3(0, 0.17f, 0), null, 10);
        for (int k = 0; k < 6; k++) Ball(parent, 0.1f, GreenhouseApple, foot + new Vector3(k == 5 ? 0 : Mathf.Cos(k * 1.26f) * 0.16f, k == 5 ? 0.44f : 0.36f, k == 5 ? 0 : Mathf.Sin(k * 1.26f) * 0.16f), null, 7);
    }

    static void GreenhouseCan(Node3D parent, Vector3 foot)
    {
        Cyl(parent, 0.13f, 0.17f, 0.3f, Copper, foot + new Vector3(0, 0.15f, 0), null, 10);
        Cyl(parent, 0.025f, 0.035f, 0.42f, Copper, foot + new Vector3(0.2f, 0.26f, 0), new Vector3(0, 0, -52), 6);
    }
}
