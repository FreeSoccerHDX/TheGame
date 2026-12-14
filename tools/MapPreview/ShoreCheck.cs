using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

/// <summary>
/// How far from the start a harbour and a fisher's hut can stand, by the rules of the game (shore, ground, jetty), on the
/// land that is reached on foot.
/// </summary>
static class ShoreCheck
{
    const int Reach = 1500, Grid = 4;

    public sealed record Row(int Seed, double Water, double Harbour, double Fisher, int HarbourSpots, int FisherSpots, double Slope, string Start);

    public static void Run(MapType[] maps, int seeds, int size)
    {
        Console.WriteLine($"{size} m, {seeds} seeds, metres from the start (within {Reach} m on foot); spots = {Grid} m grid cells within 600 m");
        foreach (var map in maps)
        {
            var rows = new Row[seeds];
            Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => rows[i] = One(map, i == 0 ? 4242 : 1000 + i * 7919, size));
            string D(Func<Row, double> f)
            {
                var v = rows.Select(f).OrderBy(x => x).ToArray();
                string T(double x) => x >= 9999 ? "-" : x.ToString("F0");
                return $"median {T(v[seeds / 2]),4} worst {T(v[^1]),4} none {v.Count(x => x >= 9999),2} over 600 m {v.Count(x => x > 600),2}";
            }
            Console.WriteLine($"{MapTypes.Key(map),-17} water {D(r => r.Water)} | harbour {D(r => r.Harbour)} spots {rows.Select(r => r.HarbourSpots).OrderBy(x => x).ElementAt(seeds / 2),4} | fisher {D(r => r.Fisher)} spots {rows.Select(r => r.FisherSpots).OrderBy(x => x).ElementAt(seeds / 2),4} | beach slope {rows.Average(r => r.Slope):P1}");
            foreach (var r in rows.Where(r => seeds == 1 || r.Harbour > 600 || r.Fisher > 600)) Console.WriteLine($"    seed {r.Seed} start {r.Start}: water {r.Water:F0} harbour {r.Harbour:F0} fisher {r.Fisher:F0}, spots {r.HarbourSpots} and {r.FisherSpots}, beach {r.Slope:P1}");
        }
    }

    /// <summary>One world: distances from its start in metres (9999 = none within reach); "Spots" are counted up to 600 m.</summary>
    public static Row One(MapType map, int seed, int size)
    {
        var gen = new WorldGenerator(seed, size, size, map);
        var (sx, sz) = gen.FindSpawn();
        float Ground(double x, double z) => gen.Height(x, z);
        var water = new WaterMap(Ground, (x, z) => gen.Caves.InCave(x, z));
        var land = new LandReach(gen.TerrainHeight);
        BuildingDef harbour = BuildingDatabase.Get(HarbourRules.Harbour), fisher = BuildingDatabase.Get(FoodRules.Fisher);
        double nearWater = 9999, nearHarbour = 9999, nearFisher = 9999, slope = 0;
        int harbours = 0, fishers = 0, slopes = 0;
        bool Fits(BuildingDef def, int x, int z, int rot)
        {
            var f = Footprint.Of(def, x, z, rot);
            if (def == harbour ? WaterRules.ShoreProblem(f, rot, water, ShoreNeeds.Harbour, out _, out _) != null : FishingRules.SiteOf(f, rot, water, Ground, out _) == null) return false;
            return GameAuthority.PlacementProblem(def, x, z, rot, Ground, null, null, null) == null;
        }
        var cells = new List<(double D, int X, int Z)>();
        for (int j = -Reach; j <= Reach; j += Grid)
            for (int i = -Reach; i <= Reach; i += Grid)
                if (Math.Sqrt((double)i * i + (double)j * j) is var d && d <= Reach) cells.Add((d, i, j));
        cells.Sort((a, b) => a.D.CompareTo(b.D));
        foreach (var (d, i, j) in cells)
        {
            if (d > 600 && nearHarbour < 9999 && nearFisher < 9999) break;
            int x = (int)sx + i, z = (int)sz + j;
            float depth = water.DepthAt(x, z);
            if (nearWater >= 9999 && depth > 0.8f && WaterRules.OpenArea(water, x, z, 0.6f, 8000) >= 8000) nearWater = d;
            if (depth > 0) continue;
            float h = Ground(x, z);
            if (h > 5f || h < 0.1f || !new[] { (12, 0), (-12, 0), (0, 12), (0, -12) }.Any(o => water.DepthAt(x + o.Item1, z + o.Item2) > 0)) continue;
            if (h < 0.5f)
            {
                slope += gen.SlopeAt(x, z) is var s ? Math.Sqrt(1 / ((1 - s) * (1 - s)) - 1) : 0;
                slopes++;
            }
            bool walk = false;
            foreach (var def in new[] { harbour, fisher })
                for (int rot = 0; rot < 4; rot++)
                {
                    if (!Fits(def, x, z, rot)) continue;
                    if (!walk && !(walk = land.Connected(sx, sz, x, z))) goto next;
                    if (def == harbour) nearHarbour = Math.Min(nearHarbour, d);
                    else nearFisher = Math.Min(nearFisher, d);
                    if (d <= 600) _ = def == harbour ? harbours++ : fishers++;
                    break;
                }
            next:;
        }
        return new Row(seed, nearWater, nearHarbour, nearFisher, harbours, fishers, slopes == 0 ? 0 : slope / slopes, $"{sx:F0},{sz:F0}");
    }
}
