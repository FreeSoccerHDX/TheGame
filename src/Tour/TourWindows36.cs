using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.36 (agent E) windows and selection: single-player tour step "windows36" and multiplayer step (group "windows36",
// tools/mp_test.ps1). Code: src/UI/HeroInventoryDock.cs, CharacterWindow.Dock.cs, BuildingSections36.cs,
// src/World/UnitControlVillagers.cs, AreaOverlay.cs, src/Net/GameAuthority.Occupants.cs, src/Game/WorkerGive.cs.
public partial class Main
{
    /// <summary>
    /// Tour step "windows36" (list workers,village before it): the combined inventory/hero window on E (docked side by
    /// side, folding the hero half, K unbound, "windows36_combined" also at 1280×720), a rune dragged onto its slot
    /// (outlined), items into a selected worker (Shift+click: only food and tools, only what fits; "windows36_give"),
    /// "," through all villagers incl. one asleep in a house, the house window with "Rausholen" ("windows36_occupants"),
    /// and the forester's "Arbeitsbereich verschieben" in its window with the top-down view ("windows36_area").
    /// Prints "[auto] windows36: … ok=…".
    /// </summary>
    async Task TourWindows36(string dir)
    {
        var p = _world?.Player;
        var dock = HeroInventoryDock.Find(_hud);
        var hero = CharacterWindow.Find(_hud);
        var units = _world?.Units;
        if (p == null || _authority == null || dock == null || hero == null || units == null)
        {
            GD.Print("[auto] windows36: setup ok=False (no player, authority, dock or unit view)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var placed = new List<Building>();
        var spawned = new List<long>();
        void CloseAll()
        {
            dock.CloseAll();
            _hud.Storage.Close();
            _hud.Crafting.Close();
            if (menu.IsOpen) menu.Close();
            hero.Close();
        }
        CloseAll();
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        bool collapsed0 = HeroInventoryDock.Collapsed;
        try
        {
            // 1) The combined window on E.
            HeroInventoryDock.Collapsed = false;
            bool kUnbound = InputMap.ActionGetEvents("toggle_character").Count == 0;
            bool commaBound = InputMap.ActionGetEvents("select_next_villager").Count > 0;
            dock.Toggle();
            await Wait(0.5);
            var inv = _hud.Inventory;
            var invRect = inv.PanelRect;
            var heroRect = hero.PanelRect;
            // 0.38: the inventory keeps its place at the right edge (InventoryAnchor), the hero half stands left of it.
            bool docked = inv.IsOpen && inv.Docked && dock.HeroShown && heroRect.End.X <= invRect.Position.X + 0.5f
                          && Math.Abs(invRect.Position.Y - heroRect.Position.Y) < 1 && Math.Abs(invRect.Size.Y - heroRect.Size.Y) < 2
                          && heroRect.Position.X >= -0.5f && invRect.End.X <= GetViewport().GetVisibleRect().Size.X + 0.5f;
            string button = inv.HeroButtonText;
            await Shot(dir, "windows36_combined");
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.6);
            invRect = inv.PanelRect;
            heroRect = hero.PanelRect;
            bool fits720 = heroRect.End.X <= invRect.Position.X + 0.5f && invRect.End.X <= GetViewport().GetVisibleRect().Size.X + 0.5f && heroRect.Position.X >= 0;
            await Shot(dir, "windows36_combined_720p");
            window.Size = oldSize;
            await Wait(0.4);
            dock.ToggleCollapsed();
            await Wait(0.3);
            bool folded = inv.IsOpen && !inv.Docked && !hero.IsOpen && inv.HeroButtonText.Contains('▸');
            await Shot(dir, "windows36_folded");
            dock.ToggleCollapsed();
            await Wait(0.3);
            bool unfolded = dock.HeroShown && inv.Docked;
            hero.Close(); // × of the hero half closes both
            await Wait(0.2);
            bool bothClosed = !inv.IsOpen && !hero.IsOpen;
            GD.Print($"[auto] windows36: combined window: K unbound {kUnbound}, ',' bound {commaBound}, side by side {docked} (inventory {invRect}, hero {heroRect}), button '{button}', fits 1280x720 {fits720}, fold {folded}, unfold {unfolded}, × closes both {bothClosed} ok={kUnbound && commaBound && docked && fits720 && folded && unfolded && bothClosed}");

            // 2) A rune dragged onto a free rune slot lights up there.
            string rune = RuneDatabase.All.FirstOrDefault()?.Item;
            bool runeOk = false;
            if (rune != null)
            {
                var slots = _session.Runes?.Slots ?? new List<string>();
                int free = Enumerable.Range(0, RuneRules.SlotCount).FirstOrDefault(i => i >= slots.Count || slots[i] == null, -1);
                if (free < 0)
                {
                    _session.Actions.Send(new UnsocketRuneCommand(0));
                    await WaitFor(() => _session.Runes.Slots.Count == 0 || _session.Runes.Slots[0] == null, 3);
                    free = 0;
                }
                _session.Inventory.Add(rune, 1);
                dock.Toggle();
                await Wait(0.4);
                hero.ShowFor(rune);
                await Wait(0.3);
                int bag = Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == rune, -1);
                var targets = hero.DropTargetsFor(rune);
                bool onlyRunes = targets.Count > 0 && targets.All(t => t.StartsWith("rune"));
                bool dropped = hero.DropOn("rune" + free, bag);
                bool socketed = await WaitFor(() => _session.Runes.Slots.Count > free && _session.Runes.Slots[free] == rune, 3);
                await Wait(0.2);
                bool lit = hero.Flashing.Contains("rune" + free);
                await Shot(dir, "windows36_rune");
                runeOk = onlyRunes && dropped && socketed && lit;
                GD.Print($"[auto] windows36: rune drag: targets [{string.Join(",", targets)}], dropped on slot {free + 1} {dropped}, socketed {socketed}, outlined {lit} ok={runeOk}");
                _session.Actions.Send(new UnsocketRuneCommand(free));
                await WaitFor(() => _session.Runes.Slots.Count <= free || _session.Runes.Slots[free] == null, 3);
                _session.Inventory.Remove(rune, 1);
                CloseAll();
            }
            else GD.Print("[auto] windows36: rune drag: no rune defined ok=False");

            // Ground for a house and a forester near the hero.
            var houseDef = BuildingDatabase.Get(VillageRules.House);
            var foresterDef = BuildingDatabase.Get(FoodRules.Forester);
            var open = OpenGround(foresterDef, p.WorldX + 16, p.WorldZ - 6, 12, 180, noUnits: true);
            if (open is not { } o)
            {
                GD.Print("[auto] windows36: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(o.X), oz = (int)Math.Floor(o.Z);
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 100);
            _authority.VillageDeposit(team, "item.planks", 60);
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
                var b = _session.Buildings.All.FirstOrDefault(q => q.Def == def.Id && q.X == x && q.Z == z);
                if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                if (b != null) placed.Add(b);
                await WaitFor(() => b == null || _session.Buildings.Get(b.Id)?.Construction == null, 3);
                return b;
            }

            // 3) Items into a selected worker: Shift+click in the inventory, only what fits, only food and tools.
            var house = await Place(houseDef, ox - 8, oz - 4);
            if (house == null)
            {
                GD.Print($"[auto] windows36: house not placed at {ox - 8},{oz - 4} ok=False");
                return;
            }
            var hf = house.GetFootprint();
            _world.TeleportPlayer(hf.X1 + 2.5, hf.Z0 - 2.5);
            await Frames(3);
            long giftId = _authority.SpawnWorker(team, p.WorldX + 1.5, p.WorldZ + 0.5);
            spawned.Add(giftId);
            await Frames(3);
            units.SelectOnly(giftId);
            _session.Inventory.Add("item.bread", 20);
            _session.Inventory.Add("item.stone", 5);
            HeroInventoryDock.Collapsed = true; // items only, the selection panel stays free for dragging
            dock.Toggle();
            await Wait(0.4);
            int breadSlot = Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == "item.bread", -1);
            int stoneSlot = Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == "item.stone", -1);
            int bread0 = _session.Inventory.Count("item.bread"), stone0 = _session.Inventory.Count("item.stone");
            bool handled = inv.QuickMoveSlot(breadSlot);
            var gift = _authority.Units.Get(giftId);
            bool fed = await WaitFor(() => gift.FoodItem == "item.bread" && gift.FoodCount == WorkerFoodRules.SlotCapacity("item.bread"), 3);
            await Frames(3);
            bool onlyFits = _session.Inventory.Count("item.bread") == bread0 - WorkerFoodRules.SlotCapacity("item.bread");
            inv.QuickMoveSlot(stoneSlot);
            await Wait(0.3);
            bool stoneStays = _session.Inventory.Count("item.stone") == stone0 && gift.Carry == null;
            var dropRect = units.Panel.WorkerDropRect;
            bool dropTarget = dropRect.Size.X > 0 && units.OverWorkerPanel(dropRect.GetCenter());
            await Shot(dir, "windows36_give");
            GD.Print($"[auto] windows36: give to worker: shift+click handled {handled}, bread in his slot {fed} ({gift.FoodCount}), only what fits {onlyFits}, stone refused {stoneStays}, selection panel is a drop target {dropTarget} ok={handled && fed && onlyFits && stoneStays && dropTarget}");
            _session.Inventory.Remove("item.bread", _session.Inventory.Count("item.bread") - Math.Max(0, bread0 - 20));
            _session.Inventory.Remove("item.stone", 5);
            CloseAll();
            HeroInventoryDock.Collapsed = false;

            // 4) "," through every villager, also one asleep in the house; the house window lists him with "Rausholen".
            long sleeperId = _authority.SpawnWorker(team, hf.X1 + 1.5, hf.Z0 - 1.0);
            spawned.Add(sleeperId);
            var sleeper = _authority.Units.Get(sleeperId);
            bool sent = _authority.GoHome(sleeper);
            bool asleep = await WaitFor(() => sleeper.Home == house.Id && sleeper.Activity == UnitActivity.Inside, 15);
            await Frames(4);
            int count = _session.Units.All.Count(u => u.Team == team && (u.Kind == UnitRules.Worker || MilitaryRules.IsSoldier(u)));
            bool reached = false;
            for (int i = 0; i < count + 1 && !reached; i++)
            {
                units.SelectNextVillager();
                reached = units.Selected.Count == 1 && units.Selected.First() == sleeperId;
            }
            await Wait(0.4);
            bool panned = rig.LookingAway;
            string title = units.Panel.PanelText;
            _world.TeleportPlayer(hf.X1 + 1.5, hf.Z0 - 1.5);
            rig.ReturnToHero();
            await Frames(3);
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Open(_session.Inventory);
            _hud.Storage.Open(house.Id);
            await Wait(0.6);
            var occ = OccupantsSection.Last;
            bool listed = _hud.Storage.IsOpen && occ != null && occ.Visible && occ.BuildingId == house.Id && occ.Listed.Contains(sleeperId);
            await Shot(dir, "windows36_occupants");
            occ?.KickButton(sleeperId)?.EmitSignal(BaseButton.SignalName.Pressed);
            bool outside = await WaitFor(() => sleeper.Activity != UnitActivity.Inside && sleeper.Home == 0, 3);
            bool selected = units.Selected.Count == 1 && units.Selected.First() == sleeperId;
            await Wait(8);
            bool waits = sleeper.Order == UnitOrder.Idle && !sleeper.Auto;
            GD.Print($"[auto] windows36: villagers: ',' reaches the sleeper {reached} (of {count}, panel '{title}'), camera pans {panned}; house window lists him {listed} (sent {sent}, asleep {asleep}), Rausholen: out {outside}, selected {selected}, still waiting for orders after 8 s {waits} ok={sent && asleep && reached && panned && listed && outside && selected && waits}");
            CloseAll();

            // 5) "Arbeitsbereich verschieben" in the forester's window: top-down view, windows closed, all back afterwards.
            var forester = await Place(foresterDef, ox + 2, oz - 4);
            if (forester == null)
            {
                GD.Print("[auto] windows36: forester not placed ok=False");
                return;
            }
            var ff = forester.GetFootprint();
            _world.TeleportPlayer(ff.CenterX, ff.Z0 - 1.5);
            await Frames(3);
            rig.ZoomTo(30f, 50f);
            await Wait(0.5);
            float pitch0 = rig.TargetPitch, dist0 = rig.TargetDistance;
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Open(_session.Inventory);
            _hud.Storage.Open(forester.Id);
            await Wait(0.6);
            var area = WorkAreaSection.Last;
            var overlay = AreaOverlay.Current;
            bool inWindow = area != null && area.Visible && area.BuildingId == forester.Id && area.MoveButton.IsVisibleInTree() && overlay != null && !overlay.HintShown;
            await Shot(dir, "windows36_area_window");
            Input.WarpMouse(GetViewport().GetVisibleRect().Size * 0.5f); // a real click comes from the window, not the screen edge (edge panning)
            area?.MoveButton.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(1.0);
            bool topDown = overlay != null && overlay.Choosing && overlay.Moving == forester.Id && rig.FreeMode && rig.Pitch > CameraRig.MaxPitch + 2
                           && !_hud.Inventory.IsOpen && !_hud.Storage.IsOpen && overlay.HintShown;
            await Shot(dir, "windows36_area");
            double tx = ff.CenterX + 6, tz = ff.CenterZ + 3;
            overlay?.CommitMove(tx, tz);
            bool moved = await WaitFor(() => forester.Food?.AreaSet == true, 3);
            await Wait(0.8);
            bool restored = overlay != null && !overlay.Choosing && !rig.FreeMode && Math.Abs(rig.TargetPitch - pitch0) < 0.5f && Math.Abs(rig.TargetDistance - dist0) < 0.5f
                            && _hud.Inventory.IsOpen && _hud.Storage.IsOpen && _hud.Storage.BuildingId == forester.Id;
            GD.Print($"[auto] windows36: work area: button in the forester window {inWindow}, top-down with windows closed {topDown} (pitch {rig.Pitch:0}), area moved {moved}, camera and windows back {restored} ok={inWindow && topDown && moved && restored}");
            _session.Actions.Send(new SetWorkAreaCommand(forester.Id, 0, 0, true));
            CloseAll();
        }
        catch (Exception e)
        {
            GD.Print($"[auto] windows36: failed {e} ok=False");
        }
        finally
        {
            HeroInventoryDock.Collapsed = collapsed0;
            AreaOverlay.Current?.CancelMove();
            CloseAll();
            foreach (var id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed)
                if (_session.Buildings.Get(b.Id) != null) menu.RemoveBuilding(b);
            await Frames(3);
        }
    }

    /// <summary>0.36: what K did in the older tour steps: opens the combined window with the hero half, or closes it.</summary>
    void PressHeroKey()
    {
        var dock = HeroInventoryDock.Find(_hud);
        if (dock == null) return;
        if (dock.HeroShown) dock.CloseAll();
        else
        {
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            dock.ToggleHero();
        }
    }

    /// <summary>
    /// MP step "windows36" (role a, tools/mp_test.ps1 group "windows36"): the client gives bread to its own worker
    /// (WorkerGiveCommand: only what fits arrives in the food slot, the stone stays) and takes a worker sent to sleep
    /// out of a house (KickOutCommand: the mirror sees him outside, idle). Prints "[mp] windows36: … ok=…".
    /// </summary>
    async Task MpWindows36()
    {
        try
        {
            var p = _world.Player;
            _session.Actions.Send(new DebugHeroItemsCommand("item.bread", 20));
            _session.Actions.Send(new DebugHeroItemsCommand("item.stone", 3));
            await WaitFor(() => !InGame || _session.Inventory.Count("item.bread") >= 20 && _session.Inventory.Count("item.stone") >= 3, 8);
            if (!InGame) return;
            var before = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 1.5, p.WorldZ + 0.5));
            bool spawned = await WaitFor(() => !InGame || _session.Units.All.Any(u => !before.Contains(u.Id) && u.Kind == UnitRules.Worker), 8);
            if (!InGame) return;
            var w = _session.Units.All.FirstOrDefault(u => !before.Contains(u.Id) && u.Kind == UnitRules.Worker);
            if (w == null)
            {
                GD.Print("[mp] windows36: no worker spawned ok=False");
                return;
            }
            int Slot(string item) => Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == item, -1);
            int bread0 = _session.Inventory.Count("item.bread"), stone0 = _session.Inventory.Count("item.stone");
            _session.Actions.Send(new WorkerGiveCommand(w.Id, Slot("item.bread")));
            int cap = WorkerFoodRules.SlotCapacity("item.bread");
            bool fed = await WaitFor(() => !InGame || _session.Units.Get(w.Id)?.FoodCount == cap, 6);
            bool fits = await WaitFor(() => !InGame || _session.Inventory.Count("item.bread") == bread0 - cap, 4);
            _session.Actions.Send(new WorkerGiveCommand(w.Id, Slot("item.stone")));
            await Wait(0.8);
            bool stone = _session.Inventory.Count("item.stone") == stone0 && _session.Units.Get(w.Id)?.Carry == null;
            GD.Print($"[mp] windows36: give: worker #{w.Id} spawned {spawned}, bread in his slot {fed} ({_session.Units.Get(w.Id)?.FoodCount}/{cap}), inventory {bread0} -> {_session.Inventory.Count("item.bread")} {fits}, stone refused {stone} ok={spawned && fed && fits && stone}");
            _session.Actions.Send(new WorkerFoodCommand(w.Id, "item.bread", -cap));
            _session.Actions.Send(new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Idle, 0, 0));

            // "Rausholen": the worker lies asleep in a chest of the client (test command), the client takes him out.
            var chestDef = BuildingDatabase.Get("building.chest");
            foreach (var c in chestDef.Cost)
                if (_session.Inventory.Count(c.Item) < c.Amount) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount - _session.Inventory.Count(c.Item)));
            await WaitFor(() => !InGame || chestDef.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount), 8);
            if (!InGame) return;
            var chest = await MpPlace(chestDef);
            if (chest == null)
            {
                GD.Print("[mp] windows36: chest not placed ok=False");
                return;
            }
            _session.Actions.Send(new DebugOccupantCommand(w.Id, chest.Id));
            bool inside = await WaitFor(() => !InGame || OccupantRules.IsInside(_session.Units.Get(w.Id), chest.Id), 6);
            bool listed = OccupantRules.Inside(_session.Units.All, chest.Id).Any(u => u.Id == w.Id);
            _session.Actions.Send(new KickOutCommand(chest.Id, w.Id));
            bool outside = await WaitFor(() => !InGame || _session.Units.Get(w.Id) is { } m && m.Activity != UnitActivity.Inside && m.Home == 0 && m.Order == UnitOrder.Idle, 6);
            GD.Print($"[mp] windows36: Rausholen: worker #{w.Id} inside chest #{chest.Id} on the client {inside}, listed {listed}, out and idle after KickOutCommand {outside} ok={inside && listed && outside}");
            _session.Actions.Send(new RemoveBuildingCommand(chest.Id));
            await WaitFor(() => !InGame || _session.Buildings.Get(chest.Id) == null, 5);
        }
        catch (Exception e)
        {
            GD.Print($"[mp] windows36: failed {e.Message} ok=False");
        }
    }
}
