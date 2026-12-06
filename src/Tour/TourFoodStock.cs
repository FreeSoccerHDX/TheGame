using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated checks of 0.15 food as real items and worker hunger: single-player tour step "foodstock" and
// the multiplayer step (group "foodstock").
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots, key "foodstock"; works on its own): bread, fish and apples in the
    /// stockpile stay separate rows in the town centre window (screenshot "foodstock_window"); a real click on
    /// the bread row and "Entnehmen" moves bread into the inventory. The resource bar shows the Nahrung sum
    /// with a per-item tooltip and the food items in "Mehr ▾" (screenshot "foodstock_bar"). A worker on open
    /// ground gets bread with the unit panel's "Geben" button (real click, screenshot "foodstock_worker"),
    /// gives it back with "Nehmen"; made starving (debug) it walks to the stockpile for food ("Holt Essen",
    /// screenshot "foodstock_hungry"), fills its slot and eats. Prints "[auto] foodstock: …".
    /// </summary>
    async Task TourFoodStock(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var store = _session?.Village;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || units == null || inv == null || store == null || tc == null)
        {
            GD.Print("[auto] foodstock: setup ok=False (no player, units, authority or town centre)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string Bread = "item.bread", Fish = "item.fish", Apple = "item.apple";
        var me = NetConst.HostNetId;
        bool needs0 = _authority.NeedsEnabled;
        _authority.NeedsEnabled = true;
        long id = 0;
        try
        {
            // 1) Food items in the stockpile; the town centre window lists them one by one.
            int foodCap = _authority.StorageFree(team, Bread);
            if (foodCap < 10) store.Take(team, Bread, 20); // an earlier step may have filled the bread store (0.32: caps per food item)
            foreach (var it in new[] { Fish, Apple })
                if (_authority.StorageFree(team, it) < 10) store.Take(team, it, 20);
            _authority.Handle(me, new DebugGrantCommand(Bread, 6));
            _authority.Handle(me, new DebugGrantCommand(Fish, 4));
            _authority.Handle(me, new DebugGrantCommand(Apple, 5));
            var f = tc.GetFootprint();
            _world.TeleportPlayer(f.CenterX, f.Z0 + f.D + 1.2);
            p.Facing = 0f;
            _world.Rig.ZoomTo(18f, 50f);
            _world.Rig.SnapToTarget();
            await Wait(0.5);
            p.RaiseBuildingUsed(tc);
            await Frames(3);
            var w = VillageWindow.Find(_hud);
            if (w == null || !w.IsOpen)
            {
                GD.Print("[auto] foodstock: town centre window did not open ok=False");
                return;
            }
            w.ShowTab(VillageWindow.TabStock); // 0.32: the stockpile has its own tab
            await Wait(0.4);
            // 0.31: the stockpile in top categories; the Nahrung row (sum) unfolds to the single foods.
            bool folded = !w.FoodExpanded && w.StockRowRect(Bread).Size.X == 0 && w.StockRowRect(VillageRules.Food).Size.X > 0;
            string cats = string.Join(",", w.StockCategoryNames);
            await Shot(dir, "foodstock_window_folded");
            Click(w.StockRowRect(VillageRules.Food).GetCenter());
            await Frames(3);
            await Wait(0.3);
            bool unfolded = w.FoodExpanded && w.StockRowCategory(Bread) == StockCategories.Food;
            GD.Print($"[auto] foodstock: categories '{cats}', Nahrung folded {folded}, unfolded by a click {unfolded} ok={folded && unfolded && cats.StartsWith(StockCategories.Food)}");
            bool rows = w.StockRowRect(Bread).Size.X > 0 && w.StockRowRect(Fish).Size.X > 0 && w.StockRowRect(Apple).Size.X > 0
                        && w.StockRowRect(VillageRules.Food).Size.X > 0;
            await Shot(dir, "foodstock_window");
            int stock0 = store.Count(team, Bread), inv0 = inv.Count(Bread), points0 = store.Count(team, VillageRules.Food);
            Click(w.StockRowRect(Bread).GetCenter());
            await Frames(3);
            bool selected = w.TakeKey == Bread;
            Click(w.TakeRect.GetCenter());
            await Frames(4);
            bool took = store.Count(team, Bread) == stock0 - 1 && inv.Count(Bread) == inv0 + 1 && store.Count(team, VillageRules.Food) == points0 - 30;
            GD.Print($"[auto] foodstock: rows bread/fish/apple/Nahrung {rows}, bread selected {selected}, stock {stock0} -> {store.Count(team, Bread)}, inventory {inv0} -> {inv.Count(Bread)}, Nahrung {points0} -> {store.Count(team, VillageRules.Food)} ok={rows && selected && took}");
            w.Close();
            await Frames(2);

            // 2) Resource bar: Nahrung sum with a per-item tooltip, the food items in the expanded list.
            var bar = _hud.Resources;
            bar.SetExpanded(true);
            await Frames(4);
            string tip = bar.FoodTooltip;
            bool barOk = bar.Text.Contains($"Nahrung {store.Count(team, VillageRules.Food)}") && tip.Contains("Brot") && tip.Contains("Fisch")
                         && bar.ExtraKeys.Contains(Bread) && bar.ExtraKeys.Contains(Fish);
            await Shot(dir, "foodstock_bar");
            GD.Print($"[auto] foodstock: bar '{bar.Text}', tooltip '{tip.Replace('\n', ';')}', extra {string.Join(",", bar.ExtraKeys)} ok={barOk}");
            bar.SetExpanded(false);

            // 3) A worker on open ground: "Geben" puts bread into its food slot, "Nehmen" takes it back.
            _authority.VillageDeposit(team, "item.wood", 20); // OpenGround checks a storehouse placement (cost included)
            var open = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), f.CenterX + 12, f.CenterZ + 12, half: 6, noUnits: true);
            if (open is not { } spot)
            {
                GD.Print("[auto] foodstock: no open ground ok=False");
                return;
            }
            _world.TeleportPlayer(spot.X, spot.Z + 3);
            _world.Rig.ZoomTo(12f, 50f);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            id = _authority.SpawnWorker(team, spot.X, spot.Z);
            var u = _session.Units.Get(id);
            _authority.Handle(me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, spot.X, spot.Z)); // stays here (no job)
            if (inv.Count(Bread) < 3) inv.Add(Bread, 3 - inv.Count(Bread));
            units.Select(new[] { id });
            await Wait(0.5);
            var panel = units.Panel;
            string give = WorkerFoodRules.FoodToGive(inv, u); // the most nourishing food of the inventory
            int have1 = give == null ? 0 : inv.Count(give), slot = WorkerFoodRules.SlotCapacity(give);
            Click(panel.Food.GiveButton.GetGlobalRect().GetCenter());
            bool given = await WaitFor(() => give != null && u.FoodItem == give && u.FoodCount == slot, 3);
            await Wait(0.4);
            string text = panel.PanelText;
            await Shot(dir, "foodstock_worker");
            bool giveOk = given && inv.Count(give) == have1 - slot && text.Contains($"Essen: {slot} {ItemDatabase.NameOf(give)}") && panel.Food.Slot.Item == give;
            Click(panel.Food.TakeButton.GetGlobalRect().GetCenter());
            bool back = await WaitFor(() => u.FoodCount == 0 && inv.Count(give) == have1, 3);
            GD.Print($"[auto] foodstock: worker #{id} given {give} (slot {slot}), panel '{text}', taken back {back} ok={giveOk && back}");

            // 4) Starving (debug): it walks to the stockpile for food, fills its slot and eats.
            int points1 = store.Count(team, VillageRules.Food);
            var ate = new List<string>();
            void OnAte(Unit x, string item)
            {
                if (x.Id == id) ate.Add(item);
            }
            _authority.UnitAte += OnAte;
            _authority.Handle(me, new DebugHungerCommand(id, WorkerFoodRules.MaxHunger));
            bool trip = await WaitFor(() => u.FoodTrip, 4);
            await Wait(0.8);
            string label = UnitRules.JobText(u);
            await Shot(dir, "foodstock_hungry");
            bool fed = await WaitFor(() => ate.Count > 0 && !u.FoodTrip && u.Hunger < WorkerFoodRules.HungryAt, 120); // eats item after item while hungry (0.34: 120 s, slower under parallel load)
            _authority.UnitAte -= OnAte;
            GD.Print($"[auto] foodstock: starving worker label '{label}', trip {trip}, ate {string.Join(",", ate)}, hunger {u.Hunger:0.0}, slot {u.FoodCount} {u.FoodItem ?? "-"}, Nahrung {points1} -> {store.Count(team, VillageRules.Food)} ok={trip && label == WorkerFoodRules.TextFetching && fed && u.Hunger < WorkerFoodRules.HungryAt && store.Count(team, VillageRules.Food) < points1}");
        }
        finally
        {
            units.Select(null);
            _authority.NeedsEnabled = needs0;
            VillageWindow.Find(_hud)?.Close();
        }
    }

    /// <summary>
    /// MP (group "foodstock"): the client takes bread out of the stockpile (granted by debug command), gives
    /// bread to a new worker next to its hero (WorkerFoodCommand), the worker eats one when hungry (debug), the
    /// client takes the rest back; then, hungry with an empty slot, the worker fetches food from the stockpile.
    /// Everything is checked on the mirror. Prints "[mp] foodstock …".
    /// </summary>
    async Task MpFoodStock()
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        const string Bread = "item.bread";
        var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null)
            .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
        if (tc == null)
        {
            GD.Print("[mp] foodstock withdraw: no town centre ok=False");
            return;
        }
        // Withdraw bread at the town centre.
        int g0 = store.Count(team, Bread);
        _session.Actions.Send(new DebugGrantCommand(Bread, 6));
        await WaitFor(() => !InGame || store.Count(team, Bread) >= g0 + 6, 8);
        if (!InGame) return;
        p.StartUsing(tc);
        await WaitFor(() => !InGame || VillageWindow.Find(_hud) is { IsOpen: true } vw && vw.BuildingId == tc.Id, 60);
        var w = VillageWindow.Find(_hud);
        if (!InGame || w == null || !w.IsOpen)
        {
            GD.Print("[mp] foodstock withdraw: town centre window did not open ok=False");
            return;
        }
        await Wait(0.3);
        int stock0 = store.Count(team, Bread), inv0 = inv.Count(Bread), pts0 = store.Count(team, VillageRules.Food);
        bool pressed = w.PressTake(Bread, 3);
        bool took = await WaitFor(() => !InGame || (inv.Count(Bread) == inv0 + 3 && store.Count(team, Bread) == stock0 - 3), 6);
        if (!InGame) return;
        GD.Print(Inv($"[mp] foodstock withdraw: pressed {pressed}, stockpile item.bread={stock0} -> item.bread={store.Count(team, Bread)}, Nahrung {pts0} -> {store.Count(team, VillageRules.Food)}, inventory {inv0} -> {inv.Count(Bread)} ok={pressed && took && store.Count(team, VillageRules.Food) == pts0 - 90}"));
        w.Close();

        // A new worker right next to the hero: give bread, it eats one when hungry, take the rest back.
        var units = _session.Units;
        var known = units.All.Select(x => x.Id).ToHashSet();
        _session.Actions.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 1.5, p.WorldZ));
        await WaitFor(() => !InGame || units.All.Any(x => !known.Contains(x.Id)), 10);
        var u = units.All.Where(x => !known.Contains(x.Id)).OrderBy(x => x.Id).FirstOrDefault();
        if (!InGame || u == null)
        {
            GD.Print("[mp] foodstock worker: no worker spawned ok=False");
            return;
        }
        int cap = WorkerFoodRules.SlotCapacity(Bread);
        _session.Actions.Send(new WorkerFoodCommand(u.Id, Bread, cap));
        bool given = await WaitFor(() => !InGame || (u.FoodItem == Bread && u.FoodCount == cap), 6);
        _session.Actions.Send(new DebugHungerCommand(u.Id, WorkerFoodRules.EatAt + 1));
        bool ate = await WaitFor(() => !InGame || (u.FoodCount == cap - 1 && u.Hunger < WorkerFoodRules.EatAt), 6);
        int invBefore = inv.Count(Bread);
        _session.Actions.Send(new WorkerFoodCommand(u.Id, Bread, -cap));
        bool back = await WaitFor(() => !InGame || (u.FoodCount == 0 && inv.Count(Bread) == invBefore + cap - 1), 6);
        if (!InGame) return;
        GD.Print(Inv($"[mp] foodstock worker: #{u.Id} given={given} ate={ate} back={back} slot={u.FoodItem ?? "-"}:{u.FoodCount} hunger={u.Hunger:0.0} ok={given && ate && back}"));

        // Hungry with an empty slot: the worker fetches food from the stockpile and eats.
        bool sawTrip = false;
        _session.Actions.Send(new DebugHungerCommand(u.Id, WorkerFoodRules.FetchAt + 1));
        bool fed = await WaitFor(() =>
        {
            sawTrip |= u.FoodTrip;
            return !InGame || (u.FoodCount > 0 && u.Hunger < WorkerFoodRules.EatAt && !u.FoodTrip);
        }, 60);
        if (!InGame) return;
        GD.Print(Inv($"[mp] foodstock fetch: #{u.Id} trip={sawTrip} slot={u.FoodItem ?? "-"}:{u.FoodCount} hunger={u.Hunger:0.0} ok={fed}"));
    }

    /// <summary>Observer side: logs the food slot and hunger band of units when they change ("[mp] unit-food~ …").</summary>
    void MpWatchFoodStock()
    {
        if (!MpRuns("foodstock")) return;
        var store = _session.Units;
        var last = new Dictionary<long, string>();
        string Text(Unit u) => $"food={u.FoodItem ?? "-"}:{u.FoodCount} band={WorkerFoodRules.Band(u.Hunger)} trip={u.FoodTrip}";
        foreach (var u in store.All) last[u.Id] = Text(u);
        store.Changed += u =>
        {
            string t = Text(u);
            if (last.TryGetValue(u.Id, out var old) && old == t) return;
            last[u.Id] = t;
            GD.Print($"[mp] unit-food~ #{u.Id} {t}");
        };
    }
}
