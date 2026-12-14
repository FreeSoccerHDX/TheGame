using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.19 load test (roadmap stage 47, docs/PERFORMANCE.md "0.19"):
//
//   <godot> --headless --path . -- --bench-load=small|large|huge [--bench-workers=N] [--bench-world=METRES]
//       [--bench-buildings=N] [--bench-enemies=N] [--bench-seconds=S] [--bench-warmup=S] [--bench-seed=TEXT]
//       [--bench-out=FILE.json] [--no-events] [--no-factions] [--bench-keep-save=DIR]
//       [--bench-machines=N] [--no-farsim]   (0.30: machine sites, far simulation of machines off)
//
// Real terrain and resource nodes (WorldGenerator, ResourceField), the authority alone in a tight loop
// (LoadBench, src/Net/LoadBench.cs). Writes FILE.json and FILE.csv (default: user://bench/), prints
// "[bench-load] ..." lines and the German/English summary, then quits (exit code 1 if loading the
// saved state failed). tools/load_bench.ps1 runs the presets several times and prints the medians.
public partial class Main
{
    void RunBenchLoad()
    {
        int code = 0;
        try
        {
            string presetName = _args.Get("bench-load");
            if (string.IsNullOrWhiteSpace(presetName) || presetName == "true") presetName = "small";
            var preset = LoadBench.Preset(presetName);
            if (preset == null)
            {
                GD.PrintErr($"[bench-load] unknown preset '{presetName}' (small, large, huge)");
                GetTree().Quit(2);
                return;
            }
            var o = LoadBenchOptions.From(preset);
            int I(string key, int def) => int.TryParse(_args.Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;
            double D(string key, double def) => double.TryParse(_args.Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : def;
            o.Workers = Math.Max(1, I("bench-workers", o.Workers));
            o.WorldSize = Math.Clamp(I("bench-world", o.WorldSize), 2000, 100000);
            o.Buildings = Math.Max(1, I("bench-buildings", o.Buildings));
            o.Enemies = Math.Max(0, I("bench-enemies", o.Enemies));
            o.Seconds = Math.Max(0.5, D("bench-seconds", o.Seconds));
            o.Warmup = Math.Max(0, D("bench-warmup", o.Warmup));
            o.Events = !_args.Has("no-events");
            o.Factions = !_args.Has("no-factions");
            o.FarSim = !_args.Has("no-farsim"); // 0.30 (stage 28): S1 everywhere (A/B)
            o.MachineSites = Math.Max(-1, I("bench-machines", o.MachineSites));
            if (_args.Get("bench-keep-save") is { Length: > 0 } keep)
            {
                o.SaveFolder = keep;
                o.KeepSave = true;
            }
            string seedText = _args.Get("bench-seed") ?? "4242";
            o.Seed = SaveSystem.SeedFromText(seedText);
            GameData.LoadAll();
            GD.Print(FormattableString.Invariant($"[bench-load] preset {o.Name}: world {o.WorldSize} x {o.WorldSize}, {o.Workers} workers, {o.Buildings} buildings, {o.Enemies} enemies, factions {o.Factions}, events {o.Events}, {o.Seconds:0} s after {o.Warmup:0} s warm-up (simulated), seed '{seedText}'"));

            // Generation: the generator, the spawn search and the settlement search (what a new world does first).
            long g0 = Stopwatch.GetTimestamp();
            var gen = new WorldGenerator(o.Seed, o.WorldSize, o.WorldSize, MapTypes.Parse(_args.Get("map"))); // --map=small_islands
            var spawn = gen.FindSpawn();
            int sites = gen.Factions.Sites.Count;
            int caves = gen.Caves.Sites.Count;
            double genMs = (Stopwatch.GetTimestamp() - g0) * 1000.0 / Stopwatch.Frequency;
            GD.Print(FormattableString.Invariant($"[bench-load] generation ({MapTypes.Key(gen.Map)}): spawn ({spawn.X:0}, {spawn.Z:0}), {sites} settlements, {caves} caves in {genMs:0} ms"));
            o.WorldMin = gen.MinX;

            var changes = new WorldChanges(o.Seed) { Now = 1000 };
            var piles = new PileStore();
            var a = new GameAuthority(changes, piles, new ResourceFieldLookup(new ResourceField(gen, changes) { CacheLimit = ResourceField.AuthorityCacheLimit }))
            {
                GroundAt = (x, z) => gen.Height(x, z), BiomeAt = gen.Biomes.At,
                Clock = new WorldClock(o.Seed, WorldClock.StartHour, Balancing.Current.DayMinutes),
                Village = new VillageStore(),
                Tech = new TechStore(),
                Settlements = o.Factions ? gen.Factions : null,
                FactionStates = new FactionStore(),
                WorldEvents = new WorldEventStore(),
                EnemySpawning = false, // the bench spawns its own enemies (counts stay comparable)
                Events = new EventBus(),
            };
            a.SeedStartStock(VillageRules.DefaultTeam);
            var r = LoadBench.Run(a, o, (x, z) => gen.Height(x, z), spawn, s => GD.Print(s), generationMs: genMs);

            string outFile = _args.Get("bench-out");
            if (string.IsNullOrWhiteSpace(outFile))
                outFile = Path.Combine(ProjectSettings.GlobalizePath("user://bench"), $"loadbench_{o.Name}_{DateTime.Now:yyyyMMdd_HHmmss}.json");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
            File.WriteAllText(outFile, LoadBench.ToJson(r));
            File.WriteAllText(Path.ChangeExtension(outFile, ".csv"), LoadBench.ToCsv(r));
            foreach (var s in r.Sections)
                if (s.Depth == 0 || s.AvgMs >= 0.01)
                    GD.Print(FormattableString.Invariant($"[bench-load]   {new string(' ', s.Depth * 2)}{s.Name,-18} median {s.MedianMs,7:0.000}  p95 {s.P95Ms,7:0.000}  p99 {s.P99Ms,7:0.000}  avg {s.AvgMs,7:0.000}  max {s.MaxMs,7:0.00} ms"));
            GD.Print(FormattableString.Invariant($"[bench-load] units: active {r.Units.Active} coarse {r.Units.Coarse}, path searches {r.Units.PathSearchesPerSecond}/s, ms/s search {r.Units.SearchMsPerSecond} active {r.Units.ActiveMsPerSecond} coarse {r.Units.CoarseMsPerSecond} separate {r.Units.SeparateMsPerSecond} net {r.Units.NetMsPerSecond} jobs {r.Units.JobsMsPerSecond} (board {r.Units.BoardMsPerSecond}, {r.Units.BoardChecksPerSecond} checks/s); orders {string.Join(" ", r.Units.Orders)}, resting {r.Units.Resting}, auto {r.Units.Auto}"));
            GD.Print(FormattableString.Invariant($"[bench-load] machines: {r.MachineSites} sites, far simulation {(r.FarSim ? "on" : "off")}, near {r.NearBuildings} far {r.FarBuildings}, {r.MachineStepsPerSecond} machine steps/s, units {r.MachineUnits}, generator fuel {r.GeneratorFuelBurned}"));
            if (a.Routes is { } routes) GD.Print($"[bench-load] land routes: {routes.Chunks} chunks, {routes.Samples} height samples, {routes.Searches} searches");
            GD.Print("[bench-load] slowest ticks: " + string.Join(", ", r.SlowestTicks ?? new()));
            GD.Print(FormattableString.Invariant($"[bench-load] save {r.SaveMs:0} ms (capture {r.SaveCaptureMs:0.0} ms main thread, write {r.SaveWriteMs:0} ms background, {r.SaveTicksDuringWrite} ticks meanwhile, max {r.SaveMaxTickMs:0.0} ms) {r.SaveBytes / 1048576.0:0.00} MB in {r.SaveFiles} files (largest: {string.Join(", ", r.SaveLargest ?? new())}), load {r.LoadMs:0} ms verified {r.LoadVerified}{(r.SaveError != null ? " error: " + r.SaveError : "")}; GC {r.Gc}; wall {r.WallSeconds} s; events fired {r.EventsFired}"));
            GD.Print($"[bench-load] result -> {outFile}");
            GD.Print("[bench-load] " + r.Summary);
            if (!r.LoadVerified) code = 1;
        }
        catch (Exception e)
        {
            GD.PrintErr($"[bench-load] failed: {e}");
            code = 3;
        }
        GetTree().Quit(code);
    }
}
