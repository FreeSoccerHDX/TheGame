using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.CoreTests;

/// <summary>0.19 load tests and the hot-spot fixes of roadmap stage 47 (docs/PERFORMANCE.md "0.19").</summary>
public static class LoadBenchTests
{
    public static void Register(Action<string, Action> add)
    {
        add("load 0.19: percentiles, presets, budget of the job board scan", Basics);
        add("load 0.19: load test smoke – small population, 2 s of ticks, profiler laps, JSON/CSV, save and load verified", Smoke);
        add("load 0.19: building index – Near finds every building close to a point after add, remove and load", BuildingIndex);
        add("load 0.19: separation – spread-out players (cell hash) push a crowd exactly like close ones (flat grid)", SeparationSame);
        add("load 0.19: spawning next to many buildings – free spot outside footprints, fast with 3 000 buildings", FreeSpotFast);
        add("load 0.19: job board – a long idle queue is looked at faster (share of the queue, time box per tick)", JobBacklog);
        add("load 0.19: saving many changed regions (parallel writes) – every region on disk, all states load back", ParallelRegionSave);
        add("load 0.30: bench machines – far simulation (S2) gives the same machine units and generator fuel as S1, with far fewer steps", MachinesS1S2); // stage 28
    }

    /// <summary>A forest on the tree grid (every few cells), rocks on their grid; enumerated by cell (fast for big radii).</summary>
    sealed class GridForest : INodeLookup
    {
        static bool HasTree(long gx, long gz) => ((gx * 73856093) ^ (gz * 19349663)) % 7 == 0;
        static bool HasRock(long gx, long gz) => ((gx * 83492791) ^ (gz * 2654435761)) % 11 == 0;

        static NodeFacts Facts(ResourceId id)
        {
            bool tree = id.Kind == ResourceKind.Tree;
            var def = ResourceDatabase.Get(tree ? ResourceDatabase.BroadleafTree : ResourceDatabase.Rock);
            double x = id.GX * id.Grid + id.Grid * 0.5, z = id.GZ * id.Grid + id.Grid * 0.5;
            return new NodeFacts(def, x, z, 5f, tree ? 60 : 40, 0f, tree ? 0.3f : 0.6f);
        }

        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            bool ok = id.Kind == ResourceKind.Tree ? HasTree(id.GX, id.GZ) : HasRock(id.GX, id.GZ);
            facts = ok ? Facts(id) : default;
            return ok && facts.Def != null;
        }

        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius)
        {
            foreach (var kind in new[] { ResourceKind.Tree, ResourceKind.Rock })
            {
                int grid = kind == ResourceKind.Tree ? ResourceId.TreeGrid : ResourceId.RockGrid;
                double r = radius + 3;
                for (long gz = (long)Math.Floor((z - r) / grid); gz <= (long)Math.Floor((z + r) / grid); gz++)
                for (long gx = (long)Math.Floor((x - r) / grid); gx <= (long)Math.Floor((x + r) / grid); gx++)
                {
                    var id = new ResourceId(kind, gx, gz);
                    if (!TryGet(id, out var f)) continue;
                    double dx = f.X - x, dz = f.Z - z;
                    if (dx * dx + dz * dz <= (radius + f.ReachRadius) * (radius + f.ReachRadius)) yield return (id, f);
                }
            }
        }
    }

    sealed class NullSink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    static GameAuthority NewAuthority(WorldGenerator gen, INodeLookup nodes, bool stores = true)
    {
        var changes = new WorldChanges(gen.Seed) { Now = 1000 };
        var a = new GameAuthority(changes, new PileStore(), nodes)
        {
            Sink = new NullSink(), GroundAt = (x, z) => 5f, Events = new EventBus(), EnemySpawning = false,
        };
        if (stores)
        {
            a.Village = new VillageStore();
            a.Tech = new TechStore();
            a.Settlements = gen.Factions;
            a.FactionStates = new FactionStore();
            a.WorldEvents = new WorldEventStore();
        }
        return a;
    }

    // ---------------------------------------------------------------- tests

    static void Basics()
    {
        var v = new List<double> { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        Assert.Equal(5.0, LoadBench.Percentile(v, 0.5), "median (nearest rank)");
        Assert.Equal(10.0, LoadBench.Percentile(v, 0.95), "p95");
        Assert.Equal(10.0, LoadBench.Percentile(v, 0.99), "p99");
        Assert.Equal(0.0, LoadBench.Percentile(new List<double>(), 0.5), "empty");
        var s = LoadBench.Stats("x", new[] { 3.0, 1.0, 2.0 });
        Assert.True(s.MedianMs == 2 && s.MaxMs == 3 && Math.Abs(s.AvgMs - 2) < 1e-9, "stats of unsorted samples");

        Assert.Equal(1000, LoadBench.Preset("small").Workers, "small: 1 000 workers");
        Assert.Equal(10000, LoadBench.Preset("LARGE").Workers, "large: 10 000 (case-insensitive)");
        var huge = LoadBench.Preset("huge");
        Assert.True(huge.Workers == 30000 && huge.WorldSize == 100000, "huge: 30 000 workers on a 100 000² world");
        Assert.True(LoadBench.Preset("nope") == null, "unknown preset");

        Assert.Equal(JobRules.ScanBudget, JobRules.ScanBudgetFor(10), "short queue: 64 as before");
        Assert.Equal(JobRules.ScanBudget, JobRules.ScanBudgetFor(1024), "1 024 queued: still 64");
        Assert.Equal(1875, JobRules.ScanBudgetFor(30000), "30 000 queued: a 16th");
        Assert.Equal(JobRules.ScanBudgetMax, JobRules.ScanBudgetFor(1_000_000), "capped");
    }

    static void Smoke()
    {
        LoadBench.LoadData(Program.DataFolder);
        var gen = new WorldGenerator(4242, 4096, 4096);
        var a = NewAuthority(gen, new GridForest());
        var o = LoadBenchOptions.From(LoadBench.Preset("small"));
        o.WorldSize = 4096;
        o.WorldMin = gen.MinX;
        o.Workers = 200;
        o.Buildings = 30;
        o.Enemies = 8;
        o.Seconds = 2;
        o.Warmup = 1;
        o.SaveFolder = Program.NewTempFolder("loadbench");
        var lines = new List<string>();
        bool profilerBefore = Profiler.Enabled;
        var r = LoadBench.Run(a, o, (x, z) => gen.Height(x, z), gen.FindSpawn(), lines.Add);
        Assert.Equal(profilerBefore, Profiler.Enabled, "the profiler is switched back");
        Assert.Equal(200, r.Workers, "every worker spawned");
        Assert.Equal(200, a.Units.All.Count(u => u.Kind == UnitRules.Worker), "workers in the store");
        Assert.True(r.Buildings >= 30 && r.Camps >= 3, $"buildings {r.Buildings}, camps {r.Camps}");
        Assert.True(r.Enemies > 0, "enemies");
        Assert.Equal(gen.Factions.Sites.Count, r.Settlements, "the world's settlements");
        Assert.True(r.Tick != null && r.Tick.MedianMs > 0 && r.Tick.P99Ms >= r.Tick.MedianMs, "tick statistics");
        Assert.True(r.Sections.Any(s => s.Name == "units" && s.Depth == 0) && r.Sections.Count(s => s.Depth == 0) >= 5, "profiler laps per system: " + string.Join(", ", r.Sections.Select(s => s.Name)));
        Assert.True(r.LoadVerified && r.SaveError == null, "save and load verified: " + r.SaveError);
        Assert.True(r.SaveBytes > 0 && r.SaveFiles > 0 && r.SnapshotBytes > 0 && r.ManagedMb > 0, "sizes and memory");
        Assert.True(File.Exists(Path.Combine(o.SaveFolder, "entities", UnitStore.FileName)) == false, "temporary save removed (KeepSave off)");
        Assert.True(lines.Any(l => l.StartsWith("[bench-load] populated: 200 workers")), "log line");
        var back = LoadBench.FromJson(LoadBench.ToJson(r));
        Assert.True(back.Workers == r.Workers && back.Tick.P95Ms == r.Tick.P95Ms && back.Sections.Count == r.Sections.Count, "JSON round trip");
        var csv = LoadBench.ToCsv(r).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(csv[0].StartsWith("preset,workers,world,section") && csv.Length == r.Sections.Count + 2 && csv[1].Contains(",tick,"), "CSV: header, tick, one row per section");
        Assert.True(r.Summary.StartsWith("Last/load small: 200 Arbeiter/workers") && r.Summary.Contains("p99"), "summary line: " + r.Summary);
    }

    /// <summary>0.30 (stage 28): the same small bench with and without the far simulation of machines.</summary>
    static void MachinesS1S2()
    {
        LoadBenchResult RunOnce(bool farSim)
        {
            LoadBench.LoadData(Program.DataFolder);
            var gen = new WorldGenerator(4242, 4096, 4096);
            var a = NewAuthority(gen, new GridForest());
            var o = LoadBenchOptions.From(LoadBench.Preset("small"));
            o.WorldSize = 4096;
            o.WorldMin = gen.MinX;
            o.Workers = 400; // the home camp and seven far ones (the client stands at one of them)
            o.Buildings = 10;
            o.Enemies = 0;
            o.Events = false;
            o.Factions = false;
            o.MachineSites = 16;
            o.FarSim = farSim;
            o.Seconds = 40;
            o.Warmup = 2;
            o.SaveFolder = Program.NewTempFolder("loadbench_farsim");
            return LoadBench.Run(a, o, (x, z) => gen.Height(x, z), gen.FindSpawn());
        }
        var s1 = RunOnce(false);
        var s2 = RunOnce(true);
        Console.WriteLine($"  bench machines S1: units {s1.MachineUnits} fuel {s1.GeneratorFuelBurned} steps/s {s1.MachineStepsPerSecond} | S2: units {s2.MachineUnits} fuel {s2.GeneratorFuelBurned} steps/s {s2.MachineStepsPerSecond} far {s2.FarBuildings} near {s2.NearBuildings}");
        Assert.True(s1.MachineSites == 16 && s1.MachineUnits >= 16 * 10, $"the machines worked ({s1.MachineUnits} units)");
        Assert.True(s2.FarBuildings > 0 && s1.FarBuildings == 0, "S2 has far machines, S1 none");
        Assert.True(Math.Abs(s1.MachineUnits - s2.MachineUnits) <= Math.Max(2, s1.MachineUnits * 0.02), $"machine units S1 {s1.MachineUnits} vs S2 {s2.MachineUnits} within 2 %");
        Assert.True(Math.Abs(s1.GeneratorFuelBurned - s2.GeneratorFuelBurned) <= Math.Max(2, s1.GeneratorFuelBurned * 0.05), $"generator fuel S1 {s1.GeneratorFuelBurned} vs S2 {s2.GeneratorFuelBurned}");
        double farSteps = s2.MachineStepsPerSecond - s2.NearBuildings * 60.0; // near machines: one step per tick (60 Hz)
        Assert.True(s2.MachineStepsPerSecond < s1.MachineStepsPerSecond && farSteps < s2.FarBuildings * 6.0,
            $"a far machine needs at most 6 (sub-)steps a second instead of 60 ({s2.MachineStepsPerSecond}/s vs {s1.MachineStepsPerSecond}/s, far part {farSteps:0}/s for {s2.FarBuildings})");
    }

    static void BuildingIndex()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var store = new BuildingStore();
        var rng = new Random(5);
        var defs = new[] { VillageRules.House, VillageRules.Storehouse, VillageRules.TownCenter, "building.chest" };
        for (int i = 0; i < 1500; i++)
            store.Add(new Building { Def = defs[i % defs.Length], X = rng.Next(-3000, 3000), Z = rng.Next(-3000, 3000), Rotation = i % 4 });
        void Check(string when)
        {
            var near = new List<Building>();
            for (int q = 0; q < 300; q++)
            {
                double x = rng.Next(-3100, 3100), z = rng.Next(-3100, 3100), r = q % 3 == 0 ? 2 : rng.Next(5, 150);
                store.Near(x, z, r, near);
                var set = new HashSet<long>(near.Select(b => b.Id));
                foreach (var b in store.All)
                    if (b.GetFootprint().DistanceTo(x, z) <= r)
                        Assert.True(set.Contains(b.Id), $"{when}: #{b.Id} {b.Def} at ({b.X}, {b.Z}) within {r} m of ({x}, {z}) found");
                Assert.True(near.Count <= store.All.Count && near.Count == set.Count, $"{when}: no duplicates");
            }
        }
        Check("after add");
        var removed = store.All.Take(400).Select(b => b.Id).ToList();
        foreach (long id in removed) store.Remove(id);
        Check("after remove");
        var gone = new List<Building>();
        foreach (long id in removed.Take(20))
        {
            store.Near(0, 0, 10_000, gone);
            Assert.False(gone.Any(b => b.Id == id), $"removed #{id} is not found");
        }
        store.Upsert(new Building { Id = 99999, Def = VillageRules.House, X = 2500, Z = -2500 });
        Assert.True(store.Near(2502, -2498, 1).Any(b => b.Id == 99999), "upserted building found");
        string folder = Program.NewTempFolder("bindex");
        store.Save(folder);
        var loaded = new BuildingStore();
        loaded.Near(0, 0, 50); // index built while empty, then replaced by Load
        loaded.Load(folder);
        var far = loaded.All.First();
        var f = far.GetFootprint();
        Assert.True(loaded.Near(f.CenterX, f.CenterZ, 0.5).Any(b => b.Id == far.Id), "after load");
        Assert.Equal(0, new BuildingStore().Near(0, 0, 100).Count, "empty store");
    }

    static void SeparationSame()
    {
        LoadBench.LoadData(Program.DataFolder);
        var gen = new WorldGenerator(7, 2048, 2048);
        (GameAuthority A, List<long> Ids) Crowd(double otherX, double otherZ)
        {
            var a = NewAuthority(gen, new GridForest(), stores: false);
            a.SetJobPriorities(VillageRules.DefaultTeam, JobRules.OffPriorities);
            a.AddPlayer(NetConst.HostNetId, null, 995, 995);
            a.AddPlayer(2, null, otherX, otherZ);
            var ids = new List<long>();
            var rng = new Random(11);
            for (int i = 0; i < 80; i++) ids.Add(a.SpawnWorker(VillageRules.DefaultTeam, 1000 + rng.NextDouble() * 3, 1000 + rng.NextDouble() * 3));
            a.SpawnWorker(VillageRules.DefaultTeam, otherX + 2, otherZ + 2); // the other player's camp (far: the bounding box is huge)
            for (int i = 0; i < 90; i++)
            {
                a.Changes.Now += 1 / 30.0;
                a.Tick(1 / 30.0);
            }
            return (a, ids);
        }
        // Both players near the crowd's corner of the map: one flat 1 m grid; the other player 60 km away: the cell hash.
        var (flat, ids) = Crowd(1010, 1010);
        var (hash, ids2) = Crowd(61000, -59000);
        Assert.True(ids.SequenceEqual(ids2), "same ids");
        double moved = 0, diff = 0;
        foreach (long id in ids)
        {
            var u = flat.Units.Get(id);
            var v = hash.Units.Get(id);
            diff = Math.Max(diff, Math.Abs(u.X - v.X) + Math.Abs(u.Z - v.Z));
            moved += Math.Abs(u.X - 1001.5) + Math.Abs(u.Z - 1001.5);
        }
        Assert.True(flat.UnitStats.ActiveUnits >= 80 && hash.UnitStats.ActiveUnits >= 81, $"crowd fully simulated ({flat.UnitStats.ActiveUnits}, {hash.UnitStats.ActiveUnits})");
        Assert.True(diff < 1e-9, $"same positions with the hash and the flat grid (max difference {diff})");
        // Pushed apart: no two workers closer than half the minimum distance.
        var pts = ids.Select(id => flat.Units.Get(id)).ToList();
        double closest = double.MaxValue;
        for (int i = 0; i < pts.Count; i++)
        for (int j = i + 1; j < pts.Count; j++)
            closest = Math.Min(closest, Math.Sqrt((pts[i].X - pts[j].X) * (pts[i].X - pts[j].X) + (pts[i].Z - pts[j].Z) * (pts[i].Z - pts[j].Z)));
        Assert.True(closest > UnitRules.Radius, $"the crowd spread out (closest {closest:0.00} m)");
    }

    static void FreeSpotFast()
    {
        LoadBench.LoadData(Program.DataFolder);
        var gen = new WorldGenerator(7, 2048, 2048);
        var a = NewAuthority(gen, new GridForest(), stores: false);
        a.SetJobPriorities(VillageRules.DefaultTeam, JobRules.OffPriorities);
        a.AddPlayer(NetConst.HostNetId, null, 0, 0);
        for (int i = 0; i < 3000; i++)
            a.Buildings.Add(new Building { Def = VillageRules.House, X = (i % 60) * 20 - 600, Z = (i / 60) * 20 - 500, Team = VillageRules.DefaultTeam });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var feet = a.Buildings.All.Select(b => b.GetFootprint()).ToList();
        int inside = 0, mostNear = 0;
        long version = a.Buildings.Version;
        var near = new List<Building>();
        for (int i = 0; i < 2000; i++)
        {
            var f = feet[i % feet.Count];
            long id = a.SpawnWorker(VillageRules.DefaultTeam, f.CenterX, f.CenterZ); // right in the middle of a house
            var u = a.Units.Get(id);
            if (f.DistanceTo(u.X, u.Z) < UnitRules.Radius - 1e-6) inside++;
            a.Buildings.Near(f.CenterX, f.CenterZ, 8 * 0.6 + UnitRules.Radius, near); // what FreeSpot looks at (GameAuthority.Units.cs)
            mostNear = Math.Max(mostNear, near.Count);
        }
        sw.Stop();
        Assert.Equal(0, inside, "no worker spawned inside a house");
        // Before 0.19 every candidate spot looked at all 3 000 buildings (several seconds here). 0.38: checked as a
        // count (load-independent): the spatial index hands FreeSpot only the buildings around, and spawning does not
        // invalidate it. The time is info only.
        Console.WriteLine($"  2 000 spawns next to 3 000 buildings: {sw.ElapsedMilliseconds} ms (info only), at most {mostNear} buildings looked at");
        Assert.True(mostNear > 0 && mostNear <= 64, $"FreeSpot looks at {mostNear} buildings around a spawn (of 3 000)");
        Assert.Equal(version, a.Buildings.Version, "spawning workers keeps the building index");
    }

    static void JobBacklog()
    {
        // The board's pace: per scan 64 (short queue) or a 16th of a long queue, spread over the ticks of a scan.
        Assert.Equal(64, JobRules.ScanBudgetFor(500), "500 idle");
        Assert.Equal(625, JobRules.ScanBudgetFor(10000), "10 000 idle");
        Assert.True(JobRules.ScanTickChecks >= JobRules.ScanBudget && JobRules.ScanTickChecks <= 512, "work box per tick (0.37: a count, not milliseconds)");
        // 30 000 idle workers: each looked at about every 8 s instead of every 4 minutes.
        double old = 30000 / (JobRules.ScanBudget / JobRules.ScanInterval);
        double now = 30000 / (JobRules.ScanBudgetFor(30000) / JobRules.ScanInterval);
        Assert.True(old > 200 && now < 10, $"cycle {old:0} s -> {now:0.0} s");

        // In the authority: 3 000 idle workers around a town centre in a forest; after the idle grace (6 s) the old
        // pace (64 per 0.5 s) could employ at most ~770 in the next 6 s.
        LoadBench.LoadData(Program.DataFolder);
        var gen = new WorldGenerator(7, 2048, 2048);
        var a = NewAuthority(gen, new GridForest());
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.AddPlayer(NetConst.HostNetId, null, 0, 0);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 0, 0);
        for (int i = 0; i < 60; i++) // storage room for many gatherers (gathering stops when the store is full)
            a.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = (int)(Math.Cos(i * 0.4) * (30 + i)), Z = (int)(Math.Sin(i * 0.4) * (30 + i)), Team = VillageRules.DefaultTeam });
        a.EnsureJobPriorities(VillageRules.DefaultTeam, JobRules.DefaultPriorities);
        var rng = new Random(3);
        for (int i = 0; i < 3000; i++)
        {
            double ang = rng.NextDouble() * Math.Tau, r = 8 + Math.Sqrt(rng.NextDouble()) * 70;
            a.SpawnWorker(VillageRules.DefaultTeam, Math.Cos(ang) * r, Math.Sin(ang) * r);
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 6 * 30; i++) // the idle grace
        {
            a.Changes.Now += 1 / 30.0;
            a.Tick(1 / 30.0);
        }
        a.UnitStats.ResetTotals();
        for (int i = 0; i < 10 * 30; i++)
        {
            a.Changes.Now += 1 / 30.0;
            a.Tick(1 / 30.0);
        }
        sw.Stop();
        long checks = a.UnitStats.BoardChecks;
        int auto = a.Units.All.Count(u => u.Auto);
        // Before 0.19 at most 64 per 0.5 s: 1 280 in 10 s (whether a job was found or not; jobs are limited by the store room).
        Assert.True(checks > 1600, $"{checks} job checks in 10 s ({auto} employed, {sw.ElapsedMilliseconds} ms)");
        Assert.True(auto > 300, $"{auto} employed");
    }

    static void ParallelRegionSave()
    {
        var changes = new WorldChanges(7) { Now = 100 };
        var ids = new List<ResourceId>();
        for (int i = 0; i < 120; i++)
        {
            var id = new ResourceId(ResourceKind.Tree, (i % 12) * 700 - 4000, (i / 12) * 700 - 3500);
            ids.Add(id);
            changes.ApplyState(id, new ResourceState(i % 5, 5, i % 2 == 0 ? NodeStatus.Active : NodeStatus.Depleted, 50 + i));
        }
        string dir = Path.Combine(Program.TempRoot, "parsave_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        changes.Save(dir);
        Assert.True(changes.LastError == null, "saved: " + changes.LastError);
        int files = Directory.GetFiles(dir).Length;
        Assert.True(files >= 60, $"many region files written ({files})");
        Assert.True(Directory.GetFiles(dir, "*.tmp").Length == 0, "no temp files left");
        var back = new WorldChanges(7);
        back.Load(dir);
        Assert.True(back.LastError == null, "loaded: " + back.LastError);
        for (int i = 0; i < ids.Count; i++)
            Assert.True(back.TryGet(ids[i], out var st) && st.Status == (i % 2 == 0 ? NodeStatus.Active : NodeStatus.Depleted) && st.MaxUnits == 5, $"state {i} restored");
        // Nothing dirty any more: a second save writes nothing and keeps the files.
        var stamp = Directory.GetFiles(dir).Max(f => File.GetLastWriteTimeUtc(f));
        changes.Save(dir);
        Assert.True(changes.LastError == null && Directory.GetFiles(dir).Max(f => File.GetLastWriteTimeUtc(f)) == stamp, "second save without changes writes nothing");
    }
}
