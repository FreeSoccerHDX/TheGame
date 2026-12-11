using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// Unit benchmark (0.12, docs/PERFORMANCE.md).
//
//   --bench-units=N [--bench-seconds=S] [--bench-seed=TEXT] [--bench-warmup=SECONDS (default 30, simulated)]
//       Authority only (use with Godot's --headless): a 10 x 10 km world, the hero at the spawn,
//       N workers (a tenth, at least 100, in a camp next to the hero, the rest in camps of 50 spread
//       over the map far away from every player) gathering wood and stone or walking; S seconds of
//       simulated play at 60 ticks a second. A simulated network client stands next to the hero:
//       every event it would receive is encoded (NetCodec) and counted.
//   --bench-units=N --bench-render [--bench-seconds=S] --saves=DIR --settings=FILE
//       The same in the real game (new world, picture, terrain streaming, unit view); measures frames.
//
// Prints one line: "[bench] units=N mode=... tick avg/p95/max ms ... frame avg/p95 ms, fps, path
// searches/s, memory, net bytes/s, snapshot size/time", then quits.
//   --bench-jobs (headless): no orders; the job board employs the workers (town centre, storehouses, gatherers).
//   --bench-render also takes --bench-warmup (real seconds, default 10) and --bench-shot=FILE.png.
//
// Tour step TourManyGnomes (bench-lite): 500 gatherers around the hero for a few seconds.
public partial class Main
{
    /// <summary>Counts what a simulated remote client next to the hero would receive (encoded like NetServer does).</summary>
    sealed class BenchSink : IEventSink
    {
        public IEventSink Inner;
        public int ClientId;
        public long Bytes, Events;
        public long EncodeTicks;
        public long Deposits, Delivered;
        public bool Count = true;

        void Measure(GameEvent e)
        {
            if (!Count) return;
            long t = Stopwatch.GetTimestamp();
            Bytes += NetCodec.Encode(new EventMsg(e)).Length;
            EncodeTicks += Stopwatch.GetTimestamp() - t;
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
            Measure(e);
        }
    }

    const int BenchClient = 2;

    sealed class BenchStats
    {
        public readonly List<double> Ticks = new();
        public readonly List<double> UnitTicks = new();
        public readonly List<double> Frames = new();
        public readonly List<double> ViewMs = new();
        public readonly List<double> DrawCalls = new();
    }

    static double Percentile(List<double> values, double p)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];
    }

    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    /// <summary>A spot near (x, z) on dry land with many trees around (searched in rings up to <paramref name="search"/> m).</summary>
    static (double X, double Z) BenchForest(GameAuthority a, WorldGenerator gen, double x, double z, double search)
    {
        (double X, double Z) best = (x, z);
        int bestTrees = -1;
        for (double r = 0; r <= search; r += 30)
        {
            int n = r == 0 ? 1 : (int)(Math.Tau * r / 40);
            for (int i = 0; i < n; i++)
            {
                double ang = i * Math.Tau / n, cx = x + Math.Cos(ang) * r, cz = z + Math.Sin(ang) * r;
                if (!gen.InBounds(cx, cz)) continue;
                float h = gen.Height(cx, cz);
                if (h < 1.5f || h > 40f) continue;
                int trees = a.Nodes.Near(cx, cz, 30).Count(t => t.Id.Kind == ResourceKind.Tree);
                if (trees > bestTrees)
                {
                    bestTrees = trees;
                    best = (cx, cz);
                }
            }
            if (bestTrees >= 25) break;
        }
        return best;
    }

    /// <summary>Idle bench units get a new walking order (every few seconds), so the paths keep coming.</summary>
    static void BenchKeepBusy(GameAuthority a, Random rng)
    {
        var idle = a.Units.All.Where(u => u.Order == UnitOrder.Idle).ToList();
        for (int k = 0; k < idle.Count; k += 20)
        {
            var g = idle.Skip(k).Take(20).ToList();
            double ang = rng.NextDouble() * Math.Tau, r = 15 + rng.NextDouble() * 30;
            a.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(g.Select(u => u.Id).ToList(), UnitOrder.Move, g[0].X + Math.Cos(ang) * r, g[0].Z + Math.Sin(ang) * r));
        }
    }

    /// <summary>Spawns the bench population: one camp next to the hero, the others far away. Returns the near camp (put the players there).</summary>
    /// <param name="jobs">
    /// --bench-jobs: no orders and no test hooks; the job board (default priorities) employs the idle
    /// workers: a town centre in the hero's camp, a storehouse in every far camp, a gatherer's hut in
    /// every fourth (real storage limits, carriers, resting).
    /// </param>
    static (double X, double Z) BenchSpawn(GameAuthority a, WorldGenerator gen, double hx, double hz, int count, int seed, bool jobs = false)
    {
        var rng = new Random(seed);
        var chests = new HashSet<long>();
        if (jobs) a.EnsureJobPriorities(VillageRules.DefaultTeam, JobRules.DefaultPriorities);
        else
        {
            a.DropOffOverride = b => chests.Contains(b.Id) || a.IsDropOff(b);
            a.DepositOverride = (team, item, n) => n;
        }
        if (a.Sink is BenchSink bsink) a.UnitDeposited += (_, _, _, got) =>
        {
            if (!bsink.Count) return;
            bsink.Deposits++;
            bsink.Delivered += got;
        };
        int near = Math.Min(count, Math.Max(100, count / 10));
        var home = BenchForest(a, gen, hx + 12, hz + 10, 240);
        var camps = new List<(double X, double Z, int Count)> { (home.X, home.Z, near) };
        int rest = count - near;
        // Far camps on a ring grid from 700 m outwards (the hero's area stays empty).
        double ring = 700;
        while (rest > 0 && ring < 4500)
        {
            int around = (int)(Math.Tau * ring / 260);
            for (int i = 0; i < around && rest > 0; i++)
            {
                double ang = i * Math.Tau / around + ring * 0.01;
                double cx = hx + Math.Cos(ang) * ring, cz = hz + Math.Sin(ang) * ring;
                if (!gen.InBounds(cx, cz)) continue;
                float h = gen.Height(cx, cz);
                if (h < 2f || h > 40f) continue;
                int n = Math.Min(50, rest);
                var spot = BenchForest(a, gen, cx, cz, 90);
                camps.Add((spot.X, spot.Z, n));
                rest -= n;
            }
            ring += 260;
        }
        int spawned = 0, campNo = 0;
        foreach (var (cx, cz, n) in camps)
        {
            if (jobs)
            {
                if (campNo == 0) a.EnsureTownCenter(VillageRules.DefaultTeam, cx, cz);
                else a.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = (int)Math.Floor(cx), Z = (int)Math.Floor(cz), Team = VillageRules.DefaultTeam });
                if (campNo % 4 == 1) a.Buildings.Add(new Building { Def = FoodRules.Gatherer, X = (int)Math.Floor(cx) + 9, Z = (int)Math.Floor(cz) - 6, Team = VillageRules.DefaultTeam });
            }
            else
            {
                var chest = a.Buildings.Add(new Building { Def = "building.chest", X = (int)Math.Floor(cx), Z = (int)Math.Floor(cz) });
                chests.Add(chest.Id);
            }
            campNo++;
            var nodes = a.Nodes.Near(cx, cz, 45).Where(t => !a.Changes.IsDepleted(t.Id)).ToList();
            var trees = nodes.Where(t => t.Id.Kind == ResourceKind.Tree).OrderBy(t => (t.Facts.X - cx) * (t.Facts.X - cx) + (t.Facts.Z - cz) * (t.Facts.Z - cz)).ToList();
            var rocks = nodes.Where(t => t.Id.Kind == ResourceKind.Rock).OrderBy(t => (t.Facts.X - cx) * (t.Facts.X - cx) + (t.Facts.Z - cz) * (t.Facts.Z - cz)).ToList();
            var ids = new List<long>();
            for (int i = 0; i < n; i++)
            {
                double ang = rng.NextDouble() * Math.Tau, r = 3 + rng.NextDouble() * 14;
                long id = a.SpawnWorker(1, cx + 2 + Math.Cos(ang) * r, cz + 2 + Math.Sin(ang) * r);
                if (id > 0) ids.Add(id);
            }
            spawned += ids.Count;
            if (jobs) continue; // the job board gives them work
            // 60 % wood, 25 % stone, 15 % walking around (in groups of up to 20 per order).
            int wood = (int)(ids.Count * 0.6), stone = (int)(ids.Count * 0.25);
            void Orders(List<long> group, Func<List<long>, int, UnitOrderCommand> make)
            {
                for (int k = 0; k < group.Count; k += 20)
                    a.OrderUnits(NetConst.HostNetId, make(group.Skip(k).Take(20).ToList(), k / 20));
            }
            var w = ids.Take(wood).ToList();
            var s = ids.Skip(wood).Take(stone).ToList();
            var m = ids.Skip(wood + stone).ToList();
            if (trees.Count > 0) Orders(w, (g, k) => { var t = trees[(k * 7) % trees.Count]; return new UnitOrderCommand(g, UnitOrder.Gather, t.Facts.X, t.Facts.Z, t.Id); });
            else m.AddRange(w);
            if (rocks.Count > 0) Orders(s, (g, k) => { var t = rocks[(k * 3) % rocks.Count]; return new UnitOrderCommand(g, UnitOrder.Gather, t.Facts.X, t.Facts.Z, t.Id); });
            else m.AddRange(s);
            Orders(m, (g, k) =>
            {
                double ang = rng.NextDouble() * Math.Tau, r = 25 + rng.NextDouble() * 35;
                return new UnitOrderCommand(g, UnitOrder.Move, cx + Math.Cos(ang) * r, cz + Math.Sin(ang) * r);
            });
        }
        GD.Print(Inv($"[bench] spawned {spawned} workers in {camps.Count} camps ({near} in the hero's camp at ({home.X:0}, {home.Z:0}))"));
        return home;
    }

    static (double Ms, int Bytes) BenchSnapshot(GameAuthority a)
    {
        long t = Stopwatch.GetTimestamp();
        var snap = a.Snapshot();
        int bytes = NetCodec.Encode(new WelcomeMsg(BenchClient, "bench", null, snap, null, null, 0)).Length;
        double ms = Ms(Stopwatch.GetTimestamp() - t);
        int units = NetCodec.Encode(new WelcomeMsg(BenchClient, "bench", null, new WorldSnapshot { Units = snap.Units }, null, null, 0)).Length;
        GD.Print(Inv($"[bench] snapshot: {snap.Units.Count} units {units / 1024.0:0.0} KB, {snap.Piles.Count} piles, {snap.Nodes.Count} changed nodes, {snap.Buildings.Count} buildings; total {bytes / 1024.0:0.0} KB"));
        return (ms, bytes);
    }

    static string BenchMemory()
    {
        GC.Collect();
        long managed = GC.GetTotalMemory(true);
        long ws = Process.GetCurrentProcess().WorkingSet64;
        return Inv($"memory managed={managed / 1048576.0:0.0} MB working set={ws / 1048576.0:0} MB");
    }

    /// <summary>--bench-units without --bench-render: the authority alone in a tight loop (no window needed).</summary>
    void RunBenchHeadless()
    {
        int n = int.TryParse(_args.Get("bench-units"), out int bn) ? Math.Max(1, bn) : 1000;
        double seconds = double.TryParse(_args.Get("bench-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out double bs) ? bs : 20;
        string seedText = _args.Get("bench-seed") ?? "4242";
        GameData.LoadAll();
        int seed = SaveSystem.SeedFromText(seedText);
        var gen = new WorldGenerator(seed, 10000, 10000);
        var (hx, hz) = gen.FindSpawn();
        var changes = new WorldChanges(seed) { Now = 1000 };
        var piles = new PileStore();
        var sink = new BenchSink { ClientId = BenchClient, Count = true }; // encodes in the warm-up too (serializer start-up)
        var a = new GameAuthority(changes, piles, new ResourceFieldLookup(new ResourceField(gen, changes) { CacheLimit = ResourceField.AuthorityCacheLimit }))
        {
            GroundAt = (x, z) => gen.Height(x, z),
            Sink = sink,
        };
        a.AddPlayer(NetConst.HostNetId, null, hx, hz);
        a.AddPlayer(BenchClient, null, hx + 3, hz + 3);
        long t0 = Stopwatch.GetTimestamp();
        bool jobs = _args.Has("bench-jobs");
        var home = BenchSpawn(a, gen, hx, hz, n, seed, jobs);
        a.UpdatePosition(NetConst.HostNetId, home.X - 6, home.Z - 6, false);
        a.UpdatePosition(BenchClient, home.X - 3, home.Z - 6, false);
        var busy = new Random(seed);
        GD.Print(Inv($"[bench] setup {Ms(Stopwatch.GetTimestamp() - t0):0} ms"));
        bool profile = _args.Has("bench-profiler"); // 0.15: the same run with the in-game profiler recording (its overhead)
        if (profile) ModularSandbox.Game.Profiler.SetEnabled(true);
        // Warm-up (JIT, first paths, node lists of the work areas), then the measured run.
        const double dt = 1.0 / 60.0;
        double warm = double.TryParse(_args.Get("bench-warmup"), NumberStyles.Float, CultureInfo.InvariantCulture, out double bw) ? bw : 30;
        long w0 = Stopwatch.GetTimestamp();
        var warmTicks = new List<double>();
        for (int i = 0; i < Math.Max(1, (int)(warm * 60)); i++)
        {
            changes.Now += dt;
            if (i % 300 == 299 && !jobs) BenchKeepBusy(a, busy);
            long t = Stopwatch.GetTimestamp();
            a.Tick(dt);
            warmTicks.Add(Ms(Stopwatch.GetTimestamp() - t));
        }
        GD.Print(Inv($"[bench] warm-up {warm:0} s simulated: tick avg={warmTicks.Average():0.000} p95={Percentile(warmTicks, 0.95):0.000} max={warmTicks.Max():0.00} ms, path searches {a.UnitStats.PathSearches}, wall {Ms(Stopwatch.GetTimestamp() - w0) / 1000:0.0} s"));
        var stats = new BenchStats();
        sink.Bytes = sink.Events = sink.EncodeTicks = sink.Deposits = sink.Delivered = 0;
        a.UnitStats.ResetTotals();
        long searches0 = a.UnitStats.PathSearches;
        int frames = (int)Math.Round(seconds / dt);
        long run0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < frames; i++)
        {
            changes.Now += dt;
            if (i % 300 == 299 && !jobs) BenchKeepBusy(a, busy);
            long t = Stopwatch.GetTimestamp();
            a.Tick(dt);
            stats.Ticks.Add(Ms(Stopwatch.GetTimestamp() - t));
            stats.UnitTicks.Add(a.UnitStats.LastTickMs);
        }
        double wall = Ms(Stopwatch.GetTimestamp() - run0) / 1000.0;
        if (profile)
        {
            var pt = ModularSandbox.Game.Profiler.Tick;
            pt.Compute(Stopwatch.GetTimestamp());
            GD.Print(Inv($"[bench] profiler: {pt.WindowSamples} ticks, avg {pt.AvgMs:0.000} ms | ") + string.Join(" ", pt.Sections.OrderByDescending(x => x.AvgMs).Take(12).Select(x => Inv($"{x.Name}={x.AvgMs:0.000}"))));
            ModularSandbox.Game.Profiler.SetEnabled(false);
        }
        GD.Print("[bench] slowest ticks: " + string.Join(", ", stats.Ticks.Select((v, i) => (v, i)).OrderByDescending(t => t.v).Take(6).Select(t => Inv($"#{t.i} {t.v:0.0} ms"))) + Inv($" | GC gen0/1/2 {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}"));
        sink.Count = false;
        var (snapMs, snapBytes) = BenchSnapshot(a);
        if (jobs)
        {
            var orders = a.Units.All.GroupBy(u => u.Order).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}");
            var stock = a.Village.Of(VillageRules.DefaultTeam).Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}");
            GD.Print(Inv($"[bench] jobs: {string.Join(" ", orders)}, auto {a.Units.All.Count(u => u.Auto)}, resting {a.Units.All.Count(u => u.Resting)}; stockpile {string.Join(" ", stock)}"));
        }
        BenchReport(jobs ? "headless-jobs" : "headless", n, seconds, stats, a, a.UnitStats.PathSearches - searches0, sink, snapMs, snapBytes, wall);
        GetTree().Quit(0);
    }

    void BenchReport(string mode, int n, double seconds, BenchStats stats, GameAuthority a, long searches, BenchSink sink, double snapMs, int snapBytes, double wall)
    {
        string frame = stats.Frames.Count > 0
            ? Inv($"frame avg={stats.Frames.Average():0.00} p95={Percentile(stats.Frames, 0.95):0.00} ms fps={1000.0 / Math.Max(0.001, stats.Frames.Average()):0.0}")
            : Inv($"frame n/a (headless; wall {wall:0.0} s for {seconds:0} s simulated)");
        string tick = stats.Ticks.Count > 0
            ? Inv($"authority tick avg={stats.Ticks.Average():0.000} p95={Percentile(stats.Ticks, 0.95):0.000} max={stats.Ticks.Max():0.00} ms")
            : "authority tick n/a";
        GD.Print(Inv($"[bench] units={n} mode={mode} seconds={seconds:0} {tick} | units tick avg={stats.UnitTicks.DefaultIfEmpty(0).Average():0.000} p95={Percentile(stats.UnitTicks, 0.95):0.000} max={stats.UnitTicks.DefaultIfEmpty(0).Max():0.00} ms")
            + Inv($" | {frame} | path searches/s={searches / seconds:0.0} | active={a.UnitStats.ActiveUnits} coarse={a.UnitStats.CoarseUnits}")
            + Inv($" | {BenchMemory()} | net bytes/s={sink.Bytes / seconds:0} events/s={sink.Events / seconds:0} encode={Ms(sink.EncodeTicks) / seconds:0.00} ms/s")
            + Inv($" | ms/s: search={a.UnitStats.SearchMs / seconds:0.0} (expanded {a.UnitStats.SearchExpanded / seconds:0}/s, {a.UnitStats.SearchExpanded / Math.Max(1e-6, a.UnitStats.SearchMs):0}/ms) active={a.UnitStats.ActiveMs / seconds:0.0} ({a.UnitStats.ActiveSteps / seconds:0}/s) coarse={a.UnitStats.CoarseMs / seconds:0.0} ({a.UnitStats.CoarseSteps / seconds:0}/s) separate={a.UnitStats.SeparateMs / seconds:0.0} net={a.UnitStats.NetMs / seconds:0.0} classify={a.UnitStats.ClassifyMs / seconds:0.0} jobs={a.UnitStats.JobsMs / seconds:0.0} (board {a.UnitStats.BoardMs / seconds:0.0}) cache hits={a.UnitStats.PathCacheHits / seconds:0.0}/s")
            + Inv($" | deliveries/s={sink.Deposits / seconds:0.0} items/s={sink.Delivered / seconds:0.0}")
            + Inv($" | snapshot={snapBytes / 1024.0:0.0} KB in {snapMs:0.0} ms"));
    }

    /// <summary>--bench-units with --bench-render: a new world in the real game, the population around the hero, frames measured.</summary>
    async Task RunBenchRender()
    {
        int n = int.TryParse(_args.Get("bench-units"), out int bn) ? Math.Max(1, bn) : 1000;
        double seconds = double.TryParse(_args.Get("bench-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out double bs) ? bs : 20;
        string seedText = _args.Get("bench-seed") ?? "4242";
        try
        {
            await WaitUntil(() => _world?.Terrain?.IsSettled == true, 40);
            _menu.Visible = false;
            CreateWorld(new NewWorldRequest($"Bench{n}_{DateTime.Now:HHmmss}", seedText, 10000, 10000));
            await WaitUntil(() => _state == State.Playing, 90);
            if (_state != State.Playing || _authority == null)
            {
                GD.Print("[bench] world did not start");
                GetTree().Quit(1);
                return;
            }
            var p = _world.Player;
            var gen = _world.Generator;
            var sink = new BenchSink { Inner = _authority.Sink, ClientId = BenchClient, Count = false };
            _authority.Sink = sink;
            _authority.AddPlayer(BenchClient, null, p.WorldX + 3, p.WorldZ + 3);
            bool jobs = _args.Has("bench-jobs");
            var home = BenchSpawn(_authority, gen, p.WorldX, p.WorldZ, n, SaveSystem.SeedFromText(seedText), jobs);
            _world.TeleportPlayer(home.X - 6, home.Z - 6);
            _authority.UpdatePosition(BenchClient, home.X - 3, home.Z - 6, false);
            var busy = new Random(1);
            _world.Rig.RotateTo(0.6f);
            _world.Rig.ZoomTo(38f, 50f);
            _world.Rig.SnapToTarget();
            // Warm-up (real seconds): coarse caches, terrain and first piles settle before measuring.
            double warm = double.TryParse(_args.Get("bench-warmup"), NumberStyles.Float, CultureInfo.InvariantCulture, out double bw) ? Math.Max(0, bw) : 10;
            await Wait(Math.Max(3.0, warm));
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            var stats = new BenchStats();
            sink.Count = true;
            _authority.UnitStats.ResetTotals();
            long searches0 = _authority.UnitStats.PathSearches;
            ulong start = Time.GetTicksUsec(), last = start, nextBusy = start + 5_000_000;
            while (Time.GetTicksUsec() - start < seconds * 1e6)
            {
                if (Time.GetTicksUsec() > nextBusy && !jobs)
                {
                    nextBusy += 5_000_000;
                    BenchKeepBusy(_authority, busy);
                }
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                ulong now = Time.GetTicksUsec();
                stats.Frames.Add((now - last) / 1000.0);
                stats.UnitTicks.Add(_authority.UnitStats.LastTickMs);
                stats.ViewMs.Add(_world.Units?.LastProcessMs ?? 0);
                stats.DrawCalls.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame));
                last = now;
            }
            sink.Count = false;
            if (_args.Get("bench-shot") is { Length: > 0 } shot) await Shot(System.IO.Path.GetDirectoryName(shot), System.IO.Path.GetFileNameWithoutExtension(shot));
            var (snapMs, snapBytes) = BenchSnapshot(_authority);
            GD.Print(Inv($"[bench] drawn units: {_world.Units?.Count ?? 0} known, full models {_world.Units?.FullModels ?? 0}, instanced {_world.Units?.Instanced ?? 0}; unit view avg {stats.ViewMs.Average():0.00} ms/frame, draw calls avg {stats.DrawCalls.Average():0}, nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):0}, piles {_session.Piles.All.Count}, process {Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000:0.0} ms"));
            BenchReport(jobs ? "render-jobs" : "render", n, seconds, stats, _authority, _authority.UnitStats.PathSearches - searches0, sink, snapMs, snapBytes, seconds);
        }
        catch (Exception e)
        {
            GD.Print($"[bench] failed: {e}");
        }
        GetTree().Quit(0);
    }

    /// <summary>
    /// Single-player tour step (--shots), after TourVillage: 500 workers around the hero in a forest
    /// gather wood for a few seconds; prints the frame time, the unit tick and how many are drawn as
    /// full models and as instances ("[auto] many gnomes: ... ok=..."), takes "many_gnomes" and
    /// removes the workers again.
    /// </summary>
    async Task TourManyGnomes(string dir)
    {
        const int Count = 500;
        var p = _world?.Player;
        var units = _world?.Units;
        if (p == null || units == null || _authority == null)
        {
            GD.Print("[auto] many gnomes: setup ok=False (no player, unit view or authority)");
            return;
        }
        var ids = new List<long>();
        try
        {
            var place = FindPlace(h => h > 2f && h < 12f, biome: "Wald") ?? (p.WorldX, p.WorldZ);
            place = OneLevelPlace(place, 64) ?? place; // 0.35: not at a cliff edge (the workers spawn within 60 m)
            _world.TeleportPlayer(place.X, place.Z);
            _world.Rig.RotateTo(0.6f);
            _world.Rig.ZoomTo(38f, 50f);
            _world.Rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            int team = _authority.TeamOf(NetConst.HostNetId);
            int before = _session.Units.Count;
            var rng = new Random(7);
            // 0.35: on the hero's level (the terrain has cliffs between flat levels; a worker below a cliff walks a long
            // detour through a passage, which is not what this step measures).
            float h0 = p.GroundAt(p.WorldX, p.WorldZ);
            bool SameLevel(double x, double z) => Math.Abs(p.GroundAt(x, z) - h0) < 1.0f;
            for (int i = 0; i < Count; i++)
            {
                double sx = p.WorldX, sz = p.WorldZ;
                for (int t = 0; t < 12; t++)
                {
                    double a = rng.NextDouble() * Math.Tau, r = 4 + Math.Sqrt(rng.NextDouble()) * 60;
                    sx = p.WorldX + Math.Cos(a) * r;
                    sz = p.WorldZ + Math.Sin(a) * r;
                    if (SameLevel(sx, sz)) break;
                }
                ids.Add(_authority.SpawnWorker(team, sx, sz));
            }
            // Gather orders in groups: the tree nearest to each group's first worker.
            int ordered = 0;
            for (int i = 0; i < ids.Count; i += 25)
            {
                var group = ids.Skip(i).Take(25).ToList();
                var first = _session.Units.Get(group[0]);
                var tree = first == null ? null : FindNode(first.X, first.Z, n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && SameLevel(n.X, n.Z), 40);
                ordered += tree != null
                    ? _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(group, UnitOrder.Gather, tree.X, tree.Z, tree.Id))
                    : _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(group, UnitOrder.Move, p.WorldX, p.WorldZ));
            }
            // Path searches are spread over the next seconds (budget per step): count every worker seen walking or working.
            var busy = new HashSet<long>();
            void Sample()
            {
                foreach (long id in ids)
                    if (_session.Units.Get(id) is { Activity: UnitActivity.Walk or UnitActivity.Work }) busy.Add(id);
            }
            long searches0 = _authority.UnitStats.PathSearches, hits0 = _authority.UnitStats.PathCacheHits;
            ulong warm0 = Time.GetTicksUsec();
            // 0.34: under heavy machine load (parallel test shards) the authority runs fewer ticks per second and the
            // path budget spreads the searches over more seconds: warm up until half are busy (at most 16 s).
            while (Time.GetTicksUsec() - warm0 < 2_000_000 || (busy.Count <= Count / 2 && Time.GetTicksUsec() - warm0 < 16_000_000))
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Sample();
            }
            var frames = new List<double>();
            var ticks = new List<double>();
            var view = new List<double>();
            ulong start = Time.GetTicksUsec(), last = start;
            while (Time.GetTicksUsec() - start < 4_000_000)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                ulong now = Time.GetTicksUsec();
                frames.Add((now - last) / 1000.0);
                ticks.Add(_authority.UnitStats.LastTickMs);
                view.Add(units.LastProcessMs);
                last = now;
                Sample();
            }
            double frameAvg = frames.Average(), fps = 1000.0 / frameAvg;
            var sorted = frames.OrderBy(f => f).ToList();
            double p95 = sorted[(int)Math.Min(sorted.Count - 1, Math.Floor(sorted.Count * 0.95))];
            int working = busy.Count;
            bool counts = _session.Units.Count == before + Count && ids.All(id => id > 0);
            bool drawn = units.FullModels > 0 && units.FullModels <= 64 && units.FullModels + units.Instanced >= Count / 2;
            GD.Print(Inv($"[auto] many gnomes: {Count} spawned, {ordered} ordered, {working} seen walking/working in {(Time.GetTicksUsec() - warm0) / 1e6:0} s, path searches {_authority.UnitStats.PathSearches - searches0} (cache hits {_authority.UnitStats.PathCacheHits - hits0}), units {_session.Units.Count} ok={counts && ordered == Count && working > Count / 2}"));
            // Budget: the tour runs next to other heavy processes, so 30 FPS is the floor here (the bench measures 60+).
            GD.Print(Inv($"[auto] many gnomes: frame avg {frameAvg:0.0} ms p95 {p95:0.0} ms ({fps:0} FPS), unit tick avg {ticks.Average():0.00} ms, unit view avg {view.Average():0.00} ms, full models {units.FullModels}, instanced {units.Instanced}, active {_authority.UnitStats.ActiveUnits} coarse {_authority.UnitStats.CoarseUnits} ok={drawn && fps >= 30 && ticks.Average() < 8}"));
            await Shot(dir, "many_gnomes");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] many gnomes: failed ok=False {e.Message}");
        }
        finally
        {
            int removed = ids.Count(id => _authority.RemoveUnit(id));
            await Frames(3);
            GD.Print(Inv($"[auto] many gnomes: removed {removed}, units left {_session.Units.Count}, drawn {units.Count} ok={removed == ids.Count && units.Count == _session.Units.Count}"));
        }
    }
}
