using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.39 (agent B): Schmelze and Köhlerei – tour step "smelt39" and the multiplayer group "smelt39" (tools/mp_test.ps1).
// Code: src/Game/Smelting.cs, src/Net/GameAuthority.Smelting.cs, src/UI/FuelSection.cs, src/World/SmeltModels.cs.
public partial class Main
{
    static string Fuels39(Building b) => string.Join(",", SmeltRules.OrderOf(b).Select(f => f.Replace("item.", "")));

    /// <summary>
    /// Tour step "smelt39" (list workers,village before it): both buildings on open ground (pictures of the models); the
    /// window's fuel order, switch and wood reserve by real clicks at four window layouts; the smelter works without
    /// carriers, burns the player's first fuel and brings bars to the store; the kiln stops at the wood reserve with its
    /// reason; a save and load keeps the settings. Prints "[auto] smelt39: … ok=…".
    /// </summary>
    async Task TourSmelt39(string dir)
    {
        var p = _world?.Player;
        if (p == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] smelt39: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var placed = new List<Building>();
        var spawned = new List<long>();
        var window = GetWindow();
        var size0 = window.Size;
        int scale0 = GameSettings.Current.UiScale;
        var lit = new List<string>();
        int bars = 0, coal = 0, barsCarried = 0;
        void OnLit(Building b, string fuel) => lit.Add(fuel);
        void OnSmelted(Building b, string item, int n) { if (item == IronRules.Bar) bars += n; else coal += n; }
        void OnCarry(Unit u, Building b, string item, int n, bool o) { if (o && item == IronRules.Bar) barsCarried += n; }
        _authority.FuelLit += OnLit;
        _authority.Smelted += OnSmelted;
        _authority.GoodsCarried += OnCarry;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        _authority.ClearEnemies();
        try
        {
            _session.Actions.Send(new DebugTroopsCommand("unlock", SmeltRules.Tech));
            foreach (var (item, want) in new[] { (SmeltRules.Wood, 180), (IronRules.Ore, 30), (SmeltRules.Coal, 20), (SmeltRules.Charcoal, 20), (SmeltRules.Sticks, 30), ("item.stone", 150) })
                if (_session.Village.Count(team, item) < want) _authority.VillageDeposit(team, item, want - _session.Village.Count(team, item));
            _authority.SetJobPriorities(team, JobRules.OffPriorities);

            // 1) Both buildings, from the front (the door) and the models at rest.
            async Task<Building> Build(string id, double dx, double dz)
            {
                var d = BuildingDatabase.Get(id);
                if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
                var o = OpenGround(d, p.WorldX + dx, p.WorldZ + dz, 7, 240, noUnits: true) ?? OpenGround(d, p.WorldX + dx, p.WorldZ + dz, 5, 260);
                return o is { } at ? await Place38(id, (int)Math.Floor(at.X) - 2, (int)Math.Floor(at.Z) - 2, placed) : null;
            }
            var smelter = await Build(SmeltRules.Smelter, -24, 18);
            if (smelter != null) await LookAtFront38(smelter, 18f, 28f);
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
            await Wait(0.8); // the placement overlay fades
            if (smelter != null) await Shot(dir, "smelt39_smelter");
            var kiln = await Build(SmeltRules.Kiln, 4, 16);
            if (kiln != null) await LookAtFront38(kiln, 10f, 24f);
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
            await Wait(0.8); // the placement overlay fades
            if (kiln != null) await Shot(dir, "smelt39_kiln");
            bool both = smelter != null && kiln != null;
            GD.Print($"[auto] smelt39: placed Schmelze {smelter != null} and Köhlerei {kiln != null} ok={both}");
            if (!both) return;
            long sid = smelter.Id, kid = kiln.Id;
            await Place38(VillageRules.Storehouse, smelter.X + 8, smelter.Z - 4, placed); // carriers only come where a store is near
            Building S() => _session.Buildings.Get(sid);
            Building K() => _session.Buildings.Get(kid);

            // 2) The window: the fuel rows by real clicks, at every layout.
            await LookAtFront38(S(), 14f, 35f);
            var click = await Click38(S());
            bool uiOk = click.Opened && FuelSection.Last is { FuelsShown: true };
            string layouts = "";
            foreach (var l in Layouts38)
            {
                await SetLayout38(l);
                var sec = FuelSection.Last;
                async Task<bool> Press(Button b)
                {
                    for (Node n = b; n != null; n = n.GetParent())
                        if (n is ScrollContainer sc) sc.EnsureControlVisible(b);
                    await Frames(2);
                    if (!UiDialogs.InView(b)) return false;
                    Click(b.GetGlobalRect().GetCenter());
                    await Wait(0.4);
                    return true;
                }
                bool pressed = await Press(sec.ButtonsOf(SmeltRules.Wood).Up) && await Press(sec.ButtonsOf(SmeltRules.Wood).Up);
                bool order = Fuels39(S()) == "wood,coal,charcoal,sticks" && sec.ShownOrder[0] == SmeltRules.Wood;
                pressed &= await Press(sec.ButtonsOf(SmeltRules.Charcoal).Toggle);
                bool off = !BuildingToggleRules.Enabled(S(), SmeltRules.Charcoal) && sec.ButtonsOf(SmeltRules.Charcoal).Toggle.Text == "Aus";
                pressed &= await Press(sec.MoreButton) && await Press(sec.MoreButton) && await Press(sec.LessButton);
                bool reserve = SmeltRules.ReserveOf(S()) == SmeltRules.DefaultReserve + SmeltRules.ReserveStep && sec.ReserveText.StartsWith($"Mindestbestand Holz: {SmeltRules.ReserveOf(S())} ");
                await Shot(dir, $"smelt39_window_{l.Name}");
                bool ok = pressed && order && off && reserve;
                uiOk &= ok;
                // back to the defaults for the next layout (commands, so the window follows)
                _session.Actions.Send(new BuildingSettingsCommand(sid, Fuel: SmeltRules.Wood, FuelMove: 2));
                _session.Actions.Send(new BuildingSettingsCommand(sid, Toggle: SmeltRules.Charcoal, Off: false));
                _session.Actions.Send(new BuildingSettingsCommand(sid, WoodReserve: SmeltRules.DefaultReserve));
                await Wait(0.5);
                layouts += $" {l.Name} (in view {pressed}, order {order}, off {off}, reserve {reserve})";
            }
            GameSettings.Current.UiScale = scale0;
            window.Size = size0;
            UiScale.Refresh();
            await Wait(0.4);
            _hud.Storage.Close();
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
            GD.Print($"[auto] smelt39: click opens the window {click.Opened} '{click.Title}', fuel order, switch and reserve by clicks:{layouts} ok={uiOk}");

            // 3) The smelter at work with a carrier: sticks first as the player wants, bars into the store.
            S().FuelOrder = new List<string> { SmeltRules.Sticks, SmeltRules.Wood, SmeltRules.Coal, SmeltRules.Charcoal };
            S().Disabled = null;
            S().WoodReserve = null;
            var prio = JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Value);
            prio["stone"] = prio["transport"] = prio["craft"] = JobRules.MaxPriority; // 0.43: the smelter is "Handwerk"
            int cap = TransportRules.OutputCap(S(), BuildingDatabase.Get(SmeltRules.Smelter));
            _authority.InsertInto(S(), IronRules.Bar, cap - 2); // nearly full: two more bars and the carrier comes
            _authority.SetJobPriorities(team, prio);
            Unit Worker(long id) => _authority.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == id);
            void SpawnAt(Building b)
            {
                var f = b.GetFootprint();
                spawned.Add(_authority.SpawnWorker(team, f.CenterX, f.Z0 - 2)); // the job board sends the nearest one
            }
            SpawnAt(S());
            SpawnAt(S());
            bool inside = await WaitFor(() => Worker(sid) is { Activity: UnitActivity.Inside } && S().Food?.Working == true && S().BurnLeft > 0, 120);
            await LookAtFront38(S(), 18f, 28f);
            await WaitFor(() => S().Food?.Working == true, 30);
            await Wait(1.5);
            await Shot(dir, "smelt39_smelter_working");
            foreach (float turn in new[] { -1.1f, 1.1f }) // the furnace mouth glows at the side
            {
                _world.Rig.RotateTo(Mathf.Pi + turn);
                _world.Rig.SnapToTarget();
                await Wait(0.4);
                await Shot(dir, $"smelt39_smelter_side{(turn < 0 ? 1 : 2)}");
            }
            bool carried = await WaitFor(() => barsCarried >= 2, 150);
            if (!inside || !carried)
                foreach (var u in _authority.Units.All.Where(u => u.Team == team && u.Kind == UnitRules.Worker))
                    GD.Print($"[auto] smelt39~ unit #{u.Id} {u.Order}/{u.Activity} target {u.Target} source {u.Source} want {u.Want} carry {u.Carry}x{u.CarryCount} porter {u.Porter} auto {u.Auto} at {u.X:0},{u.Z:0} '{u.WaitReason}'; smelter at {S().X},{S().Z}, ore {_session.Village.Count(team, IronRules.Ore)}");
            GD.Print($"[auto] smelt39: smelter: worker inside with the fire on {inside}, first fuel {(lit.Count > 0 ? lit[0] : "-")}, {bars} bars made, {barsCarried} brought to the store ok={inside && carried && lit.Count > 0 && lit[0] == SmeltRules.Sticks}");

            // 4) The kiln: it takes wood only above its reserve; with the reserve above the stock it stops and says why.
            _authority.SetJobPriorities(team, prio.ToDictionary(kv => kv.Key, kv => kv.Key is "wood" or "transport" or "craft" ? JobRules.MaxPriority : 0));
            foreach (var u in _authority.Units.All.Where(u => u.Target == sid && u.Order == UnitOrder.Work).ToList()) _authority.RemoveUnit(u.Id);
            await Wait(0.5);
            coal = 0;
            K().Storage?.Clear(); // only what the worker fetches now counts
            int wood = _session.Village.Count(team, SmeltRules.Wood);
            int floor = wood - 8;
            _session.Actions.Send(new BuildingSettingsCommand(kid, WoodReserve: floor));
            if (StorageRules.Capacity(_session.Buildings.All, team, SmeltRules.Charcoal) - _session.Village.Count(team, SmeltRules.Charcoal) is < 20 and var room)
                _session.Village.Take(team, SmeltRules.Charcoal, 20 - room);
            SpawnAt(K());
            await LookAtFront38(K(), 10f, 24f);
            bool burning = await WaitFor(() => Worker(kid) is { Activity: UnitActivity.Inside } && K().Food?.Working == true, 90);
            await Wait(2);
            await Shot(dir, "smelt39_kiln_working");
            int lowest = wood;
            bool made = await WaitFor(() =>
            {
                lowest = Math.Min(lowest, _session.Village.Count(team, SmeltRules.Wood)); // villagers may fell more meanwhile
                return coal >= 3;
            }, 90);
            _session.Actions.Send(new BuildingSettingsCommand(kid, WoodReserve: SmeltRules.MaxReserve));
            string reason = null;
            bool stopped = await WaitFor(() =>
            {
                reason = _authority.Units.All.Select(u => u.WaitReason).FirstOrDefault(r => r == SmeltRules.TextReserve) ?? Worker(kid)?.WaitReason;
                return reason == SmeltRules.TextReserve && K().Food?.Working != true;
            }, 150);
            await LookAtFront38(K(), 10f, 24f);
            await Click38(K());
            await Wait(0.5);
            if (_hud.Storage.BuildingId != kid) UseBuildingNow(K()); // the smelter beside it can stand in the line of sight
            await Wait(0.5);
            bool kilnUi = FuelSection.Last is { FuelsShown: false, Visible: true } sk && sk.BuildingId == kid;
            await Shot(dir, "smelt39_kiln_window");
            _hud.Storage.Close();
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
            GD.Print($"[auto] smelt39: kiln: burning {burning}, {coal} charcoal, wood {wood} never below {lowest} (reserve {floor}); reserve {SmeltRules.ReserveOf(K())}: stops with '{reason}', window with the reserve only {kilnUi} ok={burning && made && stopped && lowest >= floor && kilnUi}");

            // 5) Save and load.
            int sx = S().X, sz = S().Z, kx = K().X, kz = K().Z;
            S().Disabled = new HashSet<string> { SmeltRules.Coal };
            string before = $"{Fuels39(S())}/{SmeltRules.ReserveOf(S())}/{SmeltRules.ReserveOf(K())}";
            string folder = _save?.FolderPath;
            if (folder == null)
            {
                GD.Print("[auto] smelt39: no save folder ok=False");
                return;
            }
            SaveNow(quiet: true);
            SaveSystem.WaitForWrites("tour");
            EnterMenu();
            await Wait(0.3);
            LoadWorld(SaveSystem.ListWorlds().First(sv => sv.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(1.0);
            placed.Clear();
            var s2 = _session.Buildings.All.FirstOrDefault(b => b.Def == SmeltRules.Smelter && b.X == sx && b.Z == sz);
            var k2 = _session.Buildings.All.FirstOrDefault(b => b.Def == SmeltRules.Kiln && b.X == kx && b.Z == kz);
            if (s2 != null) placed.Add(s2);
            if (k2 != null) placed.Add(k2);
            string after = s2 == null || k2 == null ? "missing" : $"{Fuels39(s2)}/{SmeltRules.ReserveOf(s2)}/{SmeltRules.ReserveOf(k2)}";
            GD.Print($"[auto] smelt39: save and load: {before} = {after}, coal still off {s2 != null && !BuildingToggleRules.Enabled(s2, SmeltRules.Coal)} ok={before == after && !BuildingToggleRules.Enabled(s2, SmeltRules.Coal)}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] smelt39 failed: {e}");
            GD.Print("[auto] smelt39: exception ok=False");
        }
        finally
        {
            if (_world?.Player != null) _world.Player.AimOverride = null;
            if (_authority != null)
            {
                _authority.FuelLit -= OnLit;
                _authority.Smelted -= OnSmelted;
                _authority.GoodsCarried -= OnCarry;
                foreach (long id in spawned) _authority.RemoveUnit(id);
            }
            GameSettings.Current.UiScale = scale0;
            window.Size = size0;
            UiScale.Refresh();
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            foreach (var b in placed)
                if (_session.Buildings.Get(b.Id) is { } live) _hud.Build.RemoveBuilding(live);
            _authority?.SetJobPriorities(team, JobRules.OffPriorities);
            await Frames(3);
        }
    }

    readonly Dictionary<long, string> _mpSmeltSeen = new();

    /// <summary>Every client logs the fuel order, the switched-off fuels and the wood reserve of smelters and kilns (0.39).</summary>
    void MpWatchSmelt39()
    {
        void OnBuilding(Building b, char mark)
        {
            if (b == null || !SmeltRules.Is(b.Def)) return;
            string line = $"#{b.Id} {b.Def} order={Fuels39(b)} off={string.Join(",", (b.Disabled ?? new HashSet<string>()).OrderBy(i => i))} reserve={SmeltRules.ReserveOf(b)}" + (FactoryRules.Is(b.Def) ? $" product={FactoryRules.Current(b).Output}" : "");
            if (_mpSmeltSeen.TryGetValue(b.Id, out var last) && last == line) return;
            _mpSmeltSeen[b.Id] = line;
            GD.Print($"[mp] smelt{mark} {line}");
        }
        foreach (var b in _session.Buildings.All) OnBuilding(b, '=');
        _session.Buildings.Added += b => OnBuilding(b, '~');
        _session.Buildings.Changed += b => OnBuilding(b, '~');
    }

    /// <summary>
    /// Multiplayer step "smelt39" (role "a"): a smelter (debug building), the client moves the sticks to the top, switches
    /// coal off and sets the reserve 75; a worker fetches ore and sticks and bars come to the stockpile. Other clients log
    /// the changed order (MpWatchSmelt39). Prints "[mp] smelt39: … ok=…".
    /// </summary>
    async Task MpSmelt39()
    {
        try
        {
            // 0.45 fix (r45b, shard M2): the step began in the evening; the smelter waited for his first ore and went to
            // sleep in the only house, 500 m away, until the next morning. Morning of the same day for this step.
            if (_session.Clock is { } clock)
                _session.Actions.Send(new DebugSeasonCommand("hours", Hours: Math.Floor(clock.TotalHours / 24.0) * 24.0 + 8.0));
            var p = _world.Player;
            var def = BuildingDatabase.Get(SmeltRules.Smelter);
            if (Spot38(def, (int)Math.Floor(p.WorldX) + 8, (int)Math.Floor(p.WorldZ) + 6) is not { } s)
            {
                GD.Print("[mp] smelt39: no free spot ok=False");
                return;
            }
            // 0.43: the smelter is "Handwerk"; "Stein" stays off. With "Stein" on (the smelter's category up to 0.42) the
            // second worker went for the rocks around the smelter with stone in his hands, so "Träger schicken" took the
            // smelter's own worker (FreeWorkerNear) and nobody smelted for minutes (r43a/r43c, shard M2).
            foreach (var job in new[] { "transport", "build", "wood", "stone" }) _session.Actions.Send(new JobPriorityCommand(job, 0));
            _session.Actions.Send(new JobPriorityCommand("craft", JobRules.MaxPriority));
            _session.Actions.Send(new DebugTroopsCommand("building", def.Id, s.X, s.Z));
            Building B() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s.X && b.Z == s.Z);
            await WaitFor(() => !InGame || B() != null, 8);
            if (!InGame) return;
            if (B() is not { } smelter)
            {
                GD.Print("[mp] smelt39: smelter missing ok=False");
                return;
            }
            long id = smelter.Id;
            // 0.43 fix: a storehouse beside the smelter when the village's stores are far. In shard M2 Anna stood 180 m
            // from the store after the earlier steps: one carrier needed two minutes a trip (ore, sticks, bars), longer
            // than the waits.
            var sf0 = smelter.GetFootprint();
            var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
            bool storeNear = _session.Buildings.All.Any(b => (b.Def == VillageRules.Storehouse || b.Def == VillageRules.TownCenter) && b.Construction == null
                && VillageRules.TeamOf(b) == VillageRules.TeamOf(smelter) && b.GetFootprint().DistanceTo(sf0.CenterX, sf0.CenterZ) < 40);
            if (!storeNear && lagerDef != null && Spot38(lagerDef, sf0.X0 - lagerDef.SizeX - 2, sf0.Z0) is { } ls)
            {
                _session.Actions.Send(new DebugTroopsCommand("building", lagerDef.Id, ls.X, ls.Z));
                await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == lagerDef.Id && b.X == ls.X && b.Z == ls.Z), 8);
            }
            _session.Actions.Send(new BuildingSettingsCommand(id, Fuel: SmeltRules.Sticks, FuelMove: -3));
            _session.Actions.Send(new BuildingSettingsCommand(id, Toggle: SmeltRules.Coal, Off: true));
            _session.Actions.Send(new BuildingSettingsCommand(id, WoodReserve: 75));
            bool set = await WaitFor(() => !InGame || B() is { } b && Fuels39(b) == "sticks,coal,charcoal,wood" && !BuildingToggleRules.Enabled(b, SmeltRules.Coal) && SmeltRules.ReserveOf(b) == 75, 8);
            if (!InGame) return;
            int team = VillageRules.TeamOf(B());
            _session.Actions.Send(new DebugGrantCommand(IronRules.Bar, -20)); // room, if an earlier step filled the store
            _session.Actions.Send(new DebugGrantCommand(IronRules.Ore, 10));
            _session.Actions.Send(new DebugGrantCommand(SmeltRules.Sticks, 20));
            await Wait(1);
            int had = _session.Village.Count(team, IronRules.Bar);
            var f = smelter.GetFootprint();
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, f.CenterX, f.Z0 - 3)); // a smelter and a carrier
            Unit Man() => _session.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == id);
            string burnt = null;
            int looks = 0;
            // The free one is sent as carrier again and again (the store may be too far for the village's own carriers).
            double nextState = 0;
            void Carry()
            {
                if (++looks % 300 == 0 && Man() != null && !_session.Units.All.Any(u => u.Order == UnitOrder.Carry && u.PorterAt == id)) _session.Actions.Send(new TransportCommand(TransportCommand.Send, id));
                if (TestClock >= nextState) // 0.43: what the smelter's people do (diagnostics of a failed run)
                {
                    nextState = TestClock + 20;
                    var team0 = VillageRules.TeamOf(B());
                    string people = string.Join(" ", _session.Units.All.Where(u => u.Team == team0 && u.Kind == UnitRules.Worker && (u.Target == id || u.PorterAt == id || u.Source == id))
                        .Select(u => Invariant($"#{u.Id}:{u.Order}/{u.Activity}/t{u.Target}/p{u.PorterAt}/w{u.WaitReason ?? "-"}@({u.X:0},{u.Z:0})")));
                    GD.Print(Invariant($"[mp] smelt39-state t={TestClock:0} man=#{Man()?.Id} working={B()?.Food?.Working} burn={B()?.BurnItem ?? "-"} people={people}"));
                }
            }
            bool inside = await WaitFor(() =>
            {
                Carry();
                burnt = B()?.BurnItem;
                return !InGame || Man() is { Activity: UnitActivity.Inside } && B()?.Food?.Working == true && burnt != null;
            }, 300); // the stockpile can be 130 m away (two trips)
            bool made = await WaitFor(() =>
            {
                Carry();
                return !InGame || _session.Village.Count(team, IronRules.Bar) > had;
            }, 200);
            if (!InGame) return;
            GD.Print(Invariant($"[mp] smelt39: smelter #{id}: settings back from the server {set}, smelts inside {inside} with {burnt ?? "-"}, bars {had} -> {_session.Village.Count(team, IronRules.Bar)} {made} ok={set && inside && burnt == SmeltRules.Sticks && made}"));
            _session.Actions.Send(new JobPriorityCommand("stone", 0));
            _session.Actions.Send(new JobPriorityCommand("craft", 0));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] smelt39: failed {e.Message} ok=False");
        }
    }
}
