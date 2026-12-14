using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gnomeworks.Game;
using Gnomeworks.World;

/// <summary>MapPreview --mines: how far from the start the nearest mine places lie that can be reached on foot (any, iron, coal).</summary>
static class MineCheck
{
    const int Radius = 400;

    public static void Run(MapType map, int seeds, int size, double minShare, int first)
    {
        var rows = new (int Seed, double Any, double Iron, double Coal)[seeds];
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => rows[i] = One(map, i == 0 ? first : 1000 + i * 7919, size, minShare));
        string S(Func<(int Seed, double Any, double Iron, double Coal), double> f)
        {
            var v = rows.Select(f).OrderBy(x => x).ToArray();
            return $"median {v[seeds / 2],4:F0} p90 {v[seeds * 9 / 10],4:F0} max {v[^1],4:F0} m; beyond 160 m {v.Count(x => x > 160)}, 250 m {v.Count(x => x > 250)}, 300 m {v.Count(x => x > 300)}, {Radius} m {v.Count(x => x > Radius)}";
        }
        Console.WriteLine($"{MapTypes.Key(map)} {size} m, {seeds} seeds, share {minShare:P0} and more, {Radius + 1} = none within {Radius} m");
        Console.WriteLine($"  any  {S(r => r.Any)}");
        Console.WriteLine($"  iron {S(r => r.Iron)}");
        Console.WriteLine($"  coal {S(r => r.Coal)}");
        foreach (var r in rows.Where(r => Math.Max(r.Iron, r.Coal) > 250 || r.Seed == first).Take(12)) Console.WriteLine($"  seed {r.Seed}: any {r.Any:F0} iron {r.Iron:F0} coal {r.Coal:F0}");
    }

    static (int, double, double, double) One(MapType map, int seed, int size, double minShare)
    {
        var gen = new WorldGenerator(seed, size, size, map, true);
        var (sx, sz) = gen.FindSpawn();
        var def = BuildingDatabase.Get(MineRules.Mine);
        int ox = (int)Math.Floor(sx) - Radius - 12, oz = (int)Math.Floor(sz) - Radius - 12, n = 2 * Radius + 25;
        var hs = new float[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++) hs[j * n + i] = gen.Height(ox + i, oz + j);
        float H(int x, int z) => hs[Math.Clamp(z - oz, 0, n - 1) * n + Math.Clamp(x - ox, 0, n - 1)];
        var spots = new List<(double D, double X, double Z, VeinKind Kind, double Share)>();
        for (int z = oz + 8; z < oz + n - 8; z++)
            for (int x = ox + 8; x < ox + n - 8; x++)
                for (int rot = 0; rot < 4; rot++)
                {
                    var f = Footprint.Of(def, x, z, rot);
                    double d = Math.Sqrt((f.CenterX - sx) * (f.CenterX - sx) + (f.CenterZ - sz) * (f.CenterZ - sz));
                    if (d > Radius || !MineRules.CliffFit(def, f, rot, H, out _, out _)) continue;
                    var (fx, fz) = MineRules.Front(rot);
                    var (kind, share) = MineRules.Vein(def.Mine, seed, f);
                    spots.Add((d, f.CenterX + fx * 5, f.CenterZ + fz * 5, kind, share));
                }
        spots.Sort((a, b) => a.D.CompareTo(b.D));
        var routes = new LandRoutes((x, z) => gen.Height(x, z));
        double Nearest(Func<(double D, double X, double Z, VeinKind Kind, double Share), bool> test)
        {
            foreach (var s in spots.Where(test))
                if (routes.Ask(sx, sz, s.X, s.Z, true, 0, out _) is RouteAnswer.Straight or RouteAnswer.Route) return s.D;
            return Radius + 1;
        }
        return (seed, Nearest(_ => true), Nearest(s => s.Kind == VeinKind.Iron && s.Share >= minShare), Nearest(s => s.Kind == VeinKind.Coal && s.Share >= minShare));
    }
}
