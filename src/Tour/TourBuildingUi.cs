using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.15 (agent A): building windows. Tour step "buildingui" and multiplayer step "buildingui" (tools/mp_test.ps1):
// a click on a village work building opens its window (no hero work), "Mitarbeiten" there starts and ends it,
// the mill works like a recipe (6 grain → 1 bread, the miller inside, the batch bar), saplings go into the
// forester and back out, the build menu tells player and village buildings apart, machine slots hover like
// the inventory's and "½" of the amount selector is half of the maximum.
public partial class Main
{
    /// <summary>Tour step "buildingui". Prints "[auto] buildingui: …" lines and takes screenshots buildingui_*.</summary>
    async Task TourBuildingUi(string dir)
    {
        var p = _world?.Player;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || _authority == null || tc == null)
        {
            GD.Print("[auto] buildingui: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var millDef = BuildingDatabase.Get(FoodRules.Mill);
        var foDef = BuildingDatabase.Get(FoodRules.Forester);
        var sawDef = BuildingDatabase.Get("building.saw");
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(_session.Village.JobsOf(team), JobRules.Parse(k).Value));
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        var cleanup = new List<long>();
        var notices = new List<string>();
        void OnNotice(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnNotice;
        try
        {
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 120);
            _authority.VillageDeposit(team, "item.planks", 80);
            _authority.VillageDeposit(team, "item.sticks", 10); // the saw
            var tf = tc.GetFootprint();
            var open = OpenGround(millDef, tf.CenterX + 14, tf.Z0 - 14, half: 9, noUnits: true);
            _world.TeleportPlayer(open?.X ?? tf.CenterX + 14, open?.Z ?? tf.Z0 - 14);
            rig.RotateTo(0f);
            rig.ZoomTo(16f, 50f);
            rig.SnapToTarget();
            await Wait(0.6);

            // 1) Build menu: player and village buildings, the chest is the "Truhe".
            menu.Open();
            menu.ShowCategory("Nahrung");
            await Frames(3);
            await Shot(dir, "buildingui_menu");
            string chestName = BuildingDatabase.Get("building.chest")?.Name;
            bool badges = menu.CardBadge(FoodRules.Mill) == "Dorf" && menu.CardBadge("building.chest") == "Spieler" && menu.CardBadge("building.workbench") == "Spieler"
                          && menu.CardBadge(VillageRules.Storehouse) == "Dorf" && menu.CardBadge("building.platform") == "";
            menu.ShowCategory("Lager");
            await Frames(2);
            await Shot(dir, "buildingui_menu_lager");
            menu.Close();
            GD.Print($"[auto] buildingui: menu badges mill '{menu.CardBadge(FoodRules.Mill)}' chest '{menu.CardBadge("building.chest")}' ({chestName}) storehouse '{menu.CardBadge(VillageRules.Storehouse)}' ok={badges && chestName == "Truhe"}");

            // 2) Place a mill, a forester and a saw on the open ground.
            async Task<Building> Place(BuildingDef def, int dx, int dz)
            {
                var cell = FreeCell(def, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (cell is not { } c) return null;
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                menu.PlaceAt(c.X, c.Z);
                await Frames(3);
                menu.Close();
                var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == c.X && o.Z == c.Z);
                if (b?.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                if (b != null) cleanup.Add(b.Id);
                await Frames(2);
                return b;
            }
            var mill = await Place(millDef, -2, -7);
            var forester = await Place(foDef, 5, 2);
            var saw = await Place(sawDef, -7, 3);
            if (mill == null || forester == null || saw == null)
            {
                GD.Print($"[auto] buildingui: placement mill #{mill?.Id} forester #{forester?.Id} saw #{saw?.Id} (saw: {menu.CheckPlacement(sawDef, (int)Math.Floor(p.WorldX) - 7, (int)Math.Floor(p.WorldZ) + 3, 0)}) ok=False");
                return;
            }

            // 3) A click on the mill opens its window; the hero does not start working.
            var mf = mill.GetFootprint();
            p.WalkToAndOpen(mill);
            bool window = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == mill.Id, 10);
            await Wait(0.6);
            var wp = _hud.Storage.Workplace;
            bool noWork = !p.IsHeroWorking && _authority.HeroWorkOf(NetConst.HostNetId) == 0;
            bool recipeShown = wp.RecipeShown;
            GD.Print($"[auto] buildingui: click on the mill opens window {window}, hero not working {noWork}, recipe shown {recipeShown}, role '{wp.RoleText}', status '{wp.StatusText}', workers '{wp.WorkersText}' ok={window && noWork && recipeShown}");

            // 4) 0.34: no "Mitarbeiten" at the mill (only the field); a HeroWorkCommand is refused.
            _authority.InsertInto(mill, FoodRules.Grain, 17);
            bool noButton = !wp.WorkButtonShown;
            _session.Actions.Send(new HeroWorkCommand(mill.Id));
            await Wait(0.4);
            bool heroRefused = !p.IsHeroWorking && _authority.HeroWorkOf(NetConst.HostNetId) == 0;
            await Shot(dir, "buildingui_mill_hero");
            GD.Print($"[auto] buildingui: mill without Mitarbeiten button {noButton}, hero work refused {heroRefused} ok={noButton && heroRefused}");

            // 5) The mill as a recipe: a miller goes inside, 6 grain per bread, the batch bar fills.
            await WaitFor(() => mill.Food?.Working != true, 4);
            int grain0 = GameAuthority.StoredCount(mill, FoodRules.Grain), batches0 = _authority.MillBatches;
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, mf.CenterX + 3, mf.Z0 - 3));
            await WaitFor(() => _session.Units.All.Any(u => !known.Contains(u.Id)), 5);
            var miller = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id));
            if (miller != null) _session.Actions.Send(new UnitOrderCommand(new List<long> { miller.Id }, UnitOrder.Build, mf.CenterX, mf.CenterZ, null, mill.Id));
            bool inside = await WaitFor(() => miller != null && _authority.Units.Get(miller.Id)?.Activity == UnitActivity.Inside, 20);
            bool hidden = false;
            double barMax = 0;
            string insideText = "";
            await WaitFor(() =>
            {
                barMax = Math.Max(barMax, wp.BarValue);
                if (wp.WorkersText.Contains("drinnen")) insideText = wp.WorkersText;
                hidden |= miller != null && _authority.Units.Get(miller.Id)?.Activity == UnitActivity.Inside && _world.Units?.RenderCenter(miller.Id) == null;
                return wp.BarValue is > 0.4 and < 0.8;
            }, FoodRules.MillSeconds + 3);
            await Shot(dir, "buildingui_mill");
            bool twoBatches = await WaitFor(() =>
            {
                barMax = Math.Max(barMax, wp.BarValue);
                if (wp.WorkersText.Contains("drinnen")) insideText = wp.WorkersText;
                hidden |= miller != null && _authority.Units.Get(miller.Id)?.Activity == UnitActivity.Inside && _world.Units?.RenderCenter(miller.Id) == null;
                return _authority.MillBatches >= batches0 + 2;
            }, FoodRules.MillSeconds * 2 + 8);
            int grain1 = GameAuthority.StoredCount(mill, FoodRules.Grain);
            bool cameOut = await WaitFor(() => miller != null && _authority.Units.Get(miller.Id) is { } mu && mu.Activity != UnitActivity.Inside, 5);
            bool carries = await WaitFor(() => miller != null && _authority.Units.Get(miller.Id) is { } mu && mu.Carry == FoodRules.Bread, 2); // the carriers do that
            GD.Print($"[auto] buildingui: mill miller #{miller?.Id} inside {inside} hidden {hidden} line '{insideText}', bar up to {barMax:0.00}, batches {_authority.MillBatches - batches0}, grain {grain0} -> {grain1} (6 per bread), came out {cameOut} carries bread {carries} "
                     + $"ok={inside && insideText.Contains("1 drinnen") && barMax > 0.3 && twoBatches && grain0 - grain1 == 2 * FoodRules.GrainPerBread && cameOut && !carries}");
            _hud.Storage.Close();
            CloseWindows49();

            // 6) Saplings into the forester and back out (from the hero's inventory).
            // 0.49: nobody works there meanwhile: a worker planted the saplings before one was taken back ("no matching element").
            _session.Actions.Send(new SetCrewCommand(forester.Id, 0));
            bool empty = await WaitFor(() => !_session.Units.All.Any(u => u.Order == UnitOrder.Work && u.Target == forester.Id), 5);
            int Conifers() => GameAuthority.StoredCount(_session.Buildings.Get(forester.Id), ForestryRules.SaplingConifer);
            int conifers0 = Conifers();
            var inv = _authority.InventoryOf(NetConst.HostNetId);
            inv.Add(ForestryRules.SaplingConifer, 3);
            inv.Add("item.wood", 2);
            await Frames(3);
            p.WalkToAndOpen(forester);
            bool foWindow = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == forester.Id, 10);
            await Wait(0.3);
            int SlotOf(string item) => Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == item);
            bool accepts = _hud.Storage.AcceptsItems;
            bool put = _hud.Storage.PutFromInventory(SlotOf(ForestryRules.SaplingConifer));
            bool inFo = await WaitFor(() => _session.Inventory.Count(ForestryRules.SaplingConifer) == 0 && Conifers() == conifers0 + 3, 3);
            notices.Clear();
            _hud.Storage.PutFromInventory(SlotOf("item.wood"));
            bool refused = await WaitFor(() => notices.Contains(BuildingUseRules.TextOnlySaplings), 3);
            await Wait(0.3);
            await Shot(dir, "buildingui_forester");
            var fs = _session.Buildings.Get(forester.Id)?.Storage?.FirstOrDefault(s => s.Item == ForestryRules.SaplingConifer);
            if (fs != null) _hud.Storage.TakeSlot(fs.Slot, 1);
            bool back = await WaitFor(() => _session.Inventory.Count(ForestryRules.SaplingConifer) == 1, 3);
            GD.Print($"[auto] buildingui: forester window {foWindow} accepts saplings {accepts} put {put && inFo}, wood refused {refused}, one taken back {back} (nobody planting {empty}, stored {conifers0} -> {Conifers()}) ok={foWindow && accepts && put && inFo && refused && back && empty}");
            _hud.Storage.Close();
            CloseWindows49();

            // 7) Machine slots hover like the inventory's (the icon keeps its size, the count its place).
            inv.Add("item.wood", 4);
            await Frames(2);
            p.WalkToAndOpen(saw);
            var mw = await WaitForMachine(saw.Id);
            bool hoverOk = false;
            string hover = "no machine window";
            if (mw != null)
            {
                mw.PutFromInventory(SlotOf("item.wood"));
                await Wait(0.5);
                var slot = mw.FindChild("Input0", true, false) as Button;
                var icon = slot?.GetNodeOrNull<TextureRect>("SlotIcon");
                if (slot != null && icon != null)
                {
                    var before = icon.GetGlobalRect();
                    var countBefore = slot.GetNodeOrNull<Label>("SlotCount")?.GetGlobalRect() ?? new Rect2();
                    var at = UiScale.ToWindow(slot.GetGlobalRect().GetCenter());
                    GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at });
                    await Frames(3);
                    var after = icon.GetGlobalRect();
                    var countAfter = slot.GetNodeOrNull<Label>("SlotCount")?.GetGlobalRect() ?? new Rect2();
                    await Shot(dir, "buildingui_saw_hover");
                    bool hovered = slot.IsHovered();
                    hoverOk = slot.Icon == null && icon.Texture != null && before.IsEqualApprox(after) && countBefore.IsEqualApprox(countAfter);
                    hover = $"hovered {hovered}, icon {before.Size} -> {after.Size}, count {countBefore.Position} -> {countAfter.Position}, count text '{SlotLook.CountText(slot)}'";
                    GetViewport().PushInput(new InputEventMouseMotion { Position = new Vector2(5, 5), GlobalPosition = new Vector2(5, 5) });
                }
                mw.Close();
            }
            GD.Print($"[auto] buildingui: machine slot hover {hover} ok={hoverOk}");
            CloseWindows49();

            // 8) "½" is half of the maximum, whatever the current value.
            var sel = new AmountSelector { Name = "TestAmount" };
            _hud.AddChild(sel);
            sel.SetMax(20);
            sel.SetValue(3);
            sel.Press("½");
            int h1 = sel.Value;
            sel.SetValue(17);
            sel.Press("½");
            int h2 = sel.Value;
            sel.SetMax(7);
            sel.SetValue(7);
            sel.Press("½");
            int h3 = sel.Value;
            sel.QueueFree();
            GD.Print($"[auto] buildingui: half of max 20 from 3 -> {h1}, from 17 -> {h2}; max 7 -> {h3} ok={h1 == 10 && h2 == 10 && h3 == 3}");
        }
        finally
        {
            _session.Actions.EventReceived -= OnNotice;
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            CloseWindows49();
            if (p.IsHeroWorking) p.EndHeroWork();
            _authority.SetJobPriorities(team, prios0);
            foreach (long id in cleanup)
                if (_session.Buildings.Get(id) != null) _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(id));
        }
    }

    async Task<MachineWindow> WaitForMachine(long id)
    {
        await WaitFor(() => _hud.GetNodeOrNull<MachineWindow>("Machine") is { IsOpen: true } m && m.BuildingId == id, 10);
        var w = _hud.GetNodeOrNull<MachineWindow>("Machine");
        return w != null && w.IsOpen && w.BuildingId == id ? w : null;
    }

    // ---------------------------------------------------------------- multiplayer

    readonly Dictionary<long, (int Inside, int Grain, int Bread)> _mpMillSeen = new();

    /// <summary>
    /// MP watcher (every instance): "[mp] mill= / mill~ #id inside=N grain=G bread=B" when a mill's workers inside or
    /// store change, and "[mp] mill-batch #id grain=-8 bread=+1" when one update shows a finished batch.
    /// </summary>
    void MpWatchMill()
    {
        void Look(string what)
        {
            foreach (var b in _session.Buildings.All)
            {
                if (b.Def != FoodRules.Mill) continue;
                int inside = _session.Units.All.Count(u => u.Activity == UnitActivity.Inside && u.Order == UnitOrder.Work && u.Target == b.Id);
                int grain = GameAuthority.StoredCount(b, FoodRules.Grain), bread = GameAuthority.StoredCount(b, FoodRules.Bread);
                bool had = _mpMillSeen.TryGetValue(b.Id, out var last);
                if (had && last == (inside, grain, bread)) continue;
                _mpMillSeen[b.Id] = (inside, grain, bread);
                GD.Print($"[mp] mill{what} #{b.Id} inside={inside} grain={grain} bread={bread}");
                // The miller takes the bread out right away when nothing more can be ground: 6 grain gone, bread not less.
                if (had && bread >= last.Bread && last.Grain - grain == FoodRules.GrainPerBread)
                    GD.Print($"[mp] mill-batch #{b.Id} grain=-{FoodRules.GrainPerBread} bread=+1");
            }
        }
        Look("=");
        _session.Units.Changed += _ => Look("~");
        _session.Buildings.Changed += _ => Look("~");
        _session.Buildings.Added += _ => Look("~");
    }

    /// <summary>
    /// Multiplayer step "buildingui" (roles "a" and "walk"): a click on a mill opens its window and does not start
    /// the hero's work, "Mitarbeiten" there does (others see "[mp] herowork …"), "Mitarbeit beenden" ends it; a miller
    /// grinds inside the mill, 6 grain per bread (others see "[mp] mill~ … inside=1" and "[mp] mill-batch"); saplings
    /// go from the inventory into a forester and one comes back out (others see the forester's storage).
    /// Prints "[mp] buildingui-window: …", "[mp] buildingui-mill: …", "[mp] buildingui-forester: …".
    /// </summary>
    Task MpBuildingUi() => MpInRoom49("buildingui", 14, MpBuildingUiHere);

    async Task MpBuildingUiHere()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var millDef = BuildingDatabase.Get(FoodRules.Mill);
        var foDef = BuildingDatabase.Get(FoodRules.Forester);
        var menu = _hud.Build;
        int net = _session.Actions.LocalNetId;
        string win = "not run", mill = "not run", fo = "not run";
        bool okWin = false, okMill = false, okFo = false;
        try
        {
            foreach (var cost in millDef.Cost.Concat(foDef.Cost).GroupBy(c => c.Item))
            {
                int need = cost.Sum(c => c.Amount);
                if (store.Count(team, cost.Key) < need) _session.Actions.Send(new DebugGrantCommand(cost.Key, need - store.Count(team, cost.Key)));
            }
            await WaitFor(() => !InGame || millDef.Cost.All(c => store.Count(team, c.Item) >= c.Amount), 5);
            if (!InGame) return;
            async Task<Building> Place(BuildingDef def, (int, int)[] offsets)
            {
                menu.Open();
                menu.Select(def.Id);
                for (int turns = 0; turns < 8 && menu.BuildRotation != 0; turns++) menu.Rotate(); // FreeCell checks turn 0; a cliff mine of an earlier step leaves the menu turned
                await Frames(2);
                (int X, int Z)? spot = null;
                int px = (int)Math.Floor(p.WorldX), pz = (int)Math.Floor(p.WorldZ);
                // 0.47 (r47c): the server can refuse a spot that looks free here (a unit just walked onto it): then the next one.
                var spots = offsets.Select(o => FreeCell(def, px + o.Item1, pz + o.Item2)).Append(FreeCellAround(def, px, pz, 16)).Where(o => o != null).Distinct().ToList();
                foreach (var next in spots)
                {
                    spot = next;
                    if (menu.PlaceAt(next.Value.X, next.Value.Z) != null) continue; // e.g. the hero himself stands there
                    if (await WaitFor(() => !InGame || FoundAt(def, next) != null, 5)) break;
                }
                menu.Close();
                return FoundAt(def, spot);
            }

            // 1) The window: a click opens it (no work); 0.34: no "Mitarbeiten" at the mill, the command is refused.
            var m = await Place(millDef, new[] { (5, -6), (-8, 4), (5, 5), (-8, -8), (9, 0) });
            if (m == null)
            {
                win = "no mill placed";
                return;
            }
            p.WalkToAndOpen(m);
            bool open = await WaitFor(() => !InGame || (_hud.Storage.IsOpen && _hud.Storage.BuildingId == m.Id), 15);
            await Wait(1.5);
            bool noWork = !p.IsHeroWorking && !HeroWorkers.ContainsKey(net);
            var wp = _hud.Storage.Workplace;
            bool recipe = wp.RecipeShown;
            bool noButton = !wp.WorkButtonShown; // 0.34: no "Mitarbeiten" at the mill (only the field)
            bool pressed = !wp.PressWork();
            _session.Actions.Send(new HeroWorkCommand(m.Id));
            await Wait(1.0);
            bool refused = !p.IsHeroWorking && !HeroWorkers.ContainsKey(net);
            if (!InGame) return;
            okWin = open && noWork && recipe && noButton && pressed && refused;
            win = $"mill #{m.Id} net={net} window {open} no work on click {noWork} recipe {recipe} no Mitarbeiten button {noButton} hero work refused {refused}";

            // 2) The mill as a recipe: the ordered miller grinds inside, 8 grain per bread; a carrier brings the grain.
            var mf = m.GetFootprint();
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, mf.CenterX + 3, mf.Z0 - 3));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id)) >= 2, 6);
            var fresh = _session.Units.All.Where(u => !known.Contains(u.Id)).Select(u => u.Id).ToList();
            if (fresh.Count == 0)
            {
                mill = "no worker spawned";
                return;
            }
            long millerId = fresh[0];
            bool batch = false;
            int bread0 = -1, grain0 = 0;
            void OnMill(Building b)
            {
                if (b?.Id != m.Id) return;
                int grain = GameAuthority.StoredCount(b, FoodRules.Grain), bread = GameAuthority.StoredCount(b, FoodRules.Bread);
                if (bread0 >= 0 && (bread > bread0 || grain0 - grain == FoodRules.GrainPerBread)) batch = true; // the miller may carry it out at once
                bread0 = bread;
                grain0 = grain;
            }
            _session.Buildings.Changed += OnMill;
            // 0.34: one batch, then too little: the miller comes out. 0.37: the hero puts the grain into the mill himself (from
            // the stockpile no carrier brought it in time, or the coop of an earlier group fed on it).
            var heroInv = _session.Inventory;
            int grainHave = heroInv.Count(FoodRules.Grain);
            _session.Actions.Send(new DebugHeroItemsCommand(FoodRules.Grain, FoodRules.GrainPerBread + 3));
            await WaitFor(() => !InGame || heroInv.Count(FoodRules.Grain) >= grainHave + FoodRules.GrainPerBread + 3, 6);
            if (!InGame) return;
            _hud.Storage.Open(m.Id);
            await Wait(0.3);
            int grainSlot = Enumerable.Range(0, heroInv.SlotCount).FirstOrDefault(i => heroInv[i].Item == FoodRules.Grain);
            _hud.Storage.PutFromInventory(grainSlot);
            await WaitFor(() => !InGame || GameAuthority.StoredCount(_session.Buildings.Get(m.Id), FoodRules.Grain) >= FoodRules.GrainPerBread, 6);
            _hud.Storage.Close();
            _session.Actions.Send(new UnitOrderCommand(new List<long> { millerId }, UnitOrder.Build, mf.CenterX, mf.CenterZ, null, m.Id));
            _session.Actions.Send(new JobPriorityCommand("transport", JobRules.MaxPriority));
            bool inside = await WaitFor(() => !InGame || _session.Units.Get(millerId)?.Activity == UnitActivity.Inside, 90);
            bool baked = await WaitFor(() => !InGame || batch, FoodRules.MillSeconds + 20);
            int grainLeft = GameAuthority.StoredCount(_session.Buildings.Get(m.Id), FoodRules.Grain);
            bool out_ = await WaitFor(() => !InGame || (_session.Units.Get(millerId) is { } mu && mu.Activity != UnitActivity.Inside), 45 + grainLeft / FoodRules.GrainPerBread * FoodRules.MillSeconds);
            _session.Buildings.Changed -= OnMill;
            _session.Actions.Send(new JobPriorityCommand("transport", 0));
            if (!InGame) return;
            okMill = inside && baked && out_;
            mill = $"mill #{m.Id} miller #{millerId} inside {inside} bread baked {baked} grain left {grainLeft} came out {out_}";

            // 3) Saplings into a forester and one back out.
            var forester = _session.Buildings.All.FirstOrDefault(b => b.Def == foDef.Id && b.Construction == null && VillageRules.TeamOf(b) == team
                && b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) < 40); // 0.49: not the one of "forestry" in the village far behind
            if (forester == null)
            {
                // 0.43 fix: the cost again, right before the placement. With "Transport" on for the mill the carriers fill
                // a running workshop of an earlier step (r43a/r43c: the Werkzeugmacher of "toolmaking" took wood and stone
                // down to 26/1), and the forester was refused for its cost ("no finished forester").
                foreach (var c in foDef.Cost)
                    if (store.Count(team, c.Item) < c.Amount) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount - store.Count(team, c.Item)));
                await WaitFor(() => !InGame || foDef.Cost.All(c => store.Count(team, c.Item) >= c.Amount), 5);
                var site = await Place(foDef, new[] { (-6, 5), (6, 6), (-8, -6), (8, -3), (0, 9) });
                if (site != null && site.Construction != null)
                {
                    p.StartUsing(site); // the hero builds it (and the two spawned workers, "Bauen")
                    _session.Actions.Send(new JobPriorityCommand("build", JobRules.MaxPriority));
                    await WaitFor(() => !InGame || _session.Buildings.Get(site.Id)?.Construction == null, 90);
                    _session.Actions.Send(new JobPriorityCommand("build", 0));
                }
                forester = site == null ? null : _session.Buildings.Get(site.Id);
            }
            if (forester == null || forester.Construction != null)
            {
                fo = $"no finished forester ({forester?.Id})";
                return;
            }
            long fid = forester.Id;
            _session.Actions.Send(new SetCrewCommand(fid, 0)); // 0.49: its builders stay as foresters and would plant the saplings during the check
            await WaitFor(() => !InGame || !_session.Units.All.Any(u => u.Order == UnitOrder.Work && u.Target == fid), 8);
            if (!InGame) return;
            int Stored() => GameAuthority.StoredCount(_session?.Buildings.Get(fid), ForestryRules.SaplingBroadleaf); // null once the world is closed
            int stored0 = Stored();
            var inv = _session.Inventory;
            int have0 = inv.Count(ForestryRules.SaplingBroadleaf);
            _session.Actions.Send(new DebugForestCommand(0, ForestryRules.SaplingBroadleaf, 2));
            bool got = await WaitFor(() => !InGame || inv.Count(ForestryRules.SaplingBroadleaf) >= have0 + 2, 6);
            p.WalkToAndOpen(forester);
            // 0.37: the forester of the forestry group can be far (the hero comes from the mill by the mine): time for the walk.
            var ff = forester.GetFootprint();
            double walk = Math.Max(20, Dist(p.WorldX, p.WorldZ, ff.CenterX, ff.CenterZ) / 3 + 10);
            bool foOpen = await WaitFor(() => !InGame || (_hud.Storage.IsOpen && _hud.Storage.BuildingId == fid), walk);
            await Wait(0.3);
            int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == ForestryRules.SaplingBroadleaf);
            bool sent = _hud.Storage.PutFromInventory(slot);
            bool put = await WaitFor(() => !InGame || Stored() >= stored0 + 2, 6);
            await Frames(3); // the window shows the new storage on its next frame
            int haveAfterPut = inv.Count(ForestryRules.SaplingBroadleaf); // the whole stack goes in (saplings of earlier steps too)
            var fs = _session.Buildings.Get(fid)?.Storage?.FirstOrDefault(s => s.Item == ForestryRules.SaplingBroadleaf);
            if (fs != null) _hud.Storage.TakeSlot(fs.Slot, 1);
            bool took = await WaitFor(() => !InGame || inv.Count(ForestryRules.SaplingBroadleaf) == haveAfterPut + 1, 6);
            if (!InGame) return;
            int storedNow = Stored();
            _hud.Storage.Close();
            CloseWindows49();
            if (!InGame) return;
            okFo = got && foOpen && sent && put && took;
            fo = $"forester #{fid} saplings {stored0} -> {stored0 + 2} (given {got}, window {foOpen}, sent {sent}) put {put} -> {storedNow} took one back {took}";
        }
        finally
        {
            if (InGame)
            {
                if (p.IsHeroWorking) p.EndHeroWork();
                GD.Print($"[mp] buildingui-window: {win} ok={okWin}");
                GD.Print($"[mp] buildingui-mill: {mill} ok={okMill}");
                GD.Print($"[mp] buildingui-forester: {fo} ok={okFo}");
                await Wait(1.0);
                if (InGame) GD.Print($"[mp] village-final {VillageText(_session.Village)}");
            }
        }
    }
}
