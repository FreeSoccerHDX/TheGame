using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.16 where the caves lie (roadmap stage 40). Deterministic from the world seed, computed the same way on the
// server and every client, so nothing of it travels over the network:
// - Instances: every cave is a region of the world far out in the deep ocean of a world corner (the ocean ring
//   at the edge, K48), where nobody builds or walks. WorldGenerator.Height returns the cave there (floor and
//   rock walls), so the hero, the units, path finding, picking and the terrain renderer all see the cave
//   without special cases; a flat island of rock nobody can reach from the sea.
// - Entrances: flat spots at the foot of a slope in hills and mountains (BaseHeight, without player edits),
//   at least MinSpacing apart, the first one within FirstNear of the world spawn when the terrain allows.

/// <summary>One cave: entrance in the world, instance region with its layout.</summary>
public sealed class CaveSite
{
    public int Id { get; init; }
    /// <summary>Entrance (the mouth) in the world and the direction it faces (radians, 0 = -Z like Unit.Facing).</summary>
    public double EntranceX { get; set; }
    public double EntranceZ { get; set; }
    public float EntranceFacing { get; set; }
    public bool HasEntrance { get; set; }
    /// <summary>Min corner of the instance region (whole metres).</summary>
    public double OriginX { get; init; }
    public double OriginZ { get; init; }
    public CaveLayout Layout { get; init; }
    public int Cell { get; init; }
    public int Margin { get; init; }
    public float Floor { get; init; }
    public float WallTop { get; init; }

    public double SizeX => (Layout.Width + 2 * Margin) * Cell;
    public double SizeZ => (Layout.Depth + 2 * Margin) * Cell;
    public double MaxX => OriginX + SizeX;
    public double MaxZ => OriginZ + SizeZ;
    public string Name => CaveRules.NameOf(Id);

    public bool Contains(double x, double z) => x >= OriginX && z >= OriginZ && x < MaxX && z < MaxZ;

    /// <summary>World position of a layout cell position (fractional cells).</summary>
    public (double X, double Z) World(double cx, double cz) => (OriginX + (cx + Margin) * Cell, OriginZ + (cz + Margin) * Cell);

    /// <summary>Layout cell of a world position (may lie outside the layout).</summary>
    public (int X, int Z) CellOf(double x, double z) =>
        ((int)Math.Floor((x - OriginX) / Cell) - Margin, (int)Math.Floor((z - OriginZ) / Cell) - Margin);

    public bool FloorAt(double x, double z)
    {
        var (cx, cz) = CellOf(x, z);
        return Layout.IsFloor(cx, cz);
    }

    public (double X, double Z) ExitPos => World(Layout.Exit.X, Layout.Exit.Z);
    public (double X, double Z) ChestPos => World(Layout.Chest.X, Layout.Chest.Z);

    /// <summary>Where a hero stands outside after leaving (2.5 m in front of the mouth).</summary>
    public (double X, double Z) OutsidePos => (EntranceX - Math.Sin(EntranceFacing) * 2.5, EntranceZ - Math.Cos(EntranceFacing) * 2.5);

    /// <summary>Where the n-th hero appears inside (next to the exit, spread a little).</summary>
    public (double X, double Z) InsidePos(int n)
    {
        var (x, z) = ExitPos;
        double a = n * 2.399963, r = n == 0 ? 0 : 0.9;
        return (x + Math.Cos(a) * r, z - Cell * 1.5 + Math.Sin(a) * r * 0.5);
    }
}

/// <summary>All caves of a world.</summary>
public sealed class CaveWorld
{
    readonly List<CaveSite> _sites;
    readonly double _minX, _minZ, _maxX, _maxZ;
    readonly Func<double, double, float> _baseHeight;
    readonly double _worldMinX, _worldMaxX, _worldMinZ, _worldMaxZ, _halfMin, _edgeWidth;
    readonly int _seed;
    readonly CaveData _data;
    readonly object _lock = new();
    volatile bool _entrancesDone;

    public IReadOnlyList<CaveSite> Sites
    {
        get
        {
            EnsureEntrances();
            return _sites;
        }
    }

    /// <summary>Caves with an entrance (the ones players can visit).</summary>
    public IEnumerable<CaveSite> Open => Sites.Where(s => s.HasEntrance);

    public CaveSite Get(int id) => id >= 0 && id < Sites.Count ? Sites[id] : null;

    /// <summary>
    /// Instance regions in the ocean corners (each validated: deep sea under the whole region), layouts per cave.
    /// Entrances are searched on first use of <see cref="Sites"/>.
    /// </summary>
    public CaveWorld(int seed, double minX, double maxX, double minZ, double maxZ, double halfMin, double edgeWidth,
        Func<double, double, float> baseHeight, CaveData data = null)
    {
        _data = data ?? CaveDatabase.Data;
        _seed = seed;
        _baseHeight = baseHeight;
        (_worldMinX, _worldMaxX, _worldMinZ, _worldMaxZ, _halfMin, _edgeWidth) = (minX, maxX, minZ, maxZ, halfMin, edgeWidth);
        _sites = new List<CaveSite>();
        int count = Math.Max(0, _data.Count);
        if (count == 0 || baseHeight == null)
        {
            _minX = _minZ = double.MaxValue;
            _maxX = _maxZ = double.MinValue;
            _entrancesDone = true;
            return;
        }
        int cell = Math.Max(1, _data.Cell), margin = Math.Max(2, _data.Margin);
        double size = Math.Max(_data.Width, _data.Depth) * cell + 2.0 * margin * cell;
        double step = Math.Ceiling(size + 130);
        const double inset = 130;
        var slots = new List<(double X, double Z)>();
        // Four corners, a 2 × 2 block of regions in each, taken in turn.
        for (int k = 0; k < 4; k++)
        for (int c = 0; c < 4; c++)
        {
            int i = k % 2, j = k / 2;
            double x = c % 2 == 0 ? minX + inset + i * step : maxX - inset - size - i * step;
            double z = c / 2 == 0 ? minZ + inset + j * step : maxZ - inset - size - j * step;
            slots.Add((Math.Floor(x), Math.Floor(z)));
        }
        _minX = _minZ = double.MaxValue;
        _maxX = _maxZ = double.MinValue;
        int id = 0;
        foreach (var (x, z) in slots)
        {
            if (id >= count) break;
            if (!DeepSea(x, z, size)) continue;
            var layout = CaveGenerator.Generate(unchecked(seed * 31 + id * 977 + 5), _data);
            var site = new CaveSite
            {
                Id = id, OriginX = x, OriginZ = z, Layout = layout, Cell = cell, Margin = margin,
                Floor = _data.Floor, WallTop = _data.Floor + Math.Max(1.5f, _data.WallHeight),
            };
            _sites.Add(site);
            _minX = Math.Min(_minX, x);
            _minZ = Math.Min(_minZ, z);
            _maxX = Math.Max(_maxX, site.MaxX);
            _maxZ = Math.Max(_maxZ, site.MaxZ);
            id++;
        }
    }

    bool DeepSea(double x, double z, double size)
    {
        for (int j = -1; j <= 4; j++)
        for (int i = -1; i <= 4; i++)
            if (_baseHeight(x + size * i / 3.0, z + size * j / 3.0) > -6f) return false;
        return true;
    }

    /// <summary>The cave whose instance region holds (x, z), or null (cheap: one box test outside the caves).</summary>
    public CaveSite SiteAt(double x, double z)
    {
        if (x < _minX || z < _minZ || x >= _maxX || z >= _maxZ) return null;
        foreach (var s in _sites)
            if (s.Contains(x, z)) return s;
        return null;
    }

    /// <summary>True inside any cave region (floor or rock).</summary>
    public bool InCave(double x, double z) => SiteAt(x, z) != null;

    /// <summary>Height inside a cave region: the floor on floor cells, the wall top on rock; false outside.</summary>
    public bool TryHeight(double x, double z, out float height)
    {
        height = 0f;
        var s = SiteAt(x, z);
        if (s == null) return false;
        height = s.FloorAt(x, z) ? s.Floor : s.WallTop;
        return true;
    }

    /// <summary>True if a circle inside a cave region touches rock (units: walls are obstacles).</summary>
    public bool WallAt(double x, double z, double radius)
    {
        var s = SiteAt(x, z);
        if (s == null) return false;
        var (c0x, c0z) = s.CellOf(x - radius, z - radius);
        var (c1x, c1z) = s.CellOf(x + radius, z + radius);
        for (int cz = c0z; cz <= c1z; cz++)
        for (int cx = c0x; cx <= c1x; cx++)
            if (!s.Layout.IsFloor(cx, cz)) return true;
        return false;
    }

    // ---------------------------------------------------------------- entrances

    void EnsureEntrances()
    {
        if (_entrancesDone) return;
        lock (_lock)
        {
            if (_entrancesDone) return;
            FindEntrances();
            _entrancesDone = true;
        }
    }

    float H(double x, double z) => _baseHeight(x, z);

    void FindEntrances()
    {
        if (_sites.Count == 0) return;
        var (spX, spZ) = SpawnOf();
        double inner = _halfMin - _edgeWidth * 0.5;
        double lo = Math.Max(_worldMinX, -inner), hi = Math.Min(_worldMaxX, inner);
        double loZ = Math.Max(_worldMinZ, -inner), hiZ = Math.Min(_worldMaxZ, inner);
        double step = Math.Max(36, Math.Max(hi - lo, hiZ - loZ) / 140);
        var cands = new List<(double X, double Z, float Facing, double Spawn, ulong Hash)>();
        for (double z = loZ; z < hiZ; z += step)
        for (double x = lo; x < hi; x += step)
        {
            // A jitter per sample, so the entrances do not sit on a visible grid.
            ulong h = Mix(unchecked((ulong)(uint)_seed * 0x9E3779B97F4A7C15UL ^ (ulong)(long)Math.Floor(x) * 0xBF58476D1CE4E5B9UL ^ (ulong)(long)Math.Floor(z) * 0x94D049BB133111EBUL));
            double px = Math.Round(x + ((h & 0xFFFF) / 65535.0 - 0.5) * step * 0.6);
            double pz = Math.Round(z + (((h >> 16) & 0xFFFF) / 65535.0 - 0.5) * step * 0.6);
            if (!Entrance(px, pz, out float facing)) continue;
            double ds = Math.Sqrt((px - spX) * (px - spX) + (pz - spZ) * (pz - spZ));
            if (ds < _data.SpawnClear) continue;
            cands.Add((px, pz, facing, ds, h));
        }
        var picked = new List<(double X, double Z, float F)>();
        // The first cave near the spawn: the coarse grid has only a few samples there, so search finely.
        var near = cands.Where(c => c.Spawn <= _data.FirstNear).OrderBy(c => c.Spawn).FirstOrDefault();
        if (near.Spawn <= 0)
        {
            const double fine = 12;
            for (double z = spZ - _data.FirstNear; z <= spZ + _data.FirstNear; z += fine)
            for (double x = spX - _data.FirstNear; x <= spX + _data.FirstNear; x += fine)
            {
                double ds = Math.Sqrt((x - spX) * (x - spX) + (z - spZ) * (z - spZ));
                if (ds < _data.SpawnClear || ds > _data.FirstNear || (near.Spawn > 0 && ds >= near.Spawn)) continue;
                if (x < lo || x > hi || z < loZ || z > hiZ || !Entrance(x, z, out float f)) continue;
                near = (x, z, f, ds, 1UL);
            }
        }
        if (near.Spawn > 0) picked.Add((near.X, near.Z, near.Facing));
        foreach (var c in cands.OrderBy(c => c.Hash))
        {
            if (picked.Count >= _sites.Count) break;
            if (picked.Any(p => (p.X - c.X) * (p.X - c.X) + (p.Z - c.Z) * (p.Z - c.Z) < _data.MinSpacing * _data.MinSpacing)) continue;
            picked.Add((c.X, c.Z, c.Facing));
        }
        for (int i = 0; i < _sites.Count && i < picked.Count; i++)
        {
            _sites[i].EntranceX = picked[i].X;
            _sites[i].EntranceZ = picked[i].Z;
            _sites[i].EntranceFacing = picked[i].F;
            _sites[i].HasEntrance = true;
        }
    }

    /// <summary>A flat spot in the hills or mountains with a rise behind it; the mouth faces away from the rise.</summary>
    bool Entrance(double x, double z, out float facing)
    {
        facing = 0f;
        float h = H(x, z);
        if (h < 10f || h > 105f) return false;
        const double e = 2.0;
        if (Math.Abs(H(x + e, z) - h) > 0.5f || Math.Abs(H(x - e, z) - h) > 0.5f || Math.Abs(H(x, z + e) - h) > 0.5f || Math.Abs(H(x, z - e) - h) > 0.5f) return false;
        float best = 0f;
        double bestA = 0;
        for (int k = 0; k < 8; k++)
        {
            double a = k * Math.PI / 4;
            float rise = H(x + Math.Sin(a) * 9, z + Math.Cos(a) * 9) - h;
            if (rise > best)
            {
                best = rise;
                bestA = a;
            }
        }
        if (best < 3.5f) return false;
        // The rise lies at direction bestA (dx = sin, dz = cos); the mouth faces the other way. Facing 0 = -Z.
        double fx = -Math.Sin(bestA), fz = -Math.Cos(bestA);
        facing = (float)Math.Atan2(-fx, -fz);
        // The spot in front must be walkable too.
        float front = H(x + fx * 3, z + fz * 3);
        return Math.Abs(front - h) < 1.2f && front > 0.6f;
    }

    /// <summary>Same search as WorldGenerator.FindSpawn, on the generated heights.</summary>
    (double X, double Z) SpawnOf()
    {
        double limit = _halfMin - _edgeWidth;
        for (double r = 0; r < limit; r += 48.0)
        {
            int samples = Math.Max(1, (int)(Math.PI * 2.0 * r / 48.0));
            double phase = (_seed & 0xFFFF) / 65535.0 * Math.PI * 2.0;
            for (int i = 0; i < samples; i++)
            {
                double a = phase + i * Math.PI * 2.0 / samples;
                double x = Math.Round(Math.Cos(a) * r), z = Math.Round(Math.Sin(a) * r);
                float h = H(x, z);
                if (h < 4f || h > 32f) continue;
                if (Slope(x, z, 4.0) > 0.06f) continue;
                return (x, z);
            }
        }
        return (0, 0);
    }

    float Slope(double x, double z, double step)
    {
        float hl = H(x - step, z), hr = H(x + step, z), hd = H(x, z - step), hu = H(x, z + step);
        double nx = hl - hr, ny = 2.0 * step, nz = hd - hu;
        return (float)(1.0 - ny / Math.Sqrt(nx * nx + ny * ny + nz * nz));
    }

    static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
