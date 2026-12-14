using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using static System.FormattableString;

namespace Gnomeworks;

// 0.36 worker AI (agent F): single-player tour step "workerai36" and multiplayer step (group "workerai36",
// tools/mp_test.ps1). Rules in src/Game/WaitReasons.cs, authority in src/Net/GameAuthority.WaitReasons.cs,
// WorkerSafety.cs, WoodcutterAreas.cs; the hero's auto-build in src/Main/MainHeroAutoBuild.cs.
public partial class Main
{
    /// <summary>
    /// Tour step "workerai36" (list workers,village before it). On open ground of one level: a Holzfällerhütte (only its
    /// area for automatic woodcutters, "workerai36_hut"); a forester without saplings whose worker says "Wartet auf
    /// Setzlinge" in the unit panel ("workerai36_status"); a woodcutter that fells a tree and carries its bag to a
    /// storehouse before the next tree; a worker bitten by a wolf runs to a shelter and comes back after the quiet time;
    /// the idle hero starts building a site next to him by himself. Prints "[auto] workerai36: … ok=…".
    /// </summary>
    async Task TourWorkerAi36(string dir)
    {
        var p = _world?.Player;
        if (p == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] workerai36: setup ok=False (no player, village or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const int me = NetConst.HostNetId;
        var menu = _hud.Build;
        var placed = new List<Building>();
        var spawned = new List<long>();
        double quiet0 = _authority.DangerQuietSeconds;
        bool autoBuild0 = GameSettings.Current.HeroAutoBuild;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        if (menu.IsOpen) menu.Close();
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        _authority.ClearEnemies();
        var deposit0 = _authority.DepositOverride;
        _authority.DepositOverride = null; // the workers step leaves its own deposit hook set: with it no felling bag is carried
        try
        {
            _authority.VillageDeposit(team, "item.wood", 300);
            _authority.VillageDeposit(team, "item.stone", 150);
            async Task<Building> Place(string defId, int x, int z)
            {
                var def = BuildingDatabase.Get(defId);
                var f = Footprint.Of(def, x, z, 0);
                _world.TeleportPlayer(f.X1 + 1.5, f.Z0 - 2.0);
                await Frames(2);
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                menu.PlaceAt(x, z);
                await Frames(3);
                menu.Close();
                var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == x && o.Z == z);
                if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                if (b != null) placed.Add(b);
                await WaitFor(() => b == null || _session.Buildings.Get(b.Id)?.Construction == null, 3);
                CancelAutoBuild();
                StopHeroBuild();
                return b;
            }
            var storeDef = BuildingDatabase.Get(VillageRules.Storehouse);
            // Near the hero (the world around a far one-level spot is not loaded yet); the build checks keep it on one level.
            var open = OpenGround(storeDef, p.WorldX + 20, p.WorldZ - 10, 9, 200, noUnits: true)
                       ?? OpenGround(storeDef, p.WorldX + 20, p.WorldZ - 10, 6, 240);
            if (open is not { } o)
            {
                GD.Print($"[auto] workerai36: no open ground near {p.WorldX:0},{p.WorldZ:0} ok=False");
                return;
            }
            int ox = (int)Math.Floor(o.X), oz = (int)Math.Floor(o.Z);
            float h0 = p.GroundAt(ox, oz);

            // 1) Holzfällerhütte: automatic woodcutters fell only in its area (the area is shown around it).
            var hut = await Place(ForestryRules.WoodcutterHut, ox - 6, oz - 6);
            bool hutOk = hut != null && _authority.HasWoodcutterHut(team);
            var (hcx, hcz) = hut != null ? ForestryRules.AreaCentre(hut) : (ox, oz);
            bool inside = _authority.TreeAllowed(team, hcx + 5, hcz, auto: true), outside = _authority.TreeAllowed(team, hcx + ForestryRules.WoodcutterRange + 30, hcz, auto: true);
            bool ordered = _authority.TreeAllowed(team, hcx + ForestryRules.WoodcutterRange + 30, hcz, auto: false);
            if (hut != null)
            {
                var hf = hut.GetFootprint();
                _world.TeleportPlayer(hf.X1 + 2.0, hf.Z0 - 2.5);
                _world.Rig.RotateTo(Mathf.Pi + 0.5f);
                _world.Rig.ZoomTo(16f, 40f);
                _world.Rig.SnapToTarget();
                _hud.Storage.Open(hut.Id);
                await Wait(0.6);
                await Shot(dir, "workerai36_hut");
                _hud.Storage.Close();
            }
            GD.Print($"[auto] workerai36: Holzfällerhütte #{hut?.Id} placed {hutOk}, area {ForestryRules.WoodcutterRange:0} m: tree inside allowed {inside}, outside for automatic woodcutters {outside}, for an order {ordered} ok={hutOk && inside && !outside && ordered}");
            if (hut != null)
            {
                menu.RemoveBuilding(hut); // the rest of the tour fells anywhere again
                placed.Remove(hut);
                await Frames(3);
            }

            // 2) Forester without saplings: "Wartet auf Setzlinge" in the unit panel (with the explanation as tooltip).
            var forester = await Place(FoodRules.Forester, ox + 3, oz - 6);
            bool status = false;
            string panel = "";
            if (forester != null)
            {
                var ff = forester.GetFootprint();
                foreach (string sapling in _session.Village.Of(team).Keys.Where(ForestryRules.IsSapling).ToList()) _session.Village.Take(team, sapling, 9999); // earlier steps: with some in the store he would wait for a carrier
                long fw = _authority.SpawnWorker(team, ff.X1 + 1.0, ff.CenterZ);
                spawned.Add(fw);
                _authority.Handle(me, new UnitOrderCommand(new List<long> { fw }, UnitOrder.Build, ff.CenterX, ff.CenterZ, null, forester.Id));
                status = await WaitFor(() => _session.Units.Get(fw)?.WaitReason == WaitReasons.Saplings, 12);
                _world.Units?.Select(new[] { fw });
                _world.TeleportPlayer(ff.X1 + 3.0, ff.Z0 - 3.0);
                _world.Rig.ZoomTo(9f, 36f);
                _world.Rig.SnapToTarget();
                await Wait(0.8);
                panel = _world.Units?.Panel?.JobsText ?? "";
                await Shot(dir, "workerai36_status");
                var window = GetWindow();
                var oldSize = window.Size;
                window.Size = new Vector2I(1280, 720);
                await Wait(0.5);
                await Shot(dir, "workerai36_status_720p");
                window.Size = oldSize;
                await Wait(0.3);
                _world.Units?.Select(null);
            }
            GD.Print($"[auto] workerai36: forester #{forester?.Id} without saplings: worker waits '{(spawned.Count > 0 ? _session.Units.Get(spawned[^1])?.WaitReason : "-")}', panel '{panel}' ok={status && panel.Contains(WaitReasons.Saplings)}");

            // 3) Felling bag: a woodcutter fells a tree and carries what it dropped to the storehouse before the next tree.
            var store = await Place(VillageRules.Storehouse, ox, oz + 4);
            ResourceId? tree = null;
            NodeFacts tf = default;
            void FindTree(int maxUnits)
            {
                foreach (var (id, f) in _authority.Nodes.Near(ox, oz + 4, 34).OrderBy(n => (n.Facts.X - ox) * (n.Facts.X - ox) + (n.Facts.Z - oz) * (n.Facts.Z - oz)))
                {
                    if (id.Kind != ResourceKind.Tree || f.Def == null || _authority.Changes.IsDepleted(id) || Math.Abs(p.GroundAt(f.X, f.Z) - h0) > 1.2f) continue;
                    if (_authority.Changes.TryGet(id, out var st) && ForestryRules.IsSapling(st)) continue; // a growing sapling is no tree (0.36 NodeGone)
                    if (f.MaxUnits > maxUnits) continue;
                    tree = id;
                    tf = f;
                    break;
                }
            }
            FindTree(5); // a small one (quick)
            if (tree == null)
            {
                // The long tour felled the trees around this spot (stumps only): plant grown ones like a forester would.
                _authority.DebugPlantGrownTrees(ox, oz + 4, 8, 24, 3);
                FindTree(int.MaxValue);
            }
            bool felled = false, carried = false;
            long bagId = 0;
            string bagText = "-";
            if (tree is { } tid && store != null)
            {
                long wc = _authority.SpawnWorker(team, tf.X + 1.5, tf.Z);
                spawned.Add(wc);
                _authority.Handle(me, new UnitOrderCommand(new List<long> { wc }, UnitOrder.Gather, tf.X, tf.Z, tid, 0));
                _world.TeleportPlayer(tf.X + 4, tf.Z - 4);
                felled = await WaitFor(() => _authority.Changes.IsDepleted(tid), 90);
                var bag = _session.Piles.All.Where(b => Math.Abs(b.X - tf.X) < 3 && Math.Abs(b.Z - tf.Z) < 3).OrderBy(b => b.Id).LastOrDefault();
                bagId = bag?.Id ?? 0;
                bagText = bag?.Items == null ? "-" : string.Join(" ", bag.Items.Select(e => $"{ItemDatabase.NameOf(e.Item)} {e.Count}"));
                await Wait(1.0);
                await Shot(dir, "workerai36_felled");
                carried = bag == null || await WaitFor(() => _session.Piles.Get(bag.Id) == null && _session.Units.Get(wc) is { } u && (u.Carry == null || u.Carry == "item.wood"), 150);
                var left = bag == null ? null : _session.Piles.Get(bag.Id);
                var wu = _session.Units.Get(wc);
                if (!carried)
                    bagText += $"; left {(left?.Items == null ? "-" : string.Join(" ", left.Items.Select(e => $"{e.Item} {e.Count} free {_authority.StorageFree(team, e.Item)}")))}, worker {wu?.Order} {(wu == null ? "" : UnitRules.StatusText(wu))} carry {wu?.Carry} {wu?.CarryCount} at {wu?.X:0},{wu?.Z:0}, store #{store.Id} at {store.X},{store.Z}";
            }
            GD.Print($"[auto] workerai36: woodcutter felled tree {tree?.ToString() ?? "none"} {felled}, bag #{bagId} ({bagText}) carried to the store before the next tree {carried} ok={tree != null && felled && carried}");

            // 4) Fleeing: a bitten worker runs to a shelter away from the danger and comes back after the quiet time.
            _authority.DangerQuietSeconds = 6;
            var fx = FlatWalkTarget(ox, oz, 26, 0);
            long fl = _authority.SpawnWorker(team, fx.X, fx.Z);
            spawned.Add(fl);
            _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, fx.X + 2.5, fx.Z, 1));
            _world.TeleportPlayer(fx.X - 6, fx.Z - 6);
            bool fled = await WaitFor(() => _session.Units.Get(fl) is not { } u || u.Order == UnitOrder.Flee, 20);
            await Wait(0.5);
            string fleeReason = _session.Units.Get(fl)?.WaitReason;
            await Shot(dir, "workerai36_flee");
            _authority.ClearEnemies();
            int ended0 = _authority.FleesEnded;
            if (_session.Units.Get(fl) is { } fu) fu.Damage = 0; // healed: the step only waits for the quiet time
            bool back = await WaitFor(() => _authority.FleesEnded > ended0 || _session.Units.Get(fl) == null, 60);
            bool alive = _session.Units.Get(fl) != null;
            GD.Print($"[auto] workerai36: bitten worker fled {fled} ('{fleeReason}'), alive {alive}, back after the quiet time {back} ok={fled && alive && back && fleeReason == WaitReasons.Fleeing}");
            _authority.DangerQuietSeconds = quiet0;
            _authority.DepositOverride = deposit0;

            // 5) The idle hero builds a site next to him by himself.
            GameSettings.Current.HeroAutoBuild = true;
            _heroAutoBuildTest = true;
            var siteDef = BuildingDatabase.Get(VillageRules.House);
            var spot = OpenGround(siteDef, ox + 12, oz + 12, 4, 80, noUnits: true);
            bool started = false;
            Building site = null;
            if (spot is { } sp)
            {
                int sx = (int)Math.Floor(sp.X), sz = (int)Math.Floor(sp.Z);
                foreach (var c in siteDef.Cost ?? new List<BuildCost>())
                    _authority.VillageDeposit(team, c.Item, c.Amount);
                _world.TeleportPlayer(sx + 4, sz - 2);
                await Frames(3);
                var sites0 = _authority.ConstructionSites;
                _authority.ConstructionSites ??= _ => true;
                _session.Actions.Send(new PlaceBuildingCommand(siteDef.Id, sx, sz, 0));
                await WaitFor(() => _session.Buildings.All.Any(b => b.Def == siteDef.Id && b.X == sx && b.Z == sz), 3);
                site = _session.Buildings.All.FirstOrDefault(b => b.Def == siteDef.Id && b.X == sx && b.Z == sz);
                if (site != null) placed.Add(site);
                HeroInputOverride = () => false;
                int builds0 = HeroAutoBuilds;
                started = site?.Construction != null && await WaitFor(() => HeroAutoBuilds > builds0 && (p.IsBuilding || p.UseTarget != null), 10)
                          && await WaitFor(() => p.IsBuilding && p.BuildSiteId == site.Id || _session.Buildings.Get(site.Id)?.Construction == null, 8);
                await Shot(dir, "workerai36_herobuild");
                HeroInputOverride = null;
                _authority.ConstructionSites = sites0;
                StopHeroBuild();
                CancelAutoBuild();
            }
            GD.Print($"[auto] workerai36: idle hero next to site #{site?.Id} ({site?.Def ?? "none"}, site {site?.Construction != null}) builds it by himself {started} ok={started}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] workerai36 failed: {e}");
            GD.Print("[auto] workerai36: exception ok=False");
        }
        finally
        {
            HeroInputOverride = null;
            _heroAutoBuildTest = false;
            GameSettings.Current.HeroAutoBuild = autoBuild0;
            _authority.DangerQuietSeconds = quiet0;
            _authority.ClearEnemies();
            foreach (var id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed)
                if (_session.Buildings.Get(b.Id) != null) menu.RemoveBuilding(b);
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            await Frames(3);
        }
    }

    /// <summary>
    /// MP step "workerai36" (role a, tools/mp_test.ps1 group "workerai36"): the client places a Holzfällerhütte and moves
    /// its work area (SetWorkAreaCommand, seen back on the building); a worker of hers is bitten by a wolf and the client
    /// sees it fleeing with the wait reason "Flieht vor Gefahr" (UnitUpsertEvent). Prints "[mp] workerai36: … ok=…".
    /// </summary>
    async Task MpWorkerAi36()
    {
        try
        {
            var hutDef = BuildingDatabase.Get(ForestryRules.WoodcutterHut);
            foreach (var c in hutDef.Cost)
                if (_session.Inventory.Count(c.Item) < c.Amount) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount - _session.Inventory.Count(c.Item)));
            await WaitFor(() => !InGame || hutDef.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount), 8);
            if (!InGame) return;
            var hut = await MpPlace(hutDef);
            bool areaMoved = false;
            if (hut != null)
            {
                var f = hut.GetFootprint();
                _session.Actions.Send(new SetWorkAreaCommand(hut.Id, f.CenterX + 8, f.CenterZ, false));
                areaMoved = await WaitFor(() => !InGame || _session.Buildings.Get(hut.Id)?.Food?.AreaSet == true, 6);
            }
            var p = _world.Player;
            var at = (X: p.WorldX + 6, Z: p.WorldZ + 6);
            int before = _session.Units.All.Count(u => u.Team == VillageRules.LocalTeam && u.Kind == UnitRules.Worker);
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, at.X, at.Z));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => u.Team == VillageRules.LocalTeam && u.Kind == UnitRules.Worker) > before, 6);
            var worker = _session.Units.All.Where(u => u.Team == VillageRules.LocalTeam && u.Kind == UnitRules.Worker).OrderByDescending(u => u.Id).FirstOrDefault();
            bool fled = false;
            string reason = null;
            if (worker != null)
            {
                _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, worker.X + 2.5, worker.Z, 1));
                fled = await WaitFor(() => !InGame || _session.Units.Get(worker.Id) is { Order: UnitOrder.Flee, WaitReason: not null }, 20);
                if (!fled && InGame && _session.Units.Get(worker.Id) is { } w2) // the wolf may have gone for the hero first: one more, right at the worker
                {
                    _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, w2.X + 1.0, w2.Z, 1));
                    fled = await WaitFor(() => !InGame || _session.Units.Get(worker.Id) is { Order: UnitOrder.Flee, WaitReason: not null }, 15);
                }
                reason = _session.Units.Get(worker.Id)?.WaitReason;
                _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, worker.X, worker.Z, 0)); // clears the wolves around
            }
            if (!InGame) return;
            GD.Print($"[mp] workerai36: hut #{hut?.Id} area moved {areaMoved}, worker #{worker?.Id} bitten: fleeing with reason '{reason}' {fled} ok={hut != null && areaMoved && fled && reason == WaitReasons.Fleeing}");
        }
        catch (Exception e)
        {
            GD.Print($"[mp] workerai36: failed {e.Message} ok=False");
        }
    }
}
