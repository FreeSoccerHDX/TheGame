using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>Long ways on foot (LandRoutes): fords, passes, piers, islands; workers, enemies and far steps on them.</summary>
public static class LandRouteTests
{
    public static void Register(Action<string, Action> add)
    {
        add("land routes: rivers and mountains of the generator – never a wrong no, every leg is found by the path search", Generated);
        add("land routes: a ford far away, an island, a closed ford, work in small portions gives the same route", Layer);
        add("land routes: workers and enemies reach the other bank over the ford, near a player and far from all", Walkers);
        add("land routes: no way – known at once, with a reason; the job board leaves it alone, a pier opens it", Unreachable);
        add("land routes: a wall in the ford – around over the next one", Walled);
        add("land routes: a finished ramp is the way up a cliff, near a player and far from all", RampUp);
        add("land routes: a pier over a wide river of the generator is walked from end to end", PierAcross);
        add("land routes: a worker walks over a frozen river of the snow land, near a player and far from all", FrozenRiver);
        add("land routes: cost – 10 000 questions on known ground, pier cells built one by one", Cost);
    }

    // ---------------------------------------------------------------- the generator

    static void Generated()
    {
        int routes = 0, none = 0;
        foreach (var (map, seed) in new[] { (MapType.Rivers, 4242), (MapType.Rivers, 9), (MapType.MountainValleys, 4242), (MapType.MountainValleys, 77) })
        {
            var g = new WorldGenerator(seed, 10000, 10000, map);
            var (sx, sz) = g.FindSpawn();
            // The truth: a flood over every half metre around the start with the rules of NavSearch.
            const int n = 1401;
            const double cell = 0.5;
            double ox = sx - 350, oz = sz - 350;
            var h = new float[n * n];
            System.Threading.Tasks.Parallel.For(0, n, j =>
            {
                for (int i = 0; i < n; i++) h[j * n + i] = g.Height(ox + i * cell, oz + j * cell);
            });
            float Steep(int c)
            {
                float a = h[c + 1] - h[c - 1], b = h[c + n] - h[c - n];
                return MathF.Sqrt(a * a + b * b);
            }
            const float max = WalkRules.MaxGrade * 0.92f;
            var reached = new bool[n * n];
            var q = new Queue<int>();
            reached[n / 2 * n + n / 2] = true;
            q.Enqueue(n / 2 * n + n / 2);
            while (q.TryDequeue(out int c))
                foreach (int d in new[] { 1, -1, n, -n })
                {
                    int o = c + d, x = o % n, z = o / n;
                    if (x < 2 || z < 2 || x >= n - 2 || z >= n - 2 || reached[o]) continue;
                    if (h[o] < -1.35f || (h[o] - h[c]) / cell > max || h[o] > h[c] + 0.01f && Steep(o) > max) continue;
                    reached[o] = true;
                    q.Enqueue(o);
                }
            var r = new LandRoutes((x, z) => g.Height(x, z));
            var rnd = new Random(seed);
            for (int k = 0; k < 150; k++)
            {
                int x = rnd.Next(60, n - 60), z = rnd.Next(60, n - 60), c = z * n + x;
                if (h[c] < 0.3f || Steep(c) > 0.5f) continue;
                double gx = ox + x * cell, gz = oz + z * cell;
                var a = r.Ask(sx, sz, gx, gz, true, 0, out var way);
                string what = FormattableString.Invariant($"{map} {seed}: ({sx:0},{sz:0}) -> ({gx:0},{gz:0}) {a}");
                Assert.True(a is RouteAnswer.Straight or RouteAnswer.Route or RouteAnswer.None, what);
                if (a == RouteAnswer.None)
                {
                    none++;
                    Assert.False(reached[c], what + " although there is a way");
                }
                if (a != RouteAnswer.Route) continue;
                routes++;
                if (Legs(g, r, way, sx, sz, gx, gz) is { } why) Assert.True(false, what + ": " + why);
            }
            Console.WriteLine($"  {map} {seed}: {r.Chunks} chunks, {r.Samples / r.Chunks} samples each");
        }
        Console.WriteLine($"  {routes} routes, {none} without a way");
        Assert.True(routes > 80 && none > 0, $"rivers and cliffs are in the way ({routes} routes, {none} without)");
    }

    /// <summary>Walks a route leg by leg with the units' path search; null = arrived.</summary>
    static string Legs(WorldGenerator g, LandRoutes r, LandRoute way, double x, double z, double gx, double gz)
    {
        var nav = new NavWorld { Ground = (a, b) => g.Height(a, b), Radius = UnitRules.Radius, SlopeCost = 3 };
        double walked = 0, planned = way.LengthFrom(x, z, gx, gz);
        for (int at = 0, legs = 0; legs < 400; legs++)
        {
            var leg = r.NextLeg(way, ref at, x, z, gx, gz);
            var s = NavSearch.Run(nav, x, z, g.Height(x, z), 0, false, leg.X, leg.Z, -1, 8000);
            walked += s.Length;
            var e = s.Path.Count > 0 ? s.Path[^1] : new NavPoint(x, z, 0, 0, false);
            if (s.Status != NavStatus.Found && Math.Abs(e.X - leg.X) + Math.Abs(e.Z - leg.Z) > 4) return $"leg {legs} ({x:0},{z:0}) -> ({leg.X:0},{leg.Z:0}) {s.Status}";
            if (leg.Last) return walked < planned * 1.3 + 30 ? null : $"walked {walked:0} m instead of {planned:0}";
            (x, z) = (e.X, e.Z);
            if (!leg.Inner) at++;
        }
        return "never arrives";
    }

    // ---------------------------------------------------------------- a drawn world

    /// <summary>A river 30 m wide along x = 60..90 with fords at z = 300 and z = −500 (30 m wide); an island around (−300, 0) in a lake.</summary>
    static float Land(double x, double z)
    {
        double lake = Math.Sqrt((x + 300) * (x + 300) + z * z);
        if (lake < 100) return lake < 25 ? 2 : lake < 35 ? (float)(2 - (lake - 25) * 0.7) : lake < 90 ? -5 : (float)(-5 + (lake - 90) * 0.7);
        double river = 15 - Math.Abs(x - 75);
        if (river <= 0) return 2;
        double depth = Math.Abs(z - 300) < 15 || Math.Abs(z + 500) < 15 ? 0.7 : 4;
        return (float)(2 - Math.Min(river / 10, 1) * (2 + depth));
    }

    static void Layer()
    {
        var r = new LandRoutes(Land);
        Assert.Equal(RouteAnswer.Straight, r.Ask(0, 0, 50, 200, true, 0, out _), "dry ground");
        Assert.Equal(RouteAnswer.Route, r.Ask(40, 0, 110, 0, true, 0, out var way), "over the ford");
        double len = way.LengthFrom(40, 0, 110, 0);
        Assert.True(len > 560 && len < 720 && way.Points.Any(p => Math.Abs(p.Z - 300) < 25), $"{len:0} m over the near ford");
        Assert.Equal(RouteAnswer.None, r.Ask(0, 0, -300, 0, true, 0, out _), "the island");
        Assert.Equal(RouteAnswer.None, r.Ask(-300, 0, 0, 0, true, 0, out _), "and back");
        long samples = r.Samples;
        int searches = r.Searches;
        for (int i = 0; i < 200; i++) Assert.Equal(RouteAnswer.None, r.Ask(-20 - i % 40, i % 30, -300 + i % 9, 3, true, 0, out _), "known");
        Assert.True(r.Searches == searches && r.Samples - samples < 200 * 12, "asked again: no search");
        // In small portions: the same way.
        var slow = new LandRoutes(Land);
        LandRoute again = null;
        int steps = 0;
        do slow.Work = 100; while (slow.Ask(40, 0, 110, 0, true, 0, out again) == RouteAnswer.Pending && ++steps < 5000);
        Assert.True(steps is > 10 and < 5000 && again.Points.SequenceEqual(way.Points), $"the same in {steps} portions");
        // The village's people do not get through the near ford: over the far one for a while, enemies keep it.
        for (int i = 0; i < 40 && way.Points.Any(p => p.Z > 250); i++)
        {
            int at = way.Points.FindIndex(p => p.X is > 60 and < 95);
            r.Close(way, at < 0 ? way.Points.Count / 2 : at, at < 0 ? way.Points.Count / 2 : at, 75, 300, 10);
            r.Ask(40, 0, 110, 0, true, 10, out way);
        }
        Assert.True(way.LengthFrom(40, 0, 110, 0) > 950 && way.Points.Any(p => p.Z < -480), "the other ford");
        Assert.True(r.Ask(40, 0, 110, 0, false, 10, out var foe) == RouteAnswer.Route && foe.Points.Any(p => p.Z > 280), "enemies: the near one");
        Assert.True(r.Ask(40, 0, 110, 0, true, 400, out way) == RouteAnswer.Route && way.Points.Any(p => p.Z > 280), "later the near one again");
        // A pier across: straight on; torn down: the ford again.
        var pier = Enumerable.Range(59, 33).SelectMany(x => new[] { (x, 0), (x, 1) }).ToHashSet();
        var withPier = new LandRoutes((x, z) => pier.Contains(((int)Math.Floor(x), (int)Math.Floor(z))) ? Math.Max(PierRules.Deck, Land(x, z)) : Land(x, z));
        withPier.SetPiers(pier);
        Assert.Equal(RouteAnswer.Straight, withPier.Ask(40, 1, 110, 1, true, 0, out way), "along the pier " + string.Join(" ", way?.Points ?? new()));
        Assert.True(withPier.Ask(40, 60, 110, 60, true, 0, out way) == RouteAnswer.Route && way.LengthFrom(40, 60, 110, 60) < 170, "to the pier and over it");
        pier.Clear();
        withPier.SetPiers(pier);
        Assert.True(withPier.Ask(40, 60, 110, 60, true, 0, out way) == RouteAnswer.Route && way.Points.Any(p => p.Z > 280), "torn down");
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class Sink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    static GameAuthority World(double playerX, double playerZ, Func<double, double, float> ground = null)
    {
        LoadBench.LoadData(Program.DataFolder);
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = ground ?? Land, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.AddPlayer(1, new Inventory(24), playerX, playerZ);
        a.SetPlayerId(1, "p1");
        return a;
    }

    /// <summary>Runs until the condition holds; returns the seconds. No unit may walk through deep water.</summary>
    static double Run(GameAuthority a, double seconds, Func<bool> until, bool coarse = false)
    {
        for (double t = 0; t < seconds; t += GameAuthority.TickSeconds)
        {
            a.Changes.Now += GameAuthority.TickSeconds;
            a.Tick(GameAuthority.TickSeconds);
            foreach (var u in a.Units.All)
                if (a.GroundAt(u.X, u.Z) < -1.4f && !(coarse && Math.Max(a.GroundAt(u.X, u.Z + 5), a.GroundAt(u.X, u.Z - 5)) > -1.4f)) throw new AssertException($"{u.Kind} under water at ({u.X:0.0},{u.Z:0.0})");
            if (until()) return t;
        }
        return seconds;
    }

    static void Walkers()
    {
        foreach (bool far in new[] { false, true })
        {
            var a = World(far ? 5000 : 60, far ? 5000 : 150);
            var men = Enumerable.Range(0, 12).Select(i => a.Units.Get(a.SpawnWorker(1, 40, i * 2))).ToList();
            a.Handle(1, new UnitOrderCommand(men.Select(m => m.Id).ToList(), UnitOrder.Move, 110, 10));
            bool There(Unit u) => u.X > 95 && Math.Abs(u.Z - 10) < 12;
            double t = Run(a, 600, () => men.All(There), far);
            Console.WriteLine($"  {(far ? "far" : "near")}: 12 workers over the ford in {t:0} s");
            Assert.True(men.All(There), $"far {far}: all on the other bank ({string.Join(" ", men.Select(m => $"{m.X:0},{m.Z:0}"))})");
            Assert.True(t < 400, $"far {far}: without long stops ({t:0} s)");
        }
        // Raiders whose camp lies beyond the river come home over the ford.
        var b = World(100, 100);
        b.Handle(1, new DebugSpawnEnemyCommand(CombatRules.Bandit, 110, 0, 3));
        var foes = b.Units.All.Where(u => u.Kind == CombatRules.Bandit).ToList();
        b.UpdatePosition(1, 75, 150, false);
        foreach (var u in foes) (u.X, u.AnchorX) = (40, 110);
        Run(b, 500, () => foes.All(u => u.X > 92));
        Assert.True(foes.All(u => u.X > 92), $"enemies too ({string.Join(" ", foes.Select(m => $"{m.X:0},{m.Z:0}"))})");
    }

    static void Unreachable()
    {
        foreach (bool far in new[] { false, true })
        {
            var a = World(far ? 5000 : -150, 5);
            var u = a.Units.Get(a.SpawnWorker(1, -150, 0));
            a.Handle(1, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, -300, 0));
            string why = null;
            double t = Run(a, 60, () => (why ??= u.WaitReason) != null && u.Order == UnitOrder.Idle, far);
            Assert.True(t < 6 && why == WaitReasons.NoWay && u.X > -205, $"far {far}: given up after {t:0.0} s at {u.X:0} ({why})");
            Assert.True(WaitReasons.Hint(why) != null, "with an explanation");
        }
        // A building site on the island: nobody of the village takes it; with a pier somebody does.
        var b = World(-150, 5);
        b.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -150, Z = -20, Team = 1 });
        b.Tech.Team(1).Age = "age.village";
        var men = Enumerable.Range(0, 3).Select(i => b.Units.Get(b.SpawnWorker(1, -160, i * 2))).ToList();
        var site = b.Buildings.Add(new Building { Def = "building.house", X = -302, Z = -2, Team = 1, Construction = 0f });
        b.SetJobPriorities(1, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 3, ["transport"] = 0 });
        bool Takes() => men.Any(m => m.Target == site.Id);
        Run(b, 5, () => false); // the first who asks may set off before the way is searched
        int tries = 0;
        bool before = false;
        Run(b, 60, () =>
        {
            if (Takes() && !before) tries++;
            before = Takes();
            return false;
        });
        Assert.True(tries <= 1 && men.All(m => m.X > -205), $"nobody goes there ({tries} tries)");
        Assert.True(b.WayExtra(-160, 0, -300, 0) > 1e6, "no way");
        for (int x = -276; x < -200; x++)
            for (int z = 0; z < 2; z++) b.Buildings.Add(new Building { Def = PierRules.Pier, X = x, Z = z, Team = 1 });
        Run(b, 120, () => men.Any(m => m.X < -280));
        Assert.True(b.WayExtra(-160, 1, -290, 1) < 5 && men.Any(m => m.X < -280), $"over the pier ({string.Join(" ", men.Select(m => $"{m.X:0},{m.Z:0} {m.Order}"))})");
    }

    static void Walled()
    {
        var a = World(60, 150);
        // The ford is 30 m wide; the wall stands in its middle and reaches into the deep water on both sides.
        for (int z = 280; z < 321; z++) a.Buildings.Add(new Building { Def = "building.palisade", X = 75, Z = z, Team = 1 });
        var u = a.Units.Get(a.SpawnWorker(1, 40, 100));
        a.Handle(1, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, 110, 100));
        double t = Run(a, 1200, () =>
        {
            a.UpdatePosition(1, u.X, u.Z, false); // always near: far units do not mind walls
            return u.X > 100;
        });
        Assert.True(u.X > 100, $"over the other ford ({u.X:0},{u.Z:0} {u.Order} after {t:0} s)");
        // A gate in the wall: straight through.
        var b = World(60, 150);
        for (int z = 280; z < 321; z++)
            if (z is < 290 or > 291) b.Buildings.Add(new Building { Def = "building.palisade", X = 75, Z = z, Team = 1 });
        b.Buildings.Add(new Building { Def = "building.gate", X = 75, Z = 290, Rotation = 1, Team = 1 });
        u = b.Units.Get(b.SpawnWorker(1, 40, 100));
        b.Handle(1, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, 110, 100));
        double south = 0;
        t = Run(b, 400, () =>
        {
            south = Math.Min(south, u.Z);
            b.UpdatePosition(1, u.X, u.Z, false);
            return u.X > 100;
        });
        Assert.True(u.X > 100 && south > -50, $"through the gate ({u.X:0},{u.Z:0} after {t:0} s)");
    }

    static void RampUp()
    {
        // An island with a cliff of 8 m along x = 0 and no way up.
        static float Cliff(double x, double z) => Math.Max(Math.Abs(x), Math.Abs(z)) > 200 ? -6f : 3f + 8f * (float)Math.Clamp(x / 3, 0, 1);
        foreach (bool far in new[] { false, true })
        {
            var store = new TerrainEditStore();
            float Ground(double x, double z) => store.Apply(x, z, Cliff(x, z));
            var a = World(far ? 5000 : -30, far ? 5000 : 0, Ground);
            a.Terrain = store;
            var u = a.Units.Get(a.SpawnWorker(1, -30, -60));
            void Up() => a.Handle(1, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, 30, -60));
            Up();
            Run(a, 20, () => u.Order == UnitOrder.Idle, far);
            Assert.True(u.X < 1 && a.WayExtra(-30, -60, 30, -60) > 1e6, $"far {far}: no way up at first ({u.X:0},{u.Z:0})");
            var ramp = RampRules.Make(-17, 50, 4, 50, Ground);
            ramp.Id = 1;
            store.Upsert(ramp); // planned: still no way
            Assert.True(a.WayExtra(-30, -60, 30, -60) > 1e6, $"far {far}: a planned ramp is none");
            ramp = ramp.Clone();
            ramp.Done = true;
            store.Upsert(ramp);
            Up();
            bool onRamp = false;
            double t = Run(a, 200, () =>
            {
                if (!far) a.UpdatePosition(1, u.X, u.Z, false);
                onRamp |= u.X is > -15 and < 2 && RampRules.DistanceToAxis(ramp, u.X, u.Z) < RampRules.Width;
                return u.X > 28 && u.Order == UnitOrder.Idle;
            }, far);
            Assert.True(u.X > 28 && onRamp && t < 120, $"far {far}: over the ramp in {t:0} s ({u.X:0},{u.Z:0}, on it {onRamp})");
            double extra = a.WayExtra(-30, -60, 30, -60);
            Assert.True(extra is > 100 and < 250, $"far {far}: the detour over the ramp ({extra:0} m)");
        }
    }

    static void FrozenRiver()
    {
        LoadBench.LoadData(Program.DataFolder);
        var g = new WorldGenerator(4242, 10000, 10000, MapType.Rivers);
        // A river of the snow land, too deep to wade if it were open, crossed along x; the next ford is far.
        (int X0, int X1, int Z)? found = null;
        double open = 0;
        for (int z = -4600; z < 4600 && found == null; z += 40)
            for (int x = -4600; x < 4600 && found == null; x += 12)
            {
                if (g.Biomes.At(x, z) != Biome.Snow || g.TerrainHeight(x, z) > -2f || !WorldGenerator.IsIce(g.Height(x, z))) continue;
                int a = x, b = x;
                while (x - a < 60 && g.TerrainHeight(a, z) < 1.5f) a--;
                while (b - x < 60 && g.TerrainHeight(b, z) < 1.5f) b++;
                if (b - a is < 24 or > 90 || Enumerable.Range(0, 14).Any(i => Math.Abs(g.Height(a - i, z) - 2.5f) > 2 || Math.Abs(g.Height(b + i, z) - 2.5f) > 2)) continue;
                var water = new LandRoutes((px, pz) => g.TerrainHeight(px, pz));
                var answer = water.Ask(a - 10, z, b + 10, z, true, 0, out var around);
                open = answer == RouteAnswer.Route ? around.LengthFrom(a - 10, z, b + 10, z) : answer == RouteAnswer.None ? 1e6 : 0;
                if (open > 400) found = (a, b, z);
            }
        Assert.True(found != null, "a frozen river");
        var (x0, x1, pz0) = found.Value;
        double direct = x1 - x0 + 20;
        var ice = new LandRoutes((x, z) => g.Height(x, z));
        var how = ice.Ask(x0 - 10, pz0, x1 + 10, pz0, true, 0, out var way);
        double len = how == RouteAnswer.Route ? way.LengthFrom(x0 - 10, pz0, x1 + 10, pz0) : direct;
        Console.WriteLine($"  river of {x1 - x0} m at {x0}, {pz0}: {how}, {len:0} m over the ice, {open:0} m if it were open");
        Assert.True(how is RouteAnswer.Straight or RouteAnswer.Route && len < direct * 1.3, $"the coarse way leads over the ice ({how}, {len:0} of {direct:0} m)");
        foreach (bool far in new[] { false, true })
        {
            var a = World(far ? x0 + 4000 : x0 - 14, pz0, (x, z) => g.Height(x, z));
            var u = a.Units.Get(a.SpawnWorker(1, x0 - 10, pz0));
            a.Handle(1, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, x1 + 10, pz0));
            int onIce = 0;
            double t = Run(a, 120, () =>
            {
                if (WorldGenerator.IsIce(a.GroundAt(u.X, u.Z))) onIce++;
                return u.X > x1 + 8;
            }, far);
            Assert.True(u.X > x1 + 8 && onIce > 0 && t < 60, $"far {far}: over the ice ({u.X:0} of {x1}, {onIce} ticks on it, {t:0} s)");
        }
    }

    static void PierAcross()
    {
        LoadBench.LoadData(Program.DataFolder);
        var g = new WorldGenerator(4242, 10000, 10000, MapType.Rivers);
        var (sx, sz) = g.FindSpawn();
        // A wide river near the start, crossed along x.
        (int X0, int X1, int Z)? found = null;
        for (int r = 100; r < 2500 && found == null; r += 60)
            for (int k = 0; k < 24 && found == null; k++)
            {
                int x = (int)(sx + Math.Cos(k * Math.Tau / 24) * r), z = (int)(sz + Math.Sin(k * Math.Tau / 24) * r);
                if (!(g.Height(x, z) < -2)) continue;
                int a = x, b = x;
                while (x - a < 70 && g.Height(a + 0.5, z + 0.5) < PierRules.Deck) a--;
                while (b - x < 70 && g.Height(b + 0.5, z + 0.5) < PierRules.Deck) b++;
                if (b - a is < 30 or > 90 || g.Height(a - 8, z) is < 1 or > 4 || g.Height(b + 8, z) is < 1 or > 4) continue;
                found = (a, b, z);
            }
        Assert.True(found != null, "a wide river");
        var (x0, x1, pz) = found.Value;
        foreach (int width in new[] { 1, 2 })
        {
            var a = World(x0 - 10, pz, (x, z) => g.Height(x, z));
            double direct = x1 - x0 + 16;
            Assert.True(a.WayExtra(x0 - 8, pz + 0.5, x1 + 8, pz + 0.5) == 0, "first question: the layer is not there yet");
            var u = a.Units.Get(a.SpawnWorker(1, x0 - 8, pz + 0.5));
            int cells = 0;
            for (int x = x0; x <= x1; x++)
                for (int w = 0; w < width; w++)
                {
                    var f = new Footprint(x, pz + w, 1, 1);
                    if (PierRules.GroundProblem(f, a.BottomAt) != null) continue;
                    a.Buildings.Add(new Building { Def = PierRules.Pier, X = x, Z = pz + w, Team = 1 });
                    cells++;
                }
            a.Handle(1, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, x1 + 8, pz + 0.5));
            int onDeck = 0;
            double t = Run(a, 120, () =>
            {
                if (a.GroundAt(u.X, u.Z) == PierRules.Deck) onDeck++;
                return u.X > x1 + 7;
            });
            Console.WriteLine($"  width {width}: {cells} cells over {x1 - x0} m, {t:0} s, {onDeck} ticks on the deck");
            Assert.True(u.X > x1 + 7 && onDeck > (x1 - x0) * 4, $"width {width}: over the pier ({u.X:0.0} of {x1}, {u.Z - pz:0.0}, {onDeck} ticks on it)");
            Assert.True(a.WayExtra(x0 - 8, pz + 0.5, x1 + 8, pz + 0.5) < 5, "the shortest way");
            // The hero's search finds the same way, also from beside the pier.
            var hero = NavSearch.RunHero(new NavWorld { Ground = a.GroundAt, Buildings = a.Buildings, Radius = 0.3f }, x0 - 8, pz + 4, a.GroundAt(x0 - 8, pz + 4), 0, false, x1 + 8, pz + 3);
            Assert.True(hero.Status == NavStatus.Found && hero.Length < direct + 15, $"hero: {hero.Status} {hero.Length:0} m");
        }
    }

    static void Cost()
    {
        var r = new LandRoutes(Land);
        for (int i = 0; i < 100; i++) r.Ask(-40 + i, i * 3 - 100, 120 - i % 25, 100 - i * 2, true, 0, out _);
        int searches = r.Searches;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 10000; i++) r.Ask(-40 + i % 90, i % 200 - 100, 95 + i % 25, 100 - i % 170, true, 0, out _);
        double ms = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"  10 000 questions across the river: {ms:0.0} ms, {r.Searches - searches} new searches, {r.Chunks} chunks");
        Assert.True(r.Searches - searches < 400, "answers are shared by everybody in the same place");
        var cells = new List<(int, int)>();
        long before = r.Samples;
        for (int x = 60; x < 90; x++)
        {
            cells.Add((x, 0));
            r.SetPiers(cells);
            r.Ask(40, 0, 110, 0, true, 0, out _);
        }
        Console.WriteLine($"  a pier cell: {(r.Samples - before) / 30} samples");
        Assert.True((r.Samples - before) / 30 < 4000, "only the ground around the cell is looked at again");
    }
}
