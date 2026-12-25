using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>0.51: the garbage of a wall line, of the ground tiles and of a path, counted in bytes (the same on a busy computer).</summary>
public static class Perf51Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("perf51: the buildings close to a footprint are those of the whole village within the gap", CloseIsNear);
        add("perf51: checking a wall line in a village of 300 buildings makes little garbage", WallLine);
        add("perf51: the slope of the ground makes no garbage", Slope);
        add("perf51: a path round an obstacle makes little garbage", Path);
    }

    static void Load() => BuildingDatabase.LoadFromJson(File.ReadAllText(System.IO.Path.Combine(Program.DataFolder, "buildings.json")));

    static BuildingStore Village(int count)
    {
        Load();
        var store = new BuildingStore();
        var kinds = new[] { VillageRules.Storehouse, VillageRules.House, "building.palisade", "building.chest", "building.watchtower" };
        var rng = new Random(51);
        for (int i = 0; i < count; i++)
        {
            int z = rng.Next(4, 90); // the row at 0 stays free
            store.Add(new Building { Def = kinds[i % kinds.Length], X = rng.Next(-90, 90), Z = i % 2 == 0 ? z : -z - 6, Rotation = rng.Next(4), Team = 1 });
        }
        return store;
    }

    static void CloseIsNear()
    {
        var store = Village(300);
        var rng = new Random(7);
        for (int i = 0; i < 500; i++)
        {
            var f = new Footprint(rng.Next(-100, 100), rng.Next(-100, 100), rng.Next(1, 7), rng.Next(1, 7));
            double gap = rng.Next(0, 14);
            var want = store.All.Where(b =>
            {
                var o = b.GetFootprint();
                return Math.Max(o.X0 - f.X1, f.X0 - o.X1) <= gap && Math.Max(o.Z0 - f.Z1, f.Z0 - o.Z1) <= gap;
            }).Select(b => b.Id).OrderBy(id => id);
            Assert.Equal(string.Join(",", want), string.Join(",", store.Close(f, gap).Select(b => b.Id).OrderBy(id => id)), $"close to {f} within {gap}");
        }
    }

    static long Allocated(Action work)
    {
        work(); // the first time compiles and fills caches
        long before = GC.GetAllocatedBytesForCurrentThread();
        work();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    static void WallLine()
    {
        var store = Village(300);
        var wall = BuildingDatabase.Get("building.palisade");
        Func<double, double, float> ground = (x, z) => 5f;
        int free = 0;
        long bytes = Allocated(() =>
        {
            free = 0;
            for (int k = 0; k < 40; k++)
                if (GameAuthority.PlacementProblem(wall, k - 20, 0, 0, ground, null, null, store) == null) free++;
        });
        Assert.Equal(40, free, "free cells");
        Assert.True(bytes < 400_000, $"a line of 40 cells: {bytes / 1024} KB (0.50: 3000)");
    }

    static void Slope()
    {
        var gen = new WorldGenerator(4242, 4096, 4096);
        float sum = 0;
        long bytes = Allocated(() =>
        {
            for (int i = 0; i < 1000; i++) sum += gen.SlopeAt(i * 1.5, 40) + gen.NatureSlopeAt(i * 1.5, 40);
        });
        Assert.True(float.IsFinite(sum) && bytes < 20_000, $"2000 slopes: {bytes} bytes (0.50: 128 000)");
    }

    static void Path()
    {
        Load();
        var store = new BuildingStore();
        for (int k = 0; k < 24; k++) store.Add(new Building { Def = "building.palisade", X = 10, Z = k - 12, Team = 1 });
        var world = new NavWorld { Ground = (x, z) => 5f, Buildings = store };
        int points = 0;
        long bytes = Allocated(() =>
        {
            for (int i = 0; i < 20; i++)
            {
                var s = NavSearch.Run(world, 0, 0.3, 5f, 0, false, 20, 0.3);
                points += s.Path.Count;
            }
        });
        Assert.True(points >= 80, $"goes round the wall ({points} points)");
        Assert.True(bytes < 40_000, $"20 paths: {bytes} bytes (0.50: 99 000)");
    }
}
