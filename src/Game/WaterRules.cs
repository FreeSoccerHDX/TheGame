using System;
using System.Collections.Generic;
using System.Globalization;

namespace Gnomeworks.Game;

// 0.40 water foundation (agent W), Godot-free. Everything that floats or stands at the shore uses these three parts:
// - WaterMap: the water depths of a world on a 4 m lattice, sampled once and kept (the generator's height costs ~2 µs a
//   point), plus closed places (caves, world edge) and buildings in the water (piers, water wheels) as obstacles.
// - WaterRules: shore placement of buildings (harbour, fisher), the size of the open water, the nearest navigable point.
// - WaterRoute (WaterRoute.cs): routes over the water, in slices with a work budget.
// Boats themselves: Boats.cs (kinds, state, motion), GameAuthority.Boats.cs, World/BoatView.cs.

/// <summary>Water depths of a world on a lattice of <see cref="Cell"/> metres (lazily sampled, kept). Not thread-safe.</summary>
public sealed class WaterMap
{
    /// <summary>Lattice spacing in metres.</summary>
    public const int Cell = 4;
    const int TileBits = 6, TileSize = 1 << TileBits, TileMask = TileSize - 1;
    const int MaxTiles = 3000; // 4 KB each
    /// <summary>Depth step of a stored sample (m); deeper than MaxDepth is stored as MaxDepth.</summary>
    const float Quantum = 0.05f;
    public const float MaxDepth = 12.5f;

    readonly Func<double, double, float> _ground;
    readonly Func<double, double, bool> _closed;
    readonly Dictionary<long, byte[]> _tiles = new();
    readonly HashSet<long> _solid = new();
    readonly float _level;
    long _lastKey = long.MinValue;
    byte[] _last;

    /// <summary>Heights sampled so far (the work count of searches).</summary>
    public long Samples { get; private set; }
    /// <summary>Counts changes of the obstacles (running routes compare it).</summary>
    public int ObstacleVersion { get; private set; }
    /// <summary>World bounds boats stay in (null = none).</summary>
    public (double MinX, double MinZ, double MaxX, double MaxZ)? Bounds { get; set; }

    /// <param name="ground">Terrain height (world metres).</param>
    /// <param name="closed">Places no boat may go although the ground is low (cave instances); null = none.</param>
    public WaterMap(Func<double, double, float> ground, Func<double, double, bool> closed = null, float waterLevel = 0f)
    {
        _ground = ground ?? ((_, _) => 1f);
        _closed = closed;
        _level = waterLevel;
    }

    public static int Index(double v) => (int)Math.Round(v / Cell);
    public static double At(int i) => (double)i * Cell;
    static long Key(int a, int b) => ((long)a << 32) | (uint)b;

    /// <summary>Water depth (m, 0 = land or closed) at a lattice point, without the obstacles.</summary>
    public float Depth(int ix, int iz)
    {
        long key = Key(ix >> TileBits, iz >> TileBits);
        byte[] tile = _last;
        if (key != _lastKey || tile == null)
        {
            if (!_tiles.TryGetValue(key, out tile))
            {
                if (_tiles.Count >= MaxTiles) _tiles.Clear();
                _tiles[key] = tile = new byte[TileSize * TileSize];
            }
            _last = tile;
            _lastKey = key;
        }
        int i = (iz & TileMask) * TileSize + (ix & TileMask);
        byte v = tile[i];
        if (v == 0) tile[i] = v = Sample(At(ix), At(iz)); // 0 = not sampled yet, 1 = land
        return (v - 1) * Quantum;
    }

    byte Sample(double x, double z)
    {
        Samples++;
        if (Bounds is { } b && (x < b.MinX || z < b.MinZ || x > b.MaxX || z > b.MaxZ)) return 1;
        if (_closed != null && _closed(x, z)) return 1;
        float d = _level - _ground(x, z);
        if (!(d > 0f)) return 1;
        return (byte)(1 + Math.Clamp((int)(d / Quantum), 0, 254));
    }

    /// <summary>Water depth at a point, interpolated between the four lattice points around it (0 = land).</summary>
    public float DepthAt(double x, double z)
    {
        double fx = x / Cell, fz = z / Cell;
        int ix = (int)Math.Floor(fx), iz = (int)Math.Floor(fz);
        float tx = (float)(fx - ix), tz = (float)(fz - iz);
        return (Depth(ix, iz) * (1 - tx) + Depth(ix + 1, iz) * tx) * (1 - tz) + (Depth(ix, iz + 1) * (1 - tx) + Depth(ix + 1, iz + 1) * tx) * tz;
    }

    /// <summary>A boat with this draught (minimum depth) may be at the lattice point (depth and obstacles).</summary>
    public bool Open(int ix, int iz, float minDepth) => Depth(ix, iz) >= minDepth && (_solid.Count == 0 || !_solid.Contains(Key(ix, iz)));

    /// <summary>A boat with this draught may be at the point (the nearest lattice point decides about obstacles).</summary>
    public bool OpenAt(double x, double z, float minDepth) =>
        DepthAt(x, z) >= minDepth && (_solid.Count == 0 || !_solid.Contains(Key(Index(x), Index(z))));

    /// <summary>A lattice point lies in the keep-out of a building in the water.</summary>
    public bool Solid(int ix, int iz) => _solid.Contains(Key(ix, iz));

    /// <summary>How far (m) boats keep from buildings in the water.</summary>
    public const double ObstacleMargin = 2.9;

    /// <summary>Replaces the buildings standing in the water (piers, water wheels): boats keep <see cref="ObstacleMargin"/> off.</summary>
    public void SetObstacles(IEnumerable<Footprint> footprints)
    {
        _solid.Clear();
        ObstacleVersion++;
        foreach (var f in footprints ?? Array.Empty<Footprint>())
        {
            int x0 = (int)Math.Floor((f.X0 - ObstacleMargin) / Cell), x1 = (int)Math.Ceiling((f.X1 + ObstacleMargin) / Cell);
            int z0 = (int)Math.Floor((f.Z0 - ObstacleMargin) / Cell), z1 = (int)Math.Ceiling((f.Z1 + ObstacleMargin) / Cell);
            for (int iz = z0; iz <= z1; iz++)
            for (int ix = x0; ix <= x1; ix++)
                if (f.DistanceTo(At(ix), At(iz)) < ObstacleMargin) _solid.Add(Key(ix, iz));
        }
    }

    /// <summary>The straight line is navigable (every lattice point next to it every 2 m); <paramref name="work"/> counts the points looked at.</summary>
    public bool LineOpen(double ax, double az, double bx, double bz, float minDepth, ref int work)
    {
        double len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
        int steps = Math.Max(1, (int)Math.Ceiling(len / (Cell * 0.5)));
        for (int i = 0; i <= steps; i++)
        {
            double t = (double)i / steps;
            work++;
            if (!Open(Index(ax + (bx - ax) * t), Index(az + (bz - az) * t), minDepth)) return false;
        }
        return true;
    }
}

/// <summary>What a shore building needs of the water in front of it.</summary>
/// <param name="MinDepth">Depth its boats need (m).</param>
/// <param name="ShoreReach">Farthest the water line may lie in front of the building (m).</param>
/// <param name="DeepReach">Farthest the navigable water may lie in front of the building (m).</param>
/// <param name="Area">Open water that must be reachable by boat from there (m²).</param>
public readonly record struct ShoreNeeds(float MinDepth, double ShoreReach, double DeepReach, double Area)
{
    /// <summary>Harbour: its smallest ship must get out to open water.</summary>
    public static ShoreNeeds Harbour => new(BoatRules.Get(BoatRules.Small).MinDepth, 5, 70, 8000);
    /// <summary>Fisher with rowing boats: a smaller water is enough.</summary>
    public static ShoreNeeds Fisher => new(BoatRules.Get(BoatRules.Fishing).MinDepth, 10, 50, 1500);
}

/// <summary>The shore in front of a building: the water line, and the launch point where its boats float.</summary>
public readonly record struct ShoreSpot(double ShoreX, double ShoreZ, double LaunchX, double LaunchZ);

/// <summary>Placement and search rules at the water (shared by the authority and the build preview).</summary>
public static class WaterRules
{
    /// <summary>Build menu tab.</summary>
    public const string Category = "Wasser";

    public const string TextNoShore = "Muss am Ufer stehen: höchstens {0} m bis zum Wasser";
    public static string TextTurn => KeyText.Resolve("Die Wasserseite zeigt zum Land – mit {key:build_rotate} drehen");
    public const string TextShallow = "Das Wasser davor ist zu flach für Boote – such eine steilere Küste";
    public const string TextTooSmall = "Dieses Gewässer ist zu klein";

    /// <summary>Water depth at a point (0 = land).</summary>
    public static float Depth(Func<double, double, float> ground, double x, double z, float waterLevel = 0f) =>
        ground == null ? 0f : Math.Max(0f, waterLevel - ground(x, z));

    /// <summary>
    /// Why a building with its front (rotation; LevelRules.Front) towards the water cannot stand there, or null with the
    /// shore in front of it. <paramref name="rotationHint"/>: a rotation that would work (-1 = none; the turned footprint
    /// of a non-square building is the caller's business). The ground under the building is checked elsewhere (PlacementProblem).
    /// </summary>
    public static string ShoreProblem(Footprint f, int rotation, WaterMap map, ShoreNeeds needs, out ShoreSpot spot, out int rotationHint)
    {
        rotationHint = -1;
        string why = SideProblem(f, rotation, map, needs, out spot, out int rank);
        if (why == null) return null;
        double near = double.MaxValue;
        for (int turn = 1; turn <= 3; turn++)
        {
            int r = (((rotation % 4) + 4) % 4 + turn) % 4;
            string other = SideProblem(f, r, map, needs, out var there, out int otherRank);
            if (other == null)
            {
                double d = f.DistanceTo(there.LaunchX, there.LaunchZ);
                if (d < near) (near, rotationHint) = (d, r); // the side nearest to navigable water
                continue;
            }
            if (otherRank > rank) (why, rank) = (other, otherRank); // the side that came closest names the reason
        }
        return rotationHint >= 0 ? TextTurn : why;
    }

    /// <summary>One side of a building: rank 0 = no water, 1 = too shallow, 2 = too small, 3 = fine.</summary>
    static string SideProblem(Footprint f, int rotation, WaterMap map, ShoreNeeds needs, out ShoreSpot spot, out int rank)
    {
        spot = default;
        rank = 0;
        string noShore = string.Format(global::Gnomeworks.Game.GermanFormat.Culture, TextNoShore, needs.ShoreReach);
        if (map == null) return noShore;
        var (fx, fz) = LevelRules.Front(rotation);
        double half = fx != 0 ? f.W * 0.5 : f.D * 0.5;
        double ex = f.CenterX + fx * half, ez = f.CenterZ + fz * half;
        // Straight out from the middle of the front edge, then fanned out to both sides.
        double best = double.MaxValue;
        for (int fan = 0; fan < 3; fan++)
        {
            double a = (fan % 2 == 1 ? 1 : -1) * ((fan + 1) / 2) * 0.3;
            double dx = fx * Math.Cos(a) - fz * Math.Sin(a), dz = fx * Math.Sin(a) + fz * Math.Cos(a);
            double shore = -1;
            for (double d = 0.5; d <= needs.DeepReach; d += 1)
            {
                float depth = map.DepthAt(ex + dx * d, ez + dz * d);
                if (shore < 0)
                {
                    if (depth > 0.01f) shore = d;
                    else if (d > needs.ShoreReach) break;
                    else continue;
                }
                else if (depth <= 0f && d > shore + 4) break; // land again (a puddle, a sandbank)
                if (depth < needs.MinDepth + 0.05f) continue;
                if (d >= best) break;
                best = d;
                spot = new ShoreSpot(ex + dx * shore, ez + dz * shore, ex + dx * d, ez + dz * d);
                break;
            }
            if (shore >= 0) rank = 1;
        }
        if (rank == 0) return noShore;
        if (best == double.MaxValue) return TextShallow;
        if (OpenArea(map, spot.LaunchX, spot.LaunchZ, needs.MinDepth, needs.Area) < needs.Area)
        {
            rank = 2;
            return TextTooSmall;
        }
        rank = 3;
        return null;
    }

    /// <summary>
    /// Water (m²) a boat with this draught reaches from a point, counted up to <paramref name="enough"/> (flood over every
    /// second lattice point, 8 m). Buildings in the water do not count as land here.
    /// </summary>
    public static double OpenArea(WaterMap map, double x, double z, float minDepth, double enough)
    {
        const int Step = 2;
        const double CellArea = Step * WaterMap.Cell * (double)(Step * WaterMap.Cell);
        int limit = (int)Math.Ceiling(enough / CellArea);
        if (NearestOpen(map, x, z, minDepth, 2, even: true) is not { } s) return 0;
        var seen = new HashSet<(int, int)> { s };
        var queue = new Queue<(int X, int Z)>();
        queue.Enqueue(s);
        while (queue.Count > 0 && seen.Count < limit)
        {
            var (cx, cz) = queue.Dequeue();
            for (int i = 0; i < 4; i++)
            {
                int dx = i == 0 ? 1 : i == 1 ? -1 : 0, dz = i == 2 ? 1 : i == 3 ? -1 : 0;
                var n = (cx + dx * Step, cz + dz * Step);
                if (seen.Contains(n) || map.Depth(cx + dx, cz + dz) < minDepth || map.Depth(n.Item1, n.Item2) < minDepth) continue;
                seen.Add(n);
                queue.Enqueue(n);
            }
        }
        return seen.Count * CellArea;
    }

    /// <summary>The navigable lattice point nearest to (x, z) within <paramref name="rings"/> lattice rings, or null.</summary>
    public static (int X, int Z)? NearestOpen(WaterMap map, double x, double z, float minDepth, int rings, bool even = false)
    {
        int cx = WaterMap.Index(x), cz = WaterMap.Index(z);
        (int, int)? best = null;
        double bestD = double.MaxValue;
        for (int r = 0; r <= rings; r++)
        {
            if ((r - 1) * (double)WaterMap.Cell > bestD) break; // no nearer one can follow
            for (int iz = cz - r; iz <= cz + r; iz++)
            {
                bool edge = iz == cz - r || iz == cz + r;
                for (int ix = cx - r; ix <= cx + r; ix += edge || r == 0 ? 1 : 2 * r)
                {
                    if (even && ((ix | iz) & 1) != 0) continue;
                    double dx = WaterMap.At(ix) - x, dz = WaterMap.At(iz) - z, d = Math.Sqrt(dx * dx + dz * dz);
                    if (d >= bestD || !map.Open(ix, iz, minDepth)) continue;
                    bestD = d;
                    best = (ix, iz);
                }
            }
        }
        return best;
    }

    /// <summary>
    /// The nearest dry, walkable spot to a point on the water (passengers of a sinking ship), searched in rings of
    /// <paramref name="step"/> metres up to <paramref name="maxRadius"/>, or null.
    /// </summary>
    public static (double X, double Z)? NearestLand(Func<double, double, float> ground, double x, double z, double maxRadius,
        Func<double, double, bool> allowed = null, float waterLevel = 0f)
    {
        if (ground == null) return null;
        double step = 4;
        for (double r = 0; r <= maxRadius; r += step)
        {
            step = Math.Max(4, r * 0.06);
            int n = r <= 0 ? 1 : Math.Clamp((int)(Math.Tau * r / Math.Max(6, r * 0.05)), 8, 128);
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.Tau / n, px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                float h = ground(px, pz);
                if (h < waterLevel + 0.25f || h > waterLevel + 60f) continue;
                // Level enough to stand and walk on.
                float gx = ground(px + 1, pz) - ground(px - 1, pz), gz = ground(px, pz + 1) - ground(px, pz - 1);
                if (gx * gx + gz * gz > 1.2f * 1.2f) continue;
                if (allowed != null && !allowed(px, pz)) continue;
                return (px, pz);
            }
        }
        return null;
    }
}
