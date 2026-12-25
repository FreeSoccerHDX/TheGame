using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

/// <summary>
/// 0.52: how many settlements the ships of a village reach (--trade): the harbour places within 1000 m of the start, the
/// landing places of every settlement (DockSearch) and the real route between them, for both kinds of ship.
/// </summary>
static class TradeCheck
{
    sealed record Row(int Seed, int Sites, bool Harbour, double[] NearSmall, double[] NearLarge, double[] AnyLarge, double Longest, int Work);

    static readonly int[] Limits = { 100, 200, 300, 400, 500, 700, 1000 };

    public static void Run(MapType[] maps, int seeds, int size)
    {
        Console.WriteLine($"{size} m, {seeds} seeds; share of settlements / worlds with at least one, by the distance hall - landing place");
        foreach (var map in maps)
        {
            var rows = new Row[seeds];
            Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 7 }, i => rows[i] = One(map, i == 0 ? 4242 : 1000 + i * 7919, size));
            int sites = rows.Sum(r => r.Sites), with = rows.Count(r => r.Harbour);
            Console.WriteLine($"{MapTypes.Key(map),-17} settlements {sites}, worlds with a harbour place {with}, longest route {rows.Max(r => r.Longest):F0} m, work of the hardest route {rows.Max(r => r.Work)}, median of the worlds {rows.Select(r => r.Work).OrderBy(w => w).ElementAt(seeds / 2)}, 90 % {rows.Select(r => r.Work).OrderBy(w => w).ElementAt(seeds * 9 / 10)}");
            void Line(string name, Func<Row, double[]> f) =>
                Console.WriteLine($"    {name,-34}" + string.Join("  ", Limits.Select(l => $"{l}m {100.0 * rows.Sum(r => f(r).Count(d => d <= l)) / Math.Max(1, sites):F0}%/{100.0 * rows.Count(r => f(r).Any(d => d <= l)) / seeds:F0}%")));
            Line("nearest harbour, small boat", r => r.NearSmall);
            Line("nearest harbour, large ship", r => r.NearLarge);
            Line("best harbour, large ship", r => r.AnyLarge);
        }
    }

    static Row One(MapType map, int seed, int size)
    {
        var gen = new WorldGenerator(seed, size, size, map);
        var (sx, sz) = gen.FindSpawn();
        float Ground(double x, double z) => gen.Height(x, z);
        var water = new WaterMap(Ground, (x, z) => gen.Caves.InCave(x, z)) { Bounds = (gen.MinX + 32, gen.MinZ + 32, gen.MaxX - 32, gen.MaxZ - 32) };
        var land = new LandReach(gen.TerrainHeight);
        var def = BuildingDatabase.Get(HarbourRules.Harbour);
        var harbours = new List<ShoreSpot>();
        var cells = new List<(double D, int X, int Z)>();
        for (int j = -1000; j <= 1000; j += 8)
            for (int i = -1000; i <= 1000; i += 8)
                if (Math.Sqrt((double)i * i + (double)j * j) is var d && d <= 1000) cells.Add((d, i, j));
        cells.Sort((a, b) => a.D.CompareTo(b.D));
        foreach (var (_, i, j) in cells)
        {
            if (harbours.Count >= 6) break;
            int x = (int)sx + i, z = (int)sz + j;
            if (water.DepthAt(x, z) > 0 || Ground(x, z) is > 5f or < 0.1f) continue;
            if (!new[] { (12, 0), (-12, 0), (0, 12), (0, -12) }.Any(o => water.DepthAt(x + o.Item1, z + o.Item2) > 0)) continue;
            if (harbours.Any(h => Math.Abs(h.ShoreX - x) + Math.Abs(h.ShoreZ - z) < 250)) continue;
            for (int rot = 0; rot < 4; rot++)
            {
                if (WaterRules.ShoreProblem(Footprint.Of(def, x, z, rot), rot, water, ShoreNeeds.Harbour, out var spot, out _) != null) continue;
                if (GameAuthority.PlacementProblem(def, x, z, rot, Ground, null, null, null) != null) continue;
                if (land.Connected(sx, sz, x, z)) harbours.Add(spot);
                break;
            }
        }
        var list = gen.Factions.Sites;
        double longest = 0;
        int work = 0;
        double[] Reach(IEnumerable<ShoreSpot> from, string kind)
        {
            float depth = BoatRules.Get(kind).MinDepth;
            var got = new List<double>();
            foreach (var s in list)
            {
                double hx = s.Hall?.X ?? s.X, hz = s.Hall?.Z ?? s.Z, best = double.MaxValue;
                foreach (var (dx, dz) in DockSearch.Run(water, hx, hz, depth, 1000))
                foreach (var h in from)
                {
                    if (best < double.MaxValue) break;
                    var r = WaterRoute.Run(water, h.LaunchX, h.LaunchZ, dx, dz, depth);
                    if (r.Status != RouteStatus.Found) continue;
                    work = Math.Max(work, r.Work);
                    best = Math.Sqrt((dx - hx) * (dx - hx) + (dz - hz) * (dz - hz));
                    longest = Math.Max(longest, r.Length);
                }
                got.Add(best);
            }
            return got.ToArray();
        }
        var none = Array.Empty<double>();
        return harbours.Count == 0 ? new Row(seed, list.Count, false, none, none, none, 0, 0)
            : new Row(seed, list.Count, true, Reach(harbours.Take(1), BoatRules.Small), Reach(harbours.Take(1), BoatRules.Large), Reach(harbours, BoatRules.Large), longest, work);
    }
}
