using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

/// <summary>Pathfinding for click-to-move (stage 30): detours, buildings, water, levels, budget.</summary>
public static class NavigationTests
{
    public static void Register(Action<string, Action> add)
    {
        add("navigation: open ground is one straight segment", Straight);
        add("navigation: around a wall, the path keeps clear of it", AroundWall);
        add("navigation: around a row of buildings, low walk-over buildings are crossed", AroundBuildings);
        add("navigation: an enclosed target gives a partial path to the closest point", Impossible);
        add("navigation: platform +1 only over the stairs", StairsToPlatform);
        add("navigation: deep water is walked around, steep slopes too", WaterAndSlope);
        add("navigation: budget and area limits", Budget);
    }

    const float Flat = 1f;
    static float FlatGround(double x, double z) => Flat;

    /// <summary>A wall x ∈ [10, 10.6], z ∈ [-10, 20] as natural obstacle.</summary>
    static bool Wall(double x, double z, float r) => RectDist(x, z, 10, -10, 10.6, 20) < r;

    static double RectDist(double x, double z, double x0, double z0, double x1, double z1)
    {
        double dx = Math.Max(Math.Max(x0 - x, 0), x - x1), dz = Math.Max(Math.Max(z0 - z, 0), z - z1);
        return Math.Sqrt(dx * dx + dz * dz);
    }

    static NavWorld World(Func<double, double, float, bool> natural = null, BuildingStore store = null, Func<double, double, float> ground = null) =>
        new() { Ground = ground ?? FlatGround, Natural = natural, Buildings = store };

    /// <summary>Every 0.1 m along the path from the start: the predicate holds.</summary>
    static void Along(double sx, double sz, List<NavPoint> path, Func<double, double, bool> ok, string what)
    {
        double px = sx, pz = sz;
        foreach (var p in path)
        {
            double len = Math.Sqrt((p.X - px) * (p.X - px) + (p.Z - pz) * (p.Z - pz));
            int n = Math.Max(1, (int)(len / 0.1));
            for (int i = 0; i <= n; i++)
            {
                double x = px + (p.X - px) * i / n, z = pz + (p.Z - pz) * i / n;
                Assert.True(ok(x, z), $"{what} at ({x:0.00}, {z:0.00})");
            }
            px = p.X;
            pz = p.Z;
        }
    }

    static void Straight()
    {
        var s = NavSearch.Run(World(), 0, 0, Flat, 0, false, 30, 12);
        Assert.Equal(NavStatus.Found, s.Status, "status");
        Assert.Equal(1, s.Path.Count, "one segment");
        Assert.Near(30, s.Path[0].X, 1e-9, "exact goal x");
        Assert.Equal(0, s.Expanded, "no grid search needed");
    }

    static void AroundWall()
    {
        var s = NavSearch.Run(World(Wall), 5, 10, Flat, 0, false, 15, 10.3);
        Assert.Equal(NavStatus.Found, s.Status, "status");
        var end = s.Path.Last();
        Assert.Near(15, end.X, 1e-6, "ends at the goal x");
        Assert.Near(10.3, end.Z, 1e-6, "ends at the goal z");
        Assert.True(s.Path.Count >= 2 && s.Path.Count <= 6, $"a few smoothed waypoints, got {s.Path.Count}");
        Assert.True(s.Length > 20 && s.Length < 32, $"detour around the north end, length {s.Length:0.0}");
        Along(5, 10, s.Path, (x, z) => !Wall(x, z, 0.29f), "path keeps clear of the wall");
    }

    static void AroundBuildings()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var store = new BuildingStore();
        // Furnaces (2×2, 1.6 m) as a wall x ∈ [10, 12), z ∈ [0, 20).
        for (int z = 0; z < 20; z += 2) store.Add(new Building { Def = "building.furnace", X = 10, Z = z });
        var s = NavSearch.Run(World(store: store), 6, 10.5, Flat, 0, false, 16, 10.5);
        Assert.Equal(NavStatus.Found, s.Status, "status");
        Assert.True(s.Path.Count >= 2, "not straight through");
        Along(6, 10.5, s.Path, (x, z) => store.All.All(b => b.GetFootprint().DistanceTo(x, z) > 0.29), "path keeps clear of the furnaces");

        // A gap of 1 m (z ∈ [10, 11)) between two rows of furnaces is used: lattice points lie on whole and half metres.
        var gapStore = new BuildingStore();
        for (int z = 0; z < 10; z += 2) gapStore.Add(new Building { Def = "building.furnace", X = 10, Z = z });
        for (int z = 11; z < 21; z += 2) gapStore.Add(new Building { Def = "building.furnace", X = 10, Z = z });
        var gap = NavSearch.Run(World(store: gapStore), 6, 10.5, Flat, 0, false, 16, 10.5);
        Assert.Equal(NavStatus.Found, gap.Status, "through the gap");
        Assert.True(gap.Path.Count == 1 && gap.Length < 10.01, $"straight through the gap, length {gap.Length:0.00}");
        Along(6, 10.5, gap.Path, (x, z) => gapStore.All.All(b => b.GetFootprint().DistanceTo(x, z) > 0.29), "gap path keeps clear");

        // Low buildings with a walk-over height (stepHeight, none shipped since 0.12; mods may add them) do not block.
        BuildingDatabase.LoadFromJson("""{"buildings": [{"id": "test.rail", "sizeX": 1, "sizeZ": 1, "height": 0.25, "stepHeight": 0.2}]}""");
        try
        {
            var rails = new BuildingStore();
            for (int z = 0; z < 20; z++) rails.Add(new Building { Def = "test.rail", X = 10, Z = z });
            var b2 = NavSearch.Run(World(store: rails), 6, 10.5, Flat, 0, false, 16, 10.5);
            Assert.Equal(NavStatus.Found, b2.Status, "walk-over row: status");
            Assert.Equal(1, b2.Path.Count, "walk-over row: straight across");
        }
        finally
        {
            BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        }
    }

    static void Impossible()
    {
        // A closed ring (radius 4..4.6) around the goal.
        bool Ring(double x, double z, float r)
        {
            double d = Math.Sqrt((x - 20) * (x - 20) + (z - 5) * (z - 5));
            return d > 4 - r && d < 4.6 + r;
        }
        var s = NavSearch.Run(World(Ring), 5, 5, Flat, 0, false, 20, 5);
        Assert.Equal(NavStatus.Partial, s.Status, "status");
        Assert.True(s.Path.Count > 0, "walks as close as possible");
        var end = s.Path.Last();
        double d = Math.Sqrt((end.X - 20) * (end.X - 20) + (end.Z - 5) * (end.Z - 5));
        Assert.True(d > 4.6 && d < 5.6, $"ends outside the ring next to it, {d:0.00} m from the goal");
        Assert.Equal("Kein Weg gefunden", NavSearch.TextNoPath, "notice text");

        // A goal inside a tree moves next to it.
        bool Tree(double x, double z, float r) => Math.Sqrt((x - 20) * (x - 20) + (z - 5) * (z - 5)) < 0.5 + r;
        var t = NavSearch.Run(World(Tree), 5, 5, Flat, 0, false, 20, 5);
        Assert.Equal(NavStatus.Found, t.Status, "tree goal: status");
        Assert.True(t.GoalMoved, "tree goal moved");
        var e2 = t.Path.Last();
        double d2 = Math.Sqrt((e2.X - 20) * (e2.X - 20) + (e2.Z - 5) * (e2.Z - 5));
        Assert.True(d2 > 0.8 && d2 < 1.6, $"ends beside the trunk, {d2:0.00} m");
    }

    static void StairsToPlatform()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var store = new BuildingStore();
        store.Add(new Building { Def = "building.platform", X = 12, Z = 10, Level = 1 }); // [12,14)×[10,12)
        float floor = Flat + LevelRules.Height;

        // Without stairs the platform cannot be reached (only under it, on the ground).
        var none = NavSearch.Run(World(store: store), 6, 18, Flat, 0, false, 13, 11, goalLevel: 1);
        Assert.Equal(NavStatus.Partial, none.Status, "no stairs: partial");
        var under = NavSearch.Run(World(store: store), 6, 18, Flat, 0, false, 13, 11);
        Assert.True(under.Status == NavStatus.Found && under.Path.Last().Level == 0, "any level: under the platform on the ground");

        // Stairs south of it, rising north (z 12..16).
        store.Add(new Building { Def = "building.stairs", X = 12, Z = 12, Level = 0 });
        var up = NavSearch.Run(World(store: store), 6, 18, Flat, 0, false, 13, 11, goalLevel: 1);
        Assert.Equal(NavStatus.Found, up.Status, "with stairs: found");
        var end = up.Path.Last();
        Assert.True(end.Level == 1 && end.OnStructure && Math.Abs(end.Height - floor) < 0.05f, $"ends on the platform floor (level {end.Level}, h {end.Height:0.00})");
        // The way leads over the stairs: some waypoint lies on them or the path enters from their low end.
        double px = 6, pz = 18;
        bool viaStairs = false;
        foreach (var p in up.Path)
        {
            for (int i = 0; i <= 20; i++)
            {
                double x = px + (p.X - px) * i / 20, z = pz + (p.Z - pz) * i / 20;
                if (x >= 12 && x <= 13 && z > 12.5 && z < 15.5) viaStairs = true;
            }
            px = p.X;
            pz = p.Z;
        }
        Assert.True(viaStairs, "climbs the stairs");

        // And back down: from the platform to the ground west of it.
        var down = NavSearch.Run(World(store: store), 13, 11, floor, 1, true, 6, 11, goalLevel: 0);
        Assert.Equal(NavStatus.Found, down.Status, "down again");
        Assert.True(down.Path.Last().Level == 0 && !down.Path.Last().OnStructure, "ends on the ground");
        Assert.True(down.Length > 9, $"via the stairs (not off the edge), length {down.Length:0.0}");
    }

    static void WaterAndSlope()
    {
        // A lake (3 m deep) x ∈ [8, 12], z < 15; dry land elsewhere.
        float Lake(double x, double z) => x >= 8 && x <= 12 && z < 15 ? -3f : Flat;
        var s = NavSearch.Run(World(ground: Lake), 4, 5, Flat, 0, false, 16, 5);
        Assert.Equal(NavStatus.Found, s.Status, "status");
        Along(4, 5, s.Path, (x, z) => Lake(x, z) > -1.35f, "stays out of deep water");
        // Starting in the water it may swim (0.35: up a shore below the 40° walking limit).
        float Shore(double x, double z) => (float)Math.Clamp(-3 + (x - 10) * 0.7, -3, Flat);
        var swim = NavSearch.Run(World(ground: Shore), 10, 5, -3f, 0, false, 16, 5);
        Assert.True(swim.Status == NavStatus.Found && swim.Length < 7, $"swims straight out, {swim.Status} length {swim.Length:0.0} " + string.Join(" ", swim.Path.Select(p => $"({p.X:0.0},{p.Z:0.0})")));

        // A cliff (rise 2 m over 0.5 m) x ∈ [10, 10.5] with a ramp at z > 20.
        float Cliff(double x, double z)
        {
            if (z > 20) return (float)Math.Clamp((x - 5) * 0.2, 0, 2) + Flat; // gentle ramp
            return x < 10 ? Flat : x > 10.5 ? Flat + 2f : Flat + (float)(x - 10) * 4f;
        }
        var c = NavSearch.Run(World(ground: Cliff), 6, 10, Flat, 0, false, 14, 10);
        Assert.Equal(NavStatus.Found, c.Status, "cliff: found");
        Assert.True(c.Length > 20, $"cliff: uses the ramp, length {c.Length:0.0}");
        // Downhill the cliff is fine (the figure may step down steep ground).
        var d = NavSearch.Run(World(ground: Cliff), 14, 10, Flat + 2f, 0, false, 6, 10);
        Assert.True(d.Status == NavStatus.Found && d.Length < 9, $"cliff: straight down, length {d.Length:0.0}");
    }

    static void Budget()
    {
        var small = NavSearch.Run(World(Wall), 5, 10, Flat, 0, false, 15, 10.3, budget: 50);
        Assert.Equal(NavStatus.Partial, small.Status, "budget: partial");
        Assert.True(small.Expanded <= 50, $"budget: expanded {small.Expanded}");
        var far = NavSearch.Run(World(Wall), 5, 10, Flat, 0, false, 500, 10);
        Assert.Equal(NavStatus.TooFar, far.Status, "too far for the grid: straight line");
        Assert.Equal(1, far.Path.Count, "too far: one segment");
        // Sliced: the same search over several Step calls gives the same result.
        var sliced = new NavSearch(World(Wall), 5, 10, Flat, 0, false, 15, 10.3);
        int slices = 0;
        while (!sliced.Step(200)) slices++;
        var whole = NavSearch.Run(World(Wall), 5, 10, Flat, 0, false, 15, 10.3);
        Assert.True(slices > 1, $"several slices ({slices})");
        Assert.Equal(whole.Status, sliced.Status, "sliced status");
        Assert.Near(whole.Length, sliced.Length, 1e-6, "sliced length");
        // Speed: a long detour around the wall stays well within a frame budget.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var big = NavSearch.Run(World(Wall), -20, 0, Flat, 0, false, 40, 0);
        watch.Stop();
        Assert.True(big.Status == NavStatus.Found, "big: found");
        Console.WriteLine($"  navigation: {big.Expanded} states in {watch.Elapsed.TotalMilliseconds:0.0} ms, length {big.Length:0.0} m");
    }
}
