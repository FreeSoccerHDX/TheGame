using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.37 camera points (CameraFocusRules, GameAuthority.CameraFocus.cs, MainCameraFocus.cs): tour step "camview" and
// multiplayer step "camview". What the camera looks at runs the exact simulation and (guests) is synced five times a
// second, also with the free camera far from the hero; the far → near switch is blended (UnitView.Smooth).
public partial class Main
{
    /// <summary>
    /// Tour step "camview": six workers walking to and fro and two wolves ~245 m from the hero run coarsely; the free
    /// camera pans to 185 m from the hero and looks at them: they switch to the exact simulation (one worker stood inside
    /// a building and is put on a free spot), and their drawn figures move without a jump (largest step beyond their own
    /// walking per frame). The cost (unit simulation ms per second, active units) with the camera there and zoomed out is
    /// printed; zoomed out far the units run coarsely again. Prints "[auto] camview-…: … ok=…".
    /// </summary>
    async Task TourCameraView37(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var view = _world.Units;
        double hx = p.WorldX, hz = p.WorldZ;
        float dist0 = rig.TargetDistance, pitch0 = rig.TargetPitch, yaw0 = rig.TargetYaw;
        var workers = new List<long>();
        Building block = null;
        double ux = 0, uz = 0;
        try
        {
            if (_authority == null || view == null)
            {
                GD.Print("[auto] camview-switch: no local authority ok=False");
                return;
            }
            rig.SetFreeMode(false);
            _session.Actions.Send(new DebugSpawnEnemyCommand(null, hx, hz, 0)); // leftovers of earlier steps
            // The group stands 245 m away (beyond the hero's near radius and its hysteresis) on the hero's level.
            double ang = 0.4;
            (ux, uz) = FlatWalkTarget(hx, hz, 245, ang);
            double len = Dist(ux, uz, hx, hz), dx = (ux - hx) / len, dz = (uz - hz) / len;
            double fx = hx + dx * 188, fz = hz + dz * 188; // camera focus: within the free camera's 190 m
            double wx = ux - dz * 30, wz = uz + dx * 30; // wolves 30 m to the side
            _session.Actions.Send(new DebugSpawnEnemyCommand(null, ux, uz, 0));
            _session.Actions.Send(new DebugSpawnEnemyCommand(null, wx, wz, 0));
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(6, ux, uz));
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, wx, wz, 2));
            await Wait(0.5);
            if (!InGame) return;
            var spawned = _session.Units.All.Where(u => !known.Contains(u.Id)).ToList();
            workers.AddRange(spawned.Where(u => u.Kind == UnitRules.Worker).Select(u => u.Id));
            var wolves = spawned.Where(u => u.Kind == CombatRules.Wolf).Select(u => u.Id).ToList();
            // Five workers walk to and fro, one stays (it will stand inside a building when the camera comes).
            var walkers = workers.Skip(1).ToList();
            long stuck = workers.FirstOrDefault();
            double ax = ux + dx * 18, az = uz + dz * 18;
            _session.Actions.Send(new UnitOrderCommand(walkers, UnitOrder.Move, ax, az));
            await Wait(1.5);
            if (!InGame) return;
            int coarseBefore = workers.Concat(wolves).Count(_authority.IsUnitCoarse);
            bool okCoarse = workers.Count == 6 && wolves.Count == 2 && coarseBefore == 8;
            GD.Print(Inv($"[auto] camview-far: 6 workers and 2 wolves {Dist(ux, uz, hx, hz):0} m from the hero, camera at the hero: coarse {coarseBefore}/8 ok={okCoarse}"));

            // Unit costs with the camera at the hero (the group coarse).
            string partsFar = "", partsNear = "";
            var far = await UnitCost(3.0, t => partsFar = t);

            // The coarse worker ended up in a building (coarse walking goes straight through): the switch puts it on a free spot.
            var stuckUnit = _authority.Units.Get(stuck);
            double sx0 = 0, sz0 = 0;
            if (stuckUnit != null)
            {
                _session.Actions.Send(new UnitOrderCommand(new List<long> { stuck }, UnitOrder.Idle, 0, 0));
                block = _authority.Buildings.Add(new Building { Def = "building.chest", X = (int)Math.Floor(stuckUnit.X), Z = (int)Math.Floor(stuckUnit.Z), Owner = "tour" });
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(block.Clone(), 0));
                var fp = block.GetFootprint();
                (stuckUnit.X, stuckUnit.Z) = (sx0, sz0) = (fp.CenterX, fp.CenterZ);
            }

            // The free camera pans there and looks at the group (camera on the hero's side).
            view.WatchSteps = workers.Concat(wolves).ToHashSet();
            view.ResetShownSteps();
            int blends0 = view.Blends, reports0 = CameraReportsSent;
            long rec0 = _authority.UnitStats.Reconstructed;
            rig.SetFreeMode(true);
            float yaw = (float)Math.Atan2(-dx, -dz);
            rig.SetView(new Vector3((float)(fx - _world.OriginX), 0f, (float)(fz - _world.OriginZ)), yaw, 35f, 45f);
            var shown0 = view.WatchSteps.ToDictionary(id => id, id => view.ShownPosition(id));
            bool switched = await WaitFor(() => !InGame || workers.Concat(wolves).All(id => !_authority.IsUnitCoarse(id)), 4);
            double tSwitch = 0;
            ulong t0 = SimMsec();
            // Walk the group back while the camera looks (the full simulation searches paths now).
            await Wait(0.8);
            _session.Actions.Send(new UnitOrderCommand(walkers, UnitOrder.Move, ux - dx * 6, uz - dz * 6));
            await Wait(3.2);
            if (!InGame) return;
            tSwitch = (SimMsec() - t0) / 1000.0;
            bool hasCam = _authority.TryGetCameraPoint(NetConst.HostNetId, out double cx, out double cz);
            double shift = stuckUnit != null ? Dist(stuckUnit.X, stuckUnit.Z, sx0, sz0) : 0;
            bool outOfChest = block == null || stuckUnit == null || block.GetFootprint().DistanceTo(stuckUnit.X, stuckUnit.Z) >= UnitRules.Radius - 0.05;
            double moved = walkers.Concat(wolves).Select(id => shown0.GetValueOrDefault(id) is { } a && view.ShownPosition(id) is { } b ? Dist(a.X, a.Z, b.X, b.Z) : 0).DefaultIfEmpty(0).Max();
            int walkersMoved = walkers.Count(id => shown0.GetValueOrDefault(id) is { } a && view.ShownPosition(id) is { } b && Dist(a.X, a.Z, b.X, b.Z) > 2);
            long rec = _authority.UnitStats.Reconstructed - rec0;
            bool okNear = switched && hasCam && Dist(cx, cz, fx, fz) < 10 && CameraReportsSent > reports0 && rec >= 6;
            GD.Print(Inv($"[auto] camview-near: free camera {Dist(fx, fz, hx, hz):0} m from the hero (camera point {(hasCam ? "set" : "none")} {Dist(cx, cz, fx, fz):0.0} m off, {CameraReportsSent - reports0} reports): all near={switched}, reconstructed {rec} ok={okNear}"));
            bool okSmooth = outOfChest && view.MaxShownExcess < 0.5 && walkersMoved >= 3 && moved > 3;
            GD.Print(Inv($"[auto] camview-smooth: largest step beyond walking {view.MaxShownExcess:0.00} m (unit #{view.MaxShownExcessUnit}), blends {view.Blends - blends0}, worker in the chest moved {shift:0.00} m to a free spot (out={outOfChest}), {walkersMoved}/{walkers.Count} walkers moved, most {moved:0.0} m in {tSwitch:0.0} s ok={okSmooth}"));
            await Shot(dir, "camview");

            // Cost with the camera point (the group near), then zoomed out far: no camera point, the group coarse again.
            await Wait(1.0); // after the switch's path searches
            var near = await UnitCost(3.0, t => partsNear = t);
            rig.ZoomTo((float)CameraFocusRules.MaxZoomDistance + 40f, 55f);
            bool coarseAgain = await WaitFor(() => !InGame || workers.Concat(wolves).All(_authority.IsUnitCoarse), 5);
            bool camGone = !_authority.TryGetCameraPoint(NetConst.HostNetId, out _, out _);
            // Bounded: the camera adds at most one disc of 150 m per player (overlapping the hero's 200 m with the free
            // camera's 190 m limit); per extra active unit the cost must stay that of a unit near the hero.
            // 0.38: counted in simulation work, not milliseconds (wall time failed under load): every active unit takes at
            // most one full step per tick (no extra steps for the camera's units), and the path searches stay inside the
            // per-tick expansion budget (GameAuthority.UnitSearchExpandMax) in every tick. The ms are printed as information.
            int extra = Math.Max(1, near.Active - far.Active);
            double stepsPerUnit = (near.StepsPerTick - far.StepsPerTick) / extra;
            double expPerUnit = (near.ExpandedPerTick - far.ExpandedPerTick) / extra;
            int expandCap = GameAuthority.UnitSearchExpandMax + GameAuthority.SearchSlice;
            bool StepsOk(UnitWork w) => w.Ticks > 0 && w.StepsPerTick <= w.AvgActive * 1.02 + 0.5;
            bool okCost = StepsOk(near) && StepsOk(far) && near.AvgActive > far.AvgActive
                          && near.MaxExpandedPerTick <= expandCap && far.MaxExpandedPerTick <= expandCap;
            GD.Print(Inv($"[auto] camview-cost: unit work with the camera at the hero ({far.Active} active units) {far.StepsPerTick:0.00} steps/tick, {far.ExpandedPerTick:0.0} search expansions/tick; with the free camera at the group ({near.Active} active) {near.StepsPerTick:0.00} steps/tick, {near.ExpandedPerTick:0.0} expansions/tick (most {near.MaxExpandedPerTick}, budget {expandCap}): per extra active unit {stepsPerUnit:0.00} steps/tick, {expPerUnit:0.0} expansions/tick; info {far.Ms:0.00} -> {near.Ms:0.00} ms/s (near: {partsNear} | hero: {partsFar}) ok={okCost}"));
            GD.Print(Inv($"[auto] camview-zoom: zoomed out to {CameraFocusRules.MaxZoomDistance + 40:0} m: camera point dropped={camGone}, group coarse again={coarseAgain} ok={camGone && coarseAgain}"));
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] camview failed: {e}");
            GD.Print($"[auto] camview: exception ok=False {e.Message}");
        }
        finally
        {
            if (view != null) view.WatchSteps = null;
            if (_authority != null)
            {
                foreach (long id in workers) _authority.RemoveUnit(id);
                if (block != null)
                {
                    _authority.Buildings.Remove(block.Id);
                    _authority.Sink?.Broadcast(new BuildingRemovedEvent(block.Id, 0));
                }
            }
            if (InGame)
            {
                _session.Actions.Send(new DebugSpawnEnemyCommand(null, ux, uz, 0));
                _session.Actions.Send(new DebugSpawnEnemyCommand(null, ux, uz + 30, 0));
                _session.Actions.Send(new DebugSpawnEnemyCommand(null, ux, uz - 30, 0));
                foreach (var u in _session.Units.All.Where(u => CombatRules.IsHostile(u) && Dist(u.X, u.Z, ux, uz) < 80).ToList())
                    _session.Actions.Send(new DebugSpawnEnemyCommand(u.Kind, u.X, u.Z, 0));
            }
            rig.SetFreeMode(false);
            rig.RotateTo(yaw0);
            rig.ZoomTo(dist0, pitch0);
            await Wait(0.5);
        }
    }

    /// <summary>Deterministic unit work over a measurement: simulation ticks, full unit steps, coarse steps and path
    /// search states expanded (0.38: the check counts these, never milliseconds), the most expansions in one tick.</summary>
    readonly record struct UnitWork(long Ticks, long Steps, long Coarse, long Expanded, long MaxExpandedPerTick, double Ms, int Active, double AvgActive)
    {
        public double StepsPerTick => Ticks > 0 ? (double)Steps / Ticks : 0;
        public double ExpandedPerTick => Ticks > 0 ? (double)Expanded / Ticks : 0;
    }

    /// <summary>
    /// Unit work over <paramref name="seconds"/> of simulation time: counted per simulation tick (full steps, coarse steps,
    /// path search expansions; sampled every tick, so the busiest tick is known) and, as information only, milliseconds of
    /// unit simulation per second of play (median of half-second windows). <paramref name="parts"/>: the breakdown.
    /// 0.38: no pass/fail on wall time (a loaded machine measured 1.2 ms per unit); the tick-based counts are the same on any machine.
    /// </summary>
    async Task<UnitWork> UnitCost(double seconds, Action<string> parts = null)
    {
        var s = _authority.UnitStats;
        double[] Read() => new[] { s.ActiveMs, s.CoarseMs, s.SearchMs, s.SeparateMs, s.NetMs, s.ClassifyMs };
        var windows = new List<(double Ms, double[] Part)>();
        long tick0 = _authority.SimTick, steps0 = s.ActiveSteps, coarse0 = s.CoarseSteps, exp0 = s.SearchExpanded;
        long lastTick = tick0, lastExp = exp0, maxPerTick = 0;
        double activeTicks = 0;
        int n = Math.Max(1, (int)Math.Round(seconds / 0.5));
        for (int i = 0; i < n && InGame; i++)
        {
            var m0 = Read();
            ulong t0 = SimMsec(), end = t0 + (ulong)Math.Round(seconds / n * 1000.0);
            while (InGame && SimMsec() < end)
            {
                await Frames(1);
                long tk = _authority.SimTick, ex = s.SearchExpanded;
                if (tk > lastTick) activeTicks += (double)s.ActiveUnits * (tk - lastTick);
                if (tk > lastTick) maxPerTick = Math.Max(maxPerTick, (ex - lastExp + (tk - lastTick) - 1) / (tk - lastTick)); // per tick (ceil when a frame ran several)
                (lastTick, lastExp) = (tk, ex);
            }
            double t = Math.Max(0.05, (SimMsec() - t0) / 1000.0);
            var m1 = Read();
            var part = m1.Select((v, k) => (v - m0[k]) / t).ToArray();
            windows.Add((part.Sum(), part));
        }
        var work = new UnitWork(_authority.SimTick - tick0, s.ActiveSteps - steps0, s.CoarseSteps - coarse0, s.SearchExpanded - exp0, maxPerTick, 0, s.ActiveUnits,
            _authority.SimTick > tick0 ? activeTicks / (_authority.SimTick - tick0) : s.ActiveUnits);
        if (windows.Count == 0) return work;
        windows.Sort((a, b) => a.Ms.CompareTo(b.Ms));
        var mid = windows[(windows.Count - 1) / 2]; // lower median
        parts?.Invoke(Inv($"{work.Ticks} ticks, active {work.AvgActive:0.0}, steps/tick {work.StepsPerTick:0.00}, coarse {work.Coarse}, expanded/tick {work.ExpandedPerTick:0.0} (most {work.MaxExpandedPerTick}); info ms/s: active {mid.Part[0]:0.00} coarse {mid.Part[1]:0.00} search {mid.Part[2]:0.00} separate {mid.Part[3]:0.00} net {mid.Part[4]:0.00} classify {mid.Part[5]:0.00}; windows {string.Join("/", windows.Select(w => Inv($"{w.Ms:0.0}")))}"));
        return work with { Ms = mid.Ms };
    }

    /// <summary>
    /// MP step "camview" (role a, a guest of the dedicated server): three workers ~260 m from her hero (beyond
    /// 190 m) are reported about once a second while her camera follows the hero (0.47.1, before: not at all); her free camera pans to 185 m from the
    /// hero towards them: their positions arrive about five times a second. Then she forges a camera point 600 m away
    /// where two bandits stand (no own buildings or units there): the server pulls it back onto the 230 m circle
    /// ("camera-info": Clamped) and no bandit positions arrive. Prints "[mp] camview-see: … ok=…" and "[mp] camview-spy: … ok=…".
    /// </summary>
    async Task MpCameraView37()
    {
        var p = _world.Player;
        var rig = _world.Rig;
        string see = "not run", spy = "not run";
        bool okSee = false, okSpy = false;
        string notice = null;
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n && n.Text.StartsWith(GameAuthority.CameraNotice)) notice = n.Text;
        }
        _session.Actions.EventReceived += OnEvent;
        double hx = p.WorldX, hz = p.WorldZ, ux = hx, uz = hz, sx = hx, sz = hz;
        float dist0 = rig.TargetDistance, pitch0 = rig.TargetPitch, edgePan = rig.EdgePanMargin;
        rig.EdgePanMargin = 0f; // the mouse of an earlier step may rest at a window edge
        try
        {
            rig.SetFreeMode(false);
            _session.Actions.Send(new DebugSpawnEnemyCommand(null, hx, hz, -40)); // not the bandit of the step "combat", which a later player must get
            (ux, uz) = FlatWalkTarget(hx, hz, 260, 2.2);
            double len = Dist(ux, uz, hx, hz), dx = (ux - hx) / len, dz = (uz - hz) / len;
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(3, ux, uz));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker) >= 3, 10);
            if (!InGame) return;
            var ids = _session.Units.All.Where(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker).Select(u => u.Id).ToList();
            // They walk to and fro the whole time.
            _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Move, ux + dx * 25, uz + dz * 25));
            async Task<(int Changes, double Mean)> Watch(double seconds, int enough = int.MaxValue)
            {
                // 0.49 (20261223_081858): counted in the server's position messages by their tick, not once per frame of this
                // client: with one frame a second the five messages in it counted as one.
                var ticks = new List<long>();
                (double, double)? last = ids.Count > 0 && _session.Units.Get(ids[0]) is { } first ? (first.X, first.Z) : null;
                void OnPoses(GameEvent e)
                {
                    var poses = e is UnitPosesEvent up ? UnitPoseCodec.Decode(up.Data) : (e as UnitMovesEvent)?.Poses;
                    if (poses == null || ids.Count == 0) return;
                    foreach (var pose in poses)
                    {
                        if (pose.Id != ids[0]) continue;
                        if (last is { } l && (l.Item1 != pose.X || l.Item2 != pose.Z) && (ticks.Count == 0 || e.Tick > ticks[^1])) ticks.Add(e.Tick);
                        last = (pose.X, pose.Z);
                    }
                }
                _session.Actions.EventReceived += OnPoses;
                await WaitFor(() => !InGame || ticks.Count >= enough, seconds);
                if (_session != null) _session.Actions.EventReceived -= OnPoses;
                return (ticks.Count, ticks.Count >= 2 ? (ticks[^1] - ticks[0]) * GameAuthority.TickSeconds / (ticks.Count - 1) : double.NaN);
            }
            // The far units come once a second: counted from their first step on (the order takes a moment to reach them).
            var (setOut, _) = await Watch(10, 1);
            var (before, _) = await Watch(2.5);
            if (!InGame) return;
            rig.SetFreeMode(true);
            float yaw = (float)Math.Atan2(-dx, -dz);
            rig.SetView(new Vector3((float)(hx + dx * 185 - _world.OriginX), 0f, (float)(hz + dz * 185 - _world.OriginZ)), yaw, 50f, 85f);
            // 0.49: measured only once the server has the new camera point (its answer names it).
            double camX = hx + dx * 185, camZ = hz + dz * 185;
            bool CameraThere()
            {
                var w = notice?[GameAuthority.CameraNotice.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return w is { Length: >= 2 } && double.TryParse(w[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double nx)
                    && double.TryParse(w[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double nz) && Dist(nx, nz, camX, camZ) < 30;
            }
            bool camThere = false;
            for (int i = 0; i < 10 && InGame && !camThere; i++)
            {
                notice = null;
                _session.Actions.Send(new DebugInterestCommand("camera-info", 0, 0));
                await WaitFor(() => !InGame || notice != null, 2);
                camThere = CameraThere();
                if (!camThere) await Wait(0.5);
            }
            _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Move, ux - dx * 10, uz - dz * 10));
            var (after, mean) = await Watch(6.0, 12); // 0.42: up to 6 s (a busy server starts late), the rate is what counts
            if (!InGame) return;
            notice = null;
            _session.Actions.Send(new DebugInterestCommand("camera-info", 0, 0));
            await WaitFor(() => !InGame || notice != null, 4);
            string camInfo = notice;
            okSee = ids.Count == 3 && camThere && before is >= 1 and <= 4 && after >= 8 && mean < 0.45 && camInfo != null && camInfo.EndsWith(" Hero");
            see = Inv($"3 workers {len:0} m from the hero: set out {setOut == 1}, position updates {before} in 2.5 s with the camera at the hero, {after} in up to 6 s with the free camera 185 m out (mean {mean:0.00} s), server: {camInfo}");

            // Spying: a forged camera point 600 m away at two bandits (no own buildings or units there) is pulled back.
            rig.SetFreeMode(false);
            _camReportsPaused = true;
            // A spot with no building of the own team within 220 m and no own unit within 100 m (else the point is legal).
            int team = VillageRules.LocalTeam;
            for (int k = 0; k < 16; k++)
            {
                (sx, sz) = FlatWalkTarget(hx, hz, 600, 2.2 + Math.PI + k * Math.PI / 8);
                double cx0 = sx, cz0 = sz;
                if (!_session.Buildings.All.Any(b => b.Team == team && Dist(b.X, b.Z, cx0, cz0) < 220)
                    && !_session.Units.All.Any(u => u.Team == team && Dist(u.X, u.Z, cx0, cz0) < 100)) break;
            }
            var known2 = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Bandit, sx, sz, 2));
            // 0.38 fix: wait for the server's answer (their unit+ arrives once; a busy server answered after the old fixed 1 s).
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known2.Contains(u.Id) && CombatRules.IsHostile(u)) >= 2, 10);
            await Wait(0.3);
            _session.Actions.Send(new CameraFocusCommand(sx, sz));
            var bandits = _session.Units.All.Where(u => !known2.Contains(u.Id) && CombatRules.IsHostile(u)).Select(u => u.Id).ToList();
            var seen0 = bandits.ToDictionary(id => id, id => _session.Units.Get(id) is { } u ? (u.X, u.Z) : (0.0, 0.0));
            var bpos = new Dictionary<long, int>();
            ulong tb = SimMsec();
            while (InGame && (SimMsec() - tb) / 1000.0 < 3.0)
            {
                await Frames(1);
                foreach (long id in bandits)
                    if (_session.Units.Get(id) is { } u && (u.X, u.Z) != seen0[id]) bpos[id] = bpos.GetValueOrDefault(id) + 1;
            }
            notice = null;
            _session.Actions.Send(new DebugInterestCommand("camera-info", 0, 0));
            await WaitFor(() => !InGame || notice != null, 4);
            string spyInfo = notice;
            okSpy = bandits.Count == 2 && spyInfo != null && spyInfo.EndsWith(" Clamped") && bpos.Values.Sum() == 0;
            spy = Inv($"forged camera point {Dist(sx, sz, hx, hz):0} m away at {bandits.Count} bandits: server: {spyInfo}, bandit position updates {bpos.Values.Sum()}");
        }
        catch (Exception e)
        {
            GD.PushError($"[mp] camview failed: {e}");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _camReportsPaused = false;
            if (InGame)
            {
                _session.Actions.Send(new DebugInterestCommand("camera-clear", ux, uz, 60));
                _session.Actions.Send(new DebugSpawnEnemyCommand(null, sx, sz, 0));
                rig.SetFreeMode(false);
                rig.ZoomTo(dist0, pitch0);
                rig.EdgePanMargin = edgePan;
                await Wait(0.5);
                GD.Print($"[mp] camview-see: {see} ok={okSee}");
                GD.Print($"[mp] camview-spy: {spy} ok={okSpy}");
            }
        }
    }
}
