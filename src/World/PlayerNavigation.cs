using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Pathfinding for click-to-move (roadmap stage 30). Every walking target of a click (ground,
/// tree or rock to gather, item pile, building to use, water to drink) goes through
/// <see cref="WalkTo"/>: a <see cref="NavSearch"/> on a local grid around start and goal finds a
/// way around trunks, rocks, buildings, deep water and steep slopes, up and down stairs; the
/// figure follows its smoothed waypoints. Long searches run in slices over a few frames. When a
/// new building appears on the way or the figure is stuck, it searches again (a few times). No
/// way: it walks as close as it can and says "Kein Weg gefunden" (ground clicks; the jobs have
/// their own notice). WASD cancels the path. <see cref="SetMoveTarget(double, double)"/> stays the
/// straight walk (scripted tests). 0.40: the search area is wide (NavLimits.Hero: long walks and long walls are walked
/// around too), the figure goes on along the old way while the held button picks a new target, and only buildings that
/// are new on the way start a new search. Small dots show the way ahead (Optionen → Spiel → Steuerung,
/// "Wegpunkte anzeigen").
/// </summary>
public partial class PlayerCharacter
{
    /// <summary>Show the dots along the path (setting "Wegpunkte anzeigen").</summary>
    public static bool ShowWaypoints { get; set; } = true;
    /// <summary>States expanded per step of a running search; steps go on until <see cref="PathFrameMs"/> are used up in a frame.</summary>
    public const int PathSlice = 32; // 0.40: was 256: one step alone could take longer than a frame's share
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
    /// <summary>0.40: buildings added or changed since the last look at the path.</summary>
    readonly List<Building> _navNew = new();
    /// <summary>0.40: where the running search began, and the target it looks for.</summary>
    double _searchX, _searchZ, _searchGoalX, _searchGoalZ;
    /// <summary>0.40: after this long he sets off towards the nearest point found so far, the search goes on meanwhile.</summary>
    const double SetOffSeconds = 0.7;
    double _searchSeconds;
    bool _setOff;
    /// <summary>0.40: walks begun before the search had ended (tests).</summary>
    public int SetOffs { get; private set; }
    /// <summary>0.40: a search is running (tests).</summary>
    public bool PathSearching => _search != null || _asking;
    BuildingStore _navStore;
    /// <summary>
    /// 0.40: terrain heights at whole metres the running search asked for. A height costs several noise layers, and one point
    /// of the surface needs four of them: long searches spent nearly all their time there. Cleared before each search.
    /// </summary>
    readonly Dictionary<(int, int), float> _navHeights = new();
    ulong _navHeightsFrame;
    MultiMeshInstance3D _dots;

    /// <summary>Result of the last finished search (tests, debug).</summary>
    public NavStatus LastPathStatus { get; private set; } = NavStatus.Found;
    /// <summary>Time (ms) the last finished search took over all its slices, and its expanded states (tests, debug).</summary>
    public double LastPathMs { get; private set; }
    public int LastPathExpanded { get; private set; }
    /// <summary>Longest time (ms) a search took in one frame so far (tests).</summary>
    public double MaxPathSliceMs { get; private set; }
    /// <summary>Starts measuring <see cref="MaxPathSliceMs"/> again (tests).</summary>
    public void ResetPathSlice() => MaxPathSliceMs = 0;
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
            Ground = NavGround,
            FillGround = MineModels.FillGround(view.Generator), // 0.44: the rock fill as the server sees it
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
        InitRoutes(); // PlayerRoutes.cs
        _navStore = view.Session?.Buildings;
        if (_navStore != null)
        {
            _navStore.Added += OnNavBuilding;
            _navStore.Changed += OnNavBuilding;
        }
    }

    /// <summary>The ground he walks on as TileBuilder.SurfaceHeight, from remembered heights; decks of piers included.</summary>
    float NavGround(double x, double z)
    {
        float h = NavSurface(x, z);
        return PierDecks.Shown?.Raise(x, z, h) ?? h;
    }

    float NavSurface(double x, double z)
    {
        if (_search == null && _navHeightsFrame != Engine.GetProcessFrames())
        {
            _navHeightsFrame = Engine.GetProcessFrames();
            _navHeights.Clear();
        }
        double x0 = Math.Floor(x), z0 = Math.Floor(z);
        int ix = (int)x0, iz = (int)z0;
        float fx = (float)(x - x0), fz = (float)(z - z0);
        float hb = NavHeight(ix + 1, iz), hc = NavHeight(ix, iz + 1);
        if (fx + fz <= 1f)
        {
            float ha = NavHeight(ix, iz);
            return ha + (hb - ha) * fx + (hc - ha) * fz;
        }
        float hd = NavHeight(ix + 1, iz + 1);
        return hd + (hc - hd) * (1f - fx) + (hb - hd) * (1f - fz);
    }

    float NavHeight(int x, int z)
    {
        if (!_navHeights.TryGetValue((x, z), out float h)) _navHeights[(x, z)] = h = _gen.Height(x, z);
        return h;
    }

    void OnNavBuilding(Building b)
    {
        CheckWalledIn(b); // 0.40 (PlayerStepAside.cs)
        if (HasTarget && (_path != null || PathSearching) && !_navNew.Contains(b)) _navNew.Add(b);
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
        bool same = HasTarget && (_path != null || PathSearching) && goalLevel == _goalLevel
            && (cx - TargetX) * (cx - TargetX) + (cz - TargetZ) * (cz - TargetZ) < 0.25 * 0.25;
        TargetX = cx;
        TargetZ = cz;
        HasTarget = true;
        _stuckTime = 0f;
        _sidestepsLeft = MaxSidesteps; // 0.38 (PlayerSidestep.cs)
        if (same) return;
        bool held = _clickHeld && goalLevel == _goalLevel;
        _goalLevel = goalLevel;
        _pathNotify = notify;
        _repaths = 0;
        _detours = 0;
        if (held && PathSearching) return; // 0.40: the running search ends first, then the newest target gets its own (AdvanceSearch)
        StartSearch(keepWalking: held);
    }

    void StartSearch(bool keepWalking = false)
    {
        if (!keepWalking)
        {
            _path = null;
            _pathIndex = 0;
        }
        _navNew.Clear();
        _searchSeconds = 0;
        _setOff = false;
        _search = null;
        _asking = _append = false;
        _way = null;
        if (StartCaveRoute()) return; // 0.38: inside a cave the way comes from its layout
        AskRoute(); // around water and cliffs (PlayerRoutes.cs), then BeginSearch
    }

    /// <summary>The path search to the target, or to the first corner of its route.</summary>
    void BeginSearch(int budget)
    {
        float h = OnStructure ? _surface : GroundAt(WorldX, WorldZ);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        (_searchX, _searchZ, _searchGoalX, _searchGoalZ) = (WorldX, WorldZ, TargetX, TargetZ);
        _search = _way != null ? SearchLeg(WorldX, WorldZ, h, Level, OnStructure)
            : NavSearch.ForHero(_nav, WorldX, WorldZ, h, Level, OnStructure, TargetX, TargetZ, _goalLevel, budget);
        _searchMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        MaxPathSliceMs = Math.Max(MaxPathSliceMs, _searchMs); // 0.40: the straight line check of a far target counts too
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
        using var prof = Gnomeworks.Game.Profiler.Scope("hero.path"); // 0.15 profiler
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
        if (s.Status == NavStatus.Partial && _pathNotify && (_way == null || _leg.Last)) Warn(NavSearch.TextNoPath, false);
        if (LegFound(s)) // PlayerRoutes.cs
        {
            if (TargetMoved()) StartSearch(keepWalking: true);
            return;
        }
        var (kept, keptIndex) = (_keptPath, _keptIndex);
        _keptPath = null;
        if (s.Path.Count == 0)
        {
            if (kept != null) RestoreKept(kept, keptIndex); // 0.37 (see the repath check)
            else ClearTarget();
            return;
        }
        // 0.40: he set off on the best way so far: back over its corners he passed if the found way is another one.
        var way = s.Path;
        int passed = 0;
        if (_setOff && _path != null)
        {
            var back = _path.GetRange(0, _pathIndex);
            back.Reverse();
            back.Add(new NavPoint(_searchX, _searchZ, _setOffLevel, _setOffHeight, _setOffOn));
            passed = back.Count;
            back.AddRange(way);
            way = back;
        }
        _setOff = false;
        _path = way;
        _pathIndex = 0;
        if (passed > 0)
        {
            float from = OnStructure ? _surface : GroundAt(WorldX, WorldZ);
            for (int i = Math.Min(_path.Count - 1, passed + 4); i > 0 && _pathIndex == 0; i--)
                if (NavSearch.CanWalkStraight(_nav, WorldX, WorldZ, from, Level, OnStructure, _path[i])) _pathIndex = i;
        }
        else
        // 0.40: he walked on meanwhile: not back to where the search began if the next waypoints can be reached from here.
        if ((WorldX - _searchX) * (WorldX - _searchX) + (WorldZ - _searchZ) * (WorldZ - _searchZ) > 0.2 * 0.2)
        {
            float h = OnStructure ? _surface : GroundAt(WorldX, WorldZ);
            while (_pathIndex < _path.Count - 1 && NavSearch.CanWalkStraight(_nav, WorldX, WorldZ, h, Level, OnStructure, _path[_pathIndex + 1])) _pathIndex++;
        }
        // The held button moved on while the search ran: on to the newest target.
        if (TargetMoved()) StartSearch(keepWalking: true);
    }

    bool TargetMoved() => HasTarget && !_asking && (TargetX - _searchGoalX) * (TargetX - _searchGoalX) + (TargetZ - _searchGoalZ) * (TargetZ - _searchGoalZ) > 0.25 * 0.25;

    int _setOffLevel;
    float _setOffHeight;
    bool _setOffOn;

    /// <summary>0.40: the search takes long (a target on a hill without a way up): off to the point nearest to it so far.</summary>
    void SetOff()
    {
        _searchSeconds = 0; // tried again later if there is nothing yet
        if (_search.BestSoFar() is not { } way) return;
        (_setOffLevel, _setOffOn, _setOffHeight) = (Level, OnStructure, OnStructure ? _surface : GroundAt(WorldX, WorldZ));
        _path = way;
        _pathIndex = 0;
        _setOff = true;
        SetOffs++;
    }

    void ClearPath()
    {
        _setOff = false;
        _path = null;
        _search = null;
        _asking = _append = false;
        _way = null;
        _pathIndex = 0;
        _navNew.Clear();
        if (_dots != null) _dots.Visible = false;
    }

    /// <summary>The point to walk to now (waypoint or target); null while a search is still running.</summary>
    (double X, double Z, bool Final)? SteerPoint()
    {
        if (_asking)
        {
            AskRoute();
            if (_asking && _path == null) return null;
        }
        if (_search != null)
        {
            AdvanceSearch();
            if (_search != null && _path == null && (_searchSeconds += GetProcessDeltaTime()) > SetOffSeconds) SetOff(); // 0.40
            if (!HasTarget || (_search != null && _path == null)) return null;
        }
        if (!PathSearching && _navNew.Count > 0)
        {
            bool blocked = PathBlocked();
            _navNew.Clear();
            if (blocked)
            {
                Repaths++;
                var (keep, keepIndex) = (_path, _pathIndex);
                StartSearch();
                // 0.37: a new search that finds nothing (e.g. started halfway up stairs) keeps the old walk
                // instead of dropping the target; the stuck check still ends a walk that really is blocked.
                if (PathSearching) (_keptPath, _keptIndex) = (keep, keepIndex);
                else if (!HasTarget && keep != null) RestoreKept(keep, keepIndex);
            }
            if (PathSearching || !HasTarget) return null;
        }
        if (_path == null) return (TargetX, TargetZ, true);
        while (_pathIndex < _path.Count - 1)
        {
            var w = _path[_pathIndex];
            double dx = w.X - WorldX, dz = w.Z - WorldZ;
            if (dx * dx + dz * dz > WaypointReach * WaypointReach) break;
            // 0.40: no cutting corners on stairs and decks. Leaving stairs at their side a hand too early he was still too high
            // to step off, slid up along the side again and gave up.
            if ((w.OnStructure || OnStructure) && dx * dx + dz * dz > 0.1 * 0.1
                && !NavSearch.CanWalkStraight(_nav, WorldX, WorldZ, OnStructure ? _surface : GroundAt(WorldX, WorldZ), Level, OnStructure, _path[_pathIndex + 1])) break;
            _pathIndex++;
        }
        var p = _path[_pathIndex];
        if (PathSearching && _pathIndex == _path.Count - 1 && (p.X - WorldX) * (p.X - WorldX) + (p.Z - WorldZ) * (p.Z - WorldZ) < 0.25 * 0.25) return null; // 0.40: the old way ends, the new one is still searched
        return (p.X, p.Z, _pathIndex == _path.Count - 1);
    }

    /// <summary>
    /// True if one of the buildings added or changed since the last look stands on the rest of the path (checked every
    /// 0.25 m). 0.40: only those (a long path past hundreds of walls was checked at every building progress), and not gates:
    /// a path through a gate was searched again at every change of any building.
    /// </summary>
    bool PathBlocked()
    {
        if (_path == null || _navStore == null) return false;
        var boxes = new List<(Footprint F, bool Deck)>();
        foreach (var b in _navNew)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (_navStore.Get(b.Id) == null || _nav.Passable(b)) continue;
            if (SiteRules.Waits(b) || LevelRules.IsWalkable(b, def) || WalkRules.Passes(WalkRules.TopOf(def), 0f)) continue;
            bool carries = WalkwayRules.Carries(b, def);
            foreach (var part in PortalGateRules.SolidParts(b, def)) boxes.Add((part, carries)); // 0.40: the gate of a portal is open
            foreach (var mb in MineBodyRules.BoxesOf(b, def, _nav.FillGround ?? _nav.Ground)) boxes.Add((mb, false)); // 0.40: the rock behind a mine too (as the search)
        }
        if (boxes.Count == 0) return false;
        double px = WorldX, pz = WorldZ;
        bool up = Level >= 1;
        for (int i = _pathIndex; i < _path.Count; i++)
        {
            var w = _path[i];
            double len = Math.Sqrt((w.X - px) * (w.X - px) + (w.Z - pz) * (w.Z - pz));
            int n = Math.Max(1, (int)Math.Ceiling(len / 0.25));
            for (int k = 1; k <= n; k++)
            {
                double x = px + (w.X - px) * k / n, z = pz + (w.Z - pz) * k / n;
                foreach (var (f, deck) in boxes)
                    if (!(deck && (up || w.Level >= 1)) && f.DistanceTo(x, z) < Radius - 0.05f) return true; // 0.37, 0.40: this leg runs on the wall; a little less than the search keeps: beside a wall is not blocked
            }
            up = w.Level >= 1;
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
            bool walk = WalkwayRules.Carries(b, def) && (WayRules.IsWalkway(def) || Level >= 1 && WalkwayRules.OpenBelow(def)); // 0.37: wall walk decks too; 0.40: a gate's only from up there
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
