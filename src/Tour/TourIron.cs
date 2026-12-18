using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.34 (agent E): automated checks of iron (src/Game/IronVeins.cs): single-player tour step "iron" and the
// multiplayer step (group "iron"). Mining is sped up with DebugMineAdvance / DebugMineCommand.
public partial class Main
{
    /// <summary>
    /// A mine origin cell within <paramref name="maxR"/> m of (x, z) on a vein of <paramref name="kind"/> with a share of at least
    /// <paramref name="minShare"/> that <paramref name="check"/> allows (null = fine), nearest first; keeps 1 m from
    /// other buildings. Null when there is none.
    /// </summary>
    /// <summary>
    /// 0.34 fix: late in a long session the stone store is full (the town centre alone holds 200); miners then rest
    /// ("Lager voll") and the mine brings neither stone nor ore. Takes stone out down to <paramref name="keep"/> for the
    /// step (debug command, SP and MP); <see cref="GiveStoneBack"/> restores it. Returns the stone taken.
    /// </summary>
    async Task<int> RoomForStone(int keep = 20)
    {
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        int had = store.Count(team, MineRules.Stone), take = Math.Max(0, had - keep);
        if (take <= 0) return 0;
        _session.Actions.Send(new DebugGrantCommand(MineRules.Stone, -take));
        await WaitFor(() => !InGame || store.Count(team, MineRules.Stone) <= keep, 5);
        return take;
    }

    void EmptyIntoStore(Building b)
    {
        while (_authority.ExtractFrom(b, _ => true, 9999) is { Count: > 0 } s) _authority.VillageDeposit(VillageRules.TeamOf(b), s.Item, s.Count);
    }

    /// <summary>Pieces of an item (null = everything) in a mine's storage as this peer sees it.</summary>
    int MineStored(long id, string item) =>
        _session.Buildings.Get(id)?.Storage?.Where(s => s != null && s.Count > 0 && (item == null || s.Item == item)).Sum(s => s.Count) ?? 0;

    /// <summary>MP: two more workers who will carry for the mine (SendMineCarriers).</summary>
    async Task<List<long>> MineCarriers(Building mine)
    {
        var known = _session.Units.All.Select(u => u.Id).ToHashSet();
        var (x, z) = MineFront(mine, BuildingDatabase.Get(mine.Def), 3.5);
        _session.Actions.Send(new DebugSpawnWorkersCommand(2, x, z));
        List<long> Fresh() => _session.Units.All.Where(u => !known.Contains(u.Id)).Select(u => u.Id).Take(2).ToList();
        await WaitFor(() => !InGame || Fresh().Count == 2, 10);
        return Fresh();
    }

    /// <summary>
    /// MP: "Träger schicken" once something lies in the mine: they take every full load at once (the village's own carriers of
    /// level 2 come only when the output is full, and a full output changes the share).
    /// </summary>
    void SendMineCarriers(Building mine, List<long> carriers)
    {
        if (MineStored(mine.Id, null) > 0 && carriers.Any(id => _session.Units.Get(id) is { } u && u.PorterAt != mine.Id))
            _session.Actions.Send(new TransportCommand(TransportCommand.Send, mine.Id, carriers));
    }

    /// <summary>MP: the carriers bring in what they hold and are free again.</summary>
    async Task FreeMineCarriers(List<long> carriers)
    {
        await WaitFor(() => !InGame || carriers.All(id => _session.Units.Get(id) is not { CarryCount: > 0 }), 20);
        foreach (long id in carriers)
            if (InGame && _session.Units.Get(id) is { } u) _session.Actions.Send(new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, u.X, u.Z));
    }

    /// <summary>Counts the loads that came into the mine's storage since the last look: each rise of an item, in loads of what a worker carries.</summary>
    Dictionary<string, int> CountMineLoads(long id, Dictionary<string, int> last, Dictionary<string, int> loads)
    {
        int load = Math.Max(1, UnitRules.CarryCapacity + (int)Math.Round(_session.Tech.Modifier(VillageRules.DefaultTeam, TechRules.KeyCarry)));
        foreach (string item in new[] { MineRules.Stone, IronRules.Ore, VeinRules.Coal })
        {
            int now = MineStored(id, item), rise = now - last.GetValueOrDefault(item);
            last[item] = now;
            if (rise > 0) loads[item] = loads.GetValueOrDefault(item) + Math.Max(1, (int)Math.Round(rise / (double)load));
        }
        return loads;
    }

    void GiveStoneBack(int taken)
    {
        if (taken > 0 && InGame) _session.Actions.Send(new DebugGrantCommand(MineRules.Stone, taken));
    }

    /// <summary>Diagnostics: the workers of a mine (state, carry, home) and the nearest drop-off.</summary>
    string MineCrew(long mineId)
    {
        var m = _session.Buildings.Get(mineId);
        if (m == null) return "no mine";
        var mf = m.GetFootprint();
        var drops = _session.Buildings.All.Where(b => BuildingDatabase.Get(b.Def)?.DropOff == true && b.Construction == null).ToList();
        var near = drops.OrderBy(b => b.GetFootprint().DistanceTo(mf.CenterX, mf.CenterZ)).FirstOrDefault();
        double dd = near == null ? -1 : near.GetFootprint().DistanceTo(mf.CenterX, mf.CenterZ);
        var crew = _session.Units.All.Where(u => u.Target == mineId).Select(u =>
            $"#{u.Id} {u.Order}/{u.Activity} carry={u.Carry}x{u.CarryCount} rest={u.Resting} home={u.Home} at {u.X:0},{u.Z:0}");
        return $"mine at {mf.CenterX:0},{mf.CenterZ:0}; drop-off {near?.Def} #{near?.Id} at {near?.X},{near?.Z} {dd:0} m; others {string.Join(",", _session.Buildings.All.Where(o => o.Id != mineId && o.GetFootprint().DistanceTo(mf.CenterX, mf.CenterZ) < 60).Select(o => $"{o.Def.Replace("building.", "")}@{o.X},{o.Z}"))}; crew [{string.Join("; ", crew)}]";
    }

    /// <summary>0.36: a mine spot at a rock wall on a vein of <paramref name="kind"/> with <paramref name="minShare"/> or more (TourMine36.cs).</summary>
    WallSpot? VeinSpot(BuildingDef def, VeinKind kind, double x, double z, double maxR, double minShare, Func<int, int, int, string> check, bool besideTownCentre = false) =>
        MineWallSpot(x, z, maxR, (cx, cz, r) =>
        {
            var f = Footprint.Of(def, cx, cz, r);
            if (_session.Buildings.All.Any(o => o.GetFootprint().Overlaps(new Footprint(f.X0 - 1, f.Z0 - 1, f.W + 2, f.D + 2)))) return BuildRules.TextNoRoom;
            return check(cx, cz, r);
        }, kind, minShare, besideTownCentre);

    /// <summary>
    /// Single-player tour step (--shots, key "iron"; after workers, village): a mine on an iron vein: the build menu
    /// shows "Eisen: N %" at the cursor and in its status line (screenshot "iron_place"); sped-up miners bring that
    /// share of their loads as iron ore ("iron_mine"); the mine's window repeats the share ("iron_mine_window"); the
    /// upgrade to level 3 lists and needs iron bars ("iron_upgrade", refused without, paid with them); a furnace
    /// smelts 4 ore with wood into 2 bars ("iron_furnace"); a coal mine near it ("coal_place"); the map layer "Erz" ("iron_map", also at 1280×720).
    /// Restores the job priorities. Prints "[auto] iron: … ok=…".
    /// </summary>
    async Task TourIron(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Village;
        if (p == null || store == null || _authority == null)
        {
            GD.Print("[auto] iron: setup ok=False (no player, village or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var def = BuildingDatabase.Get(MineRules.Mine);
        var loads = new List<(long Mine, string Item)>();
        void OnProduced(Building b, string item, int n) => loads.Add((b.Id, item));
        _authority.MineProduced += OnProduced;
        var prio0 = _authority.Village?.JobsOf(team)?.ToDictionary(kv => kv.Key, kv => kv.Value);
        try
        {
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            if (_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            foreach (var c in def.Cost) _authority.VillageDeposit(team, c.Item, c.Amount * 2);

            // 1) A mine spot on a vein (20 % or more) near the hero, the cursor hint and the status line.
            var spot = VeinSpot(def, VeinKind.Iron, p.WorldX, p.WorldZ, 120, 0.2, (x, z, r) => MineCheckNoReach(def, x, z, r))
                ?? VeinSpot(def, VeinKind.Iron, p.WorldX, p.WorldZ, 400, 0.12, (x, z, r) => MineCheckNoReach(def, x, z, r)); // 0.34: late in a long tour the hero may stand in lowland far from rocks
            if (spot is not { } s)
            {
                GD.Print("[auto] iron: no mine spot at a rock wall on an iron vein within 400 m ok=False");
                return;
            }
            var f = Footprint.Of(def, s.X, s.Z, s.Rotation);
            var (tx, tz) = MineFront(def, s.X, s.Z, s.Rotation, 4.0, 2.5); // 0.36: in front of the portal (the wall behind)
            _world.TeleportPlayer(tx, tz);
            _world.Rig.SnapToTarget();
            await Wait(0.3);
            menu.Open();
            menu.Select(def.Id);
            menu.PointerOverride = CellScreen(def, s.X, s.Z, s.Rotation);
            await Wait(0.3);
            await Frames(2);
            string want = IronRules.ShareText(s.Share);
            string hint = menu.CursorHintText, status = menu.StatusText;
            bool atCell = menu.Cell == (s.X, s.Z);
            await Shot(dir, "iron_place");
            menu.PointerOverride = null;
            MenuRotation(s.Rotation);
            string problem = menu.PlaceAt(s.X, s.Z);
            await Frames(3);
            menu.Close();
            var mine = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == s.X && o.Z == s.Z);
            if (mine != null && mine.Construction != null) _authority.AddBuildWork(mine.Id, 1000);
            bool hintOk = atCell ? hint.Contains(want) && status.StartsWith(want) : hint.Contains("Eisen: ") && status.Contains("Eisen: ");
            GD.Print($"[auto] iron: place at {s.X},{s.Z} share {want} (cursor on cell {atCell}), hint '{hint.Replace("\n", " | ")}', status '{status}', placed #{mine?.Id.ToString() ?? "-"} ({problem ?? "ok"}) ok={hintOk && mine != null && Math.Abs(_authority.MineVeinShare(mine) - s.Share) < 1e-9}");
            if (mine == null) return;
            var mf = mine.GetFootprint();

            // 2) A storehouse in front (short trips), three miners, sped up: the vein's share of loads is iron ore.
            var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
            foreach (var c in lagerDef.Cost) _authority.VillageDeposit(team, c.Item, c.Amount);
            if (MineFront(mine, def, 7.0) is var (lx0, lz0) && FoodCell(lagerDef, lx0, lz0, 18) is { } l)
            {
                var lf = Footprint.Of(lagerDef, l.X, l.Z, 0);
                _world.TeleportPlayer(lf.CenterX, lf.Z0 - 2.0);
                await Frames(2);
                menu.Open();
                menu.Select(lagerDef.Id);
                await Frames(2);
                menu.PlaceAt(l.X, l.Z);
                await Frames(3);
                menu.Close();
                var lager = _session.Buildings.All.FirstOrDefault(o => o.Def == lagerDef.Id && o.X == l.X && o.Z == l.Z);
                if (lager != null && lager.Construction != null) _authority.AddBuildWork(lager.Id, 1000);
            }
            var (px, pz) = MineRules.Portal(mine, def);
            for (int i = 0; i < def.WorkerSlots; i++) { var (wx, wz) = MineFront(mine, def, 1.5, -1.5 + i * 1.5); _authority.SpawnWorker(team, wx, wz); }
            var prio = new Dictionary<string, int>(prio0 ?? new Dictionary<string, int>()) { ["stone"] = JobRules.MaxPriority };
            foreach (var k in new[] { "wood", "food", "build", "transport" }) prio[k] = 0;
            _authority.SetJobPriorities(team, prio);
            _world.TeleportPlayer(MineFront(mine, def, 2.0, 3.0).X, MineFront(mine, def, 2.0, 3.0).Z);
            int stoneTaken = await RoomForStone();
            int ore0 = store.Count(team, IronRules.Ore);
            int Loads() => loads.Count(x => x.Mine == mine.Id);
            ulong t0 = SimMsec();
            while (InGame && Loads() < 9 && SimMsec() - t0 < 120000)
            {
                _authority.DebugMineAdvance(mine.Id, 1000);
                await Wait(0.2);
                EmptyIntoStore(mine); // the carriers' part, without their way
                await Wait(0.5);
            }
            await Shot(dir, "iron_mine");
            int n = Loads(), ore = loads.Count(x => x.Mine == mine.Id && x.Item == IronRules.Ore);
            int expect = (int)Math.Floor(n * s.Share);
            await WaitFor(() => !InGame || store.Count(team, IronRules.Ore) > ore0, 30);
            int oreStock = store.Count(team, IronRules.Ore) - ore0;
            GD.Print($"[auto] iron: mine #{mine.Id} at {want}: {ore} of {n} loads iron ore (about {expect}), stockpile +{oreStock} iron ore ok={n >= 9 && ore >= 1 && Math.Abs(ore - expect) <= 1 && oreStock > 0}");
            _authority.SetJobPriorities(team, prio0 ?? new Dictionary<string, int>());
            GiveStoneBack(stoneTaken);

            // 2b) Coal: a mine on a coal vein near the iron mine (both kinds lie within 50 m); the cursor shows "Kohle: N %"
            // and its loads bring that share as coal.
            foreach (var c in def.Cost) _authority.VillageDeposit(team, c.Item, c.Amount);
            var coalSpot = VeinSpot(def, VeinKind.Coal, mf.CenterX, mf.CenterZ, 250, 0.12, (x, z, r) => MineCheckNoReach(def, x, z, r));
            if (coalSpot is { } cs)
            {
                var cf = Footprint.Of(def, cs.X, cs.Z, cs.Rotation);
                var (ctx, ctz) = MineFront(def, cs.X, cs.Z, cs.Rotation, 4.0, 2.5);
                _world.TeleportPlayer(ctx, ctz);
                _world.Rig.SnapToTarget();
                await Wait(0.3);
                menu.Open();
                menu.Select(def.Id);
                menu.PointerOverride = CellScreen(def, cs.X, cs.Z, cs.Rotation);
                await Wait(0.3);
                await Frames(2);
                string coalWant = VeinRules.Text(VeinKind.Coal, cs.Share);
                string coalHint = menu.CursorHintText, coalStatus = menu.StatusText;
                bool coalAt = menu.Cell == (cs.X, cs.Z);
                await Shot(dir, "coal_place");
                menu.PointerOverride = null;
                MenuRotation(cs.Rotation);
                menu.PlaceAt(cs.X, cs.Z);
                await Frames(3);
                menu.Close();
                var coalMine = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == cs.X && o.Z == cs.Z);
                if (coalMine != null && coalMine.Construction != null) _authority.AddBuildWork(coalMine.Id, 1000);
                int cn = 0, coal = 0, coalStock = 0;
                if (coalMine != null)
                {
                    var (cpx, cpz) = MineRules.Portal(coalMine, def);
                    for (int i = 0; i < def.WorkerSlots; i++) { var (wx, wz) = MineFront(coalMine, def, 1.5, -1.5 + i * 1.5); _authority.SpawnWorker(team, wx, wz); }
                    _authority.SetJobPriorities(team, prio);
                    int coalStoneTaken = await RoomForStone();
                    int coal0 = store.Count(team, VeinRules.Coal);
                    int CoalLoads() => loads.Count(x => x.Mine == coalMine.Id);
                    ulong tc0 = SimMsec();
                    while (InGame && CoalLoads() < 10 && SimMsec() - tc0 < 300000) // the coal mine may lie 80 m from the store
                    {
                        _authority.DebugMineAdvance(coalMine.Id, 1000);
                        await Wait(0.2);
                        EmptyIntoStore(coalMine); // the carriers' part, without their way
                        await Wait(0.5);
                    }
                    cn = CoalLoads();
                    if (CoalLoads() < 10) GD.Print($"[auto] iron: coal crew {MineCrew(coalMine.Id)}");
                    coal = loads.Count(x => x.Mine == coalMine.Id && x.Item == VeinRules.Coal);
                    await WaitFor(() => !InGame || store.Count(team, VeinRules.Coal) > coal0, 30);
                    coalStock = store.Count(team, VeinRules.Coal) - coal0;
                    _authority.SetJobPriorities(team, prio0 ?? new Dictionary<string, int>());
                    GiveStoneBack(coalStoneTaken);
                }
                int coalExpect = (int)Math.Floor(cn * cs.Share);
                bool coalHintOk = coalAt ? coalHint.Contains(coalWant) && coalStatus.StartsWith(coalWant) : coalHint.Contains("Kohle: ");
                bool onlyStoneCoal = loads.Where(x => x.Mine == coalMine?.Id).All(x => x.Item == MineRules.Stone || x.Item == VeinRules.Coal);
                GD.Print($"[auto] iron: coal mine #{coalMine?.Id.ToString() ?? "-"} at {cs.X},{cs.Z} ({Dist(cf.CenterX, cf.CenterZ, mf.CenterX, mf.CenterZ):0} m from the iron mine), hint '{coalHint.Replace("\n", " | ")}', {coal} of {cn} loads coal (about {coalExpect}), stockpile +{coalStock} coal, no iron {onlyStoneCoal} ok={coalHintOk && coalMine != null && cn >= 10 && coal >= 1 && Math.Abs(coal - coalExpect) <= 1 && coalStock > 0 && onlyStoneCoal}");
            }
            else GD.Print("[auto] iron: no coal vein (12 % or more) within 80 m of the iron mine ok=False");

            // 3) The mine's window repeats the share.
            _world.TeleportPlayer(MineFront(mine, def, 2.0, 3.0).X, MineFront(mine, def, 2.0, 3.0).Z);
            await Frames(2);
            UseBuildingNow(mine);
            await Wait(0.6);
            string windowStatus = _hud.Storage.Workplace?.StatusText ?? "";
            await Shot(dir, "iron_mine_window");
            GD.Print($"[auto] iron: mine window '{windowStatus.Replace("\n", " | ")}' ok={_hud.Storage.IsOpen && windowStatus.Contains(want)}");

            // 4) Level 2, then level 3: listed with iron bars, refused without, paid with them.
            foreach (var c in UpgradeRules.Cost(def, 2)) _authority.VillageDeposit(team, c.Item, c.Amount);
            bool l2 = _authority.StartUpgrade(0, mine.Id) && _authority.AddUpgradeWorkSupplied(_authority.Buildings.Get(mine.Id), 1000);
            int bars0 = store.Count(team, IronRules.Bar);
            if (bars0 > 0) _authority.Village.Take(team, IronRules.Bar, bars0);
            foreach (var c in UpgradeRules.Cost(def, 3).Where(c => c.Item != IronRules.Bar)) _authority.VillageDeposit(team, c.Item, c.Amount);
            await Wait(0.8);
            string detail = _hud.Storage.Upgrade?.DetailText ?? "";
            await Shot(dir, "iron_upgrade");
            bool refused = !_authority.StartUpgrade(0, mine.Id);
            int need = UpgradeRules.IronBars(def, 3);
            _authority.VillageDeposit(team, IronRules.Bar, need);
            bool started = _authority.StartUpgrade(0, mine.Id);
            int barsLeft = store.Count(team, IronRules.Bar);
            bool l3 = started && _authority.AddUpgradeWorkSupplied(_authority.Buildings.Get(mine.Id), 1000);
            await Frames(3);
            if (bars0 > 0) _authority.VillageDeposit(team, IronRules.Bar, bars0);
            _hud.Storage.Close();
            GD.Print($"[auto] iron: upgrade level 2 {l2}, offer '{detail.Replace("\n", " | ")}', level 3 refused without bars {refused}, with {need} bars started {started} (left {barsLeft}), level {UpgradeRules.Level(_authority.Buildings.Get(mine.Id))} ok={l2 && detail.Contains($"{need} Eisenbarren") && refused && started && barsLeft == 0 && l3}");

            // 5) A furnace smelts 4 iron ore with wood into 2 iron bars.
            var furnaceDef = BuildingDatabase.Get("building.furnace");
            var invBefore = furnaceDef.Cost.ToDictionary(c => c.Item, c => _session.Inventory.Count(c.Item));
            foreach (var c in furnaceDef.Cost) _session.Inventory.Add(c.Item, c.Amount);
            Building furnace = null;
            if (MineFront(mine, def, 6.0, 8.0) is var (fx0, fz0) && FoodCell(furnaceDef, fx0, fz0, 18) is { } fc)
            {
                var ff = Footprint.Of(furnaceDef, fc.X, fc.Z, 0);
                _world.TeleportPlayer(ff.CenterX, ff.Z0 - 2.0);
                await Frames(2);
                menu.Open();
                menu.Select(furnaceDef.Id);
                await Frames(2);
                menu.PlaceAt(fc.X, fc.Z);
                await Frames(3);
                menu.Close();
                furnace = _session.Buildings.All.FirstOrDefault(o => o.Def == furnaceDef.Id && o.X == fc.X && o.Z == fc.Z);
            }
            int bars = 0;
            if (furnace != null)
            {
                var af = _authority.Buildings.Get(furnace.Id);
                _authority.InsertInto(af, IronRules.Ore, 4);
                _authority.InsertInto(af, "item.wood", 2);
                OpenMachine(furnace.Id);
                int Bars() => _session.Buildings.Get(furnace.Id)?.Machine?.Output?.Where(o => o.Item == IronRules.Bar).Sum(o => o.Count) ?? 0;
                await WaitFor(() => !InGame || Bars() >= 2, 30);
                await Wait(0.3);
                bars = Bars();
                await Shot(dir, "iron_furnace");
                _hud.GetNodeOrNull<MachineWindow>("Machine")?.Close();
                if (_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            }
            foreach (var (item, count) in invBefore) // what the furnace did not take goes again
                if (_session.Inventory.Count(item) > count) _session.Inventory.Remove(item, _session.Inventory.Count(item) - count);
            GD.Print($"[auto] iron: furnace #{furnace?.Id.ToString() ?? "-"} smelted {bars} iron bars from 4 ore with wood ok={bars == 2}");

            // 6) The map layer "Eisen" around the mine (also at 1280×720).
            var map = MapWindow.Find(_hud);
            bool mapOk = false;
            if (map != null)
            {
                bool before = MapWindow.IsLayerOn(MapLayers.Ore);
                PressKey(Key.M);
                await Frames(3);
                map.SetLayer(MapLayers.Ore, true);
                map.View.Follow = false;
                map.View.CenterOn(mf.CenterX, mf.CenterZ);
                map.View.ZoomTo(2f);
                await WaitUntil(() => map.Terrain != null && map.Terrain.ReadyCount >= 6 && !map.Terrain.Busy, 20);
                await Wait(0.3);
                var button = map.LayerButtonRect(MapLayers.Ore);
                await Shot(dir, "iron_map");
                var window = GetWindow();
                var oldSize = window.Size;
                window.Size = new Vector2I(1280, 720);
                await Wait(0.6);
                var button720 = map.LayerButtonRect(MapLayers.Ore);
                var screen = GetViewport().GetVisibleRect().Size;
                bool fits = button720.Size.X > 0 && button720.End.X <= screen.X && button720.End.Y <= screen.Y;
                await Shot(dir, "iron_map_720p");
                window.Size = oldSize;
                await Wait(0.4);
                mapOk = map.IsOpen && button.Size.X > 0 && fits && MapLayers.Get(MapLayers.Ore)?.Label == OreMapRules.LayerLabel;
                map.SetLayer(MapLayers.Ore, before);
                if (map.IsOpen) PressKey(Key.M);
                await Frames(3);
                GD.Print($"[auto] iron: map layer '{MapLayers.Get(MapLayers.Ore)?.Label}' button {button.Size.X:0}×{button.Size.Y:0}, 720p fits {fits} ok={mapOk}");
            }
            else GD.Print("[auto] iron: map layer ok=False (no map window)");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] iron failed: {e}");
            GD.Print($"[auto] iron: failed ok=False {e.Message}");
        }
        finally
        {
            _authority.MineProduced -= OnProduced;
            menu.PointerOverride = null;
            menu.Close();
            if (prio0 != null) _authority.SetJobPriorities(team, prio0);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk", key "iron"): Dora (a client) builds a mine on an iron vein (the
    /// nearest allowed cell with 15 % or more within 160 m; the hero walks there), shows the share in the build menu,
    /// spawns three miners and speeds them up (DebugMineCommand) until 8 loads came out; counts the ore loads on her
    /// mirror. Then the upgrade to level 3 is refused without iron bars and starts with them (cancelled again, the
    /// stockpile gets everything back), and a furnace smelts 4 ore with mined coal into 2 bars that she takes out.
    /// Prints "[mp] iron: …" lines; the host logs "[mp] seen-iron …" (its own authority's share and loads).
    /// </summary>
    async Task MpIron()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(MineRules.Mine);
        var menu = _hud.Build;
        string result = "no mine";
        bool ok = false;
        Building mine = null;
        try
        {
            foreach (var c in def.Cost.Concat(UpgradeRules.Cost(def, 2)).Concat(UpgradeRules.Cost(def, 3).Where(c => c.Item != IronRules.Bar)).GroupBy(c => c.Item))
            {
                int want = c.Sum(x => x.Amount) + 20;
                if (store.Count(team, c.Key) < want) _session.Actions.Send(new DebugGrantCommand(c.Key, want - store.Count(team, c.Key)));
            }
            await WaitFor(() => !InGame || def.Cost.All(c => store.Count(team, c.Item) >= c.Amount), 5);
            if (!InGame) return;
            var spot = await MpWalkToWallSpot((x, z, r) => menu.CheckPlacement(def, x, z, r, true, null), VeinKind.Iron, 0.12); // 0.36: at a wall near the town centre, reached on foot (TourMine36.cs)
            if (spot is not { } s)
            {
                result = $"no reachable mine spot at a rock wall on an iron vein (12 % or more) within {WallReach:0} m of the town centre";
                return;
            }
            var f = Footprint.Of(def, s.X, s.Z, s.Rotation);
            if (!InGame) return;
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            MenuRotation(s.Rotation);
            string problem = menu.PlaceAt(s.X, s.Z);
            string shown = VeinRules.Text(MineRules.Vein(def.Mine, _session.Changes.Seed, f)); // what the build menu shows at this cell (BuildMenu.VeinShareHere)
            Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s.X && b.Z == s.Z);
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            mine = Found();
            if (mine == null)
            {
                result = $"mine not placed at {s.X},{s.Z}: {problem}";
                return;
            }
            await MpStoreBeside(mine); // 0.36: short trips (TourMine36.cs)
            if (!InGame) return;
            var (px, pz) = MineRules.Portal(mine, def);
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(def.WorkerSlots, MineFront(mine, def, 2.0).X, MineFront(mine, def, 2.0).Z));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id)) >= def.WorkerSlots, 10);
            int stoneTaken = await RoomForStone();
            _session.Actions.Send(new JobPriorityCommand("stone", JobRules.MaxPriority));
            // Loads as they arrive in the mine's storage (mirror); two carriers keep it from filling up.
            Dictionary<string, int> last = new(), loads = new();
            var carriers = await MineCarriers(mine);
            int n = 0, ore = 0;
            ulong t0 = SimMsec(), lastPush = 0, lastSend = 0;
            await WaitFor(() => !InGame || _session.Buildings.Get(mine.Id)?.Construction == null, 60);
            // 0.36: at 12–19 % share 8 loads may bring no ore by chance: go on (up to 20 loads) until one came out.
            while (InGame && (n < 8 || (ore == 0 && n < 20)) && SimMsec() - t0 < 300000)
            {
                if (SimMsec() - lastPush > 1000 && MineStored(mine.Id, MineRules.Stone) < UnitRules.CarryCapacity) // with three more loads the output is not full yet: then they would look for ore only
                {
                    _session.Actions.Send(new DebugMineCommand(mine.Id, 1000));
                    lastPush = SimMsec();
                }
                if (SimMsec() - lastSend > 1000)
                {
                    SendMineCarriers(mine, carriers);
                    lastSend = SimMsec();
                }
                CountMineLoads(mine.Id, last, loads);
                (n, ore) = (loads.Values.Sum(), loads.GetValueOrDefault(IronRules.Ore));
                await Frames(1);
            }
            if (n < 8) GD.Print($"[mp] iron-crew: {MineCrew(mine.Id)}");
            _session.Actions.Send(new JobPriorityCommand("stone", 0));
            await FreeMineCarriers(carriers);
            GiveStoneBack(stoneTaken);
            int expect = (int)Math.Floor(n * s.Share);
            ok = n >= 8 && ore >= 1 && Math.Abs(ore - expect) <= 2 && shown == IronRules.ShareText(s.Share);
            result = $"mine #{mine.Id} share={IronRules.Percent(s.Share)} shown='{shown}' loads={n} ore={ore} expect={expect}";
        }
        catch (Exception e)
        {
            result = "failed " + e.Message;
        }
        finally
        {
            menu.Close();
            if (InGame) GD.Print($"[mp] iron: {result} ok={ok}");
        }
        if (!InGame) return;
        await MpCoal();
        if (!InGame) return;
        await MpIronUpgrade(mine, def);
        if (!InGame) return;
        await MpIronFurnace();
        // The miners still carrying finish their trip; then the stockpile stays as the observers compare it.
        await WaitFor(() => !InGame || !_session.Units.All.Any(u => u.Order is UnitOrder.Work or UnitOrder.Carry && u.CarryCount > 0), 60);
        // 0.36: the mines stand at rock walls up to ~130 m away (MineRules.CliffFit) and the hero stays there: Main runs this
        // step after the village steps (just before the caves), which expect him on the open ground near the town centre.
    }

    /// <summary>MP: a mine on a coal vein (15 % or more within 120 m); its loads bring that share as coal, never iron. "[mp] iron-coal: …".</summary>
    async Task MpCoal()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(MineRules.Mine);
        var menu = _hud.Build;
        string result = "no coal mine";
        bool ok = false;
        try
        {
            foreach (var c in def.Cost)
                if (store.Count(team, c.Item) < c.Amount) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount - store.Count(team, c.Item)));
            await WaitFor(() => !InGame || def.Cost.All(c => store.Count(team, c.Item) >= c.Amount), 5);
            if (!InGame) return;
            var spot = await MpWalkToWallSpot((x, z, r) => menu.CheckPlacement(def, x, z, r, true, null), VeinKind.Coal, 0.12); // 0.36: at a wall near the town centre, reached on foot (TourMine36.cs)
            if (spot is not { } s)
            {
                result = $"no reachable mine spot at a rock wall on a coal vein (12 % or more) within {WallReach:0} m of the town centre";
                return;
            }
            var f = Footprint.Of(def, s.X, s.Z, s.Rotation);
            if (!InGame) return;
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            MenuRotation(s.Rotation);
            string problem = menu.PlaceAt(s.X, s.Z);
            string shown = VeinRules.Text(MineRules.Vein(def.Mine, _session.Changes.Seed, f));
            Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s.X && b.Z == s.Z);
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var mine = Found();
            if (mine == null)
            {
                result = $"coal mine not placed at {s.X},{s.Z}: {problem}";
                return;
            }
            await MpStoreBeside(mine); // 0.36: short trips (TourMine36.cs)
            if (!InGame) return;
            var (px, pz) = MineRules.Portal(mine, def);
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(def.WorkerSlots, MineFront(mine, def, 2.0).X, MineFront(mine, def, 2.0).Z));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id)) >= def.WorkerSlots, 10);
            int stoneTaken = await RoomForStone();
            _session.Actions.Send(new JobPriorityCommand("stone", JobRules.MaxPriority));
            Dictionary<string, int> last = new(), loads = new();
            var carriers = await MineCarriers(mine);
            int n = 0, coal = 0, iron = 0;
            ulong t0 = SimMsec(), lastPush = 0, lastSend = 0;
            await WaitFor(() => !InGame || _session.Buildings.Get(mine.Id)?.Construction == null, 60);
            while (InGame && (n < 8 || (coal == 0 && n < 20)) && SimMsec() - t0 < 300000) // 0.36: until one coal load (see MpIron)
            {
                if (SimMsec() - lastPush > 1000 && MineStored(mine.Id, MineRules.Stone) < UnitRules.CarryCapacity) // with three more loads the output is not full yet: then they would look for ore only
                {
                    _session.Actions.Send(new DebugMineCommand(mine.Id, 1000));
                    lastPush = SimMsec();
                }
                if (SimMsec() - lastSend > 1000)
                {
                    SendMineCarriers(mine, carriers);
                    lastSend = SimMsec();
                }
                CountMineLoads(mine.Id, last, loads);
                (n, coal, iron) = (loads.Values.Sum(), loads.GetValueOrDefault(VeinRules.Coal), loads.GetValueOrDefault(IronRules.Ore));
                await Frames(1);
            }
            _session.Actions.Send(new JobPriorityCommand("stone", 0));
            await FreeMineCarriers(carriers);
            GiveStoneBack(stoneTaken);
            int expect = (int)Math.Floor(n * s.Share);
            ok = n >= 8 && coal >= 1 && iron == 0 && Math.Abs(coal - expect) <= 2 && shown == VeinRules.Text(VeinKind.Coal, s.Share);
            result = $"mine #{mine.Id} share={VeinRules.Percent(s.Share)} shown='{shown}' loads={n} coal={coal} iron={iron} expect={expect}";
        }
        catch (Exception e)
        {
            result = "failed " + e.Message;
        }
        finally
        {
            menu.Close();
            if (InGame) GD.Print($"[mp] iron-coal: {result} ok={ok}");
        }
    }

    /// <summary>MP: level 2, then level 3 refused without iron bars, started with them, cancelled (refund). "[mp] iron-upgrade: …".</summary>
    async Task MpIronUpgrade(Building mine, BuildingDef def)
    {
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        string result = "no mine";
        bool ok = false;
        try
        {
            if (mine == null) return;
            // The coal mine before used up the stockpile: grant what level 2 costs (no iron bars at level 2).
            var cost2 = UpgradeRules.Cost(def, 2).ToList();
            foreach (var c in cost2)
                if (store.Count(team, c.Item) < c.Amount) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount - store.Count(team, c.Item)));
            await WaitFor(() => !InGame || cost2.All(c => store.Count(team, c.Item) >= c.Amount), 5);
            _session.Actions.Send(new UpgradeBuildingCommand(mine.Id));
            await WaitFor(() => !InGame || _session.Buildings.Get(mine.Id)?.Upgrade != null, 8);
            _session.Actions.Send(new DebugUpgradeCommand(mine.Id, 999));
            bool l2 = await WaitFor(() => !InGame || UpgradeRules.Level(_session.Buildings.Get(mine.Id)) == 2 && _session.Buildings.Get(mine.Id)?.Upgrade == null, 8);
            int bars = store.Count(team, IronRules.Bar), need = UpgradeRules.IronBars(def, 3);
            bool lacking = bars < need;
            _session.Actions.Send(new UpgradeBuildingCommand(mine.Id));
            await Wait(1.5);
            bool refused = _session.Buildings.Get(mine.Id)?.Upgrade == null;
            _session.Actions.Send(new DebugGrantCommand(IronRules.Bar, need));
            await WaitFor(() => !InGame || store.Count(team, IronRules.Bar) >= bars + need, 5);
            int before = store.Count(team, IronRules.Bar);
            _session.Actions.Send(new UpgradeBuildingCommand(mine.Id));
            bool started = await WaitFor(() => !InGame || _session.Buildings.Get(mine.Id)?.Upgrade != null, 8);
            bool paid = await WaitFor(() => !InGame || store.Count(team, IronRules.Bar) == before - need, 5);
            _session.Actions.Send(new UpgradeBuildingCommand(mine.Id, Cancel: true));
            bool back = await WaitFor(() => !InGame || _session.Buildings.Get(mine.Id)?.Upgrade == null && store.Count(team, IronRules.Bar) == before, 8);
            ok = l2 && lacking && refused && started && paid && back;
            result = $"mine #{mine.Id} level2={l2} refused-without-bars={refused} (had {bars}, need {need}) started-with-bars={started} paid={paid} cancel-refund={back} bars={store.Count(team, IronRules.Bar)}";
        }
        catch (Exception e)
        {
            result = "failed " + e.Message;
        }
        finally
        {
            if (InGame) GD.Print($"[mp] iron-upgrade: {result} ok={ok}");
        }
    }

    /// <summary>MP: a furnace (paid by the hero) smelts 4 iron ore with mined coal into 2 bars; she takes them out. "[mp] iron-furnace: …".</summary>
    async Task MpIronFurnace()
    {
        var inv = _session.Inventory;
        string result = "no furnace";
        bool ok = false;
        try
        {
            var def = BuildingDatabase.Get("building.furnace");
            foreach (var c in def.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount));
            _session.Actions.Send(new DebugHeroItemsCommand(IronRules.Ore, 4));
            _session.Actions.Send(new DebugHeroItemsCommand(VeinRules.Coal, 1)); // 0.34: mined coal as the fuel (30 s)
            await WaitFor(() => !InGame || def.Cost.All(c => inv.Count(c.Item) >= c.Amount) && inv.Count(IronRules.Ore) >= 4 && inv.Count(VeinRules.Coal) >= 1, 5);
            if (!InGame) return;
            // Placed like MpPlace, but the cost may come from the stockpile (the mine step granted stone there).
            var p = _world.Player;
            var menu = _hud.Build;
            var spot = FreeCell(def, (int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ)) ?? FreeCell(def, (int)Math.Floor(p.WorldX) - 3, (int)Math.Floor(p.WorldZ));
            if (spot is not { } sp)
            {
                result = "no free spot for the furnace";
                return;
            }
            menu.Select(def.Id);
            string problem = menu.PlaceAt(sp.X, sp.Z);
            Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == sp.X && b.Z == sp.Z);
            await WaitFor(() => !InGame || Found() != null, 6);
            menu.SetMode(BuildMenu.Mode.None);
            var furnace = Found();
            if (furnace == null)
            {
                result = $"furnace not placed at {sp.X},{sp.Z}: {problem ?? "sent, not seen"}";
                return;
            }
            int Slot(string item) => Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == item, -1);
            int coalSlot = Slot(VeinRules.Coal);
            if (coalSlot >= 0) _session.Actions.Send(new MachineTransferCommand(furnace.Id, (int)MachineSlots.Fuel, true, coalSlot, -1, 1));
            await Wait(0.5);
            int oreSlot = Slot(IronRules.Ore);
            if (oreSlot >= 0) _session.Actions.Send(new MachineTransferCommand(furnace.Id, (int)MachineSlots.Input, true, oreSlot, -1, 4));
            int Bars() => _session.Buildings.Get(furnace.Id)?.Machine?.Output?.Where(s => s.Item == IronRules.Bar).Sum(s => s.Count) ?? 0;
            await WaitFor(() => !InGame || Bars() >= 2, 30);
            int made = Bars();
            int before = inv.Count(IronRules.Bar);
            var outSlot = _session.Buildings.Get(furnace.Id)?.Machine?.Output?.FirstOrDefault(s => s.Item == IronRules.Bar);
            if (outSlot != null) _session.Actions.Send(new MachineTransferCommand(furnace.Id, (int)MachineSlots.Output, false, outSlot.Slot, -1, 0));
            await WaitFor(() => !InGame || inv.Count(IronRules.Bar) > before, 5);
            int taken = inv.Count(IronRules.Bar) - before;
            ok = made == 2 && taken == 2;
            result = $"#{furnace.Id} bars={made} taken={taken} status={_session.Buildings.Get(furnace.Id)?.Machine?.Status}";
        }
        catch (Exception e)
        {
            result = "failed " + e.Message;
        }
        finally
        {
            if (InGame) GD.Print($"[mp] iron-furnace: {result} ok={ok}");
        }
    }

    readonly Dictionary<long, (int Stone, int Ore)> _ironLoads = new();
    readonly Dictionary<long, string> _ironSeen = new();
    GameAuthority _ironHooked;

    /// <summary>
    /// MP sample loop: every mine with a vein as this mirror sees it: "[mp] seen-iron id=… share=N" and, where this
    /// process runs the authority (the host), the loads it produced: "loads=… ore=…". Furnaces with iron bars:
    /// "[mp] seen-iron-furnace id=… bars=…".
    /// </summary>
    void LogSeenIron()
    {
        var all = _session?.Buildings?.All;
        if (all == null) return;
        if (_authority != null && _ironHooked != _authority)
        {
            _ironHooked = _authority;
            _authority.MineProduced += (b, item, count) =>
            {
                var (st, or) = _ironLoads.GetValueOrDefault(b.Id);
                _ironLoads[b.Id] = item == IronRules.Ore || item == VeinRules.Coal ? (st, or + 1) : (st + 1, or);
            };
        }
        foreach (var b in all)
        {
            string line = null;
            var def = BuildingDatabase.Get(b.Def);
            if (def?.Mine?.Veins == true)
            {
                var (kind, share) = _authority != null ? _authority.MineVein(b) : MineRules.Vein(def.Mine, _session.Changes.Seed, b, def);
                line = $"[mp] seen-iron id={b.Id} kind={kind.ToString().ToLowerInvariant()} share={VeinRules.Percent(share)}";
                if (_authority != null && _ironLoads.TryGetValue(b.Id, out var l)) line += $" loads={l.Stone + l.Ore} ore={l.Ore} authority=1";
            }
            else if (b.Def == "building.furnace" && b.Machine?.Output?.Any(s => s.Item == IronRules.Bar && s.Count > 0) == true)
                line = $"[mp] seen-iron-furnace id={b.Id} bars={b.Machine.Output.Where(s => s.Item == IronRules.Bar).Sum(s => s.Count)}";
            if (line == null || (_ironSeen.TryGetValue(b.Id, out var old) && old == line)) continue;
            _ironSeen[b.Id] = line;
            GD.Print(line);
        }
    }
}
