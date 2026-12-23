using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>
/// 0.40: remembers the answers of <see cref="GameAuthority.PlacementProblem"/> (without the players, who move) for the build
/// preview, which asked the same question again every frame: one cell for a building, hundreds for a mine looking for its
/// cliff, one per segment of a wall line. An answer is dropped when something it depends on changes: the terrain
/// (TerrainEditStore.AnyRevision), the placed buildings (BuildingStore.LayoutVersion) or a tree or rock near it
/// (WorldChanges.Changed). Ground heights on the half-metre grid are remembered too. Only the preview uses it: a click and
/// the authority ask the real check. Main thread only.
/// </summary>
public sealed class PlacementCache : IDisposable
{
    const int MaxAnswers = 20000, MaxHeights = 200000;
    /// <summary>Answers are kept per area, so a felled tree only drops those around it. Larger than any footprint plus node reach.</summary>
    const int Area = 24;

    readonly record struct Key(BuildingDef Def, int X, int Z, int Rotation, int Level);

    readonly Func<double, double, float> _ground;
    readonly INodeLookup _nodes;
    readonly WorldChanges _changes;
    readonly BuildingStore _buildings;
    /// <summary>0.49: the answer and what was found on the spot (obstacle, trees and rocks to clear).</summary>
    readonly Dictionary<(int, int), Dictionary<Key, (string Problem, SpotInfo Info)>> _areas = new();
    readonly Dictionary<(int, int), float> _heights = new();
    int _terrain = -1, _answers;
    long _layout = -1;

    /// <summary>Real checks made and answers given from memory (tests, bench).</summary>
    public int Checks { get; private set; }
    public int Hits { get; private set; }
    /// <summary>Heights as the cache hands them to the check (also for MineRules.SnapToCliff).</summary>
    public Func<double, double, float> Ground { get; }

    public PlacementCache(Func<double, double, float> ground, INodeLookup nodes, WorldChanges changes, BuildingStore buildings)
    {
        _ground = ground;
        _nodes = nodes;
        _changes = changes;
        _buildings = buildings;
        Ground = HeightAt;
        if (_changes != null) _changes.Changed += OnNode;
    }

    public void Dispose()
    {
        if (_changes != null) _changes.Changed -= OnNode;
    }

    static int AreaOf(long v) => (int)Math.Floor(v / (double)Area);

    void OnNode(ResourceId id)
    {
        if (_answers == 0) return;
        int ax = AreaOf(id.CellX), az = AreaOf(id.CellZ);
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
            if (_areas.Remove((ax + dx, az + dz), out var gone)) _answers -= gone.Count;
    }

    /// <summary>A number that changes when remembered answers may have changed because of terrain or buildings.</summary>
    public (int Terrain, long Layout) Revision => (TerrainEditStore.AnyRevision, _buildings?.LayoutVersion ?? 0);

    void Validate()
    {
        var (terrain, layout) = Revision;
        if (terrain != _terrain)
        {
            _heights.Clear();
            _layout = -1;
            _terrain = terrain;
        }
        if (layout == _layout && _answers < MaxAnswers) return;
        _areas.Clear();
        _answers = 0;
        _layout = layout;
    }

    float HeightAt(double x, double z)
    {
        double hx = x * 2, hz = z * 2;
        int ix = (int)hx, iz = (int)hz;
        if (ix != hx || iz != hz) return _ground(x, z); // not on the half-metre grid
        if (TerrainEditStore.AnyRevision != _terrain) Validate();
        if (_heights.TryGetValue((ix, iz), out float h)) return h;
        if (_heights.Count >= MaxHeights) _heights.Clear();
        return _heights[(ix, iz)] = _ground(x, z);
    }

    /// <summary>The answer of GameAuthority.PlacementProblem for this spot without any players (null = allowed).</summary>
    public string Problem(BuildingDef def, int x, int z, int rotation, int level) => Problem(def, x, z, rotation, level, out _);

    /// <summary>0.49: also the obstacle or the trees and rocks a site there clears first (shared: do not change it).</summary>
    public string Problem(BuildingDef def, int x, int z, int rotation, int level, out SpotInfo info)
    {
        Validate();
        var area = (AreaOf(x), AreaOf(z));
        var key = new Key(def, x, z, rotation, level);
        if (!_areas.TryGetValue(area, out var answers)) _areas[area] = answers = new Dictionary<Key, (string, SpotInfo)>();
        if (answers.TryGetValue(key, out var known))
        {
            Hits++;
            info = known.Info;
            return known.Problem;
        }
        Checks++;
        info = new SpotInfo(SiteRules.MayClear(def));
        string problem = GameAuthority.PlacementProblem(def, x, z, rotation, _ground == null ? null : Ground, _nodes, _changes, _buildings, null, level, info);
        answers[key] = (problem, info);
        _answers++;
        return problem;
    }
}
