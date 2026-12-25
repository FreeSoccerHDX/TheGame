using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.49: does the picture stop when something is seen for the first time?
//   <godot> --path . -- --bench-firstuse --saves=DIR --settings=FILE
// Every kind of building and of soldier appears in front of the camera, one after the other, twice. "[firstuse]" lines: the
// longest frame after each appearance (first and second time) and the pipelines the renderer had to compile while drawing.
public partial class Main
{
    static readonly RenderingServer.RenderingInfo[] Compilations49 =
    {
        RenderingServer.RenderingInfo.PipelineCompilationsCanvas, RenderingServer.RenderingInfo.PipelineCompilationsMesh,
        RenderingServer.RenderingInfo.PipelineCompilationsSurface, RenderingServer.RenderingInfo.PipelineCompilationsDraw,
        RenderingServer.RenderingInfo.PipelineCompilationsSpecialization,
    };

    static ulong[] Compiled49() => Compilations49.Select(RenderingServer.GetRenderingInfo).ToArray();

    async Task RunBenchFirstUse49()
    {
        try
        {
            await WaitUntil(() => _world?.Terrain?.IsSettled == true, 40);
            await Wait(4); // the jobs of the menu (MainWarmUp49.cs)
            _menu.Visible = false;
            CreateWorld(new NewWorldRequest($"First{DateTime.Now:HHmmss}", "4242", 10000, 10000));
            await WaitUntil(() => _state == State.Playing, 120);
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            var p = _world.Player;
            _authority.AllowDebugCommands = true;
            _world.Rig.ZoomTo(28f, 45f);
            _world.Rig.SnapToTarget();
            await Wait(3);
            const int team = VillageRules.DefaultTeam;
            var things = new List<(string Name, Func<Action> Show)>();
            foreach (var def in BuildingDatabase.All.Where(d => !RampRules.IsRamp(d) && !WayRules.IsLevelSite(d)))
                things.Add((def.Id, () =>
                {
                    var b = _authority.Buildings.Add(new Building { Def = def.Id, X = (int)p.WorldX + 3, Z = (int)p.WorldZ + 3, Team = team });
                    return () => _authority.Buildings.Remove(b.Id);
                }));
            foreach (var troop in TroopDatabase.All)
                things.Add((troop.Id, () =>
                {
                    var u = _authority.SpawnSoldier(team, troop.Id, p.WorldX + 2, p.WorldZ + 1);
                    return () => { if (u != null) _authority.Units.Remove(u.Id); };
                }));
            var clock = new Stopwatch();
            var calm = new List<double>();
            for (int i = 0; i < 120; i++)
            {
                clock.Restart();
                await Frames(1);
                calm.Add(clock.Elapsed.TotalMilliseconds);
            }
            calm.Sort();
            GD.Print(Invariant($"[firstuse] models: {World.ModelStore.Prepared} prepared by the worker thread, all ready {World.ModelStore.Ready}, video memory {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB"));
            GD.Print(Invariant($"[firstuse] {things.Count} things; empty picture: median {calm[60]:0.0} ms, p95 {calm[113]:0.0} ms; compiled so far (canvas/mesh/surface/draw/specialization) {string.Join("/", Compiled49())}"));
            var worst = new Dictionary<string, double[]>();
            for (int round = 0; round < 2; round++)
            {
                var before = Compiled49();
                foreach (var (name, show) in things)
                {
                    var c0 = Compiled49();
                    long t0 = Stopwatch.GetTimestamp();
                    var hide = show();
                    double max = 0, made = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                    for (int f = 0; f < 8 || f < 200 && _world.Buildings.AddsWaiting > 0; f++) // 0.51: a mine comes a few frames later
                    {
                        clock.Restart();
                        await Frames(1);
                        max = Math.Max(max, clock.Elapsed.TotalMilliseconds);
                    }
                    hide();
                    await Frames(3);
                    if (!worst.TryGetValue(name, out var w)) worst[name] = w = new double[2];
                    w[round] = max + made;
                    var c1 = Compiled49();
                    if (round == 0 && c1[3] > c0[3]) GD.Print($"[firstuse]   {name}: {c1[3] - c0[3]} pipelines compiled in the middle of drawing");
                }
                var after = Compiled49();
                GD.Print($"[firstuse] round {round + 1}: compiled {string.Join("/", after.Select((v, i) => v - before[i]))}");
            }
            GD.Print("[firstuse] longest frames first time (second time): " + string.Join(", ", worst.OrderByDescending(w => w.Value[0]).Take(20).Select(w => Invariant($"{w.Key} {w.Value[0]:0} ({w.Value[1]:0})"))));
            GD.Print(Invariant($"[firstuse] all: first time avg {worst.Values.Average(w => w[0]):0.0} ms, second time {worst.Values.Average(w => w[1]):0.0} ms; read back from the graphics card: {World.StaticBatch.ReadBacks} meshes; over 50 ms: {worst.Values.Count(w => w[0] > 50)} and {worst.Values.Count(w => w[1] > 50)}"));
        }
        catch (Exception e)
        {
            GD.Print($"[firstuse] failed: {e}");
        }
        GetTree().Quit(0);
    }
}
