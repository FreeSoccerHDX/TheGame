using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.16 where the caves lie (roadmap stage 40). Deterministic from the world seed, computed the same way on the
// server and every client, so nothing of it travels over the network:
// - Instances: every cave is a region of the world far out in the deep ocean of a world corner (the ocean ring
//   at the edge, K48), where nobody builds or walks. WorldGenerator.Height returns the cave there (floor and
//   rock walls), so the hero, the units, path finding, picking and the terrain renderer all see the cave
//   without special cases; a flat island of rock nobody can reach from the sea.
// - Entrances: flat spots at the foot of a slope in hills and mountains (BaseHeight, without player edits),
//   at least MinSpacing apart, the first one within FirstNear of the world spawn when the terrain allows.
// - 0.31: entrances sit at the foot of a real cliff face (rock rising behind and beside the mouth, open, walkable
//   ground in front, no hill or mountain blocking the way, not in an NPC settlement). The terrain around the mouth is
//   shaped (ShapeHeight: a flat pad and path in front, a rock face behind and around the opening) and no trees or
//   rocks grow there (ClearAt). Entrances are not saved.
// - 0.45: more caves in bigger worlds (CaveRules.CountFor); every cave has a level by the distance of its entrance to the
//   world spawn (CaveRules.LevelAt): stronger and more monsters, better loot. The cave nearest to the spawn is always
//   level 1. Like the rest worked out from the seed everywhere, not sent and not saved.

/// <summary>One cave: entrance in the world, instance region with its layout.</summary>
public sealed class CaveSite
{
    public int Id { get; init; }
    /// <summary>Entrance (the mouth) in the world and the direction it faces (radians, 0 = -Z like Unit.Facing).</summary>
    public double EntranceX { get; set; }
    public double EntranceZ { get; set; }
    public float EntranceFacing { get; set; }
    public bool HasEntrance { get; set; }
    /// <summary>0.31: generated ground height at the mouth (the pad and the path in front are flattened to it).</summary>
    public float EntranceHeight { get; set; }
    /// <summary>Min corner of the instance region (whole metres).</summary>
    public double OriginX { get; init; }
    public double OriginZ { get; init; }
    public CaveLayout Layout { get; init; }
    public int Cell { get; init; }
    public int Margin { get; init; }
    public float Floor { get; init; }
    public float WallTop { get; init; }
    /// <summary>0.38: seed of the cave's shape (walls, ceiling, floor bumps, decoration; CaveShape.cs). Same in every process.</summary>
    public int Seed { get; init; }

    CaveShape _shape;
    readonly object _shapeLock = new();

    /// <summary>
    /// 0.38: the cave's 3D shape (uneven walls, ceiling, floor bumps, decoration, stalagmite pillars), built on first use
    /// from the layout and <see cref="Seed"/> (nothing of it is saved or sent). Thread-safe.
    /// </summary>
    public CaveShape Shape
    {
        get
        {
            if (_shape != null) return _shape;
            lock (_shapeLock) return _shape ??= new CaveShape(this);
        }
    }

    /// <summary>0.38: height of the (gently bumpy) floor at a world position (CaveShape.Bump).</summary>
    public float FloorHeight(double x, double z) => Floor + CaveShape.Bump(Seed, (float)(x - OriginX), (float)(z - OriginZ));

    /// <summary>0.38: distance (m) from a world position to the nearest floor cell (0 on the floor), searched up to <paramref name="max"/> m.</summary>
    public double FloorDistance(double x, double z, double max)
    {
        var (cx, cz) = CellOf(x, z);
        if (Layout.IsFloor(cx, cz)) return 0;
        int r = (int)Math.Ceiling(max / Cell);
        double best = max;
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (!Layout.IsFloor(cx + dx, cz + dz)) continue;
            double x0 = OriginX + (cx + dx + Margin) * Cell, z0 = OriginZ + (cz + dz + Margin) * Cell;
            double ox = Math.Max(Math.Max(x0 - x, 0), x - (x0 + Cell)), oz = Math.Max(Math.Max(z0 - z, 0), z - (z0 + Cell));
            double d = Math.Sqrt(ox * ox + oz * oz);
            if (d < best) best = d;
        }
        return best;
    }

    public double SizeX => (Layout.Width + 2 * Margin) * Cell;
    public double SizeZ => (Layout.Depth + 2 * Margin) * Cell;
    public double MaxX => OriginX + SizeX;
    public double MaxZ => OriginZ + SizeZ;
    public string Name => CaveRules.NameOf(Id);
    /// <summary>0.49: look and dwellers by the cave's name (null = plain rock).</summary>
    public CaveThemeDef Theme => _theme ??= CaveThemes.Of(null, Id);
    CaveThemeDef _theme;
    /// <summary>0.45: level (1 = easiest) by the entrance's distance to the world spawn (set with the entrances).</summary>
    public int Level { get; set; } = 1;
    /// <summary>0.45: the additional monsters of the level (CaveGenerator.ExtraSpawns).</summary>
    public IReadOnlyList<CaveSpawn> Extra { get; set; } = Array.Empty<CaveSpawn>();
    /// <summary>0.45: every monster of the cave: the layout's and the level's.</summary>
    public IEnumerable<CaveSpawn> Monsters => Layout.Spawns.Concat(Extra);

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

    /// <summary>0.31: unit vector the mouth faces (out of the cliff).</summary>
    public (double X, double Z) FrontDir => (-Math.Sin(EntranceFacing), -Math.Cos(EntranceFacing));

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
    /// <summary>0.45: the strips between the corners: no region touches x in [min, max) or z in [min, max).</summary>
    readonly double _innerMinX = double.MinValue, _innerMaxX = double.MaxValue, _innerMinZ = double.MinValue, _innerMaxZ = double.MaxValue;
    readonly Func<double, double, float> _baseHeight;
    /// <summary>The world spawn, and whether a place can be reached on foot from it (the first cave; null = not asked).</summary>
    readonly Func<(double X, double Z)> _spawn;
    readonly Func<double, double, bool> _home;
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

    /// <summary>Places the entrances must keep away from (NPC settlements; set by WorldGenerator before first use).</summary>
    public Func<double, double, bool> Blocked { get; set; }

    /// <summary>Radius around a mouth in which <see cref="ShapeHeight"/> and <see cref="ClearAt"/> act (m).</summary>
    public const double ShapeRadius = 15.0;
    /// <summary>Length of the flattened path in front of a mouth (m) and its half width at the mouth.</summary>
    public const double PathLength = 11.0, PathHalfWidth = 2.6;
    /// <summary>Height of the rock face shaped behind and around the opening (m above the mouth).</summary>
    public const float FaceHeight = 6.0f;

    CaveSite[] _mouths = Array.Empty<CaveSite>();
    /// <summary>0.45: the mouths by map square of <see cref="MouthSquare"/> m (registered up to ShapeRadius around them), so a height sample costs the same with 8 and with 36 caves.</summary>
    const double MouthSquare = 512;
    CaveSite[][] _mouthGrid;
    int _mouthCols, _mouthRows;

    /// <summary>The mouths whose surroundings (<see cref="ShapeRadius"/>) may cover (x, z).</summary>
    CaveSite[] MouthsNear(double x, double z)
    {
        EnsureEntrances();
        var grid = _mouthGrid;
        if (grid == null || !(x >= _worldMinX && z >= _worldMinZ)) return _mouths;
        int cx = (int)((x - _worldMinX) * (1 / MouthSquare)), cz = (int)((z - _worldMinZ) * (1 / MouthSquare));
        return cx >= _mouthCols || cz >= _mouthRows ? _mouths : grid[cz * _mouthCols + cx] ?? Array.Empty<CaveSite>();
    }

    void BuildMouthGrid()
    {
        int cols = (int)((_worldMaxX - _worldMinX) / MouthSquare) + 1, rows = (int)((_worldMaxZ - _worldMinZ) / MouthSquare) + 1;
        var grid = new CaveSite[cols * rows][];
        foreach (var s in _mouths)
            for (int cz = Cell(s.EntranceZ - ShapeRadius - _worldMinZ, rows); cz <= Cell(s.EntranceZ + ShapeRadius - _worldMinZ, rows); cz++)
            for (int cx = Cell(s.EntranceX - ShapeRadius - _worldMinX, cols); cx <= Cell(s.EntranceX + ShapeRadius - _worldMinX, cols); cx++)
                grid[cz * cols + cx] = (grid[cz * cols + cx] ?? Array.Empty<CaveSite>()).Append(s).ToArray();
        (_mouthCols, _mouthRows, _mouthGrid) = (cols, rows, grid);
        static int Cell(double v, int n) => Math.Clamp((int)(v / MouthSquare), 0, n - 1);
    }

    public CaveSite Get(int id) => id >= 0 && id < Sites.Count ? Sites[id] : null;

    /// <summary>
    /// Instance regions in the ocean corners (each validated: deep sea under the whole region), layouts per cave.
    /// Entrances are searched on first use of <see cref="Sites"/>.
    /// </summary>
    public CaveWorld(int seed, double minX, double maxX, double minZ, double maxZ, double halfMin, double edgeWidth,
        Func<double, double, float> baseHeight, Func<(double X, double Z)> spawn, CaveData data = null, Func<double, double, bool> home = null)
    {
        _spawn = spawn;
        _home = home;
        _data = data ?? CaveDatabase.Data;
        _seed = seed;
        _baseHeight = baseHeight;
        (_worldMinX, _worldMaxX, _worldMinZ, _worldMaxZ, _halfMin, _edgeWidth) = (minX, maxX, minZ, maxZ, halfMin, edgeWidth);
        _sites = new List<CaveSite>();
        int count = Math.Clamp(CaveRules.CountFor(_data, maxX - minX, maxZ - minZ), 0, CaveDatabase.MaxCount);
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
        // Four corners, a 2 × 2 block of regions in each, taken in turn; 0.45: then the ring around it (3 × 3).
        foreach (var (i, j) in new[] { (0, 0), (1, 0), (0, 1), (1, 1), (2, 0), (0, 2), (2, 1), (1, 2), (2, 2) })
        for (int c = 0; c < 4; c++)
        {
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
            var layout = CaveGenerator.Generate(unchecked(seed * 31 + id * 977 + 5), _data, CaveThemes.Of(_data, id));
            var site = new CaveSite
            {
                Id = id, OriginX = x, OriginZ = z, Layout = layout, Cell = cell, Margin = margin,
                Floor = _data.Floor, WallTop = _data.Floor + Math.Max(1.5f, _data.WallHeight),
                Seed = unchecked(seed * 31 + id * 977 + 5),
            };
            _sites.Add(site);
            _minX = Math.Min(_minX, x);
            _minZ = Math.Min(_minZ, z);
            _maxX = Math.Max(_maxX, site.MaxX);
            _maxZ = Math.Max(_maxZ, site.MaxZ);
            id++;
        }
        double midX = (minX + maxX) / 2, midZ = (minZ + maxZ) / 2;
        foreach (var s in _sites)
        {
            if (s.OriginX < midX) _innerMinX = Math.Max(_innerMinX, s.MaxX);
            else _innerMaxX = Math.Min(_innerMaxX, s.OriginX);
            if (s.OriginZ < midZ) _innerMinZ = Math.Max(_innerMinZ, s.MaxZ);
            else _innerMaxZ = Math.Min(_innerMaxZ, s.OriginZ);
        }
    }

    bool DeepSea(double x, double z, double size)
    {
        for (int j = -1; j <= 4; j++)
        for (int i = -1; i <= 4; i++)
            if (_baseHeight(x + size * i / 3.0, z + size * j / 3.0) > -6f) return false;
        return true;
    }

    /// <summary>The cave whose instance region holds (x, z), or null (cheap: box tests outside the corners).</summary>
    public CaveSite SiteAt(double x, double z)
    {
        if (x < _minX || z < _minZ || x >= _maxX || z >= _maxZ) return null;
        if (x >= _innerMinX && x < _innerMaxX || z >= _innerMinZ && z < _innerMaxZ) return null; // 0.45: between the corners
        foreach (var s in _sites)
            if (s.Contains(x, z)) return s;
        return null;
    }

    /// <summary>True inside any cave region (floor or rock).</summary>
    public bool InCave(double x, double z) => SiteAt(x, z) != null;

    /// <summary>
    /// Height inside a cave region; false outside. 0.38: the (gently bumpy) floor on floor cells and up to
    /// <see cref="CaveShape.GroundFlat"/> m into the rock (under the uneven rock walls of CaveShape, which stand there),
    /// then rising to the wall top until <see cref="CaveShape.GroundRock"/> m. Before 0.38 the rock rose right at the cell
    /// edge (on one side inside the floor cell), so the hero stopped up to 1.4 m short of a wall and stuck at corners; now
    /// the walls are round obstacles for everybody (<see cref="WallAt"/>, <see cref="PushOut"/>).
    /// </summary>
    public bool TryHeight(double x, double z, out float height)
    {
        height = 0f;
        var s = SiteAt(x, z);
        if (s == null) return false;
        if (s.FloorAt(x, z))
        {
            height = s.FloorHeight(x, z);
            return true;
        }
        double d = s.FloorDistance(x, z, CaveShape.GroundRock);
        if (d >= CaveShape.GroundRock) height = s.WallTop;
        else
        {
            float f = s.FloorHeight(x, z);
            double t = Math.Clamp((d - CaveShape.GroundFlat) / (CaveShape.GroundRock - CaveShape.GroundFlat), 0, 1);
            height = (float)(f + (s.WallTop - f) * t);
        }
        return true;
    }

    /// <summary>True if a circle inside a cave region touches rock (units: walls are obstacles). 0.38: or a big stalagmite.</summary>
    public bool WallAt(double x, double z, double radius)
    {
        var s = SiteAt(x, z);
        if (s == null) return false;
        var (c0x, c0z) = s.CellOf(x - radius, z - radius);
        var (c1x, c1z) = s.CellOf(x + radius, z + radius);
        for (int cz = c0z; cz <= c1z; cz++)
        for (int cx = c0x; cx <= c1x; cx++)
            if (!s.Layout.IsFloor(cx, cz)) return true;
        foreach (var (px, pz, pr) in s.Shape.Pillars)
        {
            double dx = x - (s.OriginX + px), dz = z - (s.OriginZ + pz), m = radius + pr;
            if (dx * dx + dz * dz < m * m) return true;
        }
        return false;
    }

    /// <summary>
    /// 0.38: pushes a circle out of the rock cells and stalagmite pillars of a cave (the hero's collision: he slides along
    /// the walls, also round corners). False if nothing moved or (x, z) lies in no cave.
    /// </summary>
    public bool PushOut(ref double x, ref double z, double radius)
    {
        var s = SiteAt(x, z);
        if (s == null) return false;
        bool moved = false;
        for (int pass = 0; pass < 3; pass++)
        {
            bool any = false;
            var (c0x, c0z) = s.CellOf(x - radius, z - radius);
            var (c1x, c1z) = s.CellOf(x + radius, z + radius);
            for (int cz = c0z; cz <= c1z; cz++)
            for (int cx = c0x; cx <= c1x; cx++)
            {
                if (s.Layout.IsFloor(cx, cz)) continue;
                double bx0 = s.OriginX + (cx + s.Margin) * s.Cell, bz0 = s.OriginZ + (cz + s.Margin) * s.Cell;
                double bx1 = bx0 + s.Cell, bz1 = bz0 + s.Cell;
                double px = Math.Clamp(x, bx0, bx1), pz = Math.Clamp(z, bz0, bz1);
                double dx = x - px, dz = z - pz, d = Math.Sqrt(dx * dx + dz * dz);
                if (d >= radius) continue;
                if (d > 1e-6)
                {
                    x = px + dx / d * radius;
                    z = pz + dz / d * radius;
                }
                else
                {
                    // Inside the rock cell: out through the edge that leads to the floor (or the nearest one).
                    double l = x - bx0, r = bx1 - x, t = z - bz0, b = bz1 - z;
                    if (!s.Layout.IsFloor(cx - 1, cz)) l += 100;
                    if (!s.Layout.IsFloor(cx + 1, cz)) r += 100;
                    if (!s.Layout.IsFloor(cx, cz - 1)) t += 100;
                    if (!s.Layout.IsFloor(cx, cz + 1)) b += 100;
                    double m = Math.Min(Math.Min(l, r), Math.Min(t, b));
                    if (m == l) x = bx0 - radius;
                    else if (m == r) x = bx1 + radius;
                    else if (m == t) z = bz0 - radius;
                    else z = bz1 + radius;
                }
                any = true;
            }
            foreach (var (qx, qz, qr) in s.Shape.Pillars)
            {
                double dx = x - (s.OriginX + qx), dz = z - (s.OriginZ + qz), m = radius + qr, d2 = dx * dx + dz * dz;
                if (d2 >= m * m) continue;
                double d = Math.Sqrt(d2);
                if (d < 1e-6)
                {
                    dx = 1;
                    dz = 0;
                    d = 1;
                }
                x = s.OriginX + qx + dx / d * m;
                z = s.OriginZ + qz + dz / d * m;
                any = true;
            }
            if (!any) break;
            moved = true;
        }
        return moved;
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
        var picked = Search();
        for (int i = 0; i < _sites.Count && i < picked.Count; i++)
        {
            _sites[i].EntranceX = picked[i].X;
            _sites[i].EntranceZ = picked[i].Z;
            _sites[i].EntranceFacing = picked[i].F;
            _sites[i].EntranceHeight = H(picked[i].X, picked[i].Z);
            _sites[i].HasEntrance = true;
        }
        var mouths = _sites.Where(s => s.HasEntrance).ToArray();
        // 0.45: levels by the distance to the spawn; the nearest one is always easy.
        var (spX, spZ) = _spawn();
        double Away(CaveSite s) => Math.Sqrt((s.EntranceX - spX) * (s.EntranceX - spX) + (s.EntranceZ - spZ) * (s.EntranceZ - spZ));
        var nearest = mouths.MinBy(Away);
        foreach (var s in mouths)
        {
            s.Level = s == nearest ? 1 : CaveRules.LevelAt(_data, Away(s));
            s.Extra = CaveGenerator.ExtraSpawns(s.Layout, s.Seed, CaveRules.LevelDef(_data, s.Level).Extra, _data, s.Theme);
        }
        _mouths = mouths;
        BuildMouthGrid();
    }

    /// <summary>
    /// The entrance search: candidates on a jittered grid over the land (the test may move a candidate to the foot
    /// of the cliff next to it), the first one near the spawn (a fine search there when the grid has none), the rest
    /// in hash order at least MinSpacing apart.
    /// </summary>
    List<(double X, double Z, float F)> Search()
    {
        var (spX, spZ) = _spawn();
        double inner = _halfMin - _edgeWidth * 0.5;
        double lo = Math.Max(_worldMinX, -inner), hi = Math.Min(_worldMaxX, inner);
        double loZ = Math.Max(_worldMinZ, -inner), hiZ = Math.Min(_worldMaxZ, inner);
        double step = Math.Max(36, Math.Max(hi - lo, hiZ - loZ) / 140);
        var blocked = Blocked;
        var cands = new List<(double X, double Z, float Facing, double Spawn, ulong Hash)>();
        for (double z = loZ; z < hiZ; z += step)
        for (double x = lo; x < hi; x += step)
        {
            // A jitter per sample, so the entrances do not sit on a visible grid.
            ulong h = Mix(unchecked((ulong)(uint)_seed * 0x9E3779B97F4A7C15UL ^ (ulong)(long)Math.Floor(x) * 0xBF58476D1CE4E5B9UL ^ (ulong)(long)Math.Floor(z) * 0x94D049BB133111EBUL));
            double px = Math.Round(x + ((h & 0xFFFF) / 65535.0 - 0.5) * step * 0.6);
            double pz = Math.Round(z + (((h >> 16) & 0xFFFF) / 65535.0 - 0.5) * step * 0.6);
            if (!CliffFoot(px, pz, out double ex, out double ez, out float facing)) continue;
            if (ex < lo || ex > hi || ez < loZ || ez > hiZ) continue;
            double ds = Math.Sqrt((ex - spX) * (ex - spX) + (ez - spZ) * (ez - spZ));
            if (ds < _data.SpawnClear) continue;
            if (blocked != null && blocked(ex, ez)) continue;
            cands.Add((ex, ez, facing, ds, h));
        }
        var picked = new List<(double X, double Z, float F)>();
        // The first cave near the spawn: the coarse grid has only a few samples there, so search finely.
        var near = cands.Where(c => c.Spawn <= _data.FirstNear).OrderBy(c => c.Spawn).FirstOrDefault(c => _home == null || _home(c.X, c.Z)); // 0.40: on the spawn's land
        void Fine(double from, double to, double fine)
        {
            for (double z = spZ - to; z <= spZ + to; z += fine)
            for (double x = spX - to; x <= spX + to; x += fine)
            {
                double d0 = Math.Sqrt((x - spX) * (x - spX) + (z - spZ) * (z - spZ));
                if (d0 < from - 20 || d0 > to + 20 || (near.Spawn > 0 && d0 >= near.Spawn + 20)) continue;
                if (x < lo || x > hi || z < loZ || z > hiZ || !CliffFoot(x, z, out double ex, out double ez, out float f)) continue;
                double ds = Math.Sqrt((ex - spX) * (ex - spX) + (ez - spZ) * (ez - spZ));
                if (ds < _data.SpawnClear || ds > to || (near.Spawn > 0 && ds >= near.Spawn)) continue;
                if (blocked != null && blocked(ex, ez)) continue;
                if (_home != null && !_home(ex, ez)) continue; // 0.40
                near = (ex, ez, f, ds, 1UL);
            }
        }
        if (near.Spawn <= 0) Fine(_data.SpawnClear, _data.FirstNear, 12);
        // 0.45: there is always a cave for beginners: none that near, then a little farther, else the nearest there is.
        // (rings outwards, coarser and coarser: cheap, and only in the few worlds with flat land around the start).
        double grid = 16;
        for (double from = _data.FirstNear; near.Spawn <= 0 && from > 0 && from < _data.FirstFar; from *= 1.6, grid *= 1.4)
            Fine(from, Math.Min(from * 1.6, _data.FirstFar), grid);
        if (near.Spawn <= 0)
        {
            var byWay = cands.OrderBy(c => c.Spawn).ToList();
            near = byWay.FirstOrDefault(c => _home == null || _home(c.X, c.Z));
            if (near.Spawn <= 0) near = byWay.FirstOrDefault();
        }
        if (near.Spawn > 0) picked.Add((near.X, near.Z, near.Facing));
        var byHash = cands.OrderBy(c => c.Hash).ToList();
        bool Apart(double x, double z) => !picked.Any(p => (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z) < _data.MinSpacing * _data.MinSpacing);
        // 0.45: one cave of every level first (as far as the land has a place), so the way out gets harder step by step.
        for (int level = 2; level <= _data.Levels.Count && picked.Count > 0 && picked.Count < _sites.Count; level++)
            foreach (var c in byHash)
                if (CaveRules.LevelAt(_data, c.Spawn) == level && Apart(c.X, c.Z))
                {
                    picked.Add((c.X, c.Z, c.Facing));
                    break;
                }
        foreach (var c in byHash)
        {
            if (picked.Count >= _sites.Count) break;
            if (Apart(c.X, c.Z)) picked.Add((c.X, c.Z, c.Facing));
        }
        return picked;
    }

    /// <summary>
    /// 0.31: a mouth at the foot of a real cliff face. From a sample point: the steepest rise within 12 m gives the
    /// cliff; the spot moves towards it until the rock starts (the mouth stands right at the face). Then: rock rises
    /// behind the mouth and beside it (a face, not a lone knoll), the pad is flat, and the ground in front stays open
    /// for 18 m in a widening fan (no rise, no deep drop, no water) with no hill right ahead.
    /// </summary>
    bool CliffFoot(double x, double z, out double ex, out double ez, out float facing)
    {
        ex = x;
        ez = z;
        facing = 0f;
        float h0 = H(x, z);
        if (h0 < 4f || h0 > 110f) return false;
        // Quick test first (most samples have no cliff near): a rise in one of 8 directions.
        bool any = false;
        for (int k = 0; k < 8 && !any; k++)
            any = H(x + Math.Sin(k * Math.PI / 4) * 12, z + Math.Cos(k * Math.PI / 4) * 12) - h0 >= 3.5f;
        if (!any) return false;
        // Steepest rise around the sample (16 directions, 12 m).
        float best = 0f;
        double bestA = 0;
        for (int k = 0; k < 16; k++)
        {
            double a = k * Math.PI / 8;
            float rise = H(x + Math.Sin(a) * 12, z + Math.Cos(a) * 12) - h0;
            if (rise > best)
            {
                best = rise;
                bestA = a;
            }
        }
        if (best < 5f) return false;
        // Walk towards the cliff until the ground starts to rise.
        double bx = Math.Sin(bestA), bz = Math.Cos(bestA);
        double foot = -1;
        float prev = h0;
        for (double d = 0.5; d <= 12.0; d += 0.5)
        {
            float hh = H(x + bx * d, z + bz * d);
            if (hh - h0 > 0.9f || hh - prev > 0.45f)
            {
                foot = d;
                break;
            }
            prev = hh;
        }
        if (foot < 0) return false;
        double px = Math.Round(x + bx * Math.Max(0, foot - 1.4), 1), pz = Math.Round(z + bz * Math.Max(0, foot - 1.4), 1);
        float h = H(px, pz);
        if (h < 4f || h > 110f) return false;
        // Refine the direction of the face at the mouth (16 directions, 6 m).
        best = 0f;
        for (int k = 0; k < 16; k++)
        {
            double a = k * Math.PI / 8;
            float rise = H(px + Math.Sin(a) * 6, pz + Math.Cos(a) * 6) - h;
            if (rise > best)
            {
                best = rise;
                bestA = a;
            }
        }
        if (best < 3f) return false;
        bx = Math.Sin(bestA);
        bz = Math.Cos(bestA);
        double sx = bz, sz = -bx; // sideways
        float At(double back, double side) => H(px + bx * back + sx * side, pz + bz * back + sz * side) - h;
        // Rock behind and beside the opening: a cliff face.
        if (At(4, 0) < 2.5f || At(8, 0) < 5f || At(5, 2.6) < 2.2f || At(5, -2.6) < 2.2f) return false;
        // A flat pad at the mouth.
        if (Math.Abs(At(0, 1.8)) > 0.9f || Math.Abs(At(0, -1.8)) > 0.9f || Math.Abs(At(-2, 0)) > 0.9f) return false;
        // Open, walkable ground in front: a widening fan, no rise, no deep drop, no water.
        foreach (double d in FrontSteps)
        {
            double w = 1.5 + d * 0.25;
            for (int l = -1; l <= 1; l++)
            {
                float r = At(-d, l * w);
                if (r > 1.2f + d * 0.06f || r < -(1.5f + (float)d * 0.3f) || h + r < 0.8f) return false;
            }
        }
        // No hill or mountain right ahead.
        if (At(-24, 0) > 4f || At(-30, 0) > 5f || At(-24, 8) > 5f || At(-24, -8) > 5f) return false;
        ex = px;
        ez = pz;
        double fx = -bx, fz = -bz; // the mouth faces away from the face
        facing = (float)Math.Atan2(-fx, -fz);
        return true;
    }

    static readonly double[] FrontSteps = { 3, 5, 7, 9, 12, 15, 18 };

    // ---------------------------------------------------------------- terrain at the mouths (0.31)

    /// <summary>
    /// 0.31: the generated height <paramref name="h"/> shaped around the mouths: a flat pad and path in front (to the
    /// mouth's height), a rock face behind and around the opening (the model is set into it). Cheap away from the
    /// mouths (a box test per entrance). Deterministic: every process shapes the same.
    /// </summary>
    public float ShapeHeight(double x, double z, float h)
    {
        var mouths = MouthsNear(x, z);
        for (int i = 0; i < mouths.Length; i++)
        {
            var s = mouths[i];
            double dx = x - s.EntranceX, dz = z - s.EntranceZ;
            if (dx > ShapeRadius || dx < -ShapeRadius || dz > ShapeRadius || dz < -ShapeRadius) continue;
            var (fx, fz) = s.FrontDir;
            double v = dx * fx + dz * fz;  // ahead of the mouth (+) or behind it (−)
            double u = Math.Abs(dx * fz - dz * fx); // sideways
            float h0 = s.EntranceHeight;
            if (v > -0.8 && v < PathLength)
            {
                double half = PathHalfWidth + Math.Max(0, v) * 0.15;
                double w = (1 - Smooth(half, half + 2.2, u)) * (1 - Smooth(PathLength - 3.5, PathLength, v));
                if (w > 0) h = (float)(h + (h0 - h) * w);
            }
            if (v < 0 && v > -7)
            {
                double w = (1 - Smooth(3.1, 5.0, u)) * Smooth(-0.35, -2.2, v) * (1 - Smooth(-5.0, -7.0, v));
                float face = h0 + FaceHeight;
                if (w > 0 && face > h) h = (float)(h + (face - h) * w);
            }
        }
        return h;
    }

    /// <summary>Distance (m) to the nearest open mouth (dunes keep away from it).</summary>
    public double MouthDistance(double x, double z)
    {
        EnsureEntrances();
        double best = double.MaxValue;
        foreach (var s in _mouths) best = Math.Min(best, (x - s.EntranceX) * (x - s.EntranceX) + (z - s.EntranceZ) * (z - s.EntranceZ));
        return Math.Sqrt(best);
    }

    /// <summary>0.31: true where nothing may grow or lie (the pad, the path and the rock face of a mouth).</summary>
    public bool ClearAt(double x, double z)
    {
        var mouths = MouthsNear(x, z);
        for (int i = 0; i < mouths.Length; i++)
        {
            var s = mouths[i];
            double dx = x - s.EntranceX, dz = z - s.EntranceZ;
            if (dx > ShapeRadius || dx < -ShapeRadius || dz > ShapeRadius || dz < -ShapeRadius) continue;
            var (fx, fz) = s.FrontDir;
            double v = dx * fx + dz * fz, u = Math.Abs(dx * fz - dz * fx);
            if (dx * dx + dz * dz < 6.5 * 6.5) return true;
            if (v > -1 && v < PathLength + 2 && u < PathHalfWidth + 2 + Math.Max(0, v) * 0.15) return true;
        }
        return false;
    }

    /// <summary>0.42: trees keep this far (m, plus twice their crown radius) from a mouth, BehindExtra more on the face behind it.</summary>
    public const double TreeClear = 10, BehindExtra = 5;

    /// <summary>
    /// 0.42 (playtest: "the map shows the cave, in the world only jungle giants"): true if a tree with a crown of
    /// <paramref name="crown"/> m at (x, z) would hide a mouth. Before, only the pad and path were kept free (ClearAt), so
    /// trees stood on top of the rock face right above the opening and their crowns covered it.
    /// </summary>
    public bool TreeHidesMouth(double x, double z, double crown)
    {
        EnsureEntrances();
        var mouths = _mouths;
        double reach = TreeClear + 2 * crown + BehindExtra;
        for (int i = 0; i < mouths.Length; i++)
        {
            var s = mouths[i];
            double dx = x - s.EntranceX, dz = z - s.EntranceZ;
            if (dx > reach || dx < -reach || dz > reach || dz < -reach) continue;
            var (fx, fz) = s.FrontDir;
            double r = TreeClear + 2 * crown + (dx * fx + dz * fz < 0 ? BehindExtra : 0);
            if (dx * dx + dz * dz < r * r) return true;
        }
        return false;
    }

    /// <summary>0.31: true if a footprint (cells x0..x1, z0..z1, exclusive ends) covers a mouth's pad or path (no building there).</summary>
    public bool BlocksMouth(int x0, int z0, int x1, int z1)
    {
        for (int z = z0; z < z1; z++)
        for (int x = x0; x < x1; x++)
            if (ClearAt(x + 0.5, z + 0.5)) return true;
        return false;
    }

    /// <summary>Smooth step from 0 at <paramref name="a"/> to 1 at <paramref name="b"/> (a &gt; b allowed).</summary>
    static double Smooth(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0.0, 1.0);
        return t * t * (3 - 2 * t);
    }

    static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
