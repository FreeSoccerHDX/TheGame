using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Many units (0.12, roadmap stage 28 "Hintergrundsimulation und Rekonstruktion", docs/PERFORMANCE.md).
//
// Level of detail: a unit within UnitLod.ActiveRadius of a player runs the full simulation of
// GameAuthority.Units.cs every fixed step (paths, separation). Farther than UnitLod.CoarseRadius
// from every player it runs the coarse simulation: the same order state machine, one step a
// second (UnitLod.CoarseInterval, staggered), walking in a straight line at a reduced speed
// without path searches, the load of a gather trip harvested in one go, no separation. When a
// player comes near, the unit is reconstructed: moved to a free spot if it stands in a trunk,
// rock or building, and its path is searched afresh.
//
// Caches: the unit list (rebuilt when the store changes), node facts per unit, nodes around a
// work area (coarse), drop-off buildings (every second), paths (start cell, goal cell -> waypoints;
// cleared when buildings change), worker counts per team.
//
// Network interest: positions (UnitPosesEvent, packed) and state changes (UnitUpsertEvent) go only
// to players within UnitLod.InterestRadius of the unit; positions within UnitLod.FastSyncRadius
// with every sync, farther ones once a second. A unit entering a player's area is sent with its
// current state (revision per unit and player). Spawns and removals still go to everybody, and
// the join snapshot holds every unit.
public sealed partial class GameAuthority
{
    const double UnitStep = TickSeconds;
    const int MaxUnitSteps = 6;
    /// <summary>
    /// 0.37: most path search states expanded per step (about 1 ms at ~185 expansions per ms, bench 0.37). A work budget,
    /// not a stopwatch: the same world gives the same paths at the same tick however loaded the machine is.
    /// </summary>
    public const int UnitSearchExpandPerStep = 192;
    /// <summary>0.37: expansions per step while units wait for a search (about 2.5 ms, the old upper time budget).</summary>
    public const int UnitSearchExpandMax = 480;
    /// <summary>Searches in progress at the same time (long ones must not block short ones).</summary>
    const int UnitSearchesRunning = 6;
    const double PathCell = 2.0;
    const double PathCacheSeconds = 60;
    const int PathCacheLimit = 4096;

    /// <summary>Called every step for an idle unit (job system: give it something to do). Full and coarse simulation.</summary>
    public event Action<Unit, double> UnitIdle;
    /// <summary>Walking speed factor of a unit (1 = UnitRules.Speed); null = 1. Hook for carry/speed modifiers.</summary>
    public Func<Unit, double> UnitSpeedFactor { get; set; }
    /// <summary>Gathering speed factor of a unit (strikes per cycle); null = 1.</summary>
    public Func<Unit, double> UnitGatherFactor { get; set; }
    /// <summary>
    /// The host's player sees the authority's own UnitStore (single player, host): no positions or
    /// state changes are sent to <see cref="NetConst.HostNetId"/>. Off in tests that mirror through events.
    /// </summary>
    public bool HostSharesUnits { get; set; }

    double _unitAcc;
    bool _unitCoarseMode;
    long _unitSearchTicks;

    /// <summary>Walking speed factor: research ("worker.moveSpeed") times the optional hook.</summary>
    double SpeedOf(Unit u) => ModifierFactor(u.Team, TechRules.KeyMove) * (UnitSpeedFactor == null ? 1.0 : Math.Clamp(UnitSpeedFactor(u), 0.05, 10)) * CombatSpeed(u) * WeatherMoveFactor(u) * PathFactor(u) * CartSpeed(u); // 0.45: handcarts; 0.37: paths (GameAuthority.Ways.cs); 0.14: enemies run at their own speed; 0.19: snow and mud (GameAuthority.Seasons.cs)
    /// <summary>Gather speed factor: research ("worker.gatherSpeed") times the optional hook.</summary>
    double GatherSpeedOf(Unit u, ResourceKind kind) => GatherFactor(u.Team, kind) * JobRules.WorkerGatherFactor(kind) // 0.15: workers chop at a quarter of the speed
        * (UnitGatherFactor == null ? 1.0 : Math.Clamp(UnitGatherFactor(u), 0.05, 10))
        * WorkerSpeedFactor(u); // 0.16: hero auras (GameAuthority.HeroSkills.cs); 0.45: house bonus (GameAuthority.Housing45.cs)

    // ---------------------------------------------------------------- unit list

    UnitStore _simStore;
    int _simVersion = -1;
    UnitBrain[] _simList = Array.Empty<UnitBrain>();
    readonly Dictionary<int, int> _teamWorkers = new();
    int _teamWorkersVersion = -1;
    UnitStore _teamWorkersStore;

    UnitBrain[] SimList()
    {
        if (_simStore == Units && _simVersion == Units.Version && _simList.Length == Units.Count) return _simList;
        _simStore = Units;
        _simVersion = Units.Version;
        var list = new UnitBrain[Units.Count];
        int i = 0;
        foreach (var u in Units.All)
        {
            var b = Brain(u);
            bool fresh = !_simSeen.Contains(u.Id);
            if (fresh)
            {
                // A new (or loaded) unit starts coarse if nobody is near; staggered coarse steps.
                b.Coarse = !NearAnyPlayer(u.X, u.Z, UnitLod.ActiveRadius);
                b.CoarseAcc = (u.Id % 16) / 16.0 * UnitLod.CoarseInterval;
            }
            list[i++] = b;
        }
        _simSeen.Clear();
        foreach (var b in list) _simSeen.Add(b.Unit.Id);
        if (_brains.Count > list.Length)
        {
            var gone = new List<long>();
            foreach (long id in _brains.Keys)
                if (!_simSeen.Contains(id)) gone.Add(id);
            foreach (long id in gone) _brains.Remove(id);
        }
        _simList = list;
        return list;
    }

    readonly HashSet<long> _simSeen = new();

    int CountWorkers(int team)
    {
        if (_teamWorkersStore != Units || _teamWorkersVersion != Units.Version)
        {
            _teamWorkersStore = Units;
            _teamWorkersVersion = Units.Version;
            _teamWorkers.Clear();
            _teamSoldiers.Clear();
            foreach (var u in Units.All)
            {
                bool soldier = MilitaryRules.IsSoldier(u);
                if (u.Kind != UnitRules.Worker && !soldier) continue; // 0.30: soldiers take a population slot too
                _teamWorkers[u.Team] = _teamWorkers.GetValueOrDefault(u.Team) + 1;
                if (soldier) _teamSoldiers[u.Team] = _teamSoldiers.GetValueOrDefault(u.Team) + 1; // 0.31
            }
            foreach (var u in (CaveStates?.Raids.Raids ?? new()).SelectMany(r => r.Crew)) // 0.53: soldiers in a cave too
            {
                _teamWorkers[u.Team] = _teamWorkers.GetValueOrDefault(u.Team) + 1;
                _teamSoldiers[u.Team] = _teamSoldiers.GetValueOrDefault(u.Team) + 1;
            }
            foreach (var boat in Boats.All) // 0.40: people aboard a ship keep their place in the village
                foreach (var u in boat.Crew ?? (IEnumerable<Unit>)Array.Empty<Unit>())
                {
                    _teamWorkers[u.Team] = _teamWorkers.GetValueOrDefault(u.Team) + 1;
                    if (MilitaryRules.IsSoldier(u)) _teamSoldiers[u.Team] = _teamSoldiers.GetValueOrDefault(u.Team) + 1;
                }
        }
        return _teamWorkers.GetValueOrDefault(team);
    }

    readonly Dictionary<int, int> _teamSoldiers = new();

    /// <summary>0.31: soldiers of a team (part of <see cref="WorkerCount"/>; same cache).</summary>
    public int SoldierCount(int team)
    {
        CountWorkers(team);
        return _teamSoldiers.GetValueOrDefault(team);
    }

    /// <summary>Removes a unit (everybody is told). Returns false if there is no such unit.</summary>
    public bool RemoveUnit(long id)
    {
        if (Units.Get(id) is { Cart: true } carter) // 0.45: dead or gone: the handcart goes back into the stock
        {
            ReturnCart(carter);
            _unitsDirty.Remove(id);
        }
        if (!Units.Remove(id)) return false;
        _brains.Remove(id);
        Sink?.Broadcast(new UnitRemovedEvent(id));
        return true;
    }

    // ---------------------------------------------------------------- level of detail

    double _lodTimer;

    /// <summary>
    /// The ONE near test of the simulation levels (units, buildings, power, despawn): a point within
    /// <paramref name="radius"/> of any player's hero, or (0.37) within radius − CameraFocusRules.NearMargin of any
    /// player's camera point (free camera included; none while zoomed far out; GameAuthority.CameraFocus.cs).
    /// </summary>
    bool NearAnyPlayer(double x, double z, double radius)
    {
        double r2 = radius * radius;
        foreach (var p in _players.Values)
        {
            double dx = p.X - x, dz = p.Z - z;
            if (dx * dx + dz * dz <= r2) return true;
        }
        if (_cameraList.Count == 0) return false;
        double cr = CameraFocusRules.NearRadius(radius), c2 = cr * cr;
        foreach (var c in _cameraList)
        {
            double dx = c.X - x, dz = c.Z - z;
            if (dx * dx + dz * dz <= c2) return true;
        }
        return false;
    }

    /// <summary>Twice a second: which units run the full and which the coarse simulation.</summary>
    void ClassifyUnits(double dt, UnitBrain[] list)
    {
        _lodTimer -= dt;
        if (_lodTimer > 0) return;
        _lodTimer = 0.5;
        RefreshCameraList(); // 0.37: camera points of players that left or walked away from them drop out
        int active = 0;
        foreach (var b in list)
        {
            var u = b.Unit;
            if (b.Coarse)
            {
                if (NearAnyPlayer(u.X, u.Z, UnitLod.ActiveRadius)) Reconstruct(u, b);
            }
            else if (!NearAnyPlayer(u.X, u.Z, UnitLod.CoarseRadius))
            {
                b.Coarse = true;
                b.CoarseAcc = (u.Id % 16) / 16.0 * UnitLod.CoarseInterval;
                b.Path = null;
                b.HasGoal = false;
            }
            if (!b.Coarse) active++;
        }
        UnitStats.ActiveUnits = active;
        UnitStats.CoarseUnits = list.Length - active;
    }

    /// <summary>A coarse unit comes into a player's range: a plausible free position and a fresh path.</summary>
    void Reconstruct(Unit u, UnitBrain b)
    {
        b.Coarse = false;
        b.CoarseAcc = 0;
        b.Path = null;
        b.HasGoal = false;
        b.Tries = 0;
        b.Stuck = 0;
        var (fx, fz) = FlightRules.Flies(u) ? (u.X, u.Z) : FreeSpot(u.X, u.Z);
        if (fx != u.X || fz != u.Z)
        {
            u.X = fx;
            u.Z = fz;
        }
        UnitStats.Reconstructed++;
    }

    /// <summary>Coarse walking: straight at a reduced speed, no path search; around water and cliffs from corner to corner of a route.</summary>
    WalkResult CoarseWalk(Unit u, UnitBrain b, double x, double z, double reach, double dt)
    {
        b.Path = null;
        if (!b.HasGoal || Dist(b.GoalX, b.GoalZ, x, z) > 0.5)
        {
            if (!b.HasGoal || b.Way == null || Dist(b.WayX, b.WayZ, x, z) > RouteGoalSlack) ForgetRoute(b);
            (b.HasGoal, b.GoalX, b.GoalZ) = (true, x, z);
        }
        double left = UnitRules.Speed * UnitLod.CoarseSpeedFactor * SpeedOf(u) * dt;
        for (int legs = 0; legs < 8 && left > 1e-9; legs++)
        {
            if (!b.LegKnown)
                switch (RouteStep(u, b, x, z)) // GameAuthority.Routes.cs
                {
                    case RouteState.Wait:
                        u.Activity = UnitActivity.Idle;
                        return WalkResult.Walking;
                    case RouteState.None:
                        return Fail(u, b);
                }
            var (tx, tz) = b.LegLast ? (x, z) : (b.LegX, b.LegZ);
            double dx = tx - u.X, dz = tz - u.Z, d = Math.Sqrt(dx * dx + dz * dz), move = Math.Min(left, d);
            if (d > 1e-9)
            {
                u.X += dx / d * move;
                u.Z += dz / d * move;
                Face(u, dx, dz);
            }
            left -= move;
            if (b.LegLast || move < d) break;
            LegEnded(u, b);
        }
        u.Activity = UnitActivity.Walk;
        if (Dist(u.X, u.Z, x, z) > reach) return WalkResult.Walking;
        StopWalking(b);
        return WalkResult.Arrived;
    }

    // ---------------------------------------------------------------- node caches

    /// <summary>Facts of a node, cached per unit (the node lookup builds nodes from the generator).</summary>
    bool NodeFactsOf(UnitBrain b, ResourceId id, out NodeFacts facts)
    {
        if (b.FactsId == id)
        {
            facts = b.Facts;
            return true;
        }
        if (!Nodes.TryGet(id, out facts)) return false;
        b.FactsId = id;
        b.Facts = facts;
        return true;
    }

    readonly Dictionary<(long, long, long), List<(ResourceId, NodeFacts)>> _areaNodes = new();

    /// <summary>
    /// Nodes.Near (present and depleted nodes) for a work area, cached: units working the same node
    /// ask with the same centre (the node), and node facts never change (depletion is checked by the caller).
    /// </summary>
    List<(ResourceId Id, NodeFacts Facts)> NodesAround(double x, double z, double radius)
    {
        var key = ((long)Math.Round(x * 100), (long)Math.Round(z * 100), (long)Math.Round(radius * 100));
        if (_areaNodes.TryGetValue(key, out var hit)) return hit;
        if (_areaNodes.Count >= 4096) _areaNodes.Clear();
        var list = new List<(ResourceId, NodeFacts)>(Nodes.Near(x, z, radius));
        _areaNodes[key] = list;
        return list;
    }

    bool NodeCandidate(Unit u, UnitBrain b, ResourceId id, NodeFacts f) =>
        id.Kind == u.GatherKind && f.Def != null && !TreeKinds.IsBush(f.Def) && !NodeGone(id) && !(b.HasSkip && b.Skip.Contains(id))
        && (u.Carry == null || CarriesYieldOf(u, f.Def))
        && ForestAllows(u, id, f) && !(u.Auto && RiseTo(u, f.X, f.Z) > MaxTargetRise) && !DangerAt(u.Team, f.X, f.Z); // 0.36: protected forest, woodcutter huts, slopes, danger

    /// <summary>Coarse units look for the next node within this radius of the last one (full simulation: UnitRules.NextNodeRadius).</summary>
    const double CoarseNextNodeRadius = 16;

    /// <summary>
    /// Coarse: the next node by probing the node grid in square rings around the work area, nearest
    /// rings first (stops one ring after the first hit) — no list of the whole area.
    /// </summary>
    ResourceId? CoarseFindNode(Unit u, UnitBrain b, double ax, double az, double radius, out NodeFacts facts)
    {
        facts = default;
        int grid = u.GatherKind == ResourceKind.Tree ? ResourceId.TreeGrid : ResourceId.RockGrid;
        long cx = (long)Math.Floor(ax / grid), cz = (long)Math.Floor(az / grid);
        int rings = (int)Math.Ceiling((radius + 3) / grid);
        double best = double.MaxValue;
        ResourceId? found = null;
        int stopAfter = int.MaxValue;
        for (int r = 0; r <= rings && r <= stopAfter; r++)
        {
            for (long gz = cz - r; gz <= cz + r; gz++)
            for (long gx = cx - r; gx <= cx + r; gx++)
            {
                if (Math.Max(Math.Abs(gx - cx), Math.Abs(gz - cz)) != r) continue;
                var id = new ResourceId(u.GatherKind, gx, gz);
                if (!Nodes.TryGet(id, out var f) || !NodeCandidate(u, b, id, f)) continue;
                if (Dist(f.X, f.Z, ax, az) > radius + f.ReachRadius) continue;
                double d = Dist(u.X, u.Z, f.X, f.Z) + NodeClaims(id, u) * 6.0;
                if (d >= best) continue;
                best = d;
                found = id;
                facts = f;
                stopAfter = Math.Min(stopAfter, r + 1);
            }
        }
        return found;
    }

    readonly Dictionary<ResourceId, int> _claims = new();
    double _claimsTime = double.NegativeInfinity;

    /// <summary>Units working on (or walking to) a node besides <paramref name="self"/>; recounted at most four times a second.</summary>
    int NodeClaims(ResourceId id, Unit self)
    {
        double now = Changes.Now;
        if (now - _claimsTime > 0.25 || now < _claimsTime)
        {
            _claimsTime = now;
            _claims.Clear();
            foreach (var b in SimList())
                if (b.Unit.Node is { } n) _claims[n] = _claims.GetValueOrDefault(n) + 1;
        }
        int c = _claims.GetValueOrDefault(id);
        if (self != null && self.Node == id) c--;
        return Math.Max(0, c);
    }

    void ClaimNode(ResourceId id) => _claims[id] = _claims.GetValueOrDefault(id) + 1;


    // ---------------------------------------------------------------- drop-offs

    int _dropOffsGen;

    /// <summary>0.52.1: a worker this much farther from his drop-off than he already was (m) has worked elsewhere: the nearest one is looked for again.</summary>
    const double DropOffMoved = 6;

    /// <summary>
    /// The drop-off found last time for this unit while the list of drop-offs is unchanged and he comes closer to it (else the
    /// nearest). 0.52.1: before, he kept it for good and walked past a near town centre to the store of his former work.
    /// </summary>
    Building CachedDropOff(Unit u, UnitBrain b, out Footprint footprint)
    {
        NearestDropOffList();
        if (b.DropGen == _dropOffsGen && b.Drop != null)
        {
            double away = b.DropFoot.DistanceTo(u.X, u.Z);
            if (away <= b.DropNear + DropOffMoved)
            {
                b.DropNear = Math.Min(b.DropNear, away);
                footprint = b.DropFoot;
                return b.Drop;
            }
        }
        b.Drop = NearestDropOff(u, out footprint, byWay: true);
        b.DropNear = b.Drop == null ? 0 : footprint.DistanceTo(u.X, u.Z);
        b.DropFoot = footprint;
        b.DropGen = _dropOffsGen;
        return b.Drop;
    }

    readonly List<(Building B, Footprint F)> _dropOffs = new();
    double _dropOffsTime = double.NegativeInfinity;
    int _dropOffsBuildings = -1;

    void NearestDropOffList()
    {
        double now = Changes.Now;
        if (now - _dropOffsTime <= 1.0 && now >= _dropOffsTime && _dropOffsBuildings == Buildings.All.Count) return;
        _dropOffsTime = now;
        _dropOffsBuildings = Buildings.All.Count;
        int before = _dropOffs.Count;
        long sig = 0, oldSig = _dropOffsSig;
        _dropOffs.Clear();
        foreach (var b in Buildings.All)
        {
            if (!DropOffCheck(b)) continue;
            var f = b.GetFootprint();
            _dropOffs.Add((b, f));
            sig = sig * 31 + b.Id + (long)(f.X0 * 7 + f.Z0 * 13);
        }
        _dropOffsSig = sig;
        if (sig != oldSig || before != _dropOffs.Count) _dropOffsGen++;
    }

    long _dropOffsSig;

    /// <summary>The nearest drop-off building (list refreshed every second and when buildings come or go); byWay: around rivers and cliffs, null when none can be walked to.</summary>
    Building NearestDropOff(Unit u, out Footprint footprint, bool byWay = false)
    {
        NearestDropOffList();
        Building best = null;
        footprint = default;
        double bestD = double.MaxValue;
        foreach (var (b, f) in _dropOffs)
        {
            double d = f.DistanceTo(u.X, u.Z);
            if (byWay && d < bestD) d += WayExtra(u.X, u.Z, f.CenterX, f.CenterZ);
            if (d < bestD)
            {
                bestD = d;
                best = b;
                footprint = f;
            }
        }
        return best;
    }

    // ---------------------------------------------------------------- path cache and budget

    readonly Dictionary<(long, long, long, long), (double Time, List<NavPoint> Path)> _pathCache = new();
    int _pathCacheBuildings = -1;
    long _pathCacheBuildingIds;

    // 0.37: search work per step in expanded states: UnitSearchExpandPerStep, UnitSearchExpandMax in the step after units
    // had to wait for a search (deterministic; the old millisecond budget made paths depend on the machine's load).
    int _searchBudget = UnitSearchExpandPerStep;
    bool _searchWanted;
    double _lastOtherMs;
    /// <summary>0.37: states expanded in this step (all searches; long ones also in _longExpanded).</summary>
    int _stepExpanded, _longExpanded;

    void PlanSearchBudget()
    {
        _searchBudget = _searchWanted ? UnitSearchExpandMax : UnitSearchExpandPerStep;
        _searchWanted = false;
        _stepExpanded = _longExpanded = 0;
    }

    bool SearchBudgetLeft()
    {
        // 0.35: on the terrain levels a few searches go round a cliff through a passage (thousands of expansions, many
        // steps). They no longer hold the running slots of the short ones: only searches below LongSearch count against
        // UnitSearchesRunning (long ones have their own cap), and long ones get at most half of the step's search work.
        int shortRunning = 0, longRunning = 0;
        foreach (var r in _searching)
            if (r.Search != null && r.Search.Expanded > LongSearch) longRunning++;
            else shortRunning++;
        bool left = _unitSearches < UnitSearchesPerTick && shortRunning < UnitSearchesRunning && longRunning < 2 * UnitSearchesRunning
            && _stepExpanded < _searchBudget;
        if (!left) _searchWanted = true;
        return left;
    }

    /// <summary>0.35: a search past this many expansions is a long one (a detour round a cliff, see SearchBudgetLeft).</summary>
    const int LongSearch = 1000;
    /// <summary>Search time of long searches in this step (statistics).</summary>
    long _longSearchTicks;
    /// <summary>0.37: states one call of NavSearch.Step expands at most (the budget is checked between slices).</summary>
    public const int SearchSlice = 64;

    /// <summary>Runs a search in slices while the step's search work lasts; true when it is finished.</summary>
    bool RunSearch(UnitBrain b)
    {
        var search = b.Search;
        bool done = search.Status != NavStatus.Searching;
        int longBudget = _searchBudget / 2;
        if (!done && (_stepExpanded >= _searchBudget || search.Expanded > LongSearch && _longExpanded >= longBudget))
        {
            _searchWanted = true;
            return false;
        }
        long t0 = Stopwatch.GetTimestamp();
        int ex0 = search.Expanded;
        while (!done)
        {
            int before = search.Expanded;
            bool isLong = before > LongSearch;
            int room = isLong ? Math.Min(_searchBudget - _stepExpanded, longBudget - _longExpanded) : _searchBudget - _stepExpanded;
            done = search.Step(Math.Max(1, Math.Min(SearchSlice, room)));
            int n = search.Expanded - before;
            _stepExpanded += n;
            if (isLong) _longExpanded += n;
            if (_stepExpanded >= _searchBudget) break;
            if (search.Expanded > LongSearch && _longExpanded >= longBudget) break; // 0.35
        }
        long spent = Stopwatch.GetTimestamp() - t0;
        UnitStats.SearchExpanded += search.Expanded - ex0;
        _unitSearchTicks += spent; // statistics only (benchmark, profiler)
        if (search.Expanded > LongSearch) _longSearchTicks += spent;
        if (done) _searching.Remove(b);
        else _searching.Add(b);
        return done;
    }

    /// <summary>Units with a search in progress (at most UnitSearchesRunning; new searches wait).</summary>
    readonly HashSet<UnitBrain> _searching = new();

    void PruneSearches() => _searching.RemoveWhere(b => b.Search == null || b.Coarse || Units.Get(b.Unit.Id) != b.Unit);

    (long, long, long, long) PathKey(double sx, double sz, double gx, double gz) =>
        ((long)Math.Floor(sx / PathCell), (long)Math.Floor(sz / PathCell), (long)Math.Floor(gx), (long)Math.Floor(gz));

    void CheckPathCache()
    {
        int n = Buildings.All.Count;
        long ids = 0;
        foreach (var b in Buildings.All) ids = ids * 31 + b.Id + b.X * 7 + b.Z * 13 + b.Level;
        if (n == _pathCacheBuildings && ids == _pathCacheBuildingIds) return;
        _pathCache.Clear();
        _pathCacheBuildings = n;
        _pathCacheBuildingIds = ids;
    }

    double _pathCacheChecked = double.NegativeInfinity;

    /// <summary>A recent path from the same 2 m start cell to the same goal (shared, read only), or null.</summary>
    List<NavPoint> CachedPath(double sx, double sz, double gx, double gz)
    {
        double now = Changes.Now;
        if (now - _pathCacheChecked > 0.5 || now < _pathCacheChecked)
        {
            _pathCacheChecked = now;
            CheckPathCache();
        }
        if (!_pathCache.TryGetValue(PathKey(sx, sz, gx, gz), out var hit)) return null;
        if (now - hit.Time > PathCacheSeconds || now < hit.Time) return null;
        // The first waypoint must be a short straight step away (the start cell is 2 m wide).
        if (hit.Path.Count == 0 || Dist(sx, sz, hit.Path[0].X, hit.Path[0].Z) > 12) return null;
        UnitStats.PathCacheHits++;
        return hit.Path;
    }

    void StorePath(double sx, double sz, double gx, double gz, NavSearch s)
    {
        if (s.Status != NavStatus.Found || s.Path.Count == 0) return;
        if (_pathCache.Count >= PathCacheLimit) _pathCache.Clear();
        _pathCache[PathKey(sx, sz, gx, gz)] = (Changes.Now, s.Path);
    }

    // ---------------------------------------------------------------- ground heights for unit paths

    /// <summary>
    /// Terrain heights for the units' path searches, sampled lazily on a 0.5 m lattice and
    /// interpolated bilinearly (the generator's noise is expensive; a straight-line check samples
    /// every 0.2 m). Tiles of 32 m; the cache starts over when it holds too many.
    /// </summary>
    sealed class GroundCache
    {
        const double Step = 0.5;
        const int TileBits = 6, TileSize = 1 << TileBits, TileMask = TileSize - 1;
        const int MaxTiles = 1024;
        readonly Func<double, double, float> _src;
        readonly Dictionary<(int, int), float[]> _tiles = new();

        public GroundCache(Func<double, double, float> src) => _src = src;
        public void Clear() => _tiles.Clear(); // 0.40: piers changed the ground

        public float Height(double x, double z)
        {
            double fx = x / Step, fz = z / Step;
            int ix = (int)Math.Floor(fx), iz = (int)Math.Floor(fz);
            float tx = (float)(fx - ix), tz = (float)(fz - iz);
            float h00 = Point(ix, iz), h10 = Point(ix + 1, iz), h01 = Point(ix, iz + 1), h11 = Point(ix + 1, iz + 1);
            return (h00 * (1 - tx) + h10 * tx) * (1 - tz) + (h01 * (1 - tx) + h11 * tx) * tz;
        }

        float Point(int ix, int iz)
        {
            var key = (ix >> TileBits, iz >> TileBits);
            if (!_tiles.TryGetValue(key, out var tile))
            {
                if (_tiles.Count >= MaxTiles) _tiles.Clear();
                tile = new float[TileSize * TileSize];
                Array.Fill(tile, float.NaN);
                _tiles[key] = tile;
            }
            int i = (iz & TileMask) * TileSize + (ix & TileMask);
            float h = tile[i];
            if (float.IsNaN(h)) tile[i] = h = _src(ix * Step, iz * Step);
            return h;
        }
    }

    GroundCache _groundCache;
    Func<double, double, float> _groundCacheSrc;
    /// <summary>0.47: the delegate of <see cref="_groundCache"/> (made once per cache, not per call).</summary>
    Func<double, double, float> _groundCacheFn;
    static readonly Func<double, double, float> FlatGround = (_, _) => 1f;

    Func<double, double, float> UnitGround()
    {
        if (GroundAt == null) return FlatGround;
        if (_groundCache == null || _groundCacheSrc != GroundAt)
        {
            _groundCacheSrc = GroundAt;
            _groundCache = new GroundCache(GroundAt);
            _groundCacheFn = null;
        }
        return _groundCacheFn ??= _groundCache.Height;
    }

    // ---------------------------------------------------------------- tree and rock obstacles for unit paths

    const double ObstacleCell = 4, ObstacleSeconds = 15;
    const int ObstacleTileShift = 2, ObstacleTileCells = 1 << ObstacleTileShift;
    const double ObstacleTile = ObstacleCell * ObstacleTileCells;

    /// <summary>Present trees and rocks of a 16 m tile in 4 m cells (positions and trunk/rock radius).</summary>
    sealed class ObstacleTileData
    {
        public long TX, TZ;
        public double Time;
        public readonly List<(double X, double Z, double R)>[] Cells = new List<(double, double, double)>[ObstacleTileCells * ObstacleTileCells];
    }

    readonly Dictionary<(long, long), ObstacleTileData> _obstacleTiles = new();
    ObstacleTileData _lastTile;
    NavWorld _unitNav;
    Func<double, double, float> _unitNavGround;

    /// <summary>True if a circle touches a present tree trunk or rock (NavWorld.Natural of the units).</summary>
    internal bool ObstacleAt(double x, double z, float rad)
    {
        if (Caves != null && Caves.WallAt(x, z, rad)) return true; // 0.16: cave walls (GameAuthority.Caves.cs)
        if (Settlements != null && SettlementBuildingAt(x, z, rad)) return true; // 0.18: NPC settlement buildings (GameAuthority.Factions.cs)
        long kx = (long)Math.Floor(x / ObstacleCell), kz = (long)Math.Floor(z / ObstacleCell);
        ObstacleTileData left = null, right = null; // 0.49: the (up to two) tiles of a row are looked up once, not once per cell
        long row = long.MinValue, tx0 = (kx - 1) >> ObstacleTileShift;
        for (long gz = kz - 1; gz <= kz + 1; gz++)
        for (long gx = kx - 1; gx <= kx + 1; gx++)
        {
            long tx = gx >> ObstacleTileShift, tz = gz >> ObstacleTileShift; // rounds down below 0 too
            if (tz != row) (row, left, right) = (tz, null, null);
            var tile = tx == tx0 ? left ??= ObstacleTileAt(tx, tz) : right ??= ObstacleTileAt(tx, tz);
            var list = tile.Cells[(int)(gz & ObstacleTileCells - 1) * ObstacleTileCells + (int)(gx & ObstacleTileCells - 1)];
            if (list == null) continue;
            foreach (var c in list)
            {
                double dx = x - c.X, dz = z - c.Z, min = rad + c.R;
                if (dx * dx + dz * dz < min * min) return true;
            }
        }
        return false;
    }

    ObstacleTileData ObstacleTileAt(long tx, long tz)
    {
        double now = Changes.Now;
        var t = _lastTile;
        if (t == null || t.TX != tx || t.TZ != tz)
        {
            if (!_obstacleTiles.TryGetValue((tx, tz), out t)) t = null;
        }
        if (t != null && now - t.Time < ObstacleSeconds && now >= t.Time)
        {
            _lastTile = t;
            return t;
        }
        if (_obstacleTiles.Count > 16384) _obstacleTiles.Clear();
        t = new ObstacleTileData { TX = tx, TZ = tz, Time = now };
        double x0 = tx * ObstacleTile, z0 = tz * ObstacleTile;
        foreach (var (id, f) in Nodes.Near(x0 + ObstacleTile / 2, z0 + ObstacleTile / 2, ObstacleTile * 0.71))
        {
            if (f.X < x0 || f.X >= x0 + ObstacleTile || f.Z < z0 || f.Z >= z0 + ObstacleTile || NodeGone(id)) continue;
            int cx = Math.Clamp((int)Math.Floor((f.X - x0) / ObstacleCell), 0, ObstacleTileCells - 1);
            int cz = Math.Clamp((int)Math.Floor((f.Z - z0) / ObstacleCell), 0, ObstacleTileCells - 1);
            (t.Cells[cz * ObstacleTileCells + cx] ??= new List<(double, double, double)>(1)).Add((f.X, f.Z, f.ReachRadius));
        }
        _obstacleTiles[(tx, tz)] = t;
        _lastTile = t;
        return t;
    }

    /// <summary>A node at (x, z) is gone: its tile is read again when needed.</summary>
    void ForgetObstacles(double x, double z)
    {
        var key = ((long)Math.Floor(x / ObstacleTile), (long)Math.Floor(z / ObstacleTile));
        _obstacleTiles.Remove(key);
        if (_lastTile != null && _lastTile.TX == key.Item1 && _lastTile.TZ == key.Item2) _lastTile = null;
    }

    // ---------------------------------------------------------------- separation

    const int SepGridMax = 1 << 18;
    int[] _sepNext = Array.Empty<int>();
    int[] _sepGrid = Array.Empty<int>();
    // 0.19: open-addressing hash of the 1 m cells when the active units are spread out (players far apart,
    // e.g. at both ends of a 100 000 m world); replaced a Dictionary<(int, int), int> that cost 1.5 ms a step at 3 000 units.
    long[] _sepKeys = Array.Empty<long>();
    int[] _sepHeads = Array.Empty<int>();
    int _sepMask;

    static long SepKey(int cx, int cz) => ((long)cx << 32) | (uint)cz;

    static int SepSlot(long key, int mask)
    {
        ulong h = (ulong)key * 0x9E3779B97F4A7C15UL;
        return (int)(h >> 40) & mask;
    }

    /// <summary>Clears the cell hash for <paramref name="count"/> units (load factor at most 1/2).</summary>
    void SepHashReset(int count)
    {
        int cap = 64;
        while (cap < count * 2) cap <<= 1;
        if (_sepKeys.Length < cap)
        {
            _sepKeys = new long[cap];
            _sepHeads = new int[cap];
        }
        else cap = _sepKeys.Length;
        _sepMask = cap - 1;
        Array.Fill(_sepHeads, -1, 0, cap);
    }

    /// <summary>Slot of the cell (cx, cz): its own, or the empty one where it would go (head -1).</summary>
    int SepHashFind(int cx, int cz)
    {
        long key = SepKey(cx, cz);
        int i = SepSlot(key, _sepMask);
        while (_sepHeads[i] >= 0 && _sepKeys[i] != key) i = (i + 1) & _sepMask;
        _sepKeys[i] = key; // harmless for an empty slot that stays empty (head -1)
        return i;
    }

    // 0.19: positions, weights and ids of the fully simulated units in flat arrays (compact, in list order) while
    // they are pushed apart: same order and results as before, without chasing brain -> unit references per pair.
    Unit[] _sepUnit = Array.Empty<Unit>();
    double[] _sepX = Array.Empty<double>(), _sepZ = Array.Empty<double>(), _sepW = Array.Empty<double>();
    long[] _sepId = Array.Empty<long>();

    /// <summary>Units standing too close are pushed apart a little (no hard blocking); fully simulated units only (spatial hash).</summary>
    void SeparateUnits(double dt, UnitBrain[] list)
    {
        if (list.Length < 2) return;
        if (_sepUnit.Length < list.Length)
        {
            int cap = Math.Max(list.Length, _sepUnit.Length * 2);
            _sepUnit = new Unit[cap];
            _sepX = new double[cap];
            _sepZ = new double[cap];
            _sepW = new double[cap];
            _sepId = new long[cap];
            _sepNext = new int[cap];
        }
        // Bounds of the fully simulated units: a flat grid of 1 m cells when small, a hash of the cells otherwise.
        int active = 0, x0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, z1 = int.MinValue;
        for (int i = 0; i < list.Length; i++)
        {
            if (list[i].Coarse || list[i].Unit.Activity == UnitActivity.Inside) continue; // 0.13: inside a mine
            var u = list[i].Unit;
            _sepUnit[active] = u;
            _sepX[active] = u.X;
            _sepZ[active] = u.Z;
            _sepW[active] = MilitaryRules.IsSiege(u) ? 0.02 : u.Activity is UnitActivity.Work or UnitActivity.Handle ? 0.2 : 1; // working units stand their ground; walking ones step aside; 0.36: rams are not shoved (into walls)
            _sepId[active] = u.Id;
            active++;
            int cx = (int)Math.Floor(u.X), cz = (int)Math.Floor(u.Z);
            x0 = Math.Min(x0, cx);
            z0 = Math.Min(z0, cz);
            x1 = Math.Max(x1, cx);
            z1 = Math.Max(z1, cz);
        }
        if (active < 2)
        {
            Array.Clear(_sepUnit, 0, active);
            return;
        }
        x0--;
        z0--;
        int w = x1 - x0 + 2, h = z1 - z0 + 2;
        bool flat = (long)w * h <= SepGridMax;
        if (flat)
        {
            if (_sepGrid.Length < w * h) _sepGrid = new int[Math.Max(w * h, Math.Min(SepGridMax, _sepGrid.Length * 2))];
            Array.Fill(_sepGrid, -1, 0, w * h);
        }
        else SepHashReset(active);
        double[] sx = _sepX, sz = _sepZ, sw = _sepW;
        int[] next = _sepNext;
        for (int i = 0; i < active; i++)
        {
            int cx = (int)Math.Floor(sx[i]), cz = (int)Math.Floor(sz[i]);
            if (flat)
            {
                int cell = (cz - z0) * w + (cx - x0);
                next[i] = _sepGrid[cell];
                _sepGrid[cell] = i;
            }
            else
            {
                int slot = SepHashFind(cx, cz);
                next[i] = _sepHeads[slot];
                _sepHeads[slot] = i;
            }
        }
        double min = UnitRules.Radius * 2 + 0.1, min2 = min * min, push = 1.2 * dt;
        for (int i = 0; i < active; i++)
        {
            int kx = (int)Math.Floor(sx[i]), kz = (int)Math.Floor(sz[i]);
            for (int gz = kz - 1; gz <= kz + 1; gz++)
            for (int gx = kx - 1; gx <= kx + 1; gx++)
            {
                int j;
                if (flat)
                {
                    if (gx < x0 || gz < z0 || gx >= x0 + w || gz >= z0 + h) continue;
                    j = _sepGrid[(gz - z0) * w + (gx - x0)];
                }
                else if ((j = _sepHeads[SepHashFind(gx, gz)]) < 0) continue;
                for (; j >= 0; j = next[j])
                {
                    if (j <= i) continue;
                    double dx = sx[j] - sx[i], dz = sz[j] - sz[i], d2 = dx * dx + dz * dz;
                    if (d2 >= min2 || FlightRules.Flies(_sepUnit[i]) != FlightRules.Flies(_sepUnit[j])) continue; // 0.46: a drone flies over the others
                    double d = Math.Sqrt(d2);
                    if (d < 1e-4) (dx, dz, d) = ((_sepId[i] - _sepId[j]) % 2 == 0 ? 1 : -1, 0.5, 1.1);
                    double m = Math.Min(push, (min - d) * 0.5);
                    double wa = sw[i], wc = sw[j];
                    sx[i] -= dx / d * m * wa;
                    sz[i] -= dz / d * m * wa;
                    sx[j] += dx / d * m * wc;
                    sz[j] += dz / d * m * wc;
                }
            }
        }
        var ways = Ways; // 0.37: nobody is shoved onto or off a wall walk
        bool decks = ways.AnyDeck || ways.AnyGate;
        for (int i = 0; i < active; i++)
        {
            var u = _sepUnit[i];
            if (decks && (u.X != sx[i] || u.Z != sz[i]) && ways.OnWalkway(u.X, u.Z, u.Up) != ways.OnWalkway(sx[i], sz[i], u.Up))
            {
                _sepUnit[i] = null;
                continue;
            }
            if (u.X != sx[i]) u.X = sx[i];
            if (u.Z != sz[i]) u.Z = sz[i];
            _sepUnit[i] = null;
        }
    }

    // ---------------------------------------------------------------- network interest

    sealed class UnitWatcher
    {
        public readonly Dictionary<long, int> KnownRev = new();
        public readonly Dictionary<long, UnitPose> Sent = new();
    }

    readonly Dictionary<int, UnitWatcher> _watchers = new();
    readonly List<long> _dirtyList = new();
    int _syncCount;

    bool Watches(int netId) => !(HostSharesUnits && netId == NetConst.HostNetId);

    UnitWatcher WatcherOf(int netId)
    {
        if (!_watchers.TryGetValue(netId, out var w)) _watchers[netId] = w = new UnitWatcher();
        return w;
    }

    void FlushUnits()
    {
        if (_unitsDirty.Count == 0) return;
        _dirtyList.Clear();
        _dirtyList.AddRange(_unitsDirty);
        _unitsDirty.Clear();
        foreach (long id in _dirtyList)
        {
            var u = Units.Get(id);
            if (u == null) continue;
            var b = Brain(u);
            b.Rev++;
            Units.Touch(u);
            if (Sink == null) continue;
            foreach (var (netId, p) in _players)
            {
                if (!Watches(netId)) continue;
                if (!InUnitInterest(p, ViewCamera(netId), u, out _, out bool far) || far) continue; // 0.47.1: a far one with its next position (SendUnitMoves); told when the unit enters the player's area (0.37: or camera area)
                SendUnitState(netId, WatcherOf(netId), u, b.Rev);
            }
        }
    }

    /// <summary>The whole unit for one player. It carries the pose too: the next pose is compared with this one, else a turn back to the last sent pose would never go out.</summary>
    void SendUnitState(int netId, UnitWatcher w, Unit u, int rev)
    {
        w.KnownRev[u.Id] = rev;
        w.Sent[u.Id] = PoseOf(u);
        Sink.Send(netId, new UnitUpsertEvent(u.Clone()));
    }

    static UnitPose PoseOf(Unit u) => new(u.Id, Math.Round(u.X, 2), Math.Round(u.Z, 2), u.Facing, u.VX, u.VZ, u.Activity);

    readonly List<UnitPose> _poseBuf = new();
    readonly List<int> _gone = new();

    /// <summary>
    /// 0.36 (playtest: "nahe Wölfe und Banditen teleportieren sich"): enemies and soldiers run fast and turn often, so
    /// they go out with every sync (5 a second) in the whole interest area, not only within FastSyncRadius. They are few
    /// compared with workers, so the traffic stays small.
    /// </summary>
    static bool FastSyncAlways(Unit u) => CombatRules.IsHostile(u) || MilitaryRules.IsSoldier(u);

    /// <summary>Every UnitSyncInterval: per player the units in its interest area — catch-up state and moved positions.</summary>
    void SendUnitMoves()
    {
        _syncCount++;
        _gone.Clear();
        foreach (int id in _watchers.Keys)
            if (!_players.ContainsKey(id)) _gone.Add(id);
        foreach (int id in _gone) _watchers.Remove(id);
        if (Sink == null) return;
        var list = SimList();
        foreach (var (netId, p) in _players)
        {
            if (!Watches(netId)) continue;
            var w = WatcherOf(netId);
            var cam = ViewCamera(netId); // 0.37: units around the camera point too, every sync (GameAuthority.CameraFocus.cs)
            _poseBuf.Clear();
            foreach (var b in list)
            {
                var u = b.Unit;
                if (!InUnitInterest(p, cam, u, out bool fastSync, out bool far)) continue;
                if (far && (_syncCount + u.Id) % 5 != 0) continue; // 0.47.1: up to 400 m state and position once a second
                if (!w.KnownRev.TryGetValue(u.Id, out int rev) || rev != b.Rev)
                {
                    SendUnitState(netId, w, u, b.Rev);
                }
                // Farther units once a second (staggered by id).
                if (!fastSync && !FastSyncAlways(u) && (_syncCount + u.Id) % 5 != 0) continue;
                var pose = PoseOf(u);
                if (w.Sent.TryGetValue(u.Id, out var s) && Math.Abs(s.X - pose.X) < 0.01 && Math.Abs(s.Z - pose.Z) < 0.01 && s.Activity == pose.Activity
                    && Math.Abs(s.Facing - pose.Facing) < 0.05f && (s.VX != 0 || s.VZ != 0) == (pose.VX != 0 || pose.VZ != 0)) continue;
                w.Sent[u.Id] = pose;
                _poseBuf.Add(pose);
            }
            if (_poseBuf.Count > 0) Sink.Send(netId, new UnitPosesEvent(UnitPoseCodec.Encode(_poseBuf)));
        }
    }
}
