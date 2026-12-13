using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;
using static System.FormattableString;

namespace ModularSandbox;

// 0.40 frame time of the build preview, a drawn wall line and item piles on the ground (docs/PERFORMANCE.md):
//   <godot> --path . -- --bench-perf40[=preview,wall,piles] [--bench-buildings=N (150)] [--bench-shots=DIR] --saves=DIR --settings=FILE
// A new world in the real game (picture, VSync off), a village of N buildings beside a cliff. One line per case:
//   "[perf40] <case>: frame avg/p95/max ms | script avg/max ms | ..."
// "script" = the measured sections of the main thread (profiler, without waiting for the GPU): comparable on a busy PC.
public partial class Main
{
    sealed class Perf40Case
    {
        public readonly List<double> Frames = new(), Script = new();
        public readonly Dictionary<string, List<double>> Parts = new();
        public double Draws;
    }

    /// <summary>Runs <paramref name="frames"/> frames; <paramref name="step"/> (frame index) runs before each.</summary>
    async Task<Perf40Case> Perf40Run(string name, int frames, Action<int> step, params string[] parts)
    {
        var c = new Perf40Case();
        foreach (var s in parts) c.Parts[s] = new List<double>();
        for (int i = 0; i < 10; i++)
        {
            step?.Invoke(0);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        Profiler.SetEnabled(false);
        Profiler.SetEnabled(true);
        int gc = GC.CollectionCount(2), gc0 = GC.CollectionCount(0);
        long bytes = GC.GetTotalAllocatedBytes();
        var pause = GC.GetTotalPauseDuration();
        long last = Stopwatch.GetTimestamp();
        double worst = 0;
        string worstText = "";
        for (int i = 0; i < frames; i++)
        {
            step?.Invoke(i);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            long now = Stopwatch.GetTimestamp();
            var ch = Profiler.Frame; // the overlay node closes one sample per frame while the profiler is on
            double script = 0;
            foreach (var r in ch.Roots) script += ch.NewestMs(r);
            if (i > 1)
            {
                c.Frames.Add(Profiler.Ms(now - last));
                c.Script.Add(script);
                foreach (var s in parts)
                    c.Parts[s].Add(ch.Sections.Where(x => x.Name == s).Sum(x => ch.NewestMs(x)));
                if (script > worst)
                {
                    worst = script;
                    worstText = Invariant($"frame {i}: ") + string.Join(" ", ch.Sections.Where(x => ch.NewestMs(x) > Math.Max(0.5, script * 0.1)).Select(x => Invariant($"{x.Path}={ch.NewestMs(x):0.0}")));
                }
                c.Draws = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
            }
            last = now;
        }
        Profiler.SetEnabled(false);
        string Stat(List<double> v) => Invariant($"{v.Average():0.00}/{Percentile(v, 0.95):0.00}/{v.Max():0.00}");
        GD.Print(Invariant($"[perf40] {name}: frame avg/p95/max {Stat(c.Frames)} ms | script {Stat(c.Script)} ms | ")
                 + string.Join(" | ", parts.Select(s => $"{s} {Stat(c.Parts[s])} ms")) + Invariant($" | draws {c.Draws:0}, nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):0}"));
        GD.Print(Invariant($"[perf40]   GC gen0 {GC.CollectionCount(0) - gc0} gen2 {GC.CollectionCount(2) - gc}, pauses {(GC.GetTotalPauseDuration() - pause).TotalMilliseconds:0.0} ms, {(GC.GetTotalAllocatedBytes() - bytes) / 1024.0 / frames:0} KB allocated a frame; slowest {worstText}"));
        return c;
    }

    async Task RunBenchPerf40()
    {
        var only = (_args.Get("bench-perf40") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        bool Runs(string k) => only.Length == 0 || only.Contains(k) || only.Contains("true");
        int count = int.TryParse(_args.Get("bench-buildings"), out int bn) ? bn : 150;
        try
        {
            await WaitUntil(() => _world?.Terrain?.IsSettled == true, 40);
            _menu.Visible = false;
            CreateWorld(new NewWorldRequest($"Perf{DateTime.Now:HHmmss}", "4242", 10000, 10000));
            await WaitUntil(() => _state == State.Playing, 120);
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0;
            var p = _world.Player;
            var gen = _world.Generator;
            var rig = _world.Rig;
            var menu = _hud.Build;
            const int team = VillageRules.DefaultTeam;
            _authority.AllowDebugCommands = true;
            var mine = BuildingDatabase.Get(MineRules.Mine);
            if (MineWallSpot(p.WorldX, p.WorldZ, 900, (x, z, r) => MineCheckNoReach(mine, x, z, r)) is not { } ws)
            {
                GD.Print("[perf40] no cliff ok=False");
                GetTree().Quit(1);
                return;
            }
            var (sx, sz) = MineFront(mine, ws.X, ws.Z, ws.Rotation, 9.0, 3.0);
            _world.TeleportPlayer(sx, sz);
            rig.RotateTo(MineYaw(ws.Rotation) + 0.3f);
            rig.ZoomTo(30f, 45f);
            rig.SnapToTarget();
            await Wait(2);
            await WaitUntil(() => _world.Terrain.IsSettled, 60);
            // The village: storehouses, houses, fields on free flat ground 12..90 m around; six mines at other walls.
            var kinds = new[] { VillageRules.Storehouse, FoodRules.Gatherer, "building.chest", "building.palisade" }.Select(BuildingDatabase.Get).Where(d => d != null).ToArray();
            var rng = new Random(7);
            int built = 0;
            for (int t = 0; t < 20000 && built < count; t++)
            {
                double a = rng.NextDouble() * Math.Tau, r = 12 + Math.Sqrt(rng.NextDouble()) * 90;
                int bx = (int)(sx + Math.Cos(a) * r), bz = (int)(sz + Math.Sin(a) * r), rot = rng.Next(4);
                var def = kinds[built % kinds.Length];
                if (GameAuthority.PlacementProblem(def, bx, bz, rot, (px, pz) => gen.Height(px, pz), _authority.Nodes, _session.Changes, _session.Buildings) != null) continue;
                _authority.Buildings.Add(new Building { Def = def.Id, X = bx, Z = bz, Rotation = rot, Team = team });
                built++;
            }
            var skip = new HashSet<(int, int)> { (ws.X, ws.Z) };
            int mines = 0;
            for (; mines < 6; mines++)
            {
                if (MineWallSpot(sx, sz, 400, (x, z, r) => MineCheckNoReach(mine, x, z, r), skip: skip) is not { } m) break;
                skip.Add((m.X, m.Z));
                _authority.Buildings.Add(new Building { Def = mine.Id, X = m.X, Z = m.Z, Rotation = m.Rotation, Team = team });
            }
            foreach (var d in BuildingDatabase.All)
                foreach (var c in d.Cost ?? new()) _authority.VillageDeposit(team, c.Item, c.Amount * 60);
            await Wait(4);
            GD.Print(Invariant($"[perf40] world ready: {built} buildings, {mines} mines, {_session.Buildings.All.Count} in all, window {GetViewport().GetVisibleRect().Size}"));

            // Along the wall: 10 m to each side of the spot, 1..3 m in front of it. One cell further every 3 frames.
            Vector2 Cliff(int i)
            {
                double s = Math.Sin(i / 60.0) * 10, ahead = -mine.SizeZ * 0.5 + 1 + Math.Sin(i / 17.0);
                var (x, z) = MineFront(mine, ws.X, ws.Z, ws.Rotation, ahead, s);
                return GroundScreen(x, z);
            }
            Vector2 Open(int i)
            {
                double s = Math.Sin(i / 60.0) * 10;
                var (x, z) = MineFront(mine, ws.X, ws.Z, ws.Rotation, 11 + Math.Sin(i / 17.0), s);
                return GroundScreen(x, z);
            }
            const int F = 400;
            if (Runs("preview"))
            {
                menu.SetMode(BuildMenu.Mode.None);
                menu.Open();
                await Perf40Run("nothing in hand (menu open)", F, null, "ui", "buildings");
                foreach (var (label, def) in new[] { ("storehouse", BuildingDatabase.Get(VillageRules.Storehouse)), ("town centre", BuildingDatabase.Get(VillageRules.TownCenter)), ("gate", BuildingDatabase.Get("building.gate")), ("mine", mine) })
                {
                    if (def == null) continue;
                    menu.Select(def.Id);
                    await Perf40Run($"{label}, pointer still", F, _ => menu.PointerOverride = Open(0), "ui", "buildings");
                    await Perf40Run($"{label}, moving on open ground", F, i => menu.PointerOverride = Open(i), "ui", "buildings");
                    if (def != mine) continue;
                    await Perf40Run($"{label}, still at the cliff", F, _ => menu.PointerOverride = Cliff(0), "ui", "buildings");
                    await Perf40Run($"{label}, moving along the cliff", F, i => menu.PointerOverride = Cliff(i), "ui", "buildings");
                    if (_args.Get("bench-shots") is { Length: > 0 } dir) await Shot(dir, "perf40_mine");
                }
                menu.PointerOverride = null;
                menu.SetMode(BuildMenu.Mode.None);
                menu.Close();
                // The frames after a click: a storehouse and a mine are placed, then the mine grows and is finished.
                Building put = null;
                void Put(BuildingDef d, int x, int z, int rot)
                {
                    if (put != null) return;
                    long t0 = Stopwatch.GetTimestamp();
                    put = _authority.Buildings.Add(new Building { Def = d.Id, X = x, Z = z, Rotation = rot, Team = team, Construction = 0f });
                    GD.Print(Invariant($"[perf40] {d.Id} site shown in {Profiler.Ms(Stopwatch.GetTimestamp() - t0):0.0} ms"));
                }
                await Perf40Run("storehouse site placed", 60, i => { if (i == 20) Put(BuildingDatabase.Get(VillageRules.Storehouse), (int)sx, (int)sz, 0); }, "buildings", "hero");
                put = null;
                await Perf40Run("mine site placed", 60, i => { if (i == 20) Put(mine, ws.X, ws.Z, ws.Rotation); }, "buildings", "hero");
                await Perf40Run("mine finished", 60, i => { if (i == 20 && put?.Construction != null) _authority.AddBuildWork(put.Id, 1000); }, "buildings", "hero");
            }
            if (Runs("wall"))
            {
                _authority.TechGating = _ => false; // the stone wall without its research
                menu.LockOf = _ => null;
                foreach (var id in new[] { "building.palisade", "building.palisade", "building.stone_wall" })
                {
                    var def = BuildingDatabase.Get(id);
                    if (def == null) continue;
                    // A line of 40 cells on free ground: the direction and place with the most free cells.
                    (int X, int Z, bool Along, int Free) best = default;
                    for (int t = 0; t < 400; t++)
                    {
                        int lx = (int)(sx + rng.Next(-30, 30)), lz = (int)(sz + rng.Next(-30, 30));
                        foreach (bool along in new[] { true, false })
                        {
                            int free = 0;
                            for (int k = 0; k < 40; k++)
                                if (GameAuthority.PlacementProblem(def, along ? lx + k : lx, along ? lz : lz + k, along ? 0 : 1, (px, pz) => gen.Height(px, pz), _authority.Nodes, _session.Changes, _session.Buildings) == null) free++;
                            if (free > best.Free) best = (lx, lz, along, free);
                        }
                    }
                    int x1 = best.Along ? best.X + 39 : best.X, z1 = best.Along ? best.Z : best.Z + 39;
                    _world.TeleportPlayer(best.X + (x1 - best.X) / 2 + 2, best.Z + (z1 - best.Z) / 2 + 2);
                    rig.SnapToTarget();
                    await Wait(1.5);
                    await WaitUntil(() => _world.Terrain.IsSettled, 30);
                    menu.Open();
                    menu.Select(def.Id);
                    menu.BeginWallLine(best.X, best.Z);
                    await Perf40Run($"{id}: 40 cells in the preview, pointer still", 200, _ => menu.PointerOverride = GroundScreen(x1 + 0.5, z1 + 0.5), "ui");
                    await Perf40Run($"{id}: 40 cells in the preview, moving", 200, i => menu.PointerOverride = GroundScreen(best.X + (x1 - best.X) * (0.8 + 0.2 * Math.Sin(i / 20.0)) + 0.5, best.Z + (z1 - best.Z) * (0.8 + 0.2 * Math.Sin(i / 20.0)) + 0.5), "ui");
                    menu.PointerOverride = null;
                    int before = _session.Buildings.All.Count;
                    double sendMs = 0;
                    await Perf40Run($"{id}: line of {best.Free} free cells placed", 240, i =>
                    {
                        if (i != 20 || sendMs > 0) return;
                        long t0 = Stopwatch.GetTimestamp();
                        string refused = menu.EndWallLine(x1, z1);
                        sendMs = Profiler.Ms(Stopwatch.GetTimestamp() - t0);
                        if (refused != null) GD.Print($"[perf40] {id}: refused: {refused}");
                    }, "ui", "buildings", "authority", "hero", "hero.move", "hero.highlight", "hero.jobs");
                    GD.Print(Invariant($"[perf40] {id}: {_session.Buildings.All.Count - before} segments, EndWallLine call {sendMs:0.00} ms (inside a frame, not a profiler section)"));
                    long t1 = Stopwatch.GetTimestamp();
                    bool fin = false;
                    await Perf40Run($"{id}: all sites finished at once", 120, i =>
                    {
                        if (i != 20 || fin) return;
                        fin = true;
                        foreach (var b in _session.Buildings.All.Where(b => b.Construction != null).ToList()) _authority.AddBuildWork(b.Id, 1000);
                    }, "ui", "buildings", "authority");
                    menu.Close();
                }
            }
            if (Runs("piles"))
            {
                _world.TeleportPlayer(sx, sz);
                rig.ZoomTo(45f, 50f);
                rig.SnapToTarget();
                await Wait(2);
                var items = new[] { "item.wood", "item.stone", "item.sticks", "item.planks", "item.fiber", "item.iron_ore", "item.coal", "item.berries" }.Where(i => ItemDatabase.Get(i) != null).ToArray();
                foreach (int step in new[] { 0, 100, 1000, 5000, -1000, -5000 }) // negative: the same with 60 workers who clear them away
                {
                    int n = Math.Abs(step);
                    var crew = new List<long>();
                    if (step < 0)
                        for (int k = 0; k < 60; k++) crew.Add(_authority.SpawnWorker(team, sx + k % 8 - 4, sz + k / 8 - 4));
                    // Spread like a battlefield or clearing: n piles on a disc that grows with sqrt(n) (up to 110 m).
                    double rad = Math.Min(110, 12 + Math.Sqrt(n) * 2.2);
                    var prng = new Random(n);
                    long t0 = Stopwatch.GetTimestamp();
                    for (int k = 0; k < n; k++)
                    {
                        double a = prng.NextDouble() * Math.Tau, r = Math.Sqrt(prng.NextDouble()) * rad;
                        _session.Piles.Drop(sx + Math.Cos(a) * r, sz + Math.Sin(a) * r, new[] { new ItemStack(items[prng.Next(items.Length)], 1 + prng.Next(20)) });
                    }
                    double dropMs = Profiler.Ms(Stopwatch.GetTimestamp() - t0);
                    await Wait(3);
                    long items0 = _session.Piles.All.Sum(x => x.Items.Sum(e => (long)e.Count));
                    Profiler.Tick.WindowSeconds = 3;
                    if (step < 0) // the same simulated time in every version, so the carriers are at work whatever the frame rate
                    {
                        long until = _authority.SimTick + 30 * 20;
                        await WaitUntil(() => _authority.SimTick >= until, 120);
                        GD.Print(Invariant($"[perf40]   after 20 s of simulation: {crew.Count(id => _session.Units.Get(id)?.Order == UnitOrder.Haul)} of {crew.Count} haul, items {items0} -> {_session.Piles.All.Sum(x => x.Items.Sum(e => (long)e.Count))}"));
                    }
                    await Perf40Run($"{n} piles{(step < 0 ? " + 60 workers" : "")} dropped ({_session.Piles.All.Count} lying, {items0} items)", F, null, "piles", "hero", "authority");
                    var tick = Profiler.Tick;
                    tick.Compute(Stopwatch.GetTimestamp());
                    long s0 = Stopwatch.GetTimestamp();
                    int bytes = NetCodec.Encode(new WelcomeMsg(BenchClient, "bench", null, new WorldSnapshot { Piles = _session.Piles.All.Select(x => x.Clone()).ToList() }, null, null, 0)).Length;
                    GD.Print(Invariant($"[perf40]   {n} piles: drop {dropMs:0.0} ms, authority tick avg {tick.AvgMs:0.000} p95 {tick.P95Ms:0.000} max {tick.MaxMs:0.00} ms, snapshot part {bytes / 1024.0:0.0} KB in {Profiler.Ms(Stopwatch.GetTimestamp() - s0):0.0} ms"));
                    if (_args.Get("bench-shots") is { Length: > 0 } dir) await Shot(dir, $"perf40_piles{n}");
                    if (step < 0)
                    {
                        long left = _session.Piles.All.Sum(x => x.Items.Sum(e => (long)e.Count));
                        GD.Print(Invariant($"[perf40]   workers: {crew.Count(id => _session.Units.Get(id)?.Order == UnitOrder.Haul)} of {crew.Count} haul, items lying {items0} -> {left}, piles {_session.Piles.All.Count}"));
                        tick.Compute(Stopwatch.GetTimestamp());
                        foreach (long id in crew) _authority.RemoveUnit(id);
                    }
                    foreach (var x in _session.Piles.All.ToList()) _session.Piles.Remove(x.Id);
                    await Frames(5);
                }
            }
        }
        catch (Exception e)
        {
            GD.Print($"[perf40] failed: {e}");
        }
        GD.Print("[perf40] done");
        GetTree().Quit(0);
    }
}
