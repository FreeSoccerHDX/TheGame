using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated checks of the 0.15 job logic (GameAuthority.JobLogic.cs): single-player tour step "joblogic" and the
// multiplayer step "joblogic" (tools/mp_test.ps1).
public partial class Main
{
    /// <summary>
    /// Tour step "joblogic" (after workers, village, jobs): the resource bar shows the capacity the authority
    /// enforces (with the research bonus); with room for two loads of wood at most a couple of automatic
    /// gatherers go out and the stock never passes the cap; when the store fills, gatherers do not sit down but
    /// build a house site placed next to their trees (screenshot "joblogic_build"); an over-full water stock does
    /// not grow and a deposit into an over-full key takes nothing. Prints "[auto] joblogic: …".
    /// </summary>
    async Task TourJobLogic(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Village;
        var houseDef = BuildingDatabase.Get(VillageRules.House);
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || store == null || _authority == null || houseDef == null || tc == null)
        {
            GD.Print("[auto] joblogic: setup ok=False (no player, village or town centre)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string Wood = "item.wood", Water = VillageRules.Water;
        var rig = _world.Rig;
        var jobs0 = store.JobsOf(team) is { } j0 ? new Dictionary<string, int>(j0) : null;
        _authority.DropOffOverride = null;
        _authority.DepositOverride = null;
        void SetWood(int n)
        {
            int have = store.Count(team, Wood);
            if (have > n) store.Take(team, Wood, have - n);
            else if (have < n) _authority.VillageDeposit(team, Wood, n - have);
        }
        try
        {
            // 1) The bar shows the capacity the authority enforces (research bonus included).
            int capW = _authority.StorageCapacity(team, Wood);
            await Wait(1.2);
            string bar = _hud.Resources.Text;
            bool barOk = bar.Contains($"Holz {store.Count(team, Wood)}/{capW}");
            GD.Print($"[auto] joblogic: wood capacity {capW} (research +{_session.Tech?.Modifier(team, TechRules.KeyStorage) ?? 0:0} %), bar '{bar}' ok={barOk}");

            // 2) Demand-driven: room for two loads -> only a few automatic gatherers, never over the cap.
            // A tree inside the gather area of a drop-off (town centre or storehouse; the village itself is cleared).
            EnsureTreesNear(team, 6); // 0.33: earlier steps may have felled the trees around the town centre
            ResourceNode tree = null;
            foreach (var drop in _session.Buildings.All.Where(b => b.Construction == null && VillageRules.TeamOf(b) == team && VillageRules.IsDropOff(BuildingDatabase.Get(b.Def))))
            {
                var df = drop.GetFootprint();
                var t = FindNode(df.CenterX, df.CenterZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && df.DistanceTo(n.X, n.Z) < JobRules.GatherAreaRadius - 4, 96);
                if (t != null && df.DistanceTo(t.X, t.Z) < JobRules.GatherAreaRadius - 4)
                {
                    tree = t;
                    break;
                }
            }
            if (tree == null)
            {
                GD.Print("[auto] joblogic: no tree near a drop-off ok=False");
                return;
            }
            var ids = new List<long>();
            for (int i = 0; i < 4; i++) ids.Add(_authority.SpawnWorker(team, tree.X - 1.5 + i, tree.Z + 3));
            var mine = ids.Select(_session.Units.Get).ToList();
            // Earlier steps leave workers around: the demand counts the whole team's automatic wood gatherers.
            IEnumerable<Unit> TeamChoppers() => _session.Units.All.Where(u => u.Team == team && u.Order == UnitOrder.Gather && u.GatherKind == ResourceKind.Tree && u.Auto && !u.Resting);
            var prios = new Dictionary<string, int>(JobRules.OffPriorities) { ["wood"] = JobRules.Normal };
            _authority.SetJobPriorities(team, prios);
            // 0.33: workers of earlier steps chopping on a player's order (not automatic) would fill the last room
            // before an automatic gatherer goes out (full tour: "at most 0 gatherers, wood 1320/1320"): they stop.
            var ordered = _session.Units.All.Where(u => u.Team == team && u.Kind == UnitRules.Worker && !u.Auto && u.Order is UnitOrder.Gather or UnitOrder.Haul).Select(u => u.Id).ToList();
            if (ordered.Count > 0) _authority.Handle(NetConst.HostNetId, new UnitOrderCommand(ordered, UnitOrder.Idle, 0, 0));
            SetWood(capW - 20);
            int maxWood = 0, maxMine = 0;
            ulong t0 = SimMsec();
            while (SimMsec() - t0 < 25000)
            {
                await Wait(0.25);
                maxWood = Math.Max(maxWood, store.Count(team, Wood));
                maxMine = Math.Max(maxMine, TeamChoppers().Count());
            }
            int piled = _session.Piles.All.Where(pl => Math.Abs(pl.X - tree.X) < 50 && Math.Abs(pl.Z - tree.Z) < 50)
                .Sum(pl => pl.Items?.Where(e => e?.Item == Wood).Sum(e => e.Count) ?? 0);
            GD.Print($"[auto] joblogic: room for 2 loads -> automatic wood gatherers of the team at most {maxMine}, wood at most {maxWood}/{capW}, wood on the ground near the trees {piled} ok={maxMine >= 1 && maxMine <= 3 && maxWood <= capW}");

            // 3) The store fills while a house site waits by the trees: the gatherers build instead of resting.
            SetWood(capW - 80);
            prios["build"] = JobRules.High;
            _authority.SetJobPriorities(team, prios);
            bool gathering = await WaitFor(() => TeamChoppers().Any(), 20);
            var choppers = TeamChoppers().ToList();
            mine = choppers;
            Building site = null;
            (int X, int Z)? spot = null;
            foreach (var (ox, oz) in new[] { (0, 6), (6, 0), (0, -6), (-6, 0), (8, 8), (-8, 8), (8, -8), (-8, -8) })
            {
                _world.TeleportPlayer(tree.X + ox, tree.Z + oz + 3);
                await Frames(2);
                spot = FreeCell(houseDef, (int)Math.Floor(tree.X) + ox, (int)Math.Floor(tree.Z) + oz);
                if (spot != null) break;
            }
            if (spot == null && OpenGround(houseDef, tree.X, tree.Z, half: 2, maxR: 40) is { } o)
            {
                _world.TeleportPlayer(o.X, o.Z + 3);
                await Frames(2);
                spot = FreeCell(houseDef, (int)Math.Floor(o.X), (int)Math.Floor(o.Z));
            }
            {
                if (spot is { } sp)
                {
                    _world.TeleportPlayer(sp.X - 1.5, sp.Z - 1.5);
                    await Wait(0.3);
                    _session.Actions.Send(new PlaceBuildingCommand(houseDef.Id, sp.X, sp.Z, 0, 0));
                    await WaitFor(() => _session.Buildings.All.Any(b => b.Def == houseDef.Id && b.X == sp.X && b.Z == sp.Z), 3);
                    site = _session.Buildings.All.FirstOrDefault(b => b.Def == houseDef.Id && b.X == sp.X && b.Z == sp.Z);
                }
            }
            int blocked0 = _authority.StoreBlockedCount;
            var log = new List<string>();
            var mineIds = mine.Select(u => u.Id).ToHashSet();
            Action<Unit, JobCategory> onJob = (u, c) => { if (mineIds.Contains(u.Id)) log.Add(Inv($"#{u.Id}:{c}@{_authority.JobTime:0.0} free={_authority.StorageFree(team, Wood)}")); };
            Action<Unit> onBlock = u => { if (mineIds.Contains(u.Id)) log.Add(Inv($"#{u.Id}:blocked@{_authority.JobTime:0.0}")); };
            _authority.JobAssigned += onJob;
            _authority.UnitStoreBlocked += onBlock;
            SetWood(capW);
            var builders = new HashSet<long>();
            var chopperJobs = new HashSet<string>();
            bool switched = false, shot = false;
            ulong t1 = SimMsec();
            while (SimMsec() - t1 < 30000)
            {
                await Wait(0.2);
                foreach (var u in _session.Units.All)
                    if (site != null && u.Order == UnitOrder.Build && u.Target == site.Id) builders.Add(u.Id);
                foreach (var u in mine)
                    if (u.Order != UnitOrder.Gather) chopperJobs.Add(u.Resting ? "Rest" : u.Order.ToString());
                switched |= mine.All(u => u.Order != UnitOrder.Gather);
                if (site != null && !shot && builders.Count > 0)
                {
                    shot = true;
                    _world.TeleportPlayer(site.X + 4.5, site.Z + 5);
                    rig.RotateTo(0f);
                    rig.ZoomTo(20f, 62f);
                    rig.SnapToTarget();
                    await Wait(1.0);
                    await Shot(dir, "joblogic_build");
                }
                if (switched && shot && SimMsec() - t1 > 8000) break;
            }
            _authority.JobAssigned -= onJob;
            _authority.UnitStoreBlocked -= onBlock;
            if (!switched) GD.Print("[joblogic] debug " + string.Join(" ", log)); // job history of the choppers (diagnosis)
            int mineBuilding = mine.Count(u => site != null && u.Order == UnitOrder.Build && u.Target == site.Id);
            int sitting = mine.Count(u => u.Resting && u.Order != UnitOrder.Idle);
            bool over = store.Count(team, Wood) > capW;
            GD.Print($"[auto] joblogic: store full -> handed back {_authority.StoreBlockedCount - blocked0}, none gathers {switched} (their jobs then: {string.Join("/", chopperJobs)}; still gathering: {string.Join(",", mine.Where(u => u.Order == UnitOrder.Gather).Select(u => $"#{u.Id} carry {u.CarryCount} deliver {u.Delivering} fetch {u.Fetching}"))}), none of the {choppers.Count} sits at its old job ({sitting}), site {(site != null ? "#" + site.Id : "none")} builders {builders.Count} (of them {mineBuilding}), gathering before {gathering}, wood over cap {over} ok={gathering && switched && sitting == 0 && site != null && builders.Count >= 1 && _authority.StoreBlockedCount > blocked0 && !over}");

            // 4) Caps: an over-full water stock does not grow; a deposit into an over-full key takes nothing.
            int capWa = _authority.StorageCapacity(team, Water);
            store.Add(team, Water, Math.Max(0, capWa + 30 - store.Count(team, Water)));
            int wa0 = store.Count(team, Water);
            await Wait(4.0);
            int wa1 = store.Count(team, Water);
            store.Add(team, Wood, 10);
            int took = _authority.VillageDeposit(team, Wood, 5);
            store.Take(team, Wood, 10);
            store.Take(team, Water, Math.Max(0, store.Count(team, Water) - capWa));
            GD.Print($"[auto] joblogic: water {wa0}/{capWa} over the cap -> {wa1} after 4 s, deposit into over-full wood took {took}, worker chop factor {JobRules.WorkerChopFactor:0.00} ok={wa1 <= wa0 && took == 0 && Math.Abs(JobRules.WorkerChopFactor - 0.25) < 1e-9}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] joblogic: failed ok=False {e.Message}");
        }
        finally
        {
            if (jobs0 != null) _authority.SetJobPriorities(team, jobs0);
            else _authority.SetJobPriorities(team, JobRules.OffPriorities);
        }
    }

    /// <summary>
    /// Multiplayer step "joblogic" (roles "a" and "walk"): fills the wood store to the capacity (debug grant),
    /// spawns two workers and switches "Holz" on: nobody goes chopping at the full store and the stock never
    /// passes the capacity the client computes (research bonus included). Then "Bauen" goes on and a storehouse
    /// site is placed: the idle (or resting) workers build it by themselves. Prints "[mp] joblogic: … ok=…".
    /// </summary>
    async Task MpJobLogic()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        const string Wood = "item.wood";
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        string result = "not started";
        bool ok = false;
        int wood0 = JobRules.Priority(store.JobsOf(team), JobCategory.Wood), build0 = JobRules.Priority(store.JobsOf(team), JobCategory.Build);
        int Cap() => StorageRules.Capacity(_session.Buildings.All, team, Wood, _session.Tech?.Modifier(team, TechRules.KeyStorage) ?? 0);
        try
        {
            int cap = Cap();
            if (cap != int.MaxValue && store.Count(team, Wood) < cap) _session.Actions.Send(new DebugGrantCommand(Wood, cap - store.Count(team, Wood)));
            await WaitFor(() => !InGame || store.Count(team, Wood) >= Cap(), 8);
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, p.WorldX + 1.5, p.WorldZ - 1.5));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id)) >= 2, 10);
            var mine = _session.Units.All.Where(u => !known.Contains(u.Id)).Select(u => u.Id).ToList();
            _session.Actions.Send(new JobPriorityCommand("wood", JobRules.Normal));
            _session.Actions.Send(new JobPriorityCommand("build", 0));
            int maxWood = 0, chopped = 0;
            ulong t0 = SimMsec();
            bool overCap = false;
            while (InGame && SimMsec() - t0 < 12000)
            {
                await Wait(0.25);
                maxWood = Math.Max(maxWood, store.Count(team, Wood));
                overCap |= store.Count(team, Wood) > Cap();
                chopped = Math.Max(chopped, mine.Count(id => _session.Units.Get(id) is { } u && u.Order == UnitOrder.Gather && !u.Resting));
            }
            if (!InGame) return;
            // "Bauen" on and a storehouse site: the idle workers build it by themselves. "Holz" back first: the site's cost
            // frees room, and nobody should fell the trees other steps planted (a later joiner checks them).
            _session.Actions.Send(new JobPriorityCommand("wood", wood0));
            _session.Actions.Send(new JobPriorityCommand("build", JobRules.High));
            var menu = _hud.Build;
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            var spot = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) - 3, (int)Math.Floor(p.WorldZ) + 3)
                       ?? FreeCell(lagerDef, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) + 2);
            // 0.38 fix: Anna stands where earlier steps of her shard built (walls, forester, toolmaker, ...): with the
            // bigger buildings no 4x4 spot within 4 m may be left. Search on (rings up to 30 m; the idle workers walk there).
            int px = (int)Math.Floor(p.WorldX), pz = (int)Math.Floor(p.WorldZ);
            string firstProblem = _hud.Build.CheckPlacement(lagerDef, px - 3, pz + 3, 0, true, 0);
            for (int r = 5; spot == null && r <= 30; r += 2)
                for (int dz = -r; dz <= r && spot == null; dz++)
                for (int dx = -r; dx <= r && spot == null; dx++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) == r && _hud.Build.CheckPlacement(lagerDef, px + dx, pz + dz, 0, true, 0) == null)
                        spot = (px + dx, pz + dz);
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : $"no free spot within 30 m (near: {firstProblem})";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == lagerDef.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var site = Found();
            if (site == null)
            {
                result = $"storehouse not placed: {problem}";
                return;
            }
            var builders = new HashSet<long>();
            t0 = SimMsec();
            while (InGame && SimMsec() - t0 < 90000 && _session.Buildings.Get(site.Id)?.Construction != null)
            {
                await Wait(0.2);
                overCap |= store.Count(team, Wood) > Cap();
                // Any idle worker of the village counts: in the full run 50+ others stand nearer than the two spawned ones.
                foreach (var u in _session.Units.All)
                    if (u.Team == team && u.Order == UnitOrder.Build && u.Target == site.Id && u.Auto) builders.Add(u.Id);
            }
            if (!InGame) return;
            bool built = _session.Buildings.Get(site.Id)?.Construction == null;
            await Wait(0.5);
            overCap |= store.Count(team, Wood) > Cap();
            ok = chopped == 0 && !overCap && built && builders.Count >= 1;
            result = Inv($"full wood store {maxWood}/{cap}: my gatherers {chopped}, over the cap {overCap}; site #{site.Id} built {built} by idle workers {string.Join(",", builders.Select(b => "#" + b))} in {(SimMsec() - t0) / 1000.0:0.0} s, capacity now {Cap()}");
        }
        finally
        {
            if (InGame)
            {
                _session.Actions.Send(new JobPriorityCommand("wood", wood0));
                _session.Actions.Send(new JobPriorityCommand("build", build0));
                GD.Print($"[mp] joblogic: {result} ok={ok}");
                await Wait(1.0);
            }
        }
    }
}
