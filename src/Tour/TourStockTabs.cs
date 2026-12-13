using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated checks of the 0.32 playtest feedback on the stockpile: caps per food item, Shift/Ctrl+click
// deposits, snapping amount steps and the tabs "Dorf"/"Lager" of the town centre window (single-player tour
// step "stocktabs", multiplayer group "stocktabs").
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots, key "stocktabs"; works on its own): every food item has its own cap
    /// below the raw material cap and Nahrung (the sum) has none; the town centre window has the tabs "Dorf" and
    /// "Lager" with one fixed size and remembers the last tab (screenshots "stocktabs_dorf", "stocktabs_lager");
    /// Shift+click on an inventory slot puts the stack into the stockpile, Ctrl+click one item; the amount steps
    /// snap to multiples (+10 from 1 → 10, 20; −5 → 15); with every item kind in the stockpile the window fits
    /// 1280×720 and 1600×900 on both tabs, the storehouse window too (screenshots "stocktabs_full_1280",
    /// "stocktabs_storehouse_1280"). Prints "[auto] stocktabs: …".
    /// </summary>
    async Task TourStockTabs(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var store = _session?.Village;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.DefaultTeam);
        if (p == null || inv == null || store == null || tc == null)
        {
            GD.Print("[auto] stocktabs: setup ok=False (no player, authority or town centre)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string Bread = "item.bread", Apple = "item.apple", Wood = "item.wood";
        var window = GetWindow();
        var oldSize = window.Size;
        var saved = store.Of(team).ToDictionary(kv => kv.Key, kv => kv.Value); // restored at the end
        long lagerId = 0;
        var events = EventPanel.Find(_hud); // an event card of an earlier step may cover the inventory
        bool events0 = events?.Visible ?? false;
        if (events != null) events.Visible = false;
        try
        {
            // 1) Caps per food item: lower than wood; Nahrung has none; a full bread store does not block apples.
            int capBread = _authority.StorageCapacity(team, Bread), capApple = _authority.StorageCapacity(team, Apple), capWood = _authority.StorageCapacity(team, Wood);
            bool noSum = _authority.StorageCapacity(team, VillageRules.Food) == int.MaxValue;
            store.Take(team, Bread, store.Count(team, Bread));
            store.Take(team, Apple, store.Count(team, Apple));
            _authority.Village.Add(team, Bread, capBread);
            int breadMore = _authority.VillageDeposit(team, Bread, 5);
            int appleIn = _authority.VillageDeposit(team, Apple, 5);
            int sum = store.Count(team, VillageRules.Food);
            GD.Print($"[auto] stocktabs: caps bread {capBread}, apple {capApple}, wood {capWood}, Nahrung without cap {noSum}; full bread takes {breadMore} more, apples {appleIn}, Nahrung {sum} ok={capBread > 0 && capBread < capWood && capApple == capBread && noSum && breadMore == 0 && appleIn == 5 && sum >= capBread * 30}");
            store.Take(team, Bread, capBread - 10); // leave room for the later checks

            // 2) Tabs: one size on both, the last one is remembered. 0.38: with many kinds in the inventory (a long
            //    "Aus dem Inventar: …" line, as after the earlier steps of the full run) the "Lager" page stays as high.
            var extra = new (string Item, int N)[] { ("item.iron_ore", 6), ("item.gold_nugget", 2), ("item.stone", 25), ("item.flint", 2), ("item.dried_meat", 1), ("item.resin", 1), ("item.hide", 1), ("item.planks", 3) };
            var extraIn = new List<(string Item, int N)>();
            foreach (var (item, n) in extra)
            {
                int c0 = inv.Count(item);
                inv.Add(item, n);
                extraIn.Add((item, inv.Count(item) - c0));
            }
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
                GD.Print("[auto] stocktabs: town centre window did not open ok=False");
                return;
            }
            Click(w.TabRect(VillageWindow.TabVillage).GetCenter());
            await Frames(4);
            await Wait(0.3);
            var rVillage = w.PanelRect;
            bool villageTab = w.Tab == VillageWindow.TabVillage && w.TrainRect.Size.X > 0 && w.RulesButtonRect.Size.X == 0 && w.StockRowRect(Wood).Size.X == 0 && w.OverviewText.Contains("Arbeiter") && w.OverviewText.Contains("Holz");
            await Shot(dir, "stocktabs_dorf");
            // 0.39: the tab "Arbeit" holds everything about work: priorities, intelligence, rules.
            Click(w.TabRect(VillageWindow.TabWork).GetCenter());
            await Frames(4);
            await Wait(0.3);
            var rWork = w.PanelRect;
            bool workTab = w.Tab == VillageWindow.TabWork && GameSettings.Current.TownCentreTab == VillageWindow.TabWork && w.Jobs.Shown && w.Jobs.OptionRect(JobCategory.Transport, JobRules.VeryHigh).Size.X > 0
                           && w.RulesButtonRect.Size.X > 0 && w.IntelligenceText.Length > 0 && w.JobsSummaryText.Contains("Holz") && w.TrainRect.Size.X == 0 && w.HistoryButtonRect.Size.X == 0;
            await Shot(dir, "stocktabs_arbeit");
            Click(w.RulesButtonRect.GetCenter());
            await Frames(4);
            bool rulesOpen = w.Rules.IsOpen;
            w.Rules.Close();
            bool workSize = Math.Abs(rVillage.Size.Y - rWork.Size.Y) < 1.5f && Math.Abs(rVillage.Size.X - rWork.Size.X) < 1.5f;
            GD.Print(Inv($"[auto] stocktabs: tab Arbeit {workTab} {rWork.Size.X:0}x{rWork.Size.Y:0}, same size {workSize}, rules button opens the rules {rulesOpen}, rules '{w.RuleLinesText}', overview '{w.OverviewText}' ok={workTab && workSize && rulesOpen}"));
            Click(w.TabRect(VillageWindow.TabStock).GetCenter());
            await Frames(4);
            await Wait(0.3);
            var rStock = w.PanelRect;
            bool stockTab = w.Tab == VillageWindow.TabStock && w.StockRowRect(VillageRules.Food).Size.X > 0 && w.DepositRect.Size.X > 0 && w.TrainRect.Size.X == 0 && w.HistoryButtonRect.Size.X > 0;
            bool hint = w.QuickHintText.Contains("Shift+Klick") && w.QuickHintText.Contains("Strg+Klick");
            bool capLine = w.CapacityText.Contains("je Lebensmittel");
            await Shot(dir, "stocktabs_lager");
            w.Close();
            await Frames(3);
            p.RaiseBuildingUsed(tc);
            await Frames(3);
            bool remembered = w.IsOpen && w.Tab == VillageWindow.TabStock;
            bool sameSize = Math.Abs(rVillage.Size.Y - rStock.Size.Y) < 1.5f && Math.Abs(rVillage.Size.X - rStock.Size.X) < 1.5f;
            foreach (var (item, n) in extraIn) inv.Remove(item, Math.Min(n, inv.Count(item)));
            GD.Print(Inv($"[auto] stocktabs: tab Dorf {villageTab} {rVillage.Size.X:0}x{rVillage.Size.Y:0}, tab Lager {stockTab} {rStock.Size.X:0}x{rStock.Size.Y:0}, same size {sameSize}, hint {hint}, capacity line '{w.CapacityText}', remembered {remembered} ok={villageTab && stockTab && sameSize && hint && capLine && remembered}"));

            // 3) Shift+click: the whole stack; Ctrl+click: one item (real clicks on the inventory slot).
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Open(_session.Inventory);
            await Frames(3);
            inv.Remove(Apple, inv.Count(Apple));
            inv.Add(Apple, 6);
            await Frames(3);
            int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == Apple);
            int apples0 = store.Count(team, Apple);
            ModClick(_hud.Inventory.SlotControl(slot).GetGlobalRect().GetCenter(), shift: false, ctrl: true);
            await Frames(4);
            bool one = inv.Count(Apple) == 5 && store.Count(team, Apple) == apples0 + 1;
            ModClick(_hud.Inventory.SlotControl(slot).GetGlobalRect().GetCenter(), shift: true, ctrl: false);
            await Frames(4);
            bool stack = inv.Count(Apple) == 0 && store.Count(team, Apple) == apples0 + 6;
            await Shot(dir, "stocktabs_deposit");
            GD.Print($"[auto] stocktabs: Ctrl+click one apple {one}, Shift+click the stack {stack}, stockpile apples {apples0} -> {store.Count(team, Apple)}, inventory hint {_hud.Inventory.QuickMoveHint} ok={one && stack}");

            // 4) Amount steps snap to multiples ("Entnehmen" of apples: +10 → 10, +10 → 20, −5 → 15, +1 → 16, −10 → 10).
            _authority.VillageDeposit(team, Apple, 30);
            await Frames(2);
            Click(w.StockRowRect(VillageRules.Food).GetCenter()); // unfold the foods
            await Frames(3);
            if (!w.FoodExpanded) w.SetFoodExpanded(true);
            await Frames(3);
            Click(w.StockRowRect(Apple).GetCenter());
            await Frames(3);
            var steps = new List<string>();
            foreach (var label in new[] { "+10", "+10", "−5", "+1", "−10" })
            {
                Click(w.TakeAmountButtonRect(label).GetCenter());
                await Frames(2);
                steps.Add($"{label}→{w.TakeCount}");
            }
            string got = string.Join(" ", steps);
            GD.Print($"[auto] stocktabs: amount steps from 1: {got} ok={w.TakeKey == Apple && got == "+10→10 +10→20 −5→15 +1→16 −10→10"}");

            // 5) Every item kind in the stockpile: the window fits small screens on both tabs.
            foreach (var def in ItemDatabase.All)
                if (VillageRules.CanDeposit(def.Id) && store.Count(team, def.Id) <= 0) _authority.Village.Add(team, def.Id, 3);
            store.Raise(team);
            w.SetFoodExpanded(true);
            var fits = new List<string>();
            bool allFit = true;
            foreach (var size in new[] { new Vector2I(1280, 720), new Vector2I(1600, 900) })
            {
                window.Size = size;
                await Wait(0.6);
                var view = GetViewport().GetVisibleRect();
                foreach (var tab in new[] { VillageWindow.TabStock, VillageWindow.TabWork, VillageWindow.TabVillage })
                {
                    w.ShowTab(tab);
                    await Frames(4);
                    var r = w.PanelRect;
                    var ir = _hud.Inventory.PanelRect;
                    bool ok = UiScale.Fits(r, view) && (ir.Size.X <= 0 || !ir.Intersects(r));
                    allFit &= ok;
                    fits.Add(Inv($"{size.X}x{size.Y} {tab} {r.Size.X:0}x{r.Size.Y:0} at {r.Position.Y:0} fits {ok}"));
                    if (size.X == 1280) await Shot(dir, tab == VillageWindow.TabStock ? "stocktabs_full_1280" : tab == VillageWindow.TabWork ? "stocktabs_arbeit_1280" : "stocktabs_dorf_1280");
                }
            }
            w.ShowTab(VillageWindow.TabVillage);
            GD.Print($"[auto] stocktabs: {store.Of(team).Count} kinds in the stockpile; {string.Join("; ", fits)} ok={allFit}");

            // 6) The storehouse window (only the stockpile) at 1280×720.
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            w.Close();
            var lager = _session.Buildings.All.Where(b => b.Def == VillageRules.Storehouse && b.Construction == null && VillageRules.TeamOf(b) == team)
                .OrderBy(b => b.GetFootprint().DistanceTo(f.CenterX, f.CenterZ)).FirstOrDefault();
            if (lager == null)
            {
                var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
                _authority.VillageDeposit(team, Wood, 20);
                if (OpenGround(lagerDef, f.CenterX + 10, f.CenterZ + 10, half: 4, noUnits: true) is { } spot)
                {
                    int sx = (int)Math.Floor(spot.X), sz = (int)Math.Floor(spot.Z);
                    _world.TeleportPlayer(sx - 1.5, sz - 1.5);
                    await Wait(0.3);
                    _session.Actions.Send(new PlaceBuildingCommand(VillageRules.Storehouse, sx, sz, 0, 0));
                    await WaitFor(() => _session.Buildings.All.Any(b => b.Def == VillageRules.Storehouse && b.X == sx && b.Z == sz), 3);
                    lager = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.Storehouse && b.X == sx && b.Z == sz);
                    lagerId = lager?.Id ?? 0;
                    if (lager?.Construction != null) _authority.AddBuildWork(lager.Id, 1000);
                    await WaitFor(() => _session.Buildings.Get(lagerId)?.Construction == null, 3);
                }
            }
            if (lager != null)
            {
                var lf = lager.GetFootprint();
                _world.TeleportPlayer(lf.CenterX, lf.Z0 + lf.D + 1.0);
                await Wait(0.4);
                p.RaiseBuildingUsed(lager);
                await Frames(4);
                await Wait(0.3);
                var view = GetViewport().GetVisibleRect();
                var r = w.PanelRect;
                bool lagerOk = w.IsOpen && w.BuildingId == lager.Id && w.Tab == VillageWindow.TabStock && w.TabRect(VillageWindow.TabVillage).Size.X == 0 && w.HistoryButtonRect.Size.X > 0 && UiScale.Fits(r, view);
                await Shot(dir, "stocktabs_storehouse_1280");
                GD.Print(Inv($"[auto] stocktabs: storehouse #{lager.Id} window {r.Size.X:0}x{r.Size.Y:0} on {view.Size.X:0}x{view.Size.Y:0}, only the stockpile {w.Tab == VillageWindow.TabStock} ok={lagerOk}"));
                w.Close();
                await Frames(2);
                p.RaiseBuildingUsed(tc); // the storehouse does not change the remembered tab of the town centre
                await Frames(3);
                GD.Print($"[auto] stocktabs: town centre opens on the remembered tab {w.Tab} ok={w.Tab == VillageWindow.TabVillage}");
            }
            else GD.Print("[auto] stocktabs: no room for a storehouse ok=False");
        }
        finally
        {
            if (events != null) events.Visible = events0;
            VillageWindow.Find(_hud)?.Close();
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
            if (window.Size != oldSize)
            {
                window.Size = oldSize;
                await Wait(0.3);
            }
            if (lagerId != 0 && _session.Buildings.Get(lagerId) != null) _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(lagerId));
            foreach (var key in store.Of(team).Keys.ToList()) store.Set(team, key, 0, raise: false);
            foreach (var (key, n) in saved) store.Set(team, key, n, raise: false);
            store.Raise(team);
        }
    }

    void ModClick(Vector2 position, bool shift, bool ctrl)
    {
        var vp = GetViewport();
        vp.PushInput(new InputEventMouseMotion { Position = position, GlobalPosition = position });
        vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ShiftPressed = shift, CtrlPressed = ctrl, Position = position, GlobalPosition = position });
        vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, ShiftPressed = shift, CtrlPressed = ctrl, Position = position, GlobalPosition = position });
    }

    /// <summary>
    /// MP (group "stocktabs"): the client takes 5 apples out of the stockpile (granted by debug command), puts one
    /// back with Ctrl+click and the rest with Shift+click on the inventory slot (VillageDepositCommand with a slot),
    /// both checked on the mirror; the caps per food item agree with the authority's rules (no Nahrung cap).
    /// Prints "[mp] stocktabs: …".
    /// </summary>
    async Task MpStockTabs()
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        const string Apple = "item.apple";
        var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null)
            .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
        if (tc == null)
        {
            GD.Print("[mp] stocktabs: no town centre ok=False");
            return;
        }
        int g0 = store.Count(team, Apple);
        _session.Actions.Send(new DebugGrantCommand(Apple, 5));
        await WaitFor(() => !InGame || store.Count(team, Apple) >= g0 + 5, 8);
        if (!InGame) return;
        p.StartUsing(tc);
        await WaitFor(() => !InGame || VillageWindow.Find(_hud) is { IsOpen: true } vw && vw.BuildingId == tc.Id, 60);
        var w = VillageWindow.Find(_hud);
        if (!InGame || w == null || !w.IsOpen)
        {
            GD.Print("[mp] stocktabs: town centre window did not open ok=False");
            return;
        }
        await Wait(0.3);
        int inv0 = inv.Count(Apple);
        bool pressed = w.PressTake(Apple, 5);
        bool took = await WaitFor(() => !InGame || inv.Count(Apple) == inv0 + 5, 6);
        if (!InGame) return;
        int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == Apple);
        int stock1 = store.Count(team, Apple), have1 = inv.Count(Apple), n1 = inv[slot].Count;
        bool onePressed = w.PressDepositSlot(slot, 1);
        bool one = await WaitFor(() => !InGame || (store.Count(team, Apple) == stock1 + 1 && inv.Count(Apple) == have1 - 1), 6);
        if (!InGame) return;
        bool stackPressed = w.PressDepositSlot(slot, 0);
        bool stack = await WaitFor(() => !InGame || (store.Count(team, Apple) == stock1 + n1 && inv[slot].IsEmpty), 6);
        if (!InGame) return;
        int capApple = TechRules.StorageCapacity(_session.Buildings.All, _session.Tech, team, Apple);
        int capWood = TechRules.StorageCapacity(_session.Buildings.All, _session.Tech, team, "item.wood");
        bool caps = TechRules.StorageCapacity(_session.Buildings.All, _session.Tech, team, VillageRules.Food) == int.MaxValue && capApple < capWood;
        GD.Print(Inv($"[mp] stocktabs: took {pressed} {took}, slot {slot} ({n1}): Ctrl+click {onePressed} {one}, Shift+click {stackPressed} {stack}, stockpile item.apple={stock1} -> item.apple={store.Count(team, Apple)} , caps apple {capApple} wood {capWood} ok={pressed && took && onePressed && one && stackPressed && stack && caps}"));
        w.Close();
    }
}
