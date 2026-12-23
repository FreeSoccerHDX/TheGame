using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// Automated checks of the village economy (0.11): single-player tour step and multiplayer test step.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), runs last: the new world has a town centre near the spawn and
    /// the start stock; the resource bar shows it. The player uses the town centre (window, screenshot
    /// "village"), "Alles einlagern" with a real click (resources stay items, food becomes Nahrung, tools
    /// stay), trains a worker with a real click (cost taken, queue finished, SpawnWorker called), places a
    /// storehouse that becomes a construction site paid from the stockpile (screenshot "construction"),
    /// finishes it by hero work (click on the site) and tears a house site down (refund into the
    /// stockpile). Prints "[auto] village: …".
    /// </summary>
    async Task TourVillage(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var store = _session?.Village;
        var tcDef = BuildingDatabase.Get(VillageRules.TownCenter);
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        var houseDef = BuildingDatabase.Get(VillageRules.House);
        if (p == null || inv == null || store == null || tcDef == null || lagerDef == null || houseDef == null)
        {
            GD.Print("[auto] village: setup ok=False (no player, authority or village data)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string Wood = "item.wood", Food = VillageRules.Food;
        var rig = _world.Rig;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            // 1) Town centre and start stock (the tour's world is new).
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == tcDef.Id);
            await Wait(0.6);
            string bar = _hud.Resources.Text;
            bool tcOk = tc != null && tc.Construction == null && VillageRules.TeamOf(tc) == team && _authority.IsDropOff(tc);
            bool barOk = _hud.Resources.Visible && bar.Contains("Nahrung") && store.Population(team).Capacity >= 5;
            GD.Print($"[auto] village: town centre #{tc?.Id} at ({tc?.X}, {tc?.Z}), stockpile {VillageText(store)}, bar '{bar}' ok={tcOk && barOk}");
            if (tc == null) return;

            // 2) Use the town centre: window, "Alles einlagern" with a real click.
            var f = tc.GetFootprint(tcDef);
            _world.TeleportPlayer(f.CenterX, f.Z0 + f.D + 1.2);
            p.Facing = 0f;
            rig.ZoomTo(18f, 50f);
            rig.SnapToTarget();
            inv.Add(Wood, 30);
            inv.Add("item.stone", 8);
            inv.Add("item.apple", 5);
            await Wait(0.8);
            int tools0 = inv.Count("item.stone_axe") + inv.Count("item.stone_pickaxe");
            var expect = new Dictionary<string, int>(store.Of(team));
            foreach (var s in inv.ToData().Where(s => s != null && s.Count > 0 && VillageRules.CanDeposit(s.Item)))
            {
                var (key, per) = VillageRules.KeyOf(s.Item);
                expect[key] = expect.GetValueOrDefault(key) + s.Count * per;
            }
            // 0.13: unused spare tools (earlier steps may have left a second axe) go into the stockpile too;
            // the best tool of each class stays with the hero.
            int spareTools = 0;
            for (int i = 0; i < inv.SlotCount; i++)
                if (VillageRules.IsSpareTool(inv, i))
                {
                    if (inv[i].Item is "item.stone_axe" or "item.stone_pickaxe") spareTools += inv[i].Count;
                    expect[inv[i].Item] = expect.GetValueOrDefault(inv[i].Item) + inv[i].Count;
                }
            bool keep49 = GameSettings.Current.KeepProvisions;
            GameSettings.Current.KeepProvisions = false; // 0.49: this checks the whole deposit; the kept provisions are in windows49
            UseBuildingNow(tc);
            await Frames(3);
            var window = VillageWindow.Find(_hud);
            bool opened = window != null && window.IsOpen && window.BuildingId == tc.Id && window.CanTrain;
            await Wait(0.3);
            window?.ShowTab(VillageWindow.TabStock); // 0.32: "Alles einlagern" sits on the tab "Lager"
            await Frames(3);
            await Shot(dir, "village");
            if (window != null) Click(window.DepositRect.GetCenter());
            await Frames(3);
            bool deposited = expect.All(kv => store.Count(team, kv.Key) >= kv.Value)
                && !inv.ToData().Any(s => s != null && s.Count > 0 && VillageRules.CanDeposit(s.Item))
                && inv.Count("item.stone_axe") + inv.Count("item.stone_pickaxe") == tools0 - spareTools;
            GameSettings.Current.KeepProvisions = keep49;
            GD.Print($"[auto] village: window open {opened}, deposit -> {VillageText(store)}, inventory {InventoryText(inv.ToData())} ok={opened && deposited}");

            // 3) Train a worker with a real click: the cost leaves the stockpile, the queue finishes.
            var trainCost = tcDef.TrainCost?.FirstOrDefault(c => c.Item == Food)?.Amount ?? 0;
            int food0 = store.Count(team, Food);
            int trained0 = tc.Training?.Trained ?? 0;
            long spawned = -1;
            void OnTrained(long building, long unit)
            {
                if (building == tc.Id) spawned = unit;
            }
            _authority.UnitTrained += OnTrained;
            window?.ShowTab(VillageWindow.TabVillage); // 0.32: training sits on the tab "Dorf"
            await Frames(2);
            if (window != null) Click(window.TrainRect.GetCenter());
            await Frames(3);
            bool queued = (tc.Training?.Queued ?? 0) == 1 && store.Count(team, Food) == food0 - trainCost;
            await Wait(2.0);
            await Shot(dir, "village_training");
            // The bar fills smoothly: it never jumps back while the same worker trains (user report 0.12).
            double lastBar = -1, maxDrop = 0;
            int barSamples = 0;
            await WaitUntil(() =>
            {
                double v = window?.TrainingBarValue ?? -1;
                if (v >= 0 && (tc.Training?.Trained ?? 0) == trained0)
                {
                    if (lastBar >= 0) maxDrop = Math.Max(maxDrop, lastBar - v);
                    lastBar = v;
                    barSamples++;
                }
                return (tc.Training?.Trained ?? 0) > trained0;
            }, tcDef.TrainSeconds + 6);
            bool smooth = barSamples > 10 && maxDrop < 0.005;
            GD.Print($"[auto] village: training bar smooth {smooth} ({barSamples} samples, largest step back {maxDrop:0.000}, last {lastBar:0.00}) ok={smooth}");
            _authority.UnitTrained -= OnTrained;
            bool trained = (tc.Training?.Trained ?? 0) == trained0 + 1 && (tc.Training?.Queued ?? 0) == 0 && spawned >= 0
                && store.Count(team, Food) == food0 - trainCost;
            GD.Print($"[auto] village: train queued {queued}, finished {trained}, SpawnWorker -> {spawned}, Nahrung {food0} -> {store.Count(team, Food)} (cost {trainCost}) ok={queued && trained}");
            window?.Close();
            CloseWindows49();

            // 4) A storehouse as construction site, paid from the stockpile.
            var menu = _hud.Build;
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            int wood0 = store.Count(team, Wood), invWood0 = inv.Count(Wood);
            var spot = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) + 1);
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            await Frames(3);
            menu.Close();
            var site = spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == lagerDef.Id && b.X == s2.X && b.Z == s2.Z) : null;
            int lagerWood = lagerDef.Cost.FirstOrDefault(c => c.Item == Wood)?.Amount ?? 0;
            bool isSite = site != null && _authority.IsConstructionSite(site) && !_authority.IsDropOff(site)
                && store.Count(team, Wood) == wood0 - lagerWood && inv.Count(Wood) == invWood0;
            bool siteModel = site != null && _world.Buildings.GetNodeOrNull<Node3D>($"Building{site.Id}")?.GetNodeOrNull(VillageModels.SiteName) != null;
            rig.ZoomTo(14f, 48f);
            await Wait(0.8);
            await Shot(dir, "construction");
            GD.Print($"[auto] village: storehouse site #{site?.Id} '{problem}', site {isSite}, scaffold shown {siteModel}, wood stockpile {wood0} -> {store.Count(team, Wood)}, inventory wood {invWood0} -> {inv.Count(Wood)} ok={isSite && siteModel}");
            if (site == null) return;

            // 5) The hero finishes it: a real right click on the site walks there and works.
            var siteScreen = CellScreen(lagerDef, site.X, site.Z, site.Rotation, 0.4f);
            p.AimOverride = siteScreen;
            await Wait(0.25);
            string hover = p.HoverTitle;
            p.AimOverride = null;
            int cycles0 = HeroBuildCycles;
            Click(siteScreen, MouseButton.Right);
            await Wait(4.0);
            float mid = VillageRules.Progress(_session.Buildings.Get(site.Id) ?? site, lagerDef);
            bool working = p.IsBuilding && _world.Buildings.SiteBarValue(site.Id) is > 0f; // 0.13: hammering, progress on the bar above the site
            await Shot(dir, "construction_work");
            await WaitUntil(() => _session.Buildings.Get(site.Id)?.Construction == null, VillageRules.BuildSeconds(lagerDef) + 10);
            await Wait(0.5);
            var done = _session.Buildings.Get(site.Id);
            bool finished = done != null && done.Construction == null && _authority.IsDropOff(done)
                && _world.Buildings.GetNodeOrNull<Node3D>($"Building{site.Id}")?.GetNodeOrNull("Model") != null;
            await Shot(dir, "construction_done");
            GD.Print(Inv($"[auto] village: hover '{hover}', hero works {working} (progress {mid:0.00} after 4 s), cycles {HeroBuildCycles - cycles0}, finished {finished} ok={finished && working && mid > 0f && hover.StartsWith("Baustelle")}"));

            // 6) Tear a house site down: the cost goes back into the stockpile.
            if (store.Count(team, Wood) < 40) _authority.Village.Add(team, Wood, 40 - store.Count(team, Wood)); // 0.39: a house costs 30
            int woodA = store.Count(team, Wood);
            menu.Open();
            menu.Select(houseDef.Id);
            await Frames(2);
            var hspot = FreeCell(houseDef, (int)Math.Floor(p.WorldX) - 3, (int)Math.Floor(p.WorldZ) - 1);
            if (hspot is { } hs) menu.PlaceAt(hs.X, hs.Z);
            await Frames(3);
            var house = hspot is { } h2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == houseDef.Id && b.X == h2.X && b.Z == h2.Z) : null;
            int woodB = store.Count(team, Wood);
            int cap0 = store.Population(team).Capacity;
            if (house != null)
            {
                menu.SetMode(BuildMenu.Mode.Remove);
                menu.RemoveBuilding(house);
            }
            await Frames(3);
            menu.Close();
            bool refunded = house != null && house.Construction != null && _session.Buildings.Get(house.Id) == null
                && woodB < woodA && store.Count(team, Wood) == woodA && store.Population(team).Capacity == cap0;
            GD.Print($"[auto] village: house site #{house?.Id} torn down, wood {woodA} -> {woodB} -> {store.Count(team, Wood)} (refund into the stockpile) ok={refunded}");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _hud.Build.Close();
            VillageWindow.Find(_hud)?.Close();
            CloseWindows49();
            p.AimOverride = null;
        }
    }

    // ---------------------------------------------------------------- multiplayer

    readonly HashSet<long> _mpSites = new();

    /// <summary>Logs the stockpile at join and on every change, and construction sites (tools/mp_test.ps1).</summary>
    void MpWatchVillage()
    {
        GD.Print($"[mp] village= {VillageText(_session.Village)}");
        _session.Village.Changed += _ => GD.Print($"[mp] village~ {VillageText(_session.Village)}");
        void Site(Building b, string what)
        {
            if (b.Construction != null)
            {
                bool first = _mpSites.Add(b.Id);
                GD.Print(Inv($"[mp] site{(first ? what : "~")} #{b.Id} {b.Def} progress={VillageRules.Progress(b):0.00}"));
            }
            else if (_mpSites.Remove(b.Id)) GD.Print($"[mp] site-done #{b.Id} {b.Def}");
        }
        foreach (var b in _session.Buildings.All) Site(b, "=");
        _session.Buildings.Added += b => Site(b, "+");
        _session.Buildings.Changed += b => Site(b, "~");
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk"), runs last: fells a tree quietly if the inventory has
    /// little wood, walks to the town centre, "Alles einlagern" in its window, places a storehouse (a
    /// construction site paid from the stockpile) and finishes it by hero work. Prints "[mp] village: …"
    /// and "[mp] village-final …".
    /// </summary>
    async Task MpVillage()
    {
        ulong start = SimMsec();
        var p = _world.Player;
        var inv = _session.Inventory;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        int need = lagerDef?.Cost.FirstOrDefault(c => c.Item == "item.wood")?.Amount ?? 10;
        string result = "no town centre";
        bool ok = false;
        try
        {
            // Wood for the storehouse (stockpile + inventory), gathered without the "[mp] gather target" line.
            for (int tries = 0; tries < 3 && InGame && inv.Count("item.wood") + store.Count(team, "item.wood") < need; tries++)
            {
                var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 60);
                if (tree == null) break;
                p.StartGathering(tree);
                await WaitFor(() => !InGame || !p.IsGathering || _session.Changes.IsDepleted(tree.Id), 30);
                if (p.IsGathering) p.StopGathering();
                await Wait(0.5);
            }
            if (!InGame) return;
            var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null)
                .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
            if (tc == null) return;
            GD.Print(Inv($"[mp] village start: town centre #{tc.Id} {tc.GetFootprint().DistanceTo(p.WorldX, p.WorldZ):0.0} m away, inv={InventoryText(inv.ToData())}, {VillageText(store)}"));

            // Walk to the town centre (click on it): its window opens.
            p.WalkToAndOpen(tc);
            await WaitFor(() => !InGame || VillageWindow.Find(_hud) is { IsOpen: true } w && w.BuildingId == tc.Id, 60);
            var window = VillageWindow.Find(_hud);
            if (!InGame || window == null || !window.IsOpen)
            {
                result = "town centre window did not open";
                return;
            }
            var expect = new Dictionary<string, int>(store.Of(team));
            int kinds = 0;
            foreach (var s in inv.ToData().Where(s => s != null && s.Count > 0 && VillageRules.CanDeposit(s.Item)))
            {
                var (key, per) = VillageRules.KeyOf(s.Item);
                expect[key] = expect.GetValueOrDefault(key) + s.Count * per;
                kinds++;
            }
            await Wait(0.3);
            bool keep49 = GameSettings.Current.KeepProvisions;
            GameSettings.Current.KeepProvisions = false; // 0.49: the whole deposit
            bool pressed = window.PressDeposit();
            GameSettings.Current.KeepProvisions = keep49;
            bool deposited = await WaitFor(() => !InGame || expect.All(kv => store.Count(team, kv.Key) >= kv.Value)
                && !inv.ToData().Any(s => s != null && s.Count > 0 && VillageRules.CanDeposit(s.Item)), 6);
            if (!InGame) return;
            GD.Print($"[mp] village deposit: {kinds} kinds, pressed {pressed}, ok={deposited && kinds > 0} -> {VillageText(store)}");
            window.Close();
            CloseWindows49();

            // Storehouse site, paid from the stockpile.
            var menu = _hud.Build;
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            if (store.Count(team, "item.wood") < 30) // 0.39: the storehouse costs 20 wood
            {
                _session.Actions.Send(new DebugGrantCommand("item.wood", 30 - store.Count(team, "item.wood")));
                await WaitFor(() => !InGame || store.Count(team, "item.wood") >= 30, 5);
            }
            int wood0 = store.Count(team, "item.wood");
            // Own workers of the workers step may still bring wood meanwhile: watch for the drop by the price.
            int woodLast = wood0;
            bool sawPay = false;
            void OnStock(int changedTeam)
            {
                int w = store.Count(team, "item.wood");
                if (woodLast - w == need) sawPay = true;
                woodLast = w;
            }
            store.Changed += OnStock;
            var spot = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ) + 2)
                       ?? FreeCell(lagerDef, (int)Math.Floor(p.WorldX) - 3, (int)Math.Floor(p.WorldZ));
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == lagerDef.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var site = Found();
            if (site == null)
            {
                store.Changed -= OnStock;
                result = $"storehouse not placed: {problem}";
                return;
            }
            bool wasSite = site.Construction != null;
            await WaitFor(() => !InGame || sawPay || store.Count(team, "item.wood") == wood0 - need, 3);
            bool paid = sawPay || store.Count(team, "item.wood") == wood0 - need;
            store.Changed -= OnStock;

            // The hero finishes it.
            p.StartUsing(site);
            bool finished = await WaitFor(() => !InGame || _session.Buildings.Get(site.Id)?.Construction == null, VillageRules.BuildSeconds(lagerDef) + 30);
            if (!InGame) return;
            ok = deposited && kinds > 0 && wasSite && paid && finished;
            result = Inv($"deposited {deposited}, storehouse site #{site.Id} site={wasSite} paid-from-stockpile={paid} finished={finished} by {HeroBuildCycles} hero cycles in {(SimMsec() - start) / 1000.0:0.0} s");
        }
        finally
        {
            if (InGame)
            {
                GD.Print($"[mp] village: {result} ok={ok}");
                GD.Print($"[mp] village-final {VillageText(_session.Village)}");
            }
        }
    }
}
