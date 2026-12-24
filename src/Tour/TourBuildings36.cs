using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.36 (agent B) buildings: single-player tour step "buildings36" and multiplayer step (group "buildings36",
// tools/mp_test.ps1). Rules in src/Game/Buildings.cs (BuildAngle), Defense.cs (Wrecked, Flechtzaun); authority in
// src/Net/GameAuthority.Wrecked.cs; views in src/World/BuildingViewDiagonal.cs, src/UI/BuildMenuWalls.cs.
public partial class Main
{
    /// <summary>
    /// Tour step "buildings36" (list workers,village before it). On open ground: a diagonal Flechtzaun line dragged in
    /// the build menu, its preview shows the diagonal joints ("buildings36_wattle_preview"), the built line joins
    /// diagonally; a diagonal palisade with a 45° gate placed through the build menu (R turns it by 45°, ghost
    /// "buildings36_gate_ghost"), the gate replaces three segments and joins the wall ("buildings36_gate"); a chest
    /// below 20 %: hover "Beschädigt – reparieren", storage refused, a click repairs it ("buildings36_repair"); at 50 %
    /// a click opens it and Shift + click repairs; the build menu tab "Verteidigung" with Kaserne and Flechtzaun
    /// ("buildings36_menu"). Prints "[auto] buildings36: … ok=…".
    /// </summary>
    async Task TourBuildings36(string dir)
    {
        var p = _world?.Player;
        var view = _world?.Buildings;
        var menu = _hud?.Build;
        if (p == null || view == null || menu == null || _authority == null || _session?.Village == null)
        {
            GD.Print("[auto] buildings36: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        bool debug0 = _authority.AllowDebugCommands;
        _authority.AllowDebugCommands = true;
        var placed = new List<long>();
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        if (menu.IsOpen) menu.Close();
        try
        {
            _authority.ClearEnemies(p.WorldX, p.WorldZ, 200);
            var area = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX + 10, p.WorldZ + 6, 9, 180, noUnits: true);
            if (area == null)
            {
                GD.Print("[auto] buildings36: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(area.Value.X), oz = (int)Math.Floor(area.Value.Z);
            var clear = new List<(int, int)>();
            for (int z = oz - 10; z <= oz + 10; z++)
            for (int x = ox - 10; x <= ox + 10; x++)
                clear.Add((x, z));
            _authority.DebugClearNodes(clear);
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.sticks", 60);
            _authority.VillageDeposit(team, "item.planks", 60);
            Building At(string def, int x, int z) => _session.Buildings.All.FirstOrDefault(b => b.Def == def && b.X == x && b.Z == z && b.Level == 0);
            void Look(double x, double z, float zoom)
            {
                _world.Rig.RotateTo(0f);
                _world.Rig.ZoomTo(zoom, 50f);
                _world.Rig.SnapToTarget();
            }
            // The hero stands 6 m beside (x, z) on the side from which the cell is seen above the build menu panel.
            async Task Frame(double x, double z, BuildingDef def, int cx, int cz, int rot)
            {
                var vis = GetViewport().GetVisibleRect();
                foreach (var (dx, dz) in new[] { (0.5, 6.5), (0.5, -5.5), (6.5, 0.5), (-5.5, 0.5) })
                {
                    _world.TeleportPlayer(x + dx, z + dz);
                    Look(x, z, 14f);
                    await Frames(3);
                    var sp = CellScreen(def, cx, cz, rot);
                    if (vis.Grow(-40).HasPoint(sp) && !menu.PanelRect.Grow(30).HasPoint(sp) && sp.Y < vis.Size.Y * 0.6f) return;
                }
            }

            // 1) A diagonal Flechtzaun line dragged in the build menu: the preview shows the diagonal joints.
            var wattleDef = BuildingDatabase.Get(DefenseRules.WattleFence);
            int wx0 = ox - 8, wz0 = oz - 8, wx1 = ox - 3, wz1 = oz - 3;
            menu.Open();
            menu.Select(DefenseRules.WattleFence);
            await Frames(2);
            await Frame(ox - 5.5, oz - 5.5, wattleDef, wx1, wz1, 0);
            await Wait(0.3);
            menu.BeginWallLine(wx0, wz0);
            menu.PointerOverride = CellScreen(wattleDef, wx1, wz1, 0);
            await Frames(4);
            int previewCells = menu.WallPreviewCount, previewOk = menu.WallPreviewOk, previewJoints = menu.WallPreviewJoints;
            await Shot(dir, "buildings36_wattle_preview");
            string sent = menu.EndWallLine(wx1, wz1);
            menu.PointerOverride = null;
            menu.Close();
            await Frames(4);
            var fences = Enumerable.Range(0, 6).Select(i => At(DefenseRules.WattleFence, wx0 + i, wz0 + i)).ToList();
            placed.AddRange(fences.Where(f => f != null).Select(f => f.Id));
            await Frames(3);
            int midMask = fences[2] == null ? -1 : view.WallMaskOf(fences[2].Id);
            bool wattleOk = sent == null && previewCells == 6 && previewOk == 6 && previewJoints >= 4 && fences.All(f => f != null && f.Construction == null)
                            && midMask == (WallJoin.SE | WallJoin.NW);
            GD.Print(Inv($"[auto] buildings36: Flechtzaun line ({sent ?? "sent"}): preview {previewOk}/{previewCells} cells, {previewJoints} diagonal joints, built {fences.Count(f => f != null)}, middle joint {midMask} ok={wattleOk}"));

            // 2) A diagonal palisade and a 45° gate through the build menu (R turns it by 45°).
            int px0 = ox, pz0 = oz;
            _world.TeleportPlayer(ox + 4.5, oz + 1.5);
            await Frames(3);
            _session.Actions.Send(new PlaceWallCommand(DefenseRules.Palisade, px0, pz0, px0 + 6, pz0 + 6));
            await Frames(4);
            var gateDef = BuildingDatabase.Get(DefenseRules.Gate);
            menu.Open();
            menu.Select(DefenseRules.Gate);
            await Frames(2);
            await Frame(ox + 3.5, oz + 3.5, gateDef, px0 + 2, pz0 + 2, 4);
            int turns = 0;
            while (menu.BuildRotation != 4 && turns++ < 8) menu.Rotate();
            menu.PointerOverride = CellScreen(gateDef, px0 + 2, pz0 + 2, 4);
            await Frames(4);
            bool ghost = view.GhostVisible && view.GhostOkShown;
            await Shot(dir, "buildings36_gate_ghost");
            string gateProblem = menu.PlaceAt(px0 + 2, pz0 + 2);
            menu.PointerOverride = null;
            menu.Close();
            await Frames(4);
            var gate = _session.Buildings.All.FirstOrDefault(b => b.Def == DefenseRules.Gate && b.X == px0 + 2 && b.Z == pz0 + 2);
            if (gate != null) placed.Add(gate.Id);
            for (int i = 0; i <= 6; i++)
                if (At(DefenseRules.Palisade, px0 + i, pz0 + i) is { } seg) placed.Add(seg.Id);
            bool replaced = Enumerable.Range(2, 3).All(i => At(DefenseRules.Palisade, px0 + i, pz0 + i) == null);
            await WaitFor(() => gate == null || view.DiagonalGatesShown > 0, 3);
            await Frames(3);
            var before = At(DefenseRules.Palisade, px0 + 1, pz0 + 1);
            var after = At(DefenseRules.Palisade, px0 + 5, pz0 + 5);
            int mb = before == null ? -1 : view.WallMaskOf(before.Id), ma = after == null ? -1 : view.WallMaskOf(after.Id);
            bool joins = mb == (WallJoin.SE | WallJoin.NW) && ma == (WallJoin.SE | WallJoin.NW);
            await Wait(0.4);
            await Shot(dir, "buildings36_gate");
            GD.Print(Inv($"[auto] buildings36: 45° gate: turned {turns}x to {menu.BuildRotation} ({BuildAngle.Degrees(menu.BuildRotation)}°), ghost ok {ghost}, placed {gateProblem ?? "yes"} rotation {gate?.Rotation}, 3 segments replaced {replaced}, wings shown {view.DiagonalGatesShown}, wall joins the gate corners {mb}/{ma} ok={ghost && gateProblem == null && gate?.Rotation == 4 && replaced && view.DiagonalGatesShown > 0 && joins}"));

            // 3) A chest below 20 %: hover says so, storage refused, a click repairs it.
            var chestDef = BuildingDatabase.Get("building.chest");
            var spot = FreeCell(chestDef, ox + 6, oz - 6) ?? FreeCell(chestDef, ox - 6, oz + 6);
            if (spot is not { } cs)
            {
                GD.Print("[auto] buildings36: no spot for the chest ok=False");
                return;
            }
            var chest = _session.Buildings.Add(new Building { Def = chestDef.Id, X = cs.X, Z = cs.Z, Team = team, Owner = GameSettings.Current.PlayerId });
            placed.Add(chest.Id);
            var cf = chest.GetFootprint();
            _world.TeleportPlayer(cf.CenterX, cf.Z1 + 2.0);
            Look(cf.CenterX, cf.CenterZ, 9f);
            await Frames(3);
            float max = DefenseRules.MaxHealth(chest);
            _session.Actions.Send(new DebugDamageBuildingCommand(chest.Id, max * 0.9f));
            bool wrecked = await WaitFor(() => DefenseRules.Wrecked(_session.Buildings.Get(chest.Id)), 3);
            p.AimOverride = CellScreen(chestDef, cs.X, cs.Z, 0, 0.4f);
            await Wait(0.4);
            string hover = p.HoverTitle;
            p.AimOverride = null;
            _session.Inventory.Add("item.stone", 3);
            int slot = -1;
            for (int i = 0; i < _session.Inventory.SlotCount && slot < 0; i++)
                if (_session.Inventory[i].Item == "item.stone") slot = i;
            if (slot >= 0) _session.Actions.Send(new StorageTransferCommand(chest.Id, true, slot, -1, 0));
            await Frames(3);
            bool refused = (_session.Buildings.Get(chest.Id)?.Storage?.All(s => s == null || s.Count == 0) ?? true) && _authority.WreckedRefusals > 0;
            p.StartUsing(_session.Buildings.Get(chest.Id));
            bool repairing = await WaitFor(() => p.IsBuilding && p.BuildSiteId == chest.Id, 8);
            await Wait(0.6);
            await Shot(dir, "buildings36_repair");
            bool fixedUp = await WaitFor(() => DefenseRules.Fraction(_session.Buildings.Get(chest.Id)) >= DefenseRules.WreckedShare, 40);
            bool noWindow = !_hud.Storage.IsOpen;
            GD.Print(Inv($"[auto] buildings36: chest below 20 %: wrecked {wrecked}, hover '{hover}', storage refused {refused}, click repairs {repairing}, above 20 % again {fixedUp}, no window {noWindow} ok={wrecked && hover.Contains(DefenseRules.TextWrecked) && refused && repairing && fixedUp && noWindow}"));
            StopHeroBuild();
            p.StopUsing();
            await Frames(3);

            // 4) At 50 % a click opens the chest; Shift + click repairs (and the hover says so).
            var c50 = _session.Buildings.Get(chest.Id);
            float target = max * 0.5f - c50.Damage;
            _session.Actions.Send(new DebugDamageBuildingCommand(chest.Id, target));
            await WaitFor(() => Math.Abs(DefenseRules.Fraction(_session.Buildings.Get(chest.Id)) - 0.5f) < 0.05f, 3);
            _world.TeleportPlayer(cf.CenterX, cf.Z1 + 2.0);
            p.AimOverride = CellScreen(chestDef, cs.X, cs.Z, 0, 0.4f);
            await Wait(0.4);
            string detail = p.HoverDetail;
            p.AimOverride = null;
            p.WalkToAndOpen(_session.Buildings.Get(chest.Id));
            bool opened = await WaitFor(() => _hud.Storage.IsOpen, 6);
            _hud.Storage.Close();
            CloseWindows49();
            await Frames(2);
            bool shiftRepair = p.StartRepair(_session.Buildings.Get(chest.Id)) && await WaitFor(() => p.IsBuilding && p.BuildSiteId == chest.Id, 8);
            bool notOpened = !_hud.Storage.IsOpen;
            StopHeroBuild();
            p.StopUsing();
            GD.Print(Inv($"[auto] buildings36: chest at 50 %: click opens {opened}, hover '{detail.Replace('\n', '|')}', Shift + click repairs {shiftRepair} (no window {notOpened}) ok={opened && detail.Contains("Reparieren (Held)") && shiftRepair && notOpened}"));

            // 5) The build menu tab "Verteidigung": Kaserne, Schießstand, Stall and the Flechtzaun.
            menu.Open();
            menu.ShowCategory("Verteidigung");
            await Frames(3);
            var cards = menu.VisibleCards.ToList();
            // The Kaserne, Schießstand and Stall sit in this tab (cards of a later age are hidden in the tour).
            bool tab = cards.Contains(DefenseRules.WattleFence) && cards.All(id => BuildingDatabase.Get(id)?.Category == "Verteidigung")
                       && new[] { "building.barracks", "building.archery_range", "building.stable" }.All(id => UI.BuildMenu.CategoryOf(BuildingDatabase.Get(id)) == "Verteidigung");
            await Shot(dir, "buildings36_menu");
            menu.Close();
            GD.Print($"[auto] buildings36: build menu Verteidigung: {cards.Count} cards, Kaserne/Schießstand/Stall/Flechtzaun {tab} ok={tab}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] buildings36: failed {e.Message} ok=False");
        }
        finally
        {
            menu.PointerOverride = null;
            p.AimOverride = null;
            StopHeroBuild();
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            if (menu.IsOpen) menu.Close();
            foreach (long id in placed)
                if (_session.Buildings.Get(id) is { } b) _session.Actions.Send(new RemoveBuildingCommand(b.Id));
            _authority.AllowDebugCommands = debug0;
        }
    }

    /// <summary>
    /// MP step "buildings36" (role a): the client places a chest, the server damages it below 20 %: a storage move is
    /// refused, a click makes the hero repair it until it works again; then a diagonal Flechtzaun line (the existing wall
    /// line command) and a 45° gate through the build menu over it (rotation 4 arrives through the server).
    /// </summary>
    Task MpBuildings36() => MpInRoom49("buildings36", 10, MpBuildings36Here);

    async Task MpBuildings36Here()
    {
        try
        {
            var p = _world.Player;
            var chestDef = BuildingDatabase.Get("building.chest");
            foreach (var (item, n) in new[] { ("item.planks", 20), ("item.sticks", 30), ("item.wood", 20) })
                if (_session.Inventory.Count(item) < n) _session.Actions.Send(new DebugHeroItemsCommand(item, n - _session.Inventory.Count(item)));
            await WaitFor(() => !InGame || _session.Inventory.Count("item.sticks") >= 30 && _session.Inventory.Count("item.planks") >= 20, 8);
            if (!InGame) return;
            var chest = await MpPlace(chestDef);
            if (chest == null)
            {
                GD.Print("[mp] buildings36: chest not placed ok=False");
                return;
            }
            _session.Actions.Send(new DebugDamageBuildingCommand(chest.Id, DefenseRules.MaxHealth(chest) * 0.9f));
            bool wrecked = await WaitFor(() => !InGame || DefenseRules.Wrecked(_session.Buildings.Get(chest.Id)), 6);
            int slot = -1;
            for (int i = 0; i < _session.Inventory.SlotCount && slot < 0; i++)
                if (_session.Inventory[i].Item == "item.wood") slot = i;
            int wood0 = _session.Inventory.Count("item.wood");
            if (slot >= 0) _session.Actions.Send(new StorageTransferCommand(chest.Id, true, slot, -1, 0));
            await Wait(1.0);
            bool refused = _session.Inventory.Count("item.wood") == wood0 && (_session.Buildings.Get(chest.Id)?.Storage?.All(s => s == null || s.Count == 0) ?? true);
            p.StartUsing(_session.Buildings.Get(chest.Id));
            bool repairing = await WaitFor(() => !InGame || p.IsBuilding && p.BuildSiteId == chest.Id, 10);
            bool works = await WaitFor(() => !InGame || !DefenseRules.Wrecked(_session.Buildings.Get(chest.Id)), 40);
            StopHeroBuild();
            p.StopUsing();
            if (!InGame) return;
            GD.Print($"[mp] buildings36: chest #{chest.Id} below 20 %: wrecked {wrecked}, storage refused {refused}, click repairs {repairing}, works again {works} ok={wrecked && refused && repairing && works}");

            // A diagonal Flechtzaun line and a 45° gate over it.
            var gateDef = BuildingDatabase.Get(DefenseRules.Gate);
            var wattleDef = BuildingDatabase.Get(DefenseRules.WattleFence);
            var menu = _hud.Build;
            int bx = (int)Math.Floor(p.WorldX) + 3, bz = (int)Math.Floor(p.WorldZ) + 3;
            (int X, int Z)? origin = null;
            menu.Select(DefenseRules.WattleFence);
            for (int r = 0; r <= 6 && origin == null; r++)
            for (int dz = -r; dz <= r && origin == null; dz++)
            for (int dx = -r; dx <= r && origin == null; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
                int x = bx + dx, z = bz + dz;
                bool free = true;
                for (int i = 0; i < 5 && free; i++) free = menu.CheckPlacement(wattleDef, x + i, z + i, 0) == null;
                for (int k = 0; k < 9 && free; k++) free = menu.CheckPlacement(wattleDef, x + 1 + k % 3, z + 1 + k / 3, 0) == null; // the gate's 3×3 square
                if (free) free = menu.CheckPlacement(gateDef, x + 1, z + 1, 4) == null; // 0.36: the gate's own slope limit (hilly ground near cliffs)
                if (free) origin = (x, z);
            }
            if (origin is not { } o)
            {
                menu.SetMode(UI.BuildMenu.Mode.None);
                GD.Print("[mp] buildings36: no free diagonal spot ok=False");
                return;
            }
            menu.BeginWallLine(o.X, o.Z);
            string sent = menu.EndWallLine(o.X + 4, o.Z + 4);
            bool line = await WaitFor(() => !InGame || Enumerable.Range(0, 5).All(i => _session.Buildings.All.Any(b => b.Def == DefenseRules.WattleFence && b.X == o.X + i && b.Z == o.Z + i)), 6);
            menu.Select(DefenseRules.Gate);
            int turns = 0;
            while (menu.BuildRotation != 4 && turns++ < 8) menu.Rotate();
            string problem = menu.PlaceAt(o.X + 1, o.Z + 1);
            menu.SetMode(UI.BuildMenu.Mode.None);
            Building gate = null;
            bool gated = await WaitFor(() => !InGame || (gate = _session.Buildings.All.FirstOrDefault(b => b.Def == DefenseRules.Gate && b.X == o.X + 1 && b.Z == o.Z + 1)) != null
                && Enumerable.Range(1, 3).All(i => !_session.Buildings.All.Any(b => b.Def == DefenseRules.WattleFence && b.X == o.X + i && b.Z == o.Z + i)), 8);
            if (!InGame) return;
            GD.Print($"[mp] buildings36: Flechtzaun line {sent ?? "sent"} built {line}, 45° gate {problem ?? "placed"} rotation {gate?.Rotation}, fence under it replaced {gated} ok={sent == null && line && problem == null && gated && gate?.Rotation == 4}");
            foreach (var b in _session.Buildings.All.Where(b => (b.Def == DefenseRules.WattleFence || b.Def == DefenseRules.Gate) && b.X >= o.X && b.X <= o.X + 4 && b.Z >= o.Z && b.Z <= o.Z + 4).ToList())
                _session.Actions.Send(new RemoveBuildingCommand(b.Id));
            _session.Actions.Send(new RemoveBuildingCommand(chest.Id));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] buildings36: failed {e.Message} ok=False");
        }
    }
}
