using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// The plants of savanna, jungle, desert and snow land (near meshes, sizes: <see cref="TreeKinds"/>). Like the other trees:
/// surface 0 = wood, surface 1 = leaves with the canopy shader; one mesh per kind, drawn as a multimesh per tile.
/// </summary>
public static partial class Decorations
{
    /// <summary>Leaf colours of the plants (albedo of surface 1 and of the far meshes).</summary>
    public static Color CrownColor(TreeKind kind) => kind switch
    {
        TreeKind.Conifer or TreeKind.SnowConifer => new Color(0.16f, 0.34f, 0.19f),
        TreeKind.Umbrella => new Color(0.45f, 0.50f, 0.17f),
        TreeKind.Jungle => new Color(0.17f, 0.39f, 0.13f),
        TreeKind.Palm => new Color(0.36f, 0.56f, 0.16f),
        TreeKind.JungleBush => new Color(0.24f, 0.50f, 0.15f),
        TreeKind.Fern => new Color(0.40f, 0.62f, 0.20f),
        TreeKind.Cactus => new Color(0.27f, 0.47f, 0.25f),
        TreeKind.DryShrub => new Color(0.62f, 0.52f, 0.27f),
        _ => new Color(0.30f, 0.47f, 0.19f),
    };

    /// <summary>Colour of falling leaves (felling effects).</summary>
    public static Color LeafColor(TreeKind kind) => CrownColor(kind).Lightened(0.14f);

    /// <summary>Crown that keeps its colour all year (no autumn, no winter snow).</summary>
    static Material YearRoundCrown(Color color)
    {
        var m = CrownMat(color);
        if (m is ShaderMaterial sm) sm.SetShaderParameter("seasonal", 0f);
        return m;
    }

    static Material YearRoundCrown(TreeKind kind) => YearRoundCrown(CrownColor(kind));

    static Mesh BuildBiomePlant(TreeKind kind) => kind switch
    {
        TreeKind.Umbrella => BuildUmbrella(),
        TreeKind.Jungle => BuildJungleTree(),
        TreeKind.Palm => BuildPalm(),
        TreeKind.JungleBush => BuildJungleBush(),
        TreeKind.Fern => BuildFern(),
        TreeKind.Cactus => BuildCactus(),
        TreeKind.DryShrub => BuildDryShrub(),
        _ => BuildSnowConifer(),
    };

    /// <summary>A conifer whose storeys carry thick caps of snow; the dark green shows on the rims (vertex colours on a white material).</summary>
    static Mesh BuildSnowConifer()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        Limb(st, new Vector3(0, 0, 0), new Vector3(0, 2.4f, 0), 0.26f, 0.16f);
        End(st, mesh, Mat(new Color(0.33f, 0.24f, 0.17f)));
        st = Begin();
        var snow = new Color(0.93f, 0.96f, 1f);
        var green = new Color(0.17f, 0.35f, 0.24f).SrgbToLinear();
        float y = 1.6f;
        int storey = 0;
        foreach (var (radius, height) in new[] { (2.25f, 3.1f), (1.8f, 2.8f), (1.3f, 2.5f) })
        {
            const int n = 7;
            var top = new Vector3(0, y + height, 0);
            for (int i = 0; i < n; i++)
            {
                Vector3 Rim(int k, float share, float lift)
                {
                    float a = (k % n + storey * 0.5f) * Mathf.Tau / n, r = radius * share * (k % 2 == 0 ? 1f : 0.88f);
                    return new Vector3(Mathf.Cos(a) * r, y + height * (1 - share) + lift, Mathf.Sin(a) * r);
                }
                Vector3 a0 = Rim(i, 1f, 0), b0 = Rim(i + 1, 1f, 0), a1 = Rim(i, 0.66f + i % 3 * 0.08f, 0.05f), b1 = Rim(i + 1, 0.66f + (i + 1) % n % 3 * 0.08f, 0.05f);
                var outward = (a0 + b0) * 0.5f - new Vector3(0, y, 0) + Vector3.Up;
                Tri(st, a0, b0, b1, outward, green);
                Tri(st, a0, b1, a1, outward, green);
                Tri(st, a1, b1, top, outward, snow);
                Tri(st, a0, b0, new Vector3(0, y + 0.25f, 0), Vector3.Down, green * 0.7f);
            }
            y += height * 0.55f;
            storey++;
        }
        End(st, mesh, YearRoundCrown(Colors.White));
        return mesh;
    }

    // ---------------------------------------------------------------- building blocks

    static SurfaceTool Begin()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        return st;
    }

    static void End(SurfaceTool st, ArrayMesh mesh, Material material)
    {
        st.Commit(mesh);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
    }

    /// <summary>Tapered round limb from a to b.</summary>
    static void Limb(SurfaceTool st, Vector3 a, Vector3 b, float ra, float rb, int sides = 6)
    {
        var dir = b - a;
        float len = dir.Length();
        var y = dir / len;
        var x = (Mathf.Abs(y.Y) > 0.98f ? Vector3.Right : Vector3.Up).Cross(y).Normalized();
        var basis = new Basis(x, y, x.Cross(y));
        st.AppendFrom(new CylinderMesh { BottomRadius = ra, TopRadius = rb, Height = len, RadialSegments = sides, Rings = 1 }, 0, new Transform3D(basis, (a + b) * 0.5f));
    }

    static void Puff(SurfaceTool st, float x, float y, float z, float radius, float height, int sides = 9, int rings = 4) =>
        st.AppendFrom(new SphereMesh { Radius = radius, Height = height, RadialSegments = sides, Rings = rings }, 0, At(x, y, z));

    /// <summary><see cref="Puff"/> with vertex colours, for surfaces that also hold <see cref="Frond"/>s.</summary>
    static void LeafPuff(SurfaceTool st, float x, float y, float z, float radius, float height, int sides = 8, int rings = 4)
    {
        var arrays = new SphereMesh { Radius = radius, Height = height, RadialSegments = sides, Rings = rings }.GetMeshArrays();
        var v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var n = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        foreach (int i in arrays[(int)Mesh.ArrayType.Index].AsInt32Array())
        {
            st.SetNormal(n[i]);
            st.SetColor(Colors.White);
            st.AddVertex(v[i] + new Vector3(x, y, z));
        }
    }

    /// <summary>
    /// A long leaf from <paramref name="root"/> along the direction <paramref name="angle"/>: it rises by
    /// <paramref name="rise"/> and bends down to <paramref name="drop"/>, folded along its middle rib, seen from both sides.
    /// </summary>
    static void Frond(SurfaceTool st, Vector3 root, float angle, float length, float width, float rise, float drop, int parts)
    {
        var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        var side = new Vector3(-dir.Z, 0f, dir.X);
        Vector3 Rib(float t) => root + dir * (length * (t - 0.12f * t * t)) + new Vector3(0f, rise * Mathf.Sin(t * Mathf.Pi * 0.6f) - (rise * 0.95f + drop) * t * t * t, 0f);
        float Half(float t) => width * Mathf.Sin(Mathf.Pi * Mathf.Min(1f, 0.16f + t * 0.84f));
        for (int i = 0; i < parts; i++)
        {
            float t0 = i / (float)parts, t1 = (i + 1) / (float)parts;
            Vector3 a = Rib(t0), b = Rib(t1);
            float w0 = Half(t0), w1 = Half(t1);
            for (int s = -1; s <= 1; s += 2)
            {
                var ea = a + side * (w0 * s) + new Vector3(0f, -w0 * 0.45f, 0f);
                var eb = b + side * (w1 * s) + new Vector3(0f, -w1 * 0.45f, 0f);
                var shade = new Color(0.86f, 0.86f, 0.86f);
                foreach (var up in new[] { Vector3.Up, Vector3.Down })
                {
                    var col = up.Y > 0 ? (s > 0 ? Colors.White : shade) : new Color(0.6f, 0.6f, 0.6f);
                    Tri(st, a, b, eb, up, col);
                    if (w0 > 0.001f) Tri(st, a, eb, ea, up, col);
                }
            }
        }
    }

    // ---------------------------------------------------------------- savanna

    /// <summary>Umbrella tree: a leaning trunk that forks low and carries wide, flat crowns in two storeys.</summary>
    static Mesh BuildUmbrella()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        var fork = new Vector3(0.18f, 2.0f, 0.06f);
        Limb(st, new Vector3(0, -0.3f, 0), fork, 0.30f, 0.21f, 7);
        Limb(st, fork, new Vector3(1.35f, 4.35f, 0.35f), 0.17f, 0.08f);
        Limb(st, fork, new Vector3(-1.15f, 4.65f, -0.55f), 0.17f, 0.08f);
        Limb(st, fork, new Vector3(0.1f, 4.9f, 1.1f), 0.13f, 0.06f, 5);
        End(st, mesh, Mat(new Color(0.40f, 0.31f, 0.22f)));

        st = Begin();
        Puff(st, 0.0f, 5.05f, 0.1f, 2.35f, 1.05f, 11);
        Puff(st, 1.65f, 4.55f, 0.45f, 1.65f, 0.80f);
        Puff(st, -1.45f, 4.80f, -0.75f, 1.70f, 0.80f);
        Puff(st, 0.1f, 4.85f, 1.75f, 1.30f, 0.65f, 8);
        End(st, mesh, YearRoundCrown(TreeKind.Umbrella));
        return mesh;
    }

    // ---------------------------------------------------------------- jungle

    /// <summary>Giant of the jungle: buttress roots, a tall bare trunk, a broad crown in storeys and hanging lianas.</summary>
    static Mesh BuildJungleTree()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        Limb(st, new Vector3(0, -0.3f, 0), new Vector3(0.1f, 6.4f, 0.05f), 0.34f, 0.20f, 7);
        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.Tau / 5 + 0.3f;
            Limb(st, new Vector3(Mathf.Cos(a) * 0.72f, -0.25f, Mathf.Sin(a) * 0.72f), new Vector3(Mathf.Cos(a) * 0.12f, 1.35f, Mathf.Sin(a) * 0.12f), 0.16f, 0.07f, 4);
        }
        Limb(st, new Vector3(0.06f, 4.3f, 0), new Vector3(1.35f, 5.6f, 0.5f), 0.12f, 0.06f, 5);
        Limb(st, new Vector3(0.06f, 4.7f, 0), new Vector3(-1.3f, 6.0f, -0.5f), 0.12f, 0.06f, 5);
        foreach (var (x, z, y, l) in new[] { (1.75f, 0.1f, 5.3f, 2.5f), (-1.5f, 0.75f, 5.4f, 1.9f), (0.45f, -1.65f, 5.6f, 2.9f) })
            Limb(st, new Vector3(x, y, z), new Vector3(x + 0.12f, y - l, z + 0.05f), 0.035f, 0.025f, 3);
        End(st, mesh, Mat(new Color(0.42f, 0.35f, 0.27f)));

        st = Begin();
        Puff(st, 0.1f, 7.15f, 0.05f, 2.05f, 2.3f, 10, 5);
        Puff(st, 1.45f, 6.05f, 0.55f, 1.55f, 1.6f);
        Puff(st, -1.35f, 6.30f, -0.60f, 1.60f, 1.7f);
        Puff(st, 0.35f, 5.95f, -1.45f, 1.35f, 1.4f, 8);
        Puff(st, -0.55f, 5.85f, 1.45f, 1.35f, 1.4f, 8);
        End(st, mesh, YearRoundCrown(TreeKind.Jungle));
        return mesh;
    }

    /// <summary>Palm: a slender, curved trunk and a rosette of arching fronds.</summary>
    static Mesh BuildPalm()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        var points = new[] { new Vector3(0, -0.3f, 0), new Vector3(0.12f, 1.9f, 0), new Vector3(0.42f, 3.9f, 0.05f), new Vector3(0.95f, 5.7f, 0.1f) };
        var radii = new[] { 0.25f, 0.18f, 0.15f, 0.12f };
        for (int i = 0; i + 1 < points.Length; i++) Limb(st, points[i], points[i + 1], radii[i], radii[i + 1], 6);
        Puff(st, 0.95f, 5.62f, 0.1f, 0.26f, 0.42f, 6, 3); // heart with the nuts
        End(st, mesh, Mat(new Color(0.50f, 0.40f, 0.28f)));

        st = Begin();
        var top = points[^1] + new Vector3(0, 0.08f, 0);
        for (int i = 0; i < 9; i++)
        {
            float a = i * Mathf.Tau / 9 + (i % 2) * 0.12f;
            bool low = i % 3 == 0;
            Frond(st, top, a, low ? 2.1f : 2.45f, 0.40f, low ? 0.25f : 0.85f, low ? 1.25f : 0.75f, 5);
        }
        End(st, mesh, YearRoundCrown(TreeKind.Palm));
        return mesh;
    }

    /// <summary>Jungle bush: dense, round foliage with a few broad upright leaves.</summary>
    static Mesh BuildJungleBush()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.Tau / 4 + 0.5f;
            Limb(st, new Vector3(0, -0.2f, 0), new Vector3(Mathf.Cos(a) * 0.5f, 0.6f, Mathf.Sin(a) * 0.5f), 0.07f, 0.04f, 4);
        }
        End(st, mesh, Mat(new Color(0.36f, 0.28f, 0.18f)));
        st = Begin();
        LeafPuff(st, 0.05f, 0.80f, 0.0f, 0.85f, 1.25f, 8);
        LeafPuff(st, 0.62f, 0.52f, 0.28f, 0.62f, 0.85f, 7, 3);
        LeafPuff(st, -0.55f, 0.56f, 0.38f, 0.60f, 0.85f, 7, 3);
        LeafPuff(st, -0.12f, 0.50f, -0.66f, 0.62f, 0.80f, 7, 3);
        for (int i = 0; i < 6; i++)
            Frond(st, new Vector3(0, 0.75f, 0), i * Mathf.Tau / 6 + 0.35f, 1.25f, 0.24f, 0.95f, 0.15f, 3);
        End(st, mesh, YearRoundCrown(TreeKind.JungleBush));
        return mesh;
    }

    /// <summary>Giant fern: a rosette of light green, arching leaves.</summary>
    static Mesh BuildFern()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        Limb(st, new Vector3(0, -0.2f, 0), new Vector3(0, 0.35f, 0), 0.16f, 0.10f, 5);
        End(st, mesh, Mat(new Color(0.30f, 0.23f, 0.15f)));
        st = Begin();
        for (int i = 0; i < 11; i++)
        {
            bool inner = i % 3 == 2;
            Frond(st, new Vector3(0, 0.28f, 0), i * Mathf.Tau / 11, inner ? 0.85f : 1.35f, 0.17f, inner ? 1.15f : 0.75f, inner ? 0.0f : 0.25f, 4);
        }
        End(st, mesh, YearRoundCrown(TreeKind.Fern));
        return mesh;
    }

    // ---------------------------------------------------------------- desert

    /// <summary>Cactus: a thick column with two raised arms and blossoms on the tips.</summary>
    static Mesh BuildCactus()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        void Stem(Vector3 a, Vector3 b, float r, int sides)
        {
            Limb(st, a, b, r, r * 0.92f, sides);
            st.AppendFrom(new SphereMesh { Radius = r * 0.92f, Height = r * 1.7f, RadialSegments = sides, Rings = 3 }, 0, At(b.X, b.Y, b.Z));
        }
        Stem(new Vector3(0, -0.3f, 0), new Vector3(0, 2.55f, 0), 0.30f, 8);
        Stem(new Vector3(0.1f, 1.05f, 0), new Vector3(0.72f, 1.18f, 0.06f), 0.17f, 6);
        Stem(new Vector3(0.72f, 1.12f, 0.06f), new Vector3(0.76f, 2.05f, 0.06f), 0.18f, 6);
        Stem(new Vector3(-0.1f, 1.45f, 0), new Vector3(-0.64f, 1.55f, -0.08f), 0.15f, 6);
        Stem(new Vector3(-0.64f, 1.50f, -0.08f), new Vector3(-0.67f, 2.15f, -0.08f), 0.16f, 6);
        End(st, mesh, Mat(CrownColor(TreeKind.Cactus)));
        st = Begin();
        Puff(st, 0.0f, 2.83f, 0.0f, 0.13f, 0.14f, 6, 2);
        Puff(st, 0.17f, 2.74f, 0.1f, 0.10f, 0.12f, 6, 2);
        Puff(st, 0.76f, 2.22f, 0.06f, 0.10f, 0.12f, 6, 2);
        Puff(st, -0.67f, 2.30f, -0.08f, 0.09f, 0.11f, 6, 2);
        End(st, mesh, Mat(new Color(0.92f, 0.38f, 0.46f)));
        return mesh;
    }

    /// <summary>Dry shrub: bare, spreading twigs with a little faded foliage.</summary>
    static Mesh BuildDryShrub()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        var tips = new Vector3[8];
        for (int i = 0; i < tips.Length; i++)
        {
            ulong h = SplitMix64.Hash(91, i, 0, 3);
            float a = i * Mathf.Tau / tips.Length + (float)SplitMix64.Unit(h, 0) * 0.4f;
            float r = 0.40f + (float)SplitMix64.Unit(h, 1) * 0.35f, y = 0.55f + (float)SplitMix64.Unit(h, 2) * 0.45f;
            tips[i] = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
            var mid = new Vector3(tips[i].X * 0.45f, y * 0.55f, tips[i].Z * 0.45f);
            Limb(st, new Vector3(0, -0.1f, 0), mid, 0.055f, 0.035f, 4);
            Limb(st, mid, tips[i], 0.035f, 0.012f, 3);
            Limb(st, mid, new Vector3(tips[i].Z * 0.5f + mid.X * 0.8f, y * 0.95f, -tips[i].X * 0.5f + mid.Z * 0.8f), 0.028f, 0.01f, 3);
        }
        End(st, mesh, Mat(new Color(0.48f, 0.37f, 0.24f)));
        st = Begin();
        for (int i = 0; i < tips.Length; i++)
            Puff(st, tips[i].X * 0.92f, tips[i].Y * 0.98f, tips[i].Z * 0.92f, 0.17f + (i % 3) * 0.04f, 0.2f, 5, 2);
        End(st, mesh, YearRoundCrown(TreeKind.DryShrub));
        return mesh;
    }
}
