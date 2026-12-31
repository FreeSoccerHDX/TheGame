using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.47 benchmark "dichte Stadt" (docs/PERFORMANCE.md):
//   <godot> --path . -- --bench-city[=near,mid,far,top] [--bench-buildings=N (600)] [--bench-gnomes=N (1500)]
//           [--bench-types] [--bench-frames=N (400)] [--bench-preset=0..3] [--bench-legacy] [--bench-census] [--bench-shots=DIR] --saves=DIR --settings=FILE
// --bench-legacy: detail levels as in 0.46 (A/B in one build); --bench-census: what the drawn parts are; "split" (with a
// list of views): the same view without buildings, then without units.
// A new world in the real game (picture, VSync off): N buildings of the common kinds on open grassland around the hero,
// N gnomes walking among them. Per camera view one line
//   "[city47] <view>: fps F | frame avg/p99/max ms | script avg/p99 ms | units/buildings ms | draws D objects O prims P"
// and one memory line (static, video, managed heap, nodes, GC per frame). Quits when done.
public partial class Main
{
    static readonly string[] City47Kinds =
    {
        "building.house", "building.house", "building.house", "building.stone_house", "building.longhouse", "building.tenement",
        "building.storehouse", "building.gatherer", "building.woodcutter_hut", "building.forester", "building.saw", "building.workbench",
        "building.toolmaker", "building.weaving_mill", "building.brickworks", "building.smelter", "building.weapon_smith", "building.mill",
        "building.well", "building.school", "building.barracks", "building.watchtower", "building.deco_lantern", "building.deco_barrels",
        "building.coop", "building.laboratory", "building.chest", "building.campfire",
    };

    /// <summary>Places up to <paramref name="count"/> finished buildings around (cx, cz); returns their ids and the radius used.</summary>
    (List<long> Ids, double Radius) City47Build(double cx, double cz, int count, int team, int seed)
    {
        var kinds = City47Kinds.Select(BuildingDatabase.Get).Where(d => d != null).ToArray();
        var gen = _world.Generator;
        var rng = new Random(seed);
        int built = 0;
        var ids = new List<long>();
        double radius = 30;
        for (int t = 0; t < 200000 && built < count && radius < 600; t++)
        {
            if (t % 400 == 399) radius += 10; // grows while the ring gets full
            double a = rng.NextDouble() * Math.Tau, r = 10 + Math.Sqrt(rng.NextDouble()) * radius;
            int bx = (int)(cx + Math.Cos(a) * r), bz = (int)(cz + Math.Sin(a) * r), rot = rng.Next(4);
            var def = kinds[built % kinds.Length];
            if (GameAuthority.PlacementProblem(def, bx, bz, rot, (px, pz) => gen.Height(px, pz), _authority.Nodes, _session.Changes, _session.Buildings) != null) continue;
            var b = new Building { Def = def.Id, X = bx, Z = bz, Rotation = rot, Team = team };
            if (HousingRules.HasLevels(def)) b.Tier = rng.Next(3); // a grown city: houses of several levels
            ids.Add(_authority.Buildings.Add(b).Id);
            built++;
        }
        return (ids, radius);
    }

    sealed class City47Case
    {
        public readonly List<double> Frames = new(), Script = new(), Units = new(), Buildings = new(), Draws = new(), Objects = new(), Prims = new();
    }

    async Task<City47Case> City47Run(string name, int frames, Action<int> step)
    {
        var c = new City47Case();
        // 0.51: the hero aims at the middle of the window, not at the real mouse: what is hovered changed the garbage by up to 40 KB a frame.
        if (_world.Player != null) _world.Player.AimOverride = GetViewport().GetVisibleRect().GetCenter();
        for (int i = 0; i < 20; i++)
        {
            step?.Invoke(i);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        Profiler.SetEnabled(false);
        Profiler.SetEnabled(true);
        Profiler.TrackAllocations = true;
        Profiler.Allocated.Clear();
        Profiler.LapAllocations = new Dictionary<string, long>(); // 0.49: and per lap of the simulation tick
        int gc0 = GC.CollectionCount(0), gc2 = GC.CollectionCount(2);
        using var types = _args.Has("bench-types") ? AllocTypes51.Start(_city47Thread) : null;
        long bytes = GC.GetTotalAllocatedBytes(true), mainBytes = GC.GetAllocatedBytesForCurrentThread(), benchBytes = 0;
        var pause = GC.GetTotalPauseDuration();
        long last = Stopwatch.GetTimestamp();
        var secs = new Dictionary<string, double>(); // ms of every part of the frame script
        for (int i = 0; i < frames; i++)
        {
            step?.Invoke(20 + i);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            long now = Stopwatch.GetTimestamp(), own = GC.GetAllocatedBytesForCurrentThread();
            var ch = Profiler.Frame;
            double script = 0;
            foreach (var r in ch.Roots) script += ch.NewestMs(r);
            if (i > 1)
            {
                foreach (var x in ch.Sections) secs[x.Path] = secs.GetValueOrDefault(x.Path) + ch.NewestMs(x);
                c.Frames.Add(Profiler.Ms(now - last));
                c.Script.Add(script);
                c.Units.Add(ch.NewestMs(ch.FindPath("unitview")));
                c.Buildings.Add(ch.NewestMs(ch.FindPath("buildings")));
                c.Draws.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame));
                c.Objects.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame));
                c.Prims.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame));
            }
            last = now;
            benchBytes += GC.GetAllocatedBytesForCurrentThread() - own;
        }
        bytes = GC.GetTotalAllocatedBytes(true) - bytes - benchBytes; // 0.51: without the numbers this loop writes down
        mainBytes = GC.GetAllocatedBytesForCurrentThread() - mainBytes - benchBytes;
        Profiler.SetEnabled(false);
        Profiler.TrackAllocations = false;
        var u = _world.Units;
        double avg = c.Frames.Average();
        GD.Print(Invariant($"[city47] {name}: fps {1000.0 / avg:0.0} | frame avg/p99/max {avg:0.00}/{Percentile(c.Frames, 0.99):0.00}/{c.Frames.Max():0.00} ms")
                 + Invariant($" | script avg/p99 {c.Script.Average():0.00}/{Percentile(c.Script, 0.99):0.00} ms | units {c.Units.Average():0.00} buildings {c.Buildings.Average():0.00} ms")
                 + Invariant($" | draws {c.Draws.Average():0} objects {c.Objects.Average():0} prims {c.Prims.Average() / 1000:0}k | gnomes full {u.FullModels} crowd {u.Instanced} far {u.FarDrawn} (far mesh {FarMeshes.LastBefore}->{FarMeshes.LastAfter} triangles)"));
        GD.Print(Invariant($"[city47]   memory static {OS.GetStaticMemoryUsage() / 1048576.0:0} MB, video {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed) / 1048576.0:0} MB, managed {GC.GetTotalMemory(false) / 1048576.0:0} MB, nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):0}")
                 + Invariant($" | GC gen0 {GC.CollectionCount(0) - gc0} gen2 {GC.CollectionCount(2) - gc2}, pauses {(GC.GetTotalPauseDuration() - pause).TotalMilliseconds:0.0} ms, {bytes / 1024.0 / frames:0.0} KB allocated a frame ({mainBytes / 1024.0 / frames:0.0} on the main thread)"));
        if (types != null)
            foreach (var line in types.Lines(frames)) GD.Print("[city47]   types: " + line);
        GD.Print("[city47]   script: " + string.Join(", ", secs.OrderByDescending(x => x.Value).Take(24).Select(x => Invariant($"{x.Key} {x.Value / frames:0.00}"))) + " ms a frame");
        GD.Print("[city47]   allocating: " + string.Join(", ", Profiler.Allocated.OrderByDescending(kv => kv.Value).Take(10).Select(kv => Invariant($"{kv.Key.Path} {kv.Value / 1024.0 / frames:0.0}"))) + " KB a frame");
        // 0.49: the simulation tick (part of "main"): where its time and its garbage come from.
        var tick = Profiler.Tick;
        double window = tick.WindowSeconds;
        tick.WindowSeconds = 600;
        tick.Compute(Stopwatch.GetTimestamp());
        tick.WindowSeconds = window;
        GD.Print(Invariant($"[city47]   tick: {tick.SampleCount / (double)frames:0.00} a frame, avg/p95/max {tick.AvgMs:0.00}/{tick.P95Ms:0.00}/{tick.MaxMs:0.00} ms: ")
                 + string.Join(", ", tick.Sections.Where(s => s.AvgMs >= 0.02).OrderByDescending(s => s.AvgMs).Take(24).Select(s => Invariant($"{s.Path} {s.AvgMs:0.00}"))));
        GD.Print("[city47]   tick allocating: " + string.Join(", ", Profiler.LapAllocations.OrderByDescending(kv => kv.Value).Take(10).Select(kv => Invariant($"{kv.Key} {kv.Value / 1024.0 / Math.Max(1, tick.SampleCount):0.0}"))) + " KB a tick");
        // 0.51: one line for tools/city_bench.ps1.
        GD.Print("[city47] result " + System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["view"] = name.Split(' ')[0], ["fps"] = Math.Round(1000.0 / avg, 1), ["scriptMs"] = Math.Round(c.Script.Average(), 2),
            ["tickMs"] = Math.Round(tick.AvgMs, 2), ["tickP95Ms"] = Math.Round(tick.P95Ms, 2),
            ["kbPerFrame"] = Math.Round(bytes / 1024.0 / frames, 1), ["mainKbPerFrame"] = Math.Round(mainBytes / 1024.0 / frames, 1),
            ["kbPerTick"] = Math.Round(Profiler.LapAllocations.Values.Sum() / 1024.0 / Math.Max(1, tick.SampleCount), 1),
            ["draws"] = Math.Round(c.Draws.Average()), ["primsK"] = Math.Round(c.Prims.Average() / 1000),
        }));
        Profiler.LapAllocations = null;
        return c;
    }

    /// <summary>--bench-census: what the drawn parts under <paramref name="root"/> are (by node name and class), with surfaces and shadow casters.</summary>
    static void City47Census(Node root)
    {
        var by = new Dictionary<string, (int Nodes, int Surfaces, int Shadow, int Ranged, long Tris)>();
        void Walk(Node n)
        {
            if (n is GeometryInstance3D g && g.IsVisibleInTree())
            {
                string name = new string(g.Name.ToString().Where(ch => !char.IsDigit(ch)).ToArray());
                string key = $"{g.GetClass()}:{(name.StartsWith('@') ? "@" : name)}";
                int surf = g is MeshInstance3D mi && mi.Mesh != null ? mi.Mesh.GetSurfaceCount() : g is MultiMeshInstance3D mm && mm.Multimesh?.Mesh != null ? mm.Multimesh.Mesh.GetSurfaceCount() : 1;
                var mesh = g is MeshInstance3D m2 ? m2.Mesh : (g as MultiMeshInstance3D)?.Multimesh?.Mesh;
                long tris = mesh?.GetFaces().Length / 3 ?? 0;
                if (g is MultiMeshInstance3D mm2) tris *= Math.Max(0, mm2.Multimesh.VisibleInstanceCount);
                var e = by.GetValueOrDefault(key);
                by[key] = (e.Nodes + 1, e.Surfaces + surf, e.Shadow + (g.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off ? 1 : 0), e.Ranged + (g.VisibilityRangeEnd > 0 ? 1 : 0), e.Tris + tris);
            }
            foreach (var c in n.GetChildren()) Walk(c);
        }
        Walk(root);
        GD.Print(Invariant($"[city47] census {root.Name}: {by.Values.Sum(v => v.Nodes)} drawn nodes, {by.Values.Sum(v => v.Surfaces)} surfaces, {by.Values.Sum(v => v.Shadow)} cast shadows, {by.Values.Sum(v => v.Ranged)} with a range"));
        foreach (var (k, v) in by.OrderByDescending(kv => kv.Value.Surfaces).Take(25))
            GD.Print(Invariant($"[city47]   {k}: {v.Nodes} nodes, {v.Surfaces} surfaces, {v.Shadow} shadow, {v.Ranged} ranged, {v.Tris / 1000.0:0.0}k triangles"));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    long _city47Thread;

    async Task RunBenchCity47()
    {
        _city47Thread = OperatingSystem.IsWindows() ? GetCurrentThreadId() : 0;
        var only = (_args.Get("bench-city") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        bool Runs(string k) => only.Length == 0 || only.Contains(k) || only.Contains("true");
        int count = int.TryParse(_args.Get("bench-buildings"), out int bn) ? bn : 600;
        int gnomes = int.TryParse(_args.Get("bench-gnomes"), out int gn) ? gn : 1500;
        int frames = int.TryParse(_args.Get("bench-frames"), out int fn) ? Math.Max(30, fn) : 400;
        string shots = _args.Get("bench-shots");
        int code = 0;
        try
        {
            GraphicsQuality.Legacy = _args.Has("bench-legacy"); // A/B: the detail levels of 0.46 in the same build
            if (int.TryParse(_args.Get("bench-preset"), out int preset))
            {
                GameSettings.Current.ChoosePreset(preset); // with its shadows and tree range, as in the options
                GameSettings.Current.Apply();
            }
            await WaitUntil(() => _world?.Terrain?.IsSettled == true, 40);
            _menu.Visible = false;
            CreateWorld(new NewWorldRequest($"City{DateTime.Now:HHmmss}", "4747", 10000, 10000));
            await WaitUntil(() => _state == State.Playing, 120);
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0;
            var p = _world.Player;
            var gen = _world.Generator;
            var rig = _world.Rig;
            int team = _authority.TeamOf(NetConst.HostNetId);
            var place = FindPlace(h => h > 3f && h < 20f, biome: "Grasland") ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(place.X, place.Z);
            rig.ZoomTo(40f, 50f);
            rig.SnapToTarget();
            await Wait(2);
            await WaitUntil(() => _world.Terrain.IsSettled, 60);
            var (builtIds, radius) = City47Build(place.X, place.Z, count, team, 47);
            int built = builtIds.Count;
            // Gnomes on the open ground of the town, a walking order every few seconds (BenchKeepBusy).
            var rng = new Random(11);
            int spawned = 0;
            for (int i = 0; i < gnomes * 4 && spawned < gnomes; i++)
            {
                double a = rng.NextDouble() * Math.Tau, r = 4 + Math.Sqrt(rng.NextDouble()) * radius;
                double x = place.X + Math.Cos(a) * r, z = place.Z + Math.Sin(a) * r;
                float h = gen.Height(x, z);
                if (h < 1.5f || h > 40f) continue;
                if (_authority.SpawnWorker(team, x, z) > 0) spawned++;
            }
            var busy = new Random(3);
            BenchKeepBusy(_authority, busy);
            await Wait(4);
            await WaitUntil(() => _world.Buildings.Settled && _world.Buildings.Count >= _session.Buildings.All.Count && _world.Terrain.IsSettled, 120);
            await Wait(2);
            GD.Print(Invariant($"[city47] town ready: {built} buildings within {radius:0} m, {spawned} gnomes, {_session.Buildings.All.Count} buildings in all, window {GetViewport().GetVisibleRect().Size}, preset {(GraphicsQuality.Legacy ? "0.46 (legacy)" : GraphicsQuality.Names[GraphicsQuality.Level])}"));
            if (_args.Has("bench-census"))
            {
                City47Census(_world.Buildings);
                City47Census(_world.Units);
            }
            ulong nextBusy = Time.GetTicksUsec() + 4_000_000;
            void Busy()
            {
                if (Time.GetTicksUsec() < nextBusy) return;
                nextBusy = Time.GetTicksUsec() + 4_000_000;
                BenchKeepBusy(_authority, busy);
            }
            float yaw0 = 0.4f;
            var views = new (string Key, string Name, float Distance, float Pitch)[]
            {
                ("near", "near (30 m)", 30f, 45f),
                ("mid", "mid (110 m)", 110f, 50f),
                ("far", "far (250 m, across the town)", 250f, 32f),
                ("top", "top (250 m, from above)", 250f, 70f),
            };
            foreach (var v in views)
            {
                if (!Runs(v.Key)) continue;
                rig.RotateTo(yaw0);
                rig.ZoomTo(v.Distance, v.Pitch);
                rig.SnapToTarget();
                await Frames(10);
                await WaitUntil(() => _world.Terrain.IsSettled, 30);
                await City47Run(v.Name, frames, i =>
                {
                    Busy();
                    rig.RotateTo(yaw0 + i * 0.004f);
                });
                if (Runs("split") && only.Length > 0)
                {
                    // Who draws and allocates: the same view with the buildings, then the units switched off (drawing and _Process).
                    foreach (var (label, node) in new (string, Node3D)[] { ("without buildings", _world.Buildings), ("without units", _world.Units) })
                    {
                        node.Visible = false;
                        node.ProcessMode = ProcessModeEnum.Disabled;
                        await City47Run($"{v.Key} {label}", Math.Min(frames, 150), i => Busy());
                        node.Visible = true;
                        node.ProcessMode = ProcessModeEnum.Inherit;
                    }
                }
                if (_args.Has("bench-cull")) await CityCull(v.Key, Busy);
                if (_args.Has("bench-parts") || _args.Has("bench-shadows") || _args.Has("bench-hud")) await CityParts(v.Key, Busy);
                if (shots is { Length: > 0 })
                {
                    System.IO.Directory.CreateDirectory(shots);
                    rig.RotateTo(yaw0); // the same picture every time, for comparing two versions
                    rig.SnapToTarget();
                    await Frames(20);
                    await Shot(shots, "city47_" + v.Key);
                }
            }
        }
        catch (Exception e)
        {
            GD.Print($"[city47] failed ok=False {e}");
            code = 1;
        }
        GetTree().Quit(code);
    }
}
