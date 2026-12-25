using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// Pathfinding for click-to-move (roadmap stage 30). Godot-free: the player uses it for every
// walking target (ground click, gathering, pile pickup, using a building), the core tests run it
// on synthetic worlds.
//
// A* on a local lattice (points every NavSearch.Cell metres) built on demand around start and
// goal (NavSearch.Margin cells around their bounding box, at most NavSearch.MaxSide cells a side).
// 0.40: the lattice lives in tiles that are allocated when the search first touches them, so the hero's searches may cover
// a far bigger area (NavLimits.Hero): before, a walk of more than about 116 m was a straight line into the next wall, and
// a detour of more than 12 m beside start and goal was "no way".
// A lattice point is a state per level (0 = ground, 1 = platforms, ...): it is passable if a
// figure of NavWorld.Radius standing there touches no tree trunk, no rock and no building of that
// level (buildings the figure walks over, platforms and stairs do not block). Moving between
// neighbours follows the walking rules: on the ground the rise must stay below the slope limit and
// water deeper than wading blocks (unless start or goal already lie in deep water: then it is
// swum, at double cost); on and around platforms and stairs every step goes through
// LevelRules.StepTo, so level +1 is only reached over stairs. Corners are not cut.
//
// The search runs in slices (Step) with a total budget of expansions; if it runs out or the goal
// cannot be reached, the path leads to the reachable point closest to the goal (Partial). The
// lattice path is smoothed by string pulling (a straight segment replaces a run of points when
// the walking rules allow every 0.2 m along it), so the figure walks natural lines.

/// <summary>Outcome of a <see cref="NavSearch"/>.</summary>
public enum NavStatus
{
    /// <summary>Still running (call <see cref="NavSearch.Step"/> again).</summary>
    Searching,
    /// <summary>A path to the goal (or to the free point next to a blocked goal).</summary>
    Found,
    /// <summary>No path within area and budget: the path leads as close as possible.</summary>
    Partial,
    /// <summary>Start and goal are too far apart for the local grid: the path is the straight line.</summary>
    TooFar,
}

/// <summary>A waypoint: position, level and height of the surface there.</summary>
public readonly record struct NavPoint(double X, double Z, int Level, float Height, bool OnStructure);

/// <summary>What the pathfinder needs to know about the world (all queries in world metres).</summary>
public sealed class NavWorld
{
    /// <summary>Ground height (required).</summary>
    public Func<double, double, float> Ground { get; init; }
    /// <summary>0.44: ground of a mine's rock fill (MineBodyRules; null = Ground). The client's hero walks on the drawn surface but must meet the server's fill.</summary>
    public Func<double, double, float> FillGround { get; init; }
    /// <summary>True if a circle (x, z, radius) touches a tree trunk or rock; null = none.</summary>
    public Func<double, double, float, bool> Natural { get; init; }
    /// <summary>Buildings (footprints block, platforms and stairs carry); null = none.</summary>
    public BuildingStore Buildings { get; init; }
    public float Radius { get; init; } = 0.3f;
    public float WaterLevel { get; init; } = 0f;
    /// <summary>Water deeper than this is swum (blocked unless start or goal lie in it).</summary>
    public float WadeDepth { get; init; } = 1.35f;
    /// <summary>Steepest climbable rise per metre (0.35: WalkRules.MaxGrade, 40°).</summary>
    public float MaxGrade { get; init; } = WalkRules.MaxGrade;
    /// <summary>0.14: buildings this walker passes through (gates for the own side); null = none.</summary>
    public Func<Building, bool> Passable { get; init; }
    /// <summary>
    /// 0.36 (workers): extra cost of steep but walkable ground. A step rising or falling more than <see cref="SlopeFree"/>
    /// per metre costs up to 1 + SlopeCost times its length (at the walking limit); straight shortcuts (no grid search,
    /// string pulling) are not taken over ground steeper than SlopeFree (measured over about a metre). 0 = off (hero).
    /// </summary>
    public float SlopeCost { get; init; }
    public float SlopeFree { get; init; } = 0.35f;
}

/// <summary>0.40: how far and how long a <see cref="NavSearch"/> looks.</summary>
public sealed record NavLimits(int Margin, int MaxSide, int Budget, double GoalSearch, bool Wide)
{
    /// <summary>Units: cheap local searches (as before 0.40).</summary>
    public static readonly NavLimits Unit = new(NavSearch.Margin, NavSearch.MaxSide, NavSearch.DefaultBudget, 3.0, false);
    /// <summary>
    /// The hero's click walks: detours of up to 120 m beside start and goal, walks of up to 2.5 km, a start pressed against
    /// an obstacle (see Seed), a target in the middle of a big building, an early end if the target is closed in.
    /// </summary>
    public static readonly NavLimits Hero = new(240, 5400, 200000, 12.0, true);
}

/// <summary>One path search (see the file header). Not thread-safe; create one per request.</summary>
public sealed class NavSearch
{
    public const double Cell = 0.5;
    /// <summary>Lattice cells added around the bounding box of start and goal (room for detours).</summary>
    public const int Margin = 24;
    /// <summary>Largest lattice side (cells); farther targets are walked in a straight line.</summary>
    public const int MaxSide = 280;
    /// <summary>Default total number of expanded states.</summary>
    public const int DefaultBudget = 40000;
    /// <summary>Notice for a click target that cannot be reached.</summary>
    public const string TextNoPath = "Kein Weg gefunden";

    /// <summary>Extra clearance of lattice points (m) so paths keep a little distance.</summary>
    const float GridClear = 0.06f;
    /// <summary>Extra clearance (m) when checking straight segments.</summary>
    const float LineClear = 0.02f;
    const float GradeSafety = 0.92f;
    const double Sample = 0.2;
    /// <summary>0.40 (hero): while the start touches an obstacle, the first half metre may come this much closer than the radius.</summary>
    const float StartSlack = 0.04f;
    /// <summary>0.40 (hero): states expanded before the search looks whether the target is closed in, and the size of that look (cells).</summary>
    const int ClosedCheckAfter = 3000, ClosedCheckCells = 4000;
    /// <summary>0.40 (hero): the target is closed in: give up after this many states without coming closer.</summary>
    const int ClosedPatience = 3000;

    const int TileShift = 4, TileSide = 1 << TileShift, TileCells = TileSide * TileSide;

    /// <summary>0.40: 16 × 16 lattice cells and what stands near them; the search arrays come with the first use.</summary>
    sealed class Tile
    {
        public float[] Ground;
        public float[] Steep; // gradient magnitude per lattice cell (NaN = not yet known)
        public byte[] Natural; // 0 unknown, 1 free, 2 blocked
        public bool[] BoxBlocked; // per state
        // Per state (cell × level).
        public float[] G;
        public int[] Parent;
        public float[] Height;
        public byte[] Flags; // 1 closed, 2 on structure, 4 deep
        /// <summary>Buildings within 1 m of the tile (null = none).</summary>
        public List<(Footprint F, int A, int B)> Boxes;
        public List<Footprint> Walk;
        /// <summary>0.49: the two lists of an earlier use, empty.</summary>
        public List<(Footprint F, int A, int B)> BoxesBefore;
        public List<Footprint> WalkBefore;
    }

    /// <summary>0.49: the lists of a search. A finished search gives them to the next one (a town starts dozens a second, each made about 10 KB).</summary>
    sealed class Workspace
    {
        const int MaxFree = 16;
        [ThreadStatic] static Stack<Workspace> _free;

        public readonly List<(Footprint F, int A, int B)> Boxes = new();
        public readonly List<Footprint> Walk = new();
        public readonly HashSet<(int, int)> Decks = new();
        public readonly Dictionary<(int, int), float> PathCells = new();
        public readonly PriorityQueue<int, float> Open = new();
        public readonly Stack<Tile> Tiles = new();
        // 0.51: the found way on its way from states to waypoints.
        public readonly List<int> States = new();
        public readonly List<(double X, double Z, Stand S)> Points = new(), Runs = new();
        public Tile[] Grid = Array.Empty<Tile>();

        public static Workspace Rent() => _free is { Count: > 0 } ? _free.Pop() : new Workspace();

        public void Return()
        {
            Boxes.Clear();
            Walk.Clear();
            Decks.Clear();
            PathCells.Clear();
            Open.Clear();
            _free ??= new Stack<Workspace>();
            if (_free.Count < MaxFree) _free.Push(this);
        }
    }

    readonly struct Stand
    {
        public readonly float H;
        public readonly int Level;
        public readonly bool On;
        public readonly bool Deep;
        public Stand(float h, int level, bool on, bool deep = false)
        {
            H = h;
            Level = level;
            On = on;
            Deep = deep;
        }
    }

    readonly NavWorld _w;
    readonly int _x0, _z0, _nx, _nz, _levels, _minLevel;
    readonly double _sx, _sz, _gx, _gz;
    readonly Stand _start;
    readonly bool _allowWater;
    readonly int _budget;
    readonly int _goalLevel;
    Workspace _space;
    readonly List<(Footprint F, int A, int B)> _boxes;
    readonly List<Footprint> _walk;
    /// <summary>0.37: wall walk decks (footprint grown by WalkwayRules.Margin): the level rules apply there too.</summary>
    readonly HashSet<(int, int)> _decks;
    /// <summary>0.44: finished paths ("Kiesweg") in the area: 1 m cell → speed factor (null = none). Steps on them cost less.</summary>
    Dictionary<(int, int), float> _pathCells;
    float _pathMax = 1f;
    /// <summary>
    /// 0.44: a path may give a quicker way than the straight line: the distance estimate is then scaled down to the fastest
    /// path (and a weight above 1 dropped), or the search would run straight at the goal and never look at the path.
    /// </summary>
    bool _pathHelps;

    readonly NavLimits _limits;
    /// <summary>The first <see cref="_tileCount"/> are this search's; null = none, or the search is finished.</summary>
    Tile[] _tiles;
    readonly int _tx, _tileCount;
    bool _closedChecked, _goalClosed;
    HashSet<int> _goalSeen;
    Queue<int> _goalQueue;
    /// <summary>0.40 (hero): the found way is straightened piece by piece: its corners, the one reached and the one tried next.</summary>
    List<(double X, double Z, Stand S)> _runs;
    int _runAt, _runTry;
    NavStatus _runStatus;
    int _bestAt;
    bool _seeded;
    readonly PriorityQueue<int, float> _open;
    int _startCell, _goalCell;
    int _best = -1;
    double _bestH = double.MaxValue;
    double _endX, _endZ;

    public NavStatus Status { get; private set; } = NavStatus.Searching;
    /// <summary>Waypoints after the start (the last one is the end of the path); empty = stay.</summary>
    public List<NavPoint> Path { get; } = new();
    /// <summary>States expanded so far.</summary>
    public int Expanded { get; private set; }
    /// <summary>
    /// Weight of the distance estimate (1 = shortest path). Above 1 the search expands far fewer
    /// states in cluttered ground for a slightly longer path (0.12: worker units use 1.3).
    /// </summary>
    public float HeuristicWeight { get; init; } = 1f;
    /// <summary>The goal lay in an obstacle; the path ends at the nearest free point instead.</summary>
    public bool GoalMoved { get; private set; }
    /// <summary>Total length of the path (m), from the start.</summary>
    public double Length { get; private set; }

    /// <summary>
    /// Prepares a search from (sx, sz) standing at height <paramref name="startHeight"/> on
    /// <paramref name="startLevel"/> (on a platform or stairs: <paramref name="onStructure"/>) to (gx, gz)
    /// on <paramref name="goalLevel"/> (-1 = any level there).
    /// Short or impossible ones may already be finished afterwards (straight line, too far).
    /// </summary>
    public NavSearch(NavWorld world, double sx, double sz, float startHeight, int startLevel, bool onStructure,
        double gx, double gz, int goalLevel = -1, int budget = DefaultBudget, NavLimits limits = null)
    {
        _w = world;
        _limits = limits ?? NavLimits.Unit;
        _goalLevel = goalLevel;
        _sx = sx;
        _sz = sz;
        _gx = gx;
        _gz = gz;
        _budget = Math.Max(1, budget);
        _minLevel = Math.Min(LevelRules.Min, 0);
        _levels = Math.Max(LevelRules.Max, 0) - _minLevel + 1;
        startLevel = Math.Clamp(startLevel, _minLevel, _minLevel + _levels - 1);
        _start = new Stand(startHeight, startLevel, onStructure, !onStructure && Deep(world.Ground(sx, sz)));

        int ax = (int)Math.Round(sx / Cell), az = (int)Math.Round(sz / Cell);
        int bx = (int)Math.Round(gx / Cell), bz = (int)Math.Round(gz / Cell);
        _x0 = Math.Min(ax, bx) - _limits.Margin;
        _z0 = Math.Min(az, bz) - _limits.Margin;
        _nx = Math.Max(ax, bx) + _limits.Margin - _x0 + 1;
        _nz = Math.Max(az, bz) + _limits.Margin - _z0 + 1;
        _allowWater = _start.Deep || Deep(world.Ground(gx, gz));
        _endX = gx;
        _endZ = gz;
        if (_nx > _limits.MaxSide || _nz > _limits.MaxSide)
        {
            Status = NavStatus.TooFar;
            Path.Add(new NavPoint(gx, gz, 0, world.Ground(gx, gz), false));
            Length = Dist(sx, sz, gx, gz);
            return;
        }
        _tx = (_nx + TileSide - 1) >> TileShift;
        _tileCount = _tx * ((_nz + TileSide - 1) >> TileShift);
        _space = Workspace.Rent();
        (_boxes, _walk, _decks, _open) = (_space.Boxes, _space.Walk, _space.Decks, _space.Open);
        if (_space.Grid.Length < _tileCount) _space.Grid = new Tile[Math.Max(_tileCount, 64)];
        _tiles = _space.Grid;
        CollectBuildings();
        // Straight line: no grid needed (0.36: for walkers that avoid slopes only over gentle ground; 0.44: not when a path
        // nearby could make a quicker way).
        _pathHelps = PathMayHelp(budget);
        if (!_pathHelps && LineOk(sx, sz, _start, gx, gz, out var end, lenient: true, gentle: true) && (goalLevel < 0 || end.Level == goalLevel))
        {
            Status = NavStatus.Found;
            Path.Add(new NavPoint(gx, gz, end.Level, end.H, end.On));
            Length = Dist(sx, sz, gx, gz);
            ReleaseTiles();
            return;
        }
        _startCell = CellIndex(ax - _x0, az - _z0);
        _goalCell = CellIndex(bx - _x0, bz - _z0);
        RelocateGoal();
        if (_limits.Wide && Seed()) return;
        Open(_startCell, _start, 0f, -1);
    }

    /// <summary>
    /// 0.40: a search for the hero (<see cref="NavLimits.Hero"/>). Long walks weigh the distance a little more: far fewer
    /// states for a slightly longer way.
    /// </summary>
    public static NavSearch ForHero(NavWorld world, double sx, double sz, float startHeight, int startLevel, bool onStructure,
        double gx, double gz, int goalLevel = -1, int budget = 0) =>
        new(world, sx, sz, startHeight, startLevel, onStructure, gx, gz, goalLevel, budget > 0 ? budget : NavLimits.Hero.Budget, NavLimits.Hero)
            { HeuristicWeight = Dist(sx, sz, gx, gz) < 40 ? 1f : 1.3f };

    /// <summary>0.40: <see cref="ForHero"/> run to its end (tests).</summary>
    public static NavSearch RunHero(NavWorld world, double sx, double sz, float startHeight, int startLevel, bool onStructure,
        double gx, double gz, int goalLevel = -1)
    {
        var s = ForHero(world, sx, sz, startHeight, startLevel, onStructure, gx, gz, goalLevel);
        while (!s.Step(4096)) { }
        return s;
    }

    /// <summary>
    /// 0.40: true if the walker can go straight from (ax, az), standing at <paramref name="height"/>, to the waypoint
    /// (the hero cuts the corner back to where a search began when he walked on meanwhile).
    /// </summary>
    public static bool CanWalkStraight(NavWorld world, double ax, double az, float height, int level, bool onStructure, NavPoint to)
    {
        var s = new NavSearch(world, ax, az, height, level, onStructure, to.X, to.Z, -1, 1);
        return s.Status == NavStatus.Found && s.Path.Count == 1 && s.Path[0].Level == to.Level && s.Path[0].OnStructure == to.OnStructure;
    }

    void Open(int cell, Stand at, float g, int parent)
    {
        var t = Data(cell);
        int s = cell * _levels + (at.Level - _minLevel), i = LocalState(s, cell);
        t.G[i] = g;
        t.Height[i] = at.H;
        t.Flags[i] = (byte)((at.On ? 2 : 0) | (at.Deep ? 4 : 0));
        t.Parent[i] = parent;
        _open.Enqueue(s, g + (_pathHelps ? Math.Min(HeuristicWeight, 1f) / _pathMax : HeuristicWeight) * Heuristic(cell));
    }

    /// <summary>
    /// 0.40: the hero stands right beside an obstacle: the lattice point next to him may lie in it or behind its corner.
    /// The search then starts from every free lattice point around that he can walk to straight. False = nothing near.
    /// </summary>
    bool Seed()
    {
        int cx = CellX(_startCell), cz = CellZ(_startCell);
        bool near = false;
        for (int dz = -1; dz <= 1 && !near; dz++)
        for (int dx = -1; dx <= 1 && !near; dx++) near = BlockedCell(CellIndex(cx + dx, cz + dz), _start.Level);
        if (!near) return false;
        for (int pass = 0; pass < 2 && !_seeded; pass++)
        {
            int r = pass == 0 ? 2 : 4; // second pass: stuck in an obstacle: any free point close by
            for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
            {
                int c = CellIndex(cx + dx, cz + dz);
                double x = WorldX(cx + dx), z = WorldZ(cz + dz);
                Stand at;
                if (pass == 0)
                {
                    if (!LineOk(_sx, _sz, _start, x, z, out at, lenient: true)) continue;
                }
                else if (_start.On || InWalk(x, z) || !FreeGround(c) || Math.Abs(GroundCell(c) - _start.H) > 1.5f) continue;
                else at = new Stand(GroundCell(c), 0, false, Deep(GroundCell(c)));
                if (at.Level < _minLevel || at.Level >= _minLevel + _levels || BlockedCell(c, at.Level)) continue;
                Open(c, at, (float)Dist(_sx, _sz, x, z), -1);
                _seeded = true;
            }
        }
        return _seeded;
    }

    /// <summary>
    /// 0.40: looks from the target outwards: true if the ground it can be reached from is closed in (a courtyard without a
    /// gate, a ledge) and the start is not in there. Levels are left alone (a platform may have its stairs anywhere).
    /// </summary>
    bool GoalClosed(int cells, out bool done)
    {
        done = true;
        if (_goalSeen == null)
        {
            if (_goalLevel > 0 || !FreeGround(_goalCell) || InWalk(WorldX(CellX(_goalCell)), WorldZ(CellZ(_goalCell)))) return false;
            _goalSeen = new HashSet<int> { _goalCell };
            _goalQueue = new Queue<int>();
            _goalQueue.Enqueue(_goalCell);
        }
        var (seen, queue) = (_goalSeen, _goalQueue);
        while (queue.TryDequeue(out int c))
        {
            if (--cells < 0) // a slice at a time
            {
                queue.Enqueue(c);
                return done = false;
            }
            if (seen.Count > ClosedCheckCells) return false;
            int cx = CellX(c), cz = CellZ(c);
            for (int k = 0; k < 4; k++)
            {
                int x = cx + Dirs[k].X, z = cz + Dirs[k].Z;
                if (x < 0 || z < 0 || x >= _nx || z >= _nz) return false;
                int n = CellIndex(x, z);
                if (seen.Contains(n)) continue;
                if (InWalk(WorldX(x), WorldZ(z))) return false;
                if (!FreeGround(n)) continue;
                float g = GroundCell(n);
                if (!TryEnter(new Stand(g, 0, false, Deep(g)), WorldX(cx), WorldZ(cz), Cell, c, true, out _)) continue;
                if ((Data(n).Flags[LocalState(n * _levels - _minLevel, n)] & 1) != 0) return false; // the search has been here
                seen.Add(n);
                queue.Enqueue(n);
            }
        }
        return true;
    }

    /// <summary>Runs the whole search (tests and small requests).</summary>
    public static NavSearch Run(NavWorld world, double sx, double sz, float startHeight, int startLevel, bool onStructure,
        double gx, double gz, int goalLevel = -1, int budget = DefaultBudget)
    {
        var s = new NavSearch(world, sx, sz, startHeight, startLevel, onStructure, gx, gz, goalLevel, budget);
        while (!s.Step(4096)) { }
        return s;
    }

    /// <summary>Expands up to <paramref name="slice"/> states; true when finished (see <see cref="Status"/>).</summary>
    public bool Step(int slice)
    {
        if (Status != NavStatus.Searching) return true;
        if (_runs != null) return Pull(Math.Max(1, slice * 2)); // 0.40: 2 checked metres cost about as much as an expanded state
        for (int n = 0; n < slice; n++)
        {
            if (_limits.Wide && !_closedChecked && Expanded >= ClosedCheckAfter && n == 0)
            {
                _goalClosed = GoalClosed(slice, out _closedChecked);
                _bestAt = Expanded;
            }
            if (_goalClosed && Expanded - _bestAt > ClosedPatience)
            {
                return Finish(_best, NavStatus.Partial);
            }
            if (Expanded >= _budget || !_open.TryDequeue(out int s, out _))
            {
                return Finish(_best, NavStatus.Partial);
            }
            int cell = s / _levels;
            var t = Data(cell);
            int i = LocalState(s, cell);
            if ((t.Flags[i] & 1) != 0) continue;
            t.Flags[i] |= 1;
            Expanded++;
            if (cell == _goalCell && (_goalLevel < 0 || s % _levels + _minLevel == _goalLevel))
            {
                return Finish(s, NavStatus.Found);
            }
            double h = Heuristic(cell);
            if (h < _bestH - 1e-9 || (Math.Abs(h - _bestH) < 1e-9 && _best >= 0 && t.G[i] < GOf(_best)))
            {
                if (h < _bestH - 0.25) _bestAt = Expanded;
                _bestH = h;
                _best = s;
            }
            Expand(s, cell, t, i);
        }
        return false;
    }

    // ---------------------------------------------------------------- search

    static readonly (int X, int Z)[] Dirs = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

    void Expand(int s, int cell, Tile t, int i)
    {
        int level = s % _levels + _minLevel;
        int cx = CellX(cell), cz = CellZ(cell);
        var from = new Stand(t.Height[i], level, (t.Flags[i] & 2) != 0, (t.Flags[i] & 4) != 0);
        float g0 = t.G[i];
        foreach (var (dx, dz) in Dirs)
        {
            int x = cx + dx, z = cz + dz;
            if (x < 0 || z < 0 || x >= _nx || z >= _nz) continue;
            int n = CellIndex(x, z);
            bool diagonal = dx != 0 && dz != 0;
            if (diagonal && (BlockedCell(CellIndex(cx + dx, cz), level) || BlockedCell(CellIndex(cx, cz + dz), level))) continue;
            double step = diagonal ? Cell * Math.Sqrt(2) : Cell;
            if (!TryEnter(from, WorldX(x), WorldZ(z), step, n, true, out var to)) continue;
            if (to.Level < _minLevel || to.Level >= _minLevel + _levels) continue;
            // 0.40 (hero): onto or off stairs only where every point between allows it: a diagonal step off their low end led
            // over their side a little higher up, too high to step down; he slid back up along the side and gave up.
            if (_limits.Wide && from.On != to.On && !(LineOk(WorldX(cx), WorldZ(cz), from, WorldX(x), WorldZ(z), out var there, false) && Same(there, to))) continue;
            int ns = n * _levels + (to.Level - _minLevel), ni = LocalState(ns, n);
            var nt = Data(n);
            if ((nt.Flags[ni] & 1) != 0) continue;
            float g = g0 + (float)(step * (to.Deep ? 2.0 : 1.0) * SlopeFactor(from, to, step) * PathCost(from, to, (WorldX(cx) + WorldX(x)) * 0.5, (WorldZ(cz) + WorldZ(z)) * 0.5));
            if (g >= nt.G[ni]) continue;
            Open(n, to, g, s);
        }
    }

    /// <summary>0.36: cost factor of a step over steep ground (1 on gentle ground, on structures or without SlopeCost).</summary>
    double SlopeFactor(Stand from, Stand to, double step)
    {
        if (_w.SlopeCost <= 0 || from.On || to.On || to.Deep) return 1;
        double grade = Math.Abs(to.H - from.H) / step;
        if (grade <= _w.SlopeFree) return 1;
        double span = Math.Max(0.05, _w.MaxGrade - _w.SlopeFree);
        return 1 + _w.SlopeCost * Math.Min(1.5, (grade - _w.SlopeFree) / span);
    }

    /// <summary>
    /// 0.44: speed factor of a path at (x, z) on the ground (1 off paths). A point on the edge of a path counts only if the
    /// cells on both sides are path: the way then runs inside the path, where WayIndex.PathFactor (floor of the position)
    /// gives the walker its speed, not along its border.
    /// </summary>
    float PathAt(double x, double z)
    {
        if (_pathCells == null) return 1f;
        const double E = 0.02;
        float f = At(x - E, z - E);
        if (f <= 1f) return 1f;
        f = Math.Min(f, At(x + E, z - E));
        f = Math.Min(f, At(x - E, z + E));
        return Math.Min(f, At(x + E, z + E));

        float At(double a, double b) => _pathCells.TryGetValue(((int)Math.Floor(a), (int)Math.Floor(b)), out float s) ? s : 1f;
    }

    /// <summary>0.44: cost factor of a ground step whose middle lies at (x, z): 1 / the path's speed factor (walking time).</summary>
    double PathCost(Stand from, Stand to, double x, double z) =>
        _pathCells == null || to.On || to.Level != 0 || to.Deep ? 1 : 1.0 / PathAt(x, z);

    /// <summary>0.44: walking time of a straight ground segment (metres off paths; on a path its length / the factor).</summary>
    double SegmentCost(double ax, double az, double bx, double bz)
    {
        double len = Dist(ax, az, bx, bz);
        if (_pathCells == null || len < 1e-9) return len;
        int n = Math.Max(1, (int)Math.Ceiling(len / 0.25));
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (i + 0.5) / n;
            sum += 1.0 / PathAt(ax + (bx - ax) * t, az + (bz - az) * t);
        }
        return sum * len / n;
    }

    /// <summary>
    /// 0.44: a path cell lies where a way over it could be quicker than the straight line (the straight shortcut is then
    /// skipped and the grid searched). A budget of 1 (CanWalkStraight) only asks for the straight line.
    /// </summary>
    bool PathMayHelp(int budget)
    {
        if (_pathCells == null || budget <= 1) return false;
        double len = Dist(_sx, _sz, _gx, _gz);
        if (len < 2) return false;
        foreach (var (x, z) in _pathCells.Keys)
        {
            double px = x + 0.5, pz = z + 0.5;
            if ((Dist(_sx, _sz, px, pz) + Dist(px, pz, _gx, _gz)) / _pathMax < len - 0.5) return true;
        }
        return false;
    }

    float Heuristic(int cell)
    {
        double dx = Math.Abs(WorldX(CellX(cell)) - _endX), dz = Math.Abs(WorldZ(CellZ(cell)) - _endZ);
        return (float)(Math.Max(dx, dz) + (Math.Sqrt(2) - 1) * Math.Min(dx, dz));
    }

    /// <summary>Takes the way to <paramref name="end"/>; true = done (0.40: the hero's is straightened in the next slices).</summary>
    bool Finish(int end, NavStatus status)
    {
        _runStatus = status;
        _open.Clear();
        if (end < 0)
        {
            Status = status;
            ReleaseTiles();
            return true;
        }
        var runs = Corners(end, status == NavStatus.Found);
        if (runs.Count < 2)
        {
            Status = status;
            ReleaseTiles();
            return true;
        }
        _runs = runs;
        _runAt = 0;
        _runTry = 1;
        return !_limits.Wide && Pull(double.MaxValue);
    }

    /// <summary>
    /// 0.40: the way to the state closest to the target so far (the hero sets off on it while a long search goes on); null = none.
    /// Only its first 150 checked metres are straightened.
    /// </summary>
    public List<NavPoint> BestSoFar()
    {
        if (Status != NavStatus.Searching || _runs != null || _best < 0) return null;
        var runs = Corners(_best, false);
        var way = new List<NavPoint>();
        double metres = 150;
        for (int k = 0, j; k < runs.Count - 1; k = j)
        {
            for (j = k + 1; j + 1 < runs.Count && metres > 0; j++)
            {
                metres -= Dist(runs[k].X, runs[k].Z, runs[j + 1].X, runs[j + 1].Z);
                if (!LineOk(runs[k].X, runs[k].Z, runs[k].S, runs[j + 1].X, runs[j + 1].Z, out var e, k == 0, gentle: true) || !Same(e, runs[j + 1].S)) break;
            }
            var p = runs[j];
            way.Add(new NavPoint(p.X, p.Z, p.S.Level, p.S.H, p.S.On));
        }
        return way.Count > 0 ? way : null;
    }

    /// <summary>The way from the start to a state (valid until the next call or the end of the search): its corners (the points in the middle of straight runs left out).</summary>
    List<(double X, double Z, Stand S)> Corners(int end, bool found)
    {
        // Lattice states from start to end.
        var cells = _space.States;
        cells.Clear();
        for (int s = end; s >= 0; s = Data(s / _levels).Parent[LocalState(s, s / _levels)]) cells.Add(s);
        cells.Reverse();
        var pts = _space.Points;
        pts.Clear();
        foreach (int s in cells)
        {
            int cell = s / _levels;
            var t = Data(cell);
            int i = LocalState(s, cell);
            pts.Add((WorldX(CellX(cell)), WorldZ(CellZ(cell)), new Stand(t.Height[i], s % _levels + _minLevel, (t.Flags[i] & 2) != 0, (t.Flags[i] & 4) != 0)));
        }
        if (_seeded) pts.Insert(0, (_sx, _sz, _start)); // 0.40: the first lattice point is one beside him
        else pts[0] = (_sx, _sz, _start);
        // The exact goal (not the lattice point next to it), if a figure fits there.
        if (found && !GoalMoved && pts.Count > 0)
        {
            var last = pts[^1];
            if (Dist(last.X, last.Z, _gx, _gz) > 0.02 && LineOk(last.X, last.Z, last.S, _gx, _gz, out var at, false))
                pts.Add((_gx, _gz, at));
        }
        if (pts.Count < 2) return pts;
        // Drop points in the middle of straight runs, then pull the string.
        var runs = _space.Runs;
        runs.Clear();
        runs.Add(pts[0]);
        for (int i = 1; i < pts.Count - 1; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            var c = pts[i + 1];
            bool straight = Math.Abs((b.X - a.X) * (c.Z - b.Z) - (b.Z - a.Z) * (c.X - b.X)) < 1e-9
                && b.S.Level == a.S.Level && b.S.On == a.S.On && c.S.Level == b.S.Level && c.S.On == b.S.On;
            if (!straight) runs.Add(b);
        }
        runs.Add(pts[^1]);
        return runs;
    }

    /// <summary>0.44: the straight line from corner <paramref name="a"/> to corner <paramref name="b"/> takes no longer than the corners between them.</summary>
    bool CutKeepsTime(int a, int b)
    {
        double along = 0;
        for (int k = a; k < b; k++) along += SegmentCost(_runs[k].X, _runs[k].Z, _runs[k + 1].X, _runs[k + 1].Z);
        return SegmentCost(_runs[a].X, _runs[a].Z, _runs[b].X, _runs[b].Z) <= along + 0.05;
    }

    /// <summary>Pulls the string over the corners of the found way, checking lines of at most about <paramref name="metres"/> in all; true = done.</summary>
    bool Pull(double metres)
    {
        while (_runAt < _runs.Count - 1)
        {
            var from = _runs[_runAt];
            while (_runTry + 1 < _runs.Count)
            {
                if (metres <= 0) return false;
                var to = _runs[_runTry + 1];
                metres -= Dist(from.X, from.Z, to.X, to.Z);
                if (_pathCells != null && !CutKeepsTime(_runAt, _runTry + 1)) break; // 0.44: do not cut a path's detour short
                if (!LineOk(from.X, from.Z, from.S, to.X, to.Z, out var e, _runAt == 0, gentle: true) || !Same(e, to.S)) break;
                _runTry++;
            }
            var p = _runs[_runTry];
            Path.Add(new NavPoint(p.X, p.Z, p.S.Level, p.S.H, p.S.On));
            Length += Dist(from.X, from.Z, p.X, p.Z);
            _runAt = _runTry++;
        }
        OffTheParapets();
        Status = _runStatus;
        ReleaseTiles();
        return true;
    }

    /// <summary>
    /// 0.40: the lattice's outer points of a wall's top lie on its edge, so a path ran along the parapet: corner points up there
    /// move <see cref="ParapetClear"/> in from every open side, if the ways to and from them stay free.
    /// </summary>
    void OffTheParapets()
    {
        if (_decks.Count == 0) return;
        for (int i = 0; i < Path.Count; i++)
        {
            var p = Path[i];
            if (!p.OnStructure || p.Level < 1 || i == Path.Count - 1 && !GoalMoved && Dist(p.X, p.Z, _gx, _gz) < 0.02) continue;
            foreach (var (cx, cz) in DeckCellsAt(p.X, p.Z))
            {
                double x = p.X, z = p.Z;
                if (!_decks.Contains((cx - 1, cz))) x = Math.Max(x, cx + ParapetClear);
                if (!_decks.Contains((cx + 1, cz))) x = Math.Min(x, cx + 1 - ParapetClear);
                if (!_decks.Contains((cx, cz - 1))) z = Math.Max(z, cz + ParapetClear);
                if (!_decks.Contains((cx, cz + 1))) z = Math.Min(z, cz + 1 - ParapetClear);
                if (x == p.X && z == p.Z) break;
                var at = new Stand(p.Height, p.Level, true);
                if (!LineOk(p.X, p.Z, at, x, z, out var moved, true) || !Same(moved, at)) continue;
                var (px, pz, ps) = i == 0 ? (_sx, _sz, _start) : (Path[i - 1].X, Path[i - 1].Z, new Stand(Path[i - 1].Height, Path[i - 1].Level, Path[i - 1].OnStructure));
                if (!LineOk(px, pz, ps, x, z, out var e, i == 0) || !Same(e, moved)) continue;
                if (i + 1 < Path.Count && Path[i + 1] is var n && (!LineOk(x, z, moved, n.X, n.Z, out e, false) || !Same(e, new Stand(n.Height, n.Level, n.OnStructure)))) continue;
                Path[i] = new NavPoint(x, z, p.Level, moved.H, true);
                break;
            }
        }
    }

    const double ParapetClear = 0.32;

    /// <summary>The walkable wall cells at a point (a point on a border belongs to both sides).</summary>
    IEnumerable<(int X, int Z)> DeckCellsAt(double x, double z)
    {
        const double e = 0.02;
        for (int cz = (int)Math.Floor(z - e); cz <= (int)Math.Floor(z + e); cz++)
            for (int cx = (int)Math.Floor(x - e); cx <= (int)Math.Floor(x + e); cx++)
                if (_decks.Contains((cx, cz))) yield return (cx, cz);
    }

    static bool Same(Stand a, Stand b) => a.Level == b.Level && a.On == b.On && Math.Abs(a.H - b.H) < 0.35f;

    /// <summary>A goal inside an obstacle (tree, building, deep water) moves to the nearest free lattice point within a few metres.</summary>
    void RelocateGoal()
    {
        int gx = CellX(_goalCell), gz = CellZ(_goalCell);
        if (_goalLevel > 0 || InWalk(WorldX(gx), WorldZ(gz)) || FreeGround(_goalCell)) return;
        int r = (int)Math.Ceiling(_limits.GoalSearch / Cell);
        int best = -1;
        double bestD = double.MaxValue;
        for (int z = Math.Max(0, gz - r); z <= Math.Min(_nz - 1, gz + r); z++)
        for (int x = Math.Max(0, gx - r); x <= Math.Min(_nx - 1, gx + r); x++)
        {
            double d = Dist(WorldX(x), WorldZ(z), _gx, _gz);
            if (d >= bestD || d > _limits.GoalSearch) continue;
            int c = CellIndex(x, z);
            if (!FreeGround(c)) continue;
            bestD = d;
            best = c;
        }
        if (best < 0) return;
        _goalCell = best;
        GoalMoved = true;
        _endX = WorldX(CellX(best));
        _endZ = WorldZ(CellZ(best));
    }

    bool FreeGround(int cell) => !BlockedCell(cell, 0) && (_allowWater || !Deep(GroundCell(cell)));

    // ---------------------------------------------------------------- walking rules

    bool Deep(float ground) => _w.WaterLevel - ground > _w.WadeDepth;

    /// <summary>The walking rules for one step from <paramref name="from"/> to (x, z).</summary>
    bool TryEnter(Stand from, double x, double z, double dist, int cell, bool checkObstacles, out Stand to, float clear = LineClear)
    {
        to = default;
        if ((_walk.Count > 0 || _decks.Count > 0) && (from.On || from.Level != 0 || InWalk(x, z)))
        {
            if (LevelRules.StepTo(_w.Buildings, _w.Ground, from.H, x, z) is not { } t) return false;
            to = new Stand(t.Height, t.Level, t.OnStructure);
        }
        else
        {
            float g = cell >= 0 ? GroundCell(cell) : _w.Ground(x, z);
            bool deep = Deep(g);
            if (deep && !_allowWater) return false;
            if (!deep && (g - from.H) / dist > _w.MaxGrade * GradeSafety) return false;
            // 0.13: no climbing onto ground that is too steep in any direction (the foot and sides of
            // terrace cliffs): the figure drifts a little off the line and would get stuck there.
            if (!deep && g > from.H + 0.01f && Steepness(cell, x, z) > _w.MaxGrade * GradeSafety) return false;
            to = new Stand(g, 0, false, deep);
        }
        if (!checkObstacles) return true;
        return cell >= 0 ? !BlockedCell(cell, to.Level) : !BlockedAt(x, z, to.Level, _w.Radius + clear);
    }

    /// <summary>
    /// True if the figure can walk straight from (ax, az) to (bx, bz) (checked every <see cref="Sample"/> m).
    /// Lenient: obstacles are ignored within the first half metre if the start itself touches one
    /// (the figure stands right next to a trunk). 0.40: for the hero only <see cref="StartSlack"/> of them: he slides along
    /// the wall he touches, but never cuts through its corner or a thin trunk.
    /// </summary>
    bool LineOk(double ax, double az, Stand a, double bx, double bz, out Stand end, bool lenient, bool gentle = false)
    {
        gentle &= _w.SlopeCost > 0; // 0.36
        double winLen = 0;
        float winH = a.H;
        end = a;
        double len = Dist(ax, az, bx, bz);
        if (len < 1e-6) return true;
        bool skipNear = lenient && BlockedAt(ax, az, a.Level, _w.Radius + LineClear);
        bool slack = skipNear && _limits.Wide && !BlockedAt(ax, az, a.Level, _w.Radius - StartSlack);
        // 0.40 (hero): from a deck or stairs finer than the strip beside stairs nobody stands on (LevelRules.StairSide).
        int steps = Math.Max(1, (int)Math.Ceiling(len / (_limits.Wide && a.On ? LevelRules.StairSide * 0.8 : Sample)));
        double seg = len / steps;
        var s = a;
        for (int i = 1; i <= steps; i++)
        {
            double t = (double)i / steps;
            double x = ax + (bx - ax) * t, z = az + (bz - az) * t;
            bool near = skipNear && len * t < 0.5;
            if (!TryEnter(s, x, z, seg, -1, !near || slack, out var n, near ? -StartSlack : LineClear)) return false;
            if (gentle && !n.On && !s.On && !n.Deep)
            {
                // 0.36: grade over windows of about a metre (small bumps of the ground do not count).
                winLen += seg;
                if (winLen >= 1.0 || i == steps)
                {
                    if (winLen >= 0.5 && Math.Abs(n.H - winH) / winLen > _w.SlopeFree) return false;
                    winLen = 0;
                    winH = n.H;
                }
            }
            else
            {
                winLen = 0;
                winH = n.H;
            }
            s = n;
        }
        end = s;
        return true;
    }

    bool BlockedAt(double x, double z, int level, float r)
    {
        if (_w.Natural != null && _w.Natural(x, z, r)) return true;
        var t = TileAt(x, z);
        foreach (var (f, a, b) in t == null ? _boxes : t.Boxes ?? NoBoxes)
            if ((level == a || level == b) && f.DistanceTo(x, z) < r) return true;
        return false;
    }

    static readonly List<(Footprint F, int A, int B)> NoBoxes = new();

    bool BlockedCell(int cell, int level)
    {
        var t = Data(cell);
        int c = cell & (TileCells - 1);
        if (t.BoxBlocked[c * _levels + (level - _minLevel)]) return true;
        byte n = t.Natural[c];
        if (n == 0)
        {
            n = _w.Natural != null && _w.Natural(WorldX(CellX(cell)), WorldZ(CellZ(cell)), _w.Radius + GridClear) ? (byte)2 : (byte)1;
            t.Natural[c] = n;
        }
        return n == 2;
    }

    /// <summary>Gradient magnitude of the ground (central differences over 1 m) at a lattice cell (cached) or a point (cell &lt; 0).</summary>
    float Steepness(int cell, double x, double z)
    {
        if (cell >= 0)
        {
            var t = Data(cell);
            int c = cell & (TileCells - 1);
            float st = t.Steep[c];
            if (!float.IsNaN(st)) return st;
            int cx = CellX(cell), cz = CellZ(cell);
            float l = GroundCell(CellIndex(Math.Max(cx - 1, 0), cz)), r = GroundCell(CellIndex(Math.Min(cx + 1, _nx - 1), cz));
            float d = GroundCell(CellIndex(cx, Math.Max(cz - 1, 0))), u = GroundCell(CellIndex(cx, Math.Min(cz + 1, _nz - 1)));
            float gx = (r - l) / (float)(Cell * (Math.Min(cx + 1, _nx - 1) - Math.Max(cx - 1, 0)));
            float gz = (u - d) / (float)(Cell * (Math.Min(cz + 1, _nz - 1) - Math.Max(cz - 1, 0)));
            return t.Steep[c] = MathF.Sqrt(gx * gx + gz * gz);
        }
        float sx = (_w.Ground(x + Cell, z) - _w.Ground(x - Cell, z)) / (float)(2 * Cell);
        float sz = (_w.Ground(x, z + Cell) - _w.Ground(x, z - Cell)) / (float)(2 * Cell);
        return MathF.Sqrt(sx * sx + sz * sz);
    }

    float GroundCell(int cell)
    {
        var t = Data(cell);
        float g = t.Ground[cell & (TileCells - 1)];
        if (float.IsNaN(g)) t.Ground[cell & (TileCells - 1)] = g = _w.Ground(WorldX(CellX(cell)), WorldZ(CellZ(cell)));
        return g;
    }

    bool InWalk(double x, double z)
    {
        if (_walk.Count == 0 && _decks.Count == 0) return false;
        var t = TileAt(x, z);
        foreach (var f in t == null ? _walk : t.Walk ?? NoWalk)
            if (f.Contains(x, z)) return true;
        if (_decks.Count == 0) return false;
        // 0.37; 0.40: by cells (a long wall has hundreds of segments).
        const double m = WalkwayRules.Margin;
        int x0 = (int)Math.Floor(x - m), x1 = (int)Math.Floor(x + m), z0 = (int)Math.Floor(z - m), z1 = (int)Math.Floor(z + m);
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
                if (_decks.Contains((cx, cz))) return true;
        return false;
    }

    static readonly List<Footprint> NoWalk = new();

    // ---------------------------------------------------------------- setup

    /// <summary>0.47: buildings around the search area from the store's spatial index (one list per thread, reused).</summary>
    [ThreadStatic] static List<Building> _nearBuildings;

    void CollectBuildings()
    {
        if (_w.Buildings == null) return;
        double x0 = _x0 * Cell - 2, z0 = _z0 * Cell - 2, x1 = (_x0 + _nx) * Cell + 2, z1 = (_z0 + _nz) * Cell + 2;
        // 0.47: only the buildings near the area (the index gives a superset; the box test below is the same as before).
        // What is collected does not depend on the order (blocked = any box, walkable = any footprint), except a cell
        // under two paths of different speed: then the paths are collected again in the store's order (last one wins, as before).
        var near = _nearBuildings ??= new List<Building>();
        double mine = MineBodyRules.MaxFill + MineBodyRules.Shoulder;
        _w.Buildings.Near((x0 + x1) * 0.5, (z0 + z1) * 0.5, Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)) * 0.5 + mine + 1, near);
        bool pathClash = false;
        foreach (var b in near)
        {
            var def = BuildingDatabase.Get(b.Def);
            var f = b.GetFootprint(def);
            int mm = def?.Mine != null ? MineBodyRules.MaxFill + MineBodyRules.Shoulder : 0; // 0.38: a mine's rock fill reaches beyond its footprint
            if (f.X1 + mm < x0 || f.X0 - mm > x1 || f.Z1 + mm < z0 || f.Z0 - mm > z1) continue;
            if (b.Construction == null && b.Level == 0 && WayRules.IsPath(def)) // 0.44: walking time on paths (like WayIndex)
            {
                float s = WayRules.PathSpeed(def);
                _pathCells ??= _space.PathCells;
                for (int cz = f.Z0; cz < f.Z1; cz++)
                for (int cx = f.X0; cx < f.X1; cx++)
                {
                    var cell = (cx, cz);
                    if (_pathCells.TryGetValue(cell, out float had) && had != s) pathClash = true;
                    _pathCells[cell] = s;
                }
                _pathMax = Math.Max(_pathMax, s);
            }
            if (WalkwayRules.Carries(b, def)) // 0.37: a wall walk blocks the ground and carries walkers on level +1; 0.40: stone gates and towers too
                for (int cz = f.Z0; cz < f.Z1; cz++)
                    for (int cx = f.X0; cx < f.X1; cx++) _decks.Add((cx, cz));
            if (_w.Passable != null && _w.Passable(b)) continue; // 0.14: an open gate (the ground below its deck stays free)
            if (SiteRules.Waits(b)) continue; // 0.49: its ground is still being cleared, everybody walks in
            if (LevelRules.IsWalkable(b, def)) // 0.38: a site of stairs or a platform blocks
            {
                _walk.Add(f);
                continue;
            }
            if (WalkRules.Passes(WalkRules.TopOf(def), 0f)) continue; // walked over (low buildings with a stepHeight)
            if (PortalGateRules.HasGate(b, def) || MineRules.IsWallMine(def)) AddBoxes(b, def);
            else
            {
                var (a, c) = LevelRules.Occupied(def, b.Level);
                _boxes.Add((f, a, c)); // 0.49: what AddBoxes comes to for all other buildings, without its iterators
            }
        }
        near.Clear();
        if (pathClash) PathsInStoreOrder(x0, z0, x1, z1);
    }

    /// <summary>0.47: the path cells again, every building in the store's order (paths of different speed on one cell).</summary>
    void PathsInStoreOrder(double x0, double z0, double x1, double z1)
    {
        _pathCells.Clear();
        foreach (var b in _w.Buildings.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            var f = b.GetFootprint(def);
            int mm = def?.Mine != null ? MineBodyRules.MaxFill + MineBodyRules.Shoulder : 0;
            if (f.X1 + mm < x0 || f.X0 - mm > x1 || f.Z1 + mm < z0 || f.Z0 - mm > z1) continue;
            if (b.Construction != null || b.Level != 0 || !WayRules.IsPath(def)) continue;
            float s = WayRules.PathSpeed(def);
            foreach (var cell in f.Cells()) _pathCells[cell] = s;
        }
    }

    /// <summary>0.47: own method, so the loop over all buildings above makes no closure per building.</summary>
    void AddBoxes(Building b, BuildingDef def)
    {
        var (a, c) = LevelRules.Occupied(def, b.Level);
        foreach (var part in PortalGateRules.NavParts(b, def, _sx, _sz, _gx, _gz, (x, z) => CoveredAt(b, x, z))) _boxes.Add((part, a, c)); // 0.40: the gate of a portal is open for ways into or out of it
        foreach (var mb in MineBodyRules.BoxesOf(b, def, _w.FillGround ?? _w.Ground)) _boxes.Add((mb, a, c)); // 0.38: the rock between a mine and its wall is solid
    }

    /// <summary>0.40: another building stands at this point (in front of a portal's gate).</summary>
    bool CoveredAt(Building self, double x, double z)
    {
        foreach (var o in _w.Buildings.All)
        {
            if (o.Id == self.Id || o.Level != self.Level || o.GetFootprint().DistanceTo(x, z) >= _w.Radius || _w.Passable?.Invoke(o) == true) continue;
            var def = BuildingDatabase.Get(o.Def);
            if (!SiteRules.Waits(o) && !LevelRules.IsWalkable(o, def) && !WalkRules.Passes(WalkRules.TopOf(def), 0f)) return true;
        }
        return false;
    }

    /// <summary>0.40: the tile a world position belongs to (its nearest lattice point), or null outside the area.</summary>
    Tile TileAt(double x, double z)
    {
        int ix = (int)Math.Round(x / Cell) - _x0, iz = (int)Math.Round(z / Cell) - _z0;
        if (_tiles == null || ix < 0 || iz < 0 || ix >= _nx || iz >= _nz) return null;
        int i = (iz >> TileShift) * _tx + (ix >> TileShift);
        return _tiles[i] ?? NewTile(i);
    }

    Tile NewTile(int index)
    {
        var t = _space.Tiles.Count > 0 ? _space.Tiles.Pop() : new Tile();
        int tx = index % _tx << TileShift, tz = index / _tx << TileShift;
        double x0 = WorldX(tx) - 1, z0 = WorldZ(tz) - 1, x1 = WorldX(tx + TileSide) + 1, z1 = WorldZ(tz + TileSide) + 1;
        foreach (var e in _boxes)
            if (e.F.X1 > x0 && e.F.X0 < x1 && e.F.Z1 > z0 && e.F.Z0 < z1) (t.Boxes ??= t.BoxesBefore ??= new()).Add(e);
        foreach (var f in _walk)
            if (f.X1 > x0 && f.X0 < x1 && f.Z1 > z0 && f.Z0 < z1) (t.Walk ??= t.WalkBefore ??= new()).Add(f);
        return _tiles[index] = t;
    }

    /// <summary>The tile of a lattice cell with its search arrays.</summary>
    Tile Data(int cell)
    {
        var t = _tiles[cell >> 2 * TileShift];
        return t?.G != null ? t : Allocate(cell >> 2 * TileShift);
    }

    Tile Allocate(int index)
    {
        var t = _tiles[index] ?? NewTile(index);
        int states = TileCells * _levels;
        // 0.47: the arrays come from a pool (finished searches give theirs back) and start as new ones would
        t.Ground = TilePool<float>.Rent(TileCells);
        Array.Fill(t.Ground, float.NaN);
        t.Steep = TilePool<float>.Rent(TileCells);
        Array.Fill(t.Steep, float.NaN);
        t.Natural = TilePool<byte>.Rent(TileCells);
        Array.Clear(t.Natural);
        t.BoxBlocked = TilePool<bool>.Rent(states);
        Array.Clear(t.BoxBlocked);
        t.G = TilePool<float>.Rent(states);
        Array.Fill(t.G, float.MaxValue);
        t.Parent = TilePool<int>.Rent(states);
        Array.Fill(t.Parent, -1);
        t.Height = TilePool<float>.Rent(states);
        Array.Clear(t.Height);
        t.Flags = TilePool<byte>.Rent(states);
        Array.Clear(t.Flags);
        if (t.Boxes == null) return t;
        // Rasterise the building footprints per level.
        float r = _w.Radius + GridClear;
        int tx = index % _tx << TileShift, tz = index / _tx << TileShift;
        foreach (var (f, a, b) in t.Boxes)
        {
            int ix0 = Math.Max(0, (int)Math.Floor((f.X0 - r) / Cell) - _x0 - tx), ix1 = Math.Min(TileSide - 1, (int)Math.Ceiling((f.X1 + r) / Cell) - _x0 - tx);
            int iz0 = Math.Max(0, (int)Math.Floor((f.Z0 - r) / Cell) - _z0 - tz), iz1 = Math.Min(TileSide - 1, (int)Math.Ceiling((f.Z1 + r) / Cell) - _z0 - tz);
            for (int z = iz0; z <= iz1; z++)
            for (int x = ix0; x <= ix1; x++)
            {
                if (f.DistanceTo(WorldX(tx + x), WorldZ(tz + z)) >= r) continue;
                for (int l = a; l <= b; l++)
                    if (l >= _minLevel && l < _minLevel + _levels) t.BoxBlocked[((z << TileShift) + x) * _levels + (l - _minLevel)] = true;
            }
        }
        return t;
    }

    float GOf(int state) => Data(state / _levels).G[LocalState(state, state / _levels)];

    /// <summary>
    /// 0.47: the search is finished: the tiles' search arrays go back to the pool; 0.49: the tiles and lists too (only the
    /// status and the path are asked for after the end).
    /// </summary>
    void ReleaseTiles()
    {
        if (_tiles == null) return;
        for (int i = 0; i < _tileCount; i++)
        {
            if (_tiles[i] is not { } t) continue;
            _tiles[i] = null;
            t.Boxes?.Clear();
            t.Walk?.Clear();
            t.Boxes = null;
            t.Walk = null;
            _space.Tiles.Push(t);
            if (t.G == null) continue;
            TilePool<float>.Return(t.Ground);
            TilePool<float>.Return(t.Steep);
            TilePool<byte>.Return(t.Natural);
            TilePool<bool>.Return(t.BoxBlocked);
            TilePool<float>.Return(t.G);
            TilePool<int>.Return(t.Parent);
            TilePool<float>.Return(t.Height);
            TilePool<byte>.Return(t.Flags);
            t.Ground = t.Steep = t.G = t.Height = null;
            t.Natural = t.Flags = null;
            t.BoxBlocked = null;
            t.Parent = null;
        }
        _tiles = null;
        _space.Return();
        _space = null;
    }

    /// <summary>0.47: free arrays of the tiles per length, one pool per thread (searches run on the tick thread).</summary>
    static class TilePool<T>
    {
        const int MaxPerLength = 512;
        [ThreadStatic] static Dictionary<int, Stack<T[]>> _free;

        public static T[] Rent(int length)
        {
            if (_free != null && _free.TryGetValue(length, out var st) && st.Count > 0) return st.Pop();
            return new T[length];
        }

        public static void Return(T[] a)
        {
            if (a == null) return;
            _free ??= new Dictionary<int, Stack<T[]>>();
            if (!_free.TryGetValue(a.Length, out var st)) _free[a.Length] = st = new Stack<T[]>();
            if (st.Count < MaxPerLength) st.Push(a);
        }
    }

    /// <summary>Index of a state in the arrays of its tile.</summary>
    int LocalState(int state, int cell) => state - (cell & ~(TileCells - 1)) * _levels;

    // A cell index is tile << 8 | place in the tile, so that a tile is found without a division.
    int CellIndex(int x, int z) => ((z >> TileShift) * _tx + (x >> TileShift) << 2 * TileShift) | (z & TileSide - 1) << TileShift | x & TileSide - 1;
    int CellX(int cell) => (cell >> 2 * TileShift) % _tx << TileShift | cell & TileSide - 1;
    int CellZ(int cell) => (cell >> 2 * TileShift) / _tx << TileShift | cell >> TileShift & TileSide - 1;
    double WorldX(int x) => (_x0 + x) * Cell;
    double WorldZ(int z) => (_z0 + z) * Cell;
    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
}
