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

// 0.40 economy (agent E): tour step "economy40" and the multiplayer group "economy40" (tools/mp_test.ps1): goods of a
// tear-down, fuels of the steam engine, "Fokus" of a mine, the town centre's tab "Ausbauten".
public partial class Main
{
    /// <summary>Scrolls a button into view and clicks it; false = it is not visible or disabled.</summary>
    async Task<bool> PressSeen40(Button b)
    {
        if (b == null || !b.IsVisibleInTree()) return false;
        for (Node n = b; n != null; n = n.GetParent())
            if (n is ScrollContainer sc) sc.EnsureControlVisible(b);
        await Frames(2);
        if (b.Disabled || !UiDialogs.InView(b)) return false;
        Click(b.GetGlobalRect().GetCenter());
        await Wait(0.35);
        return true;
    }

    /// <summary>
    /// Tour step "economy40" (list workers,village before it). Screenshots economy40_*. Prints "[auto] economy40: … ok=…".
    /// </summary>
    async Task TourEconomy40(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Buildings;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        const int team = VillageRules.DefaultTeam;
        var tc = store?.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || inv == null || _session.Village == null || tc == null)
        {
            GD.Print("[auto] economy40: setup ok=False");
            return;
        }
        var placed = new List<Building>();
        var spawned = new List<long>();
        var window = GetWindow();
        var size0 = window.Size;
        int scale0 = GameSettings.Current.UiScale;
        string tab0 = GameSettings.Current.TownCentreTab;
        bool timed0 = _authority.TimedDemolish, plan0 = _session.Tech.Of(team)?.Has(CollectiveRules.Tech) == true;
        var events = EventPanel.Find(_hud); // an event card of an earlier step may cover a window
        bool events0 = events?.Visible ?? false;
        if (events != null) events.Visible = false;
        string goods = "";
        void OnGoods(long id, string who) => goods += $" #{id}:{who}";
        _authority.DemolishGoods += OnGoods;
        try
        {
            _hud.Storage.Close();
            _hud.Build.Close();
            _world.Units?.Select(null);
            CancelAutoBuild();
            _authority.ClearEnemies();
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            Building Put(string def, int x, int z, Action<Building> set = null)
            {
                var b = new Building { Def = def, X = x, Z = z, Owner = "tour", Team = team };
                if (BuildingDatabase.Get(def).StorageSlots > 0) b.Storage = new List<SlotData>();
                set?.Invoke(b);
                b = store.Add(b);
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                placed.Add(b);
                return b;
            }
            int Stock(string item) => _session.Village.Count(team, item);
            void Need(string item, int want)
            {
                if (Stock(item) < want) _authority.Village.Add(team, item, want - Stock(item));
            }
            void Room(string item, int free) // the store takes this many more
            {
                int cap = _authority.StorageCapacity(team, item);
                if (Stock(item) > cap - free) _session.Village.Take(team, item, Stock(item) - Math.Max(0, cap - free));
            }
            var houseDef = BuildingDatabase.Get(VillageRules.House);
            foreach (var c in houseDef.Cost) _authority.VillageDeposit(team, c.Item, c.Amount); // OpenGround also checks the price
            if (OpenGround(houseDef, p.WorldX + 30, p.WorldZ + 30, half: 16, maxR: 320, noUnits: true) is not { } s)
            {
                GD.Print("[auto] economy40: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(s.X), oz = (int)Math.Floor(s.Z);
            void Look(double x, double z, float zoom, float pitch)
            {
                _world.TeleportPlayer(x, z);
                _world.Rig.RotateTo(0f);
                _world.Rig.ZoomTo(zoom, pitch);
                _world.Rig.SnapToTarget();
            }

            // 1) The player orders a tear-down and walks away, two workers do it: they carry the goods to the store.
            _authority.TimedDemolish = true;
            const string Wood = "item.wood";
            int refund = houseDef.Cost.First(c => c.Item == Wood).Amount;
            Put(VillageRules.Storehouse, ox + 8, oz - 4);
            Room(Wood, refund * 3 + 20);
            var h1 = Put(VillageRules.House, ox - 8, oz - 4);
            var f1 = h1.GetFootprint();
            Look(f1.CenterX, f1.Z1 + 1.2, 24f, 50f);
            await Wait(0.5);
            _session.Actions.Send(new RemoveBuildingCommand(h1.Id));
            bool started = await WaitFor(() => store.Get(h1.Id)?.Demolish != null, 5);
            CancelAutoBuild();
            _world.TeleportPlayer(f1.CenterX + 9, f1.Z1 + 8);
            for (int i = 0; i < 2; i++) spawned.Add(_authority.SpawnWorker(team, f1.CenterX - 2 + i * 2, f1.Z1 + 2));
            int pack0 = inv.Count(Wood), wood0 = Stock(Wood);
            _session.Actions.Send(new UnitOrderCommand(spawned.ToList(), UnitOrder.Build, 0, 0, null, h1.Id));
            bool gone = await WaitFor(() => store.Get(h1.Id) == null, 90);
            await Wait(0.6);
            int pack1 = inv.Count(Wood);
            await Shot(dir, "economy40_goods");
            bool home = await WaitFor(() => Stock(Wood) >= wood0 + refund, 120);
            GD.Print($"[auto] economy40: house torn down by workers {started && gone}:{goods}; backpack wood {pack0} -> {pack1}, store {wood0} -> {Stock(Wood)} (+{refund} {home}) ok={started && gone && pack1 == pack0 && home && goods.EndsWith("workers")}");
            foreach (long id in spawned) _authority.RemoveUnit(id);
            spawned.Clear();

            // 2) The hero alone: his backpack.
            var h2 = Put(VillageRules.House, ox - 8, oz - 4);
            Look(f1.CenterX, f1.Z1 + 1.2, 24f, 50f);
            await Wait(0.5);
            for (int i = 0; i < 6 && inv.Count(Wood) > 40; i++) inv.Remove(Wood, 40);
            pack0 = inv.Count(Wood);
            _hud.Build.RemoveBuilding(h2);
            bool gone2 = await WaitFor(() => store.Get(h2.Id) == null, 90);
            await Wait(0.4);
            GD.Print($"[auto] economy40: the hero tears a house down {gone2}:{goods}; backpack wood {pack0} -> {inv.Count(Wood)} ok={gone2 && goods.EndsWith("hero") && inv.Count(Wood) == pack0 + refund}");
            inv.Remove(Wood, refund);
            _authority.TimedDemolish = timed0;

            // 3) The steam engine has the Schmelze's fuel part: order, off, reserve by clicks in every layout.
            foreach (var item in SmeltRules.Fuels) Need(item, 60);
            var engine = Put(PowerRules.SteamEngine, ox - 10, oz - 5);
            await LookAtFront38(engine, 16f, 35f);
            var click = await Click38(engine);
            if (_hud.Storage.BuildingId != engine.Id) UseBuildingNow(engine);
            await Wait(0.5);
            bool fuelOk = _hud.Storage.BuildingId == engine.Id && FuelSection.Last is { FuelsShown: true } sec0 && sec0.BuildingId == engine.Id;
            string fuelLog = "";
            Building E() => store.Get(engine.Id);
            foreach (var l in fuelOk ? Layouts38 : Array.Empty<(Vector2I Size, int Scale, string Name)>())
            {
                await SetLayout38(l);
                var sec = FuelSection.Last;
                bool pressed = await PressSeen40(sec.ButtonsOf(SmeltRules.Wood).Up) && await PressSeen40(sec.ButtonsOf(SmeltRules.Coal).Toggle) && await PressSeen40(sec.MoreButton);
                bool set = Fuels39(E()) == "coal,wood,charcoal,sticks" && !BuildingToggleRules.Enabled(E(), SmeltRules.Coal) && SmeltRules.ReserveOf(E()) == SmeltRules.ReserveStep;
                await Shot(dir, $"economy40_engine_{l.Name}");
                fuelLog += $" {l.Name} {pressed}/{set}";
                fuelOk &= pressed && set;
                _session.Actions.Send(new BuildingSettingsCommand(engine.Id, Fuel: SmeltRules.Wood, FuelMove: 1));
                _session.Actions.Send(new BuildingSettingsCommand(engine.Id, Toggle: SmeltRules.Coal, Off: false));
                _session.Actions.Send(new BuildingSettingsCommand(engine.Id, WoodReserve: 0));
                await Wait(0.3);
            }
            await SetLayout38((size0, scale0, ""));
            _hud.Storage.Close();
            _hud.Inventory.Close();
            GD.Print($"[auto] economy40: steam engine window (picked {click.Picked}), order, off and reserve by clicks:{fuelLog} ok={fuelOk}");

            // … and it burns the first allowed fuel (a second worker carries it to the stoker).
            _session.Actions.Send(new BuildingSettingsCommand(engine.Id, Toggle: SmeltRules.Coal, Off: true));
            var prio = JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key is "wood" or "transport" or "craft" ? JobRules.MaxPriority : kv.Value);
            _authority.SetJobPriorities(team, prio);
            var ef = engine.GetFootprint();
            spawned.Add(_authority.SpawnWorker(team, ef.CenterX, ef.Z0 - 2));
            spawned.Add(_authority.SpawnWorker(team, ef.CenterX + 2, ef.Z0 - 3));
            bool burns = await WaitFor(() => E()?.BurnItem != null && E().BurnLeft > 0, 150);
            GD.Print($"[auto] economy40: steam engine burns {E()?.BurnItem ?? "-"} (coal off) ok={burns && E().BurnItem == SmeltRules.Charcoal}");
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            foreach (long id in spawned) _authority.RemoveUnit(id);
            spawned.Clear();

            // 4) "Fokus" of a mine with 12 % iron: the shares before buying, started by a click, done: twice the ore.
            foreach (var item in new[] { Wood, "item.stone", "item.planks", IronRules.Bar }) Need(item, 150);
            store.Remove(engine.Id);
            _authority.Sink?.Broadcast(new BuildingRemovedEvent(engine.Id, 0));
            var mine = Put(MineRules.Mine, ox - 10, oz - 5, b => (b.Ore, b.OreShare) = (VeinKind.Iron, 0.12));
            await LookAtFront38(mine, 16f, 35f);
            await Click38(mine);
            if (_hud.Storage.BuildingId != mine.Id) UseBuildingNow(mine);
            await Wait(0.5);
            var focus = FocusSection.Last;
            Building M() => store.Get(mine.Id);
            bool shown = focus != null && focus.BuildingId == mine.Id && focus.ShareText == "Eisen 12 % → 24 %";
            foreach (var l in Layouts38)
            {
                await SetLayout38(l);
                for (Node n = focus?.StartButton; n != null; n = n.GetParent())
                    if (n is ScrollContainer sc) sc.EnsureControlVisible(focus.StartButton);
                await Wait(0.3);
                shown &= focus != null && UiDialogs.InView(focus.StartButton);
                await Shot(dir, $"economy40_focus_{l.Name}");
            }
            await SetLayout38((size0, scale0, ""));
            bool pressedFocus = await PressSeen40(focus?.StartButton);
            bool runs = await WaitFor(() => M()?.UpgradeKind == FocusRules.Kind, 4);
            await Wait(0.5);
            string running = focus?.DetailText ?? "";
            await Shot(dir, "economy40_focus_running");
            CancelAutoBuild();
            _authority.AddUpgradeWorkSupplied(M(), 999);
            await Wait(0.8);
            bool doubled = M()?.FocusLevel == 1 && Math.Abs(_authority.MineVeinShare(M()) - 0.24) < 1e-6 && focus?.ShareText == "Eisen 24 % → 48 %";
            GD.Print($"[auto] economy40: mine focus shown {shown}, click {pressedFocus} starts it {runs} ('{running}'), then '{focus?.ShareText}' {doubled} ok={shown && pressedFocus && runs && doubled}");
            _hud.Storage.Close();
            _hud.Inventory.Close();

            // 5) "Ausbauten": locked, then the table; mills by "Max" and "+", start, the line, cancel; workers build the rest.
            string mill = FoodRules.Mill;
            for (int i = 0; i < 4; i++) Put(mill, ox - 10 + i % 2 * 9, oz + 3 + i / 2 * 8);
            await SetPerkForTest(CollectiveRules.Tech, false);
            var tf = tc.GetFootprint();
            Look(tf.CenterX, tf.Z1 + 1.2, 18f, 50f);
            await Wait(0.5);
            UseBuildingNow(tc);
            await Frames(4);
            var w = VillageWindow.Find(_hud);
            Click(w.TabRect(VillageWindow.TabUpgrades).GetCenter());
            await Wait(0.4);
            var page = w.Upgrades;
            bool locked = w.Tab == VillageWindow.TabUpgrades && page.Locked && page.LockedText.Contains("Bauplanung");
            await Shot(dir, "economy40_tab_locked");
            await SetPerkForTest(CollectiveRules.Tech, true);
            foreach (var item in new[] { Wood, "item.stone", "item.planks", IronRules.Bar }) Need(item, 160);
            await Wait(1.2);
            bool open = !page.Locked && page.RowOf(mill, null, 0) is { Max: > 0 };
            string tabLog = "";
            foreach (var l in Layouts38)
            {
                await SetLayout38(l);
                await Wait(1.1);
                if (page.RowOf(mill, null, 0) is not { } row)
                {
                    open = false;
                    break;
                }
                bool ok = await PressSeen40(row.MaxButton);
                int max = page.RowOf(mill, null, 0)?.Count ?? 0;
                ok &= await PressSeen40(row.Less);
                int less = page.RowOf(mill, null, 0)?.Count ?? 0;
                ok &= max == row.Max && less == max - 1 && UiDialogs.InView(page.StartButton);
                await Shot(dir, $"economy40_tab_{l.Name}");
                tabLog += $" {l.Name} max {max}, less {less}, '{page.SumText}' {ok}";
                open &= ok;
                while (page.RowOf(mill, null, 0) is { Count: > 0 } r && await PressSeen40(r.Less)) { }
            }
            await SetLayout38((size0, scale0, ""));
            GD.Print($"[auto] economy40: tab Ausbauten locked without research {locked}; table:{tabLog} ok={locked && open}");

            // A big village: 140 more buildings of many kinds; the table stays short (grouped), scrolls and refreshes fast.
            var crowd = new List<Building>();
            var kinds = BuildingDatabase.All.Where(d => UpgradeRules.CanUpgrade(d) && d.Id != mill && d.Id != VillageRules.TownCenter).Take(14).ToList();
            for (int i = 0; i < 140; i++) crowd.Add(store.Add(new Building { Def = kinds[i % kinds.Count].Id, X = ox + 400 + i % 14 * 12, Z = oz + 400 + i / 14 * 12, Owner = "tour", Team = team }));
            placed.AddRange(crowd);
            page.Show(_session, team); // makes the rows
            var clock = System.Diagnostics.Stopwatch.StartNew();
            page.Show(_session, team);
            double ms = clock.Elapsed.TotalMilliseconds;
            string lastSeen = "";
            bool reach = kinds.Count > 0;
            foreach (var l in new[] { Layouts38[0], Layouts38[2] })
            {
                await SetLayout38(l);
                await Wait(1.1);
                bool ok = false;
                if (page.RowOf(kinds[^1].Id, null, 0) is { } lastRow)
                {
                    page.ScrollTo(lastRow.Box);
                    await Frames(2);
                    ok = UiDialogs.InView(lastRow.More) && UiDialogs.InView(page.StartButton);
                }
                await Shot(dir, $"economy40_many_{l.Name}");
                lastSeen += $" {l.Name} {ok}";
                reach &= ok;
            }
            await SetLayout38((size0, scale0, ""));
            GD.Print(Invariant($"[auto] economy40: {store.All.Count} buildings, {page.RowCount} rows, refresh {ms:0.0} ms, last row reachable:{lastSeen} ok={reach && store.All.Count > 140}"));
            foreach (var b in crowd) store.Remove(b.Id);
            await Wait(1.2);

            int planks0 = Stock("item.planks"), packPlanks = inv.Count("item.planks");
            // Two more than the village builds at once (it may have many free workers in the full tour), so some must wait.
            var crew = _session.Units.All.Where(u => u.Team == team && !MilitaryRules.IsSoldier(u)).ToList();
            int order = CollectiveRules.Parallel(crew.Count, crew.Count) + 2;
            var extra = new List<Building>();
            for (int i = 4; i < order; i++) extra.Add(Put(mill, ox + 400 + i % 4 * 12, oz + 400 + i / 4 * 12));
            await Wait(1.2);
            for (int i = 0; i < order; i++) await PressSeen40(page.RowOf(mill, null, 0)?.More);
            bool go = await PressSeen40(page.StartButton);
            await Wait(1.2);
            List<Building> Under() => store.All.Where(b => b.Def == mill && b.Upgrade != null).ToList();
            int ordered = Under().Count, waiting = Under().Count(CollectiveRules.Queued);
            int price = UpgradeLines.Cost(BuildingDatabase.Get(mill), null, 0).First(c => c.Item == "item.planks").Amount;
            bool paid = Stock("item.planks") == planks0 - order * price && inv.Count("item.planks") == packPlanks;
            string line = page.RunningText;
            await Shot(dir, "economy40_tab_running");
            bool cancel = await PressSeen40(page.CancelQueuedButton);
            bool back = await WaitFor(() => Under().Count(CollectiveRules.Queued) == 0, 4);
            GD.Print($"[auto] economy40: {ordered} mills ordered, {waiting} wait ('{line}'), paid by the store only {paid} ({planks0} -> {planks0 - order * price}); waiting ones cancelled {cancel} {back} "
                + $"ok={go && ordered == order && waiting >= 1 && paid && cancel && back}");

            // Workers bring the material and build all of a new order.
            w.Close();
            _hud.Inventory.Close();
            foreach (var b in Under()) _session.Actions.Send(new UpgradeBuildingCommand(b.Id, Cancel: true));
            await WaitFor(() => Under().Count == 0, 4);
            foreach (var b in extra)
            {
                store.Remove(b.Id);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
            foreach (var item in new[] { Wood, "item.stone", "item.planks" }) Need(item, 60);
            for (int i = 0; i < 2; i++) spawned.Add(_authority.SpawnWorker(team, ox - 2 + i, oz + 1));
            _session.Actions.Send(new CollectiveUpgradeCommand(new List<UpgradeOrder> { new(mill, null, 0, 3) }));
            _authority.SetJobPriorities(team, JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key is "build" or "transport" ? JobRules.MaxPriority : 0));
            int finished = 0;
            void Done(Building b, int level) { if (b.Def == mill) finished++; }
            _authority.UpgradeFinished += Done;
            Look(ox, oz + 1, 34f, 58f);
            await Wait(12);
            await Shot(dir, "economy40_building");
            bool all = await WaitFor(() => finished >= 3, 420);
            _authority.UpgradeFinished -= Done;
            GD.Print($"[auto] economy40: workers finished {finished} of 3 upgrades one after the other ok={all}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] economy40 failed: {e}");
            GD.Print("[auto] economy40: exception ok=False");
        }
        finally
        {
            _authority.DemolishGoods -= OnGoods;
            _authority.TimedDemolish = timed0;
            p.AimOverride = null;
            await SetLayout38((size0, scale0, ""));
            VillageWindow.Find(_hud)?.Close();
            _hud.Storage.Close();
            _hud.Inventory.Close();
            CancelAutoBuild();
            GameSettings.Current.TownCentreTab = tab0;
            GameSettings.Current.Save();
            if (events != null) events.Visible = events0;
            foreach (long id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed.Distinct())
                if (store.Get(b.Id) != null)
                {
                    store.Remove(b.Id);
                    _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
                }
            foreach (var b in store.All.Where(b => b.UpgradeQueue != 0).ToList()) _session.Actions.Send(new UpgradeBuildingCommand(b.Id, Cancel: true));
            await SetPerkForTest(CollectiveRules.Tech, plan0);
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            await Frames(3);
        }
    }

    readonly Dictionary<long, string> _mpEconomySeen = new();

    /// <summary>Every client logs mills whose upgrade is ordered or waits, and the fuel settings of steam engines (0.40).</summary>
    void MpWatchEconomy40()
    {
        void OnBuilding(Building b, char mark)
        {
            if (b == null || (b.Def != FoodRules.Mill && b.Def != PowerRules.SteamEngine)) return;
            string line = b.Def == FoodRules.Mill ? $"#{b.Id} mill upgrade={b.Upgrade != null} waits={b.UpgradeQueue != 0}"
                : $"#{b.Id} engine order={Fuels39(b)} off={string.Join(",", (b.Disabled ?? new HashSet<string>()).OrderBy(i => i))} reserve={SmeltRules.ReserveOf(b)}";
            if (_mpEconomySeen.TryGetValue(b.Id, out var last) && last == line) return;
            _mpEconomySeen[b.Id] = line;
            GD.Print($"[mp] economy40{mark} {line}");
        }
        foreach (var b in _session.Buildings.All) OnBuilding(b, '=');
        _session.Buildings.Added += b => OnBuilding(b, '~');
        _session.Buildings.Changed += b => OnBuilding(b, '~');
    }

    /// <summary>
    /// 0.42 (MP tests): debug grants of earlier steps can leave the team's store far over its capacity; workers with a load then
    /// rest ("Lager voll") and are not free for the next step. Takes the surplus out so <paramref name="margin"/> items fit in.
    /// </summary>
    async Task TrimStoreForTest(int team, int margin, params string[] items)
    {
        foreach (var item in items)
        {
            int cap = StorageRules.Capacity(_session.Buildings.All, team, item);
            if (cap == int.MaxValue) continue;
            int keep = Math.Max(0, cap - margin);
            int excess = _session.Village.Count(team, item) - keep;
            if (excess <= 0) continue;
            _session.Actions.Send(new DebugGrantCommand(item, -excess));
            await WaitFor(() => !InGame || _session.Village.Count(team, item) <= keep, 5);
        }
    }

    /// <summary>
    /// Multiplayer step "economy40" (role "a", a guest of the dedicated server): she orders a house torn down, her workers do
    /// it and carry the wood to the store, her backpack stays as it is; fuel settings of a steam engine; a collective order of
    /// mills, two more than the village builds at once wait. Prints "[mp] economy40: … ok=…".
    /// </summary>
    async Task MpEconomy40()
    {
        try
        {
            var p = _world.Player;
            int px = (int)Math.Floor(p.WorldX), pz = (int)Math.Floor(p.WorldZ);
            async Task<Building> Debug(string id, int x, int z)
            {
                if (Spot38(BuildingDatabase.Get(id), x, z) is not { } s) return null;
                _session.Actions.Send(new DebugTroopsCommand("building", id, s.X, s.Z));
                Building B() => _session.Buildings.All.FirstOrDefault(b => b.Def == id && b.X == s.X && b.Z == s.Z);
                await WaitFor(() => !InGame || B() != null, 8);
                return B();
            }
            foreach (var job in new[] { "transport", "wood", "stone", "food" }) _session.Actions.Send(new JobPriorityCommand(job, 0));
            _session.Actions.Send(new JobPriorityCommand("build", JobRules.MaxPriority));
            var house = await Debug(VillageRules.House, px + 4, pz + 3);
            if (!InGame) return;
            if (house == null)
            {
                GD.Print("[mp] economy40: house missing ok=False");
                return;
            }
            int team = VillageRules.TeamOf(house);
            const string Wood = "item.wood", Planks = "item.planks";
            int refund = BuildPriceRules.Refund(house, BuildingDatabase.Get(house.Def)).Where(c => c.Item == Wood).Sum(c => c.Amount);
            await TrimStoreForTest(team, refund + 10, Wood); // 0.42: earlier steps can leave the store far over full
            var f = house.GetFootprint();
            p.WalkTo(f.CenterX, f.Z0 - 1.4);
            await WaitFor(() => !InGame || !p.HasTarget || f.DistanceTo(p.WorldX, p.WorldZ) < 2.5, 30);
            await Wait(1);
            _session.Actions.Send(new RemoveBuildingCommand(house.Id, Timed: true));
            bool started = await WaitFor(() => !InGame || _session.Buildings.Get(house.Id)?.Demolish != null, 8);
            CancelAutoBuild();
            int pack = _session.Inventory.Count(Wood), wood = _session.Village.Count(team, Wood);
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, f.CenterX, f.Z1 + 2));
            bool gone = await WaitFor(() => !InGame || _session.Buildings.Get(house.Id) == null, 150);
            await Wait(1);
            int pack1 = _session.Inventory.Count(Wood);
            bool home = await WaitFor(() => !InGame || _session.Village.Count(team, Wood) >= wood + refund, 240);
            if (!InGame) return;
            if (!home)
            {
                foreach (var u in _session.Units.All.Where(u => u.Team == team)) GD.Print(FormattableString.Invariant($"[mp] economy40~ unit #{u.Id} {u.Kind} {u.Activity} auto={u.Auto} at {u.X:0.0},{u.Z:0.0} carries {u.Carry}x{u.CarryCount} wait={u.WaitReason}"));
                foreach (var pile in _session.Piles.All.Where(k => Dist(k.X, k.Z, f.CenterX, f.CenterZ) < 40)) GD.Print(FormattableString.Invariant($"[mp] economy40~ pile #{pile.Id} at {pile.X:0.0},{pile.Z:0.0}"));
            }
            GD.Print($"[mp] economy40: house torn down by workers {started && gone}, backpack {pack} -> {pack1}, store {wood} -> {_session.Village.Count(team, Wood)} (+{refund} {home}) ok={started && gone && refund > 0 && pack == pack1 && home}");

            var engine = await Debug(PowerRules.SteamEngine, px - 8, pz + 4);
            if (engine != null)
            {
                _session.Actions.Send(new BuildingSettingsCommand(engine.Id, Fuel: SmeltRules.Sticks, FuelMove: -3));
                _session.Actions.Send(new BuildingSettingsCommand(engine.Id, Toggle: SmeltRules.Coal, Off: true));
                _session.Actions.Send(new BuildingSettingsCommand(engine.Id, WoodReserve: 125));
            }
            bool set = engine != null && await WaitFor(() => !InGame || _session.Buildings.Get(engine.Id) is { } b && Fuels39(b) == "sticks,coal,charcoal,wood"
                && !BuildingToggleRules.Enabled(b, SmeltRules.Coal) && SmeltRules.ReserveOf(b) == 125, 8);
            GD.Print($"[mp] economy40: steam engine #{engine?.Id} settings back from the server ok={set}");

            // The collective order: nobody builds, so one is started and two wait (also in the saved world).
            _session.Actions.Send(new JobPriorityCommand("build", 0));
            var mills = new List<Building>();
            // Two more than the village builds at once (earlier groups leave many workers behind), so some must wait.
            int crew = _session.Units.All.Count(u => u.Team == team && !MilitaryRules.IsSoldier(u));
            int want = CollectiveRules.Parallel(crew, crew) + 2;
            for (int i = 0; i < want; i++)
                if (await Debug(FoodRules.Mill, px - 14 + i % 4 * 9, pz - 10 - i / 4 * 10) is { } m) mills.Add(m);
            var order = new CollectiveUpgradeCommand(new List<UpgradeOrder> { new(FoodRules.Mill, null, 0, want) });
            await SetPerkForTest(CollectiveRules.Tech, false);
            _session.Actions.Send(order);
            await Wait(2);
            bool refused = _session.Buildings.All.All(b => b.UpgradeQueue == 0);
            await SetPerkForTest(CollectiveRules.Tech, true);
            foreach (var item in new[] { Wood, "item.stone", Planks }) _session.Actions.Send(new DebugGrantCommand(item, 30 + 10 * want));
            await Wait(1.5);
            int planks = _session.Village.Count(team, Planks);
            int price = want * UpgradeLines.Cost(BuildingDatabase.Get(FoodRules.Mill), null, 0).Where(c => c.Item == Planks).Sum(c => c.Amount);
            _session.Actions.Send(order);
            bool ordered = await WaitFor(() => !InGame || _session.Buildings.All.Count(b => b.Def == FoodRules.Mill && b.Upgrade != null) == want, 8);
            await Wait(2);
            if (!InGame) return;
            int waits = _session.Buildings.All.Count(CollectiveRules.Queued), planks1 = _session.Village.Count(team, Planks);
            GD.Print($"[mp] economy40: refused without research {refused}, {mills.Count} mills ordered {ordered}, {waits} wait, planks {planks} -> {planks1} (-{price}) ok={refused && mills.Count == want && ordered && waits >= 1 && planks - planks1 == price}");
            await TrimStoreForTest(team, 40, Wood, "item.stone"); // 0.42: the grants above must not leave the store over full for later steps
        }
        catch (Exception e)
        {
            GD.Print($"[mp] economy40: failed {e.Message} ok=False");
        }
    }
}
