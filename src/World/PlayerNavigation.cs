using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Pathfinding for click-to-move (roadmap stage 30). Every walking target of a click (ground,
/// tree or rock to gather, item pile, building to use, water to drink) goes through
/// <see cref="WalkTo"/>: a <see cref="NavSearch"/> on a local grid around start and goal finds a
/// way around trunks, rocks, buildings, deep water and steep slopes, up and down stairs; the
/// figure follows its smoothed waypoints. Long searches run in slices over a few frames. When a
/// new building appears on the way or the figure is stuck, it searches again (a few times). No
/// way: it walks as close as it can and says "Kein Weg gefunden" (ground clicks; the jobs have
/// their own notice). WASD cancels the path. <see cref="SetMoveTarget(double, double)"/> stays the
/// straight walk (scripted tests). Small dots show the way ahead (Optionen → Spiel → Steuerung,
/// "Wegpunkte anzeigen").
/// </summary>
public partial class PlayerCharacter
{
    /// <summary>Show the dots along the path (setting "Wegpunkte anzeigen").</summary>
    public static bool ShowWaypoints { get; set; } = true;
    /// <summary>States expanded per step of a running search; steps go on until <see cref="PathFrameMs"/> are used up in a frame.</summary>
    public const int PathSlice = 256;
    /// <summary>Time (ms) a running search may take per frame (the rest continues next frame).</summary>
    public const double PathFrameMs = 4.0;
    const float WaypointReach = 0.35f;
    const int MaxRepaths = 3;
    const int MaxDots = 40;
    const float DotSpacing = 0.75f;

    NavWorld _nav;
    NavSearch _search;
    List<NavPoint> _path;
    int _pathIndex;
    int _goalLevel = -1;
    bool _pathNotify;
    int _repaths;
    bool _repathCheck;
    BuildingStore _navStore;
    MultiMeshInstance3D _dots;

    /// <summary>Result of the last finished search (tests, debug).</summary>
    public NavStatus LastPathStatus { get; private set; } = NavStatus.Found;
    /// <summary>Time (ms) the last finished search took over all its slices, and its expanded states (tests, debug).</summary>
    public double LastPathMs { get; private set; }
    public int LastPathExpanded { get; private set; }
    /// <summary>Longest time (ms) a search took in one frame so far (tests).</summary>
    public double MaxPathSliceMs { get; private set; }
    double _searchMs;
    /// <summary>Searches started (tests).</summary>
    public int PathSearches { get; private set; }
    /// <summary>Searches started again because of a new building or being stuck (tests).</summary>
    public int Repaths { get; private set; }
    /// <summary>Remaining waypoints of the current path (empty = none).</summary>
    public IReadOnlyList<NavPoint> PathPoints => _path == null ? Array.Empty<NavPoint>() : _path.GetRange(_pathIndex, _path.Count - _pathIndex);
    /// <summary>Dots shown along the path this frame (tests).</summary>
    public int VisibleDots => _dots?.Multimesh?.VisibleInstanceCount ?? 0;

    void InitNavigation(WorldView view)
    {
        _nav = new NavWorld
        {
            Ground = (x, z) => TileBuilder.SurfaceHeight(_gen, x, z),
            Natural = (x, z, r) => _obstacles.NaturalBlocks(x, z, r) || _obstacles.ExtraBlocks(x, z, r) // 0.18: NPC settlement buildings too
                                   || _obstacles.CaveBlocks(x, z, r), // 0.38: cave walls with clearance (the ground no longer rises at the cell edge)
            Buildings = view.Session?.Buildings,
            Radius = Radius,
            WaterLevel = WaterLevel,
            WadeDepth = SwimEnterDepth,
            MaxGrade = MaxGrade,
            Passable = b => DefenseRules.IsGate(BuildingDatabase.Get(b.Def)), // 0.14: gates open for heroes
        };
        if (_navStore != null)
        {
            _navStore.Added -= OnNavBuilding;
            _navStore.Changed -= OnNavBuilding;
        }
        _navStore = view.Session?.Buildings;
        if (_navStore != null)
        {
            _navStore.Added += OnNavBuilding;
            _navStore.Changed += OnNavBuilding;
        }
    }

    void OnNavBuilding(Building b)
    {
        if (_path != null && HasTarget) _repathCheck = true;
    }

    /// <summary>
    /// Walks to (x, z) along a found path. <paramref name="goalLevel"/>: the level to arrive on
    /// (-1 = any); <paramref name="notify"/>: say "Kein Weg gefunden" if there is none.
    /// </summary>
    public void WalkTo(double x, double z, int goalLevel = -1, bool notify = false)
    {
        if (_gen == null || _nav == null)
        {
            SetMoveTarget(x, z);
            return;
        }
        var (cx, cz) = ClampWorld(x, z);
        // Holding the button over the same spot: keep the path.
        bool same = HasTarget && (_path != null || _search != null) && goalLevel == _goalLevel
            && (cx - TargetX) * (cx - TargetX) + (cz - TargetZ) * (cz - TargetZ) < 0.25 * 0.25;
        TargetX = cx;
        TargetZ = cz;
        HasTarget = true;
        _stuckTime = 0f;
        _sidestepsLeft = MaxSidesteps; // 0.38 (PlayerSidestep.cs)
        if (same) return;
        _goalLevel = goalLevel;
        _pathNotify = notify;
        _repaths = 0;
        StartSearch();
    }

    void StartSearch()
    {
        _path = null;
        _pathIndex = 0;
        _repathCheck = false;
        float h = OnStructure ? _surface : GroundAt(WorldX, WorldZ);
        if (StartCaveRoute()) return; // 0.38: inside a cave the way comes from its layout
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        _search = new NavSearch(_nav, WorldX, WorldZ, h, Level, OnStructure, TargetX, TargetZ, _goalLevel);
        _searchMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        PathSearches++;
        AdvanceSearch();
    }

    /// <summary>
    /// 0.38: a click walk from and to the floor of the same cave takes the cave's route (CaveRoute: layout cells, string
    /// pulled with a clearance from the walls), not the local lattice search, which ended short in winding caves.
    /// </summary>
    bool StartCaveRoute()
    {
        if (OnStructure || Level != 0 || _gen?.Caves == null) return false;
        var route = CaveRoute.Find(_gen.Caves, WorldX, WorldZ, TargetX, TargetZ, Radius + ObstacleField.CaveWallClear);
        if (route == null || route.Count == 0) return false;
        _path = new List<NavPoint>(route.Count);
        foreach (var (x, z) in route) _path.Add(new NavPoint(x, z, 0, GroundAt(x, z), false));
        _pathIndex = 0;
        _search = null;
        PathSearches++;
        LastPathStatus = NavStatus.Found;
        LastPathExpanded = route.Count;
        LastPathMs = 0;
        return true;
    }

    /// <summary>Runs a slice of the pending search; on its end takes the path (or gives up).</summary>
    void AdvanceSearch()
    {
        if (_search == null) return;
        using var prof = ModularSandbox.Game.Profiler.Scope("hero.path"); // 0.15 profiler
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        bool done;
        double ms;
        do
        {
            done = _search.Step(PathSlice);
            ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
        while (!done && ms < PathFrameMs);
        _searchMs += ms;
        MaxPathSliceMs = Math.Max(MaxPathSliceMs, ms);
        if (!done) return;
        var s = _search;
        _search = null;
        LastPathStatus = s.Status;
        LastPathMs = _searchMs;
        LastPathExpanded = s.Expanded;
        if (s.Status == NavStatus.Partial && _pathNotify) Warn(NavSearch.TextNoPath, false);
        var (kept, keptIndex) = (_keptPath, _keptIndex);
        _keptPath = null;
        if (s.Path.Count == 0)
        {
            if (kept != null) RestoreKept(kept, keptIndex); // 0.37 (see the repath check)
            else ClearTarget();
            return;
        }
        _path = s.Path;
        _pathIndex = 0;
    }

    void ClearPath()
    {
        _path = null;
        _search = null;
        _pathIndex = 0;
        _repathCheck = false;
        if (_dots != null) _dots.Visible = false;
    }

    /// <summary>The point to walk to now (waypoint or target); null while a search is still running.</summary>
    (double X, double Z, bool Final)? SteerPoint()
    {
        if (_search != null)
        {
            AdvanceSearch();
            if (_search != null || !HasTarget) return null;
        }
        if (_repathCheck)
        {
            _repathCheck = false;
            if (PathBlocked())
            {
                Repaths++;
                var (keep, keepIndex) = (_path, _pathIndex);
                StartSearch();
                // 0.37: a new search that finds nothing (e.g. started halfway up stairs) keeps the old walk
                // instead of dropping the target; the stuck check still ends a walk that really is blocked.
                if (_search != null) (_keptPath, _keptIndex) = (keep, keepIndex);
                else if (!HasTarget && keep != null) RestoreKept(keep, keepIndex);
            }
            if (_search != null || !HasTarget) return null;
        }
        if (_path == null) return (TargetX, TargetZ, true);
        while (_pathIndex < _path.Count - 1)
        {
            var w = _path[_pathIndex];
            double dx = w.X - WorldX, dz = w.Z - WorldZ;
            if (dx * dx + dz * dz > WaypointReach * WaypointReach) break;
            _pathIndex++;
        }
        var p = _path[_pathIndex];
        return (p.X, p.Z, _pathIndex == _path.Count - 1);
    }

    /// <summary>True if a building now stands on the rest of the path (checked every 0.25 m).</summary>
    bool PathBlocked()
    {
        if (_path == null || _navStore == null) return false;
        var boxes = new List<Footprint>();
        foreach (var b in _navStore.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (LevelRules.IsWalkable(b, def) || WalkRules.Passes(WalkRules.TopOf(def), 0f)) continue;
            if (WayRules.IsWalkway(def) && _path.Exists(w => w.Level >= 1 && b.GetFootprint(def).DistanceTo(w.X, w.Z) < 0.5)) continue; // 0.37: the path runs on the wall walk
            boxes.Add(b.GetFootprint(def));
        }
        double px = WorldX, pz = WorldZ;
        for (int i = _pathIndex; i < _path.Count; i++)
        {
            var w = _path[i];
            double len = Math.Sqrt((w.X - px) * (w.X - px) + (w.Z - pz) * (w.Z - pz));
            int n = Math.Max(1, (int)Math.Ceiling(len / 0.25));
            for (int k = 1; k <= n; k++)
            {
                double x = px + (w.X - px) * k / n, z = pz + (w.Z - pz) * k / n;
                foreach (var f in boxes)
                    if (f.DistanceTo(x, z) < Radius) return true;
            }
            px = w.X;
            pz = w.Z;
        }
        return false;
    }

    /// <summary>Stuck while following a path: search again (a few times); false = give up.</summary>
    bool RepathWhenStuck()
    {
        if (_path == null || _repaths >= MaxRepaths) return false;
        _repaths++;
        Repaths++;
        _stuckTime = 0f;
        StartSearch();
        return HasTarget;
    }

    /// <summary>A platform floor under the cursor in front of the ground: walk up there (level +1).</summary>
    bool PickPlatform(Vector2 screen, out double x, out double z)
    {
        x = z = 0;
        var store = _navStore;
        var cam = _view?.Rig?.Camera;
        if (store == null || cam == null) return false;
        Vector3 o = cam.ProjectRayOrigin(screen), d = cam.ProjectRayNormal(screen);
        if (d.Y > -0.005f) return false;
        float best = float.MaxValue;
        foreach (var b in store.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            bool walk = WalkwayRules.Carries(b, def); // 0.37: wall walk decks too
            if (!walk && (!LevelRules.IsPlatform(def) || b.Level != 1)) continue;
            float floor = walk ? WalkwayRules.Top(b, def, GroundAt) : LevelRules.FloorOf(b, def, GroundAt);
            float t = (floor - o.Y) / d.Y;
            if (t <= 0f || t >= best) continue;
            var hit = o + d * t;
            double hx = hit.X + _view.OriginX, hz = hit.Z + _view.OriginZ;
            if (!b.GetFootprint(def).Contains(hx, hz)) continue;
            best = t;
            x = hx;
            z = hz;
        }
        if (best == float.MaxValue) return false;
        // Terrain in front of the platform (a hill between) wins.
        if (_view.PickGround(screen, out double gx, out double gz))
        {
            float gt = (GroundAt(gx, gz) - o.Y) / d.Y;
            if (gt < best - 0.05f) return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- dots

    MultiMeshInstance3D CreateDots()
    {
        var mesh = new SphereMesh { Radius = 0.06f, Height = 0.12f, RadialSegments = 8, Rings = 4 };
        mesh.Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 0.92f, 0.65f, 0.55f),
        };
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = MaxDots, VisibleInstanceCount = 0 };
        return new MultiMeshInstance3D
        {
            Name = "PathDots",
            Multimesh = mm,
            TopLevel = true,
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    void UpdateDots()
    {
        if (_dots == null) return;
        if (!ShowWaypoints || !HasTarget || _path == null || _view == null)
        {
            if (_dots.Visible) _dots.Visible = false;
            _dots.Multimesh.VisibleInstanceCount = 0;
            return;
        }
        _dots.GlobalTransform = Transform3D.Identity;
        var mm = _dots.Multimesh;
        int n = 0;
        double px = WorldX, pz = WorldZ;
        float ph = Elevation;
        bool pGround = !OnStructure;
        double carry = DotSpacing * 0.8; // first dot a little ahead of the figure
        for (int i = _pathIndex; i < _path.Count && n < MaxDots; i++)
        {
            var w = _path[i];
            double len = Math.Sqrt((w.X - px) * (w.X - px) + (w.Z - pz) * (w.Z - pz));
            bool ground = pGround && !w.OnStructure;
            double t = carry;
            for (; t < len && n < MaxDots; t += DotSpacing)
            {
                double f = t / len;
                double x = px + (w.X - px) * f, z = pz + (w.Z - pz) * f;
                float y = ground ? Mathf.Max(GroundAt(x, z), WaterLevel) : Mathf.Lerp(ph, w.Height, (float)f);
                mm.SetInstanceTransform(n++, new Transform3D(Basis.Identity, new Vector3((float)(x - _view.OriginX), y + 0.08f, (float)(z - _view.OriginZ))));
            }
            carry = t - len;
            px = w.X;
            pz = w.Z;
            ph = w.Height;
            pGround = !w.OnStructure;
        }
        mm.VisibleInstanceCount = n;
        _dots.Visible = n > 0;
    }

    /// <summary>0.37: the path point on a structure the figure has just reached or heads for, within 0.35 m (PlayerLevels.MoveOnLevels).</summary>
    NavPoint? WaypointToBoard()
    {
        if (_path == null) return null;
        for (int i = Math.Max(0, _pathIndex - 1); i <= Math.Min(_path.Count - 1, _pathIndex); i++)
        {
            var w = _path[i];
            if (w.OnStructure && (w.X - WorldX) * (w.X - WorldX) + (w.Z - WorldZ) * (w.Z - WorldZ) < 0.35 * 0.35) return w;
        }
        return null;
    }

    List<NavPoint> _keptPath;
    int _keptIndex;

    void RestoreKept(List<NavPoint> path, int index)
    {
        _path = path;
        _pathIndex = Math.Min(index, path.Count - 1);
        HasTarget = true;
    }
}
