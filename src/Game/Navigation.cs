using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

// Pathfinding for click-to-move (roadmap stage 30). Godot-free: the player uses it for every
// walking target (ground click, gathering, pile pickup, using a building), the core tests run it
// on synthetic worlds.
//
// A* on a local lattice (points every NavSearch.Cell metres) built on demand around start and
// goal (NavSearch.Margin cells around their bounding box, at most NavSearch.MaxSide cells a side).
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
    const double GoalSearch = 3.0;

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
    readonly List<(Footprint F, int A, int B)> _boxes = new();
    readonly List<Footprint> _walk = new();
    /// <summary>0.37: wall walk decks (footprint grown by WalkwayRules.Margin): the level rules apply there too.</summary>
    readonly List<(double X0, double Z0, double X1, double Z1)> _decks = new();

    // Per lattice cell.
    float[] _ground;
    float[] _steep; // gradient magnitude per lattice cell (NaN = not yet known)
    byte[] _natural; // 0 unknown, 1 free, 2 blocked
    bool[] _boxBlocked; // per state
    // Per state (cell × level).
    float[] _g;
    int[] _parent;
    float[] _height;
    byte[] _flags; // 1 closed, 2 on structure, 4 deep
    readonly PriorityQueue<int, float> _open = new();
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
        double gx, double gz, int goalLevel = -1, int budget = DefaultBudget)
    {
        _w = world;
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
        _x0 = Math.Min(ax, bx) - Margin;
        _z0 = Math.Min(az, bz) - Margin;
        _nx = Math.Max(ax, bx) + Margin - _x0 + 1;
        _nz = Math.Max(az, bz) + Margin - _z0 + 1;
        _allowWater = _start.Deep || Deep(world.Ground(gx, gz));
        _endX = gx;
        _endZ = gz;
        if (_nx > MaxSide || _nz > MaxSide)
        {
            Status = NavStatus.TooFar;
            Path.Add(new NavPoint(gx, gz, 0, world.Ground(gx, gz), false));
            Length = Dist(sx, sz, gx, gz);
            return;
        }
        CollectBuildings();
        // Straight line: no grid needed (0.36: for walkers that avoid slopes only over gentle ground).
        if (LineOk(sx, sz, _start, gx, gz, out var end, lenient: true, gentle: true) && (goalLevel < 0 || end.Level == goalLevel))
        {
            Status = NavStatus.Found;
            Path.Add(new NavPoint(gx, gz, end.Level, end.H, end.On));
            Length = Dist(sx, sz, gx, gz);
            return;
        }
        Allocate();
        _startCell = CellIndex(ax - _x0, az - _z0);
        _goalCell = CellIndex(bx - _x0, bz - _z0);
        RelocateGoal();
        int s = _startCell * _levels + (_start.Level - _minLevel);
        _g[s] = 0f;
        _height[s] = _start.H;
        _flags[s] = (byte)((_start.On ? 2 : 0) | (_start.Deep ? 4 : 0));
        _open.Enqueue(s, Heuristic(_startCell));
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
        for (int n = 0; n < slice; n++)
        {
            if (Expanded >= _budget || !_open.TryDequeue(out int s, out _))
            {
                Finish(_best, NavStatus.Partial);
                return true;
            }
            if ((_flags[s] & 1) != 0) continue;
            _flags[s] |= 1;
            Expanded++;
            int cell = s / _levels;
            if (cell == _goalCell && (_goalLevel < 0 || s % _levels + _minLevel == _goalLevel))
            {
                Finish(s, NavStatus.Found);
                return true;
            }
            double h = Heuristic(cell);
            if (h < _bestH - 1e-9 || (Math.Abs(h - _bestH) < 1e-9 && _best >= 0 && _g[s] < _g[_best]))
            {
                _bestH = h;
                _best = s;
            }
            Expand(s, cell);
        }
        return false;
    }

    // ---------------------------------------------------------------- search

    static readonly (int X, int Z)[] Dirs = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

    void Expand(int s, int cell)
    {
        int level = s % _levels + _minLevel;
        int cx = cell % _nx, cz = cell / _nx;
        var from = new Stand(_height[s], level, (_flags[s] & 2) != 0, (_flags[s] & 4) != 0);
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
            int ns = n * _levels + (to.Level - _minLevel);
            if ((_flags[ns] & 1) != 0) continue;
            float g = _g[s] + (float)(step * (to.Deep ? 2.0 : 1.0) * SlopeFactor(from, to, step));
            if (g >= _g[ns]) continue;
            _g[ns] = g;
            _parent[ns] = s;
            _height[ns] = to.H;
            _flags[ns] = (byte)((to.On ? 2 : 0) | (to.Deep ? 4 : 0));
            _open.Enqueue(ns, g + HeuristicWeight * Heuristic(n));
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

    float Heuristic(int cell)
    {
        double dx = Math.Abs(WorldX(cell % _nx) - _endX), dz = Math.Abs(WorldZ(cell / _nx) - _endZ);
        return (float)(Math.Max(dx, dz) + (Math.Sqrt(2) - 1) * Math.Min(dx, dz));
    }

    void Finish(int end, NavStatus status)
    {
        Status = status;
        _open.Clear();
        if (end < 0) return;
        // Lattice states from start to end.
        var cells = new List<int>();
        for (int s = end; s >= 0; s = _parent[s]) cells.Add(s);
        cells.Reverse();
        var pts = new List<(double X, double Z, Stand S)>(cells.Count + 1);
        foreach (int s in cells)
        {
            int cell = s / _levels;
            pts.Add((WorldX(cell % _nx), WorldZ(cell / _nx), new Stand(_height[s], s % _levels + _minLevel, (_flags[s] & 2) != 0, (_flags[s] & 4) != 0)));
        }
        pts[0] = (_sx, _sz, _start);
        // The exact goal (not the lattice point next to it), if a figure fits there.
        if (status == NavStatus.Found && !GoalMoved && pts.Count > 0)
        {
            var last = pts[^1];
            if (Dist(last.X, last.Z, _gx, _gz) > 0.02 && LineOk(last.X, last.Z, last.S, _gx, _gz, out var at, false))
                pts.Add((_gx, _gz, at));
        }
        if (pts.Count < 2) return;
        // Drop points in the middle of straight runs, then pull the string.
        var runs = new List<(double X, double Z, Stand S)> { pts[0] };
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
        int k = 0;
        double length = 0;
        while (k < runs.Count - 1)
        {
            int j = k + 1;
            while (j + 1 < runs.Count && LineOk(runs[k].X, runs[k].Z, runs[k].S, runs[j + 1].X, runs[j + 1].Z, out var e, k == 0, gentle: true) && Same(e, runs[j + 1].S)) j++;
            var p = runs[j];
            Path.Add(new NavPoint(p.X, p.Z, p.S.Level, p.S.H, p.S.On));
            length += Dist(runs[k].X, runs[k].Z, p.X, p.Z);
            k = j;
        }
        Length = length;
    }

    static bool Same(Stand a, Stand b) => a.Level == b.Level && a.On == b.On && Math.Abs(a.H - b.H) < 0.35f;

    /// <summary>A goal inside an obstacle (tree, building, deep water) moves to the nearest free lattice point within a few metres.</summary>
    void RelocateGoal()
    {
        int gx = _goalCell % _nx, gz = _goalCell / _nx;
        if (_goalLevel > 0 || InWalk(WorldX(gx), WorldZ(gz)) || FreeGround(_goalCell)) return;
        int r = (int)Math.Ceiling(GoalSearch / Cell);
        int best = -1;
        double bestD = double.MaxValue;
        for (int z = Math.Max(0, gz - r); z <= Math.Min(_nz - 1, gz + r); z++)
        for (int x = Math.Max(0, gx - r); x <= Math.Min(_nx - 1, gx + r); x++)
        {
            double d = Dist(WorldX(x), WorldZ(z), _gx, _gz);
            if (d >= bestD || d > GoalSearch) continue;
            int c = CellIndex(x, z);
            if (!FreeGround(c)) continue;
            bestD = d;
            best = c;
        }
        if (best < 0) return;
        _goalCell = best;
        GoalMoved = true;
        _endX = WorldX(best % _nx);
        _endZ = WorldZ(best / _nx);
    }

    bool FreeGround(int cell) => !BlockedCell(cell, 0) && (_allowWater || !Deep(GroundCell(cell)));

    // ---------------------------------------------------------------- walking rules

    bool Deep(float ground) => _w.WaterLevel - ground > _w.WadeDepth;

    /// <summary>The walking rules for one step from <paramref name="from"/> to (x, z).</summary>
    bool TryEnter(Stand from, double x, double z, double dist, int cell, bool checkObstacles, out Stand to)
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
        return cell >= 0 ? !BlockedCell(cell, to.Level) : !BlockedAt(x, z, to.Level, _w.Radius + LineClear);
    }

    /// <summary>
    /// True if the figure can walk straight from (ax, az) to (bx, bz) (checked every <see cref="Sample"/> m).
    /// Lenient: obstacles are ignored within the first half metre if the start itself touches one
    /// (the figure stands right next to a trunk).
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
        int steps = Math.Max(1, (int)Math.Ceiling(len / Sample));
        double seg = len / steps;
        var s = a;
        for (int i = 1; i <= steps; i++)
        {
            double t = (double)i / steps;
            double x = ax + (bx - ax) * t, z = az + (bz - az) * t;
            bool check = !(skipNear && len * t < 0.5);
            if (!TryEnter(s, x, z, seg, -1, check, out var n)) return false;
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
        foreach (var (f, a, b) in _boxes)
            if ((level == a || level == b) && f.DistanceTo(x, z) < r) return true;
        return false;
    }

    bool BlockedCell(int cell, int level)
    {
        if (_boxBlocked[cell * _levels + (level - _minLevel)]) return true;
        byte n = _natural[cell];
        if (n == 0)
        {
            n = _w.Natural != null && _w.Natural(WorldX(cell % _nx), WorldZ(cell / _nx), _w.Radius + GridClear) ? (byte)2 : (byte)1;
            _natural[cell] = n;
        }
        return n == 2;
    }

    /// <summary>Gradient magnitude of the ground (central differences over 1 m) at a lattice cell (cached) or a point (cell &lt; 0).</summary>
    float Steepness(int cell, double x, double z)
    {
        if (cell >= 0)
        {
            float st = _steep[cell];
            if (!float.IsNaN(st)) return st;
            int cx = cell % _nx, cz = cell / _nx;
            float l = GroundCell(cz * _nx + Math.Max(cx - 1, 0)), r = GroundCell(cz * _nx + Math.Min(cx + 1, _nx - 1));
            float d = GroundCell(Math.Max(cz - 1, 0) * _nx + cx), u = GroundCell(Math.Min(cz + 1, _nz - 1) * _nx + cx);
            float gx = (r - l) / (float)(Cell * (Math.Min(cx + 1, _nx - 1) - Math.Max(cx - 1, 0)));
            float gz = (u - d) / (float)(Cell * (Math.Min(cz + 1, _nz - 1) - Math.Max(cz - 1, 0)));
            return _steep[cell] = MathF.Sqrt(gx * gx + gz * gz);
        }
        float sx = (_w.Ground(x + Cell, z) - _w.Ground(x - Cell, z)) / (float)(2 * Cell);
        float sz = (_w.Ground(x, z + Cell) - _w.Ground(x, z - Cell)) / (float)(2 * Cell);
        return MathF.Sqrt(sx * sx + sz * sz);
    }

    float GroundCell(int cell)
    {
        float g = _ground[cell];
        if (float.IsNaN(g)) _ground[cell] = g = _w.Ground(WorldX(cell % _nx), WorldZ(cell / _nx));
        return g;
    }

    bool InWalk(double x, double z)
    {
        foreach (var f in _walk)
            if (f.Contains(x, z)) return true;
        foreach (var (x0, z0, x1, z1) in _decks) // 0.37
            if (x >= x0 && x <= x1 && z >= z0 && z <= z1) return true;
        return false;
    }

    // ---------------------------------------------------------------- setup

    void CollectBuildings()
    {
        if (_w.Buildings == null) return;
        double x0 = _x0 * Cell - 2, z0 = _z0 * Cell - 2, x1 = (_x0 + _nx) * Cell + 2, z1 = (_z0 + _nz) * Cell + 2;
        foreach (var b in _w.Buildings.All)
        {
            if (_w.Passable != null && _w.Passable(b)) continue; // 0.14: an open gate
            var def = BuildingDatabase.Get(b.Def);
            var f = b.GetFootprint(def);
            int mm = def?.Mine != null ? MineBodyRules.MaxFill + MineBodyRules.Shoulder : 0; // 0.38: a mine's rock fill reaches beyond its footprint
            if (f.X1 + mm < x0 || f.X0 - mm > x1 || f.Z1 + mm < z0 || f.Z0 - mm > z1) continue;
            if (LevelRules.IsWalkable(b, def)) // 0.38: a site of stairs or a platform blocks
            {
                _walk.Add(f);
                continue;
            }
            if (WalkRules.Passes(WalkRules.TopOf(def), 0f)) continue; // walked over (low buildings with a stepHeight)
            if (WalkwayRules.Carries(b, def)) // 0.37: a wall walk blocks the ground and carries walkers on level +1
            {
                double m = WalkwayRules.Margin;
                _decks.Add((f.X0 - m, f.Z0 - m, f.X1 + m, f.Z1 + m));
            }
            var (a, c) = LevelRules.Occupied(def, b.Level);
            _boxes.Add((f, a, c));
            foreach (var mb in MineBodyRules.BoxesOf(b, def, _w.Ground)) _boxes.Add((mb, a, c)); // 0.38: the rock between a mine and its wall is solid
        }
    }

    void Allocate()
    {
        int cells = _nx * _nz, states = cells * _levels;
        _ground = new float[cells];
        Array.Fill(_ground, float.NaN);
        _steep = new float[cells];
        Array.Fill(_steep, float.NaN);
        _natural = new byte[cells];
        _boxBlocked = new bool[states];
        _g = new float[states];
        Array.Fill(_g, float.MaxValue);
        _parent = new int[states];
        Array.Fill(_parent, -1);
        _height = new float[states];
        _flags = new byte[states];
        // Rasterise the building footprints per level.
        float r = _w.Radius + GridClear;
        foreach (var (f, a, b) in _boxes)
        {
            int ix0 = Math.Max(0, (int)Math.Floor((f.X0 - r) / Cell) - _x0), ix1 = Math.Min(_nx - 1, (int)Math.Ceiling((f.X1 + r) / Cell) - _x0);
            int iz0 = Math.Max(0, (int)Math.Floor((f.Z0 - r) / Cell) - _z0), iz1 = Math.Min(_nz - 1, (int)Math.Ceiling((f.Z1 + r) / Cell) - _z0);
            for (int z = iz0; z <= iz1; z++)
            for (int x = ix0; x <= ix1; x++)
            {
                if (f.DistanceTo(WorldX(x), WorldZ(z)) >= r) continue;
                int cell = CellIndex(x, z);
                for (int l = a; l <= b; l++)
                    if (l >= _minLevel && l < _minLevel + _levels) _boxBlocked[cell * _levels + (l - _minLevel)] = true;
            }
        }
    }

    int CellIndex(int x, int z) => z * _nx + x;
    double WorldX(int x) => (_x0 + x) * Cell;
    double WorldZ(int z) => (_z0 + z) * Cell;
    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
}
