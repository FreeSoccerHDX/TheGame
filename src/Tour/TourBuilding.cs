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

// Automated checks of building (roadmap stage 20): single-player tour step and multiplayer test step.
public partial class Main
{
    /// <summary>
    /// Id of the chest MpBuilding placed and left standing (0 = none); the stations test step
    /// (MpStations) uses it for the storage checks.
    /// </summary>
    long _mpChestId;

    /// <summary>
    /// Single-player tour step (--shots), runs after TourVitals: opens the build menu with a real B
    /// key event, chooses the chest with a real click on its card, places it with a real click on
    /// the ground (screenshots of the preview and the result), checks a blocked spot (local check
    /// and the authority's refusal), places and tears down a campfire (refund), checks that the
    /// chest blocks walking and that a click on it walks there and raises BuildingUsed. Materials
    /// are given through the authority for the setup. The chest stays. Prints "[auto] building: …".
    /// </summary>
    async Task TourBuilding(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var menu = _hud.Build;
        var chestDef = BuildingDatabase.Get("building.chest");
        var fireDef = BuildingDatabase.Get("building.campfire");
        if (p == null || inv == null || chestDef == null || fireDef == null)
        {
            GD.Print("[auto] building: setup ok=False (no player, authority or building data)");
            return;
        }
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        double x0 = p.WorldX, z0 = p.WorldZ;
        var rig = _world.Rig;
        try
        {
            var flat = FindFlat(p.WorldX, p.WorldZ) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            rig.ZoomTo(16f, 52f);
            rig.SnapToTarget();
            inv.Add("item.planks", 20);
            inv.Add("item.sticks", 8);
            inv.Add("item.stone", 10);
            inv.Add("item.wood", 8);
            await Wait(0.8);
            GD.Print($"[auto] building: {BuildingDatabase.All.Count} types, {_session.Buildings.All.Count} placed, inventory {InventoryText(inv.ToData())}");

            // 1) Open with the real key, choose the chest with a real click on its card.
            PressKey(Key.B);
            await Frames(3);
            bool opened = menu.IsOpen;
            var cardRect = menu.CardRect(chestDef.Id);
            Click(cardRect.GetCenter());
            await Frames(2);
            bool chosen = menu.Current == BuildMenu.Mode.Place && menu.Selected == chestDef && p.InBuildMode;
            GD.Print($"[auto] building: menu open {opened}, panel {menu.PanelRect.Position.X:0},{menu.PanelRect.Position.Y:0} {menu.PanelRect.Size.X:0}×{menu.PanelRect.Size.Y:0}, chest chosen {chosen} ok={opened && chosen}");

            // 2) Preview 3 m east of the player, then a real left click places it.
            int cx = (int)Math.Floor(p.WorldX) + 3, cz = (int)Math.Floor(p.WorldZ);
            var spot = FreeCell(chestDef, cx, cz);
            if (spot is { } s) (cx, cz) = s;
            var screen = CellScreen(chestDef, cx, cz, 0);
            menu.PointerOverride = screen;
            await Frames(3);
            bool ghost = _world.Buildings.GhostVisible && _world.Buildings.GhostOkShown && menu.Cell == (cx, cz);
            await Shot(dir, "build_ghost");
            int planks0 = inv.Count("item.planks");
            int placed0 = menu.PlacedCount;
            Click(screen);
            await Frames(3);
            var chest = _session.Buildings.All.FirstOrDefault(b => b.Def == chestDef.Id && b.X == cx && b.Z == cz);
            bool placed = chest != null && inv.Count("item.planks") == planks0 - 6 && menu.PlacedCount == placed0 + 1 && _world.Buildings.Count == _session.Buildings.All.Count;
            await Wait(0.3);
            await Shot(dir, "build_placed");
            GD.Print($"[auto] building: placed #{chest?.Id} chest at ({cx}, {cz}), preview green {ghost}, planks {planks0} -> {inv.Count("item.planks")}, views {_world.Buildings.Count} ok={ghost && placed}");

            // 3) Blocked spot: on the chest. The preview is red, a click sends nothing; a command sent
            //    anyway is refused by the authority with a notice.
            Click(menu.CardRect(fireDef.Id).GetCenter());
            await Frames(2);
            menu.PointerOverride = CellScreen(fireDef, cx, cz, 0);
            await Frames(3);
            bool red = _world.Buildings.GhostVisible && !_world.Buildings.GhostOkShown && SiteRules.IsObstacle(menu.Problem);
            int count0 = _session.Buildings.All.Count;
            Click(menu.PointerOverride.Value);
            await Frames(2);
            notices.Clear();
            _session.Actions.Send(new PlaceBuildingCommand(fireDef.Id, cx, cz, 0));
            await Frames(2);
            bool refused = _session.Buildings.All.Count == count0 && notices.Any(SiteRules.IsObstacle);
            await Shot(dir, "build_blocked");
            // Water: the nearest water point is refused too.
            var water = FindWater(p.WorldX, p.WorldZ, 60);
            bool waterOk = true;
            string waterInfo = "no water near";
            if (water is { } w)
            {
                var (wx, wz) = Footprint.OriginFor(fireDef, 0, w.X, w.Z);
                string local = GameAuthority.PlacementProblem(fireDef, wx, wz, 0, (gx, gz) => _world.Generator.Height(gx, gz), null, null, null);
                waterOk = local == BuildRules.TextWater || local == BuildRules.TextTooSteep;
                waterInfo = $"water ({wx}, {wz}): '{local}'";
            }
            GD.Print($"[auto] building: blocked on the chest: preview red {red} '{menu.Problem}', authority refused {refused} '{notices.LastOrDefault()}', {waterInfo} ok={red && refused && waterOk}");

            // 4) Rotate with R, place a campfire, tear it down in the remove mode (refund).
            PressKey(Key.R);
            await Frames(2);
            bool rotated = menu.BuildRotation == 1;
            int fx = cx, fz = cz - 3;
            if (FreeCell(fireDef, fx, fz, menu.BuildRotation) is { } fs) (fx, fz) = fs;
            menu.PointerOverride = CellScreen(fireDef, fx, fz, menu.BuildRotation);
            await Frames(3);
            var before = ItemCounts(inv);
            Click(menu.PointerOverride.Value);
            await Frames(3);
            var fire = _session.Buildings.All.FirstOrDefault(b => b.Def == fireDef.Id);
            bool firePlaced = fire != null && fire.Rotation == 1 && fireDef.Cost.All(c => before.GetValueOrDefault(c.Item) - inv.Count(c.Item) == c.Amount);
            Click(menu.RemoveToggleRect.GetCenter());
            await Frames(2);
            bool removeMode = menu.Current == BuildMenu.Mode.Remove;
            bool removed = false;
            if (fire != null)
            {
                var fireScreen = CellScreen(fireDef, fire.X, fire.Z, fire.Rotation, 0.25f);
                p.AimOverride = fireScreen;
                await Wait(0.2);
                await Shot(dir, "build_remove_hover");
                Click(fireScreen);
                await Frames(3);
                p.AimOverride = null;
                removed = _session.Buildings.Get(fire.Id) == null && SameCounts(before, ItemCounts(inv)) && menu.RemovedCount >= 1;
            }
            GD.Print($"[auto] building: rotated {rotated}, campfire placed {firePlaced} (#{fire?.Id} r{fire?.Rotation}), remove mode {removeMode}, removed with refund {removed} ok={rotated && firePlaced && removeMode && removed}");

            // 5) B closes the menu and leaves build mode.
            PressKey(Key.B);
            await Frames(2);
            menu.PointerOverride = null;
            bool closed = !menu.IsOpen && !p.InBuildMode && !_world.Buildings.GhostVisible;

            // 6) The chest blocks walking: a figure put onto it is pushed out.
            bool blocks = false;
            if (chest != null)
            {
                var f = chest.GetFootprint();
                _world.TeleportPlayer(f.CenterX, f.CenterZ);
                blocks = f.DistanceTo(p.WorldX, p.WorldZ) >= PlayerCharacter.Radius - 0.01;
                _world.TeleportPlayer(f.CenterX - 3.0, f.CenterZ + 0.5);
                rig.SnapToTarget();
                await Wait(0.3);
            }
            GD.Print($"[auto] building: menu closed by B {closed}, chest blocks walking {blocks} ok={closed && blocks}");

            // 7) Hover text and a real right click on the chest: he walks there, no window; the left click opens it.
            bool used = false;
            string hover = "";
            if (chest != null)
            {
                var chestScreen = CellScreen(chestDef, chest.X, chest.Z, chest.Rotation, 0.4f);
                p.AimOverride = chestScreen;
                // 0.47 (r47a): under load the label can follow the aim a long frame later.
                await Wait(0.25);
                await WaitUntil(() => _hud.Interaction.HoverVisible, 3);
                hover = $"{p.HoverTitle} | {p.HoverDetail}";
                bool hoverShown = _hud.Interaction.HoverVisible;
                await Shot(dir, "build_hover");
                p.AimOverride = null;
                int uses0 = p.BuildingUseCount;
                Building usedBuilding = null;
                void OnUsed(Building b) => usedBuilding = b;
                p.BuildingUsed += OnUsed;
                Click(chestScreen, MouseButton.Right);
                await WaitUntil(() => p.BuildingUseCount > uses0, 8);
                p.BuildingUsed -= OnUsed;
                await Wait(0.4);
                await Shot(dir, "build_used");
                bool opens = !_hud.Storage.IsOpen && await OpenByClick(chest) && _hud.Storage.IsOpen;
                used = opens && usedBuilding?.Id == chest.Id && hoverShown && p.HoverTitle.StartsWith(chestDef.Name);
                GD.Print(Inv($"[auto] building: hover '{hover}' shown {hoverShown}, right click walks to the chest {usedBuilding?.Id == chest.Id}, left click opens it {opens}, distance {chest.GetFootprint().DistanceTo(p.WorldX, p.WorldZ):0.00} m ok={used}"));
                _hud.Storage.Close();
                _hud.Crafting.Close();
                CloseWindows49();
            }
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            menu.PointerOverride = null;
            menu.Close();
            p.AimOverride = null;
            _world.TeleportPlayer(x0, z0);
            await Wait(0.3);
            GD.Print($"[auto] building: done, {_session.Buildings.All.Count} building(s) standing");
        }
    }

    /// <summary>Screen position of a footprint's centre at <paramref name="up"/> metres above the ground.</summary>
    Vector2 CellScreen(BuildingDef def, int x, int z, int rotation, float up = 0f)
    {
        var f = Footprint.Of(def, x, z, rotation);
        float ground = Mathf.Max(_world.Generator.Height(f.CenterX, f.CenterZ), 0f);
        return _world.Rig.Camera.UnprojectPosition(new Vector3((float)(f.CenterX - _world.OriginX), ground + up, (float)(f.CenterZ - _world.OriginZ)));
    }

    /// <summary>0.47: the nearest free cell (<see cref="FreeCell"/>) in rings of 2 m around (x, z), from 4 m on; null = none within <paramref name="max"/>.</summary>
    (int X, int Z)? FreeCellAround(BuildingDef def, int x, int z, int max)
    {
        for (int r = 4; r <= max; r += 2)
        for (int dx = -r; dx <= r; dx += 2)
        for (int dz = -r; dz <= r; dz += 2)
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) == r && FreeCell(def, x + dx, z + dz) is { } free) return free;
        return null;
    }

    /// <summary>0.47 (MP tests): what these units do as this client sees them, for a step that failed.</summary>
    void PrintUnits47(string step, params long[] ids)
    {
        foreach (long id in ids)
            if (_session?.Units.Get(id) is { } u)
                GD.Print(Inv($"[mp] {step}-unit #{id} {u.Order} target={u.Target} {_session.Buildings.Get(u.Target)?.Def ?? "-"} at ({u.X:0.0}, {u.Z:0.0}) {u.Activity} auto={u.Auto} fetching={u.Fetching} carry={u.Carry ?? "-"} wait='{u.WaitReason}'"));
    }

    /// <summary>The nearest origin cell around (x, z) (rings up to 4 m) the build menu's local check allows, or null.</summary>
    (int X, int Z)? FreeCell(BuildingDef def, int x, int z, int rotation = 0)
    {
        for (int r = 0; r <= 4; r++)
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
            if (_hud.Build.CheckPlacement(def, x + dx, z + dz, rotation) == null) return (x + dx, z + dz);
        }
        return null;
    }

    void PressKey(Key key)
    {
        var vp = GetViewport();
        vp.PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        vp.PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
    }

    /// <summary>
    /// Multiplayer test step (tools/mp_test.ps1) of a client (roles "a" and "walk"): makes planks if
    /// needed, places and tears down a building (campfire if affordable, else a chest), places a chest
    /// that stays (<see cref="_mpChestId"/>) and checks that a spot on it is refused. At most about 40 s.
    /// Prints "[mp] build placed/blocked/removed: … ok=…".
    /// </summary>
    async Task MpBuilding()
    {
        ulong start = SimMsec();
        double Budget() => 40.0 - (SimMsec() - start) / 1000.0;
        var inv = _session.Inventory;
        var menu = _hud.Build;
        var chestDef = BuildingDatabase.Get("building.chest");
        var fireDef = BuildingDatabase.Get("building.campfire");
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        bool placedOk = false, blockedOk = false, removedOk = false;
        long placedId = 0, removedId = 0;
        string blockedReason = "-";
        try
        {
            if (chestDef == null) return;
            // Planks for one chest (the tear-down test gets its cost back).
            int need = chestDef.Cost.Where(c => c.Item == "item.planks").Sum(c => c.Amount);
            if (inv.Count("item.planks") < need)
            {
                int units = (need - inv.Count("item.planks") + 1) / 2;
                if (inv.Count("item.wood") < units && Budget() > 30) await MpGather();
                if (!InGame) return;
                units = Math.Min(units, inv.Count("item.wood"));
                if (units > 0)
                {
                    _session.Actions.Send(new CraftCommand("recipe.planks", units));
                    var planks = RecipeDatabase.Get("recipe.planks");
                    await WaitFor(() => !InGame || inv.Count("item.planks") >= need, units * (planks?.HandcraftSeconds ?? 3) + 4);
                    if (!InGame) return;
                }
            }
            GD.Print($"[mp] build start: inv={InventoryText(inv.ToData())} budget={Budget():0}s");
            menu.Open();

            // Tear-down test first: place and remove (campfire if affordable, else a chest).
            var tempDef = BuildRules.CanAfford(fireDef, inv) ? fireDef : chestDef;
            var temp = await MpPlace(tempDef);
            if (temp != null && InGame)
            {
                removedId = temp.Id;
                var before = ItemCounts(inv);
                foreach (var c in tempDef.Cost) before[c.Item] = before.GetValueOrDefault(c.Item) + c.Amount;
                menu.SetMode(BuildMenu.Mode.Remove);
                menu.RemoveBuilding(temp);
                await WaitFor(() => !InGame || (_session.Buildings.Get(temp.Id) == null && SameCounts(before, ItemCounts(inv))), 5);
                removedOk = _session.Buildings.Get(temp.Id) == null && SameCounts(before, ItemCounts(inv));
            }
            if (!InGame) return;
            GD.Print($"[mp] build removed: #{removedId} {tempDef?.Id} ok={removedOk}");

            // The chest that stays.
            var chest = await MpPlace(chestDef);
            if (!InGame) return;
            placedOk = chest != null;
            placedId = chest?.Id ?? 0;
            if (chest != null) _mpChestId = chest.Id;

            // Blocked: a chest on the chest, sent past the local check; the server refuses it.
            if (chest != null)
            {
                var invBefore = ItemCounts(inv);
                int count = _session.Buildings.All.Count;
                notices.Clear();
                _session.Actions.Send(new PlaceBuildingCommand(chestDef.Id, chest.X, chest.Z, 0));
                await WaitFor(() => !InGame || notices.Count > 0, 4);
                await Wait(0.3);
                blockedReason = notices.FirstOrDefault() ?? "no notice";
                blockedOk = notices.Any(SiteRules.IsObstacle) && _session.Buildings.All.Count == count && SameCounts(invBefore, ItemCounts(inv));
            }
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            menu.Close();
            if (InGame)
            {
                GD.Print($"[mp] build placed: #{placedId} building.chest ok={placedOk}");
                GD.Print($"[mp] build blocked: {blockedReason} ok={blockedOk}");
                if (removedId == 0) GD.Print("[mp] build removed: #0 none ok=False");
                GD.Print($"[mp] build done in {(SimMsec() - start) / 1000.0:0.0} s inv={InventoryText(inv.ToData())}");
            }
        }
    }

    /// <summary>Places a building on the nearest free spot 2–4 m from the player through the build menu; waits for the server (null = failed).</summary>
    async Task<Building> MpPlace(BuildingDef def)
    {
        var p = _world.Player;
        var menu = _hud.Build;
        if (def == null || !BuildRules.CanAfford(def, _session.Inventory))
        {
            GD.Print($"[mp] build: cannot afford {def?.Id} inv={InventoryText(_session.Inventory.ToData())}");
            return null;
        }
        var spot = FreeCell(def, (int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ));
        spot ??= FreeCell(def, (int)Math.Floor(p.WorldX) - 3, (int)Math.Floor(p.WorldZ));
        if (spot == null) // 0.39: no room for a big (6×6) building here: walk to the nearest free ground
        {
            (int X, int Z)? far = null;
            for (int r = 8; far == null && r <= 48; r += 8)
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
                    if ((far = FarFreeCell(def, (int)Math.Floor(p.WorldX) + dx * r, (int)Math.Floor(p.WorldZ) + dz * r)) != null) break;
            if (far is { } g)
            {
                p.WalkTo(g.X + 0.5, g.Z - 1.5);
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, g.X + 0.5, g.Z - 1.5) < 2, 40);
                if (!InGame) return null;
                if (_hud.Build.CheckPlacement(def, g.X, g.Z, 0) == null) spot = far;
                spot ??= FreeCell(def, (int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ));
            }
        }
        if (spot == null) // 0.49: nothing within 48 m, or the way there was blocked: free ground of its own
        {
            await MpGoToRoom49("place " + def.Id, 8);
            if (!InGame) return null;
            spot = FreeCell(def, (int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ));
        }
        if (spot is not { } s)
        {
            GD.Print($"[mp] build: no free spot for {def.Id} near ({p.WorldX:0.0}, {p.WorldZ:0.0})");
            return null;
        }
        var before = ItemCounts(_session.Inventory);
        var notes = new List<string>();
        void OnNotice(GameEvent e) { if (e is NoticeEvent n) notes.Add(n.Text); }
        _session.Actions.EventReceived += OnNotice;
        try { return await MpPlaceSent(def, s, before, notes); }
        finally { _session.Actions.EventReceived -= OnNotice; }
    }

    async Task<Building> MpPlaceSent(BuildingDef def, (int X, int Z) s, Dictionary<string, int> before, List<string> notes)
    {
        var p = _world.Player;
        var menu = _hud.Build;
        menu.Select(def.Id);
        // 0.43 fix: FreeCell checked the spot at turn 0, PlaceAt places at the menu's turn, which a cliff mine of an earlier
        // step leaves set (BuildMenuMine.cs): r43a refused the woodcutter's hut with "Der Eingang wäre versperrt".
        for (int turns = 0; turns < 8 && menu.BuildRotation != 0; turns++) menu.Rotate();
        string problem = menu.PlaceAt(s.X, s.Z);
        if (problem != null)
        {
            GD.Print($"[mp] build: local check refused {def.Id} at ({s.X}, {s.Z}): {problem}");
            return null;
        }
        Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s.X && b.Z == s.Z);
        bool CostTaken() => def.Cost.All(c => before.GetValueOrDefault(c.Item) - _session.Inventory.Count(c.Item) == c.Amount);
        // 0.11 rule: the cost comes from the village stockpile first, the rest from the inventory (0.36: the stockpile often
        // holds planks by now), so the inventory may lose less than the cost or nothing at all.
        bool PaidWithStock() => def.Cost.All(c => before.GetValueOrDefault(c.Item) - _session.Inventory.Count(c.Item) is var d && d >= 0 && d <= c.Amount);
        await WaitFor(() => !InGame || Found() != null, 5);
        if (Found() != null) await WaitFor(() => !InGame || CostTaken(), 1.5); // the inventory sync follows the building
        menu.SetMode(BuildMenu.Mode.None);
        var b = Found();
        if (b != null && !CostTaken() && PaidWithStock()) return b;
        if (InGame && (b == null || !CostTaken()))
            GD.Print($"[mp] build: {def.Id} at ({s.X}, {s.Z}) r{menu.BuildRotation} found={b != null} cost taken={CostTaken()} "
                + $"before={string.Join(",", def.Cost.Select(c => $"{c.Item}:{before.GetValueOrDefault(c.Item)}->{_session.Inventory.Count(c.Item)}"))} hero=({p.WorldX:0.0}, {p.WorldZ:0.0}) notices='{string.Join(" | ", notes)}'");
        return b != null && CostTaken() ? b : null;
    }
}
