using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using Godot;

namespace Gnomeworks;

// 0.49 building: tour step "build49" and the second half of the multiplayer group "marks39" (host role "mka", guest role "mkb").
public partial class Main
{
    /// <summary>
    /// Tour step "build49": the slim row while a building is in the hand; a chest in the way is named and framed; a storehouse
    /// on trees is a paid site at once, the hero clears its ground and builds; a palisade around a chest names its gap, goes on
    /// at its last end, "Rückgängig" gives everything back; Strg-click and Strg-rectangle take a whole wall; the pipette; the
    /// "Abreißen" button of a window and Entf with the window open; no name on a card is cut.
    /// Screenshots build49_*. Prints "[auto] build49: … ok=…".
    /// </summary>
    async Task TourBuild49(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Village == null)
        {
            GD.Print("[auto] build49: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string wood = "item.wood";
        var menu = _hud.Build;
        var store = _session.Buildings;
        var view = _world.Buildings;
        var rig = _world.Rig;
        var first = store.All.Select(b => b.Id).ToHashSet();
        bool timed0 = _authority.TimedDemolish;
        var sites0 = _authority.ConstructionSites;
        var window = GetWindow();
        var size0 = window.Size;
        string wallet0 = null;
        List<SlotData> bag0 = null;
        try
        {
            menu.Close();
            _hud.Storage.Close();
            StationWindow.Find(_hud)?.Close();
            rig.SetFreeMode(false);
            _world.Units?.Select(null);
            CancelAutoBuild();
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _authority.ClearEnemies();
            _authority.ConstructionSites = _ => true;
            // 0.49: with room left. The store of a long tour was overfull: what "Rückgängig" gives back then lies beside the site as
            // a pile and the count of the stockpile stayed the same ("wood back 0 + 0").
            foreach (var item in new[] { wood, "item.planks", "item.stone" }) StockAt(item, 300, room: 60);
            bag0 = EmptyPackOfGoods(_session.Inventory); // the hero fells the trees on the site: his backpack takes the wood

            var lager = BuildingDatabase.Get(VillageRules.Storehouse);
            var chestDef = BuildingDatabase.Get("building.chest");
            var pal = BuildingDatabase.Get(DefenseRules.Palisade);
            int each = pal.Cost.Where(c => c.Item == wood).Sum(c => c.Amount);
            if (OpenGround(lager, p.WorldX - 30, p.WorldZ + 30, half: 15, maxR: 320, noUnits: true) is not { } s)
            {
                GD.Print("[auto] build49: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(s.X), oz = (int)Math.Floor(s.Z);
            Building Put(string def, int x, int z)
            {
                var b = store.Add(new Building { Def = def, X = x, Z = z, Owner = "tour", Team = team });
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                return b;
            }
            Vector2 ScreenAt(double x, double z, float up) => rig.Camera.UnprojectPosition(new Vector3((float)(x - _world.OriginX), p.GroundAt(x, z) + up, (float)(z - _world.OriginZ)));
            async Task Point(BuildingDef def, int x, int z)
            {
                menu.PointerOverride = CellScreen(def, x, z, 0);
                await Wait(0.25);
                await Frames(2);
            }
            async Task Look(double x, double z, float zoom, float pitch)
            {
                _world.TeleportPlayer(x, z);
                rig.RotateTo(0f);
                rig.ZoomTo(zoom, pitch);
                rig.SnapToTarget();
                await Wait(0.8);
            }

            // 1) All cards: no name is cut. Then the slim row with a building in the hand, both sizes.
            var chest = Put(chestDef.Id, ox - 6, oz - 2);
            await Look(ox, oz + 3, 26f, 55f);
            menu.Open();
            await Frames(3);
            var cut = new List<string>();
            for (int i = 0; i < menu.ShownCategories.Count; i++)
            {
                string cat = menu.ShownCategories[i];
                menu.SelectCategory(i);
                await Frames(2);
                cut.AddRange(menu.CutNames);
                if (cat == VillageRules.Category) await Shot(dir, "build49_cards");
            }
            GD.Print($"[auto] build49: {menu.ShownCategories.Count} tabs, names cut: {(cut.Count == 0 ? "none" : string.Join(", ", cut))} ok={cut.Count == 0 && menu.ShownCategories.Count > 3}");
            float tall = menu.PanelRect.Size.Y;
            menu.Select(lager.Id);
            await Point(lager, ox - 1, oz - 1);
            float slim = menu.PanelRect.Size.Y;
            await Shot(dir, "build49_slim");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            await Point(lager, ox - 1, oz - 1);
            await Shot(dir, "build49_slim_720p");
            window.Size = size0;
            await Wait(0.5);
            bool compact = menu.Compact && slim < tall * 0.6f;
            PressKey(Key.Key2);
            await Frames(3);
            bool tabs = !menu.Compact && menu.PickingCards;
            GD.Print(Inv($"[auto] build49: slim row {slim:0} px instead of {tall:0} ({compact}), a digit shows a tab whose cards take the next digit {tabs} ok={compact && tabs}"));

            // 2) Something in the way is named and framed.
            menu.Select(lager.Id);
            await Point(lager, ox - 6, oz - 2);
            string named = SiteRules.BlockedBy(chestDef, null);
            bool says = menu.CursorHintText.Contains(named) && menu.CursorHintBlocked;
            bool framed = view.ObstacleBuildings.Contains(chest.Id);
            await Shot(dir, "build49_blocked");
            GD.Print($"[auto] build49: chest in the way: hint '{menu.CursorHintText.Replace("\n", " / ")}', framed {framed} ok={says && framed}");

            // 3) A storehouse on trees: a site at once, paid; the hero clears its ground, then builds.
            int planted = 0, tx = ox + 1, tz = oz - 6;
            foreach (var (dx, dz) in new[] { (1, -6), (6, -6), (-4, -8), (6, 8), (-4, 8), (0, -10) }) // 0.49: a piece where trees may stand
            {
                if (planted > 0) break;
                (tx, tz) = (ox + dx, oz + dz);
                planted = _authority.DebugPlantGrownTrees(tx, tz, 2, 4, 3);
            }
            await Wait(0.6);
            var tree = _authority.Nodes.Near(tx, tz, 5).Where(n => n.Id.Kind == ResourceKind.Tree && !_authority.Changes.IsDepleted(n.Id)).Select(n => n.Facts).FirstOrDefault();
            int lx = (int)Math.Floor(tree.X) - 1, lz = (int)Math.Floor(tree.Z) - 1;
            await Point(lager, lx, lz);
            string clears = menu.CursorHintText;
            bool orange = menu.PreviewLook == PlacementLook.Clear && view.ObstacleNodes.Count >= 1;
            await Shot(dir, "build49_clears");
            int wood0 = _session.Village.Count(team, wood), cost = lager.Cost.Where(c => c.Item == wood).Sum(c => c.Amount);
            string problem = menu.PlaceClick(lx, lz, false);
            await Frames(3);
            var site = FoundAt(lager, (lx, lz));
            int waits = site?.Clear?.Count ?? 0;
            bool paid = _session.Village.Count(team, wood) == wood0 - cost;
            bool clearing = await WaitFor(() => AutoClearing != null, 15);
            await Shot(dir, "build49_hero_clears");
            bool free = site != null && await WaitFor(() => store.Get(site.Id) is { Clear: null }, 90);
            bool builds = site != null && await WaitFor(() => p.IsBuilding && p.BuildSiteId == site.Id, 20);
            GD.Print($"[auto] build49: storehouse on {planted} trees: hint '{clears}' orange {orange}; '{problem ?? "ok"}' site #{site?.Id} waits for {waits}, paid {paid}, hero clears {clearing}, ground free {free}, hero builds {builds} ok={planted > 0 && orange && waits > 0 && paid && clearing && free && builds}");
            CancelAutoBuild();
            if (site != null) menu.RemoveBuilding(store.Get(site.Id));

            // 4) A wall around the chest: the gap is named at the mouse; the next line goes on at the last end; undo.
            await Look(ox, oz + 3, 30f, 58f);
            menu.Open();
            menu.Select(pal.Id);
            await Frames(2);
            wood0 = _session.Village.Count(team, wood);
            menu.BeginWallLine(ox - 12, oz - 2);
            await Point(pal, ox - 1, oz - 2);
            string lineHint = menu.CursorHintText;
            bool gap = menu.Line is { Ok: 11 } && lineHint.Contains("1 Feld blockiert") && lineHint.Contains(named) && view.ObstacleBuildings.Contains(chest.Id);
            await Shot(dir, "build49_line");
            string sent = menu.EndWallLine(ox - 1, oz - 2);
            await Frames(3);
            int Pieces() => store.All.Count(b => b.Def == pal.Id && !first.Contains(b.Id));
            int one = Pieces();
            bool stays = menu.Selected?.Id == pal.Id;
            await Point(pal, ox, oz - 1); // one cell beside the last end
            bool snapped = menu.LineSnapped;
            menu.BeginWallLine(ox - 1, oz - 2);
            await Point(pal, ox - 1, oz + 5);
            string drawn = menu.Line is { } l2 ? $"{l2.Standing}+{l2.Ok} of {l2.Cells.Count}" : "none";
            snapped &= menu.Line is { Standing: 1, Ok: >= 5 };
            menu.EndWallLine(ox - 1, oz + 5);
            await Frames(3);
            int both = Pieces();
            bool pay = _session.Village.Count(team, wood) == wood0 - both * each;
            // Counted around each step: workers may bring wood in between.
            int before = _session.Village.Count(team, wood);
            PressCtrl(Key.Z);
            await Frames(1);
            int back1 = Pieces(), wood1 = _session.Village.Count(team, wood) - before;
            await Frames(2);
            before = _session.Village.Count(team, wood);
            menu.Undo();
            await Frames(1);
            int wood2 = _session.Village.Count(team, wood) - before;
            bool allBack = Pieces() == 0 && wood1 == (both - one) * each && wood2 == one * each && !menu.CanUndo;
            GD.Print($"[auto] build49: line hint '{lineHint.Replace("\n", " / ")}' gap {gap}, '{sent ?? "ok"}' {one} pieces, tool stays {stays}, second line {both - one} (goes on {snapped}: {drawn}), paid {pay}; Strg+Z leaves {back1}, twice nothing, wood back {wood1} + {wood2} {allBack} ok={gap && one == 11 && stays && both > one && snapped && pay && back1 == one && allBack}");

            // 5) A finished wall: Strg-click takes the line, Strg+Z stops it; Strg-rectangle takes it too.
            for (int i = 0; i < 10; i++) Put(pal.Id, ox - 4 + i, oz + 2);
            var piece = Put(pal.Id, ox + 6, oz + 2);
            await Frames(3);
            _authority.TimedDemolish = true;
            menu.Close();
            PressKey(Key.Delete);
            await Wait(0.3);
            menu.PointerOverride = ScreenAt(ox + 6.5, oz + 2.5, 0.5f);
            menu.CtrlOverride = true;
            await Wait(0.3);
            await Shot(dir, "build49_remove_line");
            int shown = view.RemovalShown;
            menu.SetMode(BuildMenu.Mode.None);
            await Frames(3);
            int left = view.RemovalShown;
            menu.SetMode(BuildMenu.Mode.Remove);
            await Frames(3);
            GD.Print($"[auto] build49: red boxes {shown}, after leaving the tool {left}, back {view.RemovalShown} ok={shown > 0 && left == 0 && view.RemovalShown == shown}");
            menu.BeginMark(menu.PointerOverride.Value, false, true);
            menu.EndMark(menu.PointerOverride.Value);
            await Frames(3);
            int Razed() => store.All.Count(b => b.Def == pal.Id && b.Demolish != null && !first.Contains(b.Id));
            int razed = Razed();
            bool canUndo = await WaitFor(() => menu.CanUndo, 2);
            PressCtrl(Key.Z);
            await Frames(3);
            int stopped = Razed();
            Vector2 from = ScreenAt(ox - 5, oz + 1, 0f), to = ScreenAt(ox + 8, oz + 4, 0f);
            menu.PointerOverride = from;
            menu.BeginMark(from, false, true);
            menu.PointerOverride = to;
            await Wait(0.3);
            await Shot(dir, "build49_remove_box");
            menu.EndMark(to);
            await Frames(3);
            int boxed = Razed();
            menu.CtrlOverride = null;
            menu.PointerOverride = null;
            GD.Print($"[auto] build49: Strg-click on a wall of 11: shown {shown}, torn down {razed}, undo {canUndo} leaves {stopped}, Strg-rectangle {boxed} ok={shown == 11 && razed == 11 && canUndo && stopped == 0 && boxed == 11}");
            menu.Undo();
            await Frames(3);

            // 6) The pipette: the chest under the mouse comes into the hand; nothing there = back to the menu.
            menu.Close();
            await Frames(2);
            menu.PointerOverride = ScreenAt(chest.X + 0.5, chest.Z + 0.5, 0.4f);
            await Frames(2);
            PressKey(Key.K);
            await Frames(3);
            bool pipette = menu.Current == BuildMenu.Mode.Place && menu.Selected?.Id == chestDef.Id;
            menu.PointerOverride = null;
            menu.Close();
            GD.Print($"[auto] build49: pipette over the chest takes {menu.Selected?.Id ?? "nothing"} ok={pipette}");

            // 7) A window knows how to tear its building down: the button with its refund, and Entf.
            await Look(chest.X + 2, chest.Z + 2, 22f, 55f);
            _hud.Storage.Open(chest.Id);
            await Wait(0.5);
            var strip = OpenDemolishStrip;
            string info = strip?.InfoText ?? "";
            await Shot(dir, "build49_window");
            PressKey(Key.Delete);
            await Frames(4);
            bool byKey = store.Get(chest.Id)?.Demolish != null && menu.Current != BuildMenu.Mode.Remove;
            await Wait(0.4);
            string stop = strip?.ButtonText ?? "";
            if (strip != null) Click(strip.ButtonRect.GetCenter());
            await Frames(4);
            bool byButton = store.Get(chest.Id) is { Demolish: null };
            GD.Print($"[auto] build49: chest window: '{info}', Entf tears it down {byKey}, then '{stop}' stops it {byButton} ok={info != "" && byKey && byButton}");
            _hud.Storage.Close();
        }
        finally
        {
            window.Size = size0;
            menu.CtrlOverride = null;
            menu.PointerOverride = null;
            menu.Close();
            _hud.Storage.Close();
            CancelAutoBuild();
            _authority.TimedDemolish = timed0;
            _authority.ConstructionSites = sites0;
            _session.Actions.Send(new MarkNodesCommand(MarkNodesCommand.Clear));
            foreach (var b in store.All.Where(b => !first.Contains(b.Id) && b.Def != "building.town_center").ToList())
            {
                store.Remove(b.Id);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
            if (bag0 != null) _session.Inventory.LoadData(bag0);
            await Frames(2);
        }
    }

    /// <summary>A key with Strg held (tours).</summary>
    void PressCtrl(Key key)
    {
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, CtrlPressed = true, Pressed = down });
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Host: puts a chest for the guest's wall and store, sees the guest's sites come and go and their price come back exactly.
    /// Guest: 40 m away from it, a wall over the chest: paid sites at once and the gap named; "Rückgängig"; a piece on a tree
    /// marks it for the clan, cancelling takes the mark away.
    /// </summary>
    async Task MpSites49(bool host)
    {
        const string wood = "item.wood";
        var p = _world.Player;
        int team = VillageRules.LocalTeam;
        var pal = BuildingDatabase.Get(DefenseRules.Palisade);
        int each = pal.Cost.Where(c => c.Item == wood).Sum(c => c.Amount);
        int Sites() => _session.Buildings.All.Count(b => b.Def == pal.Id && b.Construction != null);
        if (host)
        {
            var sites0 = _authority.ConstructionSites;
            _authority.ConstructionSites = _ => true; // as in the game; the test worlds finish most buildings at once
            _authority.VillageDeposit(team, wood, 200);
            var spot = OpenGround(pal, p.WorldX - 25, p.WorldZ + 20, half: 6, maxR: 200, noUnits: true);
            if (spot is { } s)
            {
                var b = _session.Buildings.Add(new Building { Def = "building.chest", X = (int)Math.Floor(s.X), Z = (int)Math.Floor(s.Z), Owner = "tour49", Team = team });
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            }
            int stock = _authority.VillageCount(team, wood);
            bool nine = await WaitFor(() => !InGame || Sites() == 8, 90);
            int paid = stock - _authority.VillageCount(team, wood);
            bool gone = await WaitFor(() => !InGame || Sites() == 0, 60);
            await Wait(1);
            int left = stock - _authority.VillageCount(team, wood);
            GD.Print($"[mp] sites49: host: chest {spot != null}, the guest's 8 sites {nine} paid {paid}, taken back {gone}, wood missing {left} ok={nine && paid == 8 * each && gone && left == 0}");
            bool tree = await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == pal.Id && SiteRules.Waits(b)), 60);
            var site = _session.Buildings.All.FirstOrDefault(b => b.Def == pal.Id && SiteRules.Waits(b));
            var node = site?.Clear?.FirstOrDefault()?.Node;
            bool marked = node is { } id && _markSet.Has(id);
            bool off = await WaitFor(() => !InGame || (Sites() == 0 && node is { } n && !_markSet.Has(n)), 60);
            _authority.ConstructionSites = sites0;
            GD.Print($"[mp] sites49: host: site on a tree {tree}, marked for the clan {marked}, cancelled: mark gone {off} ok={tree && marked && off}");
            return;
        }
        await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Owner == "tour49"), 60);
        if (_session.Buildings.All.FirstOrDefault(b => b.Owner == "tour49") is not { } chest)
        {
            GD.Print("[mp] sites49: guest: no chest seen ok=False");
            return;
        }
        _world.TeleportPlayer(chest.X - 40, chest.Z);
        await Wait(2);
        var menu = _hud.Build;
        menu.Open();
        menu.Select(pal.Id);
        await Frames(2);
        menu.BeginWallLine(chest.X - 4, chest.Z);
        string sent = menu.EndWallLine(chest.X + 4, chest.Z);
        bool all = await WaitFor(() => !InGame || Sites() == 8, 15);
        await Wait(1);
        string told = _hud.Feed.LastMessage;
        bool gap = told.Contains(SiteRules.BlockedBy(BuildingDatabase.Get("building.chest"), null));
        await Wait(2);
        bool undo = menu.Undo();
        bool back = await WaitFor(() => !InGame || Sites() == 0, 15);
        GD.Print($"[mp] sites49: guest: wall over the chest from 40 m '{sent ?? "ok"}' 8 sites {all}, told '{told}', undo {undo} {back} ok={all && gap && undo && back}");
        await Wait(4);
        // A piece on a tree.
        Building on = null;
        foreach (var t in _world.Resources.Near(p.WorldX, p.WorldZ, 60).Where(n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && !_markSet.Has(n.Id)).Take(60).ToList())
        {
            int x = (int)Math.Floor(t.X), z = (int)Math.Floor(t.Z);
            if (menu.CheckPreview(pal, x, z, 0, false, 0) != null) continue;
            _session.Actions.Send(new PlaceBuildingCommand(pal.Id, x, z, 0));
            await WaitFor(() => !InGame || (on = _session.Buildings.All.FirstOrDefault(b => b.Def == pal.Id && b.X == x && b.Z == z)) != null, 6);
            break;
        }
        bool waits = on != null && SiteRules.Waits(on);
        bool seen = await WaitFor(() => !InGame || _markSet.Count > 0, 6);
        await Wait(3);
        if (on != null) menu.RemoveBuilding(on);
        bool gone2 = await WaitFor(() => !InGame || (on != null && _session.Buildings.Get(on.Id) == null), 10);
        GD.Print($"[mp] sites49: guest: a piece on a tree waits {waits}, mark seen {seen}, cancelled {gone2} ok={waits && seen && gone2}");
        menu.Close();
        await Wait(3);
    }
}
