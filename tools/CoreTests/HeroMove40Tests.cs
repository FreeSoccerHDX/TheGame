using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

/// <summary>0.40 hero movement: long walks, starts right beside an obstacle, no way at all.</summary>
public static class HeroMove40Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("heromove: a wall right at the start is walked around on a 300 m walk", LongWalk);
        add("heromove: a 70 m palisade is walked around, or through its gate", LongPalisade);
        add("heromove: starting pressed against a wall, house corner, trunk or 45° wall", StartAtObstacle);
        add("heromove: a closed ring far away ends early beside it", ClosedFar);
        add("heromove: a target in the middle of a big building ends beside it", BigBuilding);
        add("heromove: the spot beside a building or wall line is the nearest free one, clear of the edge, within reach", Beside);
        add("heromove: the way off a wall walk leaves the stairs only where they are low enough to step off", OffStairs);
        add("heromove: a swing begun in reach still hits a fleeing enemy of the same speed", FleeingHit);
    }

    const float Flat = 1f;

    static NavSearch Hero(BuildingStore store, double sx, double sz, double gx, double gz, Func<double, double, float, bool> natural = null)
    {
        var w = new NavWorld { Ground = (x, z) => Flat, Buildings = store, Natural = natural, Passable = b => DefenseRules.IsGate(BuildingDatabase.Get(b.Def)) };
        return NavSearch.RunHero(w, sx, sz, Flat, 0, false, gx, gz);
    }

    static void Load() => BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));

    static void Clear(NavSearch s, double sx, double sz, Func<double, double, double> dist, string what, double min = 0.29, double startMin = 0.24)
    {
        double px = sx, pz = sz, walked = 0;
        foreach (var p in s.Path)
        {
            double len = Math.Sqrt((p.X - px) * (p.X - px) + (p.Z - pz) * (p.Z - pz));
            int n = Math.Max(1, (int)(len / 0.05));
            for (int i = 0; i <= n; i++)
            {
                double x = px + (p.X - px) * i / n, z = pz + (p.Z - pz) * i / n;
                double need = walked + len * i / n < 0.6 ? startMin : min;
                Assert.True(dist(x, z) > need, $"{what}: {dist(x, z):0.00} m from the obstacle at ({x:0.00}, {z:0.00})");
            }
            walked += len;
            px = p.X;
            pz = p.Z;
        }
    }

    static BuildingStore Line(int x, int z0, int z1, string def = "building.palisade")
    {
        var store = new BuildingStore();
        for (int z = z0; z <= z1; z++) store.Add(new Building { Def = def, X = x, Z = z, Rotation = 1 });
        return store;
    }

    static double Nearest(BuildingStore store, double x, double z) => store.All.Where(b => !DefenseRules.IsGate(BuildingDatabase.Get(b.Def))).Min(b => b.GetFootprint().DistanceTo(x, z));

    static void LongWalk()
    {
        Load();
        var store = Line(5, -10, 10);
        var s = Hero(store, 4, 0.2, 300, 20);
        Assert.Equal(NavStatus.Found, s.Status, "status");
        Assert.True(s.Path.Count >= 2, $"not a straight line: {s.Path.Count} waypoints");
        Assert.Near(300, s.Path.Last().X, 1e-6, "ends at the goal");
        Assert.True(s.Length < 325, $"length {s.Length:0}");
        Clear(s, 4, 0.2, (x, z) => Nearest(store, x, z), "long walk");
    }

    static void LongPalisade()
    {
        Load();
        var store = Line(5, -35, 35);
        var s = Hero(store, 4, 0.2, 12, 0);
        Assert.Equal(NavStatus.Found, s.Status, "around the end");
        Clear(s, 4, 0.2, (x, z) => Nearest(store, x, z), "long palisade");
        var gated = new BuildingStore();
        var gate = BuildingDatabase.All.First(d => DefenseRules.IsGate(d));
        var gf = Footprint.Of(gate, 5, 20, 1);
        for (int z = -60; z <= 60; z++)
            if (z < gf.Z0 || z >= gf.Z1) gated.Add(new Building { Def = "building.palisade", X = 5, Z = z, Rotation = 1 });
        gated.Add(new Building { Def = gate.Id, X = 5, Z = 20, Rotation = 1 });
        var g = Hero(gated, 4, 0.2, 12, 0);
        Assert.Equal(NavStatus.Found, g.Status, "through the gate");
        Assert.True(g.Length < 60, $"through the gate 20 m aside, length {g.Length:0}");
        Clear(g, 4, 0.2, (x, z) => Nearest(gated, x, z), "gate");
    }

    static void StartAtObstacle()
    {
        Load();
        // Pressed against a wall (exactly the radius away), target behind it.
        var wall = Line(5, -6, 6);
        for (int i = 0; i < 20; i++)
        {
            double z = -5.8 + i * 0.61;
            var s = Hero(wall, 4.7, z, 9, z);
            Assert.Equal(NavStatus.Found, s.Status, $"wall z {z:0.00}");
            Clear(s, 4.7, z, (x, zz) => Nearest(wall, x, zz), $"pressed at the wall z {z:0.00}");
        }
        // Around the corner of a house from every point of its outline.
        var house = new BuildingStore();
        house.Add(new Building { Def = "building.house", X = 0, Z = 0 });
        var f = house.All.First().GetFootprint();
        for (int i = 0; i < 48; i++)
        {
            double a = i * Math.Tau / 48, cx = f.CenterX + Math.Cos(a) * 30, cz = f.CenterZ + Math.Sin(a) * 30;
            double ex = Math.Clamp(cx, f.X0, f.X1), ez = Math.Clamp(cz, f.Z0, f.Z1), d = Math.Sqrt((cx - ex) * (cx - ex) + (cz - ez) * (cz - ez));
            double sx = ex + (cx - ex) / d * 0.3, sz = ez + (cz - ez) / d * 0.3;
            var s = Hero(house, sx, sz, f.CenterX - Math.Cos(a) * 12, f.CenterZ - Math.Sin(a) * 12);
            Assert.Equal(NavStatus.Found, s.Status, $"house {i}");
            Clear(s, sx, sz, (x, z) => f.DistanceTo(x, z), $"house outline {i}");
        }
        // Touching a trunk.
        bool Tree(double x, double z, float r) => Math.Sqrt((x - 20.13) * (x - 20.13) + (z - 5.21) * (z - 5.21)) < 0.3 + r;
        for (int i = 0; i < 24; i++)
        {
            double a = i * Math.Tau / 24, sx = 20.13 + Math.Cos(a) * 0.6, sz = 5.21 + Math.Sin(a) * 0.6;
            var s = Hero(new BuildingStore(), sx, sz, 20.13 - Math.Cos(a) * 6, 5.21 - Math.Sin(a) * 6, Tree);
            Assert.Equal(NavStatus.Found, s.Status, $"trunk {i}");
            Clear(s, sx, sz, (x, z) => Math.Sqrt((x - 20.13) * (x - 20.13) + (z - 5.21) * (z - 5.21)) - 0.3, $"trunk {i}");
        }
        // A wall at 45° (cells touching at their corners): no slipping through the joints.
        var diag = new BuildingStore();
        for (int i = -8; i <= 8; i++) diag.Add(new Building { Def = "building.palisade", X = i, Z = i });
        for (int i = -5; i <= 5; i++)
        {
            double sx = i + 1 + 0.3, sz = i + 0.5; // pressed against the east side of segment i
            var s = Hero(diag, sx, sz, i - 4, i + 5);
            Assert.Equal(NavStatus.Found, s.Status, $"45° {i}");
            Clear(s, sx, sz, (x, z) => Nearest(diag, x, z), $"45° wall {i}");
        }
    }

    static void ClosedFar()
    {
        bool Ring(double x, double z, float r)
        {
            double d = Math.Sqrt((x - 200) * (x - 200) + z * z);
            return d > 4 - r && d < 4.6 + r;
        }
        var s = Hero(new BuildingStore(), 0, 0, 200, 0, Ring);
        Assert.Equal(NavStatus.Partial, s.Status, "status");
        double d = Math.Sqrt(Math.Pow(s.Path.Last().X - 200, 2) + Math.Pow(s.Path.Last().Z, 2));
        Assert.True(d < 5.8, $"ends beside the ring, {d:0.0} m from its middle");
        Assert.True(s.Expanded < 60000, $"{s.Expanded} states");
    }

    static void BigBuilding()
    {
        bool Block(double x, double z, float r) => Math.Max(Math.Abs(x - 30), Math.Abs(z)) < 6 + r;
        var s = Hero(new BuildingStore(), 0, 0, 30, 0, Block);
        Assert.Equal(NavStatus.Found, s.Status, "status");
        Assert.True(s.GoalMoved, "goal moved");
        Assert.True(Math.Max(Math.Abs(s.Path.Last().X - 30), Math.Abs(s.Path.Last().Z)) < 7.2, "beside it");
    }

    static void Beside()
    {
        var f = new Footprint(10, 10, 4, 3);
        var none = new Func<double, double, bool>((_, _) => true);
        // Nearest side from every point inside.
        for (double x = 10.1; x < 14; x += 0.37)
        for (double z = 10.1; z < 13; z += 0.37)
        {
            var (px, pz) = StandRules.Beside(new[] { f }, x, z, none).Value;
            Assert.True(Math.Abs(f.DistanceTo(px, pz) - StandRules.Stand) < 1e-6, $"({x:0.0}, {z:0.0}): {f.DistanceTo(px, pz):0.00} m outside");
            double side = Math.Min(Math.Min(x - 10, 14 - x), Math.Min(z - 10, 13 - z)) + StandRules.Stand;
            Assert.True(Math.Abs(Math.Sqrt((px - x) * (px - x) + (pz - z) * (pz - z)) - side) < 1e-6, "the nearest side");
        }
        Assert.True(StandRules.Stand > StandRules.Clear && StandRules.Clear > StandRules.HeroRadius && StandRules.Stand < 1.3, "clear of the edge, within the working reach");
        // The nearest side is blocked: another one.
        var q = StandRules.Beside(new[] { f }, 10.2, 11.5, (x, _) => x > 10).Value;
        Assert.True(q.X > 10 && f.DistanceTo(q.X, q.Z) > 0.7, "another side");
        Assert.True(StandRules.Beside(new[] { f }, 10.2, 11.5, (_, _) => false) == null, "closed in");
        // A wall line: beside all of it, not between its segments.
        var line = Enumerable.Range(0, 30).Select(i => new Footprint(i, 5, 1, 1)).ToList();
        var l = StandRules.Beside(line, 15.5, 5.4, none).Value;
        Assert.True(line.Min(s => s.DistanceTo(l.X, l.Z)) >= StandRules.Stand - 1e-6 && Math.Abs(l.X - 15.5) < 0.01, $"beside the line at ({l.X:0.00}, {l.Z:0.00})");
        Assert.True(StandRules.InWay(f, 9.75, 11) && !StandRules.InWay(f, 9.6, 11), "in the way");
    }

    static void FleeingHit()
    {
        // Wolf 4.25 m/s against the walking hero 4.2 m/s, club: 1.3 m reach, 0.9 s a swing, the hit at 55 % of it.
        const double reach = 1.95, enemy = 4.25, hero = 4.2, seconds = 0.9, strike = 0.55, dt = 1 / 60.0;
        double d = 5, t = 0, phase = -1, gap = 0;
        int hits = 0, misses = 0;
        bool struck = false;
        while (t < 30)
        {
            t += dt;
            if (phase < 0 && d <= reach) (phase, struck) = (0, false);
            double speed = phase < 0 ? hero * ChaseRules.CloseInSpeed : d > reach * ChaseRules.FollowFrom ? hero * ChaseRules.SwingSpeed : 0;
            d += (enemy - speed) * dt;
            if (phase < 0) continue;
            phase += dt / seconds;
            if (!struck && phase >= strike)
            {
                struck = true;
                gap = Math.Max(gap, d);
                if (ChaseRules.Hits(d, reach)) hits++;
                else misses++;
            }
            if (phase >= 1) phase = d <= reach ? 0 : -1;
        }
        Assert.True(hits >= 5 && misses == 0, $"{hits} hits, {misses} misses in 30 s, at most {gap:0.00} m away at the hit");
    }

    static void OffStairs()
    {
        Load();
        var store = new BuildingStore();
        for (int x = -5; x <= 0; x++) store.Add(new Building { Def = WayRules.WallWalk, X = x, Z = 0 });
        store.Add(new Building { Def = "building.stairs", X = -3, Z = 1 });
        Func<double, double, float> ground = (_, _) => Flat;
        float top = LevelRules.StepTo(store, ground, Flat + 2.6f, -0.5, 0.5).Value.Height;
        var w = new NavWorld { Ground = ground, Buildings = store, Passable = _ => false };
        foreach (var (gx, gz) in new[] { (4.5, 0.5), (4.5, 3.0), (-9.5, 0.5), (-2.5, 9.0), (0.5, 6.0) })
        {
            var s = NavSearch.RunHero(w, -0.5, 0.5, top, 1, true, gx, gz);
            Assert.Equal(NavStatus.Found, s.Status, $"to ({gx}, {gz})");
            double px = -0.5, pz = 0.5;
            float h = top;
            foreach (var p in s.Path)
            {
                int n = (int)Math.Ceiling(Math.Sqrt((p.X - px) * (p.X - px) + (p.Z - pz) * (p.Z - pz)) / 0.07);
                for (int k = 1; k <= n; k++)
                {
                    double x = px + (p.X - px) * k / n, z = pz + (p.Z - pz) * k / n;
                    var at = LevelRules.StepTo(store, ground, h, x, z);
                    Assert.True(at != null, $"to ({gx}, {gz}): blocked at ({x:0.00}, {z:0.00}), height {h:0.00}");
                    h = at.Value.Height;
                }
                (px, pz) = (p.X, p.Z);
            }
        }
    }
}
