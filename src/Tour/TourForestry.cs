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

// Automated checks of forestry (0.13): saplings from the store, the forester planting anywhere in his
// (movable) work area, the hero planting from the inventory, work area circles, vanishing stumps.
public partial class Main
{
    /// <summary>
    /// Single-player tour step "forestry" (--shots, self-contained): build preview of a forester with its
    /// work area circle ("forestry_preview"), the forester's window with the area panel ("forestry_area"),
    /// moving the area ("forestry_move"), carriers bringing saplings from the store and the forester planting
    /// them in the moved area ("forestry_planted"), the hero planting from the inventory (right click), a
    /// stump vanishing after its 3–5 minutes (time jump) and the saplings growing into trees
    /// ("forestry_grown"); 0.34: a sapling lying in a bag takes root ("forestry_wild"), holding the left mouse button on
    /// it pulls it out ("forestry_pull_hover", "forestry_pull_hold", "forestry_pull"). Prints "[auto] forestry: … ok=…".
    /// </summary>
    async Task TourForestry(string dir)
    {
        var p = _world?.Player;
        if (p == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] forestry: setup ok=False (no player, village or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var changes = _session.Changes;
        var overlay = AreaOverlay.Current;
        var view = _world.Buildings.GetNodeOrNull<PlantedTreeView>("PlantedTrees");
        try
        {
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 40);

            // 1) Build preview with the work area circle.
            var def = BuildingDatabase.Get(FoodRules.Forester);
            var place = FindPlace(h => h > 3f && h < 14f, biome: "Wald", near: (p.WorldX, p.WorldZ)) ?? (p.WorldX, p.WorldZ);
            var cell = FoodCell(def, place.X, place.Z, 20);
            if (cell is not { } c || overlay == null || view == null)
            {
                GD.Print($"[auto] forestry: no spot for the forester ({cell}) or no overlay/view ok=False");
                return;
            }
            var f = Footprint.Of(def, c.X, c.Z, 0);
            _world.TeleportPlayer(f.CenterX, f.Z1 + 6);
            rig.RotateTo(0f);
            rig.ZoomTo(42f, 55f);
            rig.SnapToTarget();
            await Wait(1.0);
            await WaitUntil(() => _world.Terrain.IsSettled, 20); // 0.35: the forest spot may be far from the start; the pointer needs the ground
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            // Point at the spot: the build menu shows its preview there (and the overlay its circle).
            menu.PointerOverride = CellScreen(def, c.X, c.Z, 0); // 0.35: instead of warping the real mouse
            await Frames(4);
            if (PowerView.Ghost == null) _world.Buildings.ShowGhost(def, c.X, c.Z, 0, true);
            await Frames(1);
            bool preview = overlay.PreviewShown && PowerView.Ghost?.Def == def.Id;
            await Shot(dir, "forestry_preview");
            menu.PointerOverride = null;
            string problem = menu.PlaceAt(c.X, c.Z);
            await Frames(3);
            menu.Close();
            var forester = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == c.X && o.Z == c.Z);
            if (forester == null)
            {
                GD.Print($"[auto] forestry: preview circle {preview}, forester not placed ({problem}) ok=False");
                return;
            }
            if (forester.Construction != null) _authority.AddBuildWork(forester.Id, 1000);
            await Frames(2);
            GD.Print($"[auto] forestry: build preview shows the work area circle {preview} (radius {ForestryRules.WorkRadius(def)} m), forester #{forester.Id} placed ok={preview}");

            // 2) The forester's window: circle and area panel; move the area 12 m east.
            // 0.34: the window closes when the hero is out of reach (StationRange from the centre): stand next to the house
            // meanwhile (6 m from its edge was out of reach; it passed in the full tour only by timing).
            double heroX = p.WorldX, heroZ = p.WorldZ;
            _world.TeleportPlayer(f.CenterX, f.Z1 + 2);
            await Frames(2);
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            _hud.Storage.Open(forester.Id);
            await Frames(3);
            bool selected = overlay.SelectedShown && overlay.PanelShown && Math.Abs(overlay.SelectedRadius - FoodRules.ForestRange) < 1e-6;
            await Shot(dir, "forestry_area");
            overlay.BeginMove(forester.Id);
            await Frames(3);
            bool moving = overlay.Moving == forester.Id;
            await Shot(dir, "forestry_move");
            double tx = f.CenterX + 12, tz = f.CenterZ - 3;
            overlay.CommitMove(tx, tz);
            await WaitUntil(() => forester.Food?.AreaSet == true, 3);
            await Frames(2);
            var (acx, acz) = ForestryRules.AreaCentre(forester);
            bool moved = forester.Food?.AreaSet == true && Dist(acx, acz, tx, tz) < 0.05 && overlay.Moving == 0 && Dist(overlay.SelectedCentre.X, overlay.SelectedCentre.Z, acx, acz) < 0.05;
            // Too far away is clamped: the house stays on the edge.
            _session.Actions.Send(new SetWorkAreaCommand(forester.Id, f.CenterX + 80, f.CenterZ));
            await Frames(2);
            var (kx, kz) = ForestryRules.AreaCentre(forester);
            bool clamped = Math.Abs(Dist(kx, kz, f.CenterX, f.CenterZ) - FoodRules.ForestRange) < 0.05;
            _session.Actions.Send(new SetWorkAreaCommand(forester.Id, tx, tz));
            await Frames(2);
            _world.TeleportPlayer(heroX, heroZ);
            GD.Print($"[auto] forestry: window shows circle and panel {selected}, move mode {moving}, area moved to ({acx:0.0}, {acz:0.0}) {moved} (target ({tx:0.0}, {tz:0.0}), set {forester.Food?.AreaSet == true}, overlay moving {overlay.Moving}, circle at ({overlay.SelectedCentre.X:0.0}, {overlay.SelectedCentre.Z:0.0})), far click clamped {clamped} ok={selected && moving && moved && clamped}");
            _hud.Storage.Close();
            _hud.Inventory.Close();

            // 3) Saplings in the store; carriers bring them, the forester plants them in the moved area. A storehouse
            // next to the forester is the drop-off the carriers take them from (the town centre is far away).
            var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
            string lagerNote = "no room for a storehouse";
            if (FoodCell(lagerDef, f.CenterX - 6, f.CenterZ + 2, 36) is { } lc)
            {
                _world.TeleportPlayer(lc.X - 2, lc.Z - 2); // within reach of the spot
                await Frames(3);
                menu.Open();
                menu.Select(lagerDef.Id);
                await Frames(2);
                lagerNote = menu.PlaceAt(lc.X, lc.Z) ?? "storehouse placed";
                await Frames(3);
                menu.Close();
                var lager = _session.Buildings.All.FirstOrDefault(o => o.Def == lagerDef.Id && o.X == lc.X && o.Z == lc.Z);
                if (lager?.Construction != null) _authority.AddBuildWork(lager.Id, 1000);
            }
            // Foresters of earlier steps (the food step's) also ask the carriers for saplings (up to their inputs):
            // the store gets enough for them too, so that this forester still gets his 5.
            int others = _session.Buildings.All.Count(o => o.Def == def.Id && o.Id != forester.Id);
            int perOther = def.Inputs?.Sum(i => i.Amount) ?? 8;
            int extra = others * perOther;
            int store0 = _session.Village.Count(team, ForestryRules.SaplingBroadleaf) + _session.Village.Count(team, ForestryRules.SaplingConifer);
            int deposited = 5 + extra;
            _authority.VillageDeposit(team, ForestryRules.SaplingBroadleaf, 3 + extra / 2);
            _authority.VillageDeposit(team, ForestryRules.SaplingConifer, 2 + extra - extra / 2);
            // Plants that were there before (an earlier forester's area may overlap) do not count.
            var plantsBefore = changes.Find((id, s0) => s0.Plant != null).Select(kv => kv.Key).ToHashSet();
            _authority.SpawnWorker(team, f.CenterX, f.Z0 - 1.5);
            for (int i = 0; i < 3; i++) _authority.SpawnWorker(team, f.CenterX - 2 + i * 1.5, f.Z1 + 1.5);
            _authority.SetJobPriorities(team, new Dictionary<string, int>
            {
                ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = JobRules.MaxPriority,
            });
            List<(ResourceId Id, TreePlant P)> InArea() => changes.Find((id, s) => s.Plant != null && !plantsBefore.Contains(id) && Dist(s.Plant.X, s.Plant.Z, acx, acz) <= FoodRules.ForestRange + 0.5)
                .Select(kv => (kv.Key, kv.Value.Plant)).ToList();
            _world.TeleportPlayer(acx, acz + FoodRules.ForestRange + 4);
            rig.RotateTo(0f);
            rig.ZoomTo(46f, 58f);
            rig.SnapToTarget();
            int sounds0 = view.PlantSounds;
            await WaitUntil(() => InArea().Count >= 4, 150);
            var planted = InArea();
            bool spacing = planted.All(a => planted.All(b => a.Id == b.Id || Dist(a.P.X, a.P.Z, b.P.X, b.P.Z) >= ForestryRules.TreeSpacing - 1e-6));
            bool onLand = planted.All(a => _world.Generator.Height(a.P.X, a.P.Z) > 0.2f && !_session.Buildings.All.Any(o => o.GetFootprint().DistanceTo(a.P.X, a.P.Z) < ForestryRules.BuildingSpacing));
            int storeLeft = _session.Village.Count(team, ForestryRules.SaplingBroadleaf) + _session.Village.Count(team, ForestryRules.SaplingConifer);
            _hud.Storage.Open(forester.Id);
            _authority.DebugForestAdvance(FoodRules.SaplingGrowSeconds * 0.6);
            await Wait(2.5);
            await Shot(dir, "forestry_planted");
            _hud.Storage.Close();
            GD.Print($"[auto] forestry: forester planted {planted.Count} saplings from the store ({lagerNote}; workers at the forester {_authority.WorkersAt(forester.Id)}) (store left {storeLeft - store0} of {deposited}; {_authority.FoodStatus(forester)}), spacing {spacing}, on free land {onLand}, "
                     + $"drawn {view.SaplingCount}, plant sounds {view.PlantSounds - sounds0} ok={planted.Count >= 4 && spacing && onLand && storeLeft - store0 < deposited && view.SaplingCount >= planted.Count && view.PlantSounds > sounds0}");

            // 3b) 0.13: the hero works at the forester himself: one sapling per cycle (the forester's store
            // first, then the stockpile) on a free spot of the work area.
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            {
                int planted0 = _authority.HeroPlanted;
                var (hcx, hcz) = ForestryRules.AreaCentre(forester);
                HashSet<ResourceId> AreaSaplings() => changes.Find((id, s) => ForestryRules.IsSapling(s) && Dist(s.Plant.X, s.Plant.Z, hcx, hcz) <= FoodRules.ForestRange + 0.5)
                    .Select(kv => kv.Key).ToHashSet();
                var area0 = AreaSaplings();
                _authority.VillageDeposit(team, ForestryRules.SaplingBroadleaf, 2);
                var ff = forester.GetFootprint();
                _world.TeleportPlayer(ff.CenterX + 0.5, ff.Z1 + 2.0);
                rig.ZoomTo(16f, 45f);
                rig.SnapToTarget();
                await Wait(0.4);
                StartUsingToWork(forester); // 0.34: the window opens without "Mitarbeiten" (the hero works only on the field)
                await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == forester.Id, 10);
                await Wait(0.8);
                bool refused = !p.IsHeroWorking && _authority.HeroWorkOf(NetConst.HostNetId) == 0 && _authority.HeroPlanted == planted0;
                bool noButton = _hud.Storage.IsOpen && !_hud.Storage.Workplace.WorkButtonShown;
                if (_hud.Storage.IsOpen) _hud.Storage.Close();
                GD.Print($"[auto] forestry: hero work at the forester refused {refused}, window without Mitarbeiten {noButton}, new saplings {AreaSaplings().Count(id => !area0.Contains(id))} ok={refused && noButton}");
            }

            // 4) The hero plants from the inventory (right click on the slot).
            var inv = _session.Inventory;
            var spot = FindPlace(h => h > 2f && h < 20f, near: (acx + 30, acz + 30)) ?? (acx + 30, acz + 30);
            _world.TeleportPlayer(spot.X, spot.Z);
            await Wait(0.5);
            _session.Actions.Send(new DebugForestCommand(0, ForestryRules.SaplingConifer, 2));
            await WaitUntil(() => inv.Count(ForestryRules.SaplingConifer) >= 2, 3);
            int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == ForestryRules.SaplingConifer);
            int before = changes.Find((id, s) => ForestryRules.IsSapling(s)).Count;
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(inv);
            bool sent = _hud.Inventory.ConsumeSlot(slot);
            await WaitUntil(() => changes.Find((id, s) => ForestryRules.IsSapling(s)).Count > before, 3);
            var mine = changes.Find((id, s) => ForestryRules.IsSapling(s) && Dist(s.Plant.X, s.Plant.Z, p.WorldX, p.WorldZ) <= ForestryRules.PlayerPlantRange + 0.5).ToList();
            _hud.Inventory.Close();
            rig.ZoomTo(14f, 45f);
            rig.SnapToTarget();
            await Wait(1.0);
            await Shot(dir, "forestry_hero");
            GD.Print($"[auto] forestry: hero planted from the inventory (sent {sent}) {mine.Count} sapling(s) next to him, saplings left {inv.Count(ForestryRules.SaplingConifer)} ok={sent && mine.Count == 1 && inv.Count(ForestryRules.SaplingConifer) == 1}");

            // 5) A felled tree's stump vanishes after its 3–5 minutes (time jump); the spot becomes free ground.
            // A tree standing alone: natural trees may grow closer than the planting spacing, and a neighbour's
            // trunk (or a rock, a sapling) would keep the cleared spot blocked for its own reasons.
            var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !changes.TryGet(n.Id, out _)
                && _world.Resources.Near(n.X, n.Z, ForestryRules.TreeSpacing + 0.3).All(o => o.Id == n.Id)
                && !changes.Find((id, s2) => s2.Plant != null && Dist(s2.Plant.X, s2.Plant.Z, n.X, n.Z) < ForestryRules.TreeSpacing + 0.3).Any(), 120);
            bool stumpOk = false;
            string stumpText = "no tree";
            if (tree != null)
            {
                changes.Harvest(tree.Id, tree.MaxUnits, 0f, tree.MaxUnits + 5);
                _world.TeleportPlayer(tree.X, tree.Z + 6);
                rig.SnapToTarget();
                await Wait(1.0);
                bool stump = changes.TryGet(tree.Id, out var st0) && ForestryRules.ShowsStump(st0);
                int stumpSounds = view.StumpSounds;
                _authority.DebugForestAdvance(ForestryRules.StumpSeconds(changes.Seed, tree.Id) + 0.5);
                await WaitUntil(() => changes.TryGet(tree.Id, out var s1) && s1.Cleared, 5);
                bool cleared = changes.TryGet(tree.Id, out var st1) && st1.Cleared && !ForestryRules.ShowsStump(st1);
                bool free = _authority.PlantSpotOk(tree.Id, tree.X, tree.Z, null);
                await Frames(2);
                stumpOk = stump && cleared && free && view.StumpSounds > stumpSounds;
                stumpText = $"tree {tree.Id}: stump after felling {stump}, cleared after {ForestryRules.StumpSeconds(changes.Seed, tree.Id):0} s {cleared}, free to plant {free}, sound {view.StumpSounds - stumpSounds}";
            }
            GD.Print($"[auto] forestry: {stumpText} ok={stumpOk}");

            // 6) Everything grows into trees (time jump); a planted tree is a real node (can be felled).
            // 0.34: only the saplings growing now must grow up; new ones may appear meanwhile (the forester plants on from his
            // stock, bags with saplings from the earlier steps' felling take root after the same time jump).
            var growing = changes.Find((id, s) => ForestryRules.IsSapling(s)).Select(kv => kv.Key).ToList();
            double slowest = growing.Select(id => changes.TryGet(id, out var gs) && gs.Plant != null ? gs.Plant.Growth : 1).Append(1).Min(); // the ground there
            _authority.DebugForestAdvance(FoodRules.SaplingGrowSeconds / slowest);
            await WaitUntil(() => growing.All(id => !(changes.TryGet(id, out var gs) && ForestryRules.IsSapling(gs))), 6);
            await Wait(1.0);
            var grown = changes.Find((id, s) => s.Plant?.Grown == true && s.Status == NodeStatus.Active).ToList();
            var node = grown.Count > 0 ? _world.Resources.Get(grown[0].Key) : null;
            bool real = node != null && Dist(node.X, node.Z, grown[0].Value.Plant.X, grown[0].Value.Plant.Z) < 1e-3 && _world.Resources.IsPresent(node.Id);
            _world.TeleportPlayer(acx, acz + FoodRules.ForestRange + 4);
            rig.ZoomTo(46f, 58f);
            rig.SnapToTarget();
            await Wait(1.5);
            await Shot(dir, "forestry_grown");
            // r42a: a sapling waits while somebody (a worker, an animal, the hero) or a building stands on its spot
            // (TickForestry: "later"); such a one may still be a sapling, any other must have grown.
            var stuck = growing.Where(id => changes.TryGet(id, out var gs) && ForestryRules.IsSapling(gs)).ToList();
            var stuckFree = stuck.Where(id => changes.TryGet(id, out var gs) && !_authority.TreeSpotBlocked(gs.Plant.X, gs.Plant.Z, 0.35)).ToList();
            foreach (var id in stuck)
                if (changes.TryGet(id, out var gs))
                    GD.Print(Inv($"[auto] forestry:   not grown {id} at ({gs.Plant.X:0.0}, {gs.Plant.Z:0.0}) growth {gs.Plant.Growth:0.00} share {ForestryRules.SaplingShare(gs.Plant, changes.Now):0.00} blocked {_authority.TreeSpotBlocked(gs.Plant.X, gs.Plant.Z, 0.35)} buildings near [{string.Join(" ", _authority.Buildings.All.Where(b => b.GetFootprint().DistanceTo(gs.Plant.X, gs.Plant.Z) < 2).Select(b => b.Def))}] units near [{string.Join(" ", _session.Units.All.Where(u => Dist(u.X, u.Z, gs.Plant.X, gs.Plant.Z) < 1.5).Select(u => $"{u.Kind}#{u.Id}"))}] hero {Dist(p.WorldX, p.WorldZ, gs.Plant.X, gs.Plant.Z):0.0} m"));
            GD.Print($"[auto] forestry: {grown.Count} planted trees grown, drawn {view.TreeCount}, saplings drawn {view.SaplingCount} (new since the jump {changes.Find((id, s) => ForestryRules.IsSapling(s)).Count}), not grown {stuck.Count} (free spot {string.Join(" ", stuckFree)}), node at the planted spot {real} ok={grown.Count >= 5 && view.TreeCount >= grown.Count && stuckFree.Count == 0 && view.SaplingCount <= changes.Find((id, s) => ForestryRules.IsSapling(s)).Count && real}");

            // 7) 0.34 regrowth from a fallen sapling: the cleared stump spot of step 5 stays free by itself; a sapling lying
            // in a bag there takes root (normally after 5-10 min, here at once with the debug command).
            string wildText = "no tree";
            bool wildOk = false;
            ResourceId? wildCell = null;
            if (tree != null)
            {
                _world.TeleportPlayer(tree.X, tree.Z + 6);
                rig.ZoomTo(14f, 50f);
                rig.SnapToTarget();
                await Wait(0.5);
                _authority.Handle(NetConst.HostNetId, new DebugForestCommand(0, Sprout: true));
                await Wait(0.3);
                bool staysFree = changes.TryGet(tree.Id, out var free0) && free0.Plant == null && free0.Cleared;
                int saplings0 = view.SaplingCount;
                string item = ForestryRules.SaplingItem(tree.Def?.Id == ResourceDatabase.ConiferTree);
                var bag = _authority.Piles.Drop(tree.X, tree.Z, new[] { new ItemStack("item.sticks", 2), new ItemStack(item, 1) });
                if (bag != null) _authority.Sink?.Broadcast(new PileUpsertEvent(bag.Clone(), 0));
                await Wait(2.5); // the 2 s scan rolls the bag's time
                double due = _authority.Piles.Get(bag?.Id ?? 0)?.SproutAt ?? 0;
                bool timeOk = due - changes.Now >= ForestryRules.PileSproutMinSeconds - 5 && due - changes.Now <= ForestryRules.PileSproutMaxSeconds;
                _authority.Handle(NetConst.HostNetId, new DebugForestCommand(0, Sprout: true));
                var bagCell = ForestryRules.CellOf(tree.X, tree.Z);
                await WaitUntil(() => changes.TryGet(bagCell, out var ws) && ws.Plant is { Wild: true, Grown: false }, 3);
                bool wild = changes.TryGet(bagCell, out var ws2) && ws2.Plant is { Wild: true, Grown: false };
                bool bagLeft = _authority.Piles.Get(bag?.Id ?? 0) is { } left && left.Items.All(e => !ForestryRules.IsSapling(e.Item));
                await Wait(0.8);
                await Shot(dir, "forestry_wild");
                bool sameKind = ws2?.Plant != null && ws2.Plant.Conifer == ForestryRules.ConiferOf(item) && Dist(ws2.Plant.X, ws2.Plant.Z, tree.X, tree.Z) < 1e-2;
                wildOk = staysFree && timeOk && wild && sameKind && bagLeft && view.SaplingCount > saplings0;
                if (wild) wildCell = bagCell;
                wildText = $"spot {tree.Id}: stays free by itself {staysFree}, bag time {due - changes.Now:0} s {timeOk}, took root {wild}, same kind and spot {sameKind}, sticks stay in the bag {bagLeft}, saplings drawn {saplings0} -> {view.SaplingCount}";
            }
            GD.Print($"[auto] forestry: regrowth from a lying sapling {wildText} ok={wildOk}");

            // 8) 0.34 pulling: a left click on the sapling only shows its card; a right click makes the hero
            // walk there, bend down and pull it out into the inventory; the spot is free ground again.
            string pullText = "no sapling";
            bool pullOk = false;
            if (wildCell is { } wc && changes.TryGet(wc, out var wst) && wst.Plant != null)
            {
                double sx = wst.Plant.X, sz = wst.Plant.Z;
                string item = ForestryRules.SaplingItem(wst.Plant.Conifer);
                _world.TeleportPlayer(sx + 3.5, sz + 3.5);
                rig.RotateTo(0.3f);
                rig.ZoomTo(11f, 48f);
                rig.SnapToTarget();
                await Wait(0.8);
                _hud.Inventory.Close();
                foreach (var pile in _session.Piles.Near(sx, sz, 3).ToList()) _session.Piles.Remove(pile.Id); // a bundle on top would take the click
                float g = Mathf.Max(p.GroundAt(sx, sz), 0f);
                Vector2 Screen() => rig.Camera.UnprojectPosition(new Vector3((float)(sx - _world.OriginX), g + 0.25f, (float)(sz - _world.OriginZ)));
                var at = Screen();
                p.AimOverride = at;
                await Wait(0.3);
                // A tree may stand before it: look from another side.
                for (int side = 1; side < 8 && p.HoverSapling != wc; side++)
                {
                    rig.RotateTo(0.3f + side * Mathf.Pi / 4);
                    rig.SnapToTarget();
                    await Wait(0.6);
                    p.AimOverride = at = Screen();
                    await Wait(0.3);
                }
                bool hover = p.HoverSapling == wc;
                string hoverText = $"{p.HoverTitle} – {p.HoverDetail}";
                await Shot(dir, "forestry_pull_hover");
                p.AimOverride = null;
                int pulled0 = _authority.SaplingsPulled, have0 = _session.Inventory.Count(item);
                Click(at);
                await Wait(0.5);
                bool leftLooks = p.PullTarget == null && !p.HasTarget && p.InspectKey == $"sapling:{wc}" && _authority.SaplingsPulled == pulled0;
                string card = _world.Units.Card.Text.Replace("\n", " | ");
                Click(Screen(), MouseButton.Right);
                await Frames(2);
                bool started = p.PullTarget == wc;
                await WaitUntil(() => p.IsWorking && p.PullTarget != null, 6);
                await Wait(0.35);
                rig.SnapToTarget();
                await Shot(dir, "forestry_pull");
                await WaitUntil(() => _authority.SaplingsPulled > pulled0 && _session.Inventory.Count(item) > have0, 6);
                bool gone = changes.TryGet(wc, out var after) && after.Plant == null && after.Cleared;
                bool got = _session.Inventory.Count(item) == have0 + 1;
                bool near = Dist(p.WorldX, p.WorldZ, sx, sz) <= ForestryRules.PullReach + 0.3;
                await Frames(3);
                pullOk = hover && leftLooks && card.Length > 0 && started && gone && got && near && _authority.PlantSpotOk(wc, sx, sz, null) && view.SaplingCount >= 0;
                pullText = $"hover {hover} '{hoverText}', left click: card '{card}', no pull {leftLooks}; right click: walk+pull started {started}, sapling gone {gone}, +1 {ItemDatabase.NameOf(item)} {got}, hero next to it {near}";
            }
            GD.Print($"[auto] forestry: pulling a sapling {pullText} ok={pullOk}");
        }
        finally
        {
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            menu.Close();
            overlay?.CancelMove();
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>Logs planted trees and cleared stumps (tools/mp_test.ps1): "[mp] forest= / forest~ T:x,z sapling|tree|stump|cleared", work areas "[mp] forest-area #id x= z=".</summary>
    void MpWatchForestry()
    {
        var seenArea = new Dictionary<long, string>();
        void Log(ResourceId id, string what)
        {
            if (id.Kind != ResourceKind.Tree || !_session.Changes.TryGet(id, out var s)) return;
            string kind = s.Plant != null && !s.Plant.Grown ? "sapling" : s.Cleared ? "cleared" : s.Plant != null ? (s.Status == NodeStatus.Depleted ? "stump" : "tree") : null;
            if (kind == null) return;
            string at = s.Plant != null ? Inv($" at ({s.Plant.X:0.00}, {s.Plant.Z:0.00}) {(s.Plant.Conifer ? "conifer" : "broadleaf")}{(s.Plant.Wild ? " wild" : "")}") : "";
            GD.Print($"[mp] forest{what} {id} {kind}{at}");
        }
        foreach (var (id, _) in _session.Changes.Find((id, s) => s.Plant != null || s.Cleared)) Log(id, "=");
        _session.Changes.Changed += id => Log(id, "~");
        void Area(Building b)
        {
            if (b.Food?.AreaSet != true) return;
            string text = Inv($"x={b.Food.AreaX:0.00} z={b.Food.AreaZ:0.00}");
            if (seenArea.TryGetValue(b.Id, out var last) && last == text) return;
            seenArea[b.Id] = text;
            GD.Print($"[mp] forest-area #{b.Id} {b.Def} {text}");
        }
        foreach (var b in _session.Buildings.All) Area(b);
        _session.Buildings.Added += Area;
        _session.Buildings.Changed += Area;
    }

    /// <summary>
    /// Multiplayer test step "forestry" (roles "a" and "walk"): places a forester (cost and 2 conifer saplings
    /// granted to the stockpile), builds it as the hero, moves its work area (SetWorkAreaCommand), raises
    /// "Nahrung" and "Transport" so carriers bring the saplings and the forester plants them, plants one
    /// sapling as the hero (inventory right click), lets the saplings grow and a stump vanish (DebugForestCommand);
    /// 0.34: drops a sapling on the cleared stump spot, lets it take root (DebugForestCommand.Sprout) and pulls it out.
    /// Prints "[mp] forestry: … ok=…" with the ids the observer must see.
    /// </summary>
    async Task MpForestry()
    {
        var p = _world.Player;
        var store = _session.Village;
        var changes = _session.Changes;
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(FoodRules.Forester);
        string result = "no forester";
        bool ok = false;
        try
        {
            foreach (var cost in def.Cost)
                if (store.Count(team, cost.Item) < cost.Amount) _session.Actions.Send(new DebugGrantCommand(cost.Item, cost.Amount - store.Count(team, cost.Item)));
            await WaitFor(() => !InGame || def.Cost.All(cost => store.Count(team, cost.Item) >= cost.Amount), 5);
            var menu = _hud.Build;
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            (int X, int Z)? spot = null;
            foreach (var (dx, dz) in new[] { (4, -6), (-8, 4), (5, 5), (-8, -8), (8, 0) })
            {
                spot = FreeCell(def, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (spot != null) break;
            }
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var forester = Found();
            if (forester == null)
            {
                result = $"forester not placed: {problem}";
                return;
            }
            long fid = forester.Id;
            Building F() => _session.Buildings.Get(fid);
            // A construction site in the test rules: idle workers build it ("Bauen").
            if (_session.Units.All.Count(u => u.Team == team && u.Kind == UnitRules.Worker && u.Order == UnitOrder.Idle) < 2)
                _session.Actions.Send(new DebugSpawnWorkersCommand(2, p.WorldX + 1.5, p.WorldZ + 1.5));
            if (F()?.Construction != null) _session.Actions.Send(new JobPriorityCommand("build", JobRules.MaxPriority));
            bool built = await WaitFor(() => !InGame || F()?.Construction == null, 90);
            _session.Actions.Send(new JobPriorityCommand("build", 0));
            if (!InGame || F() == null) return;
            var ff = F().GetFootprint();

            // Move the work area 10 m away (the house stays inside).
            double ax = ff.CenterX + 10, az = ff.CenterZ;
            _session.Actions.Send(new SetWorkAreaCommand(fid, ax, az));
            bool areaMoved = await WaitFor(() => !InGame || (F()?.Food?.AreaSet == true && Math.Abs(F().Food.AreaX - ax) < 0.05), 5);

            // Saplings from the store: carriers bring them, the forester plants them.
            _session.Actions.Send(new DebugGrantCommand(ForestryRules.SaplingConifer, 2));
            _session.Actions.Send(new JobPriorityCommand("food", JobRules.MaxPriority));
            _session.Actions.Send(new JobPriorityCommand("transport", JobRules.MaxPriority));
            List<ResourceId> Planted() => changes.Find((id, s) => s.Plant != null && Dist(s.Plant.X, s.Plant.Z, ax, az) <= FoodRules.ForestRange + 0.5).Select(kv => kv.Key).ToList();
            bool foresterPlanted = await WaitFor(() => !InGame || Planted().Count >= 2, 120);
            var byForester = Planted();
            _session.Actions.Send(new JobPriorityCommand("food", 0));
            _session.Actions.Send(new JobPriorityCommand("transport", 0));
            if (!InGame) return;

            // The hero plants one from the inventory (right click on the slot).
            _session.Actions.Send(new DebugForestCommand(0, ForestryRules.SaplingBroadleaf, 1));
            var inv = _session.Inventory;
            bool gotSapling = await WaitFor(() => !InGame || inv.Count(ForestryRules.SaplingBroadleaf) >= 1, 10);
            int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == ForestryRules.SaplingBroadleaf);
            var known = new HashSet<ResourceId>(changes.Find((id, s) => s.Plant != null).Select(kv => kv.Key));
            var notices = new List<string>();
            void OnNotice(GameEvent e)
            {
                if (e is NoticeEvent n) notices.Add(n.Text);
            }
            _session.Actions.EventReceived += OnNotice;
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(inv);
            await Frames(2);
            bool sent = _hud.Inventory.ConsumeSlot(slot);
            ResourceId? Hero() => changes.Find((id, s) => s.Plant != null && !known.Contains(id) && !byForester.Contains(id)).Select(kv => (ResourceId?)kv.Key).FirstOrDefault();
            bool heroPlanted = await WaitFor(() => !InGame || Hero() != null, 8);
            // Refused (no free spot right here, e.g. in a thick forest or among the buildings of earlier steps): walk
            // a few metres aside (a teleport would be corrected by the server) and try again.
            foreach (var (dx, dz) in new[] { (7.0, 4.0), (-8.0, 5.0), (5.0, -8.0), (-7.0, -7.0), (12.0, 0.0) })
            {
                if (heroPlanted || !InGame) break;
                GD.Print($"[mp] forestry: hero plant retry (got {gotSapling}, slot {slot}, sent {sent}, notices {string.Join(" | ", notices)}) at x={p.WorldX:0.0} z={p.WorldZ:0.0}");
                notices.Clear();
                double wx = p.WorldX + dx, wz = p.WorldZ + dz;
                p.WalkTo(wx, wz);
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, wx, wz) < 1.0 || !p.HasTarget, 8);
                await Wait(0.5); // the new position reaches the server
                slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == ForestryRules.SaplingBroadleaf);
                if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(inv);
                sent = _hud.Inventory.ConsumeSlot(slot);
                heroPlanted = await WaitFor(() => !InGame || Hero() != null, 6);
            }
            _session.Actions.EventReceived -= OnNotice;
            var hero = Hero();
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close();

            // A stump vanishes: fell a tree (the server's rules), then age the stumps.
            // 0.34: a tree standing alone - its cleared spot must be able to hold the sapling dropped there later (natural
            // trees grow closer than the planting spacing; in a thick forest no felled spot is free for a new sapling).
            var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !changes.TryGet(n.Id, out _)
                && _world.Resources.Near(n.X, n.Z, ForestryRules.TreeSpacing + 0.3).All(o => o.Id == n.Id)
                && !changes.Find((id, s2) => s2.Plant != null && Dist(s2.Plant.X, s2.Plant.Z, n.X, n.Z) < ForestryRules.TreeSpacing + 0.3).Any(), 60)
                ?? FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !changes.TryGet(n.Id, out _), 60);
            bool stumpGone = false;
            if (tree != null)
            {
                p.StartGathering(tree);
                await WaitFor(() => !InGame || !p.IsGathering || changes.IsDepleted(tree.Id), 40);
                if (p.IsGathering) p.StopGathering();
                if (changes.IsDepleted(tree.Id))
                {
                    _session.Actions.Send(new DebugForestCommand(ForestryRules.StumpMaxSeconds + 1));
                    stumpGone = await WaitFor(() => !InGame || (changes.TryGet(tree.Id, out var st) && st.Cleared), 8);
                }
            }
            // Grow everything. 0.33: step away first - a sapling does not grow while somebody stands on it, and after
            // felling the stump the hero stands right next to the one he planted.
            p.WalkTo(p.WorldX + 6, p.WorldZ + 6);
            await Wait(2);
            _session.Actions.Send(new DebugForestCommand(FoodRules.SaplingGrowSeconds + 1));
            bool grown = await WaitFor(() => !InGame || byForester.Concat(hero is { } h ? new[] { h } : Array.Empty<ResourceId>())
                .All(id => changes.TryGet(id, out var st) && st.Plant?.Grown == true), 16);
            if (!InGame) return;
            // 0.34 regrowth from a lying sapling: the hero drops a sapling on the cleared stump spot; it takes root there (at
            // once with the debug command; normally after 5-10 min). Then the hero pulls it out again (hold on the sapling).
            bool wild = false, pulled = false;
            ResourceId? wildId = null;
            if (tree != null && stumpGone)
            {
                var before = changes.All().Where(kv => kv.Value.Plant?.Wild == true).Select(kv => kv.Key).ToHashSet();
                _session.Actions.Send(new DebugForestCommand(0, ForestryRules.SaplingBroadleaf, 1));
                await WaitFor(() => !InGame || inv.Count(ForestryRules.SaplingBroadleaf) >= 1, 6);
                p.WalkTo(tree.X + 1.5, tree.Z + 1.5);
                await WaitFor(() => !InGame || !p.HasTarget, 8);
                await Wait(0.5); // the position reaches the server
                int dropSlot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == ForestryRules.SaplingBroadleaf);
                _session.Actions.Send(new DropSlotCommand(dropSlot, tree.X, tree.Z));
                await WaitFor(() => !InGame || _session.Piles.Near(tree.X, tree.Z, 2.5).Any(pl => pl.Items.Any(e => e.Item == ForestryRules.SaplingBroadleaf)), 6);
                _session.Actions.Send(new DebugForestCommand(0, Sprout: true));
                wild = await WaitFor(() =>
                {
                    if (!InGame) return true;
                    foreach (var kv in changes.All())
                        if (kv.Value.Plant is { Wild: true, Grown: false } && !before.Contains(kv.Key) && Dist(kv.Value.Plant.X, kv.Value.Plant.Z, tree.X, tree.Z) < 3) { wildId = kv.Key; return true; }
                    return false;
                }, 20) && wildId != null; // 0.34: 20 s (8 s were too short under the load of parallel test shards)
                if (wildId is { } wid && InGame)
                {
                    int have = inv.Count(ForestryRules.SaplingBroadleaf);
                    bool started = p.StartPullSapling(wid);
                    pulled = started && await WaitFor(() => !InGame || (changes.TryGet(wid, out var ps) && ps.Plant == null && ps.Cleared && inv.Count(ForestryRules.SaplingBroadleaf) > have), 12);
                    GD.Print($"[mp] forestry: pull {wid} started={started} sent={p.PullsSent} pulled={pulled}");
                }
            }
            if (!InGame) return;
            ok = built && areaMoved && foresterPlanted && sent && heroPlanted && stumpGone && grown && wild && pulled;
            result = $"forester #{fid} built={built} area={areaMoved} planted={string.Join(";", byForester)} hero={hero} stump={tree?.Id}:{stumpGone} grown={grown} wild={wildId ?? tree?.Id}:{wild} pulled={pulled}";
        }
        finally
        {
            if (InGame)
            {
                GD.Print($"[mp] forestry: {result} ok={ok}");
                await Wait(1.0);
                if (InGame) GD.Print($"[mp] village-final {VillageText(_session.Village)}");
            }
        }
    }
}
