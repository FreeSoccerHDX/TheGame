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

// 0.42 (agent C, playtest "Gebäude-/Inventar-UI"): tour step "ui42c" and multiplayer step "ui42c".
// Code: MainResearchPerks.OpenClickedBuilding (far click walks), ClickCommands.HeroAt (Open), InventoryWindow.QuickMoveArea
// (drop on a building window), FuelSection (Sägewerk reserve), PlayerCharacter._Input (Shift as modifier), MainHud42.
public partial class Main
{
    /// <summary>
    /// Tour step "ui42c" (after workers, village): a left click on a far chest sends the hero there and opens it; a right
    /// click on the town centre opens its window and stores nothing; inventory slots dropped on the village window and on
    /// the chest window go in; the Sägewerk's "Mindestbestand Holz" by its window buttons; Shift held for a click does not
    /// toggle the sprint; the idle button sits in the top bar; tooltips after 0.1 s. Prints "[auto] ui42c: … ok=…".
    /// </summary>
    async Task TourUi42C(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Buildings;
        int team = VillageRules.LocalTeam;
        var tc = store?.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null);
        if (p == null || _authority == null || tc == null)
        {
            GD.Print("[auto] ui42c: setup ok=False");
            return;
        }
        var placed = new List<Building>();
        var rig = _world.Rig;
        bool toggle0 = GameSettings.Current.SprintToggle;
        try
        {
            CloseBuildingWindows();
            rig.SetFreeMode(false);
            _world.Units?.Select(null);
            await SetPerkForTest(ResearchPerks.MindControl, false);
            var tf = tc.GetFootprint();
            Building Put(string def, double x, double z)
            {
                var b = new Building { Def = def, X = (int)Math.Floor(x), Z = (int)Math.Floor(z), Team = team, Owner = GameSettings.Current.PlayerId };
                if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
                b = _authority.Buildings.Add(b);
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                placed.Add(b);
                return b;
            }

            // 1) Tooltips come after 0.1 s; the idle button is a symbol in the top bar.
            double delay = ProjectSettings.GetSetting("gui/timers/tooltip_delay_sec").AsDouble();
            var idle = _world.Units?.Panel?.IdleButton;
            bool idleBar = idle != null && idle.GetParent()?.Name == "PopulationBox" && idle.Icon != null && idle.TooltipText.StartsWith("Untätige Arbeiter");
            GD.Print(Inv($"[auto] ui42c: hud: tooltip delay {delay:0.00} s, idle button in the top bar {idleBar} ('{idle?.Text}'), bar '{_hud.Resources.Text.Split(" · Arbeiter").LastOrDefault()}' ok={Math.Abs(delay - 0.1) < 0.01 && idleBar && _hud.Resources.Text.Contains("Plätze ")}"));

            // 2) A left click on a far chest: the hero walks there and the window opens (no "Zu weit weg").
            var chestDef = BuildingDatabase.Get("building.chest");
            var spot = OpenGround(chestDef, tf.CenterX + 22, tf.CenterZ + 6, 6, 80, noUnits: true);
            var chest = Put(chestDef.Id, spot?.X ?? tf.CenterX + 22, spot?.Z ?? tf.CenterZ + 6);
            var cf = chest.GetFootprint();
            _world.TeleportPlayer(cf.CenterX - 16, cf.CenterZ);
            await Wait(0.5);
            bool far = !CanOpenHere(chest);
            bool handled = OpenClickedBuilding(chest);
            bool walking = p.UseTarget?.Id == chest.Id;
            bool opened = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == chest.Id, 20);
            GD.Print($"[auto] ui42c: far click: out of reach {far}, handled {handled}, hero walks {walking}, window opens on arrival {opened} ok={far && handled && walking && opened}");

            // 3) Drag and drop from the inventory onto the chest window (not onto a slot): in like Shift+click.
            _session.Inventory.Add("item.stone", 5);
            await Frames(3);
            int Slot(string item) => Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == item, -1);
            int inv0 = _session.Inventory.Count("item.stone"), from = Slot("item.stone"), inSlot = from >= 0 ? _session.Inventory[from].Count : 0;
            var chestRect = _hud.Storage.PanelRect;
            bool chestDrop = _hud.Storage.IsOpen && _hud.Inventory.TestDropAt(from, chestRect.Position + new Vector2(chestRect.Size.X * 0.5f, 12));
            bool chestGot = await WaitFor(() => _hud.Storage.ItemCount("item.stone") >= inSlot && _session.Inventory.Count("item.stone") == inv0 - inSlot, 4);
            CloseBuildingWindows();

            // 4) A right click on the town centre: the hero walks there, its window opens, nothing goes in by itself.
            _world.TeleportPlayer(tf.CenterX + 14, tf.CenterZ + 3);
            await Wait(0.5);
            _session.Inventory.Add("item.stone", 4);
            // Earlier steps can leave the stone store full (r42a: 400 of 400) and a full store refuses the drop: make room.
            int stoneCap = _authority.StorageCapacity(team, "item.stone");
            if (stoneCap != int.MaxValue && _session.Village.Count(team, "item.stone") > stoneCap - 20)
                _session.Village.Take(team, "item.stone", _session.Village.Count(team, "item.stone") - Math.Max(0, stoneCap - 20));
            await Frames(2);
            int carried = _session.Inventory.Count("item.stone"), stock0 = _session.Village.Count(team, "item.stone");
            var command = p.CommandAt(tc);
            bool sent = p.StartUsing(tc);
            bool vwOpen = await WaitFor(() => VillageWindow.Find(_hud)?.IsOpen == true, 20);
            await Wait(0.5);
            bool kept = _session.Inventory.Count("item.stone") == carried; // the stock may grow meanwhile (stone workers)
            GD.Print($"[auto] ui42c: right click on the town centre: command {command}, window {vwOpen}, inventory {carried} -> {_session.Inventory.Count("item.stone")}, stock {stock0} -> {_session.Village.Count(team, "item.stone")} ok={command == ClickCommand.Open && sent && vwOpen && kept}");

            // 5) ... and an inventory slot dropped on the village window goes into the stockpile.
            var vw = VillageWindow.Find(_hud);
            var vr = vw?.PanelRect ?? new Rect2();
            int inv1 = _session.Inventory.Count("item.stone"), from1 = Slot("item.stone"), slot1 = from1 >= 0 ? _session.Inventory[from1].Count : 0;
            bool villageDrop = vw?.IsOpen == true && _hud.Inventory.TestDropAt(from1, vr.Position + new Vector2(vr.Size.X * 0.5f, 14));
            bool stored = await WaitFor(() => _session.Village.Count(team, "item.stone") >= stock0 + slot1 && _session.Inventory.Count("item.stone") == inv1 - slot1, 4);
            bool hint = vw?.IsOpen == true && _hud.Inventory.QuickMoveArea != null;
            GD.Print($"[auto] ui42c: drop on windows: chest {chestDrop} got {chestGot}, village window {villageDrop} stored {stored}, area hooked {hint} ok={chestDrop && chestGot && inSlot > 0 && villageDrop && stored && slot1 > 0 && hint}");
            await Shot(dir, "ui42c_village");
            CloseBuildingWindows();

            // 6) Sägewerk: "Mindestbestand Holz" in its window (+ twice = 50), back from the authority.
            var sawDef = BuildingDatabase.Get(SawmillRules.Sawmill);
            var sawSpot = OpenGround(sawDef, tf.CenterX - 20, tf.CenterZ + 12, 10, 120, noUnits: true);
            var saw = Put(sawDef.Id, sawSpot?.X ?? tf.CenterX - 20, sawSpot?.Z ?? tf.CenterZ + 12);
            var sf = saw.GetFootprint();
            _world.TeleportPlayer(sf.CenterX, sf.Z0 - 2.0);
            await Wait(0.5);
            UseBuildingNow(_session.Buildings.Get(saw.Id));
            bool sec = await WaitFor(() => FuelSection.Last is { Visible: true } s && s.BuildingId == saw.Id, 4);
            var fs = FuelSection.Last;
            int r0 = SmeltRules.ReserveOf(_session.Buildings.Get(saw.Id));
            if (sec)
            {
                fs.MoreButton.EmitSignal(BaseButton.SignalName.Pressed);
                await WaitFor(() => SmeltRules.ReserveOf(_session.Buildings.Get(saw.Id)) == r0 + SmeltRules.ReserveStep, 4);
                fs.MoreButton.EmitSignal(BaseButton.SignalName.Pressed);
            }
            bool reserve = await WaitFor(() => SmeltRules.ReserveOf(_authority.Buildings.Get(saw.Id)) == r0 + 2 * SmeltRules.ReserveStep
                                               && SmeltRules.ReserveOf(_session.Buildings.Get(saw.Id)) == r0 + 2 * SmeltRules.ReserveStep, 4);
            await Frames(3);
            string text = fs?.ReserveText ?? "";
            await Shot(dir, "ui42c_sawmill");
            GD.Print($"[auto] ui42c: sawmill reserve: section {sec} (fuels shown {fs?.FuelsShown}), {r0} -> {SmeltRules.ReserveOf(_session.Buildings.Get(saw.Id))} '{text}' ok={sec && fs?.FuelsShown == false && reserve && text.Contains("Mindestbestand Holz: " + (r0 + 2 * SmeltRules.ReserveStep))}");
            CloseBuildingWindows();

            // 7) Sprint "Umschalten": Shift held for a click is no toggle; a plain tap still is.
            GameSettings.Current.SprintToggle = true;
            bool latched0 = p.SprintLatched;
            var vp = GetViewport();
            vp.PushInput(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = true });
            vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(20, 20), ShiftPressed = true });
            vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(20, 20), ShiftPressed = true });
            vp.PushInput(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = false });
            await Frames(2);
            bool modifier = p.SprintLatched == latched0;
            PressKey(Key.Shift);
            await Frames(2);
            bool tapped = p.SprintLatched != latched0;
            if (p.SprintLatched != latched0) p.ToggleSprint();
            GD.Print($"[auto] ui42c: sprint toggle: Shift+click leaves it {modifier}, a tap toggles {tapped} ok={modifier && tapped}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] ui42c: exception {e.Message} ok=False");
        }
        finally
        {
            GameSettings.Current.SprintToggle = toggle0;
            CloseBuildingWindows();
            foreach (var b in placed)
                if (_authority.Buildings.Get(b.Id) != null)
                {
                    _authority.Buildings.Remove(b.Id);
                    _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
                }
        }
    }

    /// <summary>
    /// Multiplayer step "ui42c" (role "a"): the client sets the Sägewerk's reserve (BuildingSettingsCommand, back from the
    /// server); drops a stone on her chest window (StorageTransfer through the server); a right click on her town centre
    /// opens it and stores nothing. Prints "[mp] ui42c: … ok=…".
    /// </summary>
    async Task MpUi42C()
    {
        try
        {
            var p = _world.Player;
            int team = VillageRules.LocalTeam;
            // a) Sägewerk reserve.
            var sawDef = BuildingDatabase.Get(SawmillRules.Sawmill);
            if (Spot38(sawDef, (int)Math.Floor(p.WorldX) + 8, (int)Math.Floor(p.WorldZ) - 10) is not { } s)
            {
                GD.Print("[mp] ui42c: sawmill: no free spot ok=False");
                return;
            }
            _session.Actions.Send(new DebugTroopsCommand("building", sawDef.Id, s.X, s.Z));
            Building Saw() => _session.Buildings.All.FirstOrDefault(b => b.Def == sawDef.Id && b.X == s.X && b.Z == s.Z);
            await WaitFor(() => !InGame || Saw() != null, 8);
            if (!InGame) return;
            long sawId = Saw()?.Id ?? 0;
            _session.Actions.Send(new BuildingSettingsCommand(sawId, WoodReserve: 60));
            bool reserve = await WaitFor(() => !InGame || Saw() is { } b && SmeltRules.ReserveOf(b) == 60, 8);
            if (!InGame) return;
            GD.Print($"[mp] ui42c: sawmill #{sawId} reserve 60 back from the server {reserve} ok={sawId != 0 && reserve}");

            // b) A stone dropped on her chest window goes in through the server.
            var chestDef = BuildingDatabase.Get("building.chest");
            foreach (var c in chestDef.Cost)
                if (_session.Inventory.Count(c.Item) < c.Amount) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount - _session.Inventory.Count(c.Item)));
            _session.Actions.Send(new DebugHeroItemsCommand("item.stone", 6));
            await WaitFor(() => !InGame || chestDef.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount) && _session.Inventory.Count("item.stone") >= 6, 8);
            if (!InGame) return;
            var chest = await MpPlace(chestDef);
            if (chest == null)
            {
                GD.Print("[mp] ui42c: drop: no chest ok=False");
                return;
            }
            p.WalkToAndOpen(chest);
            bool open = await WaitFor(() => !InGame || _hud.Storage.IsOpen && _hud.Storage.BuildingId == chest.Id, 20);
            if (!InGame) return;
            await Frames(3);
            int stone0 = _session.Inventory.Count("item.stone");
            int slot = Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == "item.stone", -1);
            int inSlot = slot >= 0 ? _session.Inventory[slot].Count : 0;
            var r = _hud.Storage.PanelRect;
            bool dropped = open && _hud.Inventory.TestDropAt(slot, r.Position + new Vector2(r.Size.X * 0.5f, 12));
            bool arrived = await WaitFor(() => !InGame || (_session.Buildings.Get(chest.Id)?.Storage?.Where(e => e?.Item == "item.stone").Sum(e => e.Count) ?? 0) >= inSlot
                                                         && _session.Inventory.Count("item.stone") == stone0 - inSlot, 8);
            if (!InGame) return;
            GD.Print($"[mp] ui42c: drop: chest #{chest.Id} window {open}, dropped {dropped}, {inSlot} stone in the chest through the server {arrived} ok={open && dropped && arrived && inSlot > 0}");
            CloseBuildingWindows();

            // c) A right click on her town centre opens its window; nothing goes into the stockpile.
            var tc = _session.Buildings.All.Where(b => VillageRules.IsDropOff(BuildingDatabase.Get(b.Def)) && VillageRules.TeamOf(b) == team && b.Construction == null)
                .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
            if (tc == null)
            {
                GD.Print("[mp] ui42c: right click: no store ok=False");
                return;
            }
            _session.Actions.Send(new DebugHeroItemsCommand("item.stone", 3));
            await WaitFor(() => !InGame || _session.Inventory.Count("item.stone") >= 3, 6);
            int carried = _session.Inventory.Count("item.stone"), stock0 = _session.Village.Count(team, "item.stone");
            var command = p.CommandAt(tc);
            p.StartUsing(tc);
            bool vw = await WaitFor(() => !InGame || VillageWindow.Find(_hud)?.IsOpen == true, 90);
            if (!InGame) return;
            await Wait(1.5);
            bool kept = _session.Inventory.Count("item.stone") == carried && _session.Village.Count(team, "item.stone") == stock0;
            GD.Print($"[mp] ui42c: right click: {BuildingDatabase.Get(tc.Def)?.Name} #{tc.Id} command {command}, window {vw}, inventory {carried} -> {_session.Inventory.Count("item.stone")}, stock {stock0} -> {_session.Village.Count(team, "item.stone")} ok={command == ClickCommand.Open && vw && kept}");
            CloseBuildingWindows();
        }
        catch (Exception e)
        {
            GD.Print($"[mp] ui42c: exception {e.Message} ok=False");
        }
    }
}
