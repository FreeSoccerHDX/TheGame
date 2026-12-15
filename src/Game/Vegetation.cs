using System;
using Gnomeworks.World;

namespace Gnomeworks.Game;

/// <summary>A plant of the 4 m tree grid as the biome places it (world coordinates).</summary>
public struct PlantSpot
{
    public double X, Z;
    public float Ground, Scale;
    public TreeKind Kind;
    public Biome Biome;
    public float TrunkRadius => TreeKinds.Of(Kind).TrunkRadius * Scale;
}

/// <summary>A rock of the 8 m rock grid (world coordinates).</summary>
public struct StoneSpot
{
    public double X, Z;
    public float Ground, Scale;
    public Biome Biome;
}

/// <summary>
/// Where trees, bushes and rocks stand: one rule for pictures, obstacles, harvesting and tests. Depends on the seed and
/// the position only.
/// Walkability is part of the rule: plants keep <see cref="CellMargin"/> of their 4 m cell free on every side, so a walker
/// fits between any two trunks, and no plant or rock stands on the trails of jungle and forest (<see cref="BiomeMap.TrailDistance"/>).
/// </summary>
public static class Vegetation
{
    public const int TreeGrid = ResourceId.TreeGrid, RockGrid = ResourceId.RockGrid;
    /// <summary>Share of a cell's side that stays free on every side.</summary>
    public const double CellMargin = 0.2;

    /// <summary>Mesh (m) and half width (m, trunk to trunk) of the trails.</summary>
    public const double JungleMesh = 38, JungleTrail = 1.9, ForestMesh = 48, ForestTrail = 1.5;

    // ---------------------------------------------------------------- trees and bushes

    /// <summary>Upper bound of <see cref="Density"/> (early out before any noise).</summary>
    static double MaxDensity(Biome b) => b switch
    {
        Biome.Forest => 0.92,
        Biome.Jungle => 0.97,
        Biome.Savanna => 0.085,
        Biome.Desert => 0.075,
        Biome.Snow => 0.34,
        _ => 0.21,
    };

    static readonly double[] MaxByMask = BuildMax();

    static double[] BuildMax()
    {
        var m = new double[1 << BiomeRules.Count];
        for (int i = 0; i < m.Length; i++)
            foreach (var b in BiomeRules.All)
                if ((i & 1 << (int)b) != 0) m[i] = Math.Max(m[i], MaxDensity(b));
        return m;
    }

    /// <summary>Plants per 4 m cell (0..1) of a biome on flat, dry ground.</summary>
    public static double Density(WorldGenerator gen, Biome b, double x, double z) => Density(b, Grove(gen, x, z));

    static double Grove(WorldGenerator gen, double x, double z) => WorldGenerator.SmoothStep(0.0, 0.32, gen.GroveNoise(x, z));

    static double Density(Biome b, double grove)
    {
        return b switch
        {
            Biome.Forest => 0.62 + 0.30 * grove,
            Biome.Jungle => 0.84 + 0.13 * grove,
            Biome.Savanna => 0.030 + 0.055 * grove,
            Biome.Desert => 0.012 + 0.063 * grove * grove,
            Biome.Snow => 0.015 + 0.325 * grove,
            _ => 0.010 + 0.20 * grove,
        };
    }

    /// <summary>Factor of the ground: nothing on the beach, on cliffs and their lips or on high rock.</summary>
    public static double GroundFactor(float h, float slope)
    {
        if (h < 1.8f) return 0;
        double f = WorldGenerator.SmoothStep(1.6, 3.4, h) * (1 - WorldGenerator.SmoothStep(0.08, 0.17, slope));
        if (h > 95) f *= (1 - WorldGenerator.SmoothStep(95, 125, h) * 0.7) * (1 - WorldGenerator.SmoothStep(115, 140, h));
        return f;
    }

    /// <summary>Trees (no bushes) per 4 m cell at a point: maps, start search.</summary>
    public static double TreeCover(WorldGenerator gen, ReadOnlySpan<float> biomes, double x, double z, float h, float slope)
    {
        double ground = GroundFactor(h, slope), d = 0;
        if (ground <= 0) return 0;
        double grove = Grove(gen, x, z);
        for (int i = 0; i < biomes.Length; i++)
            if (biomes[i] > 0.01f) d += biomes[i] * Density((Biome)i, grove) * TreeShare((Biome)i);
        return d * ground;
    }

    static double TreeShare(Biome b) => b switch { Biome.Jungle => 0.62, Biome.Savanna => 0.75, Biome.Desert => 0, _ => 1 };

    /// <summary>The plant the generator puts into a tree cell.</summary>
    public static bool TryPlant(WorldGenerator gen, long gx, long gz, out PlantSpot plant)
    {
        plant = default;
        ulong h1 = SplitMix64.Hash(gen.Seed, gx, gz, 11);
        double px = (gx + CellMargin + SplitMix64.Unit(h1, 0) * (1 - 2 * CellMargin)) * TreeGrid;
        double pz = (gz + CellMargin + SplitMix64.Unit(h1, 1) * (1 - 2 * CellMargin)) * TreeGrid;
        double roll = SplitMix64.Unit(h1, 2);
        // Cheap refusals first (same result as the full test): the densest biome in reach, then the biome itself, then heights.
        if (roll >= MaxByMask[gen.Biomes.MaskNear(px, pz)] || !gen.InBounds(px, pz)) return false;
        Span<float> bw = stackalloc float[BiomeRules.Count];
        gen.Biomes.Weights(px, pz, bw);
        ulong h2 = SplitMix64.Hash(gen.Seed, gx, gz, 12);
        var biome = Pick(bw, SplitMix64.Unit(h2, 3));
        if (roll >= MaxDensity(biome)) return false;
        double density = Density(gen, biome, px, pz);
        if (roll >= density) return false;
        double trail = double.MaxValue;
        if (bw[(int)Biome.Jungle] > 0f) trail = gen.Biomes.TrailDistance(px, pz, JungleMesh) - JungleTrail;
        if (bw[(int)Biome.Forest] > 0f) trail = Math.Min(trail, gen.Biomes.TrailDistance(px, pz, ForestMesh) - ForestTrail);
        if (trail < 0.5) return false; // thickest trunk
        if (gen.InCave(px, pz) || gen.InSettlement(px, pz) || gen.AtCaveMouth(px, pz)) return false;
        float h = gen.NatureHeight(px, pz); // 0.42: without the player's edits (levelling must not plant a tree)
        if (h < 1.8f || roll >= density * GroundFactor(h, 0f)) return false;
        if (roll >= density * GroundFactor(h, gen.NatureSlopeAt(px, pz, 1.5))) return false;

        var kind = KindOf(gen, biome, px, pz, h, trail, SplitMix64.Unit(h2, 0), SplitMix64.Unit(h1, 3));
        var info = TreeKinds.Of(kind);
        if (!info.Bush && gen.Caves != null && gen.Caves.TreeHidesMouth(px, pz, info.CrownRadius)) return false; // 0.42: the mouth stays in view
        double size = SplitMix64.Unit(h2, 1);
        plant = new PlantSpot
        {
            X = px,
            Z = pz,
            Ground = gen.Height(px, pz), // stands on the ground as it is now
            Kind = kind,
            Biome = biome,
            Scale = (float)(kind switch
            {
                TreeKind.Jungle => 0.8 + size * 0.45,
                TreeKind.Umbrella => 0.8 + size * 0.5,
                TreeKind.JungleBush or TreeKind.Fern => 0.75 + size * 0.5,
                _ => 0.7 + size * 0.6,
            }),
        };
        return true;
    }

    static TreeKind KindOf(WorldGenerator gen, Biome biome, double x, double z, float h, double trail, double a, double b)
    {
        switch (biome)
        {
            case Biome.Jungle: // bushes line the trails, tall trees fill the clumps
                if (a < (trail < 3.0 ? 0.62 : 0.26)) return b < 0.62 ? TreeKind.JungleBush : TreeKind.Fern;
                return b < 0.28 ? TreeKind.Palm : TreeKind.Jungle;
            case Biome.Savanna:
                return a < 0.75 ? TreeKind.Umbrella : TreeKind.DryShrub;
            case Biome.Desert:
                return a < 0.42 ? TreeKind.Cactus : TreeKind.DryShrub;
            case Biome.Snow:
                return TreeKind.SnowConifer;
            default: // broadleaf where it is warm, conifers where it is cold or high, mixed between
                gen.Biomes.Climate(x, z, out double t, out _);
                return t + (a - 0.5) * 0.24 < 0.40 || h > 70f ? TreeKind.Conifer : TreeKind.Broadleaf;
        }
    }

    /// <summary>One biome of a transition, chosen by its share.</summary>
    static Biome Pick(ReadOnlySpan<float> w, double roll)
    {
        int last = 0;
        for (int i = 0; i < w.Length; i++)
        {
            if (w[i] <= 0f) continue;
            last = i;
            if ((roll -= w[i]) < 0) break;
        }
        return (Biome)last;
    }

    // ---------------------------------------------------------------- rocks

    /// <summary>Rock groups: at most one per square of this many rock cells.</summary>
    const int GroupCells = 8;
    const double SingleRock = 0.008, MountainRock = 0.30;
    /// <summary>Extra chance per cell at the foot of a cliff.</summary>
    public const double CliffFootRocks = 0.22;

    /// <summary>Chance of a rock group per 64 m square.</summary>
    static double GroupChance(Biome b) => b switch
    {
        Biome.Grassland => 0.60,
        Biome.Desert => 0.22,
        Biome.Savanna => 0.16,
        Biome.Snow => 0.14,
        Biome.Forest => 0.12,
        _ => 0.08,
    };

    /// <summary>Size of the rock of a cell, from the seed alone (0.35 .. 2.65; the terrain only makes it smaller).</summary>
    public static float MaxRockScale(int seed, long gx, long gz) => RockScale(SplitMix64.Unit(SplitMix64.Hash(seed, gx, gz, 22), 0), 2.3f);

    static float RockScale(double roll, float range) => 0.35f + (float)(roll * roll) * range;

    /// <summary>
    /// The rock the generator puts into a rock cell. Groups: the four cells around a common corner put their rocks close to
    /// that corner, often a second corner beside it joins in, so four to eight rocks lie together.
    /// </summary>
    public static bool TryRock(WorldGenerator gen, long gx, long gz, out StoneSpot rock)
    {
        rock = default;
        ulong h1 = SplitMix64.Hash(gen.Seed, gx, gz, 21);
        double roll = SplitMix64.Unit(h1, 2);
        bool grouped = InGroup(gen, gx, gz, roll, out double px, out double pz);
        if (!grouped)
        {
            if (roll >= SingleRock + MountainRock + CliffFootRocks) return false;
            px = (gx + 0.1 + SplitMix64.Unit(h1, 0) * 0.8) * RockGrid;
            pz = (gz + 0.1 + SplitMix64.Unit(h1, 1) * 0.8) * RockGrid;
        }
        if (!gen.InBounds(px, pz) || gen.InCave(px, pz) || gen.InSettlement(px, pz) || gen.AtCaveMouth(px, pz)) return false;
        float h = gen.NatureHeight(px, pz); // 0.42: without the player's edits
        if (h < 0.3f) return false;
        float slope = gen.NatureSlopeAt(px, pz, 1.5);
        if (slope > 0.23f) return false; // nobody could mine it there
        double rocky = Rocky(h, slope);
        if (!grouped)
        {
            double density = (SingleRock + rocky * MountainRock) * (1 - WorldGenerator.SmoothStep(0.16, 0.23, slope));
            // Boulders at the foot of the cliffs: a steep face within a few metres, the spot itself walkable.
            if (roll >= density && roll < density + CliffFootRocks && h > 1.8f && slope < 0.12f)
                density += CliffFootRocks * WorldGenerator.SmoothStep(0.06, 0.16, gen.NatureSlopeAt(px, pz, 3.5));
            if (roll >= density) return false;
        }
        else if (slope > 0.12f) return false;

        ulong h2 = SplitMix64.Hash(gen.Seed, gx, gz, 22);
        var biome = gen.Biomes.At(px, pz);
        float scale = RockScale(SplitMix64.Unit(h2, 0), 0.9f + (float)rocky * 1.4f);
        if (grouped) scale = Math.Min(scale + 0.2f, Math.Max(scale, RockScale(SplitMix64.Unit(h2, 0), 2.3f)));
        if (biome == Biome.Jungle && gen.Biomes.TrailDistance(px, pz, JungleMesh) < JungleTrail + scale * 1.1) return false;
        if (biome == Biome.Forest && gen.Biomes.TrailDistance(px, pz, ForestMesh) < ForestTrail + scale * 1.1) return false;
        rock = new StoneSpot { X = px, Z = pz, Ground = gen.Height(px, pz), Scale = scale, Biome = biome };
        return true;
    }

    /// <summary>Rocks per 8 m cell without the groups (maps: the rocky mountains).</summary>
    public static double RockCover(float h, float slope) => h < 0.3f ? 0 : SingleRock + MountainRock * Rocky(h, slope) * (1 - WorldGenerator.SmoothStep(0.16, 0.23, slope));

    static double Rocky(float h, float slope) =>
        Math.Max(WorldGenerator.SmoothStep(WorldGenerator.RockStartSlope, WorldGenerator.RockSlope, slope), WorldGenerator.SmoothStep(95, 125, h) * 0.7);

    /// <summary>True if the cell belongs to a rock group; its rock lies near the group's corner.</summary>
    static bool InGroup(WorldGenerator gen, long gx, long gz, double roll, out double px, out double pz)
    {
        px = pz = 0;
        if (roll >= 0.96) return false;
        long mx = Math.DivRem(gx, GroupCells, out long lx), mz = Math.DivRem(gz, GroupCells, out long lz);
        if (lx < 0) (mx, lx) = (mx - 1, lx + GroupCells);
        if (lz < 0) (mz, lz) = (mz - 1, lz + GroupCells);
        ulong g = SplitMix64.Hash(gen.Seed, mx, mz, 23);
        double chance = SplitMix64.Unit(g, 0);
        if (chance >= 0.60) return false;
        int cx = 1 + (int)(SplitMix64.Unit(g, 1) * 5.99), cz = 1 + (int)(SplitMix64.Unit(g, 2) * 5.99); // corner between cells 0..7
        bool second = (g & 1) == 0, along = (g & 2) == 0;
        int bx = second && along && cx < 7 ? cx + 1 : cx, bz = second && !along && cz < 7 ? cz + 1 : cz;
        bool first = lx >= cx - 1 && lx <= cx && lz >= cz - 1 && lz <= cz;
        if (!first)
        {
            if (!(lx >= bx - 1 && lx <= bx && lz >= bz - 1 && lz <= bz)) return false;
            (cx, cz) = (bx, bz);
        }
        double wx = (mx * GroupCells + cx) * (double)RockGrid, wz = (mz * GroupCells + cz) * (double)RockGrid;
        if (chance >= GroupChance(gen.Biomes.At(wx, wz))) return false;
        ulong r = SplitMix64.Hash(gen.Seed, gx, gz, 24);
        double ox = 0.7 + SplitMix64.Unit(r, 0) * 2.0, oz = 0.7 + SplitMix64.Unit(r, 1) * 2.0;
        px = wx + (lx < cx ? -ox : ox);
        pz = wz + (lz < cz ? -oz : oz);
        return true;
    }
}
