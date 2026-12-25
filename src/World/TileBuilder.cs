using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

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
    /// <summary>Instances per decoration layer (index = TreeKind, RockKind; null = none on this tile).</summary>
    public readonly List<Transform3D>[] Decor = new List<Transform3D>[TreeKinds.LayerCount];
    public readonly List<Color>[] DecorColors = new List<Color>[TreeKinds.LayerCount];
    /// <summary>Resource node of every instance, parallel to <see cref="Decor"/> (each list sorted by GZ, then GX).</summary>
    public readonly List<ResourceId>[] DecorIds = new List<ResourceId>[TreeKinds.LayerCount];
    /// <summary>Placement of every plant instance, parallel to <see cref="Decor"/> (null for rocks).</summary>
    public readonly List<TreeSpot>[] TreeSpots = new List<TreeSpot>[TreeKinds.LayerCount];
    /// <summary>Placement of every rock instance, parallel to Decor[RockKind].</summary>
    public readonly List<RockSpot> RockSpots = new();
    public string Error;

    /// <summary>0.51: the five vertex arrays (65 KB) go back to the next tile once the mesh has its copy; not to be used afterwards.</summary>
    public void ReturnVertices()
    {
        if (Vertices == null) return;
        if (Spare.Count < MaxSpare) Spare.Add((Vertices, Normals, Weights0, Weights1, Weights2));
        Vertices = Normals = null;
        Weights0 = null;
        Weights1 = Weights2 = null;
    }

    const int MaxSpare = 32;
    static readonly System.Collections.Concurrent.ConcurrentBag<(Vector3[], Vector3[], Color[], Vector2[], Vector2[])> Spare = new();

    /// <summary>Arrays for <paramref name="total"/> vertices (all tiles have the same number), with the values of an earlier tile.</summary>
    public void RentVertices(int total)
    {
        if (Spare.TryTake(out var a) && a.Item1.Length == total) (Vertices, Normals, Weights0, Weights1, Weights2) = a;
        else (Vertices, Normals, Weights0, Weights1, Weights2) = (new Vector3[total], new Vector3[total], new Color[total], new Vector2[total], new Vector2[total]);
    }

    public void Add(int layer, in Transform3D transform, Color color, ResourceId id)
    {
        (Decor[layer] ??= new()).Add(transform);
        (DecorColors[layer] ??= new()).Add(color);
        (DecorIds[layer] ??= new()).Add(id);
    }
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
    public const int RockKind = TreeKinds.RockLayer, StumpKind = TreeKinds.StumpLayer;
    /// <summary>Vertices between two samples of the biome shares (32 / 4 + 1 = 9 × 9 samples) on fine tiles; coarse tiles take every second vertex.</summary>
    const int FineBiomeGrid = 4, CoarseBiomeGrid = 2;
    /// <summary>Trails are drawn on tiles up to this level (vertices 2 m apart).</summary>
    const int TrailMaxLevel = 1;

    [ThreadStatic] static float[] _heights;
    [ThreadStatic] static List<(TreeSpot Tree, long GX, long GZ)>[] _trees;
    static int[] _indices;

    public static TileData Build(WorldGenerator gen, TileKey key)
    {
        const int n = TileKey.Quads;
        int step = key.Step;
        long x0 = key.WorldX, z0 = key.WorldZ;
        int g = n + 3; // height grid with one sample border on every side
        var hs = _heights ??= new float[g * g];
        for (int j = 0; j < g; j++)
        for (int i = 0; i < g; i++)
            hs[j * g + i] = gen.Height(x0 + (i - 1) * step, z0 + (j - 1) * step);

        int v = n + 1;
        int gridCount = v * v;
        int total = gridCount + 4 * v;
        var data = new TileData
        {
            Key = key,
            MinHeight = float.MaxValue,
            MaxHeight = float.MinValue,
        };
        data.RentVertices(total);
        Span<float> w = stackalloc float[WorldGenerator.MaterialCount];
        // The biome shares change over tens of metres: sampled on a coarser grid and interpolated (one biome almost everywhere).
        const int bc = BiomeRules.Count;
        int bg = key.Level <= 2 ? FineBiomeGrid : CoarseBiomeGrid;
        int cg = n / bg + 1;
        Span<float> shares = stackalloc float[cg * cg * bc];
        for (int j = 0; j < cg; j++)
        for (int i = 0; i < cg; i++)
            gen.Biomes.Weights(x0 + i * bg * step, z0 + j * bg * step, shares.Slice((j * cg + i) * bc, bc));
        Span<float> bw = stackalloc float[bc];

        for (int j = 0; j < v; j++)
        for (int i = 0; i < v; i++)
        {
            float h = hs[(j + 1) * g + i + 1];
            float hl = hs[(j + 1) * g + i], hr = hs[(j + 1) * g + i + 2];
            float hd = hs[j * g + i + 1], hu = hs[(j + 2) * g + i + 1];
            var normal = new Vector3(hl - hr, 2f * step, hd - hu).Normalized();
            double wx = x0 + i * step, wz = z0 + j * step;
            int ci = Math.Min(i / bg, cg - 2), cj = Math.Min(j / bg, cg - 2);
            float fi = (i - ci * bg) / (float)bg, fj = (j - cj * bg) / (float)bg;
            int c00 = (cj * cg + ci) * bc, c01 = c00 + cg * bc;
            for (int k = 0; k < bc; k++)
                bw[k] = (shares[c00 + k] * (1 - fi) + shares[c00 + bc + k] * fi) * (1 - fj) + (shares[c01 + k] * (1 - fi) + shares[c01 + bc + k] * fi) * fj;
            gen.Materials(wx, wz, h, 1f - normal.Y, bw, w, key.Level <= TrailMaxLevel);
            int idx = j * v + i;
            data.Vertices[idx] = new Vector3(i * step, h, j * step);
            data.Normals[idx] = normal;
            data.Weights0[idx] = new Color(w[0], w[1], w[2], w[3]);
            data.Weights1[idx] = new Vector2(w[4], w[5]);
            data.Weights2[idx] = new Vector2(w[6], w[7]);
            data.MinHeight = Math.Min(data.MinHeight, h);
            data.MaxHeight = Math.Max(data.MaxHeight, h);
        }

        // 0.51: the triangles are the same for every tile (a skirt hangs straight down, whatever the heights): one shared array.
        var indices = _indices == null ? new List<int>(n * n * 6 + 4 * n * 6) : null;
        for (int j = 0; j < n && indices != null; j++)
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
        data.Indices = _indices ??= indices.ToArray();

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
        for (int i = 0; i < v - 1 && idx != null; i++)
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
        var trees = _trees ??= new List<(TreeSpot, long, long)>[TreeKinds.LayerCount];
        foreach (var list in trees) list?.Clear();
        long x0 = key.WorldX, z0 = key.WorldZ;
        int size = key.Size;

        for (long gz = z0 / DecorRules.TreeGrid; gz < (z0 + size) / DecorRules.TreeGrid; gz++)
        for (long gx = x0 / DecorRules.TreeGrid; gx < (x0 + size) / DecorRules.TreeGrid; gx++)
        {
            if (!DecorRules.TryTree(gen, gx, gz, out var tree)) continue;
            (trees[(int)tree.Kind] ??= new()).Add((tree, gx, gz));
        }
        // 0.51: counted first, so that the lists the tile keeps have the right size at once (growing threw away as much again).
        for (int kind = 0; kind < trees.Length; kind++)
        {
            if (trees[kind] is not { Count: > 0 } found) continue;
            data.TreeSpots[kind] = new List<TreeSpot>(found.Count);
            data.Decor[kind] = new List<Transform3D>(found.Count);
            data.DecorColors[kind] = new List<Color>(found.Count);
            data.DecorIds[kind] = new List<ResourceId>(found.Count);
            foreach (var (tree, gx, gz) in found)
            {
                data.Add(kind, TreeTransform(tree, new Vector3((float)(tree.X - x0), tree.Ground, (float)(tree.Z - z0))), tree.Tint, new ResourceId(ResourceKind.Tree, gx, gz));
                data.TreeSpots[kind].Add(tree);
            }
        }

        if (key.Level > RockMaxLevel) return;
        for (long gz = z0 / DecorRules.RockGrid; gz < (z0 + size) / DecorRules.RockGrid; gz++)
        for (long gx = x0 / DecorRules.RockGrid; gx < (x0 + size) / DecorRules.RockGrid; gx++)
        {
            if (!DecorRules.TryRock(gen, gx, gz, out var rock)) continue;
            data.Add(RockKind, RockTransform(rock, new Vector3((float)(rock.X - x0), rock.Ground, (float)(rock.Z - z0))), RockColor(rock), new ResourceId(ResourceKind.Rock, gx, gz));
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

    /// <summary>Instance colour of a rock: sandstone in the desert, ochre in the savanna, cool grey in the snow, mossy in the jungle.</summary>
    public static Color RockColor(in RockSpot rock)
    {
        var tone = rock.Biome switch
        {
            Biome.Desert => new Color(1.75f, 1.30f, 0.86f),
            Biome.Savanna => new Color(1.42f, 1.10f, 0.80f),
            Biome.Snow => new Color(1.15f, 1.24f, 1.36f),
            Biome.Jungle => new Color(0.72f, 0.88f, 0.66f),
            _ => new Color(1f, 0.98f, 0.95f),
        };
        return new Color(rock.Shade * tone.R, rock.Shade * tone.G, rock.Shade * tone.B);
    }

    /// <summary>Transform of the stump mesh left by a felled tree (same spot, turn and size as the trunk).</summary>
    public static Transform3D StumpTransform(in TreeSpot tree, Vector3 ground)
    {
        float r = tree.TrunkRadius / 0.3f; // the stump mesh is 0.3 m wide (a broadleaf trunk)
        float y = tree.Bush ? 0.35f * tree.Scale : tree.Scale; // a bush leaves a low rootstock
        var basis = new Basis(Vector3.Up, tree.Angle).Scaled(new Vector3(r, y, r));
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
        return Gnomeworks.Game.PierDecks.Shown?.Raise(x, z, h) ?? h; // 0.40: the deck of a pier (src/Game/Piers.cs)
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
    public TreeKind Kind;
    public Color Tint;

    public readonly TreeKindInfo Info => TreeKinds.Of(Kind);
    public readonly bool Conifer => Info.Conifer;
    public readonly bool Bush => Info.Bush;
    /// <summary>Trunk radius at the ground.</summary>
    public readonly float TrunkRadius => Info.TrunkRadius * Scale;
}

/// <summary>A rock as placed by the decoration rules (world coordinates).</summary>
public struct RockSpot
{
    public double X, Z;
    public float Ground, Scale, Shade;
    public Biome Biome;
    public Vector3 Euler;
}

/// <summary>
/// Trees and rocks as placed by the biome rules (src/Game/Vegetation.cs) with their turn and colour. Shared by the tile
/// builder (rendering) and the obstacle field (collision), so what you see is what you bump into.
/// </summary>
public static class DecorRules
{
    public const int TreeGrid = Vegetation.TreeGrid, RockGrid = Vegetation.RockGrid;

    public static bool TryTree(WorldGenerator gen, long gx, long gz, out TreeSpot tree)
    {
        tree = default;
        if (!Vegetation.TryPlant(gen, gx, gz, out var p)) return false;
        ulong h = SplitMix64.Hash(gen.Seed, gx, gz, 14);
        tree = new TreeSpot
        {
            X = p.X,
            Z = p.Z,
            Ground = p.Ground,
            Kind = p.Kind,
            Scale = p.Scale,
            Stretch = 0.9f + (float)SplitMix64.Unit(h, 0) * 0.25f,
            Angle = (float)(SplitMix64.Unit(h, 1) * Math.PI * 2.0),
            Tint = Tint(p.Kind, (float)SplitMix64.Unit(h, 2), (float)SplitMix64.Unit(h, 3)),
        };
        return true;
    }

    /// <summary>Colour variation of single plants: brightness and, for leafy ones, a little hue.</summary>
    static Color Tint(TreeKind kind, float a, float b)
    {
        float shade = 0.84f + a * 0.24f;
        return kind switch
        {
            TreeKind.Jungle => new Color(shade * (0.8f + b * 0.55f), shade * (0.92f + b * 0.2f), shade * (0.85f + (1 - b) * 0.4f)),
            TreeKind.Broadleaf or TreeKind.JungleBush or TreeKind.Fern or TreeKind.Umbrella => new Color(shade * (0.92f + b * 0.2f), shade, shade * (1f - b * 0.1f)),
            _ => new Color(shade, shade, shade),
        };
    }

    public static bool TryRock(WorldGenerator gen, long gx, long gz, out RockSpot rock)
    {
        rock = default;
        if (!Vegetation.TryRock(gen, gx, gz, out var s)) return false;
        ulong h = SplitMix64.Hash(gen.Seed, gx, gz, 25);
        rock = new RockSpot
        {
            X = s.X,
            Z = s.Z,
            Ground = s.Ground,
            Scale = s.Scale,
            Biome = s.Biome,
            Euler = new Vector3((float)(SplitMix64.Unit(h, 1) - 0.5) * 0.5f, (float)(SplitMix64.Unit(h, 2) * Math.PI * 2.0), (float)(SplitMix64.Unit(h, 3) - 0.5) * 0.5f),
            Shade = 0.8f + (float)SplitMix64.Unit(h, 0) * 0.3f,
        };
        return true;
    }
}
