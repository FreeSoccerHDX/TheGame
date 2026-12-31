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

// 0.49 windows: the inventory opens only where things are moved, one order in every building window, the chest's buttons,
// "Alles einlagern" with the own provisions, questions before war and deleting, amounts of troops, names on the map.
public partial class Main
{
    /// <summary>0.49 (tests): closes the inventory and the building windows (they no longer hang on the inventory).</summary>
    void CloseWindows49()
    {
        _hud.Inventory.Close();
        _hud.Storage.Close();
        VillageWindow.Find(_hud)?.Close();
    }

    /// <summary>0.49 (tests): presses the red button of the question that is open; false = there is none.</summary>
    async Task<bool> Confirm49()
    {
        await Frames(3);
        if (ConfirmPanel.Find(_hud) is not { IsOpen: true } ask) return false;
        Click(ask.Yes.GetGlobalRect().GetCenter());
        await Frames(3);
        return !ask.IsOpen;
    }

    /// <summary>All parts of a window lie on the screen and below the resource bar.</summary>
    bool OnScreen49(Rect2 r) => r.Size.X > 0 && r.Position.X >= 0 && r.Position.Y >= Math.Min(_hud.Resources.PanelRect.End.Y, 60) && r.End.X <= GetViewport().GetVisibleRect().Size.X && r.End.Y <= GetViewport().GetVisibleRect().Size.Y;

    /// <summary>0.54: a window and the inventory beside it: both completely on the screen, apart, no HUD part drawn over them.</summary>
    bool PairOk54(Rect2 window)
    {
        var view = GetViewport().GetVisibleRect();
        var bag = _hud.Inventory.PanelRect;
        return window.Size.X > 0 && bag.Size.X > 0 && UiScale.Fits(window, view) && UiScale.Fits(bag, view) && !window.Intersects(bag)
            && HudOrder.PartsOverWindows(_hud).Count == 0 && _hud.Feed.GetIndex() < _hud.Inventory.GetIndex();
    }

    async Task TourWindows49(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var store = _session?.Village;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.DefaultTeam);
        if (p == null || inv == null || store == null || tc == null)
        {
            GD.Print("[auto] windows49: setup ok=False (no player, authority or town centre)");
            return;
        }
        const string Wood = "item.wood", Stone = "item.stone", Bread = "item.bread";
        var window = GetWindow();
        var oldSize = window.Size;
        bool keep0 = GameSettings.Current.KeepProvisions;
        var before = new Inventory(inv.SlotCount);
        before.LoadData(inv.ToData());
        var made = new List<long>();
        var events = EventPanel.Find(_hud);
        bool events0 = events?.Visible ?? false;
        if (events != null) events.Visible = false;
        async Task<Building> Put(string id, int ox, int oz)
        {
            if (Spot38(BuildingDatabase.Get(id), (int)Math.Floor(p.WorldX) + ox, (int)Math.Floor(p.WorldZ) + oz, 2, 2) is not { } s) return null;
            if (BuildingDatabase.Get(id).StorageSlots > 0) // the test command only knows work buildings
            {
                var box = SpawnNow45(id, s.X, s.Z, null);
                if (box != null) made.Add(box.Id);
                return box;
            }
            _session.Actions.Send(new DebugTroopsCommand("building", id, s.X, s.Z));
            Building At() => _session.Buildings.All.FirstOrDefault(b => b.Def == id && b.X == s.X && b.Z == s.Z);
            await WaitFor(() => At() != null, 5);
            if (At() is { } b) made.Add(b.Id);
            return At();
        }
        void Near(Building b)
        {
            var f = b.GetFootprint();
            _world.TeleportPlayer(f.CenterX, f.Z1 + 1.5);
        }
        try
        {
            _authority.Clock.TotalHours = Math.Floor(_authority.Clock.TotalHours / 24) * 24 + 12;
            CloseWindows49();
            GameSettings.Current.KeepProvisions = true;
            var chest = await Put("building.chest", 4, 4);
            var saw = await Put("building.sawmill", 9, -7);
            var barracks = await Put(MilitaryRules.Barracks, -12, -8);
            if (chest == null || saw == null || barracks == null)
            {
                GD.Print($"[auto] windows49: setup ok=False (chest {chest != null}, sawmill {saw != null}, barracks {barracks != null})");
                return;
            }
            inv.LoadData(new List<SlotData>());
            inv.Add(Wood, 30);
            inv.Add(Stone, 12);
            inv.Add(Bread, 5);

            // 1) The inventory comes with the chest and goes with it; at a workplace it is a button.
            Near(chest);
            await Frames(3);
            OpenBuildingWindow(chest, BuildingDatabase.Get(chest.Def));
            await Wait(0.3);
            bool withChest = _hud.Storage.IsOpen && _hud.Inventory.IsOpen && PairOk54(_hud.Storage.PanelRect);
            _hud.Storage.Close();
            await Frames(3);
            bool gone = !_hud.Inventory.IsOpen;
            Near(saw);
            await Frames(3);
            OpenBuildingWindow(saw, BuildingDatabase.Get(saw.Def));
            await Wait(0.4);
            bool alone = _hud.Storage.IsOpen && !_hud.Inventory.IsOpen;
            var parts = _hud.Storage.ShownParts;
            int At(string part) => parts.IndexOf(part);
            bool order = At("Workplace") == 0 && (At("Upgrade") < 0 || At("Upgrade") >= parts.Count - 2);
            bool fits = OnScreen49(_hud.Storage.PanelRect);
            await Shot(dir, "windows49_sawmill");
            Click(_hud.Storage.InventoryButton.GetGlobalRect().GetCenter());
            await Wait(0.3);
            bool byButton = _hud.Inventory.IsOpen && _hud.Storage.IsOpen && PairOk54(_hud.Storage.PanelRect);
            _hud.Inventory.Close();
            await Frames(3);
            bool stays = _hud.Storage.IsOpen;
            GD.Print($"[auto] windows49: inventory with the chest {withChest}, gone with it {gone}, sawmill alone {alone}, by its button {byButton}, window stays without it {stays}; parts [{string.Join(", ", parts)}] in order {order}, on screen {fits} ok={withChest && gone && alone && byButton && stays && order && fits}");

            // 2) Folding a part.
            var fold = _hud.Storage.FindChild("Upgrade", true, false) as UpgradeSection;
            bool wasOpen = fold?.Fold.Open == true;
            if (fold != null)
            {
                UiReveal.Rect(fold.Fold.Arrow); // the scrolled place is final a frame later
                await Frames(3);
                Click(fold.Fold.Arrow.GetGlobalRect().GetCenter());
            }
            await Frames(4);
            bool folded = fold != null && !fold.Fold.Open;
            await Shot(dir, "windows49_folded");
            if (fold != null)
            {
                UiReveal.Rect(fold.Fold.Arrow); // the scrolled place is final a frame later
                await Frames(3);
                Click(fold.Fold.Arrow.GetGlobalRect().GetCenter());
            }
            await Frames(4);
            GD.Print($"[auto] windows49: upgrade part open {wasOpen}, folded by its arrow {folded}, open again {fold?.Fold.Open} ok={wasOpen && folded && fold.Fold.Open}");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            bool small = OnScreen49(_hud.Storage.PanelRect);
            await Shot(dir, "windows49_sawmill_720p");
            CloseWindows49();

            // 3) The chest's buttons at 1280×720.
            Near(chest);
            await Frames(3);
            OpenBuildingWindow(chest, BuildingDatabase.Get(chest.Def));
            await Wait(0.4);
            var bulk = _hud.Storage.Bulk;
            void Press(StorageBulk a) => Click(bulk.ButtonOf(a).GetGlobalRect().GetCenter());
            int In(string item) => (_session.Buildings.Get(chest.Id)?.Storage ?? new List<SlotData>()).Where(s => s.Item == item).Sum(s => s.Count);
            Press(StorageBulk.PutAll);
            bool put = await WaitFor(() => In(Wood) == 30 && In(Stone) == 12, 3) && inv.Count(Bread) == 5;
            await Frames(3);
            bool small2 = OnScreen49(_hud.Storage.PanelRect) && PairOk54(_hud.Storage.PanelRect);
            await Shot(dir, "windows49_chest_720p");
            window.Size = oldSize;
            await Wait(0.4);
            inv.Add(Wood, 4);
            await Frames(3);
            Press(StorageBulk.PutSame);
            bool same = await WaitFor(() => In(Wood) == 34, 3);
            Press(StorageBulk.Sort);
            await Wait(0.3);
            Press(StorageBulk.TakeAll);
            bool took = await WaitFor(() => inv.Count(Wood) == 34 && inv.Count(Stone) == 12 && In(Wood) + In(Stone) == 0, 3);
            GD.Print($"[auto] windows49: 720p sawmill {small}, chest {small2}; put all without the bread {put}, put the same {same}, take all {took} ok={small && small2 && put && same && took}");
            CloseWindows49();

            // 4) Dorfzentrum: inventory only on the tab "Lager"; the deposit keeps the provisions; Shift+click takes a stack.
            var tf = tc.GetFootprint();
            _world.TeleportPlayer(tf.CenterX, tf.Z1 + 1.2);
            await Wait(0.3);
            UseBuildingNow(tc);
            await Frames(3);
            var w = VillageWindow.Find(_hud);
            if (w?.IsOpen != true)
            {
                GD.Print("[auto] windows49: town centre window did not open ok=False");
                return;
            }
            Click(w.TabRect(VillageWindow.TabVillage).GetCenter());
            await Wait(0.3);
            bool onVillage = w.IsOpen && !_hud.Inventory.IsOpen;
            await Shot(dir, "windows49_village");
            Click(w.TabRect(VillageWindow.TabStock).GetCenter());
            await Wait(0.4);
            bool onStock = _hud.Inventory.IsOpen && PairOk54(w.PanelRect) && w.KeepBox.IsVisibleInTree() && w.KeepBox.ButtonPressed;
            await Shot(dir, "windows49_stock");
            store.Take(VillageRules.DefaultTeam, Wood, store.Count(VillageRules.DefaultTeam, Wood));
            Click(w.DepositRect.GetCenter());
            bool deposit = await WaitFor(() => inv.Count(Wood) == 0 && inv.Count(Stone) == 0, 3) && inv.Count(Bread) == 5;
            w.TakeStack(Wood);
            bool stack = await WaitFor(() => inv.Count(Wood) == Math.Min(34, ItemDatabase.StackSizeOf(Wood)), 3);
            Click(w.TabRect(VillageWindow.TabWork).GetCenter());
            await Wait(0.3);
            bool onWork = !_hud.Inventory.IsOpen && w.IsOpen;
            await Shot(dir, "windows49_work");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            bool small3 = OnScreen49(w.PanelRect);
            await Shot(dir, "windows49_work_720p");
            window.Size = oldSize;
            await Wait(0.4);
            CloseWindows49();
            GD.Print($"[auto] windows49: village tab without inventory {onVillage}, stock tab with it {onStock}, deposit keeps the bread {deposit}, one stack {stack}, work tab without {onWork}, 720p {small3} ok={onVillage && onStock && deposit && stack && onWork && small3}");

            // 5) Troops: the common amount selector, costs in one line.
            // Earlier steps may have filled the village: houses until some recruits find room.
            for (int i = 0; i < 8; i++)
            {
                await Put(VillageRules.House, i % 2 == 0 ? -14 - 5 * i : 14 + 5 * i, 8 + i);
                await Wait(0.3);
                var (living, places) = _session.Village.Population(VillageRules.DefaultTeam);
                if (i >= 1 && places - living >= 4) break;
            }
            await Wait(0.3);
            foreach (var c in MilitaryRules.TrainedAt(MilitaryRules.Barracks).First().Cost) _authority.VillageDeposit(VillageRules.DefaultTeam, c.Item, c.Amount * 4);
            Near(barracks);
            await Frames(3);
            var troops = TroopWindow.OpenFor(_hud, _session, barracks.Id);
            await Wait(0.4);
            string kind = MilitaryRules.TrainedAt(MilitaryRules.Barracks).First().Id;
            var count = troops.CountOf(kind);
            int most = count?.Max ?? 0;
            if (most >= 2) count.Press("+1");
            await Frames(3);
            await Shot(dir, "windows49_troops");
            Click(troops.TrainRect(kind).GetCenter());
            int want = Math.Min(2, most);
            bool queued = await WaitFor(() => (barracks.Troops?.Queue?.Count ?? 0) == want, 3);
            troops.Close();
            GD.Print($"[auto] windows49: troops at most {most}, {want} queued with one click {queued} ok={most >= 1 && queued}");

            // 6) A question before a waypoint is deleted; "Abbrechen" keeps it.
            _session.Actions.Send(new WaypointCommand("add", X: p.WorldX + 20, Z: p.WorldZ, Name: "Frage 49", Icon: "star", Share: (int)WaypointShare.All, Color: 1));
            Waypoint W() => _wpView.All.FirstOrDefault(x => x.Name == "Frage 49");
            await WaitFor(() => W() != null, 3);
            var list = WaypointListWindow.Find(_hud);
            list.Open();
            await Frames(4);
            Click(list.ButtonRect(W()?.Id ?? 0, "Löschen").GetCenter());
            await Frames(4);
            var ask = ConfirmPanel.Find(_hud);
            bool asks = ask is { IsOpen: true } && ask.Title.Contains("Frage 49");
            await Shot(dir, "windows49_confirm");
            if (asks) Click(ask.No.GetGlobalRect().GetCenter());
            await Wait(0.3);
            bool kept = asks && !ask.IsOpen && W() != null && list.IsOpen;
            Click(list.ButtonRect(W()?.Id ?? 0, "Löschen").GetCenter());
            bool yes = await Confirm49() && await WaitFor(() => W() == null, 3);
            list.Close();
            GD.Print($"[auto] windows49: deleting a waypoint asks {asks}, Abbrechen keeps it {kept}, Löschen deletes it {yes} ok={asks && kept && yes}");
        }
        finally
        {
            CloseWindows49();
            TroopWindow.Find(_hud)?.Close();
            window.Size = oldSize;
            GameSettings.Current.KeepProvisions = keep0;
            GameSettings.Current.Save();
            foreach (long id in made) _authority.Buildings.Remove(id);
            inv.LoadData(before.ToData());
            _authority.SendInventory(NetConst.HostNetId);
            if (events != null) events.Visible = events0;
        }
    }

    async Task TourMap49(string dir)
    {
        var map = MapWindow.Find(_hud);
        var p = _world?.Player;
        if (map == null || p == null)
        {
            GD.Print("[auto] map49: setup ok=False (no map or player)");
            return;
        }
        var window = GetWindow();
        var oldSize = window.Size;
        var before = MapLayers.All.ToDictionary(l => l.Id, l => MapWindow.IsLayerOn(l.Id));
        try
        {
            CloseWindows49();
            for (int i = 0; i < 6; i++)
                _session.Actions.Send(new WaypointCommand("add", X: p.WorldX + i * 6, Z: p.WorldZ + i % 2 * 5, Name: $"Punkt 49 Nummer {i}", Icon: "star", Share: (int)WaypointShare.All, Color: i));
            foreach (var l in MapLayers.All) map.SetLayer(l.Id, l.Id != MapLayers.Ore && l.Id != MapLayers.Resources);
            map.Open();
            async Task<bool> Look(string shot, float mpp)
            {
                map.View.ZoomTo(mpp);
                map.CenterOnHero();
                await WaitUntil(() => map.Terrain != null && !map.Terrain.Busy, 30);
                await Wait(0.4);
                var plates = map.View.Context.Labels.Plates;
                bool clear = true;
                for (int i = 0; i < plates.Count; i++)
                for (int j = i + 1; j < plates.Count; j++) clear &= !plates[i].Intersects(plates[j]);
                await Shot(dir, shot);
                bool on = MapLayers.All.All(l => map.LayerButtonRect(l.Id) is { Size.X: > 0 } r && map.PanelRect.Encloses(r)) && OnScreen49(map.PanelRect);
                GD.Print($"[auto] map49: {shot}: {plates.Count} names, {map.View.Context.Labels.Hidden.Count} left out, none covers another {clear}, buttons in the window {on} ok={clear && on && plates.Count > 0}");
                return clear && on;
            }
            await Look("map49_near", 0.8f);
            await Look("map49_far", 6f);
            // A name that was left out shows with the mouse on its marker.
            var wp = _wpView.All.First(x => x.Name == "Punkt 49 Nummer 3");
            var at = map.View.Context.ToScreen(wp.X, wp.Z);
            map.View.HoverPoint = at;
            map.View.UpdateHover(at);
            await Frames(3);
            bool hovered = map.View.HoverText.StartsWith("Punkt 49") && map.View.Context.Labels.Shown.Any(n => map.View.HoverText.StartsWith(n));
            await Shot(dir, "map49_hover");
            map.View.HoverPoint = null;
            GD.Print($"[auto] map49: marker under the mouse is named '{map.View.HoverText}' ok={hovered}");

            // Ores: legend, colours only where a mine pays, the exact share under the mouse.
            map.SetLayer(MapLayers.Ore, true);
            foreach (var l in new[] { "waypoints", "caves", "factions", "camps" }) map.SetLayer(l, false);
            (double X, double Z)? rich = null;
            var gen = _world.Generator;
            for (int r = 5; r < 200 && rich == null; r += 5)
            for (int k = 0; k < 16 && rich == null; k++)
            {
                double x = p.WorldX + Math.Cos(k * Math.Tau / 16) * r, z = p.WorldZ + Math.Sin(k * Math.Tau / 16) * r;
                if (gen.InBounds(x, z) && gen.Height(x, z) > 0.5 && VeinRules.At(gen.Seed, x, z).Share >= 0.25) rich = (x, z);
            }
            await Look("map49_ore", 0.8f);
            var spot = map.View.Context.ToScreen(rich?.X ?? 0, rich?.Z ?? 0);
            map.View.UpdateHover(spot);
            string want = rich is { } q ? VeinRules.Text(VeinRules.At(gen.Seed, q.X, q.Z)) : "?";
            bool ore = map.OreLegendShown && map.View.HoverText.Contains(want.Split(' ')[0]) && map.View.HoverText.Contains('%');
            GD.Print($"[auto] map49: ore legend {map.OreLegendShown}, hover '{map.View.HoverText}' (vein {want}) ok={ore}");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            await Look("map49_ore_720p", 1.5f);
            foreach (var l in new[] { "waypoints", "caves", "factions", "camps" }) map.SetLayer(l, true);
            map.SetLayer(MapLayers.Ore, false);
            await Look("map49_720p", 4f);
        }
        finally
        {
            window.Size = oldSize;
            foreach (var (id, on) in before) map.SetLayer(id, on);
            map.Close();
            foreach (var x in _wpView.All.Where(x => x.Name.StartsWith("Punkt 49")).ToList()) _session.Actions.Send(new WaypointCommand("remove", x.Id));
        }
    }

    // ---------------------------------------------------------------- multiplayer

    bool _windows49Done;

    /// <summary>w49a = host, w49b = guest: the guest uses the host's chest and deposits with his provisions kept.</summary>
    async Task MpWindows49(string role, IPlayerDirectory dir)
    {
        const string Wood = "item.wood", Stone = "item.stone", Bread = "item.bread";
        const int team = VillageRules.DefaultTeam;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            Building Chest() => _session.Buildings.All.FirstOrDefault(b => b.Def == "building.chest");
            int In(string item) => (Chest()?.Storage ?? new List<SlotData>()).Where(s => s.Item == item).Sum(s => s.Count);
            if (role == "w49a")
            {
                var guest = dir.Players.First(x => x.NetId != NetConst.HostNetId);
                var gi = _authority.InventoryOf(guest.NetId);
                gi.LoadData(new List<SlotData>());
                gi.Add(Wood, 20);
                gi.Add(Stone, 6);
                gi.Add(Bread, 4);
                _authority.SendInventory(guest.NetId);
                var chest = SpawnNow45("building.chest", _world.Player.WorldX + 5, _world.Player.WorldZ, null);
                bool filled = await WaitFor(() => !InGame || In(Wood) == 20 && In(Stone) == 6, 60);
                bool bread = gi.Count(Bread) == 4;
                GD.Print($"[mp] windows49: host sees the guest's things in the chest {filled}, the bread stayed with the guest {bread} ok={filled && bread}");
                bool emptied = await WaitFor(() => !InGame || In(Wood) + In(Stone) == 0 && gi.Count(Wood) == 20, 40);
                GD.Print($"[mp] windows49: host sees the chest emptied by the guest {emptied} ok={emptied}");
                int wood0 = _session.Village.Count(team, Wood);
                bool stored = await WaitFor(() => !InGame || gi.Count(Wood) == 0 && gi.Count(Stone) == 0, 60) && gi.Count(Bread) == 4;
                GD.Print($"[mp] windows49: host stockpile got the guest's things, his bread stayed {stored} ok={stored}");
                await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
            }
            else
            {
                var inv = _session.Inventory;
                await WaitFor(() => !InGame || Chest() != null && inv.Count(Bread) == 4 && inv.Count(Wood) == 20, 60);
                var f = Chest().GetFootprint();
                _session.Actions.Send(new DebugInterestCommand("teleport", f.CenterX, f.Z1 + 1.5));
                _world.TeleportPlayer(f.CenterX, f.Z1 + 1.5);
                await Wait(1.5);
                _hud.Storage.Open(Chest().Id);
                await Wait(0.4);
                bool open = _hud.Storage.IsOpen && _hud.Inventory.IsOpen;
                void Press(StorageBulk a) => _hud.Storage.Bulk.ButtonOf(a).EmitSignal(BaseButton.SignalName.Pressed);
                Press(StorageBulk.PutAll);
                bool put = await WaitFor(() => !InGame || In(Wood) == 20 && In(Stone) == 6 && inv.Count(Wood) == 0, 10) && inv.Count(Bread) == 4;
                await Wait(1.5);
                Press(StorageBulk.Sort);
                await Wait(0.5);
                Press(StorageBulk.TakeAll);
                bool took = await WaitFor(() => !InGame || inv.Count(Wood) == 20 && In(Wood) == 0, 10);
                CloseWindows49();
                GD.Print($"[mp] windows49: guest chest window with inventory {open}, put all without the bread {put}, take all {took} ok={open && put && took}");
                await Wait(2);
                var tc = _session.Buildings.All.First(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team);
                var t = tc.GetFootprint();
                _session.Actions.Send(new DebugInterestCommand("teleport", t.CenterX, t.Z1 + 1.5));
                _world.TeleportPlayer(t.CenterX, t.Z1 + 1.5);
                await Wait(1.5);
                _session.Actions.Send(new VillageDepositCommand(tc.Id, KeepOwn: true));
                bool gave = await WaitFor(() => !InGame || inv.Count(Wood) == 0 && inv.Count(Stone) == 0, 10) && inv.Count(Bread) == 4;
                GD.Print($"[mp] windows49: guest deposit keeps his bread {gave} ok={gave}");
                await Wait(2);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] windows49: failed {MpWhy(e)} ok=False");
        }
        finally
        {
            _windows49Done = true;
        }
    }
}
