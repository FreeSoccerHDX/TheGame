using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>Quadtree tile address. Level 0 = one 32×32 chunk; each level doubles the edge length.</summary>
public readonly record struct TileKey(int Level, int X, int Z)
{
    public const int Quads = 32;
    public int Size => Quads << Level;
    public int Step => 1 << Level;
    public long WorldX => (long)X * Size;
    public long WorldZ => (long)Z * Size;

    /// <summary>Quadtree tiles either nest or are disjoint.</summary>
    public bool Overlaps(TileKey o)
    {
        if (Level >= o.Level)
        {
            int s = Level - o.Level;
            return (o.X >> s) == X && (o.Z >> s) == Z;
        }
        int t = o.Level - Level;
        return (X >> t) == o.X && (Z >> t) == o.Z;
    }

    public override string ToString() => $"L{Level}({X},{Z})";
}

/// <summary>Mesh and decoration data of one tile, built on a worker thread.</summary>
public sealed class TileData
{
    public TileKey Key;
    public Vector3[] Vertices;
    public Vector3[] Normals;
    public Color[] Weights0;
    public Vector2[] Weights1;
    public Vector2[] Weights2;
    public int[] Indices;
    public float MinHeight, MaxHeight;
    public readonly List<Transform3D>[] Decor = { new(), new(), new() };
    public readonly List<Color>[] DecorColors = { new(), new(), new() };
    /// <summary>Resource node of every instance, parallel to <see cref="Decor"/> (each list sorted by GZ, then GX).</summary>
    public readonly List<ResourceId>[] DecorIds = { new(), new(), new() };
    /// <summary>Placement of every tree instance, parallel to Decor[ConiferKind] and Decor[BroadleafKind] (index = kind).</summary>
    public readonly List<TreeSpot>[] TreeSpots = { new(), new() };
    /// <summary>Placement of every rock instance, parallel to Decor[RockKind].</summary>
    public readonly List<RockSpot> RockSpots = new();
    public string Error;
}

/// <summary>
/// Builds tile meshes: 33×33 vertices at any level (step 1, 2, 4 … m), plus skirts that hide
/// cracks between neighbouring levels. Thread-safe: only reads the generator.
/// </summary>
public static class TileBuilder
{
    /// <summary>Trees appear on tiles up to 128 m (level 2), rocks up to 64 m (level 1), stumps of felled trees up to level 1.</summary>
    public const int TreeMaxLevel = 2, RockMaxLevel = 1, StumpMaxLevel = 1;
    /// <summary>Decoration kinds (<see cref="Decorations.Get"/>). Stumps are not part of <see cref="TileData.Decor"/>: they appear where trees were felled.</summary>
    public const int ConiferKind = 0, BroadleafKind = 1, RockKind = 2, StumpKind = 3;
    /// <summary>0.35: vertices between two climate samples of a tile (32 / 4 + 1 = 9 × 9 samples).</summary>
    const int ClimateGrid = 4;

    public static TileData Build(WorldGenerator gen, TileKey key)
    {
        const int n = TileKey.Quads;
        int step = key.Step;
        long x0 = key.WorldX, z0 = key.WorldZ;
        int g = n + 3; // height grid with one sample border on every side
        var hs = new float[g * g];
        for (int j = 0; j < g; j++)
        for (int i = 0; i < g; i++)
            hs[j * g + i] = gen.Height(x0 + (i - 1) * step, z0 + (j - 1) * step);

        int v = n + 1;
        int gridCount = v * v;
        int total = gridCount + 4 * v;
        var data = new TileData
        {
            Key = key,
            Vertices = new Vector3[total],
            Normals = new Vector3[total],
            Weights0 = new Color[total],
            Weights1 = new Vector2[total],
            Weights2 = new Vector2[total],
            MinHeight = float.MaxValue,
            MaxHeight = float.MinValue,
        };
        Span<float> w = stackalloc float[WorldGenerator.MaterialCount];
        // 0.35: the climate fields vary over kilometres: sampled every ClimateGrid vertices and interpolated
        // (saves about a fifth of the terrain time; only the vertex colours use it, decorations ask the generator).
        const int cg = n / ClimateGrid + 1;
        Span<double> ct = stackalloc double[cg * cg], cm = stackalloc double[cg * cg];
        for (int j = 0; j < cg; j++)
        for (int i = 0; i < cg; i++)
            gen.ClimateRaw(x0 + i * ClimateGrid * step, z0 + j * ClimateGrid * step, out ct[j * cg + i], out cm[j * cg + i]);

        for (int j = 0; j < v; j++)
        for (int i = 0; i < v; i++)
        {
            float h = hs[(j + 1) * g + i + 1];
            float hl = hs[(j + 1) * g + i], hr = hs[(j + 1) * g + i + 2];
            float hd = hs[j * g + i + 1], hu = hs[(j + 2) * g + i + 1];
            var normal = new Vector3(hl - hr, 2f * step, hd - hu).Normalized();
            double wx = x0 + i * step, wz = z0 + j * step;
            int ci = Math.Min(i / ClimateGrid, cg - 2), cj = Math.Min(j / ClimateGrid, cg - 2);
            double fi = (i - ci * ClimateGrid) / (double)ClimateGrid, fj = (j - cj * ClimateGrid) / (double)ClimateGrid;
            int c00 = cj * cg + ci;
            double rt = (ct[c00] * (1 - fi) + ct[c00 + 1] * fi) * (1 - fj) + (ct[c00 + cg] * (1 - fi) + ct[c00 + cg + 1] * fi) * fj;
            double rm = (cm[c00] * (1 - fi) + cm[c00 + 1] * fi) * (1 - fj) + (cm[c00 + cg] * (1 - fi) + cm[c00 + cg + 1] * fi) * fj;
            WorldGenerator.ClimateAt(rt, rm, h, out float t, out float m);
            gen.Materials(wx, wz, h, 1f - normal.Y, t, m, w);
            int idx = j * v + i;
            data.Vertices[idx] = new Vector3(i * step, h, j * step);
            data.Normals[idx] = normal;
            data.Weights0[idx] = new Color(w[0], w[1], w[2], w[3]);
            data.Weights1[idx] = new Vector2(w[4], w[5]);
            data.Weights2[idx] = new Vector2(w[6], w[7]);
            data.MinHeight = Math.Min(data.MinHeight, h);
            data.MaxHeight = Math.Max(data.MaxHeight, h);
        }

        var indices = new List<int>(n * n * 6 + 4 * n * 6);
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int a = j * v + i, b = a + 1, c = a + v, d = c + 1;
            // Godot treats clockwise triangles as front faces; seen from above this order is clockwise.
            indices.Add(a); indices.Add(b); indices.Add(c);
            indices.Add(b); indices.Add(d); indices.Add(c);
        }

        // Skirts: a vertical strip hanging below each edge.
        float skirt = 2f + step * 4f;
        int next = gridCount;
        AddSkirt(data, indices, ref next, v, skirt, i => i, new Vector3(0, 0, -1));                 // north (z = 0)
        AddSkirt(data, indices, ref next, v, skirt, i => (v - 1) * v + i, new Vector3(0, 0, 1));    // south
        AddSkirt(data, indices, ref next, v, skirt, i => i * v, new Vector3(-1, 0, 0));             // west (x = 0)
        AddSkirt(data, indices, ref next, v, skirt, i => i * v + v - 1, new Vector3(1, 0, 0));      // east
        data.Indices = indices.ToArray();

        if (key.Level <= TreeMaxLevel) PlaceDecor(gen, key, data);
        return data;
    }

    static void AddSkirt(TileData d, List<int> idx, ref int next, int v, float depth, Func<int, int> edge, Vector3 outward)
    {
        int start = next;
        for (int i = 0; i < v; i++)
        {
            int top = edge(i);
            d.Vertices[next] = d.Vertices[top] - new Vector3(0, depth, 0);
            d.Normals[next] = d.Normals[top];
            d.Weights0[next] = d.Weights0[top];
            d.Weights1[next] = d.Weights1[top];
            d.Weights2[next] = d.Weights2[top];
            next++;
        }
        for (int i = 0; i < v - 1; i++)
        {
            int ta = edge(i), tb = edge(i + 1), ba = start + i, bb = start + i + 1;
            Tri(d.Vertices, idx, ta, tb, ba, outward);
            Tri(d.Vertices, idx, tb, bb, ba, outward);
        }
    }

    /// <summary>Adds a triangle facing <paramref name="outward"/> (clockwise when seen from that side).</summary>
    static void Tri(Vector3[] p, List<int> idx, int a, int b, int c, Vector3 outward)
    {
        var cross = (p[b] - p[a]).Cross(p[c] - p[a]);
        if (cross.Dot(outward) > 0) (b, c) = (c, b);
        idx.Add(a); idx.Add(b); idx.Add(c);
    }

    /// <summary>
    /// Trees on a global 4 m grid, rocks on an 8 m grid. Placement depends only on world
    /// position and seed, so a tile at level 0 and its parent at level 1 show the same objects.
    /// </summary>
    static void PlaceDecor(WorldGenerator gen, TileKey key, TileData data)
    {
        Span<float> w = stackalloc float[WorldGenerator.MaterialCount];
        long x0 = key.WorldX, z0 = key.WorldZ;
        int size = key.Size;

        for (long gz = z0 / DecorRules.TreeGrid; gz < (z0 + size) / DecorRules.TreeGrid; gz++)
        for (long gx = x0 / DecorRules.TreeGrid; gx < (x0 + size) / DecorRules.TreeGrid; gx++)
        {
            if (!DecorRules.TryTree(gen, gx, gz, w, out var tree)) continue;
            int kind = tree.Conifer ? ConiferKind : BroadleafKind;
            data.Decor[kind].Add(TreeTransform(tree, new Vector3((float)(tree.X - x0), tree.Ground, (float)(tree.Z - z0))));
            data.DecorColors[kind].Add(tree.Tint);
            data.DecorIds[kind].Add(new ResourceId(ResourceKind.Tree, gx, gz));
            data.TreeSpots[kind].Add(tree);
        }

        if (key.Level > RockMaxLevel) return;
        for (long gz = z0 / DecorRules.RockGrid; gz < (z0 + size) / DecorRules.RockGrid; gz++)
        for (long gx = x0 / DecorRules.RockGrid; gx < (x0 + size) / DecorRules.RockGrid; gx++)
        {
            if (!DecorRules.TryRock(gen, gx, gz, w, out var rock)) continue;
            data.Decor[RockKind].Add(RockTransform(rock, new Vector3((float)(rock.X - x0), rock.Ground, (float)(rock.Z - z0))));
            data.DecorColors[RockKind].Add(RockColor(rock));
            data.DecorIds[RockKind].Add(new ResourceId(ResourceKind.Rock, gx, gz));
            data.RockSpots.Add(rock);
        }
    }

    /// <summary>Transform of a tree mesh whose trunk stands at <paramref name="ground"/> (local coordinates).</summary>
    public static Transform3D TreeTransform(in TreeSpot tree, Vector3 ground)
    {
        var basis = new Basis(Vector3.Up, tree.Angle).Scaled(new Vector3(tree.Scale, tree.Scale * tree.Stretch, tree.Scale));
        return new Transform3D(basis, ground + new Vector3(0f, -0.25f, 0f));
    }

    /// <summary>Transform of a rock mesh centred at <paramref name="ground"/>; <paramref name="size"/> shrinks a partly mined rock (1 = full).</summary>
    public static Transform3D RockTransform(in RockSpot rock, Vector3 ground, float size = 1f)
    {
        float s = rock.Scale * size;
        var basis = Basis.FromEuler(rock.Euler).Scaled(new Vector3(s * 1.2f, s, s));
        return new Transform3D(basis, ground + new Vector3(0f, -0.15f * s, 0f));
    }

    public static Color RockColor(in RockSpot rock) => new(rock.Shade, rock.Shade * 0.98f, rock.Shade * 0.95f);

    /// <summary>Transform of the stump mesh left by a felled tree (same spot, turn and size as the trunk).</summary>
    public static Transform3D StumpTransform(in TreeSpot tree, Vector3 ground)
    {
        // The stump mesh is as wide as a broadleaf trunk (0.3 m); conifer trunks are a bit thinner.
        float r = tree.Scale * (tree.Conifer ? 0.26f / 0.3f : 1f);
        var basis = new Basis(Vector3.Up, tree.Angle).Scaled(new Vector3(r, tree.Scale, r));
        return new Transform3D(basis, ground + new Vector3(0f, -0.04f, 0f));
    }

    /// <summary>Stump tint: the tree's tint, softened so the cut wood keeps its colour.</summary>
    public static Color StumpColor(in TreeSpot tree) => Colors.White.Lerp(tree.Tint, 0.5f);

    /// <summary>
    /// Height of the rendered finest terrain (level 0: 1 m grid, two triangles per cell, split
    /// along the b–c diagonal like the tile mesh), so feet stand exactly on the visible ground.
    /// </summary>
    public static float SurfaceHeight(WorldGenerator gen, double x, double z)
    {
        double x0 = Math.Floor(x), z0 = Math.Floor(z);
        float fx = (float)(x - x0), fz = (float)(z - z0);
        float h = SurfaceOf(fx, fz, gen.Height(x0, z0), gen.Height(x0 + 1, z0), gen.Height(x0, z0 + 1), gen.Height(x0 + 1, z0 + 1));
        return ModularSandbox.Game.PierDecks.Shown?.Raise(x, z, h) ?? h; // 0.40: the deck of a pier (src/Game/Piers.cs)
    }

    /// <summary>0.40: the height within a 1 m cell from its corners a (x0, z0), b (x1, z0), c (x0, z1), d (x1, z1) (also SurfaceMemo).</summary>
    public static float SurfaceOf(float fx, float fz, float ha, float hb, float hc, float hd)
    {
        if (fx + fz <= 1f) return ha + (hb - ha) * fx + (hc - ha) * fz;
        return hd + (hc - hd) * (1f - fx) + (hb - hd) * (1f - fz);
    }
}

/// <summary>A tree as placed by the decoration rules (world coordinates).</summary>
public struct TreeSpot
{
    public double X, Z;
    public float Ground, Scale, Stretch, Angle;
    public bool Conifer;
    public Color Tint;

    /// <summary>Trunk radius at the ground (conifer 0.26 m, broadleaf 0.3 m before scaling).</summary>
    public float TrunkRadius => (Conifer ? 0.26f : 0.3f) * Scale;
}

/// <summary>A rock as placed by the decoration rules (world coordinates).</summary>
public struct RockSpot
{
    public double X, Z;
    public float Ground, Scale, Shade;
    public Vector3 Euler;
}

/// <summary>
/// Deterministic placement of trees and rocks. Shared by the tile builder (rendering) and the
/// obstacle field (collision), so what you see is what you bump into.
/// </summary>
public static class DecorRules
{
    public const int TreeGrid = 4, RockGrid = 8;
    /// <summary>0.35: extra rock chance per 8 m cell at the foot of a cliff (mines and stone stay near the levels' edges).</summary>
    public const float CliffFootRocks = 0.22f;

    public static bool TryTree(WorldGenerator gen, long gx, long gz, Span<float> w, out TreeSpot tree)
    {
        tree = default;
        ulong h1 = SplitMix64.Hash(gen.Seed, gx, gz, 11);
        double px = (gx + SplitMix64.Unit(h1, 0)) * TreeGrid;
        double pz = (gz + SplitMix64.Unit(h1, 1)) * TreeGrid;
        if (!gen.InBounds(px, pz) || gen.InCave(px, pz) || gen.InSettlement(px, pz) || gen.AtCaveMouth(px, pz)) return false; // 0.16: nothing grows in caves; 0.17: nor in NPC settlements
        // Early outs with the same result as the full test below: the forest weight can only shrink
        // after its blend in WorldGenerator.Materials, and the other ground weights add at most 0.2
        // per unit (grove ≤ 1), so TreeDensity ≤ 0.2 + 0.7 × forest blend. Above that bound the cell
        // holds no tree. First with the climate at sea level (height only cools, moisture does not
        // depend on it), before any height sample; then with the real height, before the slope
        // (four more height samples) and the material weights.
        double roll = SplitMix64.Unit(h1, 2);
        gen.Climate(px, pz, 0f, out float t, out float m);
        if (t < 0.18f && roll >= 0.2 + 1e-4) return false;
        if (roll >= 0.2 + 0.7 * 0.95 * WorldGenerator.SmoothStep(0.52, 0.72, m) + 1e-4) return false;
        float h = gen.Height(px, pz);
        if (h < 1.8f) return false;
        gen.Climate(px, pz, h, out t, out m);
        double forest = Math.Clamp(WorldGenerator.SmoothStep(0.52, 0.72, m) * WorldGenerator.SmoothStep(0.18, 0.32, t)
                                   * (1.0 - WorldGenerator.SmoothStep(0.75, 0.9, t)) * 0.95, 0.0, 1.0);
        if (roll >= 0.2 + 0.7 * forest + 1e-4) return false;
        float slope = gen.SlopeAt(px, pz, 1.5);
        gen.Materials(px, pz, h, slope, t, m, w);
        float density = gen.TreeDensity(px, pz, w, h, slope);
        if (SplitMix64.Unit(h1, 2) >= density) return false;

        ulong h2 = SplitMix64.Hash(gen.Seed, gx, gz, 12);
        float shade = 0.84f + (float)SplitMix64.Unit(h2, 3) * 0.24f;
        var tint = new Color(shade, shade, shade);
        tint = tint.Lerp(new Color(1.12f, 1.0f, 0.62f), w[WorldGenerator.DryGrass] * 0.8f);
        tint = tint.Lerp(new Color(0.82f, 0.9f, 0.86f), w[WorldGenerator.Tundra] * 0.6f);
        tree = new TreeSpot
        {
            X = px,
            Z = pz,
            Ground = h,
            Conifer = t + (SplitMix64.Unit(h2, 0) - 0.5) * 0.12 < 0.42 || h > 70f,
            Scale = 0.7f + (float)SplitMix64.Unit(h2, 1) * 0.6f,
            Stretch = 0.9f + (float)SplitMix64.Unit(h1, 3) * 0.25f,
            Angle = (float)(SplitMix64.Unit(h2, 2) * Math.PI * 2.0),
            Tint = tint,
        };
        return true;
    }

    public static bool TryRock(WorldGenerator gen, long gx, long gz, Span<float> w, out RockSpot rock)
    {
        rock = default;
        ulong h1 = SplitMix64.Hash(gen.Seed, gx, gz, 21);
        double roll = SplitMix64.Unit(h1, 2);
        // Early out with the same result: the weights sum to 1, so RockDensity ≤ 0.012 + 0.3, plus CliffFootRocks (0.35).
        if (roll >= 0.3121 + CliffFootRocks) return false;
        double px = (gx + SplitMix64.Unit(h1, 0)) * RockGrid;
        double pz = (gz + SplitMix64.Unit(h1, 1)) * RockGrid;
        if (!gen.InBounds(px, pz) || gen.InCave(px, pz) || gen.InSettlement(px, pz) || gen.AtCaveMouth(px, pz)) return false; // 0.16: nothing grows in caves; 0.17: nor in NPC settlements
        float h = gen.Height(px, pz);
        float slope = gen.SlopeAt(px, pz, 1.5);
        gen.Climate(px, pz, h, out float t, out float m);
        gen.Materials(px, pz, h, slope, t, m, w);
        float density = WorldGenerator.RockDensity(w, h, slope);
        // 0.35: boulders at the foot of the level cliffs (a steep face within a few metres, the spot itself walkable).
        if (roll >= density && roll < density + CliffFootRocks && h > 1.8f && slope < 0.12f)
            density += CliffFootRocks * (float)WorldGenerator.SmoothStep(0.06, 0.16, gen.SlopeAt(px, pz, 3.5));
        if (roll >= density) return false;

        ulong h2 = SplitMix64.Hash(gen.Seed, gx, gz, 22);
        rock = new RockSpot
        {
            X = px,
            Z = pz,
            Ground = h,
            Scale = 0.35f + (float)Math.Pow(SplitMix64.Unit(h2, 0), 2.0) * (0.9f + w[WorldGenerator.Rock] * 1.4f),
            Euler = new Vector3((float)(SplitMix64.Unit(h2, 1) - 0.5) * 0.5f, (float)(SplitMix64.Unit(h2, 2) * Math.PI * 2.0), (float)(SplitMix64.Unit(h2, 3) - 0.5) * 0.5f),
            Shade = 0.8f + (float)SplitMix64.Unit(h1, 3) * 0.3f,
        };
        return true;
    }

    /// <summary>Largest scale the rock of a grid cell can have (from the seed alone, without the terrain), see <see cref="TryRock"/>.</summary>
    public static float MaxRockScale(int seed, long gx, long gz) =>
        0.35f + (float)Math.Pow(SplitMix64.Unit(SplitMix64.Hash(seed, gx, gz, 22), 0), 2.0) * 2.3f;
}
