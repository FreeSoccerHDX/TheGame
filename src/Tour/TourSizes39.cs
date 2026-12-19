using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.39: Kriegsakademie 6×6, Holzfällerhütte 4×4, doubled wood prices, Förster and Werkzeugmacher in "Produktion":
// single-player tour step and multiplayer step "sizes39" (group in tools/mp_test.ps1). Rules in src/Game/ModelSizes.cs
// and BuildPrices39.cs.
public partial class Main
{
    /// <summary>
    /// Tour step "sizes39" (list workers,village before it): pictures of the Kriegsakademie 6×6 and the Holzfällerhütte 4×4
    /// ("sizes39_academy", "…_side", "sizes39_hut", "…_side") and the tab "Produktion" at 1280×720 and at 125 % UI scale.
    /// Prints "[auto] sizes39: … ok=…".
    /// </summary>
    async Task TourSizes39(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var placed = new List<long>();
        var window = GetWindow();
        var size0 = window.Size;
        int scale0 = GameSettings.Current.UiScale;
        string age0 = null;
        try
        {
            var p = _world.Player;
            var adef = BuildingDatabase.Get(WarAcademyRules.WarAcademy);
            var hdef = BuildingDatabase.Get(ForestryRules.WoodcutterHut);
            if (SizesArea(p.WorldX + 30, p.WorldZ) is not { } area)
            {
                GD.Print($"[auto] sizes39: setup (open ground) ok=False");
                return;
            }
            int gx = (int)Math.Floor(area.X) - 8, gz = (int)Math.Floor(area.Z);
            var clear = new List<(int, int)>();
            for (int z = gz - 14; z <= gz + 12; z++)
            for (int x = gx - 12; x <= gx + 22; x++)
                clear.Add((x, z));
            _authority.DebugClearNodes(clear);
            Building Put(string def, int x, int z)
            {
                var b = _session.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = team, Owner = GameSettings.Current.PlayerId });
                placed.Add(b.Id);
                return b;
            }

            long academy = Put(adef.Id, gx - 2, gz - 2).Id, hut = Put(hdef.Id, gx + 9, gz - 1).Id;
            var af = _session.Buildings.Get(academy).GetFootprint();
            var hf = _session.Buildings.Get(hut).GetFootprint();
            GD.Print($"[auto] sizes39: academy {af}, hut {hf} ok={af is { W: 6, D: 6 } && hf is { W: 4, D: 4 }}");

            // 1) The models from the front (door) and from the side, the hero beside the door for the scale.
            async Task Look(Footprint f, string name, float zoom)
            {
                _world.TeleportPlayer(f.X1 + 0.8, f.Z0 - 1.4);
                foreach (var (yaw, suffix) in new[] { (Mathf.Pi, ""), (Mathf.Pi - 0.9f, "_side"), (Mathf.Pi + 0.9f, "_side2") })
                {
                    _world.Rig.RotateTo(yaw);
                    _world.Rig.ZoomTo(zoom, 30f);
                    _world.Rig.SnapToTarget();
                    await WaitUntil(() => _world.Terrain.IsSettled, 15);
                    await Wait(0.6);
                    await Shot(dir, name + suffix);
                }
            }
            if (_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            await Look(af, "sizes39_academy", 14f);
            await Look(hf, "sizes39_hut", 10f);
            var scales = new[] { academy, hut }.Select(id => _world.Buildings.NodeOf(id)?.GetNodeOrNull<Node3D>("Model")?.Scale.X ?? -1f).ToList();
            GD.Print($"[auto] sizes39: models drawn for their size, scale {scales[0]:0.00} / {scales[1]:0.00} ok={scales.All(s => Math.Abs(s - 1f) < 0.01f)}");

            // 2) The build menu tab "Produktion", also small and with a bigger UI.
            age0 = _session.Tech.Team(team).Age;
            _session.Tech.Team(team).Age = "age.gnometech";
            _session.Tech.Raise(team);
            bool menuOk = true;
            string menuText = "";
            var menu = _hud.Build;
            foreach (var l in Layouts38)
            {
                await SetLayout38(l);
                menu.Open();
                menu.ShowCategory("Produktion");
                await Frames(4);
                var cards = menu.VisibleCards.ToList();
                var view = GetViewport().GetVisibleRect();
                bool has = cards.Contains(FoodRules.Forester) && cards.Contains(ToolMakingRules.Toolmaker);
                // 0.45: the cards of the grid lie in the panel, the variants of a group in its drop-down, that on the screen above the card.
                var entries = menu.VisibleEntries.ToList();
                bool grid = entries.Count > 0 && entries.All(c => UiScale.Fits(menu.CardRect(c), menu.PanelRect));
                bool drops = true;
                foreach (string behind in cards.Except(entries))
                {
                    var card = menu.CardRect(menu.GroupFront(behind));
                    var variant = menu.CardRect(behind); // opens the drop-down
                    var drop = menu.DropRect;
                    drops &= variant.Size.X > 0 && UiScale.Fits(variant, drop) && UiScale.Fits(drop, view) && drop.End.Y <= card.Position.Y + 1;
                }
                bool fits = UiScale.Fits(menu.PanelRect, view) && grid && drops && menu.Categories.All(c => menu.TabRect(c) is var r && (r.Size.X <= 0 || UiScale.Fits(r, menu.PanelRect)));
                menuOk &= has && fits;
                menuText += $" {l.Name}: {entries.Count} cards with {cards.Count} buildings, fits {fits} (cards {grid}, drop-downs {drops});";
                await Shot(dir, $"sizes39_menu_{l.Name}");
                menu.Close();
            }
            GD.Print($"[auto] sizes39: Förster and Werkzeugmacher in the tab Produktion:{menuText} ok={menuOk}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] sizes39 failed: {e}");
            GD.Print("[auto] sizes39: exception ok=False");
        }
        finally
        {
            if (_hud?.Build.IsOpen == true) _hud.Build.Close();
            if (age0 != null)
            {
                _session.Tech.Team(team).Age = age0;
                _session.Tech.Raise(team);
            }
            foreach (var id in placed) _session?.Buildings.Remove(id);
            GameSettings.Current.UiScale = scale0;
            window.Size = size0;
            UiScale.Refresh();
            await Wait(0.4);
        }
    }

    /// <summary>
    /// Multiplayer step "sizes39" (client "a"): a Kriegsakademie and a Holzfällerhütte are 6×6 and 4×4 in the guest's mirror
    /// with unscaled models; a house placed through the build menu costs 30 wood and its cancelled site gives them back; the
    /// free town centre carries the old price. Prints "[mp] sizes39: … ok=…".
    /// </summary>
    async Task MpSizes39()
    {
        try
        {
            var p = _world.Player;
            int team = VillageRules.LocalTeam;
            var ids = new List<long>();
            var seen = new List<string>();
            bool okSizes = true;
            foreach (var (id, size) in new[] { (WarAcademyRules.WarAcademy, 6), (ForestryRules.WoodcutterHut, 4) })
            {
                var def = BuildingDatabase.Get(id);
                if (Spot38(def, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) - 3, margin: 1) is not { } s)
                {
                    GD.Print($"[mp] sizes39: no free spot for {id} ok=False");
                    return;
                }
                _session.Actions.Send(new DebugTroopsCommand("building", id, s.X, s.Z));
                Building b = null;
                await WaitFor(() => !InGame || (b = _session.Buildings.All.FirstOrDefault(o => o.Def == id && o.X == s.X && o.Z == s.Z)) != null, 8);
                if (!InGame) return;
                if (b != null) await WaitFor(() => !InGame || _world.Buildings.NodeOf(b.Id)?.GetNodeOrNull<Node3D>("Model") != null, 5);
                var f = b?.GetFootprint() ?? default;
                float scale = (b == null ? null : _world.Buildings.NodeOf(b.Id)?.GetNodeOrNull<Node3D>("Model"))?.Scale.X ?? -1f;
                okSizes &= b != null && f.W == size && f.D == size && Math.Abs(scale - 1f) < 0.01f;
                seen.Add(Inv($"{f.W}x{f.D} x{scale:0.00}"));
                if (b != null) ids.Add(b.Id);
            }
            // The price: hero and store together pay 30 wood, the cancelled site gives them back into the store.
            var house = BuildingDatabase.Get(VillageRules.House);
            _session.Actions.Send(new DebugHeroItemsCommand("item.wood", 40));
            await WaitFor(() => !InGame || _session.Inventory.Count("item.wood") >= 40, 8);
            int Wood() => _session.Inventory.Count("item.wood") + _session.Village.Count(team, "item.wood");
            int stored = _session.Village.Count(team, "item.wood");
            if (stored > 60) _session.Actions.Send(new DebugGrantCommand("item.wood", -(stored - 60))); // room for the refund
            await Wait(0.5);
            int wood0 = Wood();
            Building site = null;
            if (Spot38(house, (int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ) + 2) is { } h)
            {
                _session.Actions.Send(new PlaceBuildingCommand(house.Id, h.X, h.Z, 0));
                await WaitFor(() => !InGame || (site = _session.Buildings.All.FirstOrDefault(o => o.Def == house.Id && o.X == h.X && o.Z == h.Z)) != null, 8);
            }
            bool paid = site != null && await WaitFor(() => !InGame || wood0 - Wood() == 30, 4);
            bool back = false;
            if (site != null)
            {
                _session.Actions.Send(new RemoveBuildingCommand(site.Id));
                back = await WaitFor(() => !InGame || _session.Buildings.Get(site.Id) == null && Wood() >= wood0, 6);
            }
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Owner == "village");
            bool tcHalf = tc != null && BuildPriceRules.Refund(tc, BuildingDatabase.Get(tc.Def)).First(c => c.Item == "item.wood").Amount == 60;
            if (!InGame) return;
            GD.Print($"[mp] sizes39: academy and hut in the mirror {string.Join(", ", seen)}, house paid 30 wood {paid}, cancelled site gives it back {back}, free town centre gives half back {tcHalf} ok={okSizes && paid && back && tcHalf}");
            foreach (var id in ids) _session.Actions.Send(new RemoveBuildingCommand(id));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] sizes39: failed {e.Message} ok=False");
        }
    }
}
