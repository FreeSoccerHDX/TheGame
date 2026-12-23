using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.47 simulation of big cities: a dense city (hundreds of buildings, a thousand and more workers, enemies at the edge)
/// ticks the same with the same seed (fingerprint of every unit), and a measurement of CPU time and allocations per tick.
/// GW_BENCH47=1 runs the big measurement and prints it (GW_BENCH47_WORKERS / _BUILDINGS / _TICKS change the size).
/// </summary>
public static class Perf47Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("perf47: a dense city ticks the same twice with the same seed (fingerprint of all units, piles and buildings)", SameTwice);
        add("perf47: the dense city keeps its fingerprint (spatial index, fewer allocations: results unchanged)", KnownFingerprint);
        add("perf47: UnitGrid gives the units of a dictionary of cell lists, in the same order (refills, growth, removed units)", GridSameOrder);
        if (Environment.GetEnvironmentVariable("GW_BENCH47") == "1")
            add("perf47: BENCH dense city – CPU ms and allocated bytes per tick", Bench);
    }

    /// <summary>A forest on the tree grid (every few cells) and rocks; the same as the load bench uses.</summary>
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
        public long Count;
        public void Send(int netId, GameEvent e) => Count++;
        public void Broadcast(GameEvent e) => Count++;
    }

    public sealed record CityResult(ulong Fingerprint, double CpuMsPerTick, double WallMsPerTick, double AllocBytesPerTick,
        string Gc, int Units, int Buildings, List<(string Name, double AvgMs)> Sections, string Orders);

    /// <summary>Builds the city: a town centre, a grid of houses, storehouses, gatherers and machines, workers spread over it, enemies at the edge.</summary>
    public static GameAuthority City(int seed, int workers, int buildings, int enemies, int soldiers = 0)
    {
        LoadBench.LoadData(Program.DataFolder);
        var changes = new WorldChanges(seed) { Now = 1000 };
        var a = new GameAuthority(changes, new PileStore(), new GridForest())
        {
            Sink = new NullSink(), GroundAt = (x, z) => 5f, Events = new EventBus(), EnemySpawning = false,
            Village = new VillageStore(), Tech = new TechStore(), FactionStates = new FactionStore(), WorldEvents = new WorldEventStore(),
        };
        a.RandomEvents = false;
        var rng = new Random(seed);
        int team = VillageRules.DefaultTeam;
        a.EnsureJobPriorities(team, JobRules.DefaultPriorities);
        double hx = 2000, hz = 2000;
        a.EnsureTownCenter(team, hx, hz);
        int side = (int)Math.Ceiling(Math.Sqrt(buildings + 9));
        const int spacing = 11;
        int placed = 1, k = 0;
        for (int gz = 0; gz < side && placed < buildings; gz++)
        for (int gx = 0; gx < side && placed < buildings; gx++)
        {
            int ox = (gx - side / 2) * spacing, oz = (gz - side / 2) * spacing;
            if (Math.Abs(ox) < 16 && Math.Abs(oz) < 16) continue; // the town centre
            int x = (int)hx + ox, z = (int)hz + oz;
            string def = (k++ % 12) switch
            {
                0 => VillageRules.Storehouse,
                1 => FoodRules.Gatherer,
                2 => "building.saw",
                3 => "building.furnace",
                _ => VillageRules.House,
            };
            if (BuildingDatabase.Get(def) == null) def = VillageRules.House;
            var b = a.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = team });
            if (def == "building.furnace") { a.InsertInto(b, "item.stone", 100); a.InsertInto(b, "item.charcoal", 30); }
            if (def == "building.saw") a.InsertInto(b, "item.wood", 60);
            placed++;
        }
        double half = side * spacing * 0.5;
        for (int i = 0; i < workers; i++)
        {
            double x = hx + (rng.NextDouble() * 2 - 1) * half, z = hz + (rng.NextDouble() * 2 - 1) * half;
            a.SpawnWorker(team, x, z);
        }
        var kinds = new[] { "wolf", "bandit" }.Where(id => EnemyDatabase.Get(id) != null).ToArray();
        for (int i = 0; i < enemies && kinds.Length > 0; i += 4)
        {
            double ang = rng.NextDouble() * Math.Tau, r = half + 15 + rng.NextDouble() * 20;
            double ex = hx + Math.Cos(ang) * r, ez = hz + Math.Sin(ang) * r;
            for (int j = 0; j < 4 && i + j < enemies; j++) a.SpawnEnemy(kinds[(i + j) % kinds.Length], ex + j * 1.5, ez + j, ex, ez);
        }
        // Soldiers (spearmen and archers) in groups at the edge where the enemies come from: a battle.
        string[] troops = { MilitaryRules.Spearman, MilitaryRules.Archer, MilitaryRules.Warrior };
        for (int i = 0; i < soldiers; i++)
        {
            double ang = (i % 8) * Math.Tau / 8 + rng.NextDouble() * 0.3, r = half + 5 + rng.NextDouble() * 25;
            a.SpawnSoldier(team, troops[i % troops.Length], hx + Math.Cos(ang) * r, hz + Math.Sin(ang) * r);
        }
        a.AddPlayer(NetConst.HostNetId, null, hx - 6, hz - 6);
        return a;
    }

    /// <summary>FNV-1a over everything the ticks change: units (exact bits of the position), piles and building storage.</summary>
    public static ulong Fingerprint(GameAuthority a)
    {
        ulong h = 14695981039346656037UL;
        void Mix(long v) { for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (i * 8)); h *= 1099511628211UL; } }
        void Str(string s) { if (s == null) { Mix(-1); return; } foreach (char c in s) Mix(c); Mix(s.Length); }
        foreach (var u in a.Units.All.OrderBy(u => u.Id))
        {
            Mix(u.Id); Mix(BitConverter.DoubleToInt64Bits(u.X)); Mix(BitConverter.DoubleToInt64Bits(u.Z));
            Mix((long)u.Order); Mix((long)u.Activity); Str(u.Carry); Mix(u.CarryCount); Mix(u.Target);
            Mix(BitConverter.SingleToInt32Bits(u.Damage)); Mix(BitConverter.SingleToInt32Bits(u.Hunger)); Mix(u.Xp);
            Mix(BitConverter.SingleToInt32Bits(u.VX)); Mix(BitConverter.SingleToInt32Bits(u.VZ)); Mix(BitConverter.SingleToInt32Bits(u.Facing));
        }
        Mix(a.Units.All.Count);
        foreach (var p in a.Piles.All.OrderBy(p => p.Id))
        {
            Mix(p.Id); Mix(BitConverter.DoubleToInt64Bits(p.X)); Mix(BitConverter.DoubleToInt64Bits(p.Z));
            foreach (var e in p.Items) { Str(e.Item); Mix(e.Count); }
        }
        foreach (var b in a.Buildings.All.OrderBy(b => b.Id))
        {
            Mix(b.Id); Str(b.Def);
            if (b.Storage != null) foreach (var s in b.Storage) { Str(s?.Item); Mix(s?.Count ?? 0); }
        }
        return h;
    }

    public static CityResult RunCity(int seed, int workers, int buildings, int enemies, int warmTicks, int ticks, bool profile = false, int soldiers = 0)
    {
        var a = City(seed, workers, buildings, enemies, soldiers);
        const double dt = 1.0 / 60.0;
        for (int i = 0; i < warmTicks; i++) { a.Changes.Now += dt; a.Tick(dt); }
        bool wasOn = Profiler.Enabled;
        Profiler.SetEnabled(profile);
        Profiler.LapAllocations = profile ? new Dictionary<string, long>() : null;
        var sums = new Dictionary<string, double>();
        var order = new List<string>();
        int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
        var proc = Process.GetCurrentProcess();
        proc.Refresh();
        var cpu0 = proc.TotalProcessorTime;
        long alloc0 = GC.GetAllocatedBytesForCurrentThread();
        long w0 = Stopwatch.GetTimestamp();
        try
        {
            for (int i = 0; i < ticks; i++)
            {
                a.Changes.Now += dt;
                a.Tick(dt);
                if (!profile) continue;
                foreach (var s in Profiler.Tick.Sections)
                {
                    if (!sums.ContainsKey(s.Name)) { sums[s.Name] = 0; order.Add(s.Name); }
                    sums[s.Name] += Profiler.Tick.NewestMs(s);
                }
            }
        }
        finally { Profiler.SetEnabled(wasOn); }
        var laps = Profiler.LapAllocations;
        Profiler.LapAllocations = null;
        long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
        double wall = (Stopwatch.GetTimestamp() - w0) * 1000.0 / Stopwatch.Frequency;
        proc.Refresh();
        double cpu = (proc.TotalProcessorTime - cpu0).TotalMilliseconds;
        var sections = sums.Select(kv => (kv.Key, kv.Value / ticks)).OrderByDescending(t => t.Item2).ToList();
        if (laps != null)
            sections.AddRange(laps.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Select(kv => ("alloc B " + kv.Key, kv.Value / (double)ticks)));
        return new CityResult(Fingerprint(a), cpu / ticks, wall / ticks, alloc / (double)ticks,
            $"{GC.CollectionCount(0) - gc0}/{GC.CollectionCount(1) - gc1}/{GC.CollectionCount(2) - gc2}",
            a.Units.All.Count, a.Buildings.All.Count, sections,
            string.Join(", ", a.Units.All.GroupBy(u => u.Kind + ":" + u.Order + (u.Resting ? "/rest" : "")).OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count())));
    }

    static void SameTwice()
    {
        var r1 = RunCity(4711, 300, 120, 12, 60, 240);
        var r2 = RunCity(4711, 300, 120, 12, 60, 240);
        Assert.Equal(r1.Fingerprint, r2.Fingerprint, "the same seed gives the same city after 300 ticks");
        Assert.True(r1.Units >= 300, $"workers and enemies are there ({r1.Units})");
    }

    /// <summary>
    /// Fingerprints measured on release-0.47 before the 0.47 simulation work (spatial index, allocations); they must not change.
    /// When game rules change on purpose, run with GW_BENCH47_PRINT=1 and take the new values (and say why).
    /// </summary>
    static readonly (int Seed, int Workers, int Buildings, int Enemies, int Soldiers, int Ticks, ulong Fp)[] Known =
    {
        (4711, 300, 120, 12, 0, 300, 0x5DA30B0F2918BA82UL),
        (99, 500, 200, 24, 0, 600, 0x4FD0B714918EAC1FUL),
        (7, 200, 80, 48, 60, 900, 0xEF81797B12105567UL), // a battle at the edge of the town; 0.49: enemies turn on a closer attacker (TargetRules49; without it still 0xD428406714CB7C7B)
    };

    static void KnownFingerprint()
    {
        bool print = Environment.GetEnvironmentVariable("GW_BENCH47_PRINT") == "1";
        foreach (var k in Known)
        {
            var r = RunCity(k.Seed, k.Workers, k.Buildings, k.Enemies, 0, k.Ticks, soldiers: k.Soldiers);
            if (print) Console.WriteLine($"[perf47] seed {k.Seed} workers {k.Workers} buildings {k.Buildings} enemies {k.Enemies} soldiers {k.Soldiers} ticks {k.Ticks}: 0x{r.Fingerprint:X16}UL ({r.Units} units; {r.Orders})");
            if (k.Fp != 0) Assert.Equal(k.Fp, r.Fingerprint, $"fingerprint of seed {k.Seed} ({k.Workers} workers, {k.Ticks} ticks)");
        }
    }

    /// <summary>Allocation samples of the runtime (one about every 100 KB): type names, to find what the ticks allocate.</summary>
    sealed class AllocListener : System.Diagnostics.Tracing.EventListener
    {
        public readonly Dictionary<string, long> Types = new();
        public bool On;
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)0x1);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e)
        {
            if (!On || e.EventName == null || !e.EventName.StartsWith("GCAllocationTick")) return;
            int i = e.PayloadNames.IndexOf("TypeName");
            if (i < 0) return;
            string t = e.Payload[i]?.ToString() ?? "?";
            lock (Types) Types[t] = Types.GetValueOrDefault(t) + 1;
        }
    }

    /// <summary>The methods whose IL creates an instance of this compiler-made type (newobj of its constructor).</summary>
    static string Creator(Type t)
    {
        var owner = t.DeclaringType;
        if (owner == null) return "?";
        var ctors = t.GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        var names = new List<string>();
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
        foreach (var m in owner.GetMethods(all).Cast<System.Reflection.MethodBase>().Concat(owner.GetConstructors(all)))
        {
            byte[] il;
            try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch (Exception) { continue; }
            if (il == null) continue;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x73) continue; // newobj
                int token = BitConverter.ToInt32(il, i + 1);
                try
                {
                    if (ctors.Any(c => c.MetadataToken == token && c.Module == m.Module)) { names.Add(m.Name); break; }
                }
                catch (Exception) { }
            }
        }
        return string.Join("/", names.Distinct());
    }

    static void GridSameOrder()
    {
        var rng = new Random(5);
        var grid = new UnitGrid(16);
        var store = new UnitStore();
        for (int round = 0; round < 6; round++)
        {
            var units = new List<Unit>();
            int n = round == 0 ? 0 : 50 << round;
            for (int i = 0; i < n; i++)
                units.Add(new Unit { Id = round * 100000 + i + 1, X = (rng.NextDouble() - 0.5) * 900 * round, Z = (rng.NextDouble() - 0.5) * 700 * round });
            var cells = new Dictionary<(int, int), List<Unit>>();
            grid.Begin();
            foreach (var u in units)
            {
                grid.Add(u);
                var key = ((int)Math.Floor(u.X / 16), (int)Math.Floor(u.Z / 16));
                if (!cells.TryGetValue(key, out var l)) cells[key] = l = new List<Unit>();
                l.Add(u);
            }
            grid.End();
            Assert.Equal(n, grid.Count, "count");
            foreach (var u in units.Where((_, i) => i % 3 == 0)) store.Add(u);
            for (int q = 0; q < 200; q++)
            {
                double x = (rng.NextDouble() - 0.5) * 1000 * round, z = (rng.NextDouble() - 0.5) * 800 * round, r = rng.NextDouble() * 60;
                var want = new List<Unit>();
                int x0 = (int)Math.Floor((x - r) / 16), x1 = (int)Math.Floor((x + r) / 16), z0 = (int)Math.Floor((z - r) / 16), z1 = (int)Math.Floor((z + r) / 16);
                for (int gz = z0; gz <= z1; gz++)
                for (int gx = x0; gx <= x1; gx++)
                    if (cells.TryGetValue((gx, gz), out var l)) want.AddRange(l);
                var got = new List<Unit>();
                foreach (var u in grid.Near(x, z, r)) got.Add(u);
                Assert.True(want.SequenceEqual(got), $"round {round} query {q}: {got.Count} units, wanted {want.Count} in the same order");
                var alive = new List<Unit>();
                foreach (var u in grid.Near(x, z, r, store)) alive.Add(u);
                Assert.True(want.Where(u => store.Get(u.Id) == u).SequenceEqual(alive), $"round {round} query {q}: only units of the store");
            }
        }
    }

    static int Env(string name, int def) => int.TryParse(Environment.GetEnvironmentVariable(name), out int v) ? v : def;

    static void Bench()
    {
        int workers = Env("GW_BENCH47_WORKERS", 1500), buildings = Env("GW_BENCH47_BUILDINGS", 600), ticks = Env("GW_BENCH47_TICKS", 900);
        int enemies = Env("GW_BENCH47_ENEMIES", 40), soldiers = Env("GW_BENCH47_SOLDIERS", 0);
        using var listener = Environment.GetEnvironmentVariable("GW_BENCH47_TYPES") == "1" ? new AllocListener() : null;
        if (listener != null) listener.On = true;
        var r = RunCity(1234, workers, buildings, enemies, 300, ticks, profile: Environment.GetEnvironmentVariable("GW_BENCH47_PROFILE") == "1", soldiers: soldiers);
        if (listener != null)
        {
            listener.On = false;
            System.Threading.Thread.Sleep(500);
            lock (listener.Types)
                foreach (var kv in listener.Types.OrderByDescending(kv => kv.Value).Take(30))
                {
                    string where = "";
                    if (kv.Key.Contains("DisplayClass") || kv.Key.Contains(">d__"))
                        foreach (var t in typeof(GameAuthority).Assembly.GetTypes().Where(t => t.Name == kv.Key))
                            where += $" [{t.DeclaringType?.Name}: {string.Join(",", t.GetFields().Select(f => f.Name))} in {Creator(t)}]";
                    Console.WriteLine($"[bench47] alloc type {kv.Value,6} {kv.Key}{where}");
                }
        }
        var ci = CultureInfo.InvariantCulture;
        Console.WriteLine(string.Format(ci, "[bench47] {0} units, {1} buildings, {2} ticks: CPU {3:0.000} ms/tick, wall {4:0.000} ms/tick, alloc {5:0} B/tick, GC {6}, fp 0x{7:X16}",
            r.Units, r.Buildings, ticks, r.CpuMsPerTick, r.WallMsPerTick, r.AllocBytesPerTick, r.Gc, r.Fingerprint));
        Console.WriteLine("[bench47] orders: " + r.Orders);
        foreach (var (name, ms) in r.Sections.Where(t => t.AvgMs >= 0.005))
            Console.WriteLine(string.Format(ci, "[bench47]   {0,-28} {1:0.000} ms", name, ms));
    }
}
