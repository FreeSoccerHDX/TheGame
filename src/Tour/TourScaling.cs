using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.19 tour step "scaling" (roadmap stage 47, docs/PERFORMANCE.md "0.19"): a 100 000 × 100 000 world works.
public partial class Main
{
    /// <summary>
    /// Single-player tour step "scaling" (--shots): saves the tour world, creates a new 100 000 × 100 000 m world
    /// ("Skalierung", generation time), teleports the hero to dry land near the far north-west corner (~ -45 km,
    /// -45 km), waits for the terrain to stream there, checks the floating origin (render coordinates stay small,
    /// float step at the world coordinate vs. the local one), lets the hero walk a found path and a worker walk a
    /// path there, opens the map at the corner, measures the frames (log only) and
    /// takes "scaling_ecke" and "scaling_karte", saves (size of the save) and loads the tour world again.
    /// A short load test (small preset, 2 s) runs in the same process at the end. Prints "[auto] scaling: … ok=…".
    /// </summary>
    async Task TourScaling(string dir)
    {
        if (_world?.Player == null || _save == null || _authority == null)
        {
            GD.Print("[auto] scaling: setup ok=False (no world)");
            return;
        }
        string back = _save.FolderPath;
        string bigFolder = null;
        var settings = GameSettings.Current;
        try
        {
            SaveNow(quiet: true);
            EnterMenu();
            await Wait(0.3);

            // 1) Generation of a 100 000² world.
            ulong g0 = Time.GetTicksMsec();
            CreateWorld(new NewWorldRequest($"Skalierung_{DateTime.Now:HHmmss}", "4242", 100000, 100000));
            await WaitUntil(() => _state == State.Playing && _world?.Player != null, 120);
            double startS = (Time.GetTicksMsec() - g0) / 1000.0;
            await WaitUntil(() => _world.Terrain.IsSettled, 60);
            double settleS = (Time.GetTicksMsec() - g0) / 1000.0;
            var gen = _world.Generator;
            bigFolder = _save?.FolderPath;
            bool created = _state == State.Playing && gen.Width == 100000 && gen.Depth == 100000;
            GD.Print(Inv($"[auto] scaling: world {gen.Width} x {gen.Depth} ({gen.MinX:0}..{gen.MaxX:0}), playing after {startS:0.0} s, terrain settled after {settleS:0.0} s ({_world.Terrain.ReadyCount} tiles), {gen.Factions.Sites.Count} settlements ok={created && _world.Terrain.IsSettled}"));

            // 2) The four far corners (the north-west one last; the next checks run there): the first dry, flat land
            //    along the diagonal from the corner inwards (the edge of the world is ocean).
            (double X, double Z)? Corner(int sx, int sz)
            {
                for (double t = 0.02; t < 0.45; t += 0.004)
                {
                    double x = sx < 0 ? gen.MinX + gen.Width * t : gen.MaxX - gen.Width * t;
                    double z = sz < 0 ? gen.MinZ + gen.Depth * t : gen.MaxZ - gen.Depth * t;
                    for (int k = 0; k < 16; k++)
                    {
                        double a = k * Math.Tau / 16, cx = x + Math.Cos(a) * 60, cz = z + Math.Sin(a) * 60;
                        float h = gen.Height(cx, cz), h2 = gen.Height(cx + 30, cz + 20);
                        if (h > 3f && h < 30f && h2 > 2f && h2 < 30f && !gen.InCave(cx, cz) && !gen.InSettlement(cx, cz)) return (cx, cz);
                    }
                }
                return null;
            }
            var p = _world.Player;
            (double X, double Z) c = default;
            int cornersOk = 0;
            foreach (var (dx, dz, name) in new[] { (1, 1, "SO"), (1, -1, "NO"), (-1, 1, "SW"), (-1, -1, "NW") })
            {
                if (Corner(dx, dz) is not { } spot)
                {
                    GD.Print($"[auto] scaling: no dry land near the {name} corner ok=False");
                    continue;
                }
                c = spot;
                ulong t0 = Time.GetTicksMsec();
                _world.TeleportPlayer(c.X, c.Z);
                _world.Rig.RotateTo(0.6f);
                _world.Rig.ZoomTo(30f, 48f);
                _world.Rig.SnapToTarget();
                await Frames(3);
                await WaitUntil(() => _world.Terrain.IsSettled, 60);
                double streamS = (Time.GetTicksMsec() - t0) / 1000.0;
                await Wait(0.4);
                float ground = p.GroundAt(p.WorldX, p.WorldZ);
                bool streamed = _world.Terrain.IsSettled && _world.Terrain.ReadyCount > 0 && Math.Abs(p.Elevation - Math.Max(ground, 0f)) < 1.5f
                                && Dist(p.WorldX, p.WorldZ, c.X, c.Z) < 3 && Math.Abs(ground - gen.Height(p.WorldX, p.WorldZ)) < 0.5f;
                if (streamed) cornersOk++;
                GD.Print(Inv($"[auto] scaling: corner {name} ({p.WorldX:0}, {p.WorldZ:0}) {Dist(p.WorldX, p.WorldZ, 0, 0) / 1000:0.0} km from the centre, terrain settled after {streamS:0.0} s ({_world.Terrain.ReadyCount}/{_world.Terrain.DesiredCount} tiles), feet {p.Elevation:0.00} ground {ground:0.00} ok={streamed}"));
            }
            // 3) Floating origin: the render coordinates stay small, so there is no float jitter.
            var local = p.Position;
            var cam = _world.Rig.Camera.GlobalPosition;
            float worldStep = MathF.BitIncrement((float)Math.Abs(p.WorldX)) - (float)Math.Abs(p.WorldX);
            float localStep = MathF.BitIncrement(Math.Abs(local.X) + 1f) - (Math.Abs(local.X) + 1f);
            bool origin = Math.Abs(_world.OriginX - p.WorldX) < 600 && Math.Abs(_world.OriginZ - p.WorldZ) < 600
                          && Math.Abs(local.X) < 600 && Math.Abs(local.Z) < 600 && cam.Length() < 2000;
            GD.Print(Inv($"[auto] scaling: origin ({_world.OriginX}, {_world.OriginZ}), hero local ({local.X:0.0}, {local.Z:0.0}), camera local {cam.Length():0} m; float step at the world coordinate {worldStep * 1000:0.00} mm, local {localStep * 1000:0.000} mm ok={origin}"));

            // 4) Paths far away: the hero walks a found path, a worker too; frames are smooth (no jumps).
            var goal = FindPlace(h => h > 2f && h < 30f, near: (p.WorldX + 22, p.WorldZ + 16)) ?? (p.WorldX + 22, p.WorldZ + 16);
            double sx = p.WorldX, sz = p.WorldZ;
            p.WalkTo(goal.X, goal.Z);
            var steps = new List<double>();
            double lx = p.WorldX, lz = p.WorldZ;
            double w0 = TestClock, lastDelta = GetProcessDeltaTime();
            int jumps = 0;
            while (p.HasTarget && TestClock - w0 < 20)
            {
                await Frames(1);
                double step = Dist(lx, lz, p.WorldX, p.WorldZ), delta = GetProcessDeltaTime();
                steps.Add(step);
                // A long frame moves him farther: a jump is more than he can run in the frame time.
                if (step > Math.Max(1.5, World.PlayerCharacter.RunSpeed * 1.5 * Math.Max(delta, lastDelta))) jumps++;
                (lx, lz, lastDelta) = (p.WorldX, p.WorldZ, delta);
            }
            double walked = Dist(sx, sz, p.WorldX, p.WorldZ), left = Dist(p.WorldX, p.WorldZ, goal.X, goal.Z);
            double maxStep = steps.Count == 0 ? 0 : steps.Max();
            bool heroPath = walked > 10 && left < 3 && jumps == 0;
            GD.Print(Inv($"[auto] scaling: hero path {walked:0.0} m in {TestClock - w0:0.0} s, {left:0.0} m from the goal, largest step per frame {maxStep:0.00} m, {jumps} jumps ok={heroPath}"));

            int team = _authority.TeamOf(NetConst.HostNetId);
            long wid = _authority.SpawnWorker(team, p.WorldX + 3, p.WorldZ + 2);
            long searches0 = _authority.UnitStats.PathSearches;
            var target = FindPlace(h => h > 2f && h < 30f, near: (p.WorldX - 30, p.WorldZ + 25)) ?? (p.WorldX - 30, p.WorldZ + 25);
            _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { wid }, UnitOrder.Move, target.X, target.Z));
            await WaitUntil(() => _session.Units.Get(wid) is { } u && u.Order == UnitOrder.Idle, 25);
            var wu = _session.Units.Get(wid);
            double wLeft = wu == null ? -1 : Dist(wu.X, wu.Z, target.X, target.Z);
            bool workerPath = wu != null && wLeft >= 0 && wLeft < 3 && _authority.UnitStats.PathSearches > searches0;
            GD.Print(Inv($"[auto] scaling: worker path at ({target.X:0}, {target.Z:0}): {wLeft:0.0} m from the goal, path searches {_authority.UnitStats.PathSearches - searches0} ok={workerPath}"));

            // 5) Frames at the corner (log only: they depend on the machine and its load) and the screenshot.
            _world.Rig.ZoomTo(34f, 50f);
            _world.Rig.SnapToTarget();
            await Wait(0.5);
            var frames = new List<double>();
            ulong last = Time.GetTicksUsec(), f0 = last;
            while (Time.GetTicksUsec() - f0 < 2_500_000)
            {
                await Frames(1);
                ulong now = Time.GetTicksUsec();
                frames.Add((now - last) / 1000.0);
                last = now;
            }
            double fps = 1000.0 / frames.Average();
            double p95 = frames.OrderBy(v => v).ElementAt((int)Math.Min(frames.Count - 1, Math.Floor(frames.Count * 0.95)));
            await Shot(dir, "scaling_ecke");
            GD.Print(Inv($"[auto] scaling: frames at the corner avg {frames.Average():0.0} ms p95 {p95:0.0} ms ({fps:0} FPS) (log only)"));

            // 6) The map at the corner.
            var map = MapWindow.Find(_hud);
            bool mapOk = false;
            if (map != null)
            {
                PressKey(Key.M);
                await Frames(3);
                ulong m0 = Time.GetTicksMsec();
                await WaitUntil(() => map.Terrain != null && map.Terrain.ReadyCount >= 6 && !map.Terrain.Busy, 30);
                double fill = (Time.GetTicksMsec() - m0) / 1000.0;
                await Shot(dir, "scaling_karte");
                mapOk = map.IsOpen && map.Terrain?.ReadyCount >= 6;
                GD.Print(Inv($"[auto] scaling: map at the corner: {map.Terrain?.ReadyCount ?? 0} chunks after {fill:0.0} s (avg {map.Terrain?.AverageMs ?? 0:0} ms per chunk), centre ({map.View.Context.CenterX:0}, {map.View.Context.CenterZ:0}) ok={mapOk}"));
                PressKey(Key.M);
                await Frames(2);
            }
            else GD.Print("[auto] scaling: no map window ok=False");

            // 7) Save size of the big world (generated terrain is not stored, only changes).
            _authority.RemoveUnit(wid);
            SaveNow(quiet: true);
            await WaitSaved(); // 0.20: written in the background
            long bytes = bigFolder != null && Directory.Exists(bigFolder)
                ? new DirectoryInfo(bigFolder).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => !f.FullName.Contains("backups")).Sum(f => f.Length) : -1;
            GD.Print(Inv($"[auto] scaling: save of the 100 000² world {bytes / 1024.0:0} KB ok={bytes > 0 && bytes < 2 * 1024 * 1024}"));
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] scaling failed: {e}");
            GD.Print("[auto] scaling: exception ok=False");
        }
        finally
        {
            // Back to the tour world (the following steps expect it).
            try
            {
                if (_state == State.Playing) SaveNow(quiet: true);
                EnterMenu();
                await Wait(0.3);
                var save = SaveSystem.ListWorlds().FirstOrDefault(s => s.FolderPath == back);
                if (save != null)
                {
                    LoadWorld(save);
                    await WaitUntil(() => _state == State.Playing && _world?.Player != null, 90);
                    await WaitUntil(() => _world.Terrain.IsSettled, 40);
                }
                if (bigFolder != null)
                {
                    var big = SaveSystem.ListWorlds().FirstOrDefault(s => s.FolderPath == bigFolder);
                    if (big != null) SaveSystem.DeleteWorld(big);
                }
                GD.Print(Inv($"[auto] scaling: back in '{_save?.Meta.Name}' ok={_state == State.Playing && _save?.FolderPath == back}"));
            }
            catch (Exception e)
            {
                GD.PushError($"[auto] scaling: back failed: {e}");
                GD.Print("[auto] scaling: back ok=False");
            }
        }

        // 8) Load test smoke: the small preset for 2 simulated seconds in this process (its own authority).
        try
        {
            var o = LoadBenchOptions.From(LoadBench.Preset("small"));
            o.Seconds = 2;
            o.Warmup = 1;
            o.WorldSize = 4096;
            o.Workers = 300;
            o.Buildings = 40;
            o.Enemies = 8;
            var gen = new Gnomeworks.World.WorldGenerator(o.Seed, o.WorldSize, o.WorldSize);
            o.WorldMin = gen.MinX;
            var changes = new WorldChanges(o.Seed) { Now = 1000 };
            var a = new GameAuthority(changes, new PileStore(), new Gnomeworks.World.ResourceFieldLookup(new Gnomeworks.World.ResourceField(gen, changes)))
            {
                GroundAt = (x, z) => gen.Height(x, z), BiomeAt = gen.Biomes.At, Village = new VillageStore(), Tech = new TechStore(), Settlements = gen.Factions,
                FactionStates = new FactionStore(), WorldEvents = new WorldEventStore(), EnemySpawning = false, Events = new EventBus(),
            };
            var r = LoadBench.Run(a, o, (x, z) => gen.Height(x, z), gen.FindSpawn());
            bool ok = r.Tick != null && r.Tick.MedianMs > 0 && r.Sections.Any(s => s.Name == "units") && r.LoadVerified && r.Workers == 300 && r.SnapshotBytes > 0;
            GD.Print(Inv($"[auto] scaling: load test smoke: {r.Summary} ok={ok}"));
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] scaling: load test smoke failed: {e}");
            GD.Print("[auto] scaling: load test smoke ok=False");
        }
    }
}
