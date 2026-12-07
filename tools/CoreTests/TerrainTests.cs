using System;
using System.Collections.Generic;
using ModularSandbox.Game;
using ModularSandbox.World;

namespace ModularSandbox.CoreTests;

/// <summary>
/// Terrain shape for building (0.13): flat lowlands, terraced mountains with steep cliffs and
/// walkable passages, heights in the old range, and the pathfinder on the real generator.
/// </summary>
public static class TerrainTests
{
    public static void Register(Action<string, Action> add)
    {
        add("terrain: lowlands are mostly buildable, heights stay in range", Lowlands);
        add("terrain: mountains are terraced (plateaus to build on, cliffs that block)", Terraces);
        add("terrain: the pathfinder never climbs a cliff and finds passages up", CliffNavigation);
    }

    static readonly int[] Seeds = { 777, 4242, 123456 };
    const float Blocked = ModularSandbox.Game.WalkRules.MaxGrade; // 0.35: 40° (was 1.1)

    /// <summary>Ground height difference (m) over the grid points of an n×n footprint at (x, z) (as BuildRules.MaxSlope checks it).</summary>
    static float Span(WorldGenerator g, double x, double z, int n)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int a = 0; a <= n; a++)
        for (int b = 0; b <= n; b++)
        {
            float h = g.Height(x + a, z + b);
            lo = Math.Min(lo, h);
            hi = Math.Max(hi, h);
        }
        return hi - lo;
    }

    /// <summary>Copy of TileBuilder.SurfaceHeight (Godot side): the 1 m triangulation the figure walks on.</summary>
    static float SurfaceHeight(WorldGenerator gen, double x, double z)
    {
        double x0 = Math.Floor(x), z0 = Math.Floor(z);
        float fx = (float)(x - x0), fz = (float)(z - z0);
        float ha = gen.Height(x0, z0), hb = gen.Height(x0 + 1, z0);
        float hc = gen.Height(x0, z0 + 1), hd = gen.Height(x0 + 1, z0 + 1);
        if (fx + fz <= 1f) return ha + (hb - ha) * fx + (hc - ha) * fz;
        return hd + (hc - hd) * (1f - fx) + (hb - hd) * (1f - fz);
    }

    static float Grade(WorldGenerator g, double x, double z)
    {
        float h = g.Height(x, z);
        return Math.Max(Math.Abs(g.Height(x + 1, z) - h), Math.Abs(g.Height(x, z + 1) - h));
    }

    /// <summary>Random land points (whole metres) in the inner part of the world.</summary>
    static IEnumerable<(double X, double Z, float H)> Land(WorldGenerator g, int seed, int count)
    {
        var r = new Random(seed);
        double span = g.MaxX - g.MinX;
        for (int i = 0; i < count; i++)
        {
            double x = Math.Floor(g.MinX + span * (0.15 + 0.7 * r.NextDouble()));
            double z = Math.Floor(g.MinZ + span * (0.15 + 0.7 * r.NextDouble()));
            float h = g.Height(x, z);
            if (h >= 0.5f) yield return (x, z, h);
        }
    }

    static void Lowlands()
    {
        foreach (int seed in Seeds)
        {
            var g = new WorldGenerator(seed, 10000, 10000);
            int low = 0, lowOk = 0;
            float max = float.MinValue, min = float.MaxValue;
            foreach (var (x, z, h) in Land(g, seed, 20000))
            {
                max = Math.Max(max, h);
                if (h >= 30f) continue;
                low++;
                if (Span(g, x, z, 4) <= BuildRules.MaxSlope) lowOk++;
            }
            var r = new Random(seed + 1);
            for (int i = 0; i < 20000; i++)
                min = Math.Min(min, g.Height(g.MinX + r.NextDouble() * 10000, g.MinZ + r.NextDouble() * 10000));
            double share = (double)lowOk / low;
            Assert.True(low > 1000, $"seed {seed}: enough lowland samples ({low})");
            Assert.True(share >= 0.88, $"seed {seed}: 4×4 buildable share of the lowland {share:P1} (want ≥ 88 %; 0.35: low cliffs between the lowland levels)");
            Assert.True(max < 240f && max > 90f, $"seed {seed}: highest point {max:0} m within the old range");
            Assert.True(min >= -90f, $"seed {seed}: deepest point {min:0} m");
            var spawn = g.FindSpawn();
            float sh = g.Height(spawn.X, spawn.Z);
            Assert.True(sh >= 2.5f && sh <= 45f, $"seed {seed}: spawn height {sh:0.0}"); // 0.35: spawn flat sits on its level
        }
    }

    static void Terraces()
    {
        foreach (int seed in Seeds)
        {
            var g = new WorldGenerator(seed, 10000, 10000);
            int high = 0, flat = 0, cliff = 0;
            foreach (var (x, z, h) in Land(g, seed, 60000))
            {
                if (h < 60f) continue;
                high++;
                if (Span(g, x, z, 4) <= BuildRules.MaxSlope) flat++;
                if (Grade(g, x, z) > Blocked) cliff++;
            }
            Assert.True(high > 300, $"seed {seed}: enough mountain samples ({high})");
            double flatShare = (double)flat / high, cliffShare = (double)cliff / high;
            Assert.True(flatShare >= 0.4, $"seed {seed}: plateaus (4×4 buildable) are {flatShare:P1} of the mountains (want ≥ 40 %)");
            Assert.True(cliffShare >= 0.05 && cliffShare <= 0.35, $"seed {seed}: cliffs (steeper than {Blocked}) are {cliffShare:P1} of the mountains");
        }
    }

    static void CliffNavigation()
    {
        var g = new WorldGenerator(777, 10000, 10000);
        // The hero walks on the 1 m triangulation (TileBuilder.SurfaceHeight) and probes 0.5 m ahead.
        float Surface(double x, double z) => SurfaceHeight(g, x, z);
        var world = new NavWorld { Ground = Surface };
        int tried = 0, found = 0, partial = 0;
        var r = new Random(5);
        for (int i = 0; i < 400000 && tried < 24; i++)
        {
            double x = Math.Floor(g.MinX + 10000 * (0.15 + 0.7 * r.NextDouble()));
            double z = Math.Floor(g.MinZ + 10000 * (0.15 + 0.7 * r.NextDouble()));
            float h = g.Height(x, z);
            if (h < 40f) continue;
            float gx = (g.Height(x + 1.5, z) - g.Height(x - 1.5, z)) / 3f, gz = (g.Height(x, z + 1.5) - g.Height(x, z - 1.5)) / 3f;
            float grade = MathF.Sqrt(gx * gx + gz * gz);
            if (grade < 1.6f) continue;
            tried++;
            double ux = gx / grade, uz = gz / grade;
            double sx = x - ux * 10, sz = z - uz * 10, tx = x + ux * 10, tz = z + uz * 10;
            var s = NavSearch.Run(world, sx, sz, Surface(sx, sz), 0, false, tx, tz, budget: 60000);
            // Whatever the outcome, no step along the path climbs steeper than the walking limit.
            double px = sx, pz = sz;
            float ph = Surface(sx, sz);
            foreach (var p in s.Path)
            {
                double len = Math.Sqrt((p.X - px) * (p.X - px) + (p.Z - pz) * (p.Z - pz));
                int n = Math.Max(1, (int)Math.Round(len / 0.5));
                for (int k = 1; k <= n; k++)
                {
                    double qx = px + (p.X - px) * k / n, qz = pz + (p.Z - pz) * k / n;
                    float qh = Surface(qx, qz);
                    Assert.True((qh - ph) / (len / n) <= Blocked,
                        $"cliff at ({x}, {z}): path climbs {(qh - ph) / (len / n):0.00} per metre at ({qx:0.0}, {qz:0.0}); segment {len:0.00} m from ({px:0.00}, {pz:0.00}) to ({p.X:0.00}, {p.Z:0.00}) index {s.Path.IndexOf(p)}/{s.Path.Count} {s.Status} start ({sx:0.00}, {sz:0.00})");
                    ph = qh;
                }
                px = p.X;
                pz = p.Z;
            }
            if (s.Status == NavStatus.Found) found++;
            else partial++;
        }
        Assert.True(tried >= 12, $"cliffs found to test ({tried})");
        Assert.True(found >= 1, $"some cliffs have a walkable passage within the search area (found {found}, partial {partial})");
        Assert.True(partial >= 1, $"some cliffs block the way (found {found}, partial {partial})");
        Console.WriteLine($"  cliffs: {tried} tried, {found} with a passage nearby, {partial} blocked");
    }
}
