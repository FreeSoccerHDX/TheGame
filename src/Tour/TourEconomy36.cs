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

// 0.36 economy (agent G): tour step "economy36" and MP step "economy36" (tools/mp_test.ps1 group economy36).
// Priority and switched-off saplings in a forester's window, the store upgrade in the town centre's "Lager" page
// (0.39: paid, the material is already there, level 1), the store handling time of a worker, handcraft ingredients taken at the start.
public partial class Main
{
    async Task TourEconomy36(string dir)
    {
        var p = _world?.Player;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.DefaultTeam);
        if (p == null || _authority == null || tc == null)
        {
            GD.Print("[auto] economy36: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(_session.Village.JobsOf(team), JobRules.Parse(k).Value));
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        _hud.Storage.Close();
        VillageWindow.Find(_hud)?.Close();
        var cleanup = new List<long>();
        var spawned = new List<long>();
        try
        {
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 120);
            var fdef = BuildingDatabase.Get(FoodRules.Forester);
            var tf = tc.GetFootprint();
            var open = OpenGround(fdef, tf.CenterX + 12, tf.Z0 - 12, half: 8, noUnits: true);
            _world.TeleportPlayer(open?.X ?? tf.CenterX + 12, open?.Z ?? tf.Z0 - 12);
            await Frames(3);

            // 1) Forester window: priority "Hoch", conifer saplings off.
            (int X, int Z)? cell = null;
            foreach (var (ox, oz) in new[] { (3, 3), (-5, 3), (3, -5), (-5, -5), (7, 0), (-8, 0) })
                if ((cell = FreeCell(fdef, (int)Math.Floor(p.WorldX) + ox, (int)Math.Floor(p.WorldZ) + oz)) != null) break;
            Building forester = null;
            if (cell is { } c)
            {
                menu.Open();
                menu.Select(fdef.Id);
                await Frames(2);
                menu.PlaceAt(c.X, c.Z);
                await Frames(3);
                menu.Close();
                forester = _session.Buildings.All.FirstOrDefault(o => o.Def == fdef.Id && o.X == c.X && o.Z == c.Z);
                if (forester?.Construction != null) _authority.AddBuildWork(forester.Id, 1000);
                if (forester != null) cleanup.Add(forester.Id);
            }
            if (forester == null)
            {
                GD.Print("[auto] economy36: no room for a forester ok=False");
                return;
            }
            await Frames(3);
            p.WalkToAndOpen(forester);
            bool winOpen = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == forester.Id, 10);
            await Wait(0.4);
            var sec = BuildingSettingsSection.Last;
            bool shown = sec != null && sec.Visible && sec.BuildingId == forester.Id;
            sec?.PressPriority(BuildingPriorityRules.High);
            bool toggled = sec?.PressToggle(ForestryRules.SaplingConifer) == true;
            Building F() => _session.Buildings.Get(forester.Id);
            bool applied = await WaitFor(() => F()?.Priority == BuildingPriorityRules.High && !BuildingToggleRules.Enabled(F(), ForestryRules.SaplingConifer), 5);
            await Wait(0.4);
            string toggles = string.Join(" | ", sec?.ToggleTexts ?? Enumerable.Empty<string>());
            await Shot(dir, "economy36_forester");
            GD.Print($"[auto] economy36: forester window {winOpen}, settings shown {shown}, priority {F()?.Priority}, switches '{toggles}' ok={winOpen && shown && toggled && applied && toggles.Contains("gesperrt")}");
            _hud.Storage.Close();

            // 2) Town centre "Lager" page: the store upgrade is paid; 0.39: nothing is "missing", builders can start at once; then level 1.
            _session.Actions.Send(new DebugTroopsCommand("unlock", "tech.storage_pits"));
            await WaitFor(() => _session.Tech.Modifier(team, StoreRules.KeyLevels) >= 1, 5);
            var tdef = BuildingDatabase.Get(tc.Def);
            foreach (var cc in StoreRules.Cost(StoreRules.KindCapacity, StoreRules.CapacityLevel(tc) + 1, tdef)) _authority.VillageDeposit(team, cc.Item, cc.Amount + 5);
            _world.TeleportPlayer(tf.CenterX, tf.Z0 - 2.5);
            await Frames(3);
            p.WalkToAndOpen(tc);
            var vw = await WaitFor(() => VillageWindow.Find(_hud) is { IsOpen: true }, 10) ? VillageWindow.Find(_hud) : null;
            vw?.ShowTab(VillageWindow.TabStock);
            await Wait(0.5);
            int capBefore = _authority.StorageCapacity(team, "item.wood");
            int level0 = StoreRules.CapacityLevel(tc);
            bool started = false;
            bool reserved = false;
            string missing = "";
            if (vw != null && level0 < StoreRules.MaxCapacityLevel && _authority.StoreMaxLevel(team) > level0)
            {
                // 0.52.1: the tooltip shows the cost as icon and amount
                var over = UiScale.ToWindow(vw.StoreUpgrade.CapacityRect.GetCenter());
                GetViewport().PushInput(new InputEventMouseMotion { Position = over, GlobalPosition = over });
                await Wait(0.3);
                GetViewport().PushInput(new InputEventMouseMotion { Position = over + new Vector2(1, 0), GlobalPosition = over + new Vector2(1, 0) });
                bool icons = await WaitFor(() => UiTables.LastRich.Contains("[item=") && TooltipStyler.LastWrapped.Contains("Kosten:"), 4);
                await Wait(0.2);
                await Shot(dir, "economy36_tooltip");
                GD.Print($"[auto] economy36: store tooltip with icons '{TooltipStyler.LastWrapped.Replace('\n', '|')}' ok={icons}");
                GetViewport().PushInput(new InputEventMouseMotion { Position = new Vector2(5, 5), GlobalPosition = new Vector2(5, 5) });
                started = vw.StoreUpgrade.PressCapacity();
                reserved = await WaitFor(() => _session.Buildings.Get(tc.Id) is { Upgrade: not null, UpgradeMissing: null, UpgradeWait: null }, 5);
                await Wait(0.5);
                missing = vw.StoreUpgrade.DetailText.Replace('\n', '|');
                await Shot(dir, "economy36_store");
                _session.Actions.Send(new DebugUpgradeCommand(tc.Id, 1000)); // the carriers' and builders' work at once
            }
            bool leveled = await WaitFor(() => StoreRules.CapacityLevel(_session.Buildings.Get(tc.Id)) > level0, 5);
            int capAfter = _authority.StorageCapacity(team, "item.wood");
            GD.Print($"[auto] economy36: store upgrade started {started}, material on site {reserved} ('{missing}'), level {level0} -> {StoreRules.CapacityLevel(tc)}, wood capacity {capBefore} -> {capAfter} ok={started && reserved && missing.Length > 0 && !missing.Contains("ehlt") && leveled && capAfter > capBefore}");
            vw?.Close();

            // 3) A worker hands in 10 wood at the town centre: it takes the store handling time.
            double handIn = 0;
            int stoneAtStart = -1;
            Unit carrier = null;
            void OnHandling(Unit u, Building s, int n, double t, bool inn)
            {
                if (!inn || handIn > 0 || u.Carry != "item.stone" || n != 10) return; // whoever carries the 10 stones of the pile
                handIn = t;
                carrier = u;
                stoneAtStart = _authority.VillageCount(team, "item.stone");
            }
            var override0 = _authority.DepositOverride; // the workers step leaves its own deposit hook set (no handling time then)
            _authority.DepositOverride = null;
            _authority.StoreHandling += OnHandling;
            // The long tour fills the stockpile past its capacity (stone 699/400): the carrier would wait "Lager voll"
            // with its load. Park the stone above (capacity - 20) and give it back afterwards.
            int parkedStone = Math.Max(0, _authority.VillageCount(team, "item.stone") + 20 - _authority.StorageCapacity(team, "item.stone"));
            if (parkedStone > 0) parkedStone = _session.Village.Take(team, "item.stone", parkedStone);
            try
            {
                long wid = _authority.SpawnWorker(team, tf.CenterX + 2, tf.Z0 - 3);
                if (wid != 0) spawned.Add(wid);
                var w = _authority.Units.Get(wid);
                var pile = _authority.Piles.Drop(tf.CenterX + 4, tf.Z0 - 5, new[] { new ItemStack("item.stone", 10) });
                if (pile != null) _authority.Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
                if (w != null && pile != null) _session.Actions.Send(new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Haul, pile.X, pile.Z, null, pile.Id));
                bool began = await WaitFor(() => handIn > 0, 20);
                double expect = _authority.HandlingSeconds(tc, 10);
                int stoneAfterWait = _authority.VillageCount(team, "item.stone");
                bool waited = began && stoneAfterWait == stoneAtStart; // nothing handed in yet right after the start
                bool inStore = await WaitFor(() => carrier != null && (carrier.CarryCount == 0 || carrier.Carry != "item.stone"), expect + 6); // handed in after the wait
                GD.Print($"[auto] economy36: worker hauls 10 stone in {handIn:0.0} s (expected {expect:0.0} s), not before {waited}, in the store {inStore} ok={began && Math.Abs(handIn - expect) < 0.01 && waited && inStore}");
            }
            finally
            {
                _authority.StoreHandling -= OnHandling;
                _authority.DepositOverride = override0;
                if (parkedStone > 0) _session.Village.Add(team, "item.stone", parkedStone);
                _authority.SetJobPriorities(team, JobRules.OffPriorities);
            }

            // 4) Handcrafting takes the ingredients when the unit starts; cancelling gives them back.
            var planks = RecipeDatabase.Get("recipe.planks");
            if (planks != null && planks.Handcraft)
            {
                _session.Actions.Send(new CancelCraftCommand(-1));
                string item = planks.Inputs[0].Item;
                int before = _session.Inventory.Count(item);
                foreach (var i in planks.Inputs) _session.Actions.Send(new DebugHeroItemsCommand(i.Item, i.Count));
                await WaitFor(() => _session.Inventory.Count(item) >= before + planks.Inputs[0].Count, 5);
                int have0 = _session.Inventory.Count(item);
                _session.Actions.Send(new CraftCommand(planks.Id, 1));
                bool taken = await WaitFor(() => _session.Inventory.Count(item) == have0 - planks.Inputs[0].Count, 3);
                _session.Actions.Send(new CancelCraftCommand(0));
                bool back = await WaitFor(() => _session.Inventory.Count(item) == have0, 3);
                GD.Print($"[auto] economy36: handcraft took the {item} at the start {taken}, back after cancel {back} ok={taken && back}");
            }
        }
        finally
        {
            foreach (long id in spawned) _authority.RemoveUnit(id);
            foreach (long id in cleanup) _session.Actions.Send(new RemoveBuildingCommand(id));
            _authority.SetJobPriorities(team, prios0);
            _hud.Storage.Close();
            VillageWindow.Find(_hud)?.Close();
        }
    }

    /// <summary>MP: forester settings, store upgrade with reserved materials, handcraft ingredients – all through the server.</summary>
    async Task MpEconomy36()
    {
        var p = _world.Player;
        const int team = VillageRules.DefaultTeam;
        try
        {
            var fdef = BuildingDatabase.Get(FoodRules.Forester);
            foreach (var cc in fdef.Cost) _session.Actions.Send(new DebugGrantCommand(cc.Item, cc.Amount + 5));
            await WaitFor(() => !InGame || fdef.Cost.All(cc => _session.Village.Count(team, cc.Item) >= cc.Amount), 5);
            if (!InGame) return;
            var menu = _hud.Build;
            (int X, int Z)? spot = null;
            foreach (var (dx, dz) in new[] { (-8, -6), (6, -8), (-10, 8), (9, 9), (12, -1), (-13, -2) })
                if ((spot = FreeCell(fdef, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz)) != null) break;
            menu.Open();
            menu.Select(fdef.Id);
            await Frames(2);
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == fdef.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var forester = Found();
            if (forester == null)
            {
                GD.Print($"[mp] economy36: forester not placed: {problem} ok=False");
                return;
            }
            _session.Actions.Send(new BuildingSettingsCommand(forester.Id, Priority: BuildingPriorityRules.High));
            _session.Actions.Send(new BuildingSettingsCommand(forester.Id, Toggle: ForestryRules.SaplingConifer, Off: true));
            Building F() => _session.Buildings.Get(forester.Id);
            bool set = await WaitFor(() => !InGame || (F()?.Priority == BuildingPriorityRules.High && !BuildingToggleRules.Enabled(F(), ForestryRules.SaplingConifer)), 8);
            GD.Print($"[mp] economy36: settings forester #{forester.Id} priority {F()?.Priority} disabled {string.Join(",", F()?.Disabled ?? new HashSet<string>())} ok={set}");
            if (!InGame) return;

            // Store upgrade of the own town centre: paid (stock goes down); 0.39: the material is there already (no "Fehlt" on the mirror), then level 1.
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
            if (tc == null)
            {
                GD.Print("[mp] economy36: store no town centre ok=False");
                return;
            }
            _session.Actions.Send(new DebugTroopsCommand("unlock", "tech.storage_pits"));
            await WaitFor(() => !InGame || _session.Tech.Modifier(team, StoreRules.KeyLevels) >= 1, 8);
            int level0 = StoreRules.CapacityLevel(tc);
            var cost = StoreRules.Cost(StoreRules.KindCapacity, level0 + 1, BuildingDatabase.Get(tc.Def));
            // Wait for the grants themselves (the stock may already hold enough: reading stock0 before the grant arrives
            // let the grant hide the reservation, "230 -> 230").
            var granted0 = cost.ToDictionary(cc => cc.Item, cc => _session.Village.Count(team, cc.Item));
            foreach (var cc in cost) _session.Actions.Send(new DebugGrantCommand(cc.Item, cc.Amount));
            string key = cost[cost.Count - 1].Item;
            await WaitFor(() => !InGame || cost.All(cc => _session.Village.Count(team, cc.Item) >= granted0[cc.Item] + cc.Amount), 5);
            int stock0 = _session.Village.Count(team, key);
            var all0 = cost.Select(cc => cc.Item).Distinct().ToDictionary(i => i, i => _session.Village.Count(team, i));
            _session.Actions.Send(new UpgradeBuildingCommand(tc.Id, Kind: StoreRules.KindCapacity));
            Building T() => _session.Buildings.Get(tc.Id);
            bool reserved = await WaitFor(() => !InGame || (T()?.UpgradeKind == StoreRules.KindCapacity && T()?.UpgradeMissing == null), 8);
            // 0.36: read at once (the stock sync comes with the reservation); miners or haulers of earlier steps may refill
            // the stock within seconds, so any cost item that went down counts.
            await WaitFor(() => !InGame || all0.Any(kv => _session.Village.Count(team, kv.Key) < kv.Value), 3);
            var dropped = all0.FirstOrDefault(kv => _session.Village.Count(team, kv.Key) < kv.Value);
            if (dropped.Key != null)
            {
                key = dropped.Key;
                stock0 = dropped.Value;
            }
            int stock1 = _session.Village.Count(team, key);
            string missing = UpgradeSupplyRules.MissingText(T());
            _session.Actions.Send(new DebugUpgradeCommand(tc.Id, 1000));
            bool leveled = await WaitFor(() => !InGame || StoreRules.CapacityLevel(T()) == level0 + 1 && T()?.Upgrade == null, 8);
            GD.Print($"[mp] economy36: store #{tc.Id} paid, material on site {reserved} (Fehlt: '{missing}'; {key} {stock0} -> {stock1}), level {level0} -> {StoreRules.CapacityLevel(T())} ok={reserved && missing.Length == 0 && stock1 < stock0 && leveled}");
            if (!InGame) return;

            // Handcraft: the ingredients leave the inventory when the unit starts and come back on cancel.
            var planks = RecipeDatabase.Get("recipe.planks");
            string item = planks?.Inputs[0].Item;
            int need = planks?.Inputs[0].Count ?? 0;
            if (planks == null)
            {
                GD.Print("[mp] economy36: craft no recipe ok=False");
                return;
            }
            int before = _session.Inventory.Count(item);
            _session.Actions.Send(new DebugHeroItemsCommand(item, need));
            await WaitFor(() => !InGame || _session.Inventory.Count(item) >= before + need, 5);
            int have0 = _session.Inventory.Count(item);
            _session.Actions.Send(new CraftCommand(planks.Id, 1));
            bool taken = await WaitFor(() => !InGame || _session.Inventory.Count(item) == have0 - need, 5);
            _session.Actions.Send(new CancelCraftCommand(0));
            bool back = await WaitFor(() => !InGame || _session.Inventory.Count(item) == have0, 5);
            GD.Print($"[mp] economy36: craft {item} {have0} -> taken {taken} -> back {back} ok={taken && back}");
        }
        catch (Exception e)
        {
            GD.Print($"[mp] economy36: failed {MpWhy(e)}");
        }
    }
}
