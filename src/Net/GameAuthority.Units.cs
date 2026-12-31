using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.11 contract between the village (agent V) and the worker units (agent W).
// Agent W owns this file and replaces the stub bodies; agent V only calls these members.
//
// Worker units (roadmap stage 31). The authority owns the UnitStore and runs every worker in
// Tick: walking along NavSearch paths (Godot-free A*, the same rules as the hero: trees, rocks,
// buildings, deep water, steep slopes), chopping and mining with the node rules of the hero
// (WorldChanges.Harvest, StrikeDrops; one unit per StrikeCycle with tool power 1), carrying up to
// UnitRules.CarryCapacity to the nearest drop-off (IsDropOff) and VillageDeposit, working on
// construction sites (AddBuildWork once a second) and hauling piles. Clients see the units through
// UnitUpsertEvent (order, load, target), UnitMovesEvent (positions every UnitSyncInterval) and the
// snapshot; orders arrive as UnitOrderCommand and are checked here (own team, valid target).
//
// 0.12 (many units, docs/PERFORMANCE.md): the units step at a fixed UnitStepRate. Units near a
// player run the full simulation below; units far from every player run a coarse one (same state
// machine, but straight-line walking without paths, batched strikes, one step a second) — see
// GameAuthority.UnitSim.cs, which also holds the path cache, the drop-off cache and the network
// interest areas (clients only hear about units near their player).
public sealed partial class GameAuthority
{
    /// <summary>Seconds between two UnitMovesEvents.</summary>
    public const double UnitSyncInterval = 0.2;
    /// <summary>Path searches started per tick at most (the others wait a tick).</summary>
    const int UnitSearchesPerTick = 3;
    /// <summary>Expansions per unit path search.</summary>
    const int UnitSearchBudget = 8000;
    /// <summary>Weighted A* for workers: in a forest about 7x fewer states for an equally long path (docs/PERFORMANCE.md).</summary>
    const float UnitSearchWeight = 1.3f;
    const double UnitWaypointReach = 0.3;
    /// <summary>0.36: extra path cost of steep walkable ground for units (NavWorld.SlopeCost; at the walking limit a metre costs 4).</summary>
    const float UnitSlopeCost = 3f;

    public const string TextNotYourUnit = "Diese Einheit gehört dir nicht";

    /// <summary>Worker units (the session's store; saved in entities/units.json by the owner of the world).</summary>
    public UnitStore Units { get; set; } = new();
    /// <summary>Accept DebugSpawnWorkersCommand (scripted tests only).</summary>
    public bool AllowDebugCommands { get; set; }

    // Test hooks: replace the village rules for workers (null = IsDropOff, IsConstructionSite, VillageDeposit, AddBuildWork).
    public Func<Building, bool> DropOffOverride { get; set; }
    public Func<Building, bool> ConstructionSiteOverride { get; set; }
    public Func<int, string, int, int> DepositOverride { get; set; }
    public Func<long, double, bool> BuildWorkOverride { get; set; }
    /// <summary>A worker unloaded at a drop-off: unit, item, offered count, accepted count (tests, logs).</summary>
    public event Action<Unit, string, int, int> UnitDeposited;
    /// <summary>A worker added build work to a site: unit, building id, finished (tests, logs).</summary>
    public event Action<Unit, long, bool> UnitBuilt;

    sealed class UnitBrain
    {
        public Unit Unit;
        public List<NavPoint> Path;
        /// <summary>An ordered carrier: the goods he has carried for his building since the order or his last wait.</summary>
        public HashSet<string> PorterServed;
        /// <summary>A path search in progress (runs in slices over several steps).</summary>
        public NavSearch Search;
        public int PathIndex;
        public double GoalX, GoalZ;
        public bool HasGoal;
        public int Tries;
        public double Timer;
        public double Wait;
        public double Stuck;
        public double ProgressX, ProgressZ;
        HashSet<ResourceId> _skip;
        public HashSet<ResourceId> Skip => _skip ??= new HashSet<ResourceId>();
        public bool HasSkip => _skip != null && _skip.Count > 0;
        // 0.12 (GameAuthority.UnitSim.cs): level of detail, caches, network revision.
        /// <summary>Runs the coarse simulation (far from every player).</summary>
        public bool Coarse;
        /// <summary>Coarse: seconds collected until the next coarse step.</summary>
        public double CoarseAcc;
        /// <summary>The next path search skips the path cache (after getting stuck on a cached path).</summary>
        public bool NoCache;
        /// <summary>Node whose facts are cached (coarse steps do not ask the node lookup every time).</summary>
        public ResourceId? FactsId;
        public NodeFacts Facts;
        /// <summary>State revision: counts the changes sent as UnitUpsertEvent (clients catch up when the unit enters their interest area).</summary>
        public int Rev;
        /// <summary>Coarse: the drop-off chosen last (valid while the drop-off list generation is the same).</summary>
        public Building Drop;
        public Footprint DropFoot;
        public int DropGen = -1;
        /// <summary>0.52.1: the shortest distance to <see cref="Drop"/> since it was chosen (CachedDropOff).</summary>
        public double DropNear;
        /// <summary>0.13: JobTime at which a gatherer without a tool looks into the stockpile again (GameAuthority.Tools.cs).</summary>
        public double NextToolCheck;
        /// <summary>0.13: the tool item whose definition is cached (no item lookup per strike cycle).</summary>
        public string ToolItem;
        public ItemDef ToolDef;
        /// <summary>0.15: JobTime at which a hungry worker without food looks into the stockpile again (GameAuthority.WorkerFood.cs).</summary>
        public double NextFoodCheck;
        /// <summary>0.52.1: play seconds since the last drink (-1 = not set yet), and when he looks for water again (GameAuthority.WorkerThirst52.cs).</summary>
        public double SinceDrink = -1, NextDrink;
        /// <summary>0.49: the food trip goes to this building because the store has no food (GameAuthority.Famine49.cs; 0 = to the store).</summary>
        public long FoodAt;
        /// <summary>0.36: the store handling time of the current hand-in/take-out has been waited (StoreHandlingWait).</summary>
        public bool Handled;
        // 0.39 (GameAuthority.Builders39.cs): a builder's load (decision, chosen store) and the site he carries upgrade material to.
        public int LoadPlan;
        public Building LoadStore;
        public long SiteLoad;
        /// <summary>0.40: carries the goods of a tear-down that stood there (GameAuthority.DemolishGoods.cs).</summary>
        public bool Goods;
        public double GoodsX, GoodsZ;
        // 0.36 (agent F, GameAuthority.WaitReasons.cs / WorkerSafety.cs): wait reason renewal, the felling bag to carry
        // away, the length of the path just found (targets behind long detours are skipped).
        public double WaitStamp;
        public string WaitSeen;
        public long HaulPile;
        public double PathLength = -1, PathStraight;
        // Long ways (GameAuthority.Routes.cs): the route, the point it comes to next, the target it was made for; the current leg.
        public LandRoute Way;
        public int WayAt, LegFrom, WayRevision, Detours;
        public double WayX, WayZ, LegX, LegZ;
        /// <summary>0.49: the site an ordered worker goes back to when he has cleared a tree or rock on its ground (GameAuthority.SiteClear49.cs).</summary>
        public long SiteAfter;
        public bool LegLast = true, LegInner, LegKnown;
        // 0.39 (GameAuthority.Entrances.cs): building whose entrance the unit could not reach: it uses the nearest side until then.
        public long SideDoor;
        /// <summary>0.39: JobTime of the worker's open order at the toolmaker (NaN = none).</summary>
        public double ToolOrderAt = double.NaN;
        /// <summary>0.45: seconds worked with the hammer since it last wore (GameAuthority.ShopTools45.cs).</summary>
        public double ShopWear;
        public double SideUntil;
        public int SideTurn;
        /// <summary>0.45 (GameAuthority.Carts45.cs): gets a handcart for his job: at this store first (0 = at the store he fetches the goods from).</summary>
        public bool CartPlan;
        public long CartAt;
        public void EndCartPlan() => (CartPlan, CartAt) = (false, 0);
    }

    readonly Dictionary<long, UnitBrain> _brains = new();
    readonly HashSet<long> _unitsDirty = new();
    double _unitSync;
    int _unitSearches;

    /// <summary>Spawns a worker unit of a team at a world position (e.g. trained by the town centre); returns its id or 0.</summary>
    public long SpawnWorker(int team, double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) return 0;
        var (fx, fz) = FreeSpot(x, z);
        var u = Units.Add(new Unit { Team = team, Kind = UnitRules.Worker, X = fx, Z = fz, GoalX = fx, GoalZ = fz });
        if (ReferenceEquals(_jobsPrimedFor, Units)) JobsOnIdle(u); // 0.12 job board (GameAuthority.Jobs.cs)
        Sink?.Broadcast(new UnitUpsertEvent(u.Clone()));
        Scripts.UnitSpawned(u); // 0.18 script hook on_unit_spawned (ModScripts.cs)
        return u.Id;
    }

    /// <summary>Number of living worker units of a team (population display, limits).</summary>
    public int WorkerCount(int team) => CountWorkers(team); // 0.12: cached per store version (UnitSim)

    bool HandleUnits(int netId, GameCommand command)
    {
        switch (command)
        {
            case UnitOrderCommand c:
                OrderUnits(netId, c);
                return true;
            case DebugWearCommand w: // 0.13 tests (GameAuthority.Tools.cs)
                DebugWear(netId, w);
                return true;
            case JobPriorityCommand j: // 0.12 job board (GameAuthority.Jobs.cs)
                SetJobPriority(netId, j);
                return true;
            case DebugSpawnWorkersCommand d:
                if (!AllowDebugCommands || !double.IsFinite(d.X) || !double.IsFinite(d.Z)) return true;
                for (int i = 0; i < Math.Clamp(d.Count, 1, 10); i++)
                {
                    var (ox, oz) = UnitRules.FormationOffset(i, Math.Clamp(d.Count, 1, 10));
                    SpawnWorker(TeamOf(netId), d.X + ox * 1.4, d.Z + oz * 1.4);
                }
                return true;
        }
        return false;
    }

    /// <summary>Checks and applies an order; returns the number of units that took it (0 = refused).</summary>
    public int OrderUnits(int netId, UnitOrderCommand c)
    {
        if (c?.Units == null || c.Units.Count == 0 || TooManyUnits(netId, c.Units)) return 0;
        int team = TeamOf(netId);
        var units = c.Units.Distinct().Select(Units.Get).Where(u => u != null && TeamRules.CanControl(team, u.Team)).ToList(); // 0.30: team membership only
        if (units.Count == 0)
        {
            if (c.Units.Any(id => Units.Get(id) != null)) Sink?.Send(netId, new NoticeEvent(TextNotYourUnit, true));
            return 0;
        }
        if (!ReferenceEquals(_jobsPrimedFor, Units)) PrimeJobs();
        LeaderFree(units); // 0.45: a new command ends "Sammeln!" and "Halten!" of the hero
        RaidFree(units); // 0.53: or takes them out of a squad for a cave; an appended one too, else both would steer them
        if (c.Queue && c.Order != UnitOrder.Idle) // 0.49: behind the current order (GameAuthority.OrderQueue49.cs)
        {
            int ordered = units.Count;
            units = QueueOrder(netId, team, units, c);
            if (units.Count == 0)
            {
                FlushUnits();
                return ordered;
            }
        }
        else ClearQueues(units);
        if (c.Order == UnitOrder.Build && Portals.Order(netId, units, c.Target) is int through) // 0.37: units onto an own portal step through to its Heimportal (PortalNetwork.cs)
        {
            FlushUnits();
            return through;
        }
        if (c.Order is UnitOrder.Gather or UnitOrder.Build or UnitOrder.Haul) // 0.30: soldiers only walk there (GameAuthority.Military.cs)
        {
            int all = units.Count;
            units = TroopsWalkInstead(units, c, netId); // 0.33: netId for the ram's refusal notice
            if (units.Count == 0)
            {
                FlushUnits();
                return all;
            }
        }
        switch (c.Order)
        {
            case UnitOrder.Idle when c.Hold: // 0.49 "Stopp"
                StopUnits(units);
                break;
            case UnitOrder.Idle:
                foreach (var u in units)
                    if (MilitaryRules.IsSoldier(u)) TroopIdle(u); // 0.30: a soldier guards where it stands
                    else
                    {
                        SetIdle(u);
                        JobOf(u).OrderWhy = null;
                    }
                break;
            case UnitOrder.Move:
                if (!double.IsFinite(c.X) || !double.IsFinite(c.Z)) return 0;
                var places = Formation.Places(units, u => (u.X, u.Z), c.X, c.Z); // 0.49: turned into the walking direction, no crossing ways
                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    Reset(u, UnitOrder.Move);
                    (u.GoalX, u.GoalZ) = places[i];
                    NoteOrdered(u, netId, u.GoalX, u.GoalZ);
                }
                break;
            case UnitOrder.Gather:
            {
                if (c.Node is not { } id) return 0;
                if (!Nodes.TryGet(id, out var facts) || NodeGone(id))
                {
                    bool sapling = Changes.TryGet(id, out var ns) && ForestryRules.IsSapling(ns);
                    RefuseOrder(netId, units, c.X, c.Z, sapling ? OrderReasons.SaplingGrows : id.Kind == ResourceKind.Tree ? OrderReasons.TreeGone : OrderReasons.RockGone);
                    return 0;
                }
                // Two workers per node: the clicked one first, then the nearest of the same kind around it.
                var nodes = NodesOfOrder(id, facts, units.Count); // GameAuthority.OrderQueue49.cs
                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    var n = nodes[(i / 2) % nodes.Count];
                    Reset(u, UnitOrder.Gather);
                    u.Node = n.Id;
                    u.GatherKind = id.Kind;
                    u.GoalX = n.Facts.X;
                    u.GoalZ = n.Facts.Z;
                    u.AnchorX = facts.X; // 0.12: the gather point (the worker stays within JobRules.GatherRadius)
                    u.AnchorZ = facts.Z;
                    if (u.Carry != null && !CarriesYieldOf(u, n.Facts.Def)) u.Delivering = true; // other load first
                    NoteOrdered(u, netId, facts.X, facts.Z);
                }
                if (DepositOverride == null && GatherFull(units[0], facts.Def, fresh: true)) OrderNote(netId, facts.X, facts.Z, OrderReasons.StoreFullOf(facts.Def.PerUnit[0].Item));
                else if (units.All(u => LacksTool(u, UnitRules.ClassOf(id.Kind)))) OrderNote(netId, facts.X, facts.Z, OrderReasons.ToolMissing(UnitRules.ClassOf(id.Kind)));
                break;
            }
            case UnitOrder.Build:
            {
                var b = Buildings.Get(c.Target);
                if (b == null)
                {
                    RefuseOrder(netId, units, c.X, c.Z, OrderReasons.NoPlaces);
                    return 0;
                }
                if (!SiteCheck(b) && !SiteRules.Waits(b) && !WorkForBuilders(b, team)) // 0.34: a tear-down takes builders like a site; 0.39: an upgrade or a repair too (GameAuthority.Builders39.cs)
                {
                    OrderToBuilding(netId, b, units); // a workplace employs them (GameAuthority.Orders.cs)
                    break;
                }
                var siteOf = SitesOfOrder(b); // a line: everybody at the segment nearest to him (GameAuthority.BuildingOrder.cs)
                foreach (var u in BuildersOf(netId, b, units))
                {
                    Reset(u, UnitOrder.Build);
                    u.Target = siteOf(u).Id;
                    NoteOrdered(u, netId, c.X, c.Z);
                }
                break;
            }
            case UnitOrder.Haul:
            {
                var pile = Piles.Get(c.Target);
                if (pile == null)
                {
                    RefuseOrder(netId, units, c.X, c.Z, OrderReasons.PileGone);
                    return 0;
                }
                foreach (var u in units)
                {
                    Reset(u, UnitOrder.Haul);
                    u.Target = pile.Id;
                    u.GoalX = pile.X;
                    u.GoalZ = pile.Z;
                    if (u.CarryCount > 0) u.Delivering = true;
                    NoteOrdered(u, netId, pile.X, pile.Z);
                }
                break;
            }
            case UnitOrder.Attack: // 0.14 combat (GameAuthority.Combat.cs)
                if (!OrderAttack(units, c.Target)) return 0;
                break;
            default:
                return 0;
        }
        FlushUnits();
        return units.Count;
    }

    /// <summary>0.49: more units than one command may name: says so instead of ignoring the order.</summary>
    bool TooManyUnits(int netId, List<long> ids)
    {
        if (ids.Count <= UnitRules.MaxOrderUnits) return false;
        if (netId != 0) Sink?.Send(netId, new NoticeEvent(QueueRules.TextTooMany, true));
        return true;
    }

    void Reset(Unit u, UnitOrder order)
    {
        DoorOnReset(u); // 0.39: out of a building at its entrance (GameAuthority.Entrances.cs)
        SleepOnReset(u); // 0.34: a new order wakes a sleeping worker (GameAuthority.Sleep.cs)
        JobsOnReset(u); // 0.12: ends employment and rest, a new order is not automatic (GameAuthority.Jobs.cs)
        if (order != UnitOrder.Idle) JobOf(u).OrderWhy = null; // a new order or job
        u.Order = order;
        u.Node = null;
        u.Target = 0;
        u.Delivering = false;
        u.NoDropOff = false;
        u.BoatTrip = 0; // 0.40 (GameAuthority.Ships.cs)
        ToolsOnReset(u); // 0.15: a tool trip ends, taken material goes back (GameAuthority.ToolMaking.cs)
        u.Fetching = false; // 0.13
        var b = Brain(u);
        EndBuilderErrand(b); // 0.39 (GameAuthority.Builders39.cs)
        b.EndCartPlan(); // 0.45
        b.SiteAfter = 0; // 0.49
        b.HasGoal = false;
        b.Path = null;
        b.Timer = 0;
        b.Wait = 0;
        if (b.HasSkip) b.Skip.Clear();
        _unitsDirty.Add(u.Id);
    }

    void SetIdle(Unit u)
    {
        Reset(u, UnitOrder.Idle);
        u.Activity = AtSea(u) && u.Activity == UnitActivity.Inside ? UnitActivity.Inside : UnitActivity.Idle; // 0.40: a fisher rows home first (GameAuthority.Fishing.cs)
        JobsOnIdle(u); // 0.12: the job board finds it a job
    }

    UnitBrain Brain(Unit u)
    {
        if (!_brains.TryGetValue(u.Id, out var b)) _brains[u.Id] = b = new UnitBrain { Unit = u };
        b.Unit = u;
        return b;
    }

    // ---------------------------------------------------------------- tick

    /// <summary>Counters of the unit simulation (benchmark, tests).</summary>
    public sealed class UnitSimStats
    {
        public long PathSearches;
        public long PathCacheHits;
        public double LastTickMs;
        public int ActiveUnits;
        public int CoarseUnits;
        public long Reconstructed;
        /// <summary>Milliseconds spent in total (benchmark breakdown): path searches, full steps, coarse steps, separation, flush + sync.</summary>
        public double SearchMs, ActiveMs, CoarseMs, SeparateMs, NetMs, ClassifyMs, JobsMs, BoardMs;
        public long CoarseSteps, ActiveSteps;
        /// <summary>0.19: idle workers the job board looked for a job for (due checks).</summary>
        public long BoardChecks;
        /// <summary>0.37: path search states expanded (the search budget per tick counts these, not milliseconds).</summary>
        public long SearchExpanded;

        public void ResetTotals()
        {
            SearchMs = ActiveMs = CoarseMs = SeparateMs = NetMs = ClassifyMs = JobsMs = BoardMs = 0;
            CoarseSteps = ActiveSteps = PathCacheHits = PathSearches = BoardChecks = SearchExpanded = 0;
        }
    }

    public UnitSimStats UnitStats { get; } = new();

    void TickUnits(double dt)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        TickUnitsInner(dt);
        UnitStats.LastTickMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    void TickUnitsInner(double dt)
    {
        if (Units.Count == 0) return;
        long j0 = System.Diagnostics.Stopwatch.GetTimestamp();
        TickJobs(dt); // 0.12 job board (GameAuthority.Jobs.cs), in play time
        UnitStats.JobsMs += (System.Diagnostics.Stopwatch.GetTimestamp() - j0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (Profiler.Enabled) ProfileUnits(System.Diagnostics.Stopwatch.GetTimestamp() - j0); // 0.15 (GameAuthority.Profiler.cs)
        // Fixed steps (UnitStepRate a second); a long frame is caught up in at most MaxUnitSteps steps.
        _unitAcc += dt;
        int steps = (int)(_unitAcc / UnitStep);
        if (steps == 0) return;
        double step = UnitStep;
        if (steps > MaxUnitSteps)
        {
            step = _unitAcc / MaxUnitSteps;
            steps = MaxUnitSteps;
        }
        for (int i = 0; i < steps; i++) StepUnits(step);
        _unitAcc = Math.Max(0, _unitAcc - steps * step);
    }


    void StepUnits(double dt)
    {
        _unitSearches = 0;
        _unitSearchTicks = 0;
        _longSearchTicks = 0; // 0.35
        PruneSearches();
        PlanSearchBudget();
        StepQueues(); // 0.49 (GameAuthority.OrderQueue49.cs)
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var list = SimList();
        SweepWaitReasons(dt, list); // 0.36: clears worker wait reasons nobody renewed (GameAuthority.WaitReasons.cs)
        RefillRoutes(); // GameAuthority.Routes.cs
        TickDanger(dt); // 0.36: danger spots of fled workers (GameAuthority.WorkerSafety.cs)
        ClassifyUnits(dt, list);
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        long coarse = 0;
        _unitCoarseMode = false;
        for (int i = 0; i < list.Length; i++)
        {
            var b = list[i];
            if (Fishing.AnyAtSea && AtSea(b.Unit)) continue; // 0.40: a fisher on the water or the jetty (TickFishing moves him; new orders wait until he is ashore)
            if (NightRestStep(b.Unit, b)) continue; // 0.44 Feierabend (GameAuthority.NightRest44.cs)
            if (b.Unit.Home != 0) // 0.34: asleep in a house or on the way there (GameAuthority.Sleep.cs)
            {
                var hu = b.Unit;
                SetWaitReason(hu, hu.Activity == UnitActivity.Inside ? WaitReasons.Sleeping : WaitReasons.GoingToSleep); // 0.36
                if (hu.Activity == UnitActivity.Inside)
                {
                    if (SleepInsideStep(hu))
                    {
                        hu.VX = hu.VZ = 0f;
                        continue;
                    }
                }
                else if (b.Coarse && FarSimEnabled)
                {
                    b.CoarseAcc += dt;
                    if (b.CoarseAcc < UnitLod.CoarseInterval) continue;
                    double hdt = b.CoarseAcc;
                    b.CoarseAcc = 0;
                    _unitCoarseMode = true;
                    HomeStep(hu, b, hdt);
                    _unitCoarseMode = false;
                    UnitStats.CoarseSteps++;
                    continue;
                }
                else
                {
                    HomeStep(hu, b, dt);
                    UnitStats.ActiveSteps++;
                    continue;
                }
            }
            if (b.Unit.Resting && RestStep(b.Unit))
            {
                // 0.12: a resting worker only compares its rest time (no walking, no search, no sync).
                b.Unit.VX = b.Unit.VZ = 0f;
                SetWaitReason(b.Unit, RestReason(b.Unit)); // 0.36 worker status
                SleepWhileResting(b.Unit); // 0.34: resting long → home to sleep
                continue;
            }
            if (b.Coarse && FarSimEnabled && b.Unit.Activity == UnitActivity.Inside && !TowerInsideStep(b.Unit))
            {
                // 0.30 (stage 28): a far worker inside a mill or a mine works once a second in exact sub-steps (GameAuthority.FarSim.cs).
                b.CoarseAcc += dt;
                if (b.CoarseAcc < UnitLod.CoarseInterval) continue;
                double idt = b.CoarseAcc;
                b.CoarseAcc = 0;
                _unitCoarseMode = true;
                CoarseInsideStep(b.Unit, b, idt);
                _unitCoarseMode = false;
                UnitStats.CoarseSteps++;
                continue;
            }
            if (b.Unit.Activity == UnitActivity.Inside && (TowerInsideStep(b.Unit) || MillInsideStep(b.Unit, dt) || ClosedInsideStep(b.Unit, dt) || (b.Unit.Activity == UnitActivity.Inside && MineInsideStep(b.Unit, dt)))) // 0.14: archers in towers (GameAuthority.Defense.cs); 0.34: closed workplaces (GameAuthority.Inside.cs; before the mine: it puts every other inside worker out)
            {
                // 0.13: a worker inside a mine only counts his progress (GameAuthority.Mine.cs).
                b.Unit.VX = b.Unit.VZ = 0f;
                continue;
            }
            if (b.Coarse)
            {
                b.CoarseAcc += dt;
                if (b.CoarseAcc < UnitLod.CoarseInterval) continue;
                long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
                double cdt = b.CoarseAcc;
                b.CoarseAcc = 0;
                _unitCoarseMode = true;
                StepUnit(b.Unit, b, cdt);
                _unitCoarseMode = false;
                coarse += System.Diagnostics.Stopwatch.GetTimestamp() - c0;
                UnitStats.CoarseSteps++;
                continue;
            }
            StepUnit(b.Unit, b, dt);
            UnitStats.ActiveSteps++;
        }
        long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        SeparateUnits(dt, list);
        TrackDecks(list); // 0.40 (GameAuthority.Ways.cs)
        long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
        FlushUnits();
        _unitSync += dt;
        if (_unitSync >= UnitSyncInterval)
        {
            _unitSync = 0;
            SendUnitMoves();
        }
        long t4 = System.Diagnostics.Stopwatch.GetTimestamp();
        double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        UnitStats.ClassifyMs += (t1 - t0) * f;
        UnitStats.CoarseMs += coarse * f;
        UnitStats.SearchMs += _unitSearchTicks * f;
        UnitStats.ActiveMs += (t2 - t1 - coarse - _unitSearchTicks) * f;
        UnitStats.SeparateMs += (t3 - t2) * f;
        UnitStats.NetMs += (t4 - t3) * f;
        _lastOtherMs = (t4 - t0 - _unitSearchTicks) * f;
        if (Profiler.Enabled) ProfileStep(t1 - t0, coarse, _unitSearchTicks, t2 - t1 - coarse - _unitSearchTicks, t3 - t2, t4 - t3); // 0.15 (GameAuthority.Profiler.cs)
    }

    /// <summary>One step of one unit: its order decides what it does (full or coarse simulation).</summary>
    void StepUnit(Unit u, UnitBrain b, double dt)
    {
        u.VX = u.VZ = 0f;
        double x0 = u.X, z0 = u.Z;
        if (b.Wait > 0) b.Wait -= dt;
        double stepDt = dt; // 0.15: a hungry worker gets a shorter dt (slower); the velocity uses the real step
        if (WorkerFoodStep(u, b, ref dt)) // 0.15: eat, fetch food, hungry = slower, starving = no work (GameAuthority.WorkerFood.cs)
        {
            if (stepDt > 0) (u.VX, u.VZ) = ((float)((u.X - x0) / stepDt), (float)((u.Z - z0) / stepDt));
            return;
        }
        if (MilitaryRules.IsSoldier(u)) // 0.30 military: soldiers have their own state machine (GameAuthority.Military.cs)
        {
            TroopStep(u, b, dt);
            if (stepDt > 0) (u.VX, u.VZ) = ((float)((u.X - x0) / stepDt), (float)((u.Z - z0) / stepDt));
            return;
        }
        switch (u.Order)
        {
            case UnitOrder.Move:
                var r = Walk(u, b, u.GoalX, u.GoalZ, 0.25, dt);
                if (OrderWhyOf(u) is { } moveWhy) SetWaitReason(u, moveWhy);
                if (r == WalkResult.Walking || PortalWalkEnded(u)) break; // 0.38: a portal trip waits for the step-in
                if (r == WalkResult.Failed && Dist(u.X, u.Z, u.GoalX, u.GoalZ) > 4) GiveUp(u, OrderReasons.NoWay);
                else SetIdle(u);
                break;
            case UnitOrder.Gather:
                GatherStep(u, b, dt);
                break;
            case UnitOrder.Build:
                BuildStep(u, b, dt);
                break;
            case UnitOrder.Haul:
                HaulStep(u, b, dt);
                break;
            case UnitOrder.Work: // 0.12 (GameAuthority.Jobs.cs)
                WorkStep(u, b, dt);
                break;
            case UnitOrder.Carry: // 0.12 (GameAuthority.Jobs.cs)
                CarryStep(u, b, dt);
                break;
            case UnitOrder.Attack or UnitOrder.Flee or UnitOrder.Roam: // 0.14 combat (GameAuthority.Combat.cs)
                CombatStep(u, b, dt);
                break;
            default:
                u.Activity = UnitActivity.Idle;
                if (u.Order == UnitOrder.Idle && IdleReasonNow(u) is { } idleWhy) SetWaitReason(u, idleWhy); // GameAuthority.WaitReasons.cs
                UnitIdle?.Invoke(u, dt); // 0.12 hook: job decisions for idle units (job system)
                break;
        }
        if (stepDt > 0)
        {
            u.VX = (float)((u.X - x0) / stepDt);
            u.VZ = (float)((u.Z - z0) / stepDt);
        }
    }

    // ---------------------------------------------------------------- jobs

    void GatherStep(Unit u, UnitBrain b, double dt)
    {
        if (u.Delivering || u.CarryCount >= WorkerCarryCapacity(u.Team))
        {
            if (DeliverStep(u, b, dt)) b.HasGoal = false;
            return;
        }
        if (u.Fetching)
        {
            FetchToolStep(u, b, dt); // 0.13: to the stockpile for a tool (GameAuthority.Tools.cs)
            return;
        }
        if (b.HaulPile != 0 && HaulFellingStep(u, b, dt)) return; // 0.36: what the felled tree dropped goes to the store first
        if (u.Node is not { } id || !NodeFactsOf(b, id, out var facts) || facts.Def == null || NodeGone(id) || (Clears(u) && !StillMarked(u, id)))
        {
            if (BackToSite(u, b)) return; // 0.49: he cleared the ground of his site
            if (DoesOnce(u) && HutOf(u) == null) // level 0: this tree or rock is done (a hut's worker stays at his place)
            {
                if (u.CarryCount > 0) { u.Delivering = true; Mark(u); }
                else OrderDone(u);
                return;
            }
            if (!(Clears(u) ? NextClearNode(u) : NextNode(u, b))) // 0.39: marked nodes only (GameAuthority.ClearMarks.cs)
            {
                if (u.CarryCount > 0) { u.Delivering = true; Mark(u); }
                else if (HutOf(u) is { } hut) HutWithoutTree(u, b, hut, dt); // GameAuthority.Woodcutters.cs
                else GiveUp(u, b.HasSkip ? OrderReasons.NoWay : u.GatherKind == ResourceKind.Tree ? OrderReasons.NoTreeNear : OrderReasons.NoRockNear);
            }
            return;
        }
        double reach = UnitRules.Radius + facts.ReachRadius + Balancing.Current.GatherReach;
        if (Dist(u.X, u.Z, facts.X, facts.Z) <= reach)
        {
            StopWalking(b);
            if (u.Clearing) JobOf(u).ClearFails = 0; // 0.39: not shut in
            u.Activity = UnitActivity.Work;
            Face(u, facts.X - u.X, facts.Z - u.Z);
            b.Timer += dt;
            double cycle = UnitStrikeCycle(u, b, facts.Def) / Math.Max(0.02, GatherSpeedOf(u, id.Kind)); // 0.12: "worker.gatherSpeed"; 0.13: the worker's tool
            if (u.Fetching) return; // 0.13: no tool, the stockpile has one
            int strikes = (int)Math.Floor(b.Timer / cycle);
            if (strikes <= 0) return;
            if (DepositOverride == null && !Clears(u) && GatherFull(u, facts.Def, fresh: false))
            {
                b.Timer = 0;
                StoreBlocked(u); // 0.12: the store is full; 0.15: automatic gatherers look for other work (GameAuthority.JobLogic.cs)
                return;
            }
            if (_unitCoarseMode)
            {
                // Coarse: the whole load in one harvest (one event instead of one per strike).
                int need = Math.Max(1, WorkerCarryCapacity(u.Team) - u.CarryCount);
                // 0.15: one harvested unit yields up to the main drop's max, so harvest only what fills the hands (no surplus on the ground).
                need = Math.Max(1, need / MainYieldMax(facts.Def));
                int left = (int)Math.Ceiling(Changes.UnitsLeft(id, facts.MaxUnits, facts.RegenPerHour));
                if (strikes < Math.Min(need, Math.Max(1, left))) return;
                b.Timer -= strikes * cycle;
                UnitStrike(u, id, facts, Math.Min(strikes, need), b);
                return;
            }
            b.Timer -= strikes * cycle;
            UnitStrike(u, id, facts, strikes, b);
            return;
        }
        b.Timer = 0;
        if (u.Auto && !u.Clearing && u.CarryCount == 0 && DepositOverride == null && GatherFull(u, facts.Def, fresh: false))
        {
            StoreBlocked(u); // 0.15: the store filled while it walked to the node: no use going on
            return;
        }
        var (sx, sz) = StandNear(u, facts.X, facts.Z, facts.ReachRadius + UnitRules.Radius + 0.3);
        if (Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed || (u.Auto && !u.Clearing && LongDetour(b))) // 0.36: not up and down a slope for a tree
        {
            if (Clears(u))
            {
                ClearUnreachable(u, id); // 0.39: this mark again later
                return;
            }
            b.Skip.Add(id); // unreachable: the next one
            { u.Node = null; Mark(u); }
        }
    }

    void UnitStrike(Unit u, ResourceId id, NodeFacts node, int count = 1, UnitBrain brain = null)
    {
        double before = Changes.UnitsLeft(id, node.MaxUnits, node.RegenPerHour);
        int taken = Changes.Harvest(id, node.MaxUnits, node.RegenPerHour, Math.Max(1, count));
        if (taken <= 0)
        {
            { u.Node = null; Mark(u); }
            return;
        }
        WearUnitTool(u, brain ?? Brain(u), node.Def.ToolClass, taken); // 0.13 (GameAuthority.Tools.cs)
        bool depleted = Changes.IsDepleted(id);
        if (depleted) ForgetObstacles(node.X, node.Z);
        var drops = StrikeDrops(Changes.Seed, id, node.Def, Changes.Now, before, taken, depleted, worker: true);
        Changes.TryGet(id, out var state);
        var fx = !depleted ? NodeFx.Strike : id.Kind == ResourceKind.Tree ? NodeFx.Felled : NodeFx.Depleted;
        if (_unitCoarseMode) fx = NodeFx.None; // nobody near: no effect to show
        Sink?.Broadcast(new NodeChangedEvent(id, state, 0, fx, u.X, u.Z));
        if (depleted) Events?.Publish(new NodeDepleted(0, id, node.Def.Id, id.Kind == ResourceKind.Tree));

        // The load: the main yield (the first per-unit drop); everything else lands on a pile at the node.
        string main = node.Def.PerUnit is { Count: > 0 } per ? per[0]?.Item : null;
        var overflow = new List<ItemStack>();
        bool leave = ClearYieldToPile(u, main); // 0.39: store full: a marked node is cleared all the same
        foreach (var d in drops)
        {
            int put = 0;
            if (d.Item == main && !leave && (u.Carry == null || u.Carry == d.Item))
            {
                put = d.Count; // 0.15: all of the main yield goes into the hands (a load may end a little over the capacity), nothing chopped is left lying
                if (put > 0)
                {
                    u.Carry = d.Item;
                    u.CarryCount += put;
                }
            }
            if (d.Count - put > 0) overflow.Add(new ItemStack(d.Item, d.Count - put));
        }
        // 0.15: deliver once the next strike could overfill the hands (so the main yield never lands on the ground).
        if (u.Carry == main && u.CarryCount > 0 && u.CarryCount + MainYieldMax(node.Def) > WorkerCarryCapacity(u.Team)) u.Delivering = true;
        if (overflow.Count > 0)
        {
            double dx = u.X - node.X, dz = u.Z - node.Z, len = Math.Max(1e-3, Math.Sqrt(dx * dx + dz * dz));
            double off = node.ReachRadius + 0.35;
            var pile = Piles.Drop(node.X + dx / len * off, node.Z + dz / len * off, overflow);
            if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            if (pile != null && depleted && Gathers(u)) (brain ?? Brain(u)).HaulPile = pile.Id; // 0.36: carry the felling bag away first (GameAuthority.WorkerSafety.cs)
        }
        else if (depleted && Gathers(u) && id.Kind == ResourceKind.Tree)
        {
            // 0.36: the last strike dropped nothing, earlier ones did: that bag lies next to the stump.
            ItemPile near = null;
            double best = node.ReachRadius + 1.5;
            foreach (var p in Piles.Near(node.X, node.Z, best)) // 0.40: was every pile of the world
            {
                double d = Dist(p.X, p.Z, node.X, node.Z);
                if (d <= best) { best = d; near = p; }
            }
            if (near != null) (brain ?? Brain(u)).HaulPile = near.Id;
        }
        _unitsDirty.Add(u.Id);
    }

    /// <summary>0.15: most of the main yield one harvested unit gives (the first per-unit drop's max, at least 1).</summary>
    static int MainYieldMax(ResourceDef def) => def?.PerUnit is { Count: > 0 } pu && pu[0] != null ? Math.Max(1, pu[0].Max) : 1;

    bool CarriesYieldOf(Unit u, ResourceDef def) => u.Carry != null && def?.PerUnit is { Count: > 0 } per && u.Carry == per[0]?.Item;

    /// <summary>The nearest node of the gathered kind around the work area; false if there is none.</summary>
    bool NextNode(Unit u, UnitBrain b)
    {
        double best = double.MaxValue;
        ResourceId? found = null;
        NodeFacts ff = default;
        // 0.12: around the gather point (the first ordered node), not wherever the last node was.
        bool anchored = u.AnchorX != 0 || u.AnchorZ != 0;
        double ax = anchored ? u.AnchorX : u.GoalX, az = anchored ? u.AnchorZ : u.GoalZ;
        if (HutOf(u) is { } hut) found = NextHutTree(u, b, hut, out ff); // GameAuthority.Woodcutters.cs
        else if (_unitCoarseMode) found = CoarseFindNode(u, b, ax, az, anchored ? JobRules.GatherRadius : CoarseNextNodeRadius, out ff); // GameAuthority.UnitSim.cs
        else
        {
            foreach (var (id, f) in NodesAround(ax, az, anchored ? JobRules.GatherRadius : UnitRules.NextNodeRadius))
            {
                if (!NodeCandidate(u, b, id, f)) continue;
                // Prefer nodes nobody works on yet (a little), then the closest.
                double d = Dist(u.X, u.Z, f.X, f.Z) + NodeClaims(id, u) * 6.0 + RiseTo(u, f.X, f.Z) * TargetLevelPenalty; // 0.36: prefers its own level
                if (d < best)
                {
                    best = d;
                    found = id;
                    ff = f;
                }
            }
        }
        if (found == null) return false;
        ClaimNode(found.Value);
        b.FactsId = found;
        b.Facts = ff;
        {
            u.Node = found;
            u.GoalX = ff.X;
            u.GoalZ = ff.Z;
            Mark(u);
        }
        b.HasGoal = false;
        return true;
    }

    /// <summary>Walks to the nearest drop-off and unloads; true when the load is gone.</summary>
    bool DeliverStep(Unit u, UnitBrain b, double dt)
    {
        if (u.CarryCount <= 0 || u.Carry == null)
        {
            {
                u.Carry = null;
                u.CarryCount = 0;
                u.Delivering = false;
                Mark(u);
            }
            return true;
        }
        if (!u.Delivering) { u.Delivering = true; Mark(u); }
        if (ClearLoadBlocked(u, b)) return true; // 0.39: no room: put down, the clearing goes on
        if (b.Wait > 0)
        {
            u.Activity = b.Handled ? UnitActivity.Handle : UnitActivity.Idle; // 0.36: handing in at the store
            if (u.NoDropOff) SetWaitReason(u, WaitReasons.NoDropOff);
            if (b.Handled && b.Drop != null) KeepOutside(u, b.Drop, b.DropFoot); // 0.39: the crowd pushes
            return false;
        }
        var drop = CachedDropOff(u, b, out var f);
        if (drop == null)
        {
            SetWaitReason(u, WaitReasons.NoDropOff); // 0.36
            if (!u.NoDropOff) { u.NoDropOff = true; Mark(u); }
            u.Activity = UnitActivity.Idle;
            StopWalking(b);
            b.Wait = 1.0; // look again in a second
            return false;
        }
        if (u.NoDropOff) { u.NoDropOff = false; Mark(u); }
        var way = WalkToDoor(u, b, drop, f, dt); // 0.39: at the entrance side
        if (way == WalkResult.Arrived)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
            if (DepositOverride == null && StoreHandlingWait(u, b, drop, u.CarryCount, true)) return false; // 0.36: handing in takes time per item
            string item = u.Carry;
            int offered = u.CarryCount;
            int accepted = Math.Clamp(Deposit(u.Team, item, offered), 0, offered);
            UnitDeposited?.Invoke(u, item, offered, accepted);
            ToolsAtDropOff(u); // 0.13: a missing tool from the stockpile (GameAuthority.Tools.cs)
            FoodAtDropOff(u); // 0.15: food for the slot while there anyway (GameAuthority.WorkerFood.cs)
            TakeCart(u); // 0.45: a carrier takes a handcart (GameAuthority.Carts45.cs)
            {
                u.CarryCount -= accepted;
                if (u.CarryCount <= 0)
                {
                    u.Carry = null;
                    u.CarryCount = 0;
                    u.Delivering = false;
                }
                Mark(u);
            }
            if (u.CarryCount > 0 && DepositOverride == null && FreeOf(u.Team, item, fresh: true) <= 0)
            {
                if (Clears(u)) PutDownLoad(u, b); // 0.39
                else StoreBlocked(u);
            } // 0.12: full, rest; 0.15: other work
            else if (u.CarryCount > 0) b.Wait = 2.0; // the stockpile took less: try again later
            else if (accepted > 0 && !KeepGatheringAfterDeposit(u, item))
            {
                SetIdle(u); // 0.15: demand-driven, the store is nearly full of this item: the board finds other work
                var st = JobOf(u);
                st.NextCheck = JobTime;
                _jobFast.Enqueue(u.Id);
                return false;
            }
            return u.CarryCount == 0;
        }
        b.Handled = false;
        if (way == WalkResult.Failed)
        {
            if (Clears(u)) // 0.39: no way to the store
            {
                PutDownLoad(u, b);
                return true;
            }
            { u.NoDropOff = true; Mark(u); }
            b.DropGen = -1; // another store may be in reach
            b.Wait = 3.0;
        }
        return false;
    }

    void BuildStep(Unit u, UnitBrain b, double dt)
    {
        var site = Buildings.Get(u.Target);
        if (!u.Auto && SiteRules.Waits(site) && ClearThenBuild(u, site)) return; // 0.49: trees and rocks on its ground first
        if (site == null || !SiteOrRepair(site) || (u.Auto && !NextSite(site))) // 0.14: or a damaged building to repair (GameAuthority.Defense.cs)
        {
            if (GoodsGoOn(u, b)) return; // 0.40: hands partly full of goods, another worker finished this one
            bool once = DoesOnce(u); // level 0: the ordered site, or its whole line
            var next = NextSiteFor(u, u.X, u.Z, site); // the nearest one (GameAuthority.BuildingOrder.cs)
            if (next == null)
            {
                if (once) OrderDone(u);
                else SetIdle(u);
            }
            else
            {
                { u.Target = next.Id; Mark(u); }
                b.HasGoal = false;
                b.Timer = 0;
            }
            return;
        }
        if (!u.Auto && !NextSite(site)) ReleaseUpgrade(site); // 0.40: sent to a waiting upgrade: it starts now
        var f = site.GetFootprint();
        if (BuilderErrand(u, b, site, f, dt)) return; // 0.39: his load, upgrade material (GameAuthority.Builders39.cs)
        if (f.DistanceTo(u.X, u.Z) <= UnitRules.BuildingReach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Work;
            Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
            b.Timer += dt * WorkerSpeedFactor(u); // 0.16: hero auras (GameAuthority.HeroSkills.cs)
            if (b.Timer >= 1.0)
            {
                b.Timer -= 1.0;
                bool done = !SiteCheck(site) ? (DemolishRules.Running(site) ? DemolishStep(u, site) // 0.34 tear-down (GameAuthority.Demolish.cs)
                        : UpgradeFirst(site) ? UpgradeStep(u, site) : RepairStep(u, site)) // 0.14 repair, 0.15 upgrade
                    : BuildWork(site.Id, UnitRules.BuildWorkPerSecond);
                UnitBuilt?.Invoke(u, site.Id, done);
            }
            return;
        }
        b.Timer = 0;
        var (sx, sz) = (PierRules.IsPier(site.Def) ? PierStand(f, u.X, u.Z) : null) ?? StandAt(u, f); // 0.40
        if (Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed)
        {
            NoWayTo(u, site.Id); // 0.43: the board does not send him there again at once (GameAuthority.Workers43.cs)
            GiveUp(u, OrderReasons.NoWay);
        }
    }

    void HaulStep(Unit u, UnitBrain b, double dt)
    {
        var pile = Piles.Get(u.Target);
        if (CartErrand(u, b, dt)) return; // 0.45: a handcart first (GameAuthority.Carts45.cs)
        if (u.Delivering || u.CarryCount >= CarryCapacityOf(u))
        {
            if (DeliverStep(u, b, dt) && pile == null) HaulDone(u, b);
            return;
        }
        if (pile == null)
        {
            if (u.CarryCount > 0) { u.Delivering = true; Mark(u); }
            else HaulDone(u, b);
            return;
        }
        double reach = Balancing.Current.PickupRadius;
        if (Dist(u.X, u.Z, pile.X, pile.Z) <= reach)
        {
            StopWalking(b);
            TakeFromPile(u, pile);
            if (GoodsNext(u, b)) return; // 0.40
            { u.Delivering = u.CarryCount > 0; Mark(u); }
            if (u.CarryCount == 0) GoodsDone(u, b); // nothing it can carry
            return;
        }
        if (Walk(u, b, pile.X, pile.Z, reach * 0.6, dt) == WalkResult.Failed)
        {
            NoWayTo(u, PileTarget(pile.Id)); // 0.43
            GiveUp(u, OrderReasons.NoWay);
        }
    }

    /// <summary>The pile is cleared: level 0 waits, level 1 takes the next one nearby, a builder goes back to building.</summary>
    void HaulDone(Unit u, UnitBrain b)
    {
        if (!b.Goods && DoesOnce(u))
        {
            OrderDone(u);
            return;
        }
        if (!b.Goods && RepeatsNearby(u))
        {
            ItemPile next = null;
            double best = JobRules.GatherRadius;
            foreach (var pile in Piles.Near(u.GoalX, u.GoalZ, JobRules.GatherRadius))
            {
                double d = Dist(u.GoalX, u.GoalZ, pile.X, pile.Z);
                if (d < best && PileHaulItem(u.Team, pile) != null) (next, best) = (pile, d);
            }
            if (next != null)
            {
                Reset(u, UnitOrder.Haul);
                (u.Target, u.GoalX, u.GoalZ) = (next.Id, next.X, next.Z);
                return;
            }
        }
        GoodsDone(u, b); // 0.40
    }

    void TakeFromPile(Unit u, ItemPile pile)
    {
        // 0.32: an empty-handed automatic carrier takes what the store has room for (saplings first), not the full sticks
        // (an ordered one takes what lies there, as before).
        string want = u.Carry;
        if (want == null && (u.Auto || Brain(u).Goods) && DepositOverride == null && pile.Items != null && (want = PileHaulItem(u.Team, pile)) == null) return; // nothing fits
        var entry = pile.Items?.FirstOrDefault(e => e != null && e.Count > 0 && (want == null || e.Item == want));
        if (entry == null) return;
        int n = RemoveFromPile(pile, entry.Item, CarryCapacityOf(u) - u.CarryCount); // 0.46: shared with the drones (DroneFleet.cs)
        if (n <= 0) return;
        u.Carry = entry.Item;
        u.CarryCount += n;
        _unitsDirty.Add(u.Id);
    }

    // ---------------------------------------------------------------- village rules (with test hooks)

    bool DropOffCheck(Building b) => DropOffOverride?.Invoke(b) ?? IsDropOff(b);
    bool SiteCheck(Building b) => ConstructionSiteOverride?.Invoke(b) ?? (IsConstructionSite(b) && !SiteRules.Waits(b) && PierSiteReady(b)); // 0.40: a pier grows from the shore (GameAuthority.Piers.cs); 0.49: trees and rocks first
    int Deposit(int team, string item, int count) => DepositOverride?.Invoke(team, item, count) ?? StoreInVillage(team, item, count); // 0.39: also the toolmaker's tools
    bool BuildWork(long id, double seconds) => BuildWorkOverride?.Invoke(id, seconds) ?? AddBuildWork(id, seconds);

    Building NearestBuilding(Unit u, Func<Building, bool> test, double maxDistance)
    {
        Building best = null;
        double bestD = maxDistance;
        foreach (var b in Buildings.All)
        {
            if (!test(b)) continue;
            double d = b.GetFootprint().DistanceTo(u.X, u.Z);
            if (d < bestD)
            {
                bestD = d;
                best = b;
            }
        }
        return best;
    }

    // ---------------------------------------------------------------- walking

    enum WalkResult { Walking, Arrived, Failed }

    /// <summary>One step towards (x, z) along a path; Arrived within <paramref name="reach"/>.</summary>
    WalkResult Walk(Unit u, UnitBrain b, double x, double z, double reach, double dt)
    {
        if (Dist(u.X, u.Z, x, z) <= reach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            return WalkResult.Arrived;
        }
        if (FlightRules.Flies(u)) return FlyWalk(u, b, x, z, reach, dt); // 0.46 (GameAuthority.LateMilitary46.cs)
        if (_unitCoarseMode) return CoarseWalk(u, b, x, z, reach, dt);
        if (b.HasGoal && b.Way != null && !b.LegLast && Dist(b.WayX, b.WayZ, x, z) <= RouteGoalSlack) (b.GoalX, b.GoalZ) = (x, z); // still far away: the route stays
        if (!b.HasGoal || Dist(b.GoalX, b.GoalZ, x, z) > 0.5)
        {
            b.HasGoal = true;
            b.GoalX = x;
            b.GoalZ = z;
            ForgetRoute(b);
            b.Detours = 0;
            b.Path = null;
            b.Search = null;
            b.Tries = 0;
            b.Stuck = 0;
        }
        if (b.Path == null)
        {
            // 0.12: path cache, then a search that runs in slices within the step budget (GameAuthority.UnitSim.cs).
            bool hostile = CombatRules.IsHostile(u); // 0.14: enemies search their own paths (closed gates), no shared cache
            if (b.Search == null)
            {
                switch (RouteStep(u, b, x, z)) // around water and cliffs: the next leg (GameAuthority.Routes.cs)
                {
                    case RouteState.Wait:
                        u.Activity = UnitActivity.Idle;
                        return WalkResult.Walking;
                    case RouteState.None:
                        return Fail(u, b);
                }
            }
            (double lx, double lz) = (b.LegX, b.LegZ);
            if (b.Search == null)
            {
                bool overGate = u.Up && (Ways.OverGate(u.X, u.Z) != null || Ways.OverGate(x, z) != null); // 0.40: from or to a gate's deck
                var cached = b.NoCache || hostile || overGate ? null : CachedPath(u.X, u.Z, lx, lz);
                if (cached == null && !SearchBudgetLeft())
                {
                    u.Activity = UnitActivity.Idle;
                    return WalkResult.Walking; // next tick
                }
                if (++b.Tries > 3) return Fail(u, b);
                if (cached != null)
                {
                    b.Path = cached;
                    if (b.Way == null) NotePath(b, u.X, u.Z, x, z, cached); // 0.36
                }
                else
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    _unitSearches++;
                    UnitStats.PathSearches++;
                    var nav = hostile ? HostileNav() : UnitNav(u.X, u.Z, x, z);
                    var (sh, sl, son) = UnitStand(u.X, u.Z, nav.Ground, u.Up); // 0.37: on a wall walk or stairs (GameAuthority.Ways.cs)
                    b.Search = new NavSearch(nav, u.X, u.Z, sh, sl, son, lx, lz, UnitGoalLevel(lx, lz, u.Up), UnitSearchBudget) { HeuristicWeight = UnitSearchWeight };
                    _unitSearchTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                }
            }
            if (b.Search != null)
            {
                if (!RunSearch(b))
                {
                    u.Activity = UnitActivity.Idle;
                    return WalkResult.Walking; // the search goes on next tick
                }
                var s = b.Search;
                b.Search = null;
                if (s.Path.Count == 0)
                {
                    if (b.LegLast || hostile) return Fail(u, b);
                    LegEnded(u, b); // shut in on this side: another way around
                    return WalkResult.Walking;
                }
                b.Path = s.Path;
                if (b.Way == null) NotePath(b, u.X, u.Z, x, z, s.Path); // 0.36: long detours are skipped by automatic gatherers
                if (!b.NoCache && !hostile && !(u.Up && Ways.OverGate(x, z) != null)) StorePath(u.X, u.Z, lx, lz, s);
                b.NoCache = false;
            }
            b.PathIndex = 0;
            b.ProgressX = u.X;
            b.ProgressZ = u.Z;
            b.Stuck = 0;
        }
        // Follow the waypoints.
        double step = UnitRules.Speed * dt * SpeedOf(u);
        while (step > 1e-6 && b.Path != null)
        {
            if (!b.LegLast && Dist(u.X, u.Z, b.LegX, b.LegZ) <= LegReach)
            {
                LegEnded(u, b);
                break;
            }
            var w = b.Path[b.PathIndex];
            double dx = w.X - u.X, dz = w.Z - u.Z, d = Math.Sqrt(dx * dx + dz * dz);
            bool last = b.PathIndex == b.Path.Count - 1;
            if (d <= (last ? 0.05 : UnitWaypointReach))
            {
                if (!last)
                {
                    b.PathIndex++;
                    continue;
                }
                // End of the path but not within reach (partial path): search again.
                LegEnded(u, b);
                break;
            }
            double move = Math.Min(step, d);
            u.X += dx / d * move;
            u.Z += dz / d * move;
            Face(u, dx, dz);
            step -= move;
        }
        u.Activity = UnitActivity.Walk;
        // Stuck (pushed around, blocked by a new building): search again after a while.
        b.Stuck += dt;
        if (b.Stuck > 2.0)
        {
            if (Dist(u.X, u.Z, b.ProgressX, b.ProgressZ) < 1.0)
            {
                b.Path = null;
                b.NoCache = true; // a cached path may not fit this unit: search its own
            }
            b.Stuck = 0;
            b.ProgressX = u.X;
            b.ProgressZ = u.Z;
        }
        return Dist(u.X, u.Z, x, z) <= reach ? WalkResult.Arrived : WalkResult.Walking;
    }

    WalkResult Fail(Unit u, UnitBrain b)
    {
        StopWalking(b);
        u.Activity = UnitActivity.Idle;
        return WalkResult.Failed;
    }

    static void StopWalking(UnitBrain b)
    {
        b.HasGoal = false;
        b.PathLength = -1; // 0.36
        ForgetRoute(b);
        b.Path = null;
        b.Search = null;
    }

    /// <summary>Pathfinding world of the authority: terrain heights, present trees and rocks (spatial hash), buildings.</summary>
    NavWorld UnitNav(double ax, double az, double bx, double bz)
    {
        // 0.12: trees and rocks come from a shared obstacle cache (GameAuthority.UnitSim.cs) instead of a hash per search.
        if (_unitNav != null && _unitNav.Buildings == Buildings && _unitNavGround == GroundAt) return _unitNav;
        _unitNavGround = GroundAt;
        return _unitNav = new NavWorld
        {
            Ground = UnitGround(),
            Natural = ObstacleAt,
            Buildings = Buildings,
            Radius = UnitRules.Radius,
            WaterLevel = WaterLevel,
            Passable = FriendlyPasses, // 0.14: gates are open for workers (GameAuthority.Defense.cs)
            SlopeCost = UnitSlopeCost, // 0.36: workers avoid steep slopes (Navigation.cs)
        };
    }

    /// <summary>A free spot at or near (x, z) (no trunk, rock or building), searched in rings.</summary>
    readonly List<Building> _freeSpotNear = new();

    (double X, double Z) FreeSpot(double x, double z)
    {
        var nav = UnitNav(x, z, x, z);
        Buildings.Near(x, z, 8 * 0.6 + UnitRules.Radius, _freeSpotNear); // 0.19: only the buildings around (was: every building per candidate)
        for (int ring = 0; ring < 8; ring++)
        {
            int n = ring == 0 ? 1 : ring * 8;
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.Tau / n, d = ring * 0.6;
                double px = x + Math.Cos(a) * d, pz = z + Math.Sin(a) * d;
                if (nav.Natural(px, pz, UnitRules.Radius)) continue;
                if (_freeSpotNear.Any(b => b.GetFootprint().DistanceTo(px, pz) < UnitRules.Radius && !LevelRules.IsWalkable(b, BuildingDatabase.Get(b.Def)))) continue;
                return (px, pz);
            }
        }
        return (x, z);
    }

    /// <summary>The point at <paramref name="distance"/> from (x, z) on the unit's side.</summary>
    static (double X, double Z) StandNear(Unit u, double x, double z, double distance)
    {
        double dx = u.X - x, dz = u.Z - z, d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 1e-3) (dx, dz, d) = (0, 1, 1);
        return (x + dx / d * distance, z + dz / d * distance);
    }

    /// <summary>The closest point beside a footprint (on the unit's side).</summary>
    static (double X, double Z) StandAt(Unit u, Footprint f)
    {
        double cx = Math.Clamp(u.X, f.X0, f.X1), cz = Math.Clamp(u.Z, f.Z0, f.Z1);
        double ux = u.X - cx, uz = u.Z - cz, d = Math.Sqrt(ux * ux + uz * uz);
        if (d < 1e-3)
        {
            ux = u.X - f.CenterX;
            uz = u.Z - f.CenterZ;
            d = Math.Max(1e-3, Math.Sqrt(ux * ux + uz * uz));
        }
        double stand = UnitRules.Radius + 0.45;
        return (cx + ux / d * stand, cz + uz / d * stand);
    }

    static void Face(Unit u, double dx, double dz)
    {
        if (dx * dx + dz * dz > 1e-6) u.Facing = (float)Math.Atan2(-dx, -dz);
    }

    void Mark(Unit u, Action change)
    {
        change();
        _unitsDirty.Add(u.Id);
    }

    /// <summary>0.47: the unit changed (callers change it first; no closure per call as with <c>Mark(u, () => …)</c>).</summary>
    void Mark(Unit u) => _unitsDirty.Add(u.Id);

    static double Dist(double ax, double az, double bx, double bz)
    {
        double dx = ax - bx, dz = az - bz;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    void AddUnits(WorldSnapshot snapshot, HashSet<RegionKey> area = null)
    {
        foreach (var u in Units.All.OrderBy(u => u.Id))
            if (area == null || area.Contains(NetInterest.RegionOf(u.X, u.Z))) snapshot.Units.Add(u.Clone()); // 0.20 interest area
    }
}
