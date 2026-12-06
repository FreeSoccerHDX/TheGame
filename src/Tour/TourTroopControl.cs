using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.34 military control: the single-player tour step "troopcontrol" and the multiplayer part of the group "military".
public partial class Main
{
    /// <summary>
    /// Tour step "troopcontrol" (after workers, village): soldiers spawned on free ground. (1) The unit panel shows the row
    /// "Haltung" for soldiers (not the workers' "Selbstständigkeit"); its buttons and V switch the four stances, the
    /// button "Stellung halten" toggles the hold flag. (2) T, three left clicks and Enter set a patrol loop: the points,
    /// dotted lines and flags show while placing and for the selected patrolling soldiers. (3) A Fliehen soldier runs from
    /// a bandit. (4) A Kaserne's window shows its rally point (line and flag); "Sammelpunkt versetzen": the hero carries the
    /// flag, a hint follows the mouse, a left click sets it. (5) Archers and a Krieger right-clicked on a watchtower: only
    /// the archer climbs in; a worker is refused; a worker of an old save in a tower climbs down. Prints
    /// "[auto] troopcontrol: … ok=…".
    /// </summary>
    async Task TourTroopControl(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var tech = _session?.Tech;
        const int team = VillageRules.DefaultTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || units == null || _authority == null || tc == null || tech == null)
        {
            GD.Print("[auto] troopcontrol: setup ok=False (no player, units, authority or town centre)");
            return;
        }
        var rig = _world.Rig;
        var mode0 = _authority.EnemyMode;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        var cleanup = new List<long>();
        var spawnedWorkers = new List<long>();
        _authority.EnemyMode = EnemyMode.Normal;
        try
        {
            _authority.ClearEnemies();
            TroopWindow.Find(_hud)?.Close();
            _hud.Storage.Close();
            TroopWindow.PendingRally = 0;
            units.Select(Array.Empty<long>());
            var bdef = BuildingDatabase.Get(VillageRules.Storehouse); // for the free-ground check only (the Kaserne would need the Dorf age and its cost)
            var tf = tc.GetFootprint();
            if (OpenGround(bdef, tf.CenterX + 24, tf.CenterZ - 24, 16, 170, noUnits: true) is not { } g)
            {
                GD.Print("[auto] troopcontrol: free ground ok=False");
                return;
            }
            double gx = Math.Floor(g.X), gz = Math.Floor(g.Z);
            _world.TeleportPlayer(gx, gz + 6);
            rig.RotateTo(0f);
            rig.ZoomTo(20f, 55f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            var cam = GetViewport().GetCamera3D();
            Vector2 Screen(double x, double z, float up = 0f)
            {
                float gh = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, x, z), 0f);
                return cam.UnprojectPosition(new Vector3((float)(x - _world.OriginX), gh + up, (float)(z - _world.OriginZ)));
            }
            // An event card (e.g. the merchant of the full run) must not catch the clicks into the world: close it to its badge.
            async Task CloseEventCard()
            {
                var ev = EventPanel.Find(_hud);
                if (ev == null || ev.CardRect.Size.X <= 0) return;
                Click(ev.CloseRect.GetCenter());
                await Frames(3);
            }

            // 1) The row "Haltung": buttons, V and G.
            var soldiers = new List<Unit>();
            for (int i = 0; i < 3; i++) soldiers.Add(_authority.SpawnSoldier(team, MilitaryRules.Warrior, gx - 2 + i * 1.4, gz));
            for (int i = 0; i < 2; i++) soldiers.Add(_authority.SpawnSoldier(team, MilitaryRules.Archer, gx - 1.3 + i * 1.4, gz + 1.5));
            var ids = soldiers.Select(u => u.Id).ToList();
            long workerId = _authority.SpawnWorker(team, gx + 4, gz + 1);
            spawnedWorkers.Add(workerId);
            await Frames(4);
            units.Select(ids);
            await Wait(0.4);
            var row = units.Panel.Stance;
            bool rowShown = row.IsVisibleInTree() && !units.Panel.Mind.Visible;
            string panel0 = units.Panel.PanelText;
            Click(row.ButtonOf(TroopStance.Defend).GetGlobalRect().GetCenter());
            bool defend = await WaitFor(() => soldiers.All(u => u.Stance == (byte)TroopStance.Defend), 5);
            PressKey(Key.V);
            bool flee = await WaitFor(() => soldiers.All(u => u.Stance == (byte)TroopStance.Flee), 5);
            Click(row.ButtonOf(TroopStance.StandFast).GetGlobalRect().GetCenter());
            bool stand = await WaitFor(() => soldiers.All(u => u.Stance == (byte)TroopStance.StandFast), 5);
            Click(row.HoldButton.GetGlobalRect().GetCenter());
            bool hold = await WaitFor(() => soldiers.All(u => u.Holding && u.Stance == (byte)TroopStance.StandFast), 5);
            await Wait(0.4);
            string panelHold = units.Panel.PanelText;
            await Shot(dir, "troopcontrol_panel");
            PressKey(Key.G);
            bool unhold = await WaitFor(() => soldiers.All(u => !u.Holding), 5);
            Click(row.ButtonOf(TroopStance.Attack).GetGlobalRect().GetCenter());
            bool attack = await WaitFor(() => soldiers.All(u => u.Stance == (byte)TroopStance.Attack), 5);
            // Mixed with a worker: both rows; only the worker: only "Selbstständigkeit".
            units.Select(ids.Append(workerId));
            await Wait(0.3);
            bool mixed = units.Panel.Mind.Visible && units.Panel.Stance.Visible;
            units.Select(new[] { workerId });
            await Wait(0.3);
            bool workerOnly = units.Panel.Mind.Visible && !units.Panel.Stance.Visible;
            bool ok1 = rowShown && panel0.Contains("Haltung: Angreifen") && !panel0.Contains("Selbstständigkeit") && defend && flee && stand && hold
                       && panelHold.Contains("Haltung: Standhaft · Stellung halten") && unhold && attack && mixed && workerOnly;
            GD.Print($"[auto] troopcontrol: stance row shown {rowShown}, panel '{panel0}', Verteidigen {defend}, V Fliehen {flee}, Standhaft {stand}, hold button {hold} ('{panelHold.Split(" | ").Last()}'), G off {unhold}, Angreifen {attack}, mixed both rows {mixed}, worker only Selbstständigkeit {workerOnly} ok={ok1}");

            // 2) Patrol: T, three left clicks, Enter.
            units.Select(ids);
            await Frames(3);
            PressKey(Key.T);
            await Frames(3);
            bool mode = units.PatrolMode;
            var pts = new[] { (gx - 8.0, gz - 6.0), (gx + 6.0, gz - 8.0), (gx + 7.0, gz + 3.0) };
            foreach (var (x, z) in pts)
            {
                Click(Screen(x, z));
                await Frames(3);
            }
            int placed = units.PatrolPoints.Count;
            units.MouseOverride = Screen(gx - 4, gz + 4);
            await Wait(0.3);
            string hint = units.CursorHint;
            int dashes = units.Markers.DashCount, flags = units.Markers.FlagCount;
            await Shot(dir, "troopcontrol_patrol_placing");
            PressKey(Key.Enter);
            await Frames(4);
            var cmd = units.LastTroopCommand;
            bool sent = cmd?.Op == "patrol" && cmd.Points?.Count == 6;
            bool patrolling = await WaitFor(() => soldiers.All(u => u.Order == UnitOrder.Patrol && u.Patrol?.Length == 6), 5);
            await Wait(0.5);
            int flagsSel = units.Markers.FlagCount;
            int idx0 = soldiers[0].PatrolIndex;
            bool walks = await WaitFor(() => soldiers[0].PatrolIndex != idx0, 25);
            await Shot(dir, "troopcontrol_patrol");
            bool ok2 = mode && placed == 3 && hint.Contains("3 Wegpunkte") && dashes > 10 && flags >= 3 && sent && patrolling && flagsSel >= 3 && walks && !units.PatrolMode;
            GD.Print($"[auto] troopcontrol: patrol mode {mode}, points {placed}, hint '{hint}', dashes {dashes} flags {flags}, Enter sent {sent}, patrolling {patrolling}, route flags of the selection {flagsSel}, walks to the next point {walks} ok={ok2}");

            // 3) Fliehen: a bandit hits a soldier, it runs.
            // A soldier of its own, away from the patrol (else the bandit picks one of those).
            var runner = _authority.SpawnSoldier(team, MilitaryRules.Spearman, gx - 11, gz + 11);
            _authority.CommandTroops(NetConst.HostNetId, new TroopCommand(ids, "stance", Value: (int)TroopStance.StandFast)); // the others leave the bandit to it
            _authority.CommandTroops(NetConst.HostNetId, new TroopCommand(new List<long> { runner.Id }, "stance", Value: (int)TroopStance.Flee));
            await Frames(2);
            double rx0 = runner.X, rz0 = runner.Z;
            long banditId = _authority.SpawnEnemy(CombatRules.Bandit, runner.X + 1.2, runner.Z, runner.X + 1.2, runner.Z);
            GD.Print($"[auto] troopcontrol: bandit spawned {(_authority.Units.Get(banditId) is { } b0 ? $"{Dist(b0.X, b0.Z, runner.X, runner.Z):0.0} m from the runner, hero {Dist(p.WorldX, p.WorldZ, runner.X, runner.Z):0.0} m" : "no")}");
            bool fled = await WaitFor(() => runner.Order == UnitOrder.Flee, 12);
            bool away = await WaitFor(() => Dist(runner.X, runner.Z, rx0, rz0) > 6, 10);
            GD.Print($"[auto] troopcontrol: Fliehen: flees {fled}, ran {Dist(runner.X, runner.Z, rx0, rz0):0.0} m (order {runner.Order}, stance {runner.Stance}, damage {runner.Damage:0.0}, attack notice {notices.Any(n => n.StartsWith("Banditen"))}, hero hp {_authority.VitalsOf(NetConst.HostNetId)?.Health:0}, bandit {(_authority.Units.Get(banditId) is { } bd ? $"{Dist(bd.X, bd.Z, runner.X, runner.Z):0.0} m away" : "gone")}) ok={fled && away}");
            _authority.ClearEnemies();
            _authority.RemoveUnit(runner.Id);
            _authority.CommandTroops(NetConst.HostNetId, new TroopCommand(ids, "stop"));
            _authority.CommandTroops(NetConst.HostNetId, new TroopCommand(ids, "stance", Value: (int)TroopStance.Attack));
            units.Select(Array.Empty<long>());

            // 4) Rally point: shown while the Kaserne's window is open; moving it, the hero carries the flag.
            string owner = ModularSandbox.Core.GameSettings.Current.PlayerId;
            var barracks = _session.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = (int)gx + 6, Z = (int)gz + 6, Team = team, Owner = owner });
            cleanup.Add(barracks.Id);
            var bf = barracks.GetFootprint();
            _authority.CommandTroops(NetConst.HostNetId, new TroopCommand(null, "rally", bf.CenterX - 6, bf.Z1 + 7, barracks.Id));
            _world.TeleportPlayer(bf.CenterX, bf.Z1 + 1.5);
            rig.SnapToTarget();
            await Wait(0.5);
            p.RaiseBuildingUsed(barracks);
            await Wait(0.6);
            var w = TroopWindow.Find(_hud);
            bool windowOpen = w?.IsOpen == true && TroopWindow.OpenBuilding == barracks.Id;
            int rallyFlags = units.Markers.FlagCount, rallyDashes = units.Markers.DashCount;
            await Shot(dir, "troopcontrol_rally_shown");
            if (windowOpen) Click(w.RallyRect.GetCenter());
            await Frames(4);
            bool pending = TroopWindow.PendingRally == barracks.Id && w?.IsOpen != true;
            rig.ZoomTo(9f, 40f);
            rig.SnapToTarget();
            await Frames(3);
            units.MouseOverride = Screen(bf.CenterX - 4, bf.Z1 + 2.5);
            await Wait(1.5); // the zoom eases in
            units.MouseOverride = Screen(bf.CenterX - 4, bf.Z1 + 2.5); // again: the camera has settled now
            await Wait(0.2);
            bool carried = units.FlagCarried && p.HeroModel?.CarriesFlag == true;
            string rallyHint = units.CursorHint;
            await Shot(dir, "troopcontrol_rally_carry");
            double nx = bf.CenterX - 4, nz = bf.Z1 + 2.5;
            await CloseEventCard();
            Click(Screen(nx, nz));
            await Frames(5);
            bool moved = barracks.Troops?.Rally == true && Math.Abs(barracks.Troops.RallyX - nx) < 1.5 && Math.Abs(barracks.Troops.RallyZ - nz) < 1.5;
            await Wait(0.3);
            bool dropped = !units.FlagCarried && p.HeroModel?.CarriesFlag == false && TroopWindow.PendingRally == 0;
            bool ok4 = windowOpen && rallyFlags >= 1 && rallyDashes > 3 && pending && carried && rallyHint.Contains("Sammelpunkt") && moved && dropped;
            GD.Print($"[auto] troopcontrol: rally window {windowOpen} flag {rallyFlags} dashes {rallyDashes}, pending {pending}, hero carries the flag {carried}, hint '{rallyHint}', left click moved it {moved}, flag put down {dropped} ok={ok4}");
            rig.ZoomTo(20f, 55f);

            // 5) Towers: only the archer climbs in; a worker is refused; a worker of an old save climbs down.
            var tdef = BuildingDatabase.Get(DefenseRules.Watchtower);
            var tower = _session.Buildings.Add(new Building { Def = tdef.Id, X = (int)gx - 9, Z = (int)gz + 6, Team = team, Owner = owner });
            cleanup.Add(tower.Id);
            var twf = tower.GetFootprint();
            var archer = soldiers[3];
            var warrior = soldiers[0];
            _authority.CommandTroops(NetConst.HostNetId, new TroopCommand(new List<long> { archer.Id, warrior.Id }, "stop"));
            _world.TeleportPlayer(twf.CenterX + 3, twf.Z1 + 6);
            rig.SnapToTarget();
            await Wait(0.8);
            units.Select(new[] { archer.Id, warrior.Id });
            await Frames(3);
            TroopWindow.PendingRally = 0; // never let a rally still being moved take the right click
            await CloseEventCard();
            Click(Screen(twf.CenterX, twf.CenterZ, 2.5f), MouseButton.Right);
            await Frames(4);
            bool archerGoes = await WaitFor(() => archer.Order == UnitOrder.Work && archer.Target == tower.Id, 5);
            bool warriorWalks = warrior.Order != UnitOrder.Work;
            bool up = await WaitFor(() => _authority.GarrisonOf(tower.Id) == 1 && _world.Buildings.GuardShown(tower.Id), 20);
            units.Select(new[] { workerId });
            await Frames(3);
            await CloseEventCard();
            int n0 = notices.Count;
            Click(Screen(twf.CenterX, twf.CenterZ, 2.5f), MouseButton.Right);
            bool refused = await WaitFor(() => notices.Skip(n0).Contains(MilitaryRules.TextArchersOnly), 5);
            var worker = _session.Units.Get(workerId);
            bool workerOut = worker != null && !(worker.Order == UnitOrder.Work && worker.Target == tower.Id);
            units.Select(Array.Empty<long>());
            // The tower window lists the archer.
            p.StartUsing(tower);
            bool towerWindow = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == tower.Id, 8);
            await Wait(0.6);
            string crew = _hud.Storage.Tower.CrewText;
            await Shot(dir, "troopcontrol_tower");
            _hud.Storage.Close();
            // A worker of an old save inside a second tower climbs down.
            var tower2 = _session.Buildings.Add(new Building { Def = tdef.Id, X = (int)gx - 9, Z = (int)gz - 4, Team = team, Owner = owner });
            cleanup.Add(tower2.Id);
            long oldId = _authority.SpawnWorker(team, tower2.X - 1, tower2.Z - 1);
            spawnedWorkers.Add(oldId);
            var old = _authority.Units.Get(oldId);
            (old.Order, old.Target, old.Activity) = (UnitOrder.Work, tower2.Id, UnitActivity.Inside);
            bool released = await WaitFor(() => !(old.Order == UnitOrder.Work && old.Target == tower2.Id), 5);
            bool ok5 = archerGoes && warriorWalks && up && refused && workerOut && towerWindow && crew.Contains("1 / 1") && released && _authority.GarrisonOf(tower2.Id) == 0;
            GD.Print($"[auto] troopcontrol: tower: archer goes {archerGoes}, Krieger stays out {warriorWalks}, archer up and shown {up}, worker refused {refused} not employed {workerOut}, window {towerWindow} crew '{crew}', old save's worker climbs down {released} ok={ok5}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] troopcontrol: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            TroopWindow.Find(_hud)?.Close();
            units.MouseOverride = null;
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            TroopWindow.PendingRally = 0;
            units.Select(Array.Empty<long>());
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            foreach (long id in spawnedWorkers)
                if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
            foreach (long id in cleanup)
                if (_session.Buildings.Get(id) != null) _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(id));
            _authority.EnemyMode = mode0;
        }
        GD.Print("[auto] troopcontrol: done");
    }

    // ---------------------------------------------------------------- multiplayer (group "military", role mila)

    /// <summary>
    /// 0.34, MP group "military" (mila, a client, after the team checks): the four stances and the hold flag reach the
    /// mirror; a patrol through three points arrives with its route and the mirror sees the soldier walk to the next
    /// point; an archer sent into a debug watchtower climbs in (the tower's garrison arrives), a worker ordered there is
    /// refused. Prints "[mp] military: stances / patrol points / tower … ok=…".
    /// </summary>
    async Task MpTroopControl(List<Unit> troops)
    {
        var p = _world.Player;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            var ids = troops.Select(u => u.Id).ToList();
            List<Unit> Live() => ids.Select(_session.Units.Get).Where(u => u != null).ToList();
            _session.Actions.Send(new TroopCommand(ids, "hold", Value: 1));
            _session.Actions.Send(new TroopCommand(ids, "stance", Value: (int)TroopStance.Flee));
            bool flee = await WaitFor(() => !InGame || Live().All(u => u.Stance == (byte)TroopStance.Flee && !u.Holding), 15);
            _session.Actions.Send(new TroopCommand(ids, "stance", Value: (int)TroopStance.StandFast));
            bool stand = await WaitFor(() => !InGame || Live().All(u => u.Stance == (byte)TroopStance.StandFast), 15);
            _session.Actions.Send(new TroopCommand(ids, "stance", Value: (int)TroopStance.Attack));
            bool attack = await WaitFor(() => !InGame || Live().All(u => u.Stance == (byte)TroopStance.Attack), 15);
            GD.Print(Inv($"[mp] military: stances Fliehen={flee} Standhaft={stand} Angreifen={attack} hold off={Live().All(u => !u.Holding)} ok={flee && stand && attack}"));
            if (!InGame) return;

            // Patrol through three points.
            double px = p.WorldX, pz = p.WorldZ;
            var pts = new List<double> { px - 6, pz + 4, px + 6, pz + 4, px, pz + 12 };
            _session.Actions.Send(new TroopCommand(ids, "patrol", pts[0], pts[1], Points: pts));
            bool route = await WaitFor(() => !InGame || Live().All(u => u.Order == UnitOrder.Patrol && u.Patrol?.Length == 6), 15);
            var first = Live().FirstOrDefault();
            int idx0 = first?.PatrolIndex ?? 0;
            bool walks = first != null && await WaitFor(() => !InGame || first.PatrolIndex != idx0, 30);
            GD.Print(Inv($"[mp] military: patrol points route={route} points={first?.Patrol?.Length / 2} index {idx0}->{first?.PatrolIndex} ok={route && walks}"));
            _session.Actions.Send(new TroopCommand(ids, "stop"));
            if (!InGame) return;

            // An archer into a watchtower; a worker is refused.
            int tx = (int)Math.Floor(px) + 4, tz = (int)Math.Floor(pz) - 6;
            _session.Actions.Send(new DebugTroopsCommand("tower", null, tx, tz));
            Building tower = null;
            await WaitFor(() => !InGame || (tower = _session.Buildings.All.FirstOrDefault(b => DefenseRules.IsTower(BuildingDatabase.Get(b.Def)) && b.X == tx && b.Z == tz)) != null, 15);
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Archer, tx - 3, tz - 2, 1));
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, tx - 4, tz - 3));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id)) >= 2, 15);
            var archer = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == MilitaryRules.Archer);
            var worker = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker);
            bool up = false, refused = false;
            if (tower != null && archer != null && worker != null)
            {
                var f = tower.GetFootprint();
                _session.Actions.Send(new UnitOrderCommand(new List<long> { archer.Id, ids[0] }, UnitOrder.Build, f.CenterX, f.CenterZ, null, tower.Id));
                up = await WaitFor(() => !InGame || (_session.Buildings.Get(tower.Id)?.Garrison ?? 0) == 1 && _session.Units.Get(archer.Id)?.Activity == UnitActivity.Inside, 25);
                int n0 = notices.Count;
                _session.Actions.Send(new UnitOrderCommand(new List<long> { worker.Id }, UnitOrder.Build, f.CenterX, f.CenterZ, null, tower.Id));
                refused = await WaitFor(() => !InGame || notices.Skip(n0).Contains(MilitaryRules.TextArchersOnly), 10);
            }
            bool warriorOut = _session.Units.Get(ids[0]) is { } wu && wu.Order != UnitOrder.Work;
            GD.Print(Inv($"[mp] military: tower #{tower?.Id} archer up={up} garrison={_session.Buildings.Get(tower?.Id ?? 0)?.Garrison} Krieger not in it={warriorOut} worker refused={refused} ok={up && warriorOut && refused}"));
            if (worker != null) _session.Actions.Send(new UnitOrderCommand(new List<long> { worker.Id }, UnitOrder.Idle, 0, 0));
            if (tower != null) _session.Actions.Send(new RemoveBuildingCommand(tower.Id));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] military: troop control failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
        }
    }
}
