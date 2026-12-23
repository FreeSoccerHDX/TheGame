using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>
/// Called every authority tick for a worker that is assigned to (and standing at or working around) a
/// workplace building, e.g. a forester planting trees or a hunter. Registered per building def id.
/// </summary>
public delegate void WorkplaceTick(GameAuthority authority, Unit worker, Building workplace, double dt);

// 0.12 contract between the job system (agent A: job board, storage limits, carrying, resting) and the
// food/forestry buildings (agent B). Agent A owns this file; agent B only calls these members and
// registers workplace behaviours.
//
// Data convention (data/buildings.json, both agents): "workerSlots": n = the building employs n workers;
// "inputs": [{item, amount}] = what carriers bring into the building's storage (InsertInto); everything
// else a production building puts into its storage counts as output that carriers take to a store
// (ExtractFrom) when it piles up or is needed elsewhere.
//
// Job board. Idle workers of a team are queued (JobsOnIdle); every
// JobRules.ScanInterval the board looks at up to JobRules.ScanBudget of them whose check time has come
// and gives each the best open job (JobRules.Score: the team's priority of the category, urgency,
// distance, workers already in the category): construction sites (Build), workplace slots (Work), piles
// near a drop-off (Haul), full outputs of production buildings to a store and used-up inputs from a store or
// another building's outputs (Carry) - both only for carriers (GameAuthority.Transport.cs) -, and gathering around a drop-off (Gather, only while the store has
// room). A worker without a job asks again after a few seconds. Player orders reset Auto (pinned until
// the order ends). Storage is limited per item (StorageRules: town centre + storehouses); a gatherer,
// producer or carrier that finds the store full rests (Unit.Resting, UnitActivity.Rest) and checks again
// after a random JobRules.RestMinSeconds..RestMaxSeconds of play time (JobTime) — not every tick.
// Clients see Auto/Resting through UnitUpsertEvent, the priorities through JobConfigEvent and the
// snapshot (VillageTeamData.Jobs), and compute the capacities from the mirrored buildings.
public sealed partial class GameAuthority
{
    /// <summary>Registers the behaviour of the workers employed at buildings of a def (agent B calls this once at start).</summary>
    public void RegisterWorkplace(string buildingDefId, WorkplaceTick tick)
    {
        if (string.IsNullOrEmpty(buildingDefId)) return;
        if (tick == null) _workplaceTicks.Remove(buildingDefId);
        else _workplaceTicks[buildingDefId] = tick;
    }

    /// <summary>Workers currently employed at a building (0 = nobody, the building does not work). Counts those that arrived and do not rest.</summary>
    public int WorkersAt(long buildingId)
    {
        if (!_employed.TryGetValue(buildingId, out var set)) return 0;
        int n = 0;
        foreach (long id in set)
        {
            var u = Units.Get(id);
            if (u != null && u.Order == UnitOrder.Work && u.Target == buildingId && !u.Resting && JobOf(u).AtWork) n++;
        }
        return n;
    }

    /// <summary>Sends a unit walking to a world position (path-finding); used by workplace behaviours.</summary>
    public void MoveUnitTo(Unit unit, double x, double z)
    {
        if (unit == null || !double.IsFinite(x) || !double.IsFinite(z)) return;
        if (unit.Order == UnitOrder.Work)
        {
            var st = JobOf(unit);
            st.HasMove = true;
            st.MoveX = x;
            st.MoveZ = z;
            return;
        }
        Reset(unit, UnitOrder.Move);
        unit.GoalX = x;
        unit.GoalZ = z;
    }

    /// <summary>True when the unit has reached the target of its last MoveUnitTo (or cannot get closer).</summary>
    public bool UnitArrived(Unit unit)
    {
        if (unit == null) return true;
        return unit.Order == UnitOrder.Work ? !JobOf(unit).HasMove : unit.Order != UnitOrder.Move;
    }

    /// <summary>How much of an item the team may store at most (town centre base + storehouses); food items in items (Nahrung in points).</summary>
    public int StorageCapacity(int team, string item)
    {
        var (key, per) = StorageKey(item);
        int cap = CapacityOfKey(team, key, fresh: true);
        return cap == int.MaxValue ? cap : cap / Math.Max(1, per);
    }

    // ---------------------------------------------------------------- contract extensions (0.12)

    /// <summary>How many more of an item the team's store takes now (int.MaxValue = no limit).</summary>
    public int StorageFree(int team, string item) => FreeOf(team, item, fresh: true);

    /// <summary>True when the team's store has no room for one more of the item.</summary>
    public bool IsStorageFull(int team, string item) => StorageFree(team, item) <= 0;

    /// <summary>Lets a worker rest (sit, "Zz"); it checks again after a random 3–8 minutes of play time (workplace behaviours call this when they cannot go on).</summary>
    public void RestUnit(Unit unit)
    {
        if (unit == null || Units.Get(unit.Id) != unit) return;
        var b = Brain(unit);
        StopWalking(b);
        var st = JobOf(unit);
        st.RestUntil = JobTime + JobRules.RestSeconds(unit.Id, JobTime);
        unit.Activity = UnitActivity.Rest;
        if (!unit.Resting) { unit.Resting = true; Mark(unit); }
        UnitRested?.Invoke(unit, st.RestUntil - JobTime);
    }

    /// <summary>Game time (play seconds) of the job board: rests and rechecks are measured in it. Tests may set it (fake clock).</summary>
    public double JobTime { get; set; }

    /// <summary>A worker started to rest: unit, seconds until it checks again (tests, logs).</summary>
    public event Action<Unit, double> UnitRested;
    /// <summary>The job board gave a worker a job: unit, category (tests, logs).</summary>
    public event Action<Unit, JobCategory> JobAssigned;

    /// <summary>Second at which a resting unit checks again (tests), or NaN.</summary>
    public double RestUntil(Unit unit) => unit != null && unit.Resting ? JobOf(unit).RestUntil : double.NaN;

    /// <summary>Job priority 0..3 of a category for a team (VillageTeamData.Jobs; missing = 0, off).</summary>
    public int JobPriority(int team, JobCategory c) => RulePriority(team, c) is var r && r >= 0 ? r : JobRules.Priority(Village?.JobsOf(team), c); // 0.17: a holding rule sets it (GameAuthority.Intelligence.cs)

    /// <summary>Sets the job priorities of a team if it has none yet (new worlds; Main.InitVillage).</summary>
    public void EnsureJobPriorities(int team, IReadOnlyDictionary<string, int> defaults)
    {
        if (Village == null || Village.JobsOf(team) != null || defaults == null) return;
        SetJobPriorities(team, defaults);
    }

    /// <summary>Replaces the job priorities of a team, tells everybody and re-plans: workers of categories now off stop, idle ones look again.</summary>
    public void SetJobPriorities(int team, IReadOnlyDictionary<string, int> priorities)
    {
        if (Village == null) return;
        var clean = new Dictionary<string, int>();
        foreach (var key in JobRules.Keys) clean[key] = priorities != null && priorities.TryGetValue(key, out int p) ? Math.Clamp(p, 0, JobRules.MaxPriority) : 0;
        Village.SetJobs(team, clean);
        Sink?.Broadcast(new JobConfigEvent(team, new Dictionary<string, int>(clean)));
        bool anyOn = false;
        foreach (int p in clean.Values) anyOn |= p > 0;
        foreach (var u in Units.All)
        {
            if (u.Team != team) continue;
            if (u.Order == UnitOrder.Idle)
            {
                JobOf(u).NextCheck = JobTime;
                continue;
            }
            if (!u.Auto || JobRules.CategoryOf(u, BuildingDefOf) is not { } cat || JobPriority(team, cat) > 0) continue; // 0.17: with the rules' priorities
            if (u.Order == UnitOrder.Work && JobRules.WorkPriority(BuildingDefOf(u.Target)?.Id, 0, anyOn) > 0) continue; // 0.13: the well stays staffed
            if (u.Clearing && anyOn) continue; // 0.39: marked trees and rocks are an explicit wish
            if (u.CarryCount > 0) continue; // finishes the trip first
            SetIdle(u);
        }
        FlushUnits();
    }

    void SetJobPriority(int netId, JobPriorityCommand c)
    {
        if (c == null || JobRules.Parse(c.Category) is not { } cat) return;
        int team = TeamOf(netId);
        var now = new Dictionary<string, int>();
        foreach (var key in JobRules.Keys) now[key] = JobRules.Priority(Village?.JobsOf(team), JobRules.Parse(key).Value); // 0.17: the player's own table, not a rule's
        now[JobRules.KeyOf(cat)] = Math.Clamp(c.Priority, 0, JobRules.MaxPriority);
        SetJobPriorities(team, now);
    }

    // ---------------------------------------------------------------- state

    sealed class JobState
    {
        public double NextCheck;
        public double RestUntil;
        public bool Queued;
        public bool WasAuto;
        public bool AtWork;
        public bool HasMove;
        public double MoveX, MoveZ;
        /// <summary>0.13: idle after a player's order until then (OnSitePlaced leaves it alone, like the board's grace).</summary>
        public double PinnedUntil = double.NegativeInfinity;
        /// <summary>0.15: handed back by StoreBlocked (rests when the board has nothing; GameAuthority.JobLogic.cs).</summary>
        public bool Blocked;
        /// <summary>0.15: a resting idle unit looks for construction work again from then on.</summary>
        public double NextBuildCheck;
        /// <summary>0.34: game hour since the worker waits at work or rests (NaN = busy); GameAuthority.Sleep.cs.</summary>
        public double WaitSince = double.NaN;
        /// <summary>0.36: why the board found nothing for this idle worker (Unit.WaitReason while it stays idle).</summary>
        public string IdleReason;
        /// <summary>0.49: what kept him from open work at his last look at the board (null = nothing open; GameAuthority.IdleWhy49.cs).</summary>
        public string Hindrance;
        /// <summary>0.39: ways to marked nodes not found in a row, and no marks for this worker until then (GameAuthority.ClearMarks.cs).</summary>
        public int ClearFails;
        public double ClearPause;
        /// <summary>0.40: taken out of a building with "Rausholen": nothing but the player gives him work until then (KickOut, JobHeld).</summary>
        public double HoldUntil = double.NegativeInfinity;
        /// <summary>A carrier of the village: JobTime of his last goods (after TransportRules.PorterIdleSeconds he does other work again).</summary>
        public double PorterIdleSince;
        // The player's order this unit follows: who gave it, where, how long its first wait reason is shown there (GameAuthority.OrderNotes.cs).
        public int OrderBy;
        public double OrderX, OrderZ;
        public double AnnounceUntil = double.NegativeInfinity;
        /// <summary>Why the last order could not be done; named as the reason of the idle unit until then.</summary>
        public string OrderWhy;
        public double OrderWhyUntil;
        /// <summary>A worker of a woodcutter hut looks for a tree, and for trees without a way, again from then on.</summary>
        public double HutLook, HutRetry;
        /// <summary>JobTime since when the worker is idle, or stands idle at his workplace without a named reason (NaN = he does not).</summary>
        public double IdleFrom = double.NaN;
    }

    /// <summary>0.40: the player took this worker out of a building a moment ago ("Rausholen"): the board, squads and substitutes leave him alone; any new order ends it.</summary>
    bool JobHeld(Unit u) => _jobStates.TryGetValue(u.Id, out var s) && s.HoldUntil > JobTime;

    readonly Dictionary<long, JobState> _jobStates = new();
    readonly Dictionary<string, WorkplaceTick> _workplaceTicks = new();
    readonly Dictionary<long, HashSet<long>> _employed = new();
    readonly Queue<long> _jobQueue = new();
    readonly Dictionary<(int Team, string Key), int> _capCache = new();
    UnitStore _jobsPrimedFor;
    double _jobScan;
    double _capStamp = double.NegativeInfinity;
    int _capBuildings = -1;

    JobState JobOf(Unit u)
    {
        if (!_jobStates.TryGetValue(u.Id, out var s)) _jobStates[u.Id] = s = new JobState();
        return s;
    }

    BuildingDef BuildingDefOf(long id) => BuildingDatabase.Get(Buildings?.Get(id)?.Def);

    /// <summary>Hook of Reset (GameAuthority.Units.cs): a new order ends employment, rest and the board's claim.</summary>
    void JobsOnReset(Unit u)
    {
        var st = JobOf(u);
        if (!u.Auto && u.Order != UnitOrder.Idle) st.PinnedUntil = JobTime + JobRules.IdleGrace; // 0.13 (GameAuthority.BuildingOrder.cs)
        if (u.Order == UnitOrder.Work && _employed.TryGetValue(u.Target, out var set))
        {
            set.Remove(u.Id);
            if (set.Count == 0) _employed.Remove(u.Target);
        }
        st.WasAuto = u.Auto;
        st.WaitSince = double.NaN; // 0.34
        st.HoldUntil = double.NegativeInfinity; // 0.40
        st.IdleReason = null; // 0.36
        st.OrderBy = 0;
        st.HutLook = st.HutRetry = 0;
        st.IdleFrom = double.NaN;
        st.AtWork = false;
        st.HasMove = false;
        u.Auto = false;
        u.Clearing = false; // 0.39
        u.Resting = false;
        u.Source = 0;
        u.Want = null;
        u.PorterAt = 0;
        u.PorterOnce = false;
    }

    /// <summary>Hook of SetIdle and SpawnWorker: the unit waits for the job board (shortly after an automatic job, longer after a player's order).</summary>
    void JobsOnIdle(Unit u)
    {
        if (MilitaryRules.IsSoldier(u)) return; // 0.30: soldiers take no jobs
        var st = JobOf(u);
        st.NextCheck = JobTime + (st.WasAuto ? JobRules.ScanInterval : JobRules.IdleGrace);
        st.WasAuto = false;
        st.IdleFrom = JobTime;
        if (st.Queued) return;
        st.Queued = true;
        _jobQueue.Enqueue(u.Id);
    }

    void PrimeJobs()
    {
        _jobsPrimedFor = Units;
        _jobQueue.Clear();
        _jobStates.Clear();
        _employed.Clear();
        foreach (var u in Units.All)
        {
            if (u.Order == UnitOrder.Idle) JobsOnIdle(u);
            else if (u.Order == UnitOrder.Work) Employ(u, u.Target);
        }
    }

    void Employ(Unit u, long building)
    {
        if (!_employed.TryGetValue(building, out var set)) _employed[building] = set = new HashSet<long>();
        set.Add(u.Id);
    }

    // ---------------------------------------------------------------- storage

    static (string Key, int Per) StorageKey(string item) =>
        item == VillageRules.Food ? (item, 1) : VillageRules.CanDeposit(item) ? VillageRules.KeyOf(item) : (item, 1);

    int CapacityOfKey(int team, string key, bool fresh)
    {
        if (Buildings == null) return int.MaxValue;
        if (fresh) return TeamCapacity(team, key);
        if (JobTime - _capStamp >= JobRules.ScanInterval || JobTime < _capStamp || Buildings.All.Count != _capBuildings)
        {
            _capCache.Clear();
            _capStamp = JobTime;
            _capBuildings = Buildings.All.Count;
        }
        if (!_capCache.TryGetValue((team, key), out int cap)) _capCache[(team, key)] = cap = TeamCapacity(team, key);
        return cap;
    }

    /// <summary>Building capacity of a key, scaled by the team's "storage.capacity" research bonus (TechRules.KeyStorage).</summary>
    int TeamCapacity(int team, string key)
    {
        int cap = StorageRules.Capacity(Buildings.All, team, key);
        if (cap == int.MaxValue) return cap;
        return (int)Math.Min(int.MaxValue - 1, Math.Round(cap * ModifierFactor(team, TechRules.KeyStorage)));
    }

    /// <summary>Room for more of an item in the team's store, in items (fresh = no cache; the per-tick checks use the cache).</summary>
    int FreeOf(int team, string item, bool fresh)
    {
        if (string.IsNullOrEmpty(item)) return 0;
        var (key, per) = StorageKey(item);
        int cap = CapacityOfKey(team, key, fresh);
        if (cap == int.MaxValue) return int.MaxValue;
        return Math.Max(0, cap - (Village?.Count(team, key) ?? 0)) / Math.Max(1, per);
    }

    /// <summary>Items of a stockpile key the store still takes (VillageDeposit, DepositAll).</summary>
    int FreeOfKey(int team, string key)
    {
        int cap = CapacityOfKey(team, key, fresh: true);
        return cap == int.MaxValue ? int.MaxValue : Math.Max(0, cap - (Village?.Count(team, key) ?? 0));
    }

    /// <summary>Nothing more can be made here and carriers can not help: every product's output is full and the team's store has no room for any of them.</summary>
    bool WorkplaceBlocked(Building b, BuildingDef def)
    {
        if (!TransportRules.Applies(def) || b.Storage == null) return false;
        if (DrillEmpty(b, def)) return true; // 0.46: used up
        if (MineRules.IsMine(def) && MineVein(b) is { Share: > 0 } vein && VeinRules.ItemOf(vein.Kind) is { } ore && Room(b, ore) > 0) return false; // the ore can still be dug
        bool output = false;
        foreach (var s in b.Storage)
        {
            if (s == null || s.Count <= 0 || !TransportRules.IsOutput(b, def, s.Item)) continue;
            output = true;
            if (!TransportRules.OutputFull(b, def, s.Item) || FreeOf(VillageRules.TeamOf(b), s.Item, fresh: false) > 0) return false;
        }
        return output;
    }

    // ---------------------------------------------------------------- per unit (called by TickUnits)

    /// <summary>A resting unit stays seated until its time is up; then it looks again and rests on if the store is still full. True = resting this tick.</summary>
    bool RestStep(Unit u)
    {
        if (!u.Resting) return false;
        var st = JobOf(u);
        if (JobTime < st.RestUntil)
        {
            u.Activity = UnitActivity.Rest;
            return true;
        }
        if (StillBlocked(u))
        {
            if (u.Auto && u.Order != UnitOrder.Idle && DepositOverride == null)
            {
                { u.Resting = false; Mark(u); }
                StoreBlocked(u); // 0.15: an automatic job looks for other work instead of resting on
                return true;
            }
            st.RestUntil = JobTime + JobRules.RestSeconds(u.Id, JobTime);
            u.Activity = UnitActivity.Rest;
            UnitRested?.Invoke(u, st.RestUntil - JobTime);
            return true;
        }
        { u.Resting = false; Mark(u); }
        return false;
    }

    bool StillBlocked(Unit u)
    {
        if (u.CarryCount > 0 && u.Carry != null && (u.Order != UnitOrder.Carry || u.Target == 0))
            return FreeOf(u.Team, u.Carry, fresh: true) <= 0;
        switch (u.Order)
        {
            case UnitOrder.Gather:
                return !Clears(u) && u.Node is { } id && Nodes.TryGet(id, out var f) && GatherFull(u, f.Def, fresh: true);
            case UnitOrder.Work:
                var b = Buildings.Get(u.Target);
                return b != null && (WorkplaceBlocked(b, BuildingDatabase.Get(b.Def)) || WorkplaceStoreFull(b, BuildingDatabase.Get(b.Def)));
            default:
                return false;
        }
    }

    /// <summary>The store has no room for the main yield of the node.</summary>
    bool GatherFull(Unit u, ResourceDef def, bool fresh)
    {
        string main = def?.PerUnit?.Count > 0 ? def.PerUnit[0]?.Item : null;
        return main != null && VillageRules.CanDeposit(main) && FreeOf(u.Team, main, fresh) <= 0;
    }

    /// <summary>Employed at a workplace: walk there, stay, run the registered WorkplaceTick (with its MoveUnitTo walks).</summary>
    void WorkStep(Unit u, UnitBrain b, double dt)
    {
        var wp = Buildings.Get(u.Target);
        var def = BuildingDatabase.Get(wp?.Def);
        if (wp == null || def == null || wp.Construction != null || def.WorkerSlots <= 0 || DefenseRules.Wrecked(wp)) // 0.36: below 20 % nobody works there
        {
            GiveUp(u, wp == null ? OrderReasons.NoPlaces : wp.Construction != null ? OrderReasons.Unfinished : OrderReasons.Broken);
            return;
        }
        var st = JobOf(u);
        var f = wp.GetFootprint(def);
        if (ShopToolTrip(u, b, wp, dt)) return; // 0.45: on the way for a hammer (GameAuthority.ShopTools45.cs)
        if (!st.AtWork)
        {
            var way = WalkToDoor(u, b, wp, f, dt); // 0.39: to the entrance (GameAuthority.Entrances.cs)
            if (way == WalkResult.Arrived)
            {
                st.AtWork = true;
                StopWalking(b);
            }
            else
            {
                if (way == WalkResult.Failed)
                {
                    // 0.38: no way there (e.g. a worker shut in by a mine's rock fill): the board offers this workplace to the
                    // others for a while. Before, the unreachable worker took the place again on every scan (always first in
                    // the queue) and failed at once, so a reachable worker standing next to it never got it.
                    NoWayTo(u, wp.Id);
                    GiveUp(u, OrderReasons.NoWay);
                }
                return;
            }
        }
        if (RulePaused(u.Team, def.Id)) // an if-then rule of the player
        {
            u.Activity = UnitActivity.Idle;
            SetWaitReason(u, IntelligenceRules.TextPaused);
            return;
        }
        if (!u.Auto && DrillEmpty(wp, def)) // 0.46: sent there by the player: stays and says why
        {
            u.Activity = UnitActivity.Idle;
            SetWaitReason(u, DrillRules.TextEmpty);
            return;
        }
        if (WorkplaceBlocked(wp, def))
        {
            StoreBlocked(u); // 0.15: automatic workers find other work, player-placed ones rest
            return;
        }
        if (WaitsForPower(u, wp, def, st)) return; // 0.46: required power (GameAuthority.Power46.cs)
        if (StartShopToolTrip(u, b, wp)) return; // 0.45
        if (st.HasMove)
        {
            if (Walk(u, b, st.MoveX, st.MoveZ, 0.3, dt) != WalkResult.Walking) st.HasMove = false;
        }
        else
        {
            u.Activity = UnitActivity.Work;
            if (f.DistanceTo(u.X, u.Z) <= UnitRules.BuildingReach + 0.5) Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
        }
        if (_workplaceTicks.TryGetValue(def.Id, out var tick)) tick(this, u, wp, dt);
        WorkWaitReason(u, wp, def, st); // 0.36: idle at a workplace without material (GameAuthority.WaitReasons.cs)
        SleepAfterWork(u, st, def); // 0.34: waiting long (or at night) → home to sleep (GameAuthority.Sleep.cs)
    }

    /// <summary>Carry job: fetch Want from Source (or the stockpile at the nearest drop-off), bring it to Target (or the store).</summary>
    void CarryStep(Unit u, UnitBrain b, double dt)
    {
        if (u.CarryCount <= 0 || u.Carry == null)
        {
            if (u.PorterAt != 0 && u.Want == null)
            {
                PorterWaitStep(u, b, dt); // sent to a building, nothing to carry right now (GameAuthority.Transport.cs)
                return;
            }
            if (CartErrand(u, b, dt)) return; // 0.45: a handcart first (GameAuthority.Carts45.cs)
            if (u.CarryCount != 0 || u.Carry != null) { u.Carry = null; u.CarryCount = 0; Mark(u); }
            var dst = u.Target != 0 ? Buildings.Get(u.Target) : null;
            if (u.Target != 0 && dst == null)
            {
                EndCarry(u);
                return;
            }
            bool up = u.Source == 0 && UpgradeFetch(dst, u.Want); // 0.36: reserved upgrade materials (GameAuthority.Economy36.cs)
            int want = up ? Math.Min(UpgradeSupplyRules.Waiting(dst, u.Want), CarryCapacityOf(u))
                : dst != null ? Math.Clamp(InputNeed(dst, u.Want), 0, CarryCapacityOf(u)) : CarryCapacityOf(u);
            if (want <= 0 || string.IsNullOrEmpty(u.Want))
            {
                EndCarry(u);
                return;
            }
            Building src = u.Source != 0 ? Buildings.Get(u.Source) : StoreFor(u, dst); // 0.43: the store the board scored (GameAuthority.Workers43.cs)
            if (src == null)
            {
                EndCarry(u);
                return;
            }
            var f = src.GetFootprint();
            var way = WalkToDoor(u, b, src, f, dt); // 0.39: at the entrance side
            if (way != WalkResult.Arrived)
            {
                b.Handled = false;
                if (way == WalkResult.Failed)
                {
                    NoWayTo(u, src.Id); // 0.43: not this source again for a while
                    SetIdle(u);
                }
                return;
            }
            StopWalking(b);
            Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
            if (u.Source == 0 && TakeCart(u)) return; // 0.45: the next step loads the cart
            if (u.Source == 0 && StoreHandlingWait(u, b, src, want, false)) return; // 0.36: taking out takes time per item
            int got;
            if (up) got = TakeUpgradeMaterial(dst, u.Want, want);
            else if (u.Source == 0)
            {
                var (key, _) = StorageKey(u.Want);
                if (dst != null) want = Math.Min(want, StockFor(dst, u.Want)); // 0.39: the wood reserve of a Schmelze or Köhlerei stays
                got = key == u.Want && want > 0 ? Village?.Take(u.Team, key, want) ?? 0 : 0;
                if (got > 0) SyncVillage(u.Team, key);
            }
            else got = ExtractFrom(src, it => it == u.Want, want).Count;
            if (got <= 0)
            {
                EndCarry(u);
                return;
            }
            {
                u.Carry = u.Want;
                u.CarryCount = got;
                u.Delivering = true;
                Mark(u);
            }
            if (u.Source != 0) GoodsCarried?.Invoke(u, src, u.Carry, got, true);
            return;
        }
        if (u.Target == 0)
        {
            if (DeliverStep(u, b, dt)) EndCarry(u);
            return;
        }
        var target = Buildings.Get(u.Target);
        if (target == null)
        {
            { u.Target = 0; Mark(u); } // the rest goes to the store
            return;
        }
        var tf = target.GetFootprint();
        var to = WalkToDoor(u, b, target, tf, dt); // 0.39: at the entrance side
        if (to != WalkResult.Arrived)
        {
            if (to == WalkResult.Failed)
            {
                NoWayTo(u, target.Id); // 0.43
                { u.Target = 0; Mark(u); }
            }
            return;
        }
        StopWalking(b);
        u.Activity = UnitActivity.Idle;
        Face(u, tf.CenterX - u.X, tf.CenterZ - u.Z);
        int put = DeliverUpgradeMaterial(target, u.Carry, u.CarryCount); // 0.36: materials of a running upgrade first
        if (put < u.CarryCount) put += InsertInto(target, u.Carry, u.CarryCount - put);
        if (put > 0) GoodsCarried?.Invoke(u, target, u.Carry, put, false);
        {
            u.CarryCount -= Math.Clamp(put, 0, u.CarryCount);
            if (u.CarryCount <= 0)
            {
                u.Carry = null;
                u.CarryCount = 0;
                u.Delivering = false;
            }
            else u.Target = 0; // the building is full: the rest goes to the store
            Mark(u);
        }
        if (u.CarryCount == 0) EndCarry(u);
    }

    /// <summary>How many of an input item a production building still wants (its "inputs" amount minus what it holds).</summary>
    int InputNeed(Building b, string item)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (def?.Inputs == null || item == null || !InputWanted(b, item)) return 0; // 0.36: switched off
        int want = 0;
        foreach (var c in def.Inputs)
            if (c?.Item == item) want += c.Amount;
        return Math.Max(0, want - StoredCount(b, item));
    }


    /// <summary>Workers on a node (gatherers prefer free nodes); the count is shared with the unit simulation (GameAuthority.UnitSim.cs, recounted four times a second).</summary>
    int NodeClaims(ResourceId id) => NodeClaims(id, null);

    // ---------------------------------------------------------------- the board

    /// <summary>Called at the start of TickUnits: advances JobTime and every ScanInterval gives queued idle workers a job.</summary>
    void TickJobs(double dt)
    {
        JobTime += dt;
        if (!ReferenceEquals(_jobsPrimedFor, Units)) PrimeJobs();
        CountJobLogic(); // 0.15 (GameAuthority.JobLogic.cs)
        _jobScan += dt;
        if (_jobScan >= JobRules.ScanInterval && (_jobQueue.Count > 0 || _jobFast.Count > 0))
        {
            _jobScan = 0;
            _scanBoards = null;
            _scanBoardsAt = JobTime;
            _scanBudget = JobRules.ScanBudgetFor(_jobQueue.Count); // 0.19: a share of a long queue
            _scanLeft = Math.Min(_jobQueue.Count, _scanBudget);
        }
        int perTick = Math.Max(1, (int)Math.Ceiling(JobRules.ScanBudget * dt / JobRules.ScanInterval));
        if (_jobFast.Count > 0) TickJobFast(perTick); // 0.15: workers blocked by a full store first
        if (_scanLeft <= 0) return;
        // 0.12 many units: the scan's workers are spread over the ticks until the next scan (one
        // board per scan as before), so a big backlog of idle workers gives no spikes.
        int n = Math.Min(_scanLeft, Math.Max(perTick, (int)Math.Ceiling(Math.Max(_scanBudget, JobRules.ScanBudget) * dt / JobRules.ScanInterval)));
        _scanLeft -= n;
        for (int i = 0; i < n && _jobQueue.Count > 0; i++)
        {
            // 0.19: box for big scans (never below the old 64-per-scan pace); the rest goes on next tick.
            // 0.37: a count of workers per tick (JobRules.ScanTickChecks), not milliseconds: deterministic under load.
            if (i >= Math.Max(perTick, JobRules.ScanTickChecks))
            {
                _scanLeft += n - i;
                break;
            }
            long id = _jobQueue.Dequeue();
            var u = Units.Get(id);
            if (u == null)
            {
                _jobStates.Remove(id);
                continue;
            }
            var st = JobOf(u);
            if (u.Order != UnitOrder.Idle)
            {
                st.Queued = false;
                continue;
            }
            bool night = NightHoldsIdle(u); // 0.44 Feierabend: at night only building work (GameAuthority.NightRest44.cs)
            if (night && !NightWorkOpen(u))
            {
                _jobQueue.Enqueue(id);
                continue;
            }
            if (JobDue(u, st)) // 0.15: resting idle units also when construction work is open
            {
                UnitStats.BoardChecks++; // 0.19
                if (TryBoard(u))
                {
                    st.Queued = false;
                    st.IdleReason = null; // 0.36
                    continue;
                }
                if (night) // he sleeps on: no reason to name
                {
                    st.NextCheck = JobTime + JobRules.RecheckSeconds(u.Id, JobTime);
                    _jobQueue.Enqueue(id);
                    continue;
                }
                st.IdleReason = IdleReason(u, _scanBoards != null && _scanBoards.TryGetValue(u.Team, out var ib) ? ib : null); // 0.36 worker status
                // 0.15: after a job blocked by a full store (or with a load the store cannot take) it rests 30–60 s.
                if (st.Blocked || (u.CarryCount > 0 && u.Carry != null && FreeOf(u.Team, u.Carry, fresh: false) <= 0)) RestIdle(u, st);
                else st.NextCheck = JobTime + (u.Porter != 0 ? TransportRules.ScanSeconds : JobRules.RecheckSeconds(u.Id, JobTime));
            }
            _jobQueue.Enqueue(id);
        }
    }

    Dictionary<int, JobBoard> _scanBoards;
    double _scanBoardsAt;
    int _scanLeft;
    int _scanBudget = JobRules.ScanBudget;

    sealed class OpenJob
    {
        public JobCategory Cat;
        public UnitOrder Order;
        public long Target, Source;
        public string Item;
        public string Tag;
        public double X, Z;
        public int Slots;
        public double Urgency;
        /// <summary>0.13: lowest priority of this job whatever its category says (wells: JobRules.WellMinPriority).</summary>
        public int MinPriority;
        /// <summary>0.36: score factor of the building's priority (BuildingPriorityRules.Factor).</summary>
        public double Boost = 1;
        /// <summary>0.36: fetch reserved upgrade materials from a store to the building (UpgradeWait).</summary>
        public bool Up;
        // 0.12 many units: worked out once per board instead of for every worker (see Prepare).
        public int Taken;
        /// <summary>0.45: goods to carry (0 = no carrier job) and what the carriers already on it take (ExpectedLoad: handcarts).</summary>
        public int Amount, TakenLoad;
        /// <summary>Nobody more is needed.</summary>
        public bool Full(int slots) => Taken >= slots || Amount > 0 && TakenLoad >= Amount;
        public bool Blocked;
        public double StoreDistance;
        public Building StoreDrop;
    }

    sealed class JobBoard
    {
        public int Team;
        public readonly int[] Priority = new int[JobRules.CategoryCount];
        public bool AnyPriority;
        /// <summary>The team's level, its carriers now and how many it may have (GameAuthority.Transport.cs).</summary>
        public int Level, Porters, PorterQuota;
        /// <summary>The number of carriers is fixed by the player: they stay carriers.</summary>
        public bool PortersFixed;
        /// <summary>0.43: items one worker of the team carries (with research): carrier places of a job are counted in it.</summary>
        public int Carry = UnitRules.CarryCapacity;
        /// <summary>0.45: the same with a handcart; carts in the stock nobody is on his way to.</summary>
        public int CartCarry = UnitRules.CarryCapacity, Carts;
        /// <summary>0.45: what the carriers on a job take (key as Taken).</summary>
        public readonly Dictionary<(long, string), int> Loads = new();
        /// <summary>Least and most workers per category by the if-then rules (-1 = none).</summary>
        public readonly int[] Least = new int[JobRules.CategoryCount], Most = new int[JobRules.CategoryCount];
        /// <summary>0.17: the team has squads (level 4 rules).</summary>
        public bool Squads;
        public readonly int[] InCategory = new int[JobRules.CategoryCount];
        public readonly List<Building> DropOffs = new();
        /// <summary>Footprints of DropOffs (same order; 0.12 many units: no def lookup per distance).</summary>
        public readonly List<Footprint> DropFeet = new();
        /// <summary>Cell size of DropGrid (larger than HaulRadius plus half a building).</summary>
        public const double DropCell = 64;
        public Dictionary<(int, int), List<int>> DropGrid;
        public readonly List<OpenJob> Jobs = new();
        public readonly Dictionary<(long, string), int> Taken = new();
        /// <summary>Output stocks of production buildings by item (sources of inputs).</summary>
        public readonly Dictionary<string, List<(Building B, int Count)>> Outputs = new();
        public readonly Dictionary<ResourceId, int> Claims = new();
        public readonly Dictionary<(long, ResourceKind), List<(ResourceId Id, NodeFacts F)>> NodesNear = new();
        /// <summary>0.15: automatic gatherers per ResourceKind (not resting), plus those this board sent.</summary>
        public readonly int[] Gathering = new int[8];
        /// <summary>0.36: trees per woodcutter hut area (GameAuthority.WoodcutterAreas.cs) and "the huts have no tree left".</summary>
        public readonly Dictionary<(double, double), List<(ResourceId Id, NodeFacts F)>> HutTrees = new();
        public bool HutsNoTree;
        /// <summary>Why workers it finds nothing for stay idle (worked out on demand).</summary>
        public string IdleWhy;
        /// <summary>0.49: there is work that goes on at night (worked out on demand).</summary>
        public bool? NightWork;
        /// <summary>0.39: open marked nodes with free places, their bounds, places left, workers that compared them (GameAuthority.ClearMarks.cs).</summary>
        public readonly List<ClearTarget> Marks = new();
        public double MarkX0 = double.MaxValue, MarkX1 = double.MinValue, MarkZ0 = double.MaxValue, MarkZ1 = double.MinValue;
        public int MarkSlots, MarkChecks;
    }

    JobBoard BuildBoard(int team)
    {
        var board = new JobBoard { Team = team };
        for (int c = 0; c < JobRules.CategoryCount; c++)
        {
            board.Priority[c] = JobPriority(team, (JobCategory)c);
            board.AnyPriority |= board.Priority[c] > 0;
            board.Least[c] = LimitOf(team, (JobCategory)c, least: true);
            board.Most[c] = LimitOf(team, (JobCategory)c, least: false);
            if (board.Least[c] > 0 && board.Priority[c] <= 0) board.AnyPriority = true;
        }
        board.Squads = TeamHasSquads(team); // 0.17: squads work even with every priority off (GameAuthority.Intelligence.cs)
        if (!board.AnyPriority && !board.Squads) return board;
        board.Level = IntelligenceOf(team);
        board.Carry = WorkerCarryCapacity(team); // 0.43: not the base load (10) after "worker.carry" research
        board.CartCarry = CartCapacity(team, true); // 0.45
        board.Carts = CartsUnlocked(team) ? Village?.Count(team, CartRules.Item) ?? 0 : 0;
        int workers = 0;
        foreach (var o in Units.All)
        {
            if (o.Team != team) continue;
            if (board.Carts > 0 && _brains.TryGetValue(o.Id, out var obr) && obr.CartPlan) board.Carts--;
            if (o.Kind == UnitRules.Worker && IntelligenceRules.UsesBoard(WorkerLevel(o)))
            {
                workers++;
                if (o.Porter != 0) board.Porters++;
            }
            if (o.Order == UnitOrder.Idle) continue;
            if (JobRules.CategoryOf(o, BuildingDefOf) is { } cat) board.InCategory[(int)cat]++;
            switch (o.Order)
            {
                case UnitOrder.Build: Take(board, o.Target, "build"); break;
                case UnitOrder.Work:
                    Take(board, o.Target, "work");
                    if (o.Node is { } hn) board.Claims[hn] = board.Claims.GetValueOrDefault(hn) + 1; // a woodcutter hut's worker
                    break;
                case UnitOrder.Haul: Take(board, o.Target, "pile", ExpectedLoad(board, o)); break;
                case UnitOrder.Carry:
                    if (o.Want == null) break; // an ordered carrier waiting at his building
                    if (o.Target != 0) Take(board, o.Target, o.Want, ExpectedLoad(board, o));
                    else Take(board, o.Source, "out:" + o.Want, ExpectedLoad(board, o));
                    break;
                case UnitOrder.Gather:
                    if (o.Node is { } n) board.Claims[n] = board.Claims.GetValueOrDefault(n) + 1;
                    if (o.Auto && !o.Resting && (int)o.GatherKind < board.Gathering.Length) board.Gathering[(int)o.GatherKind]++;
                    break;
            }
        }
        TakeDrones(board); // 0.46: what drones carry and build already (GameAuthority.DroneJobs46.cs)
        board.PorterQuota = PorterQuota(team, workers);
        board.PortersFixed = Village?.RulesOf(team)?.Porters != null;
        foreach (var b in Buildings.All)
        {
            if (VillageRules.TeamOf(b) != team) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (def == null) continue;
            var f = b.GetFootprint(def);
            bool paused = RulePaused(team, b.Def); // a rule of the player: nobody works there or brings material
            if (SiteCheck(b))
            {
                board.Jobs.Add(new OpenJob { Cat = JobCategory.Build, Order = UnitOrder.Build, Target = b.Id, Tag = "build", X = f.CenterX, Z = f.CenterZ, Slots = JobRules.SiteWorkers(def), Urgency = 0.5 });
                continue;
            }
            if (b.Construction != null) continue;
            if (RepairJobOpen(b)) // 0.14: repair a damaged building ("Bauen"; GameAuthority.Defense.cs)
                board.Jobs.Add(new OpenJob { Cat = JobCategory.Build, Order = UnitOrder.Build, Target = b.Id, Tag = "build", X = f.CenterX, Z = f.CenterZ, Slots = 2, Urgency = 1 - DefenseRules.Fraction(b) });
            if (DefenseRules.Wrecked(b)) // 0.36: below 20 % only the repair (and a tear-down) is open
            {
                if (DemolishJobOpen(b))
                    board.Jobs.Add(new OpenJob { Cat = JobCategory.Build, Order = UnitOrder.Build, Target = b.Id, Tag = "build", X = f.CenterX, Z = f.CenterZ, Slots = UpgradeRules.Builders, Urgency = 0.55 });
                continue;
            }
            if (DropOffCheck(b))
            {
                board.DropOffs.Add(b);
                board.DropFeet.Add(f);
            }
            if (DemolishJobOpen(b)) // 0.34: a tear-down is worked like a site ("Bauen"; GameAuthority.Demolish.cs)
                board.Jobs.Add(new OpenJob { Cat = JobCategory.Build, Order = UnitOrder.Build, Target = b.Id, Tag = "build", X = f.CenterX, Z = f.CenterZ, Slots = UpgradeRules.Builders, Urgency = 0.55 });
            else if (UpgradeJobOpen(b)) // 0.15: a running upgrade is built like a site ("Bauen"; GameAuthority.Upgrades.cs)
                board.Jobs.Add(new OpenJob { Cat = JobCategory.Build, Order = UnitOrder.Build, Target = b.Id, Tag = "build", X = f.CenterX, Z = f.CenterZ, Slots = UpgradeRules.BuildersOf(def), Urgency = 0.6 });
            else if (UpgradeRunning(b) && !UpgradeWaits(b) && b.UpgradeWait != null) // 0.36: reserved materials go from a store to the building (GameAuthority.Economy36.cs)
                foreach (var (item, n) in b.UpgradeWait)
                    if (n > 0)
                        board.Jobs.Add(new OpenJob { Cat = JobCategory.Transport, Order = UnitOrder.Carry, Target = b.Id, Item = item, Tag = item, X = f.CenterX, Z = f.CenterZ,
                            Amount = n, Slots = (n + board.Carry - 1) / board.Carry, Urgency = 1, Up = true, Boost = BuildingPriorityRules.Factor(b) });
            if (def.WorkerSlots > 0 && !paused && !DefenseRules.IsTower(def)) // 0.34: only Bogenschützen garrison towers (GameAuthority.TroopControl.cs)
                board.Jobs.Add(new OpenJob { Cat = JobRules.CategoryOf(def), Order = UnitOrder.Work, Target = b.Id, Tag = "work", X = f.CenterX, Z = f.CenterZ, Slots = TowerRules.CrewSlots(b, def), Urgency = 0.8, // 0.31: crew limit
                    Boost = BuildingPriorityRules.Factor(b), // 0.36: building priority
                    MinPriority = JobRules.WorkPriority(def.Id, 0, true) }); // 0.13: wells always at least "Niedrig"
            if (def.Inputs != null && !paused)
                foreach (var input in def.Inputs)
                {
                    if (input == null || input.Amount <= 0 || string.IsNullOrEmpty(input.Item)) continue;
                    if (!InputWanted(b, input.Item)) continue; // 0.36: switched off in the building (GameAuthority.Economy36.cs)
                    int have = StoredCount(b, input.Item);
                    if (!TransportRules.InputWanted(b, input.Item, have, input.Amount, board.Level)) continue;
                    int need = input.Amount - have;
                    board.Jobs.Add(new OpenJob
                    {
                        Cat = JobCategory.Transport, Order = UnitOrder.Carry, Target = b.Id, Item = input.Item, Tag = input.Item,
                        X = f.CenterX, Z = f.CenterZ, Amount = need, Slots = (need + board.Carry - 1) / board.Carry,
                        Urgency = 1.0 - (double)have / input.Amount, Boost = BuildingPriorityRules.Factor(b), // 0.36
                    });
                }
            if (def.StorageSlots > 0 && b.Storage != null && (def.WorkerSlots > 0 || def.Inputs != null))
            {
                var outputs = new Dictionary<string, int>();
                foreach (var s in b.Storage)
                    if (s != null && s.Count > 0 && TransportRules.IsOutput(b, def, s.Item)) // switched-off fuel goes back too
                        outputs[s.Item] = outputs.GetValueOrDefault(s.Item) + s.Count;
                foreach (var (item, count) in outputs)
                {
                    if (!board.Outputs.TryGetValue(item, out var list)) board.Outputs[item] = list = new List<(Building, int)>();
                    list.Add((b, count));
                    if (!TransportRules.OutputReady(b, def, item, count, board.Level) || !VillageRules.CanBringIn(item)) continue;
                    board.Jobs.Add(new OpenJob
                    {
                        Cat = JobCategory.Transport, Order = UnitOrder.Carry, Source = b.Id, Item = item, Tag = "out:" + item,
                        X = f.CenterX, Z = f.CenterZ, Amount = count, Slots = Math.Min(4, (count + board.Carry - 1) / board.Carry),
                        Urgency = TransportRules.Applies(def) ? Math.Min(1.0, count / (double)TransportRules.OutputCap(b, def)) : 0.5, Boost = BuildingPriorityRules.Factor(b),
                    });
                }
            }
        }
        if (board.DropOffs.Count > 0 && board.Priority[(int)JobCategory.Transport] > 0)
        {
            var room = new Dictionary<string, int>(); // 0.32: free room per item, once per board
            foreach (var pile in Piles.All)
            {
                if (pile.Items == null || pile.Items.Count == 0) continue;
                // 0.40: a pile with a tool or a piece of loot in it is cleared of everything the store takes (it was left whole).
                int goods = 0;
                foreach (var e in pile.Items)
                    if (e != null && e.Count > 0 && VillageRules.CanDeposit(e.Item)) goods = (int)Math.Min(1_000_000L, (long)goods + e.Count);
                if (goods == 0 || !DropOffWithin(board, pile.X, pile.Z, JobRules.HaulRadius)) continue;
                // 0.32 (playtest "no saplings anywhere"): haul what has room, saplings first. Before, the job always named the
                // pile's first item (the sticks of a felled tree): once the sticks were full every felling pile was blocked
                // and the saplings in it never reached the store, so foresters had nothing to plant.
                string item = PileHaulItem(board.Team, pile, room);
                board.Jobs.Add(new OpenJob { Cat = JobCategory.Transport, Order = UnitOrder.Haul, Target = pile.Id, Tag = "pile", Item = item ?? pile.Items[0].Item, X = pile.X, Z = pile.Z,
                    Amount = goods, Slots = Math.Clamp((goods + board.Carry - 1) / board.Carry, 1, PileCarriers), // 0.40: merged piles are big: several carriers
                    Urgency = item != null && ForestryRules.IsSapling(item) ? JobRules.SaplingHaulUrgency : 0.2 });
            }
        }
        ClearBoard(board); // 0.39 marked trees and rocks
        Prepare(board);
        return board;
    }

    /// <summary>
    /// 0.32: the item of a pile a carrier takes: a sapling if the store has room for it, else the first item with room;
    /// null if nothing in it fits. <paramref name="room"/> caches the free room per item (null = ask each time).
    /// </summary>
    string PileHaulItem(int team, ItemPile pile, Dictionary<string, int> room = null)
    {
        string first = null;
        foreach (var e in pile.Items)
        {
            if (e == null || e.Count <= 0 || string.IsNullOrEmpty(e.Item) || !VillageRules.CanDeposit(e.Item)) continue; // 0.40
            int free;
            if (room == null) free = FreeOf(team, e.Item, fresh: false);
            else if (!room.TryGetValue(e.Item, out free)) room[e.Item] = free = FreeOf(team, e.Item, fresh: false);
            if (free <= 0) continue;
            if (ForestryRules.IsSapling(e.Item)) return e.Item;
            first ??= e.Item;
        }
        return first;
    }

    /// <summary>
    /// Per job what does not depend on the worker (0.12 many units: a board has thousands of pile jobs):
    /// workers already on it, store full, the drop-off nearest to the building.
    /// </summary>
    void Prepare(JobBoard board)
    {
        foreach (var job in board.Jobs)
        {
            var at = (job.Order == UnitOrder.Carry && job.Source != 0 ? job.Source : job.Target, job.Tag);
            job.Taken = board.Taken.GetValueOrDefault(at);
            job.TakenLoad = board.Loads.GetValueOrDefault(at); // 0.45
            if (job.Order == UnitOrder.Carry && job.Source != 0)
                job.Blocked = FreeOf(board.Team, job.Item, fresh: false) <= 0 || NearestDropOff(board, job.X, job.Z, out job.StoreDistance) == null;
            else if (job.Order == UnitOrder.Carry && job.Up)
                job.StoreDrop = NearestDropOff(board, job.X, job.Z, out job.StoreDistance); // 0.36: reserved, not in the free stock
            else if (job.Order == UnitOrder.Carry)
            {
                var (key, _) = StorageKey(job.Item);
                job.StoreDrop = key == job.Item && (Village?.Count(board.Team, key) ?? 0) > 0 ? NearestDropOff(board, job.X, job.Z, out job.StoreDistance) : null;
            }
            else if (job.Order == UnitOrder.Haul)
                job.Blocked = FreeOf(board.Team, job.Item, fresh: false) <= 0;
            else if (job.Order == UnitOrder.Work && Buildings.Get(job.Target) is { } wb)
            {
                var wd = BuildingDatabase.Get(wb.Def); // 0.15: no worker for a workplace whose products have no room
                job.Blocked = WorkplaceBlocked(wb, wd) || WorkplaceStoreFull(wb, wd) || (wd?.Id == ForestryRules.WoodcutterHut && !HutHasTree(wb));
            }
        }
    }

    /// <summary>A drop-off within <paramref name="radius"/> (at most DropCell) of the point; drop-offs bucketed in DropCell cells (0.12 many units: thousands of piles).</summary>
    static bool DropOffWithin(JobBoard board, double x, double z, double radius)
    {
        if (board.DropGrid == null)
        {
            board.DropGrid = new Dictionary<(int, int), List<int>>();
            for (int i = 0; i < board.DropFeet.Count; i++)
            {
                var key = ((int)Math.Floor(board.DropFeet[i].CenterX / JobBoard.DropCell), (int)Math.Floor(board.DropFeet[i].CenterZ / JobBoard.DropCell));
                if (!board.DropGrid.TryGetValue(key, out var list)) board.DropGrid[key] = list = new List<int>();
                list.Add(i);
            }
        }
        int cx = (int)Math.Floor(x / JobBoard.DropCell), cz = (int)Math.Floor(z / JobBoard.DropCell);
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
            if (board.DropGrid.TryGetValue((cx + dx, cz + dz), out var list))
                foreach (int i in list)
                    if (board.DropFeet[i].DistanceTo(x, z) <= radius) return true;
        return false;
    }

    static void Take(JobBoard board, long id, string tag, int load = 0)
    {
        board.Taken[(id, tag)] = board.Taken.GetValueOrDefault((id, tag)) + 1;
        if (load > 0) board.Loads[(id, tag)] = board.Loads.GetValueOrDefault((id, tag)) + load;
    }

    static Building NearestDropOff(JobBoard board, double x, double z, out double distance)
    {
        Building best = null;
        distance = double.MaxValue;
        for (int i = 0; i < board.DropOffs.Count; i++)
        {
            double d = board.DropFeet[i].DistanceTo(x, z);
            if (d < distance)
            {
                distance = d;
                best = board.DropOffs[i];
            }
        }
        return best;
    }

    /// <summary>The best open job for an idle worker (highest JobRules.Score); false if none fits.</summary>
    bool TryAssign(Unit u, JobBoard board)
    {
        // 0.15: a load the store takes now goes there first (nothing a worker carries is dropped).
        if (u.CarryCount > 0 && u.Carry != null && board.DropOffs.Count > 0 && FreeOf(u.Team, u.Carry, fresh: false) > 0)
        {
            Reset(u, UnitOrder.Carry);
            u.Want = u.Carry;
            u.Delivering = true;
            Assigned(u, board, JobCategory.Transport);
            return true;
        }
        OpenJob best = null;
        double bestScore = 0;
        long bestSource = 0;
        bool loaded = u.CarryCount > 0 && u.Carry != null;
        double reach = ReachOf(u); // 0.46: level 5 (GameAuthority.Network46.cs)
        int squad = SquadCategoryOf(u); // 0.17: a squad member prefers its category (GameAuthority.Intelligence.cs)
        // Goods are carried by carriers only; an idle worker may become one while the village has too few of them.
        bool porter = u.Porter != 0, mayCarry = porter || board.Porters < board.PorterQuota || squad == (int)JobCategory.Transport;
        bool starves = Starves(u); // 0.49: only work that brings food (GameAuthority.Famine49.cs)
        bool night = NightHoldsIdle(u); // 0.49: only building work (GameAuthority.NightRest44.cs)
        ClearHindrances(); // 0.49: why he gets none of the open jobs (GameAuthority.IdleWhy49.cs)
        foreach (var job in board.Jobs)
        {
            bool goods = job.Cat == JobCategory.Transport;
            if (porter && !goods) continue;
            if (starves && !FeedingJob(job) || night && !NightJob(job)) continue;
            int pr = Wanted(board, job.Cat, Math.Max(board.Priority[(int)job.Cat], job.MinPriority), out double least);
            if (squad == (int)job.Cat) pr = Math.Max(pr, JobRules.VeryHigh);
            // Hands must be free for carry jobs; 0.15: except bringing the load itself to a building that needs it.
            bool bringLoad = loaded && job.Order == UnitOrder.Carry && job.Source == 0 && job.Item == u.Carry && !job.Up; // 0.36: reserved materials come from the store
            if (job.Order == UnitOrder.Carry && loaded && !bringLoad) continue;
            bool carriersEnough = goods && !mayCarry && !bringLoad;
            // 0.15: idle workers help on a site beyond its slots (JobRules.SiteWorkersWhenIdle), with a lower score.
            int slots = job.Order == UnitOrder.Build ? JobRules.SiteWorkersWhenIdle(job.Slots) : job.Slots;
            if (pr <= 0 || job.Blocked || job.Full(slots)) continue;
            if (carriersEnough)
            {
                if (job.Source != 0 || job.StoreDrop != null) Hindered(Hindrance.Carriers, job); // not: the item is missing anyway
                continue;
            }
            if (_kickCooldown.Count > 0 && JobBlockedFor(u, job)) // 0.33: kicked from this tower a moment ago; 0.43: no way there (every job kind)
            {
                if (FoundNoWay(u)) Hindered(Hindrance.NoWay, job);
                continue;
            }
            if (_danger.Count > 0 && DangerAt(board.Team, job.X, job.Z)) // 0.36: nobody walks back into a danger
            {
                Hindered(Hindrance.Danger, job);
                continue;
            }
            double d;
            long source = 0;
            if (bringLoad) d = Dist(u.X, u.Z, job.X, job.Z);
            else if (job.Order == UnitOrder.Carry && job.Source != 0)
            {
                // Output to the store.
                d = Dist(u.X, u.Z, job.X, job.Z) + job.StoreDistance;
            }
            else if (job.Order == UnitOrder.Carry)
            {
                // Input: from the stockpile (at the drop-off nearest to the building) or another building's output.
                d = double.MaxValue;
                if (job.StoreDrop is { } drop) // 0.43: CarryStep fetches from this store too (StoreFor)
                {
                    double storeDistance = job.StoreDistance;
                    // 0.43 fix: no way to the nearest store a moment ago: the next store (as StoreFor picks it), not no stock at all.
                    if (KickedFrom(u.Id, drop.Id) && (drop = StoreFor(u, Buildings.Get(job.Target))) != null)
                        storeDistance = drop.GetFootprint().DistanceTo(job.X, job.Z);
                    if (drop != null)
                    {
                        var df = drop.GetFootprint();
                        d = Dist(u.X, u.Z, df.CenterX, df.CenterZ) + storeDistance;
                        source = 0;
                    }
                }
                if (!job.Up && board.Outputs.TryGetValue(job.Item, out var sources))
                    foreach (var (sb, count) in sources)
                    {
                        if (count <= 0 || sb.Id == job.Target || KickedFrom(u.Id, sb.Id)) continue;
                        var sf = sb.GetFootprint();
                        double dd = Dist(u.X, u.Z, sf.CenterX, sf.CenterZ) + Dist(sf.CenterX, sf.CenterZ, job.X, job.Z);
                        if (dd < d)
                        {
                            d = dd;
                            source = sb.Id;
                        }
                    }
                if (d > (porter ? JobRules.MaxJobDistance : JobRules.MaxCarryDistance) * reach)
                {
                    if (d < double.MaxValue) Hindered(Hindrance.TooFar, job, d);
                    continue;
                }
            }
            else d = Dist(u.X, u.Z, job.X, job.Z);
            if (d > JobRules.MaxJobDistance * reach) // far-away idle workers do not walk across the map for a job
            {
                Hindered(Hindrance.TooFar, job, d);
                continue;
            }
            double score = JobRules.Score(pr, job.Urgency, d, board.InCategory[(int)job.Cat]) * SquadFactor(squad, job.Cat) * job.Boost * least; // 0.36: building priority
            if (job.Taken >= job.Slots) score *= 0.5; // 0.15: an extra builder
            if (bringLoad) source = -1; // marker: no fetching, the load goes straight to the building
            if (score > bestScore && WayExtra(u, job, source) is > 0 and var extra) // around a river or cliff (GameAuthority.Routes.cs)
            {
                if (d + extra > JobRules.MaxJobWay)
                {
                    Hindered(Hindrance.Detour, job, d + extra);
                    continue;
                }
                score *= JobRules.Score(pr, job.Urgency, d + extra, 0) / JobRules.Score(pr, job.Urgency, d, 0);
            }
            if (score > bestScore)
            {
                bestScore = score;
                best = job;
                bestSource = source;
            }
        }
        // Gathering around the drop-off nearest to the worker.
        (ResourceId Id, NodeFacts F)? bestNode = null;
        JobCategory nodeCat = JobCategory.Wood;
        if (board.DropOffs.Count > 0 && !porter && !starves && !night)
            foreach (var (kind, cat) in new[] { (ResourceKind.Tree, JobCategory.Wood), (ResourceKind.Rock, JobCategory.Stone) })
            {
                int pr = Wanted(board, cat, board.Priority[(int)cat], out double least);
                if (squad == (int)cat) pr = Math.Max(pr, JobRules.VeryHigh); // 0.17
                if (pr <= 0) continue;
                var drop = NearestDropOff(board, u.X, u.Z, out _);
                var node = kind == ResourceKind.Tree && HasWoodcutterHut(board.Team) ? HutTree(board, u) : GatherNode(board, drop, kind, u); // 0.36: woodcutter huts limit the region
                if (node == null || GatherFull(u, node.Value.F.Def, fresh: false)) continue;
                if (!GatherWanted(board, u, kind, node.Value.F.Def)) continue; // 0.15: demand-driven
                double score = JobRules.Score(pr, 0, Dist(u.X, u.Z, node.Value.F.X, node.Value.F.Z), board.InCategory[(int)cat]) * SquadFactor(squad, cat) * least;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = null;
                    bestNode = node;
                    nodeCat = cat;
                }
            }
        if (!porter && !starves && !night && BestMark(board, u, squad, out double markScore) is { } marked && markScore > bestScore) // 0.39 marked trees and rocks
        {
            AssignMark(u, board, marked);
            return true;
        }
        if (bestNode is { } bn)
        {
            Reset(u, UnitOrder.Gather);
            u.Node = bn.Id;
            u.GatherKind = bn.Id.Kind;
            u.GoalX = u.AnchorX = bn.F.X;
            u.GoalZ = u.AnchorZ = bn.F.Z;
            if (u.Carry != null && !CarriesYieldOf(u, bn.F.Def)) u.Delivering = true;
            board.Claims[bn.Id] = board.Claims.GetValueOrDefault(bn.Id) + 1;
            board.Gathering[(int)bn.Id.Kind]++; // 0.15: reserves a load of room
            Assigned(u, board, nodeCat);
            return true;
        }
        if (best == null)
        {
            JobOf(u).Hindrance = HindranceText(); // 0.49
            if (u.Porter != TransportRules.VillagePorter || board.PortersFixed || JobTime - JobOf(u).PorterIdleSince < TransportRules.PorterIdleSeconds) return false;
            SetPorter(u, TransportRules.NoPorter); // nothing to carry for a while: other work again
            board.Porters--;
            return TryAssign(u, board);
        }
        if (best.Order != UnitOrder.Work && bestSource >= 0 && AsksNearer(u, best, bestSource, board, squad)) return AssignAfter(u, board); // 0.46
        if (best.Cat == JobCategory.Transport && bestSource >= 0)
        {
            if (!porter)
            {
                SetPorter(u, TransportRules.VillagePorter);
                board.Porters++;
            }
            JobOf(u).PorterIdleSince = JobTime;
        }
        if (best.Order == UnitOrder.Work && NearerIdle(u, best, squad, best.X, best.Z, 20, 0.6) is { } nearer && !FreeWorkplaceNearer(nearer, best, board))
        {
            Reset(nearer, UnitOrder.Work); // he leaves the queue on his next turn
            nearer.Target = best.Target;
            Employ(nearer, best.Target);
            Take(board, best.Target, best.Tag);
            best.Taken++;
            Assigned(nearer, board, best.Cat);
            return TryAssign(u, board);
        }
        Reset(u, best.Order);
        u.Target = best.Target;
        switch (best.Order)
        {
            case UnitOrder.Work:
                Employ(u, best.Target);
                break;
            case UnitOrder.Haul:
                u.GoalX = best.X;
                u.GoalZ = best.Z;
                if (u.CarryCount > 0) u.Delivering = true;
                break;
            case UnitOrder.Carry:
                u.Source = best.Source != 0 ? best.Source : Math.Max(0, bestSource);
                u.Want = best.Item;
                if (bestSource < 0) u.Delivering = true; // 0.15: brings its own load
                break;
        }
        PlanCart(u, board, best); // 0.45 (GameAuthority.Carts45.cs)
        int load = best.Amount > 0 ? ExpectedLoad(board, u) : 0;
        Take(board, best.Order == UnitOrder.Carry && best.Source != 0 ? best.Source : best.Target, best.Tag, load);
        best.Taken++;
        best.TakenLoad += load;
        Assigned(u, board, best.Cat);
        return true;
    }

    /// <summary>
    /// A workplace is held for long: an idle worker who stands clearly nearer takes it instead of <paramref name="u"/> (null = none).
    /// 0.46: on level 5 every job (GameAuthority.Network46.cs). (x, z) = where the way goes first; at least <paramref name="from"/> m away.
    /// </summary>
    /// <summary>
    /// 0.46 (r46d, tour "weapons"): the hand-over of a workplace must not pull a worker away from a free workplace that is
    /// nearer to him (the new smith beside his Waffenschmiede was sent to a sawmill further away). Then the hand-over is skipped.
    /// </summary>
    bool FreeWorkplaceNearer(Unit o, OpenJob job, JobBoard board)
    {
        double d = Dist(o.X, o.Z, job.X, job.Z);
        foreach (var other in board.Jobs)
        {
            if (other == job || other.Order != UnitOrder.Work || other.Blocked || other.Full(other.Slots)) continue;
            if (Wanted(board, other.Cat, Math.Max(board.Priority[(int)other.Cat], other.MinPriority), out _) <= 0) continue;
            if (Dist(o.X, o.Z, other.X, other.Z) < d) return true;
        }
        return false;
    }

    Unit NearerIdle(Unit u, OpenJob job, int squad, double x, double z, double from, double share)
    {
        double mine = Dist(u.X, u.Z, x, z), bestD = mine * share;
        if (mine < from) return null;
        Unit best = null;
        int looks = 0;
        foreach (long id in _jobQueue)
        {
            if (++looks > 256) break; // a long queue: good enough
            if (Units.Get(id) is not { Order: UnitOrder.Idle, CarryCount: 0 } o || (o.Porter != 0) != (u.Porter != 0) || o.Team != u.Team || o.Kind != UnitRules.Worker || o.BoatTrip != 0) continue;
            double d = Dist(o.X, o.Z, x, z);
            if (d >= bestD || !IntelligenceRules.UsesBoard(WorkerLevel(o)) || SquadCategoryOf(o) != squad) continue;
            if (_jobStates.TryGetValue(id, out var st) && (st.HoldUntil > JobTime || st.PinnedUntil > JobTime)) continue;
            if (KickedFrom(id, job.Target) || WayExtra(o, job, 0) is > 0 || (Starves(o) && !FeedingJob(job))) continue;
            (best, bestD) = (o, d);
        }
        return best;
    }

    /// <summary>The priority of a category with the player's least and most workers: full = 0 (nobody more), too few = first of all (<paramref name="factor"/>).</summary>
    static int Wanted(JobBoard board, JobCategory cat, int priority, out double factor)
    {
        factor = 1;
        int c = (int)cat, n = board.InCategory[c];
        if (cat == JobCategory.Transport) return priority; // the carriers' quota knows the limits
        if (board.Most[c] >= 0 && n >= board.Most[c]) return 0;
        if (n >= board.Least[c]) return priority;
        factor = SquadBoost;
        return JobRules.VeryHigh;
    }

    /// <summary>0.15: the store has room for a load of every gatherer of the node's main yield plus one more (JobRules.GatherWanted).</summary>
    bool GatherWanted(JobBoard board, Unit u, ResourceKind kind, ResourceDef def)
    {
        string main = def?.PerUnit?.Count > 0 ? def.PerUnit[0]?.Item : null;
        if (main == null || !VillageRules.CanDeposit(main)) return true;
        int k = (int)kind;
        return JobRules.GatherWanted(FreeOf(u.Team, main, fresh: false), k < board.Gathering.Length ? board.Gathering[k] : 0, WorkerCarryCapacity(u.Team));
    }

    void Assigned(Unit u, JobBoard board, JobCategory cat)
    {
        u.Auto = true;
        board.InCategory[(int)cat]++;
        _unitsDirty.Add(u.Id);
        JobAssigned?.Invoke(u, cat);
    }

    /// <summary>A node of a kind near a drop-off, nearest first, with fewer than two workers on it.</summary>
    (ResourceId Id, NodeFacts F)? GatherNode(JobBoard board, Building drop, ResourceKind kind, Unit u)
    {
        if (drop == null || Nodes == null) return null;
        if (!board.NodesNear.TryGetValue((drop.Id, kind), out var list))
        {
            var f = drop.GetFootprint();
            list = new List<(ResourceId, NodeFacts)>();
            foreach (var (id, facts) in NodesAround(f.CenterX, f.CenterZ, JobRules.GatherAreaRadius)) // 0.12: cached area lists (GameAuthority.UnitSim.cs)
                if (id.Kind == kind && facts.Def != null && !TreeKinds.IsBush(facts.Def) && !NodeGone(id)) list.Add((id, facts));
            double cx = f.CenterX, cz = f.CenterZ;
            list.Sort((a, b) => Dist(a.F.X, a.F.Z, cx, cz).CompareTo(Dist(b.F.X, b.F.Z, cx, cz)));
            board.NodesNear[(drop.Id, kind)] = list;
        }
        foreach (var n in list)
        {
            if (board.Claims.GetValueOrDefault(n.Id) >= 2 || NodeGone(n.Id)) continue;
            if (u.Carry != null && !CarriesYieldOf(u, n.F.Def)) continue;
            if (kind == ResourceKind.Tree && !TreeAllowed(board.Team, n.F.X, n.F.Z, true)) continue; // 0.36: a gatherer's area is protected
            if (RiseTo(u, n.F.X, n.F.Z) > MaxTargetRise || DangerAt(board.Team, n.F.X, n.F.Z)) continue; // 0.36: not up or down a slope to another level, not into a danger
            if (!WayShort(u, n.F.X, n.F.Z)) continue;
            return n;
        }
        return null;
    }
}
