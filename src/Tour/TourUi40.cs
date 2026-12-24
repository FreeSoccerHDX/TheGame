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

// 0.40 UI package (agent U): tour step "ui40" and multiplayer step "ui40" (tools/mp_test.ps1 group "ui40"). Code:
// src/Main/MainResearchPerks.cs (clicks in the free camera, windows from afar), src/UI/RemoteView.cs, BuildMenuOrder,
// CraftSources, OccupantsSection, GameAuthority.Occupants.cs.
public partial class Main
{
    /// <summary>The building windows that are open right now ("village", "storage", "research", "troops", "upgrade"; "" = none).</summary>
    string OpenBuildingWindows() => string.Join("+", new[]
    {
        VillageWindow.Find(_hud)?.IsOpen == true ? "village" : null, _hud.Storage.IsOpen ? "storage" : null,
        ResearchWindow.Find(_hud)?.IsOpen == true ? "research" : null, TroopWindow.Find(_hud)?.IsOpen == true ? "troops" : null,
        UpgradeWindow.Find(_hud)?.IsOpen == true ? "upgrade" : null,
    }.Where(x => x != null));

    void CloseBuildingWindows()
    {
        VillageWindow.Find(_hud)?.Close();
        _hud.Storage.Close();
        ResearchWindow.Find(_hud)?.Close();
        TroopWindow.Find(_hud)?.Close();
        UpgradeWindow.Find(_hud)?.Close();
        CloseWindows49();
    }

    /// <summary>
    /// Tour step "ui40" (list workers,village before it): card order and tags of the build menu ("ui40_menu_*"), real
    /// clicks in the free camera with "Gedankenlenkung" (town centre near and far, a far hut, troop building; without the
    /// research a message; a worker is selected and sent to a tree), the far town centre with its tabs and a far chest
    /// look-only until the hero stands next to it, "Rausholen" (list at once, stays out although the work distribution
    /// changes), and where arrows are made (tooltip, hint with a bow). Prints "[auto] ui40: … ok=…".
    /// </summary>
    async Task TourUi40(string dir)
    {
        var p = _world?.Player;
        var rig = _world?.Rig;
        var units = _world?.Units;
        int team = VillageRules.LocalTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null);
        if (p == null || _authority == null || tc == null || units == null)
        {
            GD.Print("[auto] ui40: setup ok=False (no player, authority or town centre)");
            return;
        }
        var menu = _hud.Build;
        bool mind0 = LocalNoReachLimit;
        double hx = p.WorldX, hz = p.WorldZ;
        var jobs0 = new Dictionary<string, int>(_session.Village.JobsOf(team) ?? new Dictionary<string, int>());
        var made = new List<Building>();
        var spawned = new List<long>();
        var window = GetWindow();
        var size0 = window.Size;
        Vector2 At(double x, double z, float up) =>
            rig.Camera.UnprojectPosition(new Vector3((float)(x - _world.OriginX), Math.Max(p.GroundAt(x, z), 0f) + up, (float)(z - _world.OriginZ)));
        async Task LookAt(double x, double z, float zoom = 26f)
        {
            rig.SetFreeMode(true);
            rig.Focus = new Vector3((float)(x - _world.OriginX), p.GroundAt(x, z), (float)(z - _world.OriginZ));
            rig.ZoomTo(zoom, 58f);
            await Wait(1.2);
        }
        Building Put(string defId, double x, double z, List<SlotData> storage = null)
        {
            var b = _authority.Buildings.Add(new Building { Def = defId, X = (int)Math.Floor(x), Z = (int)Math.Floor(z), Team = team, Storage = storage });
            if (b != null) made.Add(b);
            return b;
        }
        try
        {
            CloseBuildingWindows();
            menu.Close();
            _hud.Crafting.Close();
            units.ClearSelection();
            _authority.SetJobPriorities(team, JobRules.OffPriorities);

            // 1) Order and tags.
            menu.Open();
            bool order = true;
            string shownOrder = "";
            foreach (var category in menu.Categories.ToList())
            {
                if (!BuildMenuOrder.Lists.TryGetValue(category, out var list)) continue;
                menu.ShowCategory(category);
                await Frames(2);
                var cards = menu.VisibleCards.ToList();
                var want = list.Where(cards.Contains).ToList();
                order &= cards.Where(list.Contains).SequenceEqual(want) && cards.Take(want.Count).SequenceEqual(want);
                if (category == "Verteidigung") shownOrder = string.Join(", ", cards.Select(c => BuildingDatabase.Get(c).Name));
                if (category is "Verteidigung" or "Produktion" or "Wege" or "Energie" or "Lager") await Shot(dir, "ui40_menu_" + category.ToLowerInvariant());
            }
            window.Size = new Vector2I(1280, 720);
            menu.ShowCategory("Verteidigung");
            await Wait(0.5);
            await Shot(dir, "ui40_menu_verteidigung_720p");
            window.Size = size0;
            await Wait(0.3);
            bool tags = menu.CardBadge(ForestryRules.WoodcutterHut) == "Dorf" && menu.CardBadge(PortalRules.Portal) == "Dorf" && menu.CardBadge("building.lamp") == "Dorf"
                        && menu.CardBadge("building.chest") == "Spieler" && menu.CardBadge("building.palisade") == "";
            menu.Close();
            GD.Print($"[auto] ui40: build menu: Verteidigung '{shownOrder}', every tab in its order {order}, tags {tags} ok={order && tags}");

            // 2) Free camera: real clicks.
            var tf = tc.GetFootprint();
            var hutDef = BuildingDatabase.Get(ForestryRules.WoodcutterHut);
            var rangeDef = BuildingDatabase.Get(MilitaryRules.ArcheryRange);
            var ground = OpenGround(rangeDef, tf.CenterX + 34, tf.CenterZ + 10, 9, 160, noUnits: true);
            if (ground is not { } o)
            {
                GD.Print("[auto] ui40: no open ground ok=False");
                return;
            }
            var range = Put(rangeDef.Id, o.X - 8, o.Z - 6);
            var hut = Put(hutDef.Id, o.X + 3, o.Z - 6);
            var chest = Put("building.chest", o.X + 1, o.Z + 5, new List<SlotData> { new() { Slot = 0, Item = "item.stone", Count = 9 } });
            var house = Put(VillageRules.House, o.X + 5, o.Z + 3);
            string notice = "";
            void OnMessage(GameEvent e) { if (e is NoticeEvent n) notice = n.Text; }

            await SetPerkForTest(ResearchPerks.MindControl, false);
            var results = new List<string>();
            bool clicks = true;
            async Task<string> ClickBuilding(Building b, float up = 1.2f, bool walks = false)
            {
                var f = b.GetFootprint();
                await LookAt(f.CenterX, f.CenterZ);
                double x0 = p.WorldX, z0 = p.WorldZ;
                var at = At(f.CenterX, f.CenterZ, up);
                bool picked = p.PickBuilding(at)?.Id == b.Id;
                Click(at);
                await Wait(0.8);
                string open = OpenBuildingWindows();
                bool stays = Dist(x0, z0, p.WorldX, p.WorldZ) < 0.5 && !p.HasTarget;
                results.Add(Inv($"{BuildingDatabase.Get(b.Def).Name} {f.DistanceTo(p.WorldX, p.WorldZ):0} m: '{open}' picked {picked} hero stays {stays}"));
                clicks &= picked && (walks || stays); // 0.42: without a way to open from afar the hero walks there
                return open;
            }
            async Task Stand(double x, double z, double away)
            {
                var s = OpenGround(BuildingDatabase.Get("building.chest"), x - away, z - away * 0.3, 1, 40);
                _world.TeleportPlayer(s?.X ?? x - away, s?.Z ?? z - away * 0.3);
                await Wait(0.4);
            }
            await Stand(tf.CenterX, tf.CenterZ, 9);
            // 0.42: without the research a far click sends the hero there and the window opens on arrival.
            string without = await ClickBuilding(tc, walks: true);
            bool walking = p.UseTarget?.Id == tc.Id || OpenBuildingWindows() == "village";
            bool arrived = await WaitFor(() => OpenBuildingWindows() == "village", 25);
            CloseBuildingWindows();
            bool refusedWithout = without == "" && walking && arrived;
            await Stand(tf.CenterX, tf.CenterZ, 9);
            await SetPerkForTest(ResearchPerks.MindControl, true);
            string nearTc = await ClickBuilding(tc);
            await Shot(dir, "ui40_free_near");
            CloseBuildingWindows();
            rig.SetFreeMode(false);
            await Stand(tf.CenterX, tf.CenterZ, 42);
            string farTc = await ClickBuilding(tc);
            var vw = VillageWindow.Find(_hud);
            vw.ShowTab(VillageWindow.TabWork);
            await Wait(0.5);
            bool workTab = vw.IsOpen && vw.TabRect(VillageWindow.TabWork).Size.X > 0 && vw.Jobs.IsVisibleInTree();
            await Shot(dir, "ui40_far_arbeit");
            int stone0 = JobRules.Priority(_session.Village.JobsOf(team), JobCategory.Stone);
            Click(vw.JobButtonRect(JobCategory.Stone).GetCenter());
            bool jobSet = await WaitFor(() => JobRules.Priority(_session.Village.JobsOf(team), JobCategory.Stone) != stone0, 3);
            vw.ShowTab(VillageWindow.TabStock);
            _authority.VillageDeposit(team, "item.wood", 30);
            _session.Inventory.Add("item.stone", 3);
            await Wait(0.5);
            int wood0 = _session.Village.Count(team, "item.wood");
            bool pressed = vw.PressTake("item.wood", 5) | vw.PressDeposit();
            await Wait(0.6);
            bool book0 = StockHistoryRules.Unlocked(_session.Tech.Of(team));
            await SetPerkForTest(StockHistoryRules.Tech, true);
            await WaitFor(() => vw.HistoryEnabled, 4);
            await Frames(3);
            Click(vw.HistoryButtonRect.GetCenter());
            await Wait(0.4);
            bool history = vw.History.IsOpen;
            await Shot(dir, "ui40_far_verlauf");
            vw.History.Close();
            await SetPerkForTest(StockHistoryRules.Tech, book0);
            bool lookOnly = vw.OutOfReach && vw.FarText == RemoteView.TextFar && !vw.TakeEnabled && !vw.DepositEnabled && !pressed && _session.Village.Count(team, "item.wood") == wood0
                            && _hud.Inventory.QuickMove == null;
            await Shot(dir, "ui40_far_lager");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            await Shot(dir, "ui40_far_lager_720p");
            window.Size = size0;
            vw.ShowTab(VillageWindow.TabVillage);
            await Wait(0.4);
            bool noTrain = !vw.CanTrain;
            await Shot(dir, "ui40_far_dorf");
            bool researchButton = vw.PressResearch();
            await Wait(0.4);
            researchButton &= ResearchWindow.Find(_hud)?.IsOpen == true;
            CloseBuildingWindows();
            string farHut = await ClickBuilding(hut);
            await Shot(dir, "ui40_far_hut");
            bool hutTag = _hud.Storage.IsOpen && RoleTagText() == BuildingRoleRules.VillageLabel;
            CloseBuildingWindows();
            string farRange = await ClickBuilding(range);
            bool troopsFar = TroopWindow.Find(_hud) is { } tw && tw.OutOfReach;
            await Shot(dir, "ui40_far_troops");
            CloseBuildingWindows();
            string farChest = await ClickBuilding(chest, 0.4f);
            bool chestLook = _hud.Storage.OutOfReach && _hud.Storage.FarText == RemoteView.TextFar && !_hud.Storage.AcceptsItems && _hud.Storage.ItemCount("item.stone") == 9;
            _hud.Storage.TakeSlot(0, 0);
            await Wait(0.5);
            chestLook &= chest.Storage.Sum(s => s.Count) == 9;
            await Shot(dir, "ui40_far_chest");
            _world.TeleportPlayer(chest.GetFootprint().CenterX - 1.4, chest.GetFootprint().CenterZ);
            await Wait(0.6);
            bool live = _hud.Storage.IsOpen && !_hud.Storage.OutOfReach && _hud.Storage.AcceptsItems;
            _hud.Storage.TakeSlot(0, 0);
            live &= await WaitFor(() => chest.Storage.Sum(s => s.Count) == 0, 3);
            CloseBuildingWindows();
            bool opened = nearTc == "village" && farTc == "village" && farHut == "storage" && farRange == "troops" && farChest == "storage";
            GD.Print($"[auto] ui40: free camera: without the research '{without}' walks there and opens {refusedWithout}; {string.Join("; ", results)} ok={refusedWithout && clicks && opened && hutTag}");
            GD.Print($"[auto] ui40: far town centre: tab Arbeit {workTab}, priority set {jobSet}, Lager look-only {lookOnly} ('{vw.FarText}'), Lager-Verlauf opens {history}, no training {noTrain}, research button {researchButton} ok={workTab && history && jobSet && lookOnly && noTrain && researchButton}");
            GD.Print($"[auto] ui40: far chest look-only {chestLook}, troop building look-only {troopsFar}, next to the chest it works at once {live} ok={chestLook && troopsFar && live}");

            // 3) Free camera: a worker is selected by click and sent to a tree by right click.
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            var wf = house.GetFootprint();
            long wid = _authority.SpawnWorker(team, wf.X0 - 2.5, wf.Z0 - 0.5);
            spawned.Add(wid);
            await LookAt(wf.X0 - 2.5, wf.Z0 - 0.5, 14f);
            var w = _authority.Units.Get(wid);
            Click(At(w.X, w.Z, 0.6f));
            await Frames(4);
            bool selected = units.Selected.Count == 1 && units.Selected.First() == wid;
            var tree = FindNode(w.X, w.Z, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 60);
            bool ordered = false;
            if (tree != null)
            {
                await LookAt(tree.X, tree.Z, 16f);
                Click(At(tree.X, tree.Z, 0.8f), MouseButton.Right);
                ordered = await WaitFor(() => w.Order == UnitOrder.Gather, 3);
            }
            GD.Print($"[auto] ui40: free camera: worker selected by click {selected}, right click on a tree: order {w.Order} ok={selected && (ordered || tree == null)}");
            units.ClearSelection();
            rig.SetFreeMode(false);

            // 4) "Rausholen": gone from the list at once, stays out although the work distribution changes.
            _world.TeleportPlayer(wf.X0 - 1.5, wf.Z0 - 1.5);
            await Wait(0.4);
            _session.Actions.Send(new DebugOccupantCommand(wid, house.Id));
            OpenWorkBuilding(house.Id);
            var occ = OccupantsSection.Last;
            bool listed = await WaitFor(() => (occ = OccupantsSection.Last) != null && occ.BuildingId == house.Id && occ.Listed.Contains(wid), 4);
            await Shot(dir, "ui40_rausholen_vorher");
            occ?.KickButton(wid)?.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(0.3);
            bool gone = occ != null && !occ.Listed.Contains(wid) && w.Activity != UnitActivity.Inside;
            await Shot(dir, "ui40_rausholen");
            bool stays2 = true;
            for (int i = 0; i < 5; i++)
            {
                _authority.SetJobPriorities(team, JobRules.DefaultPriorities); // each change sent him back to work at once before 0.40
                await Wait(4);
                stays2 &= w.Order == UnitOrder.Idle && w.Activity != UnitActivity.Inside && !occ.Listed.Contains(wid);
            }
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            // Somebody who goes in while the window is open appears by himself.
            _session.Actions.Send(new DebugOccupantCommand(wid, house.Id));
            bool follows = await WaitFor(() => occ.Listed.Contains(wid), 3);
            CloseBuildingWindows();
            GD.Print($"[auto] ui40: Rausholen: listed {listed}, gone after 0.3 s {gone}, still out after 20 s with the work distribution changed five times {stays2} ('{w.WaitReason}'), the open list follows {follows} ok={listed && gone && stays2 && follows}");

            // 5) Arrows: where are they made.
            var tip = new ItemTooltip { Name = "Ui40Tip", Position = new Vector2(360, 160) };
            _hud.AddChild(tip);
            tip.SetItem(new ItemStack(GearRules.Arrows, 10));
            tip.Visible = true;
            var tip2 = new ItemTooltip { Name = "Ui40Tip2", Position = new Vector2(700, 160) };
            _hud.AddChild(tip2);
            tip2.SetItem(new ItemStack("item.planks", 10));
            tip2.Visible = true;
            var tip3 = new ItemTooltip { Name = "Ui40Tip3", Position = new Vector2(1040, 160) };
            _hud.AddChild(tip3);
            tip3.SetItem(new ItemStack(GearRules.Bow, 1));
            tip3.Visible = true;
            await Wait(0.3);
            await Shot(dir, "ui40_tooltip");
            string madeIn = tip.MadeInText;
            tip.QueueFree();
            tip2.QueueFree();
            tip3.QueueFree();
            var inv = _session.Inventory;
            var weapon0 = inv.Gear(GearRules.Weapon);
            int arrows0 = inv.Count(GearRules.Arrows);
            inv.Remove(GearRules.Arrows, arrows0);
            _session.Actions.EventReceived += OnMessage;
            notice = "";
            inv.SetGear(GearRules.Weapon, new ItemStack("item.wood_club", 1));
            inv.Add(GearRules.Bow, 1);
            int bow = Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == GearRules.Bow);
            string seen = "";
            void OnHint(GameEvent e) { if (e is NoticeEvent n && n.Text.Contains("Keine Pfeile")) seen = n.Text; }
            _session.Actions.EventReceived += OnHint;
            _session.Actions.Send(new EquipCommand(bow));
            await WaitFor(() => seen != "", 3);
            _session.Actions.EventReceived -= OnHint;
            _session.Actions.EventReceived -= OnMessage;
            var hero = CharacterWindow.Find(_hud);
            HeroInventoryDock.Find(_hud)?.ToggleHero();
            hero?.ShowTab(CharacterWindow.TabEquipment);
            await Wait(0.5);
            string fight = (hero?.FindChild("FightText", true, false) as Label)?.Text ?? "";
            await Shot(dir, "ui40_bow_no_arrows");
            HeroInventoryDock.Find(_hud)?.CloseAll();
            inv.SetGear(GearRules.Weapon, weapon0);
            inv.Remove("item.wood_club", 1);
            if (arrows0 > 0) inv.Add(GearRules.Arrows, arrows0);
            bool arrows = madeIn.Contains("Waffenwerkbank") && seen.Contains("Waffenwerkbank") && fight.Contains("Keine Pfeile") && fight.Contains("Waffenwerkbank");
            GD.Print($"[auto] ui40: arrows: tooltip '{madeIn.Replace("\n", " ")}', notice '{seen}', hero window names it {fight.Contains("Keine Pfeile")} ok={arrows}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] ui40 failed: {e}");
            GD.Print($"[auto] ui40: exception ok=False {e.Message}");
        }
        finally
        {
            window.Size = size0;
            menu.Close();
            CloseBuildingWindows();
            units.ClearSelection();
            rig.SetFreeMode(false);
            foreach (var id in spawned) _authority.RemoveUnit(id);
            foreach (var b in made)
                if (_session.Buildings.Get(b.Id) != null) _session.Buildings.Remove(b.Id);
            _authority.SetJobPriorities(team, jobs0);
            await SetPerkForTest(ResearchPerks.MindControl, mind0);
            _world.TeleportPlayer(hx, hz);
            await Frames(3);
        }
    }

    /// <summary>"Dorfgebäude" / "Spielergebäude" as the open storage window shows it next to its title (tests).</summary>
    string RoleTagText() => BuildingRoleRules.Label(BuildingDatabase.Get(_session.Buildings.Get(_hud.Storage.BuildingId)?.Def)) ?? "";

    /// <summary>
    /// A screen point on the visible part of a building that a left click means the building with (no unit, no pile, no
    /// other building in front of it); null with what covers the last one tried.
    /// </summary>
    Vector2? FreePointOn(Building b, out string why)
    {
        why = "outside the view";
        var f = b.GetFootprint();
        var cam = _world.Rig.Camera;
        var view = GetViewport().GetVisibleRect();
        foreach (float up in new[] { 1.2f, 2.2f, 0.6f })
        foreach (var (u, v) in new[] { (0.5, 0.5), (0.35, 0.5), (0.65, 0.5), (0.5, 0.35), (0.5, 0.65), (0.25, 0.25), (0.75, 0.25), (0.25, 0.75), (0.75, 0.75) })
        {
            double x = f.X0 + (f.X1 - f.X0) * u, z = f.Z0 + (f.Z1 - f.Z0) * v;
            var world = new Vector3((float)(x - _world.OriginX), _world.Player.GroundAt(x, z) + up, (float)(z - _world.OriginZ));
            if (cam.IsPositionBehind(world)) continue;
            var at = cam.UnprojectPosition(world);
            if (!view.HasPoint(at)) continue;
            if (_world.Units?.PickUnit(at) is { } unit) why = $"unit #{unit.Id} {unit.Kind} in front";
            else if (_world.Player.PickPile(at) is { } pile) why = $"pile #{pile.Id} in front";
            else if (_world.Player.PickBuilding(at) is var hit && hit?.Id != b.Id) why = $"hits building #{hit?.Id ?? 0} {hit?.Def}";
            else return at;
        }
        return null;
    }

    /// <summary>
    /// MP step "ui40" (role a): with "Gedankenlenkung" the client opens her far town centre by a click in the free camera
    /// (village window), taking out, putting in and the far chest are refused by the server ("Zu weit entfernt"), the work
    /// distribution works; a worker taken out of a house leaves the open window's list at once and stays out although the
    /// work distribution changes. Prints "[mp] ui40: … ok=…".
    /// </summary>
    async Task MpUi40()
    {
        var a = _session.Actions;
        var p = _world.Player;
        var rig = _world.Rig;
        int team = VillageRules.LocalTeam;
        bool mind0 = LocalNoReachLimit;
        double hx = p.WorldX, hz = p.WorldZ;
        var jobs0 = new Dictionary<string, int>(_session.Village.JobsOf(team) ?? new Dictionary<string, int>());
        Building chest = null;
        // The mouse of an earlier step may rest at a window edge: it would pan the free camera away from the house.
        float edgePan = rig.EdgePanMargin;
        rig.EdgePanMargin = 0f;
        // Without a screen the window is 64 x 64: whatever the HUD shows covers the house and takes the click.
        var layout0 = (Size: GetWindow().Size, Scale: GameSettings.Current.UiScale, Name: "before");
        try
        {
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null);
            if (tc == null)
            {
                GD.Print("[mp] ui40: no town centre ok=False");
                return;
            }
            var chestDef = BuildingDatabase.Get("building.chest");
            foreach (var c in chestDef.Cost)
                if (_session.Inventory.Count(c.Item) < c.Amount) a.Send(new DebugHeroItemsCommand(c.Item, c.Amount - _session.Inventory.Count(c.Item)));
            await WaitFor(() => !InGame || chestDef.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount), 8);
            if (!InGame) return;
            chest = await MpPlace(chestDef);
            a.Send(new DebugHeroItemsCommand("item.stone", 4));
            await WaitFor(() => !InGame || _session.Inventory.Count("item.stone") >= 4, 6);
            if (chest != null)
            {
                // Near a cave mouth the chest finds its place some metres away: she walks up to it.
                p.WalkTo(chest.X + 0.5, chest.Z - 1.0);
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, chest.X + 0.5, chest.Z + 0.5) < 2.2, 15);
                await Wait(0.5);
                int slot = Enumerable.Range(0, _session.Inventory.SlotCount).First(i => _session.Inventory[i].Item == "item.stone");
                a.Send(new StorageTransferCommand(chest.Id, true, slot, 0, 2));
                await WaitFor(() => !InGame || (_session.Buildings.Get(chest.Id)?.Storage?.Sum(s => s.Count) ?? 0) == 2, 5);
            }
            if (!InGame) return;

            // 1) From afar.
            await SetPerkForTest(ResearchPerks.MindControl, true);
            var tf = tc.GetFootprint();
            // She walks (the server corrects a teleport of a client) until both the town centre and the chest are out of reach.
            bool Away() => tf.DistanceTo(p.WorldX, p.WorldZ) > 14 && (chest == null || Dist(p.WorldX, p.WorldZ, chest.X, chest.Z) > 14);
            foreach (var (ox, oz) in new[] { (22.0, -14.0), (-22.0, -14.0), (22.0, 14.0), (-22.0, 14.0) })
                if (InGame && !Away()) await WalkBy(ox, oz, 10);
            if (!InGame) return;
            bool walked = Away();
            await Wait(1.5); // the server follows the hero
            await SetLayout38((new Vector2I(1280, 720), 1, "720p"));
            rig.SetFreeMode(true);
            rig.Focus = new Vector3((float)(tf.CenterX - _world.OriginX), p.GroundAt(tf.CenterX, tf.CenterZ), (float)(tf.CenterZ - _world.OriginZ));
            rig.ZoomTo(28, 58);
            var mouse = GetViewport().GetMousePosition();
            var size = GetViewport().GetVisibleRect().Size;
            GD.Print(Inv($"[mp] ui40: window was {layout0.Size.X} x {layout0.Size.Y}, mouse at ({mouse.X:0}, {mouse.Y:0}) of {size.X:0} x {size.Y:0}, window focused {DisplayServer.WindowIsFocused()}, edge pan margin {edgePan:0} px off for the step"));
            await Wait(1.5);
            // 0.49 (r43c, r471a: three clicks on the middle opened nothing): she clicks a part of the house in view that no
            // worker or pile covers (they take the click, as in the game), once the camera stands still.
            if (_hud.Build.IsOpen) _hud.Build.Close();
            string open = "", clicks = "";
            for (int tries = 0; tries < 3 && InGame && open != "village"; tries++)
            {
                if (tries > 0) CloseBuildingWindows();
                Vector2? at = null;
                string why = "";
                Vector2 seen = new(-1e6f, 0);
                await WaitFor(() =>
                {
                    if (!InGame) return true;
                    var now = rig.Camera.UnprojectPosition(new Vector3((float)(tf.CenterX - _world.OriginX), p.GroundAt(tf.CenterX, tf.CenterZ), (float)(tf.CenterZ - _world.OriginZ)));
                    bool still = now.DistanceTo(seen) < 0.5f;
                    seen = now;
                    if (!still) why = "camera moving";
                    return still && (at = FreePointOn(tc, out why)) != null;
                }, 10);
                if (!InGame) return;
                if (at is not { } point)
                {
                    clicks += $" no free point ({why}; camera {Dist(rig.Focus.X + _world.OriginX, rig.Focus.Z + _world.OriginZ, tf.CenterX, tf.CenterZ):0} m from the house, free {rig.FreeMode}, first person {rig.FirstPerson});";
                    continue;
                }
                Click(point);
                await WaitFor(() => !InGame || OpenBuildingWindows() == "village", 3);
                open = OpenBuildingWindows();
                if (open != "village") clicks += Inv($" click at ({point.X:0}, {point.Y:0}) opened '{open}', control under the mouse '{GetViewport().GuiGetHoveredControl()?.GetPath()}', selected {_world.Units.Selected.Count}, build mode {p.InBuildMode};");
            }
            var vw = VillageWindow.Find(_hud);
            bool look = open == "village" && vw.OutOfReach && !vw.TakeEnabled;
            int far = 0;
            void OnNotice(GameEvent e) { if (e is NoticeEvent n && n.Text == GameAuthority.TextTooFar) far++; }
            a.EventReceived += OnNotice;
            int wood = _session.Village.Count(team, "item.wood"), bag = _session.Inventory.Count("item.wood"), stone = _session.Inventory.Count("item.stone");
            // A changed client could still send the commands: the server refuses each.
            a.Send(new VillageWithdrawCommand(tc.Id, "item.wood", 1));
            a.Send(new VillageDepositCommand(tc.Id));
            if (chest != null) a.Send(new StorageTransferCommand(chest.Id, false, 0, -1, 0));
            await WaitFor(() => !InGame || far >= 3, 5);
            a.EventReceived -= OnNotice;
            bool same = _session.Inventory.Count("item.wood") == bag && _session.Inventory.Count("item.stone") == stone
                        && (chest == null || (_session.Buildings.Get(chest.Id)?.Storage?.Sum(s => s.Count) ?? 0) == 2);
            int prio = JobRules.Priority(_session.Village.JobsOf(team), JobCategory.Stone), want = prio == 2 ? 1 : 2;
            a.Send(new JobPriorityCommand("stone", want));
            bool jobs = await WaitFor(() => !InGame || JobRules.Priority(_session.Village.JobsOf(team), JobCategory.Stone) == want, 5);
            GD.Print($"[mp] ui40: far town centre by a click in the free camera '{open}'{clicks}, look-only {look}, hero walked away {walked}; server refused {far} of 3, nothing moved {same} (wood {bag} -> {_session.Inventory.Count("item.wood")}, stone {stone} -> {_session.Inventory.Count("item.stone")}, chest {_session.Buildings.Get(chest?.Id ?? 0)?.Storage?.Sum(s => s.Count)}); work distribution set {jobs} ok={look && walked && far == 3 && same && jobs && chest != null}");
            a.Send(new JobPriorityCommand("stone", prio));
            CloseBuildingWindows();
            rig.SetFreeMode(false);
            await LevelWalk(hx, hz, 14);
            if (!InGame || chest == null) return;

            // 2) "Rausholen" in the open window.
            var before = _session.Units.All.Select(u => u.Id).ToHashSet();
            a.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 1.5, p.WorldZ + 0.5));
            await WaitFor(() => !InGame || _session.Units.All.Any(u => !before.Contains(u.Id) && u.Kind == UnitRules.Worker && u.Team == team), 8);
            var w = _session.Units.All.FirstOrDefault(u => !before.Contains(u.Id) && u.Kind == UnitRules.Worker && u.Team == team);
            if (!InGame || w == null)
            {
                GD.Print("[mp] ui40: no worker ok=False");
                return;
            }
            a.Send(new DebugOccupantCommand(w.Id, chest.Id));
            await WaitFor(() => !InGame || OccupantRules.IsInside(_session.Units.Get(w.Id), chest.Id), 6);
            OpenWorkBuilding(chest.Id);
            bool listed = await WaitFor(() => !InGame || OccupantsSection.Last is { } s && s.BuildingId == chest.Id && s.Listed.Contains(w.Id), 5);
            var occ = OccupantsSection.Last;
            occ?.KickButton(w.Id)?.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(0.3);
            bool gone = occ?.Listed.Contains(w.Id) == false;
            bool stays = true;
            await Wait(2.0); // longer than the optimistic removal: from here on the list shows the server's state
            for (int i = 0; i < 4 && InGame; i++)
            {
                a.Send(new JobPriorityCommand("wood", i % 2 == 0 ? 3 : 2)); // each change made the server send idle workers to work at once
                await Wait(2.5);
                var m = _session.Units.Get(w.Id);
                stays &= m != null && m.Activity != UnitActivity.Inside && m.Order == UnitOrder.Idle && occ?.Listed.Contains(w.Id) == false;
            }
            GD.Print($"[mp] ui40: Rausholen: listed {listed}, gone from the open window after 0.3 s {gone}, outside and idle for 12 s while the work distribution changes {stays} ok={listed && gone && stays}");
            foreach (var (k, v) in jobs0) a.Send(new JobPriorityCommand(k, v));
            if (!jobs0.ContainsKey("wood")) a.Send(new JobPriorityCommand("wood", 0));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] ui40: failed {e.Message} ok=False");
        }
        finally
        {
            if (InGame)
            {
                CloseBuildingWindows();
                rig.SetFreeMode(false);
                rig.EdgePanMargin = edgePan;
                await SetLayout38(layout0);
                await SetPerkForTest(ResearchPerks.MindControl, mind0);
                if (chest != null) a.Send(new RemoveBuildingCommand(chest.Id));
                await Wait(0.5);
            }
        }
    }
}
