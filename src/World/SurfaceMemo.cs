using System;
using System.Collections.Generic;

namespace Gnomeworks.World;

/// <summary>
/// 0.40 (agent L): <see cref="TileBuilder.SurfaceHeight"/> with the heights of the 1 m grid remembered until the terrain
/// changes, for callers that ask around the same place again and again (a mine's rock mass asks thousands of points over
/// some ten metres, the work area ring of the building in the hand moves by single cells). Main thread only.
/// </summary>
public sealed class SurfaceMemo
{
    const int MaxPoints = 60000;
    readonly WorldGenerator _gen;
    readonly Dictionary<(double, double), float> _points = new();
    int _revision = -1;

    public SurfaceMemo(WorldGenerator gen) => _gen = gen;

    public WorldGenerator Generator => _gen;

    float Point(double x, double z)
    {
        if (_points.TryGetValue((x, z), out float h)) return h;
        if (_points.Count >= MaxPoints) _points.Clear();
        return _points[(x, z)] = _gen.Height(x, z);
    }

    /// <summary>The ground at a whole metre.</summary>
    public float Corner(double x, double z)
    {
        Refresh();
        return Point(x, z);
    }

    void Refresh()
    {
        if (_revision != Game.TerrainEditStore.AnyRevision)
        {
            _points.Clear();
            _revision = Game.TerrainEditStore.AnyRevision;
        }
    }

    public float Height(double x, double z)
    {
        Refresh();
        double x0 = Math.Floor(x), z0 = Math.Floor(z);
        return TileBuilder.SurfaceOf((float)(x - x0), (float)(z - z0), Point(x0, z0), Point(x0 + 1, z0), Point(x0, z0 + 1), Point(x0 + 1, z0 + 1));
    }
}
