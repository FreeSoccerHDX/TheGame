using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.33 soldiers (playtest): their own look per troop kind and rank (SoldierLook), readable labels in a crowd
// (UnitTargets: groups, stacking, fading) and blows of soldiers and workers that land when the swing hits
// (GameAuthority.Blows.cs). Tour step "soldiers" and the multiplayer step "troopstrike".
public partial class Main
{
    /// <summary>
    /// Tour step "soldiers": on free ground 4 Krieger, 4 Speerträger and 4 Bogenschützen (ranks Rekrut … Elite) and
    /// two workers stand together: every soldier wears the gear of its kind and rank, a box selection shows few,
    /// non-overlapping labels (also at 1280×720); 45 soldiers are drawn and the draw calls counted; then a Krieger, a
    /// Bogenschütze and a worker fight wolves: each blow starts with a UnitStrikeEvent, its damage comes one wind-up
    /// later while the model's swing is at its hit. Prints "[auto] soldiers: … ok=…". Removes everything it spawned.
    /// </summary>
    async Task TourSoldiers(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || units == null || _authority == null || tc == null)
        {
            GD.Print("[auto] soldiers: setup ok=False (no player, units, authority or town centre)");
            return;
        }
        var rig = _world.Rig;
        var mode0 = _authority.EnemyMode;
        bool upkeep0 = _authority.TroopUpkeep;
        _authority.EnemyMode = EnemyMode.Normal;
        _authority.TroopUpkeep = false;
        var workers = new List<long>();
        var window = GetWindow();
        var size0 = window.Size;
        // 0.37: blow timing in simulation ticks (GameEvent.Tick of the UnitStrikeEvent and of the damage), the swing phase
        // from the model's blow anchored at its strike tick (WorkerModel.PhaseAtTick) - no frame or wall time.
        // An archer's blow is the release: the arrow (TroopArrowEvent) leaves at the wind-up, its damage lands one flight
        // later; the gap and the phase are taken at the release, the flight is checked on its own.
        var strikeAt = new Dictionary<long, long>();
        var arrowAt = new Dictionary<long, (long Tick, double Dist)>();
        var samples = new List<(long By, long Gap, float Phase, bool Swinging, bool FlightOk)>();
        void OnEvent(GameEvent e)
        {
            if (e is UnitStrikeEvent s && _session.Units.Get(s.Unit) is { } su && !CombatRules.IsHostile(su))
            {
                strikeAt[s.Unit] = s.Tick;
                arrowAt.Remove(s.Unit);
            }
            else if (e is TroopArrowEvent ta && ta.Unit != 0 && strikeAt.ContainsKey(ta.Unit)) arrowAt[ta.Unit] = (ta.Tick, Dist(ta.FromX, ta.FromZ, ta.ToX, ta.ToZ));
            else if (e is CombatHitEvent h && h.By != 0 && strikeAt.Remove(h.By, out long t0))
            {
                var m = units.ModelOf(h.By);
                bool shot = arrowAt.Remove(h.By, out var ar);
                long at = shot ? ar.Tick : h.Tick;
                bool flightOk = !shot || TicksMatch(h.Tick - ar.Tick, ProjectileRules.FlightSeconds(ar.Dist));
                samples.Add((h.By, at - t0, m?.PhaseAtTick(at) ?? -1f, m != null && m.StrikeTick == t0, flightOk));
            }
        }
        _session.Actions.EventReceived += OnEvent;
        List<Unit> Soldiers() => _session.Units.All.Where(u => MilitaryRules.IsSoldier(u) && u.Team == team).ToList();
        Unit SpawnOne(string kind, double x, double z)
        {
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _authority.Handle(me, new DebugTroopsCommand("spawn", kind, x, z, 1));
            return _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == kind);
        }
        Unit SpawnWorker(double x, double z)
        {
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _authority.Handle(me, new DebugSpawnWorkersCommand(1, x, z));
            var w = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker);
            if (w != null) workers.Add(w.Id);
            return w;
        }
        try
        {
            _authority.ClearTroops(team);
            var bdef = BuildingDatabase.Get("building.house"); // no age needed (the Kaserne needs the Dorf age)
            var tf = tc.GetFootprint();
            if ((OpenGround(bdef, tf.CenterX + 30, tf.CenterZ - 30, 10, 200, noUnits: true) ?? OpenGround(bdef, tf.CenterX - 20, tf.CenterZ + 20, 8, 220, noUnits: true)) is not { } g)
            {
                GD.Print("[auto] soldiers: free ground ok=False");
                return;
            }
            _authority.ClearEnemies(g.X, g.Z, 90);
            _world.TeleportPlayer(g.X, g.Z + 9);
            rig.RotateTo(0f);
            rig.ZoomTo(9f, 38f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);

            // 1) The look: one row per kind, one column per rank, facing the camera.
            string[] kinds = { MilitaryRules.Warrior, MilitaryRules.Spearman, MilitaryRules.Archer };
            var grid = new List<(Unit U, int Rank)>();
            for (int r = 0; r < kinds.Length; r++)
                for (int c = 0; c < 4; c++)
                {
                    var u = SpawnOne(kinds[r], g.X - 2.4 + c * 1.6, g.Z - 1.2 + r * 1.5);
                    if (u == null) continue;
                    if (MilitaryRules.RankXp[c] > 0) _authority.Handle(me, new DebugTroopsCommand("xp", Building: u.Id, Value: MilitaryRules.RankXp[c]));
                    grid.Add((u, c));
                }
            var ids = grid.Select(x => x.U.Id).ToList();
            _authority.CommandTroops(me, new TroopCommand(ids, "hold"));
            await Wait(0.6);
            foreach (var (u, _) in grid) u.Facing = Mathf.Pi; // towards the camera (the view reads it)
            await Wait(0.6);
            _world.TeleportPlayer(g.X + 6.2, g.Z + 2.6); // beside the block: the camera sees all twelve
            rig.ZoomTo(7.5f, 30f);
            rig.SnapToTarget();
            await Wait(0.6);
            var looks = grid.Select(x => units.ModelOf(x.U.Id)).ToList();
            bool geared = looks.All(m => m != null && m.Geared);
            int distinct = looks.Where(m => m != null).Select(m => m.LookKey).Distinct().Count();
            bool ranks = grid.All(x => MilitaryRules.RankOf(x.U.Xp) == x.Rank);
            await Shot(dir, "soldiers_look");
            rig.RotateTo(Mathf.Pi * 0.75f);
            rig.SnapToTarget();
            await Wait(0.5);
            await Shot(dir, "soldiers_look_back");
            rig.RotateTo(0f);
            _world.TeleportPlayer(g.X, g.Z + 9);
            rig.SnapToTarget();
            int wm = 0, sm = 0;
            var workerProbe = SpawnWorker(g.X + 4.5, g.Z + 2.5);
            await Wait(0.5);
            if (workerProbe != null && units.ModelOf(workerProbe.Id) is { } wModel) wm = MeshesOf(wModel);
            if (looks.FirstOrDefault() is { } sModel) sm = MeshesOf(sModel);
            bool workerPlain = workerProbe != null && units.ModelOf(workerProbe.Id) is { Geared: false };
            GD.Print(Inv($"[auto] soldiers: look {grid.Count} soldiers geared {geared}, {distinct} looks (kind × rank), ranks {ranks}, meshes per soldier {sm} / worker {wm}, worker keeps its cap {workerPlain} ok={grid.Count == 12 && geared && distinct == 12 && ranks && workerPlain && sm <= wm + 4}"));

            // 2) Labels of a crowd: soldiers and two idle workers close together, all selected.
            var w2 = SpawnWorker(g.X + 0.2, g.Z + 0.4);
            await Wait(0.4);
            rig.ZoomTo(14f, 48f);
            rig.SnapToTarget();
            await Wait(0.5);
            var sel = ids.Concat(workers).ToList();
            units.Select(sel);
            await Wait(0.8);
            int labels = units.TargetLabelTexts.Count, overlaps = units.TargetLabelOverlaps;
            string texts = string.Join(" | ", units.TargetLabelTexts);
            await Shot(dir, "soldiers_labels");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.8);
            int overlaps720 = units.TargetLabelOverlaps;
            await Shot(dir, "soldiers_labels_720p");
            window.Size = size0;
            await Wait(0.5);
            bool grouped = labels > 0 && labels <= 6 && units.TargetLabelTexts.Any(t => t.Contains('×'));
            GD.Print(Inv($"[auto] soldiers: labels for {sel.Count} selected: {labels} ('{texts}'), overlapping {overlaps}, at 1280×720 {overlaps720} ok={grouped && overlaps == 0 && overlaps720 == 0}"));
            units.Select(Array.Empty<long>());

            // 3) A crowd of 45 soldiers: draw calls (all passes) before and after, near (full models) and far (crowd instances).
            _world.TeleportPlayer(g.X, g.Z + 5);
            rig.ZoomTo(24f, 55f);
            rig.SnapToTarget();
            await Wait(0.6);
            async Task<int> Draws()
            {
                long sum = 0;
                for (int i = 0; i < 6; i++)
                {
                    await Frames(1);
                    sum += (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
                }
                return (int)(sum / 6);
            }
            int draws0 = await Draws();
            for (int i = 0; i < 3; i++) _authority.Handle(me, new DebugTroopsCommand("spawn", kinds[i], g.X - 4 + i * 4, g.Z - 7, 11));
            await Wait(1.0);
            int crowd = Soldiers().Count;
            int draws1 = await Draws();
            int full1 = units.FullModels;
            await Shot(dir, "soldiers_crowd");
            float perSoldier = (draws1 - draws0) / (float)Math.Max(1, crowd - grid.Count);
            _world.TeleportPlayer(g.X, g.Z + 62); // the crowd beyond the full-model radius: crowd instances of each look
            rig.ZoomTo(10f, 14f);
            rig.SnapToTarget();
            await Wait(0.8);
            int drawsFar = await Draws();
            int inst = units.Instanced, fullFar = units.FullModels;
            await Shot(dir, "soldiers_crowd_far");
            GD.Print(Inv($"[auto] soldiers: crowd {crowd} soldiers: near {full1} full models, draw calls {draws0} -> {draws1} (about {perSoldier:0.0} per added soldier, all passes); far {fullFar} full + {inst} crowd instances, {drawsFar} draw calls ok={crowd >= 40 && perSoldier < 30 && inst >= 30}"));
            _authority.ClearTroops(team);
            foreach (long id in workers) _authority.RemoveUnit(id);
            workers.Clear();
            await Wait(0.5);

            // 4) Strike timing: a Krieger, a Bogenschütze and a worker against wolves.
            rig.ZoomTo(12f, 45f);
            rig.SnapToTarget();
            _world.TeleportPlayer(g.X, g.Z + 14);
            var tests = new List<(string Name, Func<Unit> Setup, float Windup)>
            {
                ("Krieger", () => SpawnOne(MilitaryRules.Warrior, g.X, g.Z), UnitStrikeRules.TroopWindup(MilitaryRules.Get(MilitaryRules.Warrior))),
                ("Bogenschütze", () => SpawnOne(MilitaryRules.Archer, g.X, g.Z), UnitStrikeRules.TroopWindup(MilitaryRules.Get(MilitaryRules.Archer))),
                ("Arbeiter", () => SpawnWorker(g.X, g.Z), UnitStrikeRules.WorkerWindup),
            };
            foreach (var (name, setup, windup) in tests)
            {
                var a = setup();
                if (a == null)
                {
                    GD.Print($"[auto] soldiers: strike {name} spawn ok=False");
                    continue;
                }
                rig.SnapToTarget();
                double wx = a.X + (name == "Bogenschütze" ? 7 : 1.6), wz = a.Z - 0.5;
                var known = _session.Units.All.Select(u => u.Id).ToHashSet();
                _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, wx, wz, 1));
                var wolf = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == CombatRules.Wolf);
                if (name == "Arbeiter" && wolf != null) _authority.Handle(me, new UnitOrderCommand(new List<long> { a.Id }, UnitOrder.Attack, wolf.X, wolf.Z, null, wolf.Id));
                int before = samples.Count;
                int arrows0 = _world.Buildings.ArrowsSeen;
                await WaitFor(() =>
                {
                    if (a.Damage > 0) a.Damage = 0; // stays standing (the view and the authority share the unit here)
                    return samples.Skip(before).Count(s => s.By == a.Id) >= 2 || wolf == null || _session.Units.Get(wolf.Id) == null;
                }, 20);
                var mine = samples.Skip(before).Where(s => s.By == a.Id).ToList();
                bool timed = mine.Count >= 2 && mine.All(s => TicksMatch(s.Gap, windup) && s.FlightOk);
                bool inSwing = mine.Count >= 2 && mine.All(s => s.Swinging && SwingAtHit(s.Phase, windup));
                bool arrows = name != "Bogenschütze" || _world.Buildings.ArrowsSeen > arrows0;
                if (name == "Krieger") await Shot(dir, "soldiers_strike");
                GD.Print(Inv($"[auto] soldiers: strike {name} blows {mine.Count}, wind-up {windup:0.00} s = {Math.Ceiling(windup / GameAuthority.TickSeconds - 1e-6):0} ticks, damage (archer: release) after {string.Join("/", mine.Select(s => s.Gap + (s.FlightOk ? "" : "!flight")))} ticks, swing phase at the hit {string.Join("/", mine.Select(s => s.Phase.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)))} (hit {WorkerModel.HitPhase:0.00}), arrows {arrows} ok={timed && inSwing && arrows}"));
                _authority.ClearEnemies(g.X, g.Z, 60);
                _authority.ClearTroops(team);
                foreach (long id in workers) _authority.RemoveUnit(id);
                workers.Clear();
                await Wait(0.4);
            }
            GD.Print(Inv($"[auto] soldiers: blows started {_authority.BlowsStarted}, landed {_authority.BlowsLanded}, missed {_authority.BlowsMissed} ok={_authority.BlowsLanded > 0}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] soldiers: failed {e.Message} ok=False");
        }
        finally
        {
            Unwatch(OnEvent);
            if (window.Size != size0) window.Size = size0;
            units.Select(Array.Empty<long>());
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            foreach (long id in workers) _authority.RemoveUnit(id);
            _authority.EnemyMode = mode0;
            _authority.TroopUpkeep = upkeep0;
        }
        GD.Print("[auto] soldiers: done");
    }

    /// <summary>Visible meshes of a model (each one a draw call).</summary>
    static int MeshesOf(Node n)
    {
        int c = n is MeshInstance3D { Visible: true, Mesh: not null } ? 1 : 0;
        if (n is Node3D { Visible: false }) return 0;
        foreach (var ch in n.GetChildren()) c += MeshesOf(ch);
        return c;
    }

    /// <summary>
    /// MP step "troopstrike" (role a): a Krieger of the own team and a wolf next to it; the client sees each blow start
    /// (UnitStrikeEvent) and its damage (CombatHitEvent) one wind-up later, the soldier's swing is then at its hit.
    /// Prints "[mp] troopstrike: … ok=…"; removes the soldier and the wolf.
    /// </summary>
    async Task MpTroopStrike()
    {
        var p = _world.Player;
        var store = _session.Units;
        // 0.37: the blow's wind-up in the server's simulation ticks (GameEvent.Tick of the UnitStrikeEvent and of the
        // CombatHitEvent) and the swing phase of the client's model at the damage tick (WorkerModel.PhaseAtTick, anchored
        // at the strike tick): no frame lengths or wall time, a loaded machine changes nothing.
        var strikeAt = new Dictionary<long, long>();
        var gaps = new List<long>();
        var phases = new List<float>();
        int strikes = 0;
        var known = store.All.Select(u => u.Id).ToHashSet();
        void OnEvent(GameEvent e)
        {
            // Only the soldier spawned here: one left from an earlier step (an archer, say) fights with his own wind-up.
            if (e is UnitStrikeEvent st && store.Get(st.Unit) is { } su && su.Kind == MilitaryRules.Warrior && !known.Contains(st.Unit))
            {
                strikes++;
                strikeAt[st.Unit] = st.Tick;
            }
            else if (e is CombatHitEvent h && h.By != 0 && strikeAt.Remove(h.By, out long t0))
            {
                gaps.Add(h.Tick - t0);
                var m = _world.Units?.ModelOf(h.By);
                phases.Add(m != null && m.StrikeTick == t0 ? m.PhaseAtTick(h.Tick) : -1f);
            }
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            double sx = p.WorldX + 3, sz = p.WorldZ + 3;
            _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Warrior, sx, sz, 1));
            Unit k = null;
            await WaitFor(() => !InGame || (k = store.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == MilitaryRules.Warrior)) != null, 10);
            if (!InGame) return;
            if (k == null)
            {
                GD.Print("[mp] troopstrike: Krieger spawned ok=False");
                return;
            }
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, k.X + 1.6, k.Z, 1));
            await WaitFor(() => !InGame || gaps.Count >= 3, 45);
            if (!InGame) return;
            float windup = UnitStrikeRules.TroopWindup(MilitaryRules.Get(MilitaryRules.Warrior));
            bool timed = gaps.Count >= 2 && gaps.All(g => TicksMatch(g, windup));
            bool swing = phases.Count >= 2 && phases.All(ph => SwingAtHit(ph, windup));
            GD.Print(Inv($"[mp] troopstrike: Krieger #{k.Id} starts={strikes} blows={gaps.Count} wind-up={windup:0.00} s = {Math.Ceiling(windup / GameAuthority.TickSeconds - 1e-6):0} ticks, gaps={string.Join("/", gaps)} ticks, swing phases at the damage tick={string.Join("/", phases.Select(ph => ph.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)))} (hit {WorkerModel.HitPhase:0.00}) ok={timed && swing}"));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] troopstrike: failed {MpWhy(e)} ok=False");
        }
        finally
        {
            Unwatch(OnEvent);
            if (InGame)
            {
                _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX, p.WorldZ, 0));
                _session.Actions.Send(new DebugTroopsCommand("clear"));
            }
        }
        await Wait(1.0);
    }
}
