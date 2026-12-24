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

// Tour step "panels": windows that share the screen, banners, prices and sounds (src/UI/InventoryAnchor.cs,
// BuildMenuLayout.cs, BottomSlide.cs, AgeAnnouncement.cs, CharacterWindow.Hero.cs, src/World/AreaOverlayNeighbours.cs).
public partial class Main
{
    /// <summary>
    /// Tour step "panels" (list workers,village before it): at four window sizes / UI scales the inventory is as high as
    /// its content and never touches the build menu on any tab, selected workers and soldiers stand above the menu and
    /// slide down when it closes; a long age announcement stays inside 60 % of the screen; every skill shows its price; a
    /// fence line says who pays, before and after; equipping makes one sound; moving a work area shows the old circle and
    /// the neighbours' names. Prints "[auto] panels: … ok=…".
    /// </summary>
    async Task TourPanels(string dir)
    {
        var p = _world?.Player;
        var menu = _hud.Build;
        var units = _world?.Units;
        var dock = HeroInventoryDock.Find(_hud);
        var hero = CharacterWindow.Find(_hud);
        if (p == null || _authority == null || units?.Panel == null || dock == null || hero == null)
        {
            GD.Print("[auto] panels: setup ok=False");
            return;
        }
        int team = VillageRules.LocalTeam;
        int me = _session.Actions.LocalNetId;
        var window = GetWindow();
        var size0 = window.Size;
        int scale0 = GameSettings.Current.UiScale;
        bool collapsed0 = HeroInventoryDock.Collapsed;
        var category0 = menu.Category;
        var spawned = new List<long>();
        var placed = new List<long>();
        var sounds = new List<string>();
        void OnSound(string id, bool spatial) => sounds.Add(id);
        void CloseAll()
        {
            dock.CloseAll();
            _hud.Storage.Close();
            _hud.Crafting.Close();
            ResearchWindow.Find(_hud)?.Close();
            VillageWindow.Find(_hud)?.Close();
            menu.Close();
        }
        Building Finished(string def, int x, int z)
        {
            var b = _authority.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = team });
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            placed.Add(b.Id);
            return b;
        }
        try
        {
            CloseAll();
            _authority.ClearEnemies(); // a raid of an earlier step would come for the hero
            for (int i = 0; i < 2; i++) spawned.Add(_authority.SpawnWorker(team, p.WorldX + 2 + i, p.WorldZ + 2));
            if (_authority.SpawnSoldier(team, MilitaryRules.Archer, p.WorldX - 2, p.WorldZ + 2) is { } soldier) spawned.Add(soldier.Id);
            await WaitFor(() => spawned.All(id => _session.Units.Get(id) != null), 5);

            var hut = Finished("building.chest", (int)Math.Floor(p.WorldX) - 2, (int)Math.Floor(p.WorldZ) + 1);
            await Wait(0.3);

            // 1) Inventory, build menu and the panel of the selection at every layout.
            foreach (var l in Layouts38)
            {
                await SetLayout38(l);
                var view = GetViewport().GetVisibleRect();
                units.Select(spawned.Take(1));
                _hud.Inventory.Open(_session.Inventory);
                menu.Open();
                await Wait(0.6);
                var inv = _hud.Inventory.PanelRect;
                bool content = inv.Size.Y < 560 && UiScale.Fits(inv, view);
                bool apart = true, above = true, inside = true;
                string worst = "";
                foreach (var tab in menu.Categories)
                {
                    menu.ShowCategory(tab);
                    await Wait(0.35);
                    var m = menu.PanelRect;
                    var u = units.Panel.SelectionPanel.GetGlobalRect();
                    bool a = !m.Intersects(inv), o = Mathf.Abs(u.End.Y + BottomSlide.Gap - m.Position.Y) < 1.5f && !u.Intersects(inv), f = UiScale.Fits(m, view) && u.Position.Y >= 0;
                    if (!a || !o || !f) worst += Inv($" {tab}: menu {m}, unit {u};");
                    (apart, above, inside) = (apart && a, above && o, inside && f);
                }
                menu.ShowCategory("Verteidigung");
                await Wait(0.4);
                await Shot(dir, $"panels_{l.Name}_inventory");
                // Building details open as well.
                {
                    _hud.Storage.Open(hut.Id);
                    await Wait(0.4);
                    // Beside the building window too where four cards fit (a visible width of 1600).
                    above &= _hud.Storage.IsOpen && (view.Size.X < 1600 || !_hud.Storage.PanelRect.Intersects(menu.PanelRect) && !_hud.Storage.PanelRect.Intersects(units.Panel.SelectionPanel.GetGlobalRect()));
                    var u = units.Panel.SelectionPanel.GetGlobalRect();
                    above &= Mathf.Abs(u.End.Y + BottomSlide.Gap - menu.PanelRect.Position.Y) < 1.5f;
                    await Shot(dir, $"panels_{l.Name}_building");
                    _hud.Storage.Close();
                }
                CloseWindows49();
                await Wait(0.4);
                var wide = menu.PanelRect;
                var up = units.Panel.SelectionPanel.GetGlobalRect();
                await Shot(dir, $"panels_{l.Name}_menu");
                units.Select(spawned.Skip(2));
                await Wait(0.5);
                var troop = units.Panel.SelectionPanel.GetGlobalRect();
                bool soldierAbove = spawned.Count == 3 && Mathf.Abs(troop.End.Y + BottomSlide.Gap - menu.PanelRect.Position.Y) < 1.5f;
                await Shot(dir, $"panels_{l.Name}_soldier");
                menu.Close();
                await Wait(0.5);
                float rest = units.Panel.SelectionPanel.GetGlobalRect().End.Y;
                bool down = Mathf.Abs(rest - (view.Size.Y + BottomSlide.Rest)) < 1.5f;
                GD.Print(Inv($"[auto] panels: {l.Name} visible {view.Size.X:0}x{view.Size.Y:0}: inventory {inv} as high as its content {content}, apart from the menu on every tab {apart}, selection above the menu {above} ({up.End.Y:0} over {wide.Position.Y:0}), soldiers too {soldierAbove}, all on screen {inside}, slides down {down}{worst} ok={content && apart && above && inside && soldierAbove && down}"));

                // A long announcement and a long toast stay inside the screen.
                var ages = AgeAnnouncement.Show(_hud, "Neues Zeitalter: Gnomen-Hochtechnik", string.Join(", ", BuildingDatabase.All.Take(22).Select(b => b.Name)), BuildingDatabase.All.Take(22).ToList());
                await Wait(0.3);
                var banner = ages.PanelRect;
                bool fits = banner.Size.X <= view.Size.X * BannerText.ScreenShare + 2 && UiScale.Fits(banner, view) && Mathf.Abs(banner.GetCenter().X - view.Size.X * 0.5f) < 2
                            && ages.IconCount == AgeAnnouncement.MaxIcons && ages.MoreIcons == $"+{22 - AgeAnnouncement.MaxIcons}";
                await Shot(dir, $"panels_{l.Name}_age");
                double longer = ages.ShownSeconds;
                // 0.46: the real texts of every age, one after the other, stay inside the frame with the title on one line.
                var bad = new List<string>();
                foreach (var age in TechDatabase.Ages.Reverse().Concat(TechDatabase.Ages))
                {
                    var shown = AgeAnnouncement.ShowAge(_hud, age);
                    for (int f = 0; f < 4; f++)
                    {
                        await Frames(1);
                        if (f >= 2 && (!shown.TextInside || shown.TitleLines != 1)) bad.Add($"{age.Name} (frame {f}, {shown.TitleLines} lines)");
                    }
                    if (age.Index == TechDatabase.Ages.Count - 1) await Shot(dir, $"panels_{l.Name}_age_last");
                }
                GD.Print($"[auto] panels: {l.Name} banner of every age inside its frame{(bad.Count == 0 ? "" : ": not " + string.Join(", ", bad))} ok={bad.Count == 0}");
                AgeAnnouncement.Show(_hud, "Neues Zeitalter: Dorf", "");
                await Frames(3);
                GD.Print(Inv($"[auto] panels: {l.Name} age banner {banner}, shown {longer:0.0} s (short text {ages.ShownSeconds:0.0} s) ok={fits && longer > ages.ShownSeconds + 2}"));
                ages.Dismiss();
            }

            // 2) Combined window, then the build menu: the hero half gives way and comes back.
            await SetLayout38((new Vector2I(1280, 720), 3, ""));
            units.ClearSelection();
            HeroInventoryDock.Collapsed = false;
            dock.Toggle();
            await Wait(0.4);
            bool both = dock.HeroShown && Mathf.Abs(hero.PanelRect.Position.Y - _hud.Inventory.PanelRect.Position.Y) < 1;
            _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(3)));
            await WaitFor(() => _session.Progress?.Points > 0, 3);
            hero.ShowTab(CharacterWindow.TabSkills);
            await Wait(0.4);
            await Shot(dir, "panels_skills_ui125");
            var rows = SkillDatabase.Nodes.Select(n => hero.RowText("node:" + n.Id)).ToList();
            hero.SelectNode("fighter.whirl");
            bool priced = rows.All(r => r.Contains("Punkt") || r.Contains("[gelernt]")) && rows.Any(r => r.Contains("grün]")) && hero.RowText("points").Contains("frei");
            menu.Open();
            await Wait(0.4);
            bool gaveWay = !dock.HeroShown && _hud.Inventory.IsOpen && _hud.Inventory.HeroButtonText.Contains('▸') && !menu.PanelRect.Intersects(_hud.Inventory.PanelRect);
            menu.Close();
            await Wait(0.3);
            bool back = dock.HeroShown;
            GD.Print($"[auto] panels: hero half beside the items {both}, every skill with its price {priced} ('{rows[0]}', '{hero.RowText("points")}'), gives way to the build menu {gaveWay} and comes back {back} ok={both && priced && gaveWay && back}");
            CloseAll();
            await SetLayout38((new Vector2I(1600, 900), 0, ""));
            dock.Toggle();
            hero.ShowTab(CharacterWindow.TabSkills);
            await Wait(0.4);
            await Shot(dir, "panels_skills");

            // 3) Sounds of the own gear: one per change.
            AudioManager.Started += OnSound;
            _session.Actions.Send(new DebugGearCommand(GearRules.Weapon, null));
            MakeRoomInBag(2); // the cap, and what he wore on his head: earlier steps may leave the bag full
            _session.Actions.Send(new DebugHeroItemsCommand("item.hide_cap", 1));
            await WaitFor(() => _session.Inventory.Count("item.hide_cap") > 0, 3);
            sounds.Clear();
            int cap = Enumerable.Range(0, _session.Inventory.SlotCount).First(i => _session.Inventory[i].Item == "item.hide_cap");
            _session.Actions.Send(new EquipCommand(cap));
            await Wait(0.5);
            string on = string.Join(",", sounds.Where(GearSounds.All.Contains));
            sounds.Clear();
            _session.Actions.Send(new UnequipCommand(EquipmentRules.SlotOf("item.hide_cap")));
            await Wait(0.5);
            string off = string.Join(",", sounds.Where(GearSounds.All.Contains));
            GD.Print($"[auto] panels: sounds put on '{on}', taken off '{off}' ok={on == GearSounds.EquipCloth && off == GearSounds.Unequip}");
            _session.Inventory.Remove("item.hide_cap", 1);
            CloseAll();

            // 4) A fence: who pays, beside the mouse, in the menu and after placing.
            const string fence = "building.wattle_fence", sticks = "item.sticks";
            var fdef = BuildingDatabase.Get(fence);
            if ((OpenGround(fdef, p.WorldX + 14, p.WorldZ + 14, 9, 260, noUnits: true) ?? OpenGround(fdef, p.WorldX + 14, p.WorldZ + 14, 6, 300)) is { } spot) _world.TeleportPlayer(spot.X, spot.Z);
            _world.Rig.RotateTo(0f); // looking north: the line lies above the menu on the screen
            _world.Rig.SnapToTarget();
            await Wait(1.0);
            _authority.VillageDeposit(team, sticks, 40);
            await Frames(5);
            int have = _session.Village.Count(team, sticks), bag = _session.Inventory.Count(sticks);
            int fx = (int)Math.Floor(p.WorldX) + 2, fz = (int)Math.Floor(p.WorldZ) - 3; // above the menu on the screen
            menu.Open();
            menu.Select(fence);
            menu.PointerOverride = _world.Rig.Camera.UnprojectPosition(new Vector3((float)(fx + 3.5 - _world.OriginX), TileBuilder.SurfaceHeight(_world.Generator, fx + 3.5, fz + 0.5), (float)(fz + 0.5 - _world.OriginZ)));
            menu.BeginWallLine(fx, fz);
            await Wait(0.4);
            string pay = menu.PayText, hint = menu.CursorHintText;
            await Shot(dir, "panels_fence_line");
            menu.EndWallLine(fx + 3, fz);
            menu.PointerOverride = null;
            await Wait(0.4);
            int now = _session.Village.Count(team, sticks), built = _session.Buildings.All.Count(b => b.Def == fence && b.Z == fz && b.X >= fx && b.X <= fx + 3);
            string told = string.Join(" | ", _hud.Feed.ItemRows);
            await Shot(dir, "panels_fence_paid");
            foreach (var b in _session.Buildings.All.Where(b => b.Def == fence && b.Z == fz).ToList()) placed.Add(b.Id);
            string name = ItemDatabase.NameOf(sticks);
            GD.Print($"[auto] panels: fence '{pay}', at the mouse '{hint}', {built} segments, store {have} -> {now}, told '{told}' ok={pay == $"3 {name} je Meter · aus Lager: {have} · Inventar: {bag}" && hint == $"4 m · 12 {name} aus dem Lager" && built == 4 && have - now == 12 && told.Contains($"-12 {name} aus dem Lager")}");

            // 5) The academy's icons.
            ResearchWindow.Find(_hud)?.OpenFor(WarAcademyRules.WarAcademy);
            ResearchWindow.Find(_hud)?.ShowEntry("tech.troop_archer");
            await Wait(0.5);
            await Shot(dir, "panels_academy");
            CloseAll();

            // 6) Moving a work area: old circle, new circle, the neighbours with names; also for a new building.
            int ax = (int)Math.Floor(p.WorldX), az = (int)Math.Floor(p.WorldZ);
            var own = Finished(FoodRules.Forester, ax - 4, az + 6);
            var other = Finished(FoodRules.Gatherer, ax + 14, az + 6);
            var overlay = AreaOverlay.Current;
            await Wait(0.5);
            overlay.BeginMove(own.Id);
            Input.WarpMouse(window.Size / 2 + new Vector2I(-170, 60));
            await Wait(1.5);
            bool moving = overlay.OldShown && overlay.SelectedShown && overlay.Neighbours.Any(n => n.Id == other.Id && n.Text == BuildingDatabase.Get(FoodRules.Gatherer).Name) && overlay.Neighbours.All(n => n.Id != own.Id);
            string names = string.Join(", ", overlay.Neighbours.Select(n => n.Text));
            await Shot(dir, "panels_area_move");
            overlay.CancelMove();
            await Wait(0.8);
            bool gone = !overlay.OldShown && overlay.Neighbours.Count == 0;
            menu.Open();
            menu.Select(FoodRules.Forester);
            menu.PointerOverride = GetViewport().GetVisibleRect().Size * new Vector2(0.5f, 0.4f);
            await Wait(0.8);
            bool placing = overlay.PreviewShown && !overlay.OldShown && overlay.Neighbours.Any(n => n.Id == own.Id) && overlay.Neighbours.Any(n => n.Id == other.Id);
            await Shot(dir, "panels_area_new");
            GD.Print($"[auto] panels: moving an area shows the old one and the neighbours ({names}) {moving}, gone afterwards {gone}, also for a new building {placing} ok={moving && gone && placing}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] panels: failed {e} ok=False");
        }
        finally
        {
            AudioManager.Started -= OnSound;
            menu.PointerOverride = null;
            AreaOverlay.Current?.CancelMove();
            units.ClearSelection();
            CloseAll();
            if (category0 != null) menu.ShowCategory(category0);
            HeroInventoryDock.Collapsed = collapsed0;
            GameSettings.Current.UiScale = scale0;
            window.Size = size0;
            UiScale.Refresh();
            foreach (var id in spawned) _authority.RemoveUnit(id);
            foreach (var id in placed)
                if (_authority.Buildings.Remove(id)) _authority.Sink?.Broadcast(new BuildingRemovedEvent(id, 0));
            await Wait(0.4);
        }
    }
}
