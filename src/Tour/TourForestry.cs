using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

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
    /// ("forestry_grown"). Prints "[auto] forestry: … ok=…".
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
            _authority.VillageDeposit(team, "item.wood", 100);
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
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            // Point the mouse at the spot: the build menu shows its preview there (and the overlay its circle).
            var cam = GetViewport().GetCamera3D();
            float gy = _world.Generator.Height(f.CenterX, f.CenterZ);
            if (cam != null) Input.WarpMouse(cam.UnprojectPosition(new Vector3((float)(f.CenterX - _world.OriginX), gy, (float)(f.CenterZ - _world.OriginZ))));
            await Frames(4);
            if (PowerView.Ghost == null) _world.Buildings.ShowGhost(def, c.X, c.Z, 0, true);
            await Frames(1);
            bool preview = overlay.PreviewShown && PowerView.Ghost?.Def == def.Id;
            await Shot(dir, "forestry_preview");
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
            GD.Print($"[auto] forestry: window shows circle and panel {selected}, move mode {moving}, area moved to ({acx:0.0}, {acz:0.0}) {moved}, far click clamped {clamped} ok={selected && moving && moved && clamped}");
            _hud.Storage.Close();
            _hud.Inventory.Close();

            // 3) Saplings in the store; carriers bring them, the forester plants them in the moved area. A storehouse
            // next to the forester is the drop-off the carriers take them from (the town centre is far away).
            var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
            if (FoodCell(lagerDef, f.CenterX - 6, f.CenterZ + 2, 12) is { } lc)
            {
                menu.Open();
                menu.Select(lagerDef.Id);
                await Frames(2);
                menu.PlaceAt(lc.X, lc.Z);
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
            GD.Print($"[auto] forestry: forester planted {planted.Count} saplings from the store (workers at the forester {_authority.WorkersAt(forester.Id)}) (store left {storeLeft - store0} of {deposited}; {_authority.FoodStatus(forester)}), spacing {spacing}, on free land {onLand}, "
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
                StartUsingToWork(forester); // 0.15: the window opens, "Mitarbeiten" there
                bool works = await WaitFor(() => p.IsHeroWorking && p.HeroWorkId == forester.Id, 10);
                bool busy = await WaitFor(() => p.HeroWorkBusy && p.HeroWorkSwings > 0, 5);
                bool plantedOne = await WaitFor(() => _authority.HeroPlanted > planted0, HeroWorkRules.CycleSeconds(FoodRules.Forester) + 6);
                await Wait(0.8);
                await Shot(dir, "forestry_hero_work");
                int added = AreaSaplings().Count(id => !area0.Contains(id)); // older saplings may grow up meanwhile: count new ones
                GD.Print($"[auto] forestry: hero works at the forester {works}, busy {busy}, activity '{p.WorkLabel}', planted {_authority.HeroPlanted - planted0}, new saplings in the work area {added} ok={works && busy && plantedOne && added >= 1}");
                p.WalkTo(p.WorldX + 6, p.WorldZ + 6);
                bool stopped = await WaitFor(() => !p.IsHeroWorking && _authority.HeroWorkOf(NetConst.HostNetId) == 0, 5);
                GD.Print($"[auto] forestry: walking away ends the hero's work at the forester {stopped} ok={stopped}");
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
            _authority.DebugForestAdvance(FoodRules.SaplingGrowSeconds);
            await WaitUntil(() => changes.Find((id, s) => ForestryRules.IsSapling(s)).Count == 0, 6);
            await Wait(1.0);
            var grown = changes.Find((id, s) => s.Plant?.Grown == true && s.Status == NodeStatus.Active).ToList();
            var node = grown.Count > 0 ? _world.Resources.Get(grown[0].Key) : null;
            bool real = node != null && Dist(node.X, node.Z, grown[0].Value.Plant.X, grown[0].Value.Plant.Z) < 1e-3 && _world.Resources.IsPresent(node.Id);
            _world.TeleportPlayer(acx, acz + FoodRules.ForestRange + 4);
            rig.ZoomTo(46f, 58f);
            rig.SnapToTarget();
            await Wait(1.5);
            await Shot(dir, "forestry_grown");
            GD.Print($"[auto] forestry: {grown.Count} planted trees grown, drawn {view.TreeCount}, saplings drawn {view.SaplingCount}, node at the planted spot {real} ok={grown.Count >= 5 && view.TreeCount >= grown.Count && view.SaplingCount == 0 && real}");

            // 7) 0.32 natural regrowth: the cleared stump spot of step 5 sprouts a wild sapling of its kind by itself
            // (normally 4-10 min after the stump went, with a chance; here at once with the debug command).
            string wildText = "no tree";
            bool wildOk = false;
            if (tree != null)
            {
                _world.TeleportPlayer(tree.X, tree.Z + 6);
                rig.ZoomTo(14f, 50f);
                rig.SnapToTarget();
                await Wait(0.5);
                int saplings0 = view.SaplingCount;
                _authority.Handle(NetConst.HostNetId, new DebugForestCommand(0, Sprout: true));
                await WaitUntil(() => changes.TryGet(tree.Id, out var ws) && ws.Plant is { Wild: true, Grown: false }, 3);
                bool wild = changes.TryGet(tree.Id, out var ws2) && ws2.Plant is { Wild: true, Grown: false };
                await Wait(0.8);
                await Shot(dir, "forestry_wild");
                changes.TryGet(tree.Id, out var wst);
                bool sameKind = wst?.Plant != null && wst.Plant.Conifer == (tree.Def?.Id == ResourceDatabase.ConiferTree) && Dist(wst.Plant.X, wst.Plant.Z, tree.X, tree.Z) < 1e-3;
                wildOk = wild && sameKind && view.SaplingCount > saplings0;
                wildText = $"spot {tree.Id}: wild sapling {wild}, same kind and spot {sameKind}, saplings drawn {saplings0} -> {view.SaplingCount}, sprouts so far {_authority.WildSprouts}";
            }
            GD.Print($"[auto] forestry: natural regrowth {wildText} ok={wildOk}");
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
    /// sapling as the hero (inventory right click), lets the saplings grow and a stump vanish (DebugForestCommand).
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
            var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !changes.TryGet(n.Id, out _), 60);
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
            // 0.32 natural regrowth: the cleared stump spot sprouts a wild sapling (at once with the debug command).
            bool wild = false;
            ResourceId? wildId = null;
            if (tree != null && stumpGone)
            {
                // In a long run an earlier step may have built over or planted next to this stump spot (then it rightly
                // stays free); any other cleared spot nearby that sprouts counts too, and its id is reported.
                var before = changes.All().Where(kv => kv.Value.Plant?.Wild == true).Select(kv => kv.Key).ToHashSet();
                _session.Actions.Send(new DebugForestCommand(0, Sprout: true));
                wild = await WaitFor(() =>
                {
                    if (!InGame) return true;
                    if (changes.TryGet(tree.Id, out var ws) && ws.Plant is { Wild: true, Grown: false }) { wildId = tree.Id; return true; }
                    foreach (var kv in changes.All())
                        if (kv.Value.Plant is { Wild: true, Grown: false } && !before.Contains(kv.Key)) { wildId = kv.Key; return true; }
                    return false;
                }, 8);
            }
            if (!InGame) return;
            ok = built && areaMoved && foresterPlanted && sent && heroPlanted && stumpGone && grown && wild;
            result = $"forester #{fid} built={built} area={areaMoved} planted={string.Join(";", byForester)} hero={hero} stump={tree?.Id}:{stumpGone} grown={grown} wild={wildId ?? tree?.Id}:{wild}";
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
