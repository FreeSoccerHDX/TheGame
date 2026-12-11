using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated checks of crafting stations and chest storage (roadmap stages 21–22):
// single-player tour step and multiplayer test step.
public partial class Main
{
    /// <summary>Opens a crafting station's own window (centred) with the inventory; the C window and other building windows close.</summary>
    void OpenStation(long buildingId)
    {
        if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
        _hud.Storage.Close();
        _hud.Crafting.Close();
        _hud.GetNodeOrNull<MachineWindow>("Machine")?.Close();
        StationWindow.OpenFor(_hud, _session, buildingId);
    }

    /// <summary>
    /// Single-player tour step (--shots), runs after TourBuilding: places a workbench, a campfire and
    /// a chest next to the player through the authority's store, opens the workbench and the campfire
    /// like a click on them does (PlayerCharacter.RaiseBuildingUsed → Main.OnBuildingUsed → centred
    /// StationWindow), orders through the amount selector, lets the bench work while the player is
    /// away, takes the output with real clicks, checks that the C window lists hand recipes only and
    /// the station window at 1280×720, opens the chest like a click on it does,
    /// moves items both ways with real (pushed) mouse clicks and takes the screenshots "stations",
    /// "storage" and "campfire_night". Prints "[auto] stations: …" lines.
    /// </summary>
    async Task TourStations(string dir)
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        var store = _session.Buildings;
        var craft = _hud.Crafting;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        Node3D preview = null;
        var placed = new List<Building>();
        try
        {
            // ---- setup: a dry, flat spot; materials; three buildings north of the player
            var spot = FindPlace(h => h > 2f && h < 25f, near: (p.WorldX, p.WorldZ)) ?? (p.WorldX, p.WorldZ);
            double fx = Math.Floor(spot.X) + 0.5, fz = Math.Floor(spot.Z) + 0.5;
            _world.TeleportPlayer(fx, fz);
            _world.Rig.ZoomTo(14f, 48f);
            fx = p.WorldX;
            fz = p.WorldZ;
            int cx = (int)Math.Floor(fx), cz = (int)Math.Floor(fz);
            inv.Add("item.wood", 4);
            inv.Add("item.apple", 3);
            inv.Add("item.pine_nuts", 4);
            inv.Add("item.stone", 12);
            Building Put(string def, int x, int z)
            {
                var b = new Building { Def = def, X = x, Z = z, Rotation = 0, Owner = "tour" };
                if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
                b = store.Add(b);
                _authority?.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                placed.Add(b);
                return b;
            }
            var bench = Put("building.workbench", cx + 1, cz - 3);
            var fire = Put("building.campfire", cx - 2, cz - 3);
            var chest = Put("building.chest", cx + 3, cz - 1);
            await Frames(3);
            preview = ShowModelsIfViewIsStub(placed);
            bool defs = placed.All(b => BuildingDatabase.Get(b.Def) != null);
            bool models = placed.All(b => BuildingModels.Create(BuildingDatabase.Get(b.Def)) is { } m && FreeAndTrue(m));
            GD.Print($"[auto] stations: setup ok={defs && models} defs {defs}, models {models}, bench #{bench.Id} fire #{fire.Id} chest #{chest.Id}, player ({fx:0.0}, {fz:0.0}), preview fallback {preview != null}");

            // ---- workbench: its own window opens centred with the inventory (like a click on it); the C window stays closed
            var benchRecipe = RecipeDatabase.Get("recipe.planks_workbench");
            p.RaiseBuildingUsed(bench);
            await Frames(3);
            var st = StationWindow.Find(_hud);
            var screen0 = GetViewport().GetVisibleRect().Size;
            var sr0 = st?.PanelRect ?? new Rect2();
            bool centred = st != null && Math.Abs(sr0.GetCenter().Y - screen0.Y / 2) <= 2
                && (Math.Abs(sr0.GetCenter().X - screen0.X / 2) <= 2 || sr0.End.X <= _hud.Inventory.PanelRect.Position.X);
            bool stOpen = st != null && st.IsOpen && st.BuildingId == bench.Id && _hud.Inventory.IsOpen && !craft.IsOpen
                && !sr0.Intersects(_hud.Inventory.PanelRect);
            GD.Print($"[auto] stations: workbench window ok={stOpen && centred} (open {st?.IsOpen}, inventory {_hud.Inventory.IsOpen}, crafting window {craft.IsOpen}, centred {centred}: panel {sr0.Position.X:0},{sr0.Position.Y:0} {sr0.Size.X:0}×{sr0.Size.Y:0} on {screen0.X:0}×{screen0.Y:0})");

            // Amount selector: Max, −1, ½, +10 (clamped), −5, +1.
            st.SelectRecipe(benchRecipe.Id);
            var steps = new List<string>();
            foreach (var label in new[] { "Max", "−1", "½", "+10", "−5", "+1" })
            {
                st.PressAmount(label);
                steps.Add($"{label}→{st.Amount}");
            }
            int max = st.MaxUnits;
            int Snap(int v, int d) => Math.Clamp(StationCraftRules.SnapStep(v, d), 1, Math.Max(1, max)); // 0.32: steps snap to multiples
            int e1 = Snap(max, -1), e2 = StationCraftRules.Half(max), e3 = Snap(e2, 10), e4 = Snap(e3, -5), e5 = Snap(e4, 1);
            string expected = $"Max→{max} −1→{e1} ½→{e2} +10→{e3} −5→{e4} +1→{e5}";
            bool amountOk = max >= 4 && string.Join(" ", steps) == expected;
            GD.Print($"[auto] stations: amount selector ok={amountOk} (max {max}: {string.Join(" ", steps)}, expected {expected})");
            for (int i = 0; i < 12 && st.Amount > 1; i++) st.PressAmount("−10");
            st.PressAmount("+1"); // 2 units

            var before = ItemCounts(inv);
            bool enabled = st.CraftEnabled;
            st.PressCraft();
            await Frames(3);
            var benchState = store.Get(bench.Id)?.Crafting;
            bool moved = inv.Count("item.wood") == before.GetValueOrDefault("item.wood") - 2 && benchState?.Orders.Count == 1 && benchState.Orders[0].Count == 2;
            GD.Print($"[auto] stations: workbench order ok={enabled && moved} (enabled {enabled}, wood {before.GetValueOrDefault("item.wood")} -> {inv.Count("item.wood")}, orders {benchState?.Orders.Count}, rows {st.OrderRowCount}, hand queue {_session.Crafting.Count})");

            // Walk away: the window closes, the bench works on.
            _world.TeleportPlayer(fx + 20, fz + 2);
            await Wait(0.5);
            bool closedAway = !st.IsOpen;
            await WaitUntil(() => store.Get(bench.Id)?.Crafting?.Orders.Count == 0, benchRecipe.CraftSeconds * 2 + 5);
            int benchOut = StationCraftRules.OutputCount(store.Get(bench.Id)?.Crafting, "item.planks");
            _world.TeleportPlayer(fx, fz);
            await Frames(3);
            p.RaiseBuildingUsed(bench);
            await Frames(3);
            int planks0 = inv.Count("item.planks");
            int outSlot = st.OutputSlotOf("item.planks");
            if (outSlot >= 0) Click(st.OutputSlot(outSlot).GetGlobalRect().GetCenter());
            await Frames(3);
            bool benchOk = closedAway && benchOut == 8 && inv.Count("item.planks") == planks0 + 8 && st.OutputCount("item.planks") == 0;
            GD.Print($"[auto] stations: workbench output ok={benchOk} (window closed away {closedAway}, made while away {benchOut} planks, click on output slot {outSlot}: inventory {planks0} -> {inv.Count("item.planks")}, left {st.OutputCount("item.planks")})");

            // ---- campfire through its window, screenshot while it roasts
            var fireRecipe = RecipeDatabase.Get("recipe.roasted_apple");
            p.RaiseBuildingUsed(fire);
            await Frames(3);
            bool fireWindow = st.IsOpen && st.BuildingId == fire.Id;
            st.SelectRecipe(fireRecipe.Id);
            st.PressAmount("−10");
            before = ItemCounts(inv);
            enabled = st.CraftEnabled;
            st.PressCraft();
            await Wait(fireRecipe.CraftSeconds * 0.5);
            double fireProgress = st.RunningProgress;
            await Shot(dir, "stations");
            await WaitUntil(() => st.OutputCount("item.roasted_apple") >= 1, fireRecipe.CraftSeconds + 5);
            await Frames(2);
            Click(st.OutputSlot(Math.Max(0, st.OutputSlotOf("item.roasted_apple"))).GetGlobalRect().GetCenter());
            await Frames(3);
            var after = ItemCounts(inv);
            bool fireOk = fireWindow && enabled && Produced(fireRecipe, before, after) && after.GetValueOrDefault("item.apple") == before.GetValueOrDefault("item.apple") - 1;
            GD.Print($"[auto] stations: campfire craft {fireRecipe.Id} ok={fireOk} (window {fireWindow}, enabled {enabled}, progress at half {fireProgress:0.00}, gained {Gained(before, after)})");

            // Cancel gives the held ingredients back.
            before = ItemCounts(inv);
            st.PressAmount("Max");
            int pick = st.Amount;
            st.PressCraft();
            await Frames(3);
            bool held = inv.Count("item.apple") == before.GetValueOrDefault("item.apple") - pick;
            st.PressCancel(-1);
            await Frames(3);
            bool back = inv.Count("item.apple") == before.GetValueOrDefault("item.apple") && (store.Get(fire.Id)?.Crafting?.Orders.Count ?? 0) == 0;
            GD.Print($"[auto] stations: campfire cancel ok={held && back} ({pick} apples into the fire {held}, back after cancel {back})");

            // ---- the C window only lists hand recipes; the rules refuse a station recipe there
            st.Close();
            craft.Open();
            await Frames(2);
            bool handOnly = !craft.HasRecipe(benchRecipe.Id) && !craft.HasRecipe(fireRecipe.Id) && craft.HasRecipe("recipe.planks");
            notices.Clear();
            _session.Actions.Send(new CraftCommand(fireRecipe.Id, 1));
            await Frames(2);
            bool refused = _session.Crafting.Count == 0 && notices.Contains(GameAuthority.UseStationText(fireRecipe));
            craft.SelectRecipe("recipe.planks");
            bool handMax = craft.PressAmount("Max");
            int handAmount = craft.Amount;
            craft.PressAmount("½");
            bool handOk = handMax && handAmount == craft.MaxFree && craft.Amount == StationCraftRules.Half(craft.MaxFree);
            GD.Print($"[auto] stations: hand window ok={handOnly && refused && handOk} (hand recipes only {handOnly}, rules refused {refused} '{notices.FirstOrDefault()}', amount Max {handAmount}/{craft.MaxFree} then ½ {craft.Amount})");
            craft.Close();

            // ---- station window and inventory at 1280×720
            {
                var win720 = GetWindow();
                var size0 = win720.Size;
                p.RaiseBuildingUsed(bench);
                win720.Size = new Vector2I(1280, 720);
                await Wait(0.45);
                var screen = GetViewport().GetVisibleRect().Size;
                var sr = st.PanelRect;
                var ir = _hud.Inventory.PanelRect;
                bool fits = st.IsOpen && sr.Position.X >= 0 && sr.Position.Y >= 0 && sr.End.Y <= screen.Y && sr.End.X <= screen.X && !sr.Intersects(ir);
                await Shot(dir, "station_720p");
                GD.Print($"[auto] stations: station window 720p ok={fits} (screen {screen.X:0}×{screen.Y:0}, station {sr.Position.X:0},{sr.Position.Y:0} {sr.Size.X:0}×{sr.Size.Y:0}, inventory from x {ir.Position.X:0})");
                win720.Size = size0;
                await Wait(0.3);
                st.Close();
                _hud.Inventory.Close();
            }

            // ---- chest: opened like a click on it, real clicks both ways
            p.RaiseBuildingUsed(chest);
            await Frames(3);
            var storage = _hud.Storage;
            bool opened = storage.IsOpen && storage.BuildingId == chest.Id && _hud.Inventory.IsOpen;
            bool apart = !storage.PanelRect.Intersects(_hud.Inventory.PanelRect);
            GD.Print($"[auto] stations: storage open ok={opened && apart} (storage {storage.IsOpen}, inventory {_hud.Inventory.IsOpen}, overlap {!apart}, slots {storage.SlotCount})");

            int stoneSlot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == "item.stone");
            int stoneBefore = inv.Count("item.stone");
            var invSlot = _hud.Inventory.SlotControl(stoneSlot);
            ShiftClick(invSlot.GetGlobalRect().GetCenter());
            await Frames(3);
            int inChest = storage.ItemCount("item.stone");
            bool putOk = inChest > 0 && inv.Count("item.stone") + inChest == stoneBefore;
            GD.Print($"[auto] stations: storage put ok={putOk} (shift-click inventory slot {stoneSlot}: chest has {inChest} stone, inventory {inv.Count("item.stone")}, store {InventoryText(store.Get(chest.Id)?.Storage)})");

            // Woods too, then take the stone back with a plain click on the chest slot.
            int woodSlot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == "item.wood" || inv[i].Item == "item.planks");
            string woodItem = inv[woodSlot].Item;
            ShiftClick(_hud.Inventory.SlotControl(woodSlot).GetGlobalRect().GetCenter());
            await Frames(3);
            int chestStoneSlot = Enumerable.Range(0, storage.SlotCount).FirstOrDefault(i => storage.SlotControl(i).Stack.Item == "item.stone");
            Click(storage.SlotControl(chestStoneSlot).GetGlobalRect().GetCenter());
            await Frames(3);
            bool takeOk = storage.ItemCount("item.stone") == 0 && inv.Count("item.stone") == stoneBefore && storage.ItemCount(woodItem) > 0;
            GD.Print($"[auto] stations: storage take ok={takeOk} (click chest slot {chestStoneSlot}: stone back {inv.Count("item.stone")}/{stoneBefore}, {woodItem} stays in the chest {storage.ItemCount(woodItem)})");

            // Right click takes half; drag-free checks of the layout next to the inventory.
            Click(storage.SlotControl(Enumerable.Range(0, storage.SlotCount).First(i => !storage.SlotControl(i).Stack.IsEmpty)).GetGlobalRect().GetCenter(), MouseButton.Right);
            await Frames(3);
            await Wait(0.3);
            await Shot(dir, "storage");

            var window = GetWindow();
            var oldSize = window.Size;
            bool layoutOk = true;
            string layout = "";
            craft.Open();
            foreach (var size in new[] { new Vector2I(1280, 720), new Vector2I(1920, 1080) })
            {
                window.Size = size;
                await Wait(0.45);
                var screen = GetViewport().GetVisibleRect().Size;
                var sr = storage.PanelRect;
                var ir = _hud.Inventory.PanelRect;
                var cr = craft.PanelRect;
                bool ok = sr.Size.X > 0 && sr.Position.X >= 0 && sr.Position.Y >= 0 && sr.End.Y <= screen.Y && sr.End.X <= ir.Position.X
                    && !sr.Intersects(ir) && !sr.Intersects(cr);
                layoutOk &= ok;
                layout += $" {screen.X:0}×{screen.Y:0}: storage {sr.Position.X:0},{sr.Position.Y:0} {sr.Size.X:0}×{sr.Size.Y:0}, crafting to x {cr.End.X:0}, inventory from x {ir.Position.X:0} {(ok ? "ok" : "OVERLAP")};";
                if (size.X == 1280) await Shot(dir, "storage_720p");
            }
            window.Size = oldSize;
            await Wait(0.3);
            GD.Print($"[auto] stations: storage layout ok={layoutOk}{layout}");
            craft.Close();

            // Walking away closes the chest.
            _world.TeleportPlayer(fx - 14, fz + 6);
            await Wait(0.5);
            bool autoClosed = !storage.IsOpen;
            GD.Print($"[auto] stations: storage closes when walking away ok={autoClosed}");
            _hud.Inventory.Close();
            _world.TeleportPlayer(fx, fz + 1);

            // ---- night: the campfire lights its surroundings
            var env = GetNodeOrNull<WorldEnvironment>("Environment")?.Environment;
            float sun = _sun?.LightEnergy ?? 1f;
            float bg = env?.BackgroundEnergyMultiplier ?? 1f, amb = env?.AmbientLightEnergy ?? 1f;
            SetTourTime(23.0); // night through the day/night cycle (stage 29)
            if (env != null)
            {
                env.BackgroundEnergyMultiplier = 0.08f;
                env.AmbientLightEnergy = 0.12f;
            }
            _world.Rig.ZoomTo(11f, 40f);
            await Wait(1.2);
            await Shot(dir, "campfire_night");
            SetTourTime(10.0);
            if (env != null)
            {
                env.BackgroundEnergyMultiplier = bg;
                env.AmbientLightEnergy = amb;
            }
            var light = FindFireLight(preview) ?? FindFireLight(_world.Buildings);
            GD.Print($"[auto] stations: campfire light ok={light != null && !light.ShadowEnabled && Math.Abs(light.OmniRange - BuildingDatabase.Get("building.campfire").LightRadius) < 0.01f} (range {light?.OmniRange:0.0}, shadows {light?.ShadowEnabled})");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] stations failed: {e}");
            GD.Print($"[auto] stations: exception ok=False {e.Message}");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _hud.Storage.Close();
            _hud.Crafting.Close();
            StationWindow.Find(_hud)?.Close();
            _hud.Inventory.Close();
            preview?.QueueFree();
            _world.Rig.ZoomTo(16f, 50f);
        }
    }

    static bool FreeAndTrue(Node node)
    {
        node.Free();
        return true;
    }

    static OmniLight3D FindFireLight(Node root)
    {
        if (root == null) return null;
        foreach (var n in root.FindChildren("FireLight", "OmniLight3D", true, false))
            if (n is OmniLight3D l) return l;
        return null;
    }

    /// <summary>
    /// The stations agent's copy has only a stub BuildingView: show the models directly so the
    /// screenshots show them. Does nothing once BuildingView draws the buildings itself.
    /// </summary>
    Node3D ShowModelsIfViewIsStub(List<Building> buildings)
    {
        if (_world.Buildings == null || _world.Buildings.GetChildCount() > 0) return null;
        var root = new Node3D { Name = "StationsPreview" };
        _world.AddChild(root);
        foreach (var b in buildings)
        {
            var def = BuildingDatabase.Get(b.Def);
            var model = BuildingModels.Create(def);
            if (model == null) continue;
            var (x, z) = StationRules.Center(b, def);
            model.Position = new Vector3((float)(x - _world.OriginX), Mathf.Max(_world.Player.GroundAt(x, z), 0f), (float)(z - _world.OriginZ));
            model.Rotation = new Vector3(0, -b.Rotation * Mathf.Pi / 2, 0);
            root.AddChild(model);
        }
        return root;
    }

    void ShiftClick(Vector2 position)
    {
        var vp = GetViewport();
        vp.PushInput(new InputEventMouseMotion { Position = position, GlobalPosition = position });
        vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ShiftPressed = true, Position = position, GlobalPosition = position });
        vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, ShiftPressed = true, Position = position, GlobalPosition = position });
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer test step (tools/mp_test.ps1) of a client (roles "a" and "walk"), right after
    /// MpBuilding: orders planks at a workbench through its station window (uses a bench nearby or places
    /// one first), waits for them in the bench's output and takes half of them (the rest stays for others) and moves a stack into the player's own chest and part of it back, leaving the rest in
    /// the chest for a later joiner. Prints "[mp] station craft: …" and "[mp] storage: …".
    /// </summary>
    async Task MpStations()
    {
        ulong start = SimMsec();
        try
        {
            await MpStationCraft();
            if (InGame) await MpStorage(Math.Max(15, 70 - (SimMsec() - start) / 1000.0));
        }
        catch (Exception e)
        {
            GD.PushError($"[mp] stations failed: {e}");
            GD.Print($"[mp] storage: failed ok=False {e.Message}");
        }
    }

    async Task MpStationCraft()
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            // The workbench path works from what every MP role has: wood from the felled tree, a
            // stone pickaxe from the start kit. Missing stone is mined, planks and sticks are
            // handcrafted, then a free spot next to the player is found with the build menu's check.
            var recipe = RecipeDatabase.Get("recipe.planks_workbench");
            var benchDef = BuildingDatabase.Get("building.workbench");
            if (recipe == null || benchDef == null)
            {
                GD.Print("[mp] station craft: none ok=False (workbench data missing)");
                return;
            }
            var near = StationRules.Nearest(_session.Buildings, recipe.Station, p.WorldX, p.WorldZ);
            if (near == null)
            {
                await MpWorkbenchMaterials(benchDef);
                if (!InGame) return;
                int count0 = _session.Buildings.All.Count;
                var placed = await MpPlace(benchDef);
                near = placed ?? StationRules.Nearest(_session.Buildings, recipe.Station, p.WorldX, p.WorldZ);
                if (near == null)
                {
                    GD.Print($"[mp] station craft: {recipe.Id} ok=False (placing {benchDef.Id} failed: {string.Join(" | ", notices)}; buildings {count0}->{_session.Buildings.All.Count}, inv={InventoryText(inv.ToData())})");
                    return;
                }
                GD.Print($"[mp] station placed: #{near.Id} {near.Def} at ({near.X}, {near.Z})");
            }
            // Order at the bench through its own window: the wood moves into the bench, the planks
            // appear in the bench's output (for everybody), then half of them are taken (right click).
            int units = Math.Min(2, RecipeRules.MaxUnits(recipe, inv));
            if (units < 1)
            {
                GD.Print($"[mp] station craft: {recipe.Id} ok=False (ingredients used up by the placement, inv={InventoryText(inv.ToData())})");
                return;
            }
            long benchId = near.Id;
            var bc = StationRules.Center(near, benchDef);
            if (StationRules.Distance(near, p.WorldX, p.WorldZ) > StationRules.Range - 1)
            {
                p.SetMoveTarget(bc.X, bc.Z + 1.8);
                await WaitFor(() => !InGame || StationRules.Distance(_session.Buildings.Get(benchId) ?? near, p.WorldX, p.WorldZ) < 2.8, 10);
                p.ClearTarget();
                await Wait(0.3);
            }
            StationState State() => _session.Buildings.Get(benchId)?.Crafting;
            int out0 = StationCraftRules.OutputCount(State(), "item.planks");
            int wood0 = inv.Count("item.wood"), planks0 = inv.Count("item.planks");
            OpenStation(benchId);
            await Frames(3);
            var st = StationWindow.Find(_hud);
            bool windowOk = st != null && st.IsOpen && st.BuildingId == benchId;
            st?.SelectRecipe(recipe.Id);
            for (int i = 0; i < 12 && st != null && st.Amount > 1; i++) st.PressAmount("−10");
            if (units == 2) st?.PressAmount("+1");
            bool enabled = st != null && st.CraftEnabled && st.Amount == units;
            if (enabled) st.PressCraft();
            else _session.Actions.Send(new StationCraftCommand(benchId, recipe.Id, units)); // window disagreed: let the rules decide
            bool moved = await WaitFor(() => !InGame || inv.Count("item.wood") <= wood0 - units, 5);
            int made = recipe.Outputs[0].Count * units;
            bool output = await WaitFor(() => !InGame || StationCraftRules.OutputCount(State(), "item.planks") >= out0 + made, recipe.CraftSeconds * units + 8);
            if (!InGame) return;
            int outNow = StationCraftRules.OutputCount(State(), "item.planks");
            GD.Print($"[mp] station output: #{benchId} planks={outNow} (ordered {units}, wood {wood0} -> {inv.Count("item.wood")})");
            int slot = State()?.Output?.Find(d => d.Item == "item.planks" && d.Count > 0)?.Slot ?? 0;
            int expectTake = Math.Max(1, (State()?.Output?.Find(d => d.Slot == slot)?.Count ?? outNow) / 2);
            if (st != null && st.IsOpen) st.TakeHalf(slot); // right click on the output slot
            else _session.Actions.Send(new StationTakeCommand(benchId, slot, -1, expectTake));
            bool took = await WaitFor(() => !InGame || inv.Count("item.planks") >= planks0 + expectTake, 5);
            st?.Close();
            _hud.Inventory.Close();
            if (!InGame) return;
            int left = StationCraftRules.OutputCount(State(), "item.planks");
            bool ok = windowOk && moved && output && took && inv.Count("item.planks") == planks0 + expectTake && left == outNow - expectTake && left > 0;
            GD.Print(Inv($"[mp] station craft: {recipe.Id} ok={ok} (station #{benchId} {near.Def}, window {windowOk} enabled {enabled}, {units} ordered, wood moved {moved}, output {out0} -> {outNow}, took {inv.Count("item.planks") - planks0}/{expectTake}, left in output {left}{(notices.Count > 0 ? ", notices " + string.Join(" | ", notices) : "")})"));
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
        }
    }

    readonly Dictionary<long, string> _mpStationSeen = new();

    /// <summary>
    /// Multiplayer test: logs the orders and output of every crafting station this game sees, from the
    /// snapshot ("[mp] station= …") and live ("[mp] station~ …"), once per change of orders or output.
    /// </summary>
    void MpWatchStations()
    {
        void Log(Building b, string tag)
        {
            var s = b?.Crafting;
            if (s == null || !StationCraftRules.IsCraftStation(BuildingDatabase.Get(b.Def))) return;
            string text = $"orders={StationCraftRules.UnitsOrdered(s)} output={InventoryText(s.Output ?? new List<SlotData>())}";
            if (_mpStationSeen.TryGetValue(b.Id, out var last) && last == text) return;
            _mpStationSeen[b.Id] = text;
            GD.Print($"[mp] station{tag} #{b.Id} {b.Def} {text}");
        }
        foreach (var b in _session.Buildings.All.OrderBy(b => b.Id)) Log(b, "=");
        _session.Buildings.Changed += b => Log(b, "~");
        _session.Buildings.Added += b => Log(b, "~");
    }

    /// <summary>
    /// Gets the workbench cost plus one wood for its planks recipe: mines stone at the nearest rock,
    /// then handcrafts planks and sticks from wood. Logs "[mp] station materials: …".
    /// </summary>
    async Task MpWorkbenchMaterials(BuildingDef bench)
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        int Need(string item) => bench.Cost.Where(c => c.Item == item).Sum(c => c.Amount);
        int stoneNeed = Need("item.stone");
        // Wood: sticks and planks by hand (2 per wood), two for the workbench order, a few for the chest test.
        int woodNeed = (Math.Max(0, Need("item.sticks") - inv.Count("item.sticks")) + 1) / 2
            + (Math.Max(0, Need("item.planks") - inv.Count("item.planks")) + 1) / 2 + 2 + 3;
        if (inv.Count("item.wood") < woodNeed)
        {
            var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 80);
            if (tree != null && p.StartGathering(tree))
            {
                await WaitFor(() => !InGame || !p.IsGathering || inv.Count("item.wood") >= woodNeed, 30);
                if (InGame && p.IsGathering) p.StopGathering();
            }
        }
        if (inv.Count("item.stone") < stoneNeed)
        {
            var rock = FindNode(p.WorldX, p.WorldZ, n => !n.IsTree && !_session.Changes.IsDepleted(n.Id), 80);
            if (rock != null && p.StartGathering(rock))
            {
                await WaitFor(() => !InGame || !p.IsGathering || inv.Count("item.stone") >= stoneNeed, 25);
                if (InGame && p.IsGathering) p.StopGathering();
            }
        }
        async Task Craft(string recipeId, string item, int want, int perUnit)
        {
            int missing = want - inv.Count(item);
            if (missing <= 0 || !InGame) return;
            int units = (missing + perUnit - 1) / perUnit;
            _session.Actions.Send(new CraftCommand(recipeId, units));
            var r = RecipeDatabase.Get(recipeId);
            await WaitFor(() => !InGame || inv.Count(item) >= want, units * (r?.CraftSeconds ?? 4) + 6);
        }
        await Craft("recipe.sticks", "item.sticks", Need("item.sticks"), 2);
        await Craft("recipe.planks", "item.planks", Need("item.planks"), 2);
        if (InGame) GD.Print($"[mp] station materials: {InventoryText(inv.ToData())}");
    }

    async Task MpStorage(double budget)
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        IPlayerDirectory dir = _net == NetMode.Client ? _client : _server;
        string me = dir?.Players.FirstOrDefault(pl => pl.NetId == dir.LocalNetId)?.PlayerId;

        // The own chest: the building agent's field if it exists, else the newest own chest.
        Building chest = null;
        if (GetType().GetField("_mpChestId", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(this) is long id && id > 0)
            chest = _session.Buildings.Get(id);
        chest ??= _session.Buildings.All.Where(b => b.Def == "building.chest" && b.Owner == me).OrderByDescending(b => b.Id).FirstOrDefault();
        if (chest == null)
        {
            GD.Print($"[mp] storage: put 0 none take 0 ok=False (no own chest among {_session.Buildings.All.Count} buildings)");
            return;
        }
        long chestId = chest.Id;
        var center = StationRules.Center(chest, BuildingDatabase.Get(chest.Def));
        if (StationRules.Distance(chest, p.WorldX, p.WorldZ) > StationRules.Range - 1)
        {
            p.SetMoveTarget(center.X, center.Z + 1.6);
            await WaitFor(() => !InGame || StationRules.Distance(_session.Buildings.Get(chestId) ?? chest, p.WorldX, p.WorldZ) < 2.5, Math.Min(10, budget / 2));
            p.ClearTarget();
            await Wait(0.3);
        }

        // A stack of at least two items that is not a tool.
        int slot = Enumerable.Range(0, inv.SlotCount)
            .Where(i => !inv[i].IsEmpty && inv[i].Count >= 2 && ItemDatabase.Get(inv[i].Item)?.IsTool != true)
            .OrderByDescending(i => inv[i].Count).DefaultIfEmpty(-1).First();
        if (slot < 0)
        {
            GD.Print($"[mp] storage: put 0 none take 0 ok=False (no stack of two, inv={InventoryText(inv.ToData())})");
            return;
        }
        string item = inv[slot].Item;
        int n = inv[slot].Count;
        int Stored() => (_session.Buildings.Get(chestId)?.Storage ?? new List<SlotData>()).Where(s => s.Item == item).Sum(s => s.Count);
        int stored0 = Stored();
        int invBefore = inv.Count(item);

        _hud.Inventory.Open(inv);
        _hud.Storage.Open(chestId);
        _session.Actions.Send(new StorageTransferCommand(chestId, true, slot, -1, 0));
        // 0.37 fix: a client gets the chest's storage and its own inventory in separate messages; wait for both (r37d: the
        // chest showed 4 wood while the inventory still had them, so the take-back was never tried).
        bool put = await WaitFor(() => !InGame || (Stored() >= stored0 + n && inv.Count(item) <= invBefore - n), 5);
        if (!InGame) return;
        put = Stored() == stored0 + n && inv.Count(item) == invBefore - n;

        int m = Math.Max(1, n / 2);
        var from = (_session.Buildings.Get(chestId)?.Storage ?? new List<SlotData>()).Where(s => s.Item == item).OrderByDescending(s => s.Count).FirstOrDefault();
        bool took = false;
        if (put && from != null)
        {
            _session.Actions.Send(new StorageTransferCommand(chestId, false, from.Slot, -1, m));
            took = await WaitFor(() => !InGame || (Stored() == stored0 + n - m && inv.Count(item) == invBefore - n + m), 5);
            took = took && Stored() == stored0 + n - m;
        }
        _hud.Storage.Close();
        _hud.Inventory.Close();
        bool ok = put && took && Stored() >= 1;
        GD.Print($"[mp] storage: put {n} {item} take {m} ok={ok} (chest #{chestId}, stored {stored0}->{Stored()}, inventory {invBefore}->{inv.Count(item)})");
    }
}
