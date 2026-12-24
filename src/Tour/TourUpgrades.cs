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

// Automated checks of 0.15 building upgrades, the sawmill, entrances and the new mine / storehouse models
// (rules in src/Game/Upgrades.cs, Sawmill.cs, Entrances.cs; authority in src/Net/GameAuthority.Upgrades.cs):
// single-player tour step "upgrades" and multiplayer step (key "upgrades").
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots, key "upgrades"; list workers,village before it). On open ground: a house; the
    /// storehouse preview on the house's door cell is red ("Versperrt den Eingang"), beside it green, both with the
    /// entrance arrow (screenshots "upgrades_entrance_blocked", "upgrades_entrance"); the storehouse model (roof slopes to
    /// the back, "upgrades_storehouse"); a sawmill whose workers saw logs from the stockpile into planks
    /// ("upgrades_sawmill"); its "Ausbau" in the building window ("upgrades_window"), built by workers to level 2
    /// (pennants and shield on the model, "upgrades_level2"; three workers employed); a mine at rocks with the new hill
    /// model ("upgrades_mine") and its upgrade window ("upgrades_mine_window"). Prints "[auto] upgrades: … ok=…".
    /// </summary>
    async Task TourUpgrades(string dir)
    {
        var p = _world?.Player;
        if (p == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] upgrades: setup ok=False (no player, village or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var houseDef = BuildingDatabase.Get(VillageRules.House);
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        var sawDef = BuildingDatabase.Get(SawmillRules.Sawmill);
        var mineDef = BuildingDatabase.Get(MineRules.Mine);
        int sawn = 0;
        void OnSawn(Building b, int n) => sawn += n;
        _authority.PlanksSawn += OnSawn;
        try
        {
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 120);
            StockAt("item.planks", 40, room: 60); // 0.49: room for the new planks (a full stockpile stayed at 168 -> 168)
            async Task<Building> Place(BuildingDef def, int x, int z)
            {
                var f = Footprint.Of(def, x, z, 0);
                _world.TeleportPlayer(f.X1 + 1.5, f.Z0 - 2.0);
                await Frames(2);
                menu.Open();
                menu.Select(def.Id);
                menu.SetRotation(0); // 0.49: the menu keeps the turn of the last building; after the walls the doors were at the side
                await Frames(2);
                menu.PlaceAt(x, z);
                await Frames(3);
                menu.Close();
                var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == x && o.Z == z);
                if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                return b;
            }
            Vector2 ScreenAt(double x, double z) =>
                rig.Camera.UnprojectPosition(new Vector3((float)(x - _world.OriginX), _world.Generator.Height(x, z), (float)(z - _world.OriginZ)));

            // 1) A house on open ground; the storehouse preview on its door cells is refused, beside them allowed.
            // 0.49: 15 m each way: the storehouse on the door reaches 10 m from the middle, beyond the ground looked at before.
            var open = OpenGround(sawDef, p.WorldX + 14, p.WorldZ + 4, 15, 300, noUnits: true);
            if (open is not { } o)
            {
                GD.Print("[auto] upgrades: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(o.X), oz = (int)Math.Floor(o.Z);
            var house = await Place(houseDef, ox - 6, oz - 6);
            if (house == null)
            {
                GD.Print($"[auto] upgrades: house not placed at {ox - 6},{oz - 6} ok=False");
                return;
            }
            var door = EntranceRules.CellsOf(house, houseDef);
            var hf = house.GetFootprint();
            _world.TeleportPlayer(hf.X0 - 2.5, hf.Z0 - 2.5);
            rig.RotateTo(Mathf.Pi + 0.4f);
            rig.ZoomTo(13f, 52f);
            rig.SnapToTarget();
            await Wait(0.6);
            menu.Open();
            menu.Select(lagerDef.Id);
            menu.SetRotation(0);
            await Frames(2);
            // The storehouse centred one cell in front of the door: its footprint covers the door cells.
            // 0.37: the 4×4 Lager reaches the door cell from the front (its back row on the door cells, not on the house).
            menu.PointerOverride = ScreenAt(door[0].X + 1.0, door[0].Z + 1 - lagerDef.SizeZ * 0.5);
            await Frames(4);
            bool blockedRed = _world.Buildings.GhostVisible && !_world.Buildings.GhostOkShown && _world.Buildings.GhostEntranceShown;
            string blockedText = menu.CheckPlacement(lagerDef, door[0].X - 1, door[0].Z + 1 - lagerDef.SizeZ, 0) ?? "allowed";
            await Shot(dir, "upgrades_entrance_blocked");
            menu.PointerOverride = ScreenAt(hf.X1 + 2.5, hf.CenterZ + 0.5);
            await Frames(4);
            bool freeGreen = _world.Buildings.GhostVisible && _world.Buildings.GhostOkShown && _world.Buildings.GhostEntranceShown;
            await Shot(dir, "upgrades_entrance");
            menu.PointerOverride = null;
            menu.Close();
            bool wallRefused = menu.CheckPlacement(BuildingDatabase.Get("building.palisade"), door[0].X, door[0].Z, 0, true, 0) != null;
            GD.Print($"[auto] upgrades: house #{house.Id} door cells {string.Join(" ", door.Select(c => $"{c.X},{c.Z}"))}, storehouse on the door '{blockedText}' (red preview {blockedRed}), beside it green {freeGreen} with the arrow, wall on the door refused {wallRefused} ok={blockedRed && freeGreen && wallRefused && blockedText.StartsWith("Versperrt den Eingang")}");

            // 2) The storehouse model: the lean-to roof slopes down to the back.
            var lager = await Place(lagerDef, hf.X1 + 3, hf.Z0);
            if (lager != null)
            {
                var lf = lager.GetFootprint();
                _world.TeleportPlayer(lf.X1 + 2.2, lf.Z0 - 2.2);
                rig.RotateTo(Mathf.Pi + 0.6f);
                rig.ZoomTo(9f, 30f);
                rig.SnapToTarget();
                await Wait(0.8);
                await Shot(dir, "upgrades_storehouse");
            }
            GD.Print($"[auto] upgrades: storehouse #{lager?.Id} placed next to the house ok={lager != null}");

            // 3) The sawmill: logs from the stockpile, the sawyers saw planks.
            var sawCell = FoodCell(sawDef, hf.CenterX, hf.Z1 + 5, 12);
            var saw = sawCell is { } sc ? await Place(sawDef, sc.X, sc.Z) : null;
            if (saw == null)
            {
                GD.Print("[auto] upgrades: sawmill not placed ok=False");
                return;
            }
            var sf = saw.GetFootprint();
            var fresh = new List<long>();
            for (int i = 0; i < 5; i++) fresh.Add(_authority.SpawnWorker(team, sf.X0 - 1.5, sf.Z0 + i * 1.2));
            // 0.49: nobody fells trees: with the same priority all free workers went for wood and the finished planks stayed in the
            // sawmill ("Ausgang voll", stockpile 168 -> 168). The stockpile has the logs.
            StockAt("item.wood", 200, room: 40);
            _authority.SetJobPriorities(team, new Dictionary<string, int>
            {
                ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = JobRules.MaxPriority, ["craft"] = JobRules.MaxPriority,
            });
            int planks0 = _authority.VillageCount(team, "item.planks");
            Unit Sawyer() => _authority.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == saw.Id && u.Activity == UnitActivity.Work);
            await WaitUntil(() => saw.Food?.Working == true && Sawyer() != null, 40);
            var node = _world.Buildings.NodeOf(saw.Id);
            _world.TeleportPlayer(sf.X1 + 2.0, sf.Z0 - 2.5);
            rig.RotateTo(Mathf.Pi + 0.5f);
            rig.ZoomTo(10f, 34f);
            rig.SnapToTarget();
            await Wait(1.0);
            bool spinning = SawmillModels.BladeSpinning(node);
            await Shot(dir, "upgrades_sawmill");
            await WaitUntil(() => sawn >= 2 * SawmillRules.PlanksPerUnit && _authority.VillageCount(team, "item.planks") > planks0, 60);
            if (_authority.VillageCount(team, "item.planks") <= planks0) // why nobody brought them
                foreach (var u in _authority.Units.All.Where(u => fresh.Contains(u.Id) || (u.Team == team && u.CarryCount > 0)).Take(12))
                    GD.Print(Inv($"[auto] upgrades: worker #{u.Id} {u.Order} {u.Activity} auto {u.Auto} at {u.X - sf.CenterX:0.0}, {u.Z - sf.CenterZ:0.0} of the sawmill, carries {u.CarryCount} {u.Carry}, delivering {u.Delivering} '{u.WaitReason}'"));
            GD.Print($"[auto] upgrades: sawmill #{saw.Id}: sawyers {_authority.WorkersAt(saw.Id)}, blade turns {spinning}, sawn {sawn} planks, wood in its store {GameAuthority.StoredCount(saw, "item.wood")}, stockpile planks {planks0} -> {_authority.VillageCount(team, "item.planks")} ({SawmillRules.StatusText(saw)}) ok={spinning && sawn >= 2 * SawmillRules.PlanksPerUnit && _authority.VillageCount(team, "item.planks") > planks0}");

            // 4) "Ausbau" in the building window: the workers build it to level 2.
            // 0.37: every cost item in the stock (the long tour may have used up the stone; the reserved upgrade then never
            // gets its materials), and no wood deliveries while the press is measured.
            foreach (var c in UpgradeRules.Cost(sawDef, 2)) // 0.31: by age
                if (_authority.VillageCount(team, c.Item) < c.Amount + 5) _authority.VillageDeposit(team, c.Item, c.Amount + 5 - _authority.VillageCount(team, c.Item));
            _authority.SetJobPriorities(team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0 });
            _world.TeleportPlayer(sf.CenterX, sf.Z0 - 1.5);
            await Frames(2);
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            _hud.Storage.Open(saw.Id);
            await Wait(0.5);
            var section = _hud.Storage.Upgrade;
            string title = section.TitleText, detail = section.DetailText;
            bool canPress = section.Visible && section.UpgradeButton.Visible && !section.UpgradeButton.Disabled;
            await Shot(dir, "upgrades_window");
            int Wood() => _authority.VillageCount(team, "item.wood") + PayRules.OwnCount(saw, "item.wood"); // 0.39: the sawmill's own wood is used first
            int wood0 = Wood();
            section.UpgradeButton.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(3);
            bool started = saw.Upgrade != null;
            int paid = wood0 - Wood();
            await Wait(0.4);
            string running = section.DetailText;
            _hud.Storage.Close();
            CloseWindows49();
            bool scaffold = UpgradeDecor.ScaffoldShown(node);
            // 0.49: the workers' work is looked at. The hero stood at the sawmill and hammered the upgrade up alone when he was quicker
            // ("workers built it False, level 2"); and nobody fells trees now: the stock has the wood, the third place stayed empty.
            CancelAutoBuild();
            p.ClearTarget();
            _world.TeleportPlayer(sf.X1 + 22, sf.Z0 - 6);
            _authority.SetJobPriorities(team, new Dictionary<string, int>
            {
                ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = JobRules.MaxPriority, ["transport"] = JobRules.MaxPriority, ["craft"] = JobRules.MaxPriority,
            });
            bool builders = false;
            await WaitUntil(() =>
            {
                builders |= _authority.Units.All.Any(u => u.Order == UnitOrder.Build && u.Target == saw.Id);
                return UpgradeRules.Level(saw) >= 2;
            }, 60);
            if (UpgradeRules.Level(saw) < 2) // why nobody built it
                foreach (var u in _authority.Units.All.Where(u => u.Team == team).Take(16))
                    GD.Print(Inv($"[auto] upgrades: worker #{u.Id} {u.Order} target {u.Target} {u.Activity} auto {u.Auto} at {u.X - sf.CenterX:0.0}, {u.Z - sf.CenterZ:0.0} of the sawmill, carries {u.CarryCount} {u.Carry} '{u.WaitReason}'; missing {string.Join(" ", (saw.UpgradeMissing ?? new Dictionary<string, int>()).Select(kv => $"{kv.Key}={kv.Value}"))}"));
            GD.Print($"[auto] upgrades: window '{title}' / '{detail.Replace('\n', '|')}', button {canPress}; started {started} (paid {paid} wood), running '{running.Split('\n')[0]}', scaffold {scaffold}, workers built it {builders}, level {UpgradeRules.Level(saw)} ok={title == "Ausbau – Stufe 1 / 3" && canPress && started && paid <= UpgradeRules.Cost(sawDef, 2)[0].Amount && paid >= UpgradeRules.Cost(sawDef, 2)[0].Amount - 4 && scaffold && builders && UpgradeRules.Level(saw) == 2}");
            await WaitUntil(() => _authority.Units.All.Count(u => u.Order == UnitOrder.Work && u.Target == saw.Id) >= UpgradeRules.WorkerSlots(saw, sawDef), 40);
            int employed = _authority.Units.All.Count(u => u.Order == UnitOrder.Work && u.Target == saw.Id);
            await Wait(0.5);
            _world.TeleportPlayer(sf.X1 + 2.5, sf.Z0 - 2.0);
            rig.RotateTo(Mathf.Pi + 0.6f);
            rig.ZoomTo(9f, 30f);
            rig.SnapToTarget();
            await Wait(0.8);
            int marks = UpgradeDecor.MarksShown(node);
            await Shot(dir, "upgrades_level2");
            GD.Print($"[auto] upgrades: level 2 sawmill: marks {marks}, scaffold gone {!UpgradeDecor.ScaffoldShown(node)}, workers {employed}/{UpgradeRules.WorkerSlots(saw, sawDef)}, storage slots {UpgradeRules.StorageSlots(saw, sawDef)} ok={marks == 1 && !UpgradeDecor.ScaffoldShown(node) && employed == sawDef.WorkerSlots + 1 && UpgradeRules.StorageSlots(saw, sawDef) == sawDef.StorageSlots + UpgradeRules.SlotsPerLevel}");
            _authority.SetJobPriorities(team, JobRules.OffPriorities);

            // 5) The mine: a 4×4 hill with the tunnel going in, and its upgrade window.
            // 0.36: at a rock wall (TourMine36.cs).
            Building mine = null;
            if (MineWallSpot(p.WorldX, p.WorldZ, 400, (x, z, r) => MineCheckNoReach(mineDef, x, z, r)) is { } ws)
            {
                var (sx, sz) = MineFront(mineDef, ws.X, ws.Z, ws.Rotation, 3.0);
                _world.TeleportPlayer(sx, sz);
                await Frames(2);
                menu.Open();
                menu.Select(mineDef.Id);
                await Frames(2);
                MenuRotation(ws.Rotation);
                menu.PlaceAt(ws.X, ws.Z);
                await Frames(3);
                menu.Close();
                mine = _session.Buildings.All.FirstOrDefault(o => o.Def == mineDef.Id && o.X == ws.X && o.Z == ws.Z);
                if (mine != null && mine.Construction != null) _authority.AddBuildWork(mine.Id, 1000);
            }
            if (mine == null)
            {
                GD.Print("[auto] upgrades: mine not placed (no spot at a rock wall) ok=False");
                return;
            }
            var (vx, vz) = MineFront(mine, mineDef, 2.0, 3.2);
            _world.TeleportPlayer(vx, vz);
            rig.RotateTo(MineYaw(mine.Rotation) + 0.45f);
            rig.ZoomTo(11f, 26f);
            rig.SnapToTarget();
            await Wait(1.0);
            await Shot(dir, "upgrades_mine");
            foreach (var c in UpgradeRules.Cost(mineDef, 2)) // 0.31: the mine's upgrade takes planks (by age)
                if (_authority.VillageCount(team, c.Item) < c.Amount) _authority.VillageDeposit(team, c.Item, c.Amount - _authority.VillageCount(team, c.Item));
            var w = UpgradeWindow.OpenFor(_hud, _session, mine.Id);
            await Wait(0.4);
            string mineTitle = w.Section.TitleText;
            bool mineButton = w.Section.UpgradeButton.Visible && !w.Section.UpgradeButton.Disabled;
            await Shot(dir, "upgrades_mine_window");
            w.Section.UpgradeButton.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(3);
            bool mineStarted = mine.Upgrade != null;
            _authority.AddUpgradeWorkSupplied(mine, 1000);
            await Frames(3);
            w.Close();
            GD.Print($"[auto] upgrades: mine #{mine.Id} {mineDef.SizeX}×{mineDef.SizeZ}, window '{mineTitle}' button {mineButton}, upgrade started {mineStarted}, level {UpgradeRules.Level(mine)} -> {UpgradeRules.WorkerSlots(mine, mineDef)} miners, marks {UpgradeDecor.MarksShown(_world.Buildings.NodeOf(mine.Id))} ok={mineDef.SizeX == 5 && mineDef.SizeZ == 4 && mineTitle == "Ausbau – Stufe 1 / 3" && mineButton && mineStarted && UpgradeRules.Level(mine) == 2 && UpgradeDecor.MarksShown(_world.Buildings.NodeOf(mine.Id)) == 1}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] upgrades failed: {e}");
            GD.Print($"[auto] upgrades: exception ok=False {e.Message}");
        }
        finally
        {
            _authority.PlanksSawn -= OnSawn;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            menu.PointerOverride = null;
        }
    }

    // ---------------------------------------------------------------- multiplayer

    readonly Dictionary<long, string> _mpUpgradeSeen = new();

    /// <summary>Logs upgraded and upgrading buildings (tools/mp_test.ps1): "[mp] upgrade= / upgrade~ #id def level=N running=B slots=S".</summary>
    void MpWatchUpgrades()
    {
        void OnBuilding(Building b, char mark)
        {
            if (b == null || (b.Tier == 0 && b.Upgrade == null && !_mpUpgradeSeen.ContainsKey(b.Id))) return;
            string line = $"#{b.Id} {b.Def} level={UpgradeRules.Level(b)} running={b.Upgrade != null} slots={UpgradeRules.StorageSlots(b, BuildingDatabase.Get(b.Def))}";
            if (_mpUpgradeSeen.TryGetValue(b.Id, out var last) && last == line) return;
            _mpUpgradeSeen[b.Id] = line;
            GD.Print($"[mp] upgrade{mark} {line}");
        }
        foreach (var b in _session.Buildings.All) OnBuilding(b, '=');
        _session.Buildings.Added += b => OnBuilding(b, '~');
        _session.Buildings.Changed += b => OnBuilding(b, '~');
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk"): wood and stone into the stockpile (debug), a sawmill with the build
    /// menu, UpgradeBuildingCommand (the stockpile pays, the mirror shows the running upgrade), DebugUpgradeCommand
    /// finishes it: level 2 with two more storage slots on the mirror. Prints "[mp] upgrades: … ok=…".
    /// </summary>
    async Task MpUpgrades()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(SawmillRules.Sawmill);
        string result = "no sawmill";
        bool ok = false;
        try
        {
            var cost = UpgradeRules.Cost(def, 2);
            int woodNeed = def.Cost.Where(c => c.Item == "item.wood").Sum(c => c.Amount) + cost.Where(c => c.Item == "item.wood").Sum(c => c.Amount);
            int stoneNeed = def.Cost.Where(c => c.Item == "item.stone").Sum(c => c.Amount) + cost.Where(c => c.Item == "item.stone").Sum(c => c.Amount);
            _session.Actions.Send(new DebugGrantCommand("item.wood", woodNeed + 5));
            _session.Actions.Send(new DebugGrantCommand("item.stone", stoneNeed + 5));
            int planksNeed = cost.Where(c => c.Item == "item.planks").Sum(c => c.Amount); // 0.31: by age (UpgradeRules.Cost)
            if (planksNeed > 0) _session.Actions.Send(new DebugGrantCommand("item.planks", planksNeed + 5));
            await WaitFor(() => !InGame || (store.Count(team, "item.wood") >= woodNeed && store.Count(team, "item.stone") >= stoneNeed && store.Count(team, "item.planks") >= planksNeed), 5);
            if (!InGame) return;
            var menu = _hud.Build;
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            (int X, int Z)? spot = null;
            foreach (var (dx, dz) in new[] { (-8, 6), (6, 8), (-10, -8), (9, -9), (12, 1), (-13, 2) })
            {
                spot = FreeCell(def, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (spot != null) break;
            }
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var saw = Found();
            if (saw == null)
            {
                result = $"sawmill not placed: {problem}";
                return;
            }
            Building Mirror() => _session.Buildings.Get(saw.Id);
            await WaitFor(() => !InGame || Mirror()?.Construction == null, 20);
            int wood0 = store.Count(team, "item.wood"), stone0 = store.Count(team, "item.stone");
            _session.Actions.Send(new UpgradeBuildingCommand(saw.Id));
            bool running = await WaitFor(() => !InGame || Mirror()?.Upgrade != null, 8);
            await WaitFor(() => !InGame || store.Count(team, "item.wood") <= wood0 - cost[0].Amount, 5);
            int paidWood = wood0 - store.Count(team, "item.wood"), paidStone = stone0 - store.Count(team, "item.stone");
            _session.Actions.Send(new DebugUpgradeCommand(saw.Id, 1000));
            bool done = await WaitFor(() => !InGame || (Mirror()?.Tier == 1 && Mirror()?.Upgrade == null), 8);
            if (!InGame) return;
            var m = Mirror();
            int slots = m == null ? 0 : UpgradeRules.StorageSlots(m, def);
            ok = running && done && paidWood == cost.First(c => c.Item == "item.wood").Amount && paidStone == cost.First(c => c.Item == "item.stone").Amount
                 && slots == def.StorageSlots + UpgradeRules.SlotsPerLevel && UpgradeRules.WorkerSlots(m, def) == def.WorkerSlots + 1;
            result = $"sawmill #{saw.Id} running={running} paid={paidWood} wood {paidStone} stone level={UpgradeRules.Level(m)} slots={slots} workers={UpgradeRules.WorkerSlots(m, def)}";
        }
        finally
        {
            if (InGame)
            {
                GD.Print($"[mp] upgrades: {result} ok={ok}");
                await Wait(1.0);
                if (InGame) GD.Print($"[mp] village-final {VillageText(_session.Village)}");
            }
        }
    }
}
