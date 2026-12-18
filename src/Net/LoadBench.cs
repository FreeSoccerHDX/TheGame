using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>
/// 0.19 load test (roadmap stage 47, docs/PERFORMANCE.md "0.19"): a reproducible headless authority
/// benchmark. Populates a world of a chosen size with N workers in camps of 50 (job board, storehouses,
/// gatherer huts, houses), M buildings, enemies, the world's NPC factions and events, then runs T
/// simulated seconds of authority ticks (60 a second) with the profiler on and reports median, p95
/// and p99 of the tick and of every profiler lap, memory, snapshot size and the time and size of
/// saving and loading the world state. Godot-free: the game runs it with --bench-load (real terrain
/// and resource nodes, src/Tour/BenchLoad.cs), the CoreTests run a short smoke with fake nodes.
/// </summary>
public static class LoadBench
{
    /// <summary>Workers per camp (one storehouse each).</summary>
    public const int CampSize = 50;
    /// <summary>Simulated network client (counts what a remote player would receive).</summary>
    public const int ClientNetId = 2;

    /// <summary>small (1 000 workers), large (10 000), huge (30 000 workers spread over a 100 000² world).</summary>
    public static readonly IReadOnlyList<LoadBenchPreset> Presets = new[]
    {
        new LoadBenchPreset("small", 10000, 1000, 120, 40, 20, 15),
        new LoadBenchPreset("large", 25000, 10000, 1000, 200, 20, 20),
        new LoadBenchPreset("huge", 100000, 30000, 3000, 400, 20, 20),
    };

    /// <summary>The preset with this name (case-insensitive) or null.</summary>
    public static LoadBenchPreset Preset(string name) =>
        Presets.FirstOrDefault(p => string.Equals(p.Name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Godot-free data loading (tools, CoreTests): the same files GameData.LoadAll reads, from a folder.</summary>
    public static void LoadData(string folder)
    {
        void L(string file, Action<string> load)
        {
            string path = Path.Combine(folder, file);
            if (File.Exists(path)) load(File.ReadAllText(path));
        }
        L("items.json", ItemDatabase.LoadFromJson);
        L("resources.json", ResourceDatabase.LoadFromJson);
        L("balancing.json", json => Balancing.Current = Balancing.FromJson(json));
        L("recipes.json", RecipeDatabase.LoadFromJson);
        L("buildings.json", BuildingDatabase.LoadFromJson);
        L("entities.json", EntityDatabase.LoadFromJson);
        L("ages.json", TechDatabase.LoadAgesFromJson);
        L("enemies.json", EnemyDatabase.LoadFromJson);
        L("troops.json", TroopDatabase.LoadFromJson); // 0.44
        L("caves.json", CaveDatabase.LoadFromJson);
        L("factions.json", FactionDatabase.LoadFromJson);
        L("events.json", EventDatabase.LoadFromJson);
        L("techs.json", TechDatabase.LoadTechsFromJson);
        L("attributes.json", AttributeDatabase.LoadFromJson);
        L("runes.json", RuneDatabase.LoadFromJson);
        L("equipment.json", EquipmentDatabase.LoadFromJson);
        L("skills.json", SkillDatabase.LoadFromJson);
    }

    // ---------------------------------------------------------------- population

    /// <summary>
    /// Spawns the population: the home camp (a tenth of the workers, at least 100, a town centre) near
    /// <paramref name="spawn"/>, the other camps on a jittered grid over the whole world (dry land
    /// between 2 and 40 m), a storehouse in each, a gatherer's hut in every fourth, houses up to the
    /// building budget; enemies in packs of four 60–120 m outside random far camps. The host stands at
    /// the home camp, the simulated client (<see cref="ClientNetId"/>) at the camp farthest away
    /// (a far corner of the world). Returns the layout.
    /// </summary>
    public static LoadBenchLayout Populate(GameAuthority a, LoadBenchOptions o, Func<double, double, float> height, (double X, double Z) spawn, Action<string> log = null, bool addPlayers = true)
    {
        long t0 = Stopwatch.GetTimestamp();
        var rng = new Random(o.Seed);
        int team = VillageRules.DefaultTeam;
        a.EnsureJobPriorities(team, JobRules.DefaultPriorities);
        double min = o.WorldMin + 200, max = o.WorldMin + o.WorldSize - 200;
        bool Dry(double x, double z)
        {
            if (x < min || z < min || x > max || z > max) return false;
            float h = height(x, z);
            return h >= 2f && h <= 40f;
        }
        (double X, double Z)? FindDry(double x, double z, double search)
        {
            for (double r = 0; r <= search; r += Math.Max(10, search / 12))
            {
                int n = r == 0 ? 1 : 12;
                for (int i = 0; i < n; i++)
                {
                    double ang = i * Math.Tau / n + r * 0.013, cx = x + Math.Cos(ang) * r, cz = z + Math.Sin(ang) * r;
                    if (Dry(cx, cz) && Dry(cx + 12, cz + 12) && Dry(cx - 12, cz - 12)) return (cx, cz);
                }
            }
            return null;
        }

        int near = Math.Min(o.Workers, Math.Max(100, o.Workers / 10));
        var home = FindDry(spawn.X + 12, spawn.Z + 10, 300) ?? spawn;
        var camps = new List<LoadBenchCamp> { new(home.X, home.Z, near) };
        int rest = o.Workers - near;
        int farCamps = (rest + CampSize - 1) / CampSize;
        if (farCamps > 0)
        {
            // Jittered grid over the world; the cells around the home camp stay empty (700 m).
            int side = (int)Math.Ceiling(Math.Sqrt(farCamps * 1.6));
            double cell = (max - min) / side;
            var cells = new List<(double X, double Z)>();
            for (int gz = 0; gz < side; gz++)
            for (int gx = 0; gx < side; gx++)
            {
                double cx = min + (gx + 0.2 + rng.NextDouble() * 0.6) * cell, cz = min + (gz + 0.2 + rng.NextDouble() * 0.6) * cell;
                if (Math.Abs(cx - home.X) < 700 && Math.Abs(cz - home.Z) < 700) continue;
                cells.Add((cx, cz));
            }
            // Shuffle (deterministic), then take dry spots until every worker has a camp.
            for (int i = cells.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (cells[i], cells[j]) = (cells[j], cells[i]);
            }
            foreach (var c in cells)
            {
                if (rest <= 0) break;
                if (FindDry(c.X, c.Z, Math.Min(cell * 0.35, 400)) is not { } spot) continue;
                int n = Math.Min(CampSize, rest);
                camps.Add(new LoadBenchCamp(spot.X, spot.Z, n));
                rest -= n;
            }
        }

        // Not enough dry spots: the rest joins the far camps (round robin).
        for (int i = 1; rest > 0 && camps.Count > 1; i = i % (camps.Count - 1) + 1)
        {
            int n = Math.Min(CampSize / 5, rest);
            camps[i] = camps[i] with { Workers = camps[i].Workers + n };
            rest -= n;
        }
        if (rest > 0) camps[0] = camps[0] with { Workers = camps[0].Workers + rest };

        // Buildings: town centre at home, a storehouse per far camp, a gatherer's hut in every fourth, then houses.
        int buildings = 0;
        a.EnsureTownCenter(team, home.X, home.Z);
        buildings++;
        for (int i = 1; i < camps.Count; i++)
        {
            var c = camps[i];
            a.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = (int)Math.Floor(c.X), Z = (int)Math.Floor(c.Z), Team = team });
            buildings++;
            if (i % 4 == 1)
            {
                a.Buildings.Add(new Building { Def = FoodRules.Gatherer, X = (int)Math.Floor(c.X) + 9, Z = (int)Math.Floor(c.Z) - 6, Team = team });
                buildings++;
            }
        }
        int ring = 0;
        while (buildings < o.Buildings && camps.Count > 0)
        {
            bool placed = false;
            for (int i = 0; i < camps.Count && buildings < o.Buildings; i++)
            {
                var c = camps[i];
                double ang = (ring * 7 + i) * 0.83, r = 24 + ring * 9;
                double x = c.X + Math.Cos(ang) * r, z = c.Z + Math.Sin(ang) * r;
                if (!Dry(x, z)) continue;
                a.Buildings.Add(new Building { Def = VillageRules.House, X = (int)Math.Floor(x), Z = (int)Math.Floor(z), Team = team });
                buildings++;
                placed = true;
            }
            if (!placed && ++ring > 40) break;
            ring++;
        }

        // 0.30 (stage 28): machine sites round robin over the camps (the home camp first: near the host, S1; the rest far, S2):
        // a furnace with stone and charcoal, a saw with wood, and a wood generator, a pole and a lamp (a small power network).
        int sites = o.MachineSitesOrDefault;
        for (int k = 0; k < sites && camps.Count > 0; k++)
        {
            var c = camps[k % camps.Count];
            int ring2 = k / camps.Count;
            int mx = (int)Math.Floor(c.X) - 30 - ring2 * 12, mz = (int)Math.Floor(c.Z) + 20;
            var furnace = a.Buildings.Add(new Building { Def = "building.furnace", X = mx, Z = mz, Team = team });
            var saw = a.Buildings.Add(new Building { Def = "building.saw", X = mx + 4, Z = mz, Team = team });
            var gen = a.Buildings.Add(new Building { Def = PowerRules.BurnerGenerator, X = mx, Z = mz + 4, Team = team, Storage = new List<SlotData>() });
            a.Buildings.Add(new Building { Def = PowerRules.Pole, X = mx + 2, Z = mz + 4, Team = team });
            a.Buildings.Add(new Building { Def = PowerRules.Lamp, X = mx + 3, Z = mz + 4, Team = team });
            buildings += 5;
            if (BuildingDatabase.Get("building.furnace") == null) continue; // data without machines (smoke tests)
            a.InsertInto(furnace, "item.stone", 200);
            a.InsertInto(furnace, "item.charcoal", 50);
            a.InsertInto(saw, "item.wood", 100);
            a.InsertInto(gen, "item.sticks", 50); // 15 s each: several burn in a run
        }

        // Workers (spread a little around each camp).
        int workers = 0;
        foreach (var c in camps)
        {
            for (int i = 0; i < c.Workers; i++)
            {
                double ang = rng.NextDouble() * Math.Tau, r = 3 + rng.NextDouble() * 14;
                if (a.SpawnWorker(team, c.X + 2 + Math.Cos(ang) * r, c.Z + 2 + Math.Sin(ang) * r) > 0) workers++;
            }
        }

        // Enemies in packs of four outside far camps (none at the players' camps).
        int enemies = 0;
        var kinds = new[] { "wolf", "bandit" }.Where(k => EnemyDatabase.Get(k) != null).ToArray();
        if (kinds.Length > 0 && camps.Count > 2)
        {
            for (int k = 0; enemies < o.Enemies && k < o.Enemies * 4; k++)
            {
                var c = camps[1 + rng.Next(camps.Count - 2)];
                double ang = rng.NextDouble() * Math.Tau, r = 60 + rng.NextDouble() * 60;
                double ex = c.X + Math.Cos(ang) * r, ez = c.Z + Math.Sin(ang) * r;
                if (!Dry(ex, ez)) continue;
                for (int i = 0; i < 4 && enemies < o.Enemies; i++)
                    if (a.SpawnEnemy(kinds[(k + i) % kinds.Length], ex + i * 1.5, ez + i, ex, ez) > 0) enemies++;
            }
        }

        // Players: the host at home, the simulated client at the camp farthest away.
        var far = camps.OrderByDescending(c => (c.X - home.X) * (c.X - home.X) + (c.Z - home.Z) * (c.Z - home.Z)).First();
        if (addPlayers) // a dedicated server (MP load test) has its real guests instead
        {
            a.AddPlayer(NetConst.HostNetId, null, home.X - 6, home.Z - 6);
            a.AddPlayer(ClientNetId, null, far.X - 6, far.Z - 6);
        }
        int settlements = 0;
        if (o.Factions && a.Settlements != null)
        {
            a.FactionRaids = true;
            a.EnsureFactionStates();
            settlements = a.Settlements.Sites.Count;
        }
        a.RandomEvents = o.Events;
        double ms = Ms(Stopwatch.GetTimestamp() - t0);
        var layout = new LoadBenchLayout(camps, home, (far.X, far.Z), workers, buildings, enemies, settlements, ms);
        log?.Invoke(Inv($"[bench-load] populated: {workers} workers in {camps.Count} camps, {a.Buildings.All.Count} buildings, {enemies} enemies, {settlements} settlements; home ({home.X:0}, {home.Z:0}), client at ({far.X:0}, {far.Z:0}); {ms:0} ms"));
        return layout;
    }

    // ---------------------------------------------------------------- run

    /// <summary>
    /// Populates (if <paramref name="layout"/> is null), warms up, runs the measured ticks and measures
    /// snapshot, memory and save/load. The authority must have its stores set (Units, Village, Tech,
    /// FactionStates, WorldEvents, Buildings) and its Sink (a counting sink is put in front of it).
    /// </summary>
    public static LoadBenchResult Run(GameAuthority a, LoadBenchOptions o, Func<double, double, float> height, (double X, double Z) spawn,
        Action<string> log = null, LoadBenchLayout layout = null, double generationMs = 0)
    {
        var sink = new CountingSink { Inner = a.Sink, ClientId = ClientNetId };
        a.Sink = sink;
        a.FarSimEnabled = o.FarSim; // 0.30 (stage 28)
        layout ??= Populate(a, o, height, spawn, log);
        // 0.20: the simulated client is a guest with an interest area (what a network server would send it).
        if (a.TryGetPosition(ClientNetId, out _, out _))
        {
            a.JoinSnapshot(ClientNetId);
            sink.Authority = a;
        }
        var result = new LoadBenchResult
        {
            Preset = o.Name, WorldSize = o.WorldSize, Seed = o.Seed, Seconds = o.Seconds, WarmupSeconds = o.Warmup,
            Workers = layout.Workers, Camps = layout.Camps.Count, Buildings = a.Buildings.All.Count, Enemies = layout.Enemies,
            Settlements = layout.Settlements, EventsOn = o.Events, GenerationMs = Math.Round(generationMs, 1), PopulateMs = Math.Round(layout.Ms, 1),
            ClientX = Math.Round(layout.Client.X), ClientZ = Math.Round(layout.Client.Z),
            Machine = Inv($"{Environment.ProcessorCount} threads, {Environment.OSVersion}, .NET {Environment.Version}"),
            StartedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        };
        const double dt = 1.0 / 60.0;
        bool wasOn = Profiler.Enabled;
        Profiler.SetEnabled(true);
        try
        {
            // Warm-up: JIT, first paths, node lists, coarse caches, serializer start-up of every event type.
            sink.Count = true;
            int warm = Math.Max(1, (int)Math.Round(o.Warmup / dt));
            var eventIds = EventDatabase.All.Where(e => e.Random).Select(e => e.Id).ToList();
            int fired = 0;
            for (int i = 0; i < warm; i++) Step(a, dt, i, eventIds, o, ref fired);
            a.UnitStats.ResetTotals();
            sink.Reset();
            // 0.30 (stage 28): machine units and generator fuel of the measured run (far ones brought up to date at both ends).
            a.FlushFarBuildings();
            int units0 = MachineUnits(a), fuel = 0;
            Action<Building, string> burnt = (b, item) => fuel++;
            a.FuelBurned += burnt;
            long steps0 = a.FarStats.NearSteps + a.FarStats.CoarseSteps + a.FarStats.SubSteps;

            int n = Math.Max(1, (int)Math.Round(o.Seconds / dt));
            var total = new double[n];
            var sections = new Dictionary<string, double[]>();
            var depth = new Dictionary<string, int>();
            int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
            long run0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++)
            {
                long t = Stopwatch.GetTimestamp();
                Step(a, dt, warm + i, eventIds, o, ref fired);
                total[i] = Ms(Stopwatch.GetTimestamp() - t);
                foreach (var s in Profiler.Tick.Sections)
                {
                    if (!sections.TryGetValue(s.Name, out var arr)) sections[s.Name] = arr = new double[n];
                    arr[i] = Profiler.Tick.NewestMs(s);
                    depth[s.Name] = s.Depth;
                }
            }
            double wall = Ms(Stopwatch.GetTimestamp() - run0) / 1000.0;
            result.WallSeconds = Math.Round(wall, 2);
            result.Gc = Inv($"{GC.CollectionCount(0) - gc0}/{GC.CollectionCount(1) - gc1}/{GC.CollectionCount(2) - gc2}");
            result.Tick = Stats("tick", total, 0);
            result.SlowestTicks = total.Select((v, i) => (v, i)).OrderByDescending(t => t.v).Take(5)
                .Select(t => Inv($"#{t.i} {t.v:0.00} ms ({TopSection(sections, t.i)})")).ToList();
            result.Sections = sections.Select(kv => Stats(kv.Key, kv.Value, depth[kv.Key]))
                .Where(s => s.MaxMs > 0).OrderByDescending(s => s.AvgMs).ToList();
            result.EventsFired = fired;
            var us = a.UnitStats;
            double sec = Math.Max(1e-9, o.Seconds);
            result.Units = new LoadBenchUnits
            {
                Active = us.ActiveUnits, Coarse = us.CoarseUnits, PathSearchesPerSecond = Math.Round(us.PathSearches / sec, 1),
                SearchMsPerSecond = R2(us.SearchMs / sec), ActiveMsPerSecond = R2(us.ActiveMs / sec), CoarseMsPerSecond = R2(us.CoarseMs / sec),
                SeparateMsPerSecond = R2(us.SeparateMs / sec), NetMsPerSecond = R2(us.NetMs / sec), JobsMsPerSecond = R2(us.JobsMs / sec),
                BoardMsPerSecond = R2(us.BoardMs / sec), BoardChecksPerSecond = Math.Round(us.BoardChecks / sec, 1),
                Resting = a.Units.All.Count(u => u.Resting),
                Auto = a.Units.All.Count(u => u.Auto),
                Orders = a.Units.All.GroupBy(u => u.Order.ToString()).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
            };
            a.FlushFarBuildings();
            a.FuelBurned -= burnt;
            result.FarSim = o.FarSim;
            result.MachineSites = o.MachineSitesOrDefault;
            result.MachineUnits = MachineUnits(a) - units0;
            result.GeneratorFuelBurned = fuel;
            result.FarBuildings = a.FarStats.Far;
            result.NearBuildings = a.FarStats.Near;
            result.MachineStepsPerSecond = Math.Round((a.FarStats.NearSteps + a.FarStats.CoarseSteps + a.FarStats.SubSteps - steps0) / sec, 1);
            result.NetBytesPerSecond = Math.Round(sink.Bytes / sec);
            result.NetEventsPerSecond = Math.Round(sink.Events / sec, 1);
            result.NetBroadcastsPerSecond = Math.Round(sink.Broadcasts / sec, 1);
        }
        finally
        {
            Profiler.SetEnabled(wasOn);
            sink.Count = false;
        }

        // Snapshot (what a joining client gets).
        long s0 = Stopwatch.GetTimestamp();
        var snap = a.Snapshot();
        int snapBytes = NetCodec.Encode(new WelcomeMsg(ClientNetId, "bench", null, snap, null, null, 0)).Length;
        result.SnapshotMs = R2(Ms(Stopwatch.GetTimestamp() - s0));
        result.SnapshotBytes = snapBytes;
        log?.Invoke(SnapshotParts(snap)); // 0.20 interest: what the Welcome is made of
        if (sink.Authority != null) // 0.20: the Welcome of the simulated client (its interest area only)
        {
            var areaSnap = a.JoinSnapshot(ClientNetId);
            result.AreaSnapshotBytes = NetCodec.Encode(new WelcomeMsg(ClientNetId, "bench", null, areaSnap, null, null, 0)).Length;
            log?.Invoke(SnapshotParts(areaSnap).Replace("snapshot parts:", "area snapshot parts:"));
        }

        // Memory.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        result.ManagedMb = Math.Round(GC.GetTotalMemory(true) / 1048576.0, 1);
        result.WorkingSetMb = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1048576.0);

        // Save and load the world state (the stores SaveSystem writes).
        string folder = o.SaveFolder ?? Path.Combine(Path.GetTempPath(), "gw_loadbench_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            SaveLoad(a, folder, result, () =>
            {
                a.Changes.Now += 1.0 / 60.0;
                a.Tick(1.0 / 60.0);
            });
        }
        catch (Exception e)
        {
            result.SaveError = e.Message;
        }
        finally
        {
            if (!o.KeepSave)
                try { Directory.Delete(folder, true); } catch (Exception) { /* temp folder */ }
        }
        result.Summary = Summary(result);
        return result;
    }

    /// <summary>0.30: units finished by all machines so far (MachineState.Produced).</summary>
    static int MachineUnits(GameAuthority a)
    {
        int n = 0;
        foreach (var b in a.Buildings.All) n += b.Machine?.Produced ?? 0;
        return n;
    }

    static string TopSection(Dictionary<string, double[]> sections, int i)
    {
        string best = "?";
        double ms = -1;
        foreach (var (name, arr) in sections)
            if (arr[i] > ms && !name.Contains('.')) (best, ms) = (name, arr[i]);
        return Inv($"{best} {ms:0.00}");
    }

    static void Step(GameAuthority a, double dt, int i, List<string> eventIds, LoadBenchOptions o, ref int fired)
    {
        a.Changes.Now += dt;
        // Events: one every 15 simulated seconds on top of the random rolls (round robin over the random events).
        if (o.Events && eventIds.Count > 0 && i % 900 == 450)
        {
            if (a.FireEvent(eventIds[fired % eventIds.Count]) != null) fired++;
        }
        a.Tick(dt);
    }

    /// <summary>
    /// 0.20: saves like the game does — capture on this ("main") thread, write on the background <see cref="SaveWriter"/>
    /// while <paramref name="tick"/> keeps the simulation running — then loads and checks the counts of the capture moment.
    /// </summary>
    static void SaveLoad(GameAuthority a, string folder, LoadBenchResult r, Action tick)
    {
        string chunks = Path.Combine(folder, "chunks"), entities = Path.Combine(folder, "entities");
        Directory.CreateDirectory(chunks);
        Directory.CreateDirectory(entities);
        long t0 = Stopwatch.GetTimestamp();
        var batch = new SaveBatch(folder, "bench");
        batch.AddRange(a.Changes.CaptureSave(chunks));
        batch.Add(a.Piles.CaptureSave(entities));
        batch.Add(a.Buildings.CaptureSave(entities));
        batch.Add(a.Units.CaptureSave(entities));
        batch.Add(a.Village?.CaptureSave(entities));
        batch.Add(a.Tech?.CaptureSave(entities));
        batch.Add(a.FactionStates?.CaptureSave(entities));
        batch.Add(a.WorldEvents?.CaptureSave(entities));
        r.SaveCaptureMs = R2(Ms(Stopwatch.GetTimestamp() - t0));
        int nodes0 = a.Changes.Count, piles0 = a.Piles.All.Count, buildings0 = a.Buildings.All.Count, units0 = a.Units.Count, factions0 = a.FactionStates?.Count ?? 0;

        var writer = new SaveWriter();
        writer.Enqueue(batch);
        int ticks = 0;
        double maxTick = 0;
        while (writer.Busy) // the game goes on while the files are written
        {
            long k = Stopwatch.GetTimestamp();
            tick?.Invoke();
            maxTick = Math.Max(maxTick, Ms(Stopwatch.GetTimestamp() - k));
            ticks++;
        }
        writer.WaitIdle();
        r.SaveMs = R2(Ms(Stopwatch.GetTimestamp() - t0));
        r.SaveWriteMs = R2(writer.Last?.WriteMs ?? 0);
        r.SaveTicksDuringWrite = ticks;
        r.SaveMaxTickMs = R2(maxTick);
        if (writer.Last?.Ok != true) r.SaveError = writer.Last?.Error ?? "not written";
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => new FileInfo(f)).ToList();
        r.SaveBytes = files.Sum(f => f.Length);
        r.SaveFiles = files.Count;
        r.SaveLargest = files.OrderByDescending(f => f.Length).Take(4).Select(f => Inv($"{f.Name} {f.Length / 1024.0:0} KB")).ToList();

        long l0 = Stopwatch.GetTimestamp();
        var changes = new WorldChanges(a.Changes.Seed);
        changes.Load(chunks);
        var piles = new PileStore();
        piles.Load(entities);
        var buildings = new BuildingStore();
        buildings.Load(entities);
        var units = new UnitStore();
        units.Load(entities);
        var village = new VillageStore();
        village.Load(entities);
        var tech = new TechStore();
        tech.Load(entities);
        var factions = new FactionStore();
        factions.Load(entities);
        var events = new WorldEventStore();
        events.Load(entities);
        r.LoadMs = R2(Ms(Stopwatch.GetTimestamp() - l0));
        // Counts of the capture moment (the simulation ran on during the write). Nodes: the region files hold the
        // nodes of the regions changed so far; all regions were dirty since the start, so every node is in them.
        r.LoadVerified = changes.Count == nodes0 && piles.All.Count == piles0 && buildings.All.Count == buildings0
                         && units.Count == units0 && factions.Count == factions0 && r.SaveError == null;
        if (!r.LoadVerified)
            r.SaveError ??= Inv($"loaded counts differ: nodes {changes.Count}/{nodes0}, piles {piles.All.Count}/{piles0}, buildings {buildings.All.Count}/{buildings0}, units {units.Count}/{units0}, factions {factions.Count}/{factions0}");
    }

    // ---------------------------------------------------------------- statistics and output

    /// <summary>Value at quantile <paramref name="p"/> (0..1, nearest rank) of ascending <paramref name="sorted"/>; 0 when empty.</summary>
    public static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted == null || sorted.Count == 0) return 0;
        int i = (int)Math.Ceiling(Math.Clamp(p, 0, 1) * sorted.Count) - 1;
        return sorted[Math.Clamp(i, 0, sorted.Count - 1)];
    }

    /// <summary>Median, p95, p99, average and maximum of the samples (milliseconds).</summary>
    public static LoadBenchStat Stats(string name, IReadOnlyList<double> values, int depth = 0)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return new LoadBenchStat
        {
            Name = name, Depth = depth,
            MedianMs = R3(Percentile(sorted, 0.5)), P95Ms = R3(Percentile(sorted, 0.95)), P99Ms = R3(Percentile(sorted, 0.99)),
            AvgMs = R3(sorted.Count == 0 ? 0 : sorted.Average()), MaxMs = R3(sorted.Count == 0 ? 0 : sorted[^1]),
        };
    }

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string ToJson(LoadBenchResult r) => JsonSerializer.Serialize(r, JsonOptions);

    public static LoadBenchResult FromJson(string json) => JsonSerializer.Deserialize<LoadBenchResult>(json, JsonOptions);

    /// <summary>One CSV row per section (preset, section, depth, median, p95, p99, avg, max), the tick first.</summary>
    public static string ToCsv(LoadBenchResult r)
    {
        var sb = new StringBuilder("preset,workers,world,section,depth,median_ms,p95_ms,p99_ms,avg_ms,max_ms\n");
        foreach (var s in new[] { r.Tick }.Concat(r.Sections ?? new List<LoadBenchStat>()).Where(s => s != null))
            sb.Append(Inv($"{r.Preset},{r.Workers},{r.WorldSize},{s.Name},{s.Depth},{s.MedianMs},{s.P95Ms},{s.P99Ms},{s.AvgMs},{s.MaxMs}\n"));
        return sb.ToString();
    }

    /// <summary>Short German/English line: "Last/load huge: 30000 Arbeiter/workers … Takt/tick Median …".</summary>
    public static string Summary(LoadBenchResult r)
    {
        var top = (r.Sections ?? new List<LoadBenchStat>()).Where(s => s.Depth == 0).Take(3).Select(s => Inv($"{s.Name} {s.AvgMs:0.000}"));
        return Inv($"Last/load {r.Preset}: {r.Workers} Arbeiter/workers, {r.Buildings} Gebäude/buildings, {r.Enemies} Gegner/enemies, {r.Settlements} Siedlungen/settlements, Welt/world {r.WorldSize}² | ")
               + Inv($"Takt/tick Median/median {r.Tick?.MedianMs:0.000} ms, p95 {r.Tick?.P95Ms:0.000}, p99 {r.Tick?.P99Ms:0.000}, max {r.Tick?.MaxMs:0.00} | teuerste/top (Ø ms): {string.Join(", ", top)} | ")
               + Inv($"Speicher/memory {r.ManagedMb:0} MB verwaltet/managed, {r.WorkingSetMb:0} MB gesamt/working set | ")
               + Inv($"Speichern/save {r.SaveMs:0} ms {r.SaveBytes / 1048576.0:0.00} MB (Hauptthread/main thread {r.SaveCaptureMs:0.0} ms, Hintergrund/background {r.SaveWriteMs:0} ms), Laden/load {r.LoadMs:0} ms {(r.LoadVerified ? "ok" : "FEHLER/ERROR")} | Snapshot {r.SnapshotBytes / 1024.0:0} KB (Gast/guest {r.AreaSnapshotBytes / 1024.0:0} KB) | Netz/net {r.NetBytesPerSecond / 1024.0:0.0} KB/s | Maschinen/machines {r.MachineSites}×5 S2={(r.FarSim ? "an/on" : "aus/off")} fern/far {r.FarBuildings} Stück/units {r.MachineUnits} Brennstoff/fuel {r.GeneratorFuelBurned}");
    }

    /// <summary>0.20: compressed size of the big parts of a snapshot ("[bench-load] snapshot parts: nodes=.. KB ...").</summary>
    public static string SnapshotParts(WorldSnapshot s)
    {
        int Size(Action<WorldSnapshot> keep)
        {
            var part = new WorldSnapshot();
            keep(part);
            return NetCodec.Encode(new WelcomeMsg(0, "", null, part, null, null, 0)).Length;
        }
        int empty = Size(_ => { });
        double Kb(Action<WorldSnapshot> keep) => Math.Round(Math.Max(0, Size(keep) - empty) / 1024.0, 1);
        return Inv($"[bench-load] snapshot parts: nodes={Kb(p => p.Nodes = s.Nodes)} KB ({s.Nodes.Count}) piles={Kb(p => p.Piles = s.Piles)} KB ({s.Piles.Count}) buildings={Kb(p => p.Buildings = s.Buildings)} KB ({s.Buildings.Count}) units={Kb(p => p.Units = s.Units)} KB ({s.Units.Count}) terrain={Kb(p => p.Terrain = s.Terrain)} KB factions={Kb(p => p.Factions = s.Factions)} KB events={Kb(p => p.WorldEvents = s.WorldEvents)} KB village={Kb(p => p.Village = s.Village)} KB tech={Kb(p => p.Tech = s.Tech)} KB caves={Kb(p => p.Caves = s.Caves)} KB");
    }

    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    static double R2(double v) => Math.Round(v, 2);
    static double R3(double v) => Math.Round(v, 3);
    static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>Counts what the simulated client would receive (encoded like the server does) and passes everything on.</summary>
    sealed class CountingSink : IEventSink
    {
        public IEventSink Inner;
        public int ClientId;
        /// <summary>0.20: counts broadcasts only when the client's interest area wants them (null = all).</summary>
        public GameAuthority Authority;
        public bool Count;
        public long Bytes, Events, Broadcasts;

        public void Reset() => Bytes = Events = Broadcasts = 0;

        void Measure(GameEvent e)
        {
            if (!Count) return;
            Bytes += NetCodec.Encode(new EventMsg(e)).Length;
            Events++;
        }

        public void Send(int netId, GameEvent e)
        {
            Inner?.Send(netId, e);
            if (netId == ClientId) Measure(e);
        }

        public void Broadcast(GameEvent e)
        {
            Inner?.Broadcast(e);
            if (Count) Broadcasts++;
            if (Authority == null || Authority.Wants(ClientId, Authority.ScopeOf(e))) Measure(e);
        }
    }
}

/// <summary>A load test preset: world edge (m), workers, buildings, enemies, measured and warm-up seconds (simulated).</summary>
public sealed record LoadBenchPreset(string Name, int WorldSize, int Workers, int Buildings, int Enemies, double Seconds, double Warmup);

/// <summary>Settings of one load test run (a preset plus overrides).</summary>
public sealed class LoadBenchOptions
{
    public string Name = "custom";
    public int WorldSize = 10000;
    /// <summary>World coordinate of the west/north edge (WorldGenerator.MinX).</summary>
    public double WorldMin;
    public int Workers = 1000;
    public int Buildings = 100;
    public int Enemies = 40;
    public double Seconds = 20;
    public double Warmup = 15;
    public int Seed = 4242;
    public bool Factions = true;
    public bool Events = true;
    /// <summary>0.30 (stage 28): machine sites (furnace, saw, wood generator, pole, lamp; filled for the whole run), -1 = preset default.</summary>
    public int MachineSites = -1;
    /// <summary>0.30: far machines, stations, power networks and millers run coarsely (S2); false = S1 everywhere (--no-farsim).</summary>
    public bool FarSim = true;
    /// <summary>Folder for the save test (default: a temporary folder, deleted afterwards unless <see cref="KeepSave"/>).</summary>
    public string SaveFolder;
    public bool KeepSave;

    public static LoadBenchOptions From(LoadBenchPreset p) => new()
    {
        Name = p.Name, WorldSize = p.WorldSize, Workers = p.Workers, Buildings = p.Buildings, Enemies = p.Enemies,
        Seconds = p.Seconds, Warmup = p.Warmup,
    };

    /// <summary>0.30: machine sites of this run (MachineSites, or one per 25 planned buildings, at least 2).</summary>
    public int MachineSitesOrDefault => MachineSites >= 0 ? MachineSites : Math.Max(2, Buildings / 25);
}

public sealed record LoadBenchCamp(double X, double Z, int Workers);

/// <summary>What <see cref="LoadBench.Populate"/> placed.</summary>
public sealed record LoadBenchLayout(List<LoadBenchCamp> Camps, (double X, double Z) Home, (double X, double Z) Client,
    int Workers, int Buildings, int Enemies, int Settlements, double Ms);

/// <summary>Statistics of one profiler section (or the whole tick) over the measured ticks.</summary>
public sealed class LoadBenchStat
{
    public string Name { get; set; }
    public int Depth { get; set; }
    public double MedianMs { get; set; }
    public double P95Ms { get; set; }
    public double P99Ms { get; set; }
    public double AvgMs { get; set; }
    public double MaxMs { get; set; }
}

public sealed class LoadBenchUnits
{
    public int Active { get; set; }
    public int Coarse { get; set; }
    public double PathSearchesPerSecond { get; set; }
    public double SearchMsPerSecond { get; set; }
    public double ActiveMsPerSecond { get; set; }
    public double CoarseMsPerSecond { get; set; }
    public double SeparateMsPerSecond { get; set; }
    public double NetMsPerSecond { get; set; }
    public double JobsMsPerSecond { get; set; }
    public double BoardMsPerSecond { get; set; }
    public double BoardChecksPerSecond { get; set; }
    public int Resting { get; set; }
    public int Auto { get; set; }
    public Dictionary<string, int> Orders { get; set; }
}

/// <summary>Machine-readable result of a load test (JSON, docs/PERFORMANCE.md).</summary>
public sealed class LoadBenchResult
{
    public string Preset { get; set; }
    public int WorldSize { get; set; }
    public int Seed { get; set; }
    public double Seconds { get; set; }
    public double WarmupSeconds { get; set; }
    public double WallSeconds { get; set; }
    public int Workers { get; set; }
    public int Camps { get; set; }
    public int Buildings { get; set; }
    public int Enemies { get; set; }
    public int Settlements { get; set; }
    public bool EventsOn { get; set; }
    public int EventsFired { get; set; }
    public double ClientX { get; set; }
    public double ClientZ { get; set; }
    public double GenerationMs { get; set; }
    public double PopulateMs { get; set; }
    public LoadBenchStat Tick { get; set; }
    public List<LoadBenchStat> Sections { get; set; }
    public List<string> SlowestTicks { get; set; }
    public LoadBenchUnits Units { get; set; }
    public string Gc { get; set; }
    public double NetBytesPerSecond { get; set; }
    public double NetEventsPerSecond { get; set; }
    public double NetBroadcastsPerSecond { get; set; }
    public int SnapshotBytes { get; set; }
    /// <summary>0.20: Welcome of the simulated client with its interest area (bytes).</summary>
    public int AreaSnapshotBytes { get; set; }
    public double SnapshotMs { get; set; }
    public double ManagedMb { get; set; }
    public double WorkingSetMb { get; set; }
    /// <summary>Capture plus background write (wall time until the files are on disk).</summary>
    public double SaveMs { get; set; }
    /// <summary>0.20: main-thread part of the save (capture), the only stall the game sees.</summary>
    public double SaveCaptureMs { get; set; }
    /// <summary>0.20: background write (temp files, validation, replace).</summary>
    public double SaveWriteMs { get; set; }
    /// <summary>0.20: simulation ticks that ran on the main thread during the background write, and the longest.</summary>
    public int SaveTicksDuringWrite { get; set; }
    public double SaveMaxTickMs { get; set; }
    public long SaveBytes { get; set; }
    public int SaveFiles { get; set; }
    public List<string> SaveLargest { get; set; }
    public double LoadMs { get; set; }
    public bool LoadVerified { get; set; }
    public string SaveError { get; set; }
    public string Machine { get; set; }
    public string StartedUtc { get; set; }
    /// <summary>0.30 (stage 28): far simulation on, machine sites, units the machines finished and generator fuel burnt in the measured run.</summary>
    public bool FarSim { get; set; }
    public int MachineSites { get; set; }
    public int MachineUnits { get; set; }
    public int GeneratorFuelBurned { get; set; }
    /// <summary>0.30: machines and stations running coarsely / fully at the end, and their (sub-)steps per second.</summary>
    public int FarBuildings { get; set; }
    public int NearBuildings { get; set; }
    public double MachineStepsPerSecond { get; set; }
    public string Summary { get; set; }
}
