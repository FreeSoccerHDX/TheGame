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

// 0.34 (agent B) buildings and workers: single-player tour step "buildings34" and multiplayer step (group
// "buildings34", tools/mp_test.ps1). Rules in src/Game/HeroWork.cs, Demolish.cs, Sleep.cs; authority in
// src/Net/GameAuthority.Demolish.cs, Sleep.cs, Inside.cs.
public partial class Main
{
    /// <summary>
    /// Tour step "buildings34" (list workers,village before it). On open ground: a mill (window without "Mitarbeiten",
    /// grain put in by hand, "buildings34_mill"); a sawmill whose sawyer works inside, hidden ("buildings34_sawmill");
    /// "Ausbauen" in its window: the bar over it and the hero hammering at once ("buildings34_upgrade", cancelled
    /// again); a worker sent home to sleep in a house (hidden, "Schläft im Haus"); a house torn down over time with
    /// the build menu: bar "Abreißen", the hero hammers, removal and refund at 100 % ("buildings34_demolish", also at
    /// 1280×720); the hero drinking at a well with the drinking gesture ("buildings34_drink"); the town centre window
    /// without the well part. Prints "[auto] buildings34: … ok=…".
    /// </summary>
    async Task TourBuildings34(string dir)
    {
        var p = _world?.Player;
        if (p == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] buildings34: setup ok=False (no player, village or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var millDef = BuildingDatabase.Get(FoodRules.Mill);
        var sawDef = BuildingDatabase.Get(SawmillRules.Sawmill);
        var houseDef = BuildingDatabase.Get(VillageRules.House);
        var wellDef = BuildingDatabase.Get(VillageRules.Well);
        var placed = new List<Building>();
        var spawned = new List<long>();
        bool timed0 = _authority.TimedDemolish;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        if (menu.IsOpen) menu.Close();
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        var bag0 = EmptyPackOfGoods(_session.Inventory); // 0.49: room for the grain and the material the hero brings himself
        try
        {
            _authority.VillageDeposit(team, "item.wood", 300);
            _authority.VillageDeposit(team, "item.stone", 150);
            _authority.VillageDeposit(team, "item.planks", 80);
            async Task<Building> Place(BuildingDef def, int x, int z)
            {
                var f = Footprint.Of(def, x, z, 0);
                _world.TeleportPlayer(f.X1 + 1.5, f.Z0 - 2.0);
                await Frames(2);
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                menu.PlaceAt(x, z);
                await Frames(3);
                menu.Close();
                var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == x && o.Z == z);
                if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                if (b != null) placed.Add(b);
                await WaitFor(() => b == null || _session.Buildings.Get(b.Id)?.Construction == null, 3);
                return b;
            }
            void Look(Footprint f, float zoom = 11f)
            {
                _world.TeleportPlayer(f.X1 + 2.0, f.Z0 - 2.5);
                rig.RotateTo(Mathf.Pi + 0.5f);
                rig.ZoomTo(zoom, 36f);
                rig.SnapToTarget();
            }
            var open = OpenGround(sawDef, p.WorldX + 16, p.WorldZ - 6, 12, 180, noUnits: true);
            if (open is not { } o)
            {
                GD.Print("[auto] buildings34: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(o.X), oz = (int)Math.Floor(o.Z);

            // 1) The mill: no "Mitarbeiten" for the hero, grain goes in by hand (6 grain per bread, 30 s).
            var mill = await Place(millDef, ox - 8, oz - 8);
            if (mill == null)
            {
                GD.Print($"[auto] buildings34: mill not placed at {ox - 8},{oz - 8} ok=False");
                return;
            }
            var mf = mill.GetFootprint();
            _world.TeleportPlayer(mf.CenterX, mf.Z0 - 1.5);
            await Frames(2);
            _session.Inventory.Add(FoodRules.Grain, 6);
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            _hud.Storage.Open(mill.Id);
            await Wait(0.5);
            var wp = _hud.Storage.Workplace;
            bool noButton = !wp.WorkButtonShown;
            string role = wp.RoleText;
            _session.Actions.Send(new HeroWorkCommand(mill.Id));
            await Wait(0.3);
            bool refused = _authority.HeroWorkOf(NetConst.HostNetId) != mill.Id && !p.IsHeroWorking;
            int slot = -1;
            for (int i = 0; i < _session.Inventory.SlotCount && slot < 0; i++)
                if (_session.Inventory[i].Item == FoodRules.Grain) slot = i;
            if (slot >= 0) _session.Actions.Send(new StorageTransferCommand(mill.Id, true, slot, -1, 0));
            bool grainIn = await WaitFor(() => GameAuthority.StoredCount(mill, FoodRules.Grain) >= 6, 3);
            await Wait(0.3);
            await Shot(dir, "buildings34_mill");
            _hud.Storage.Close();
            CloseWindows49();
            GD.Print($"[auto] buildings34: mill window: no Mitarbeiten button {noButton}, role '{role.Replace('\n', '|')}', hero work refused {refused}, grain in by hand {grainIn} ({GameAuthority.StoredCount(mill, FoodRules.Grain)}), {FoodRules.GrainPerBread} grain/bread in {FoodRules.MillSeconds:0} s ok={noButton && refused && grainIn && FoodRules.GrainPerBread == 6 && FoodRules.MillSeconds == 30}");

            // 2) The sawmill: the sawyer works inside, hidden; he comes out with the planks.
            var saw = await Place(sawDef, ox + 2, oz - 8);
            if (saw == null)
            {
                GD.Print("[auto] buildings34: sawmill not placed ok=False");
                return;
            }
            var sf = saw.GetFootprint();
            _authority.InsertInto(saw, SawmillRules.Wood, 3);
            long sawyerId = _authority.SpawnWorker(team, sf.X0 - 1.5, sf.Z0 - 1.0);
            spawned.Add(sawyerId);
            _session.Actions.Send(new UnitOrderCommand(new List<long> { sawyerId }, UnitOrder.Build, sf.CenterX, sf.CenterZ, null, saw.Id));
            bool inside = await WaitFor(() => _authority.Units.Get(sawyerId)?.Activity == UnitActivity.Inside, 20);
            await Frames(4);
            bool hidden = inside && _world.Units?.RenderCenter(sawyerId) == null;
            Look(sf);
            await Wait(0.8);
            bool spinning = SawmillModels.BladeSpinning(_world.Buildings.NodeOf(saw.Id));
            await Shot(dir, "buildings34_sawmill");
            GD.Print($"[auto] buildings34: sawmill #{saw.Id}: sawyer inside {inside}, hidden {hidden}, blade turns {spinning} ok={inside && hidden}");

            // 3) "Ausbauen": the bar over the building and the hero starts hammering at once.
            _world.TeleportPlayer(sf.CenterX, sf.Z0 - 1.5);
            await Frames(2);
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            _hud.Storage.Open(saw.Id);
            await Wait(0.4);
            var section = _hud.Storage.Upgrade;
            bool canPress = section.Visible && section.UpgradeButton.Visible && !section.UpgradeButton.Disabled;
            if (canPress) section.UpgradeButton.EmitSignal(BaseButton.SignalName.Pressed);
            _hud.Storage.Close();
            CloseWindows49();
            bool started = await WaitFor(() => saw.Upgrade != null, 3);
            // 0.46: every job is off here, so he brings the material himself (it used to depend on what earlier steps left in his backpack).
            foreach (var kv in (saw.UpgradeMissing ?? new Dictionary<string, int>()).ToList()) _authority.InventoryOf(NetConst.HostNetId)?.Add(kv.Key, kv.Value);
            bool hammering = await WaitFor(() => p.IsBuilding && p.BuildSiteId == saw.Id, 8);
            int strikes0 = p.BuildStrikeCount;
            await WaitFor(() => p.BuildStrikeCount > strikes0 + 1, 6);
            await WaitFor(() => (_world.Buildings.SiteBarValue(saw.Id) ?? 0f) > 0f, 10);
            string upBar = _world.Buildings.SiteBarText(saw.Id) ?? "";
            float upValue = _world.Buildings.SiteBarValue(saw.Id) ?? -1f;
            Look(sf);
            await Wait(0.5);
            await Shot(dir, "buildings34_upgrade");
            GD.Print($"[auto] buildings34: upgrade: button {canPress}, started {started}, hero hammers at once {hammering} (strikes {p.BuildStrikeCount - strikes0}), bar '{upBar}' {upValue:0.00} ok={canPress && started && hammering && upBar.Contains("Ausbau") && upValue > 0f}");
            _session.Actions.Send(new UpgradeBuildingCommand(saw.Id, Cancel: true));
            CancelAutoBuild();
            await WaitFor(() => saw.Upgrade == null && !p.IsBuilding, 4);

            // 4) Sleeping: a worker sent home goes into a house and is hidden ("Schläft im Haus").
            var house = await Place(houseDef, ox - 8, oz + 2);
            if (house == null)
            {
                GD.Print("[auto] buildings34: house not placed ok=False");
                return;
            }
            var hf = house.GetFootprint();
            long sleeperId = _authority.SpawnWorker(team, hf.X1 + 2.0, hf.Z0 - 1.0);
            spawned.Add(sleeperId);
            var sleeper = _authority.Units.Get(sleeperId);
            bool sent = _authority.GoHome(sleeper);
            bool asleep = await WaitFor(() => sleeper.Home == house.Id && sleeper.Activity == UnitActivity.Inside, 15);
            await Frames(4);
            bool sleeperHidden = _world.Units?.RenderCenter(sleeperId) == null;
            string sleepText = UnitRules.JobText(_session.Units.Get(sleeperId) ?? sleeper);
            _session.Actions.Send(new UnitOrderCommand(new List<long> { sleeperId }, UnitOrder.Move, hf.X1 + 3, hf.Z0 - 2));
            bool woke = await WaitFor(() => sleeper.Home == 0 && sleeper.Activity != UnitActivity.Inside, 3);
            GD.Print($"[auto] buildings34: sleep: sent home {sent}, asleep in the house {asleep}, hidden {sleeperHidden}, text '{sleepText}', an order wakes him {woke} ok={sent && asleep && sleeperHidden && sleepText == SleepRules.TextAsleep && woke}");

            // 5) Tear-down over time: the build menu starts it, the bar shows "Abreißen", the hero hammers, refund at 100 %.
            _authority.TimedDemolish = true;
            Look(hf); // camera first: teleporting later would end the hero's hammering
            await Wait(0.4);
            int wood0 = _session.Inventory.Count("item.wood");
            bool asked = menu.RemoveBuilding(house);
            bool running = await WaitFor(() => _session.Buildings.Get(house.Id)?.Demolish != null, 3);
            bool stands = _session.Buildings.Get(house.Id) != null;
            bool heroTears = await WaitFor(() => p.IsBuilding && p.BuildSiteId == house.Id, 8);
            await WaitFor(() => (_world.Buildings.SiteBarValue(house.Id) ?? 0f) > 0.15f, 20);
            string bar = _world.Buildings.SiteBarText(house.Id) ?? "";
            float barValue = _world.Buildings.SiteBarValue(house.Id) ?? -1f;
            int woodMid = _session.Inventory.Count("item.wood");
            await Shot(dir, "buildings34_demolish");
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            await Shot(dir, "buildings34_demolish_720p");
            window.Size = oldSize;
            await Wait(0.3);
            bool gone = await WaitFor(() => _session.Buildings.Get(house.Id) == null, 90);
            await Frames(3);
            int wood1 = _session.Inventory.Count("item.wood");
            bool barGone = await WaitFor(() => _world.Buildings.SiteBarValue(house.Id) == null, 2); // the bars refresh every 0.1 s (3 frames can be shorter)
            GD.Print($"[auto] buildings34: tear-down: asked {asked}, running {running}, still stands {stands}, hero hammers {heroTears}, bar '{bar}' {barValue:0.00}, wood {wood0} -> {woodMid} (none before 100 %) -> {wood1}, gone {gone}, bar gone {barGone} ({DemolishRules.Seconds(houseDef):0} s work) ok={asked && running && stands && heroTears && bar.StartsWith(DemolishRules.TextBar) && barValue > 0f && woodMid == wood0 && gone && wood1 > wood0 && barGone}");
            _authority.TimedDemolish = timed0;
            placed.Remove(house);

            // 6) The well: the hero drinks with the drinking gesture (no tool swing).
            var wellCell = FoodCell(wellDef, ox + 6, oz + 8, 10); // away from the other buildings: free view
            var well = wellCell is { } wc ? await Place(wellDef, wc.X, wc.Z) : null;
            bool gesture = false;
            string tool = "";
            if (well != null)
            {
                var wf = well.GetFootprint();
                _world.TeleportPlayer(wf.CenterX + 1.5, wf.Z0 - 1.0);
                await Frames(3);
                _session.Actions.Send(new DebugVitalsCommand(_session.Vitals.Food, 20f));
                await WaitFor(() => _session.Vitals.Water < 30f, 3);
                _session.Actions.Send(new TownDrinkCommand(well.Id));
                await WaitFor(() => p.WellDrinkId == well.Id, 5);
                await Wait(0.9);
                tool = p.ShownTool ?? "";
                gesture = p.WellDrinkId == well.Id && p.IsWorking && tool == CharacterModel.DrinkTool;
                rig.RotateTo(Mathf.Pi - 0.5f);
                rig.ZoomTo(6f, 24f);
                rig.SnapToTarget();
                await Wait(0.4);
                await Shot(dir, "buildings34_drink");
                await WaitFor(() => p.WellDrinkId == 0, 15);
            }
            GD.Print($"[auto] buildings34: well #{well?.Id}: drinking gesture {gesture} (tool '{tool}') ok={well != null && gesture}");

            // 7) The town centre window: no well part any more.
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team);
            bool noDrink = false;
            if (tc != null)
            {
                var tcf = tc.GetFootprint();
                _world.TeleportPlayer(tcf.CenterX, tcf.Z0 + tcf.D + 1.2);
                await Frames(2);
                UseBuildingNow(tc);
                await Wait(0.5);
                var w = VillageWindow.Find(_hud);
                noDrink = w != null && w.IsOpen && !w.DrinkShown;
                await Shot(dir, "buildings34_towncentre");
                w?.Close();
            }
            GD.Print($"[auto] buildings34: town centre window without the well part {noDrink} ok={noDrink}");
        }
        finally
        {
            _authority.TimedDemolish = timed0;
            CancelAutoBuild();
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            CloseWindows49();
            foreach (var id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed)
                if (_session.Buildings.Get(b.Id) != null) menu.RemoveBuilding(b);
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _session.Inventory.LoadData(bag0);
            await Frames(3);
        }
    }

    /// <summary>
    /// MP step "buildings34" (role a, tools/mp_test.ps1 group "buildings34"): a chest of the client is torn down over
    /// time (RemoveBuildingCommand with Timed): the client sees Building.Demolish arrive (0 %), the hero hammers it
    /// (HeroBuildCommand per strike), the chest goes at 100 % and its planks come back into the inventory. Prints
    /// "[mp] buildings34: … ok=…".
    /// </summary>
    async Task MpBuildings34()
    {
        try
        {
            var chestDef = BuildingDatabase.Get("building.chest");
            foreach (var c in chestDef.Cost)
                if (_session.Inventory.Count(c.Item) < c.Amount) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount - _session.Inventory.Count(c.Item)));
            await WaitFor(() => !InGame || chestDef.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount), 8);
            if (!InGame) return;
            var chest = await MpPlace(chestDef);
            if (chest == null)
            {
                GD.Print("[mp] buildings34: chest not placed ok=False");
                return;
            }
            int planks0 = _session.Inventory.Count("item.planks");
            _session.Actions.Send(new RemoveBuildingCommand(chest.Id, Timed: true));
            bool running = await WaitFor(() => !InGame || _session.Buildings.Get(chest.Id)?.Demolish != null, 6);
            bool stands = _session.Buildings.Get(chest.Id) != null;
            int planksMid = _session.Inventory.Count("item.planks");
            QueueHammer(chest.Id); // the hero hammers like after "Abreißen" in the build menu
            bool hammered = await WaitFor(() => !InGame || _world.Player.BuildStrikeCount > 0 && _world.Player.BuildSiteId == chest.Id || _session.Buildings.Get(chest.Id) == null, 10);
            bool gone = await WaitFor(() => !InGame || _session.Buildings.Get(chest.Id) == null, 20);
            if (!InGame) return;
            bool refund = await WaitFor(() => !InGame || _session.Inventory.Count("item.planks") >= planks0 + 6, 5);
            CancelAutoBuild();
            GD.Print($"[mp] buildings34: chest #{chest.Id} tear-down running {running} (still stands {stands}, planks {planks0} -> {planksMid} before 100 %), hero hammered {hammered}, gone {gone}, planks back {refund} ({_session.Inventory.Count("item.planks")}) ok={running && stands && planksMid == planks0 && hammered && gone && refund}");
        }
        catch (Exception e)
        {
            GD.Print($"[mp] buildings34: failed {e.Message} ok=False");
        }
    }
}
