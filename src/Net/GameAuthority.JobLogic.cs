using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.15 job logic (on top of the 0.12 job board in GameAuthority.Jobs.cs):
// - Demand-driven gathering: the board sends gatherers for an item only while the store has room for a
//   load of every gatherer already out on it (JobRules.GatherWanted); after unloading, an automatic
//   gatherer goes on only while that still holds (JobRules.KeepGathering), else it asks the board again.
//   The gatherers per team and node kind are counted once a second (one pass over the units).
// - A worker whose automatic job is blocked by a full store (gathering, delivering, workplace, mine,
//   well) does not sit down: StoreBlocked hands it back to the board at once (a fast lane before the
//   normal idle queue). It keeps what it carries (nothing is dropped): the board gives it a delivery to a
//   building that needs the item, construction, a workplace or other gathering. Only when nothing fits it
//   rests (JobRules.RestMinSeconds..RestMaxSeconds, 30–60 s) as an idle worker in the queue, so new sites
//   (OnSitePlaced) and open construction/repair jobs (every JobRules.BuildWakeSeconds) reach it.
// - Every addition to the village stockpile is clamped to the capacity (StockAdd); a key already over its
//   cap (after a cap reduction) does not grow.
public sealed partial class GameAuthority
{
    /// <summary>Workers handed back to the board because their job was blocked by a full store (tests, logs).</summary>
    public int StoreBlockedCount { get; private set; }
    /// <summary>A worker's automatic job was blocked by a full store and it went back to the board: unit (tests, logs).</summary>
    public event Action<Unit> UnitStoreBlocked;

    readonly Queue<long> _jobFast = new();
    readonly Dictionary<(int Team, ResourceKind Kind), int> _gatherers = new();
    readonly HashSet<int> _buildOpenTeams = new();
    double _gatherCount = double.PositiveInfinity;
    double _buildOpenAt = double.PositiveInfinity;

    /// <summary>Automatic gatherers of a team on a node kind (counted once a second; resting ones do not count).</summary>
    public int GatherersOf(int team, ResourceKind kind) => _gatherers.GetValueOrDefault((team, kind));

    /// <summary>
    /// The unit's job is blocked by a full store. Automatic jobs: back to the board at once (keeps its load);
    /// player orders: rest in place as before (checked again after 30–60 s).
    /// </summary>
    void StoreBlocked(Unit u)
    {
        if (u == null || Units.Get(u.Id) != u) return;
        if (!u.Auto || DepositOverride != null)
        {
            RestUnit(u);
            return;
        }
        StopWalking(Brain(u));
        SetIdle(u);
        var st = JobOf(u);
        st.Blocked = true;
        st.NextCheck = JobTime;
        _jobFast.Enqueue(u.Id);
        StoreBlockedCount++;
        UnitStoreBlocked?.Invoke(u);
    }

    /// <summary>An idle worker with nothing to do after a blocked job rests (sits, "Zz") until its next check; it stays in the idle queue.</summary>
    void RestIdle(Unit u, JobState st)
    {
        st.RestUntil = st.NextCheck = JobTime + JobRules.RestSeconds(u.Id, JobTime);
        u.Activity = UnitActivity.Rest;
        if (!u.Resting) { u.Resting = true; Mark(u); }
        UnitRested?.Invoke(u, st.RestUntil - JobTime);
    }

    /// <summary>True when a queued idle unit should be looked at now (its check time came, or it rests and the team has construction work).</summary>
    bool JobDue(Unit u, JobState st)
    {
        if (st.HoldUntil > JobTime) return false; // 0.40: "Rausholen" – also when the priorities or the level changed (NextCheck = now)
        if (st.NextCheck <= JobTime) return true;
        if (!u.Resting || !_buildOpenTeams.Contains(u.Team) || JobTime < st.NextBuildCheck) return false;
        st.NextBuildCheck = JobTime + JobRules.BuildWakeSeconds;
        return true;
    }

    /// <summary>Once a second: gatherers per team and kind; every BuildWakeSeconds: teams with open construction or repair jobs.</summary>
    void CountJobLogic()
    {
        if (!(JobTime - _gatherCount < 1.0) || JobTime < _gatherCount)
        {
            _gatherCount = JobTime;
            _gatherers.Clear();
            foreach (var u in Units.All)
                if (u.Order == UnitOrder.Gather && u.Auto && !u.Resting)
                    _gatherers[(u.Team, u.GatherKind)] = _gatherers.GetValueOrDefault((u.Team, u.GatherKind)) + 1;
        }
        if (!(JobTime - _buildOpenAt < JobRules.BuildWakeSeconds) || JobTime < _buildOpenAt)
        {
            _buildOpenAt = JobTime;
            _buildOpenTeams.Clear();
            if (Buildings != null)
                foreach (var b in Buildings.All)
                    if (SiteCheck(b) || (b.Construction == null && RepairJobOpen(b)))
                        _buildOpenTeams.Add(VillageRules.TeamOf(b));
            foreach (int team in _clearTargets.Keys)
                if (ClearJobOpen(team)) _buildOpenTeams.Add(team); // 0.39 marked trees and rocks
        }
    }

    /// <summary>
    /// Fast lane of TickJobs: workers just blocked by a full store get the board at once (before the idle
    /// queue); with nothing to do they rest. Returns how many were looked at.
    /// </summary>
    int TickJobFast(int budget)
    {
        int n = 0;
        while (n < budget && _jobFast.Count > 0)
        {
            long id = _jobFast.Dequeue();
            var u = Units.Get(id);
            if (u == null || u.Order != UnitOrder.Idle || JobHeld(u)) continue; // 0.40: "Rausholen"
            n++;
            var st = JobOf(u);
            if (TryBoard(u)) continue;
            RestIdle(u, st);
        }
        return n;
    }

    /// <summary>The (scan's) job board of a team, shared by its workers and drones (0.46).</summary>
    JobBoard BoardOf(int team)
    {
        if (_scanBoards == null || JobTime - _scanBoardsAt > JobRules.ScanInterval * 1.5 || JobTime < _scanBoardsAt)
        {
            _scanBoards = new Dictionary<int, JobBoard>(); // a board lives for one scan (the fast lane may run between scans)
            _scanBoardsAt = JobTime;
        }
        if (_scanBoards.TryGetValue(team, out var board)) return board;
        long b0 = System.Diagnostics.Stopwatch.GetTimestamp();
        _scanBoards[team] = board = BuildBoard(team);
        UnitStats.BoardMs += (System.Diagnostics.Stopwatch.GetTimestamp() - b0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (Profiler.Enabled) Profiler.AddTicks("units.board", System.Diagnostics.Stopwatch.GetTimestamp() - b0, parent: "units.jobs"); // 0.15; 0.31 tree
        return board;
    }

    /// <summary>Tries to give an idle unit a job from the (scan's) board of its team.</summary>
    bool TryBoard(Unit u)
    {
        if (u.BoatTrip == Ashore) return false; // 0.40: landed on a foreign shore, waits for the player (GameAuthority.Ships.cs)
        if (u.Kind == UnitRules.Worker && !IntelligenceRules.UsesBoard(WorkerLevel(u))) return false; // 0.30: levels 0-1 wait for orders (GameAuthority.WorkerMind.cs)
        JobOf(u).Hindrance = null; // 0.49
        var board = BoardOf(u.Team);
        if ((!board.AnyPriority && !(board.Squads && u.Squad > 0)) || !TryAssign(u, board)) return false; // 0.17: squads
        var st = JobOf(u);
        st.Blocked = false;
        return true;
    }

    /// <summary>
    /// After an automatic gatherer unloaded: true = go on gathering, false = the store is nearly full for its
    /// item (JobRules.KeepGathering), so it goes back to the board for other work.
    /// </summary>
    bool KeepGatheringAfterDeposit(Unit u, string item)
    {
        if (!u.Auto || u.Order != UnitOrder.Gather || u.Clearing || DepositOverride != null || string.IsNullOrEmpty(item)) return true;
        if (_brains.TryGetValue(u.Id, out var hb) && hb.HaulPile != 0) return true; // 0.36: the felling bag is carried away first
        if (SurplusWorker(u)) return false; // more than an if-then rule allows
        int free = FreeOf(u.Team, item, fresh: false);
        return JobRules.KeepGathering(free, Math.Max(1, GatherersOf(u.Team, u.GatherKind)), WorkerCarryCapacity(u.Team));
    }

    /// <summary>A workplace whose product has no room in the store: wells (water), mines (all their yields).</summary>
    bool WorkplaceStoreFull(Building b, BuildingDef def)
    {
        if (def == null) return false;
        int team = VillageRules.TeamOf(b);
        if (def.Id == ForestryRules.WoodcutterHut) return FreeOf(team, "item.wood", fresh: false) <= 0;
        if (def.Id == VillageRules.Well) return FreeOfKey(team, VillageRules.Water) <= 0;
        if (def.Id == HarbourRules.Harbour) return !HarbourNeeded(b); // 0.40: nobody waits in a harbour without orders
        if (def.Id == ToolMakingRules.Toolmaker) return !ToolmakerNeeded(b); // 0.39: nobody goes there while no tool is needed
        if (DrillRules.IsDrill(def)) return FreeOf(team, VeinRules.ItemOf(MineRules.Vein(def.Mine, 0, b, def).Kind), fresh: false) <= 0; // 0.46
        if (def.Mine?.Produces is { Count: > 0 } list)
        {
            foreach (var y in list)
                if (y != null && !string.IsNullOrEmpty(y.Item) && y.PerMinute > 0 && FreeOf(team, y.Item, fresh: false) > 0) return false;
            if (MineVein(b) is { Share: > 0 } vein && VeinRules.ItemOf(vein.Kind) is { } ore && FreeOf(team, ore, fresh: false) > 0) return false; // 0.40: its ore still has room
            return true;
        }
        if (SmeltRules.Of(b) is { } p) // 0.39: no room for a batch and nothing left to carry out
            return FreeOf(team, p.Output, fresh: false) is var free && (free <= 0 || (free < p.OutputCount && StoredCount(b, p.Output) == 0));
        return false;
    }

    /// <summary>
    /// 0.15: adds to the team's stockpile, never above the capacity (a key already over its cap does not
    /// grow). Returns how many were added; the caller syncs. Every authority path that adds goes through here
    /// (deposits, wells, refunds, returns), except the debug grant of the scripted tests.
    /// </summary>
    int StockAdd(int team, string key, int count)
    {
        if (Village == null || string.IsNullOrEmpty(key) || count <= 0) return 0;
        if (key == VillageRules.Food) return Village.AddFoodCapped(team, count, item => FreeOfKey(team, item)); // 0.32: per food item
        int cap = CapacityOfKey(team, key, fresh: true);
        int n = StorageRules.Accept(Village.Count(team, key), cap, count);
        if (n > 0) Village.Add(team, key, n);
        return n;
    }
}
