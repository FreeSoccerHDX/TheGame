using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.40 one stone wall (tour step and MP step "wall40"): old worlds, walking on top over corners, a stone gate and through a
// stone tower, the passage below, the build menu.
public partial class Main
{
    /// <summary>
    /// A 0.39 world with thin stone walls and wall walks is loaded (converted once, nothing lost); then a new wall with a
    /// corner, a diagonal step, a stone gate and a stone tower: the hero, a worker and two soldiers walk along the top, the hero
    /// and the worker through the gate below. Screenshots wall40_*. Prints "[auto] wall40: … ok=…".
    /// </summary>
    async Task TourWall40(string dir)
    {
        if (_world?.Player == null || _authority == null || _session?.Village == null || _save?.FolderPath == null)
        {
            GD.Print("[auto] wall40: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var p = _world.Player;
        double hx0 = p.WorldX, hz0 = p.WorldZ;
        bool debug0 = _authority.AllowDebugCommands;
        var jobs0 = _session.Village.JobsOf(team) is { } j0 ? new Dictionary<string, int>(j0) : null;
        var placed = new List<long>();
        var units = new List<long>();
        string folder = _save.FolderPath;
        try
        {
            _authority.AllowDebugCommands = true;
            var area = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX, p.WorldZ, 10, 200, noUnits: true);
            if (area == null)
            {
                GD.Print("[auto] wall40: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(area.Value.X), oz = (int)Math.Floor(area.Value.Z);
            var clear = new List<(int, int)>();
            for (int z = oz - 12; z <= oz + 12; z++)
            for (int x = ox - 12; x <= ox + 12; x++)
                clear.Add((x, z));
            _authority.DebugClearNodes(clear);
            Building Put(string def, int x, int z, int rot = 0)
            {
                var b = _session.Buildings.Add(new Building { Def = def, X = x, Z = z, Rotation = rot, Team = team, Owner = GameSettings.Current.PlayerId });
                placed.Add(b.Id);
                return b;
            }

            // 1) A 0.39 world: thin walls (one damaged, one half built) and wall walks, saved and loaded.
            var thin = Put(DefenseRules.StoneWall, ox - 8, oz + 8);
            var hurt = Put(DefenseRules.StoneWall, ox - 7, oz + 8);
            var half = Put(DefenseRules.StoneWall, ox - 6, oz + 8);
            var walk = Put(WayRules.WallWalk, ox - 5, oz + 8);
            hurt.Damage = 450;
            half.Construction = 4f;
            walk.Damage = 300;
            _world.TeleportPlayer(ox - 5.5, oz + 10.5);
            _save.Meta.StoneWalls = 0;
            async Task Reload()
            {
                SaveNow(quiet: true);
                SaveSystem.WaitForWrites("tour");
                EnterMenu();
                await Wait(0.3);
                LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
                await WaitUntil(() => _state == State.Playing, 60);
                await Wait(1.0);
                p = _world.Player;
                _authority.AllowDebugCommands = true;
            }
            await Reload();
            var report = WallConversion;
            var def = BuildingDatabase.Get(DefenseRules.StoneWall);
            var olds = new[] { thin, hurt, half, walk }.Select(b => _session.Buildings.Get(b.Id)).ToList();
            int Stone(Building b) => b == null ? -1 : BuildPriceRules.Refund(b, def).Where(c => c.Item == "item.stone").Sum(c => c.Amount);
            bool one = olds.All(b => b?.Def == DefenseRules.StoneWall);
            bool health = one && DefenseRules.Health(olds[0]) >= 600 && DefenseRules.Health(olds[1]) >= 150 && Math.Abs(DefenseRules.Health(olds[3]) - 600) < 1;
            bool rest = one && Math.Abs(VillageRules.Progress(olds[2], def) - 0.5f) < 0.2f && Stone(olds[0]) == 4 && Stone(olds[3]) == 6;
            bool version = _save.Meta.StoneWalls == StoneWallRules.Version;
            await Reload();
            bool once = WallConversion.Walls + WallConversion.Walks == 0;
            GD.Print($"[auto] wall40: 0.39 world loaded: {report.Walls} walls and {report.Walks} wall walks converted, one type {one}, health kept {health}, progress and refund kept {rest}, marked {version}, second load changes nothing {once} ok={report.Walls >= 3 && report.Walks == 1 && one && health && rest && version && once}");

            // 2) A wall with a tower, a gate, a corner and a diagonal step; stairs at both ends. All finished.
            var jobs = new Dictionary<string, int>(jobs0 ?? new Dictionary<string, int>()) { ["build"] = 0 };
            _authority.SetJobPriorities(team, jobs);
            foreach (var b in olds) if (b != null) _session.Buildings.Remove(b.Id);
            foreach (int x in new[] { -8, -7, -6, -3, -2, 2, 3, 4 }) Put(DefenseRules.StoneWall, ox + x, oz);
            Put(DefenseRules.StoneTower, ox - 5, oz);
            var gate = Put(DefenseRules.StoneGate, ox - 1, oz);
            foreach (int z in new[] { 1, 2, 3 }) Put(DefenseRules.StoneWall, ox + 4, oz + z);
            Put(DefenseRules.StoneWall, ox + 5, oz + 4);
            Put(DefenseRules.StoneWall, ox + 6, oz + 4);
            Put("building.stairs", ox - 7, oz + 1);
            _world.TeleportPlayer(ox - 6.5, oz + 8.5);
            await Wait(1.0);
            var ways = _world.Ways;
            float deck = ways.Elevated(ox + 0.5, oz + 0.5, true) ?? -1f, ground = p.GroundAt(ox + 0.5, oz + 0.5);

            // 3) The hero up the stairs, through the tower, over the gate and the corner to the far end.
            var at = new List<string>();
            async Task<(bool There, float Low, float OverGate)> Walk(double x, double z, int level, double seconds = 45)
            {
                float low = 999f, over = float.NaN;
                bool started = false;
                int trace = 0;
                at.Clear();
                p.WalkTo(x, z, level);
                bool there = await WaitFor(() =>
                {
                    if (p.Elevation > deck - 0.4f) started = true;
                    if (started) low = Math.Min(low, p.Elevation);
                    if (Math.Abs(p.WorldX - ox - 0.5) < 0.6 && Math.Abs(p.WorldZ - oz - 0.5) < 0.5) over = p.Elevation;
                    if (++trace % 20 == 0) at.Add(Inv($"{p.WorldX - ox:0.0}/{p.WorldZ - oz:0.0}/{p.Elevation - ground:0.0}"));
                    return !p.HasTarget;
                }, seconds);
                return (there && Dist(p.WorldX, p.WorldZ, x, z) < 0.7, low, over);
            }
            var up = await Walk(ox + 6.5, oz + 4.5, 1);
            bool upOk = up.There && p.Level == 1 && up.Low > deck - 1.2f && Math.Abs(up.OverGate - deck) < 0.3f;
            GD.Print(Inv($"[auto] wall40: hero stairs, tower, gate, corner, diagonal step: there {up.There} ({p.LastPathStatus}), lowest {up.Low:0.0}, over the gate {up.OverGate:0.0}, deck {deck:0.0}, ground {ground:0.0} [{string.Join(" ", at)}] ok={upOk}"));

            // 4) Soldiers and a worker: along the top; two sides of the gate at two heights.
            for (int i = 0; i < 2; i++) units.Add(_authority.SpawnSoldier(team, MilitaryRules.Archer, ox - 5 + i, oz + 7)?.Id ?? 0);
            long worker = _authority.SpawnWorker(team, ox + 0.5, oz + 5.5);
            units.Add(worker);
            float unitOver = float.NaN, drawnOver = float.NaN;
            await Wait(0.3);
            foreach (long id in units)
                _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, ox + (id == worker ? 2.5 : 4.5), oz + (id == units[0] ? 2.5 : 0.5)));
            bool all = await WaitFor(() =>
            {
                if (_session.Units.Get(units[0]) is { } s && Math.Abs(s.X - ox - 0.5) < 0.6 && Math.Abs(s.Z - oz - 0.5) < 0.5)
                {
                    unitOver = _authority.Ways.Elevated(s.X, s.Z, s.Up) ?? ground;
                    if (_world.Units.ShownPosition(s.Id) is { } sat && Math.Abs(sat.X - ox - 0.5) < 0.6) drawnOver = _world.Units.ShownHeight(s.Id);
                }
                return units.All(id => _session.Units.Get(id) is { Order: UnitOrder.Idle } u && _authority.Ways.OnWalkway(u.X, u.Z, u.Up));
            }, 60);
            GD.Print(Inv($"[auto] wall40: two archers and a worker walked up and along the wall {all}, over the gate at {unitOver:0.0}, drawn at {drawnOver:0.0} (deck {deck:0.0}) [{string.Join(" ", units.Select(id => _session.Units.Get(id) is { } u ? Inv($"({u.X - ox:0.0}, {u.Z - oz:0.0})") : "-"))}] ok={all && Math.Abs(unitOver - deck) < 0.3f && Math.Abs(drawnOver - deck) < 0.4f}"));
            _hud.Visible = false;
            foreach (var (yaw, zoom, name) in new[] { (0.5f, 17f, "wall40_top"), (0.5f + Mathf.Pi, 17f, "wall40_back"), (0.9f, 45f, "wall40_far") })
            {
                _world.Rig.RotateTo(yaw);
                _world.Rig.ZoomTo(zoom, 38f);
                _world.Rig.SnapToTarget();
                await Wait(0.8);
                await Shot(dir, name);
            }
            _hud.Visible = true;

            // 5) Below: the hero and the worker through the gate on the ground while an archer stands on it.
            _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { units[0] }, UnitOrder.Move, ox + 0.5, oz + 0.5));
            await WaitFor(() => _session.Units.Get(units[0]) is { Order: UnitOrder.Idle }, 30);
            bool onGate = _session.Units.Get(units[0]) is { Up: true } a && Math.Abs(a.X - ox - 0.5) < 1.2;
            _world.TeleportPlayer(ox + 0.5, oz + 4.5);
            await Frames(3);
            float highest = -99f;
            p.WalkTo(ox + 0.5, oz - 4.5, 0);
            bool through = await WaitFor(() =>
            {
                highest = Math.Max(highest, p.Elevation);
                return !p.HasTarget;
            }, 20) && p.WorldZ < oz - 3;
            GD.Print(Inv($"[auto] wall40: the hero passed below the archer on the gate {through}, highest {highest:0.0} (ground {ground:0.0}, deck {deck:0.0}), archer up {onGate} ok={through && onGate && highest < ground + 1f}"));
            _world.Rig.RotateTo(0.2f);
            _world.Rig.ZoomTo(14f, 35f);
            _world.Rig.SnapToTarget();
            await Wait(0.8);
            await Shot(dir, "wall40_gate");

            // 6) The build menu: one stone wall, also small and with a bigger UI.
            var menu = _hud.Build;
            bool menuOk = true;
            string menuText = "";
            foreach (var l in Layouts38)
            {
                await SetLayout38(l);
                menu.Open();
                menu.Select(DefenseRules.StoneWall);
                await Frames(4);
                var cards = menu.VisibleCards.ToList();
                bool ok = menu.Category == "Verteidigung" && cards.Contains(DefenseRules.StoneWall) && !cards.Contains(WayRules.WallWalk) && UiScale.Fits(menu.PanelRect, GetViewport().GetVisibleRect());
                menuOk &= ok;
                menuText += $" {l.Name}: {cards.Count} cards {ok};";
                await Shot(dir, $"wall40_menu_{l.Name}");
                menu.Close();
            }
            menu.Open();
            menu.ShowCategory(WayRules.Category);
            await Frames(3);
            bool waysTab = !menu.VisibleCards.Contains(WayRules.WallWalk) && menu.VisibleCards.Contains(WayRules.StoneStairs);
            menu.Close();
            GD.Print($"[auto] wall40: build menu:{menuText} tab Wege without the wall walk {waysTab} ok={menuOk && waysTab}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] wall40 failed: {e}");
            GD.Print("[auto] wall40: exception ok=False");
        }
        finally
        {
            if (_hud != null) _hud.Visible = true;
            if (_hud?.Build.IsOpen == true) _hud.Build.Close();
            await SetLayout38(Layouts38[0]);
            foreach (var id in units) _authority?.RemoveUnit(id);
            foreach (var id in placed) _session?.Buildings.Remove(id);
            _world?.TeleportPlayer(hx0, hz0);
            if (jobs0 != null) _authority?.SetJobPriorities(team, jobs0);
            if (_authority != null) _authority.AllowDebugCommands = debug0;
            await Frames(3);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// MP step "wall40" (client): two stone walls, a stone gate and wooden stairs, built by the hero; he walks along the top
    /// over the gate and through it below; one of his soldiers walks over it too. Prints "[mp] wall40: … ok=…", "[mp] wall40-unit: …".
    /// </summary>
    async Task MpWall40()
    {
        var p = _world.Player;
        var jobs0 = _session.Village?.JobsOf(VillageRules.LocalTeam) is { } j ? new Dictionary<string, int>(j) : null;
        _session.Actions.Send(new JobPriorityCommand("build", 0));
        foreach (var (item, n) in new[] { ("item.wood", 80), ("item.stone", 80), ("item.planks", 40), ("item.iron", 10), ("item.copper", 10) }) _session.Actions.Send(new DebugGrantCommand(item, n));
        foreach (string id in new[] { DefenseRules.StoneWall, DefenseRules.StoneGate, "building.stairs" })
            foreach (var c in BuildingDatabase.Get(id).Cost) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount * 5));
        _session.Actions.Send(new DebugSpawnEnemyCommand(null, p.WorldX, p.WorldZ, 0));
        await Wait(0.5);
        if (!InGame) return;
        var area = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX, p.WorldZ, 7, 120, noUnits: true);
        int hx = (int)Math.Floor(area?.X ?? p.WorldX), hz = (int)Math.Floor(area?.Z ?? p.WorldZ);
        Building At(string def, int x, int z) => _session.Buildings.All.FirstOrDefault(b => b.Def == def && b.X == x && b.Z == z && b.Level == 0);
        // Row hz: walls at hx−3, hx−2, gate hx−1..hx+1, walls hx+2, hx+3; stairs (hx−3, hz+1..hz+4). Every cell free, also around it.
        var pathDef = BuildingDatabase.Get(WayRules.Path);
        // Level ground: stairs stand on up to a step of it, a gate on less.
        bool Level(int cx, int cz)
        {
            var (lo, hi) = Foundations.GroundSpan(new Footprint(cx - 3, cz - 1, 7, 8), p.GroundAt);
            return hi - lo < 0.5f && lo > 0.3f;
        }
        bool Clear(int cx, int cz) => Level(cx, cz) && Enumerable.Range(cx - 4, 9).All(x => Enumerable.Range(cz - 4, 11).All(z => _hud.Build.CheckPlacement(pathDef, x, z, 0, true, 0) == null));
        bool found = Clear(hx, hz);
        if (!found)
        {
            var why = Enumerable.Range(hx - 4, 9).SelectMany(x => Enumerable.Range(hz - 4, 11).Select(z => (x, z, t: _hud.Build.CheckPlacement(pathDef, x, z, 0, true, 0)))).Where(c => c.t != null).ToList();
            GD.Print($"[mp] wall40 ground ({hx}, {hz}): level {Level(hx, hz)}, {why.Count} cells refused {(why.Count > 0 ? $"({why[0].x}, {why[0].z}) {why[0].t}" : "")}");
        }
        for (int r = 3; r <= 120 && !found; r += 3)
            for (int i = 0; i < 16 && !found; i++)
            {
                int cx = (int)Math.Floor(p.WorldX + r * Math.Cos(i * Math.PI / 8)), cz = (int)Math.Floor(p.WorldZ + r * Math.Sin(i * Math.PI / 8));
                if (!Clear(cx, cz)) continue;
                (hx, hz, found) = (cx, cz, true);
            }
        p.WalkTo(hx + 0.5, hz + 3.5);
        await WaitFor(() => !InGame || !p.HasTarget, 40);
        if (!InGame) return;
        _session.Actions.Send(new PlaceWallCommand(DefenseRules.StoneWall, hx - 3, hz, hx - 2, hz));
        _session.Actions.Send(new PlaceWallCommand(DefenseRules.StoneWall, hx + 2, hz, hx + 3, hz));
        _session.Actions.Send(new PlaceBuildingCommand(DefenseRules.StoneGate, hx - 1, hz, 0));
        _session.Actions.Send(new PlaceBuildingCommand("building.stairs", hx - 3, hz + 1, 0));
        List<Building> Sites() => new[] { At(DefenseRules.StoneWall, hx - 3, hz), At(DefenseRules.StoneWall, hx - 2, hz), At(DefenseRules.StoneGate, hx - 1, hz), At(DefenseRules.StoneWall, hx + 2, hz), At(DefenseRules.StoneWall, hx + 3, hz), At("building.stairs", hx - 3, hz + 1) }.ToList();
        await WaitFor(() => !InGame || Sites().All(b => b != null), 6);
        if (!InGame) return;
        var sites = Sites();
        bool built = true;
        foreach (var s in sites)
        {
            if (s == null) { built = false; continue; }
            if (_session.Buildings.Get(s.Id)?.Construction == null) continue;
            p.StartUsing(s);
            built &= await WaitFor(() => !InGame || _session.Buildings.Get(s.Id)?.Construction == null, 80);
            if (!InGame) return;
        }
        await Wait(0.6);
        float deck = _world.Ways.Elevated(hx + 0.5, hz + 0.5, true) ?? -1f, ground = p.GroundAt(hx + 0.5, hz + 0.5);
        float over = float.NaN, below = float.NaN;
        var trail = new System.Text.StringBuilder(); // where the hero walked (for a failed run)
        async Task<bool> Go(double x, double z, int level, Action<float> middle)
        {
            trail.Append(Inv($" | to {x - hx:0.0},{z - hz:0.0} L{level}:"));
            p.WalkTo(x, z, level);
            double lastX = double.NaN, lastZ = double.NaN;
            await WaitFor(() =>
            {
                if (!InGame) return true;
                if (!(Dist(p.WorldX, p.WorldZ, lastX, lastZ) < 1))
                {
                    (lastX, lastZ) = (p.WorldX, p.WorldZ);
                    trail.Append(Inv($" {p.WorldX - hx:0.0},{p.WorldZ - hz:0.0}^{p.Elevation:0.0}"));
                }
                if (Math.Abs(p.WorldX - hx - 0.5) < 0.9 && Math.Abs(p.WorldZ - hz - 0.5) < 0.48) middle(p.Elevation);
                return !p.HasTarget;
            }, 40);
            return InGame && Dist(p.WorldX, p.WorldZ, x, z) < 0.8;
        }
        await Go(hx + 0.5, hz + 4.5, 0, _ => { }); // building the stairs may have taken the hero up already: down first
        if (!InGame) return;
        bool top = await Go(hx + 3.5, hz + 0.5, 1, y => over = y);
        if (!InGame) return;
        string at = Inv($"({p.WorldX - hx:0.0},{p.WorldZ - hz:0.0}) L{p.Level} {p.LastPathStatus}");
        bool back = await Go(hx + 0.5, hz + 4.5, 0, _ => { });
        if (!InGame) return;
        bool under = await Go(hx + 0.5, hz - 3.5, 0, y => below = y);
        if (!InGame) return;
        bool ok = built && top && back && under && Math.Abs(over - deck) < 0.3f && Math.Abs(below - ground) < 0.5f && deck > ground + 2f;
        GD.Print(Inv($"[mp] wall40: free={found} ids={string.Join(",", sites.Take(5).Select(s => s?.Id ?? 0))} stairs={sites[5]?.Id ?? 0} built={built} top={top} {at} over={over:0.0} back={back} under={under} below={below:0.0} deck={deck:0.0} ground={ground:0.0} ok={ok}"));

        if (!ok) GD.Print($"[mp] wall40 trail{trail}");

        // A soldier of his own: up the stairs, over the gate to the far end.
        _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Archer, hx - 2.5, hz + 6.5, 1));
        Unit u = null;
        await WaitFor(() => !InGame || (u = _session.Units.All.FirstOrDefault(x => x.Kind == MilitaryRules.Archer && Dist(x.X, x.Z, hx - 2.5, hz + 6.5) < 3)) != null, 8);
        if (!InGame) return;
        float drawn = float.NaN;
        bool arrived = false;
        if (u != null)
        {
            p.WalkTo(hx + 0.5, hz + 5.5, 0);
            _session.Actions.Send(new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, hx + 3.5, hz + 0.5));
            arrived = await WaitFor(() =>
            {
                if (!InGame) return true;
                if (_world.Units.ShownPosition(u.Id) is not { } s) return false;
                if (Math.Abs(s.X - hx - 0.5) < 0.5 && Math.Abs(s.Z - hz - 0.5) < 0.5) drawn = _world.Units.ShownHeight(u.Id);
                return Dist(s.X, s.Z, hx + 3.5, hz + 0.5) < 0.7;
            }, 45);
            if (!InGame) return;
        }
        GD.Print(Inv($"[mp] wall40-unit: unit=#{u?.Id ?? 0} arrived={arrived} drawn-over-gate={drawn:0.0} deck={deck:0.0} ok={arrived && Math.Abs(drawn - deck) < 0.4f}"));
        if (u != null) _session.Actions.Send(new DebugTroopsCommand("clear"));
        _session.Actions.Send(new JobPriorityCommand("build", jobs0 != null && jobs0.TryGetValue("build", out int b0) ? b0 : 0));
    }

    /// <summary>Observer side: the first time a unit is drawn up on a stone gate ("[mp] wall40-seen: unit #id up on gate … ok=True").</summary>
    void MpWatchWall40()
    {
        if (!MpRuns("wall40")) return;
        var seen = new HashSet<long>();
        var timer = new Timer { WaitTime = 0.1, Autostart = true, Name = "Wall40Watch" };
        timer.Timeout += () =>
        {
            if (!InGame || _world?.Units == null || _world.Ways is not { AnyGate: true } ways) return;
            foreach (var u in _session.Units.All)
            {
                if (u.Team == 0 || seen.Contains(u.Id) || _world.Units.ShownPosition(u.Id) is not { } at) continue;
                if (ways.OverGate(at.X, at.Z) == null || ways.Elevated(at.X, at.Z, true) is not { } deck) continue;
                float y = _world.Units.ShownHeight(u.Id);
                if (float.IsNaN(y) || y < deck - 0.4f) continue;
                seen.Add(u.Id);
                GD.Print(Inv($"[mp] wall40-seen: unit #{u.Id} up on gate y={y:0.00} deck={deck:0.00} ok=True"));
            }
        };
        AddChild(timer);
    }
}
