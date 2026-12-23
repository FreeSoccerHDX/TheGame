using System;
using System.Collections.Generic;
using System.Threading;
using Gnomeworks.World;

namespace Gnomeworks.Game;

/// <summary>
/// Which biome lies where. The world is divided into regions of about <see cref="Region"/> metres around jittered sites
/// (a wavy, noisy Voronoi pattern); each site takes its biome from temperature and moisture, which run in wide belts from
/// the start (cold north, hot south, dry and wet sides) plus noise. So every world has every climate within a few
/// kilometres of the start, neighbours make sense (see <see cref="Separate"/>) and the start lies in grassland beside a forest.
/// Deterministic, thread-safe; the site table is built on first use.
/// </summary>
public sealed class BiomeMap
{
    /// <summary>Mean size of one region (m); neighbouring regions of the same biome merge.</summary>
    public const double Region = 640;
    /// <summary>Half width (m) of the transition between two biomes.</summary>
    public const double Edge = 24;
    const double Jitter = 0.34;
    /// <summary>Largest shift of the borders (m); must stay below one region (fast path of <see cref="Weights"/>).</summary>
    const double WarpWide = 330, WarpMiddle = 70, WarpFine = 11;
    /// <summary>Temperature and moisture at the start.</summary>
    const double StartWarmth = 0.46, StartMoisture = 0.46;
    /// <summary>Around the start the climate stays mild (m).</summary>
    const double MildInner = 700, MildOuter = 1500;

    readonly int _seed;
    readonly double _minX, _minZ;
    readonly int _nx, _nz;
    readonly Func<(double X, double Z)> _start;
    readonly Func<double, double, bool> _land;
    readonly double _warmth, _moisture, _wave;
    readonly Perlin2D _temp, _moist, _warpX, _warpZ, _fineX, _fineZ, _trail;
    readonly Lazy<Table> _table;

    sealed class Table
    {
        public double[] X, Z;
        public Biome[] Biome;
        /// <summary>Biome of the cell if all regions that can reach into it agree, else 255.</summary>
        public byte[] Uniform;
        /// <summary>Bit set of the biomes that can reach into the cell.</summary>
        public byte[] Mask;
        public double StartX, StartZ, AxisX, AxisZ, Side;
    }

    /// <param name="start">The world's start; asked once, on first use.</param>
    /// <param name="warmth">Shift of the temperature of the whole world (0 = mixed, +0.2 = hot, -0.2 = cold).</param>
    /// <param name="moisture">The same for the moisture.</param>
    /// <param name="land">True where trees can stand (the forest beside the start must not lie in the sea); must not ask the biomes.</param>
    public BiomeMap(int seed, double minX, double maxX, double minZ, double maxZ, Func<(double X, double Z)> start, double warmth = 0, double moisture = 0,
        Func<double, double, bool> land = null)
    {
        _seed = seed;
        _minX = minX;
        _minZ = minZ;
        _nx = (int)Math.Ceiling((maxX - minX) / Region);
        _nz = (int)Math.Ceiling((maxZ - minZ) / Region);
        _start = start;
        _land = land;
        _warmth = warmth;
        _moisture = moisture;
        // One full cycle cold–mild–hot–mild: the extremes lie a quarter of it from the start.
        _wave = Math.Clamp(Math.Min(maxX - minX, maxZ - minZ) * 0.72, 3600, 10500);
        var rng = new SplitMix64(unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL + 0xB10E5UL));
        _temp = new Perlin2D(rng.Next());
        _moist = new Perlin2D(rng.Next());
        _warpX = new Perlin2D(rng.Next());
        _warpZ = new Perlin2D(rng.Next());
        _fineX = new Perlin2D(rng.Next());
        _fineZ = new Perlin2D(rng.Next());
        _trail = new Perlin2D(rng.Next());
        _table = new Lazy<Table>(Build, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    // ---------------------------------------------------------------- climate

    /// <summary>Temperature and moisture (about 0..1) without the height. They choose the biomes and mix the trees of a forest.</summary>
    public void Climate(double x, double z, out double temperature, out double moisture) => Climate(_table.Value, x, z, out temperature, out moisture);

    void Climate(Table a, double x, double z, out double temperature, out double moisture)
    {
        double dx = x - a.StartX, dz = z - a.StartZ;
        double south = dx * a.AxisX + dz * a.AxisZ, east = (dx * a.AxisZ - dz * a.AxisX) * a.Side;
        double t = 0.5 * Math.Sin(south / _wave * Math.Tau) + _temp.Fbm(x * 0.00034, z * 0.00034, 2) * 0.30 + _warmth;
        double m = 0.5 * Math.Sin(east / (_wave * 1.1) * Math.Tau) + _moist.Fbm(x * 0.00034, z * 0.00034, 2) * 0.36 + _moisture;
        double d = Math.Sqrt(dx * dx + dz * dz);
        double free = 0.25 + 0.75 * WorldGenerator.SmoothStep(MildInner, MildOuter, d);
        temperature = StartWarmth + t * free;
        moisture = StartMoisture + m * free;
    }

    static Biome Classify(double t, double m)
    {
        if (t < 0.14) return Biome.Snow;
        if (t < 0.27) return m < 0.30 ? Biome.Grassland : Biome.Forest; // the conifer belt before the snow
        if (t > 0.66) return m < 0.40 ? Biome.Desert : m > 0.58 ? Biome.Jungle : Biome.Savanna;
        if (t > 0.58 && m < 0.50) return Biome.Savanna;
        return m < 0.54 ? Biome.Grassland : Biome.Forest;
    }

    // ---------------------------------------------------------------- sites

    const int Pad = 3;
    int Side => _nx + 2 * Pad;

    int Cell(double x, double z)
    {
        int i = Math.Clamp((int)Math.Floor((x - _minX) / Region), -Pad + 1, _nx + Pad - 2) + Pad;
        int j = Math.Clamp((int)Math.Floor((z - _minZ) / Region), -Pad + 1, _nz + Pad - 2) + Pad;
        return j * Side + i;
    }

    Table Build()
    {
        var (sx, sz) = _start?.Invoke() ?? (0, 0);
        ulong h = SplitMix64.Hash(_seed, 5, 6, 7001);
        double turn = (SplitMix64.Unit(h, 0) - 0.5) * 1.0; // the belts run up to 30° aslant
        int w = Side, d = _nz + 2 * Pad;
        var a = new Table
        {
            StartX = sx, StartZ = sz, AxisX = Math.Sin(turn), AxisZ = Math.Cos(turn), Side = (h >> 40 & 1) == 0 ? 1 : -1,
            X = new double[w * d], Z = new double[w * d], Biome = new Biome[w * d], Uniform = new byte[w * d], Mask = new byte[w * d],
        };
        for (int j = 0; j < d; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i;
                ulong r = SplitMix64.Hash(_seed, i, j, 7002);
                a.X[c] = _minX + (i - Pad + 0.5 + (SplitMix64.Unit(r, 0) * 2 - 1) * Jitter) * Region;
                a.Z[c] = _minZ + (j - Pad + 0.5 + (SplitMix64.Unit(r, 1) * 2 - 1) * Jitter) * Region;
                Climate(a, a.X[c], a.Z[c], out double t, out double m);
                a.Biome[c] = Classify(t, m);
            }
        SettleStart(a, w, d);
        Separate(a, w, d);
        for (int j = 0; j < d; j++)
            for (int i = 0; i < w; i++)
            {
                int mask = 0;
                for (int q = Math.Max(j - 2, 0); q <= Math.Min(j + 2, d - 1); q++)
                    for (int p = Math.Max(i - 2, 0); p <= Math.Min(i + 2, w - 1); p++) mask |= 1 << (int)a.Biome[q * w + p];
                a.Mask[j * w + i] = (byte)mask;
                a.Uniform[j * w + i] = (mask & (mask - 1)) == 0 ? (byte)a.Biome[j * w + i] : (byte)255;
            }
        return a;
    }

    /// <summary>The start's own region is grassland, one region beside it forest, and no harsh biome within about a kilometre.</summary>
    void SettleStart(Table a, int w, int d)
    {
        var (wx, wz) = Warp(a.StartX, a.StartZ);
        int home = Nearest(a, wx, wz, Cell(wx, wz));
        for (int c = 0; c < a.Biome.Length; c++)
        {
            double dx = a.X[c] - wx, dz = a.Z[c] - wz;
            if (Math.Sqrt(dx * dx + dz * dz) > MildInner + Region + 300) continue;
            if (a.Biome[c] is not (Biome.Grassland or Biome.Forest)) a.Biome[c] = dx + dz > 0 ? Biome.Grassland : Biome.Forest;
        }
        // The forest: the region with a good piece of land nearest to the start, but not on top of the first houses.
        var ground = new Dictionary<int, (int Spots, double Near)>();
        for (double r = 30; r <= 600; r += 30)
            for (int k = 0; k < 36; k++)
            {
                double x = a.StartX + Math.Cos(k * Math.Tau / 36) * r, z = a.StartZ + Math.Sin(k * Math.Tau / 36) * r;
                if (_land != null && !_land(x, z)) continue;
                var (vx, vz) = Warp(x, z);
                int c = Nearest(a, vx, vz, Cell(vx, vz));
                if (c == home) continue;
                ground[c] = ground.TryGetValue(c, out var g) ? (g.Spots + 1, g.Near) : (1, r);
            }
        int forest = -1;
        double best = double.MaxValue;
        foreach (var (c, g) in ground)
        {
            double rank = (g.Near < 90 ? 600 : g.Near) + Math.Max(0, 24 - g.Spots) * 30;
            if (rank < best || rank == best && c < forest) (best, forest) = (rank, c);
        }
        a.Biome[home] = Biome.Grassland;
        if (forest >= 0) a.Biome[forest] = Biome.Forest;
    }

    /// <summary>
    /// Regions that do not belong side by side get a fitting one between them: a desert is surrounded by savanna (never
    /// beside grassland, woods, or jungle), the snow land touches only forest and grassland.
    /// </summary>
    static void Separate(Table a, int w, int d)
    {
        bool Beside(int i, int j, int set)
        {
            for (int q = Math.Max(j - 1, 0); q <= Math.Min(j + 1, d - 1); q++)
                for (int p = Math.Max(i - 1, 0); p <= Math.Min(i + 1, w - 1); p++)
                    if ((set & 1 << (int)a.Biome[q * w + p]) != 0) return true;
            return false;
        }
        void Replace(Func<Biome, int, bool> which, int beside, Biome with)
        {
            for (int j = 0; j < d; j++)
                for (int i = 0; i < w; i++)
                    if (which(a.Biome[j * w + i], j * w + i) && Beside(i, j, beside)) a.Biome[j * w + i] = with;
        }
        const int desert = 1 << (int)Biome.Desert, jungle = 1 << (int)Biome.Jungle;
        const int mild = 1 << (int)Biome.Grassland | 1 << (int)Biome.Forest | 1 << (int)Biome.Snow;
        Replace((b, _) => b == Biome.Desert, jungle, Biome.Savanna);
        Replace((b, c) => b is Biome.Grassland or Biome.Forest && !NearStart(a, c), desert, Biome.Savanna);
        Replace((b, _) => b == Biome.Desert, mild, Biome.Savanna);
        Replace((b, _) => b == Biome.Snow, jungle | 1 << (int)Biome.Savanna, Biome.Forest); // after the new savannas
    }

    static bool NearStart(Table a, int c)
    {
        double dx = a.X[c] - a.StartX, dz = a.Z[c] - a.StartZ;
        return dx * dx + dz * dz < (MildInner + Region) * (MildInner + Region);
    }

    // ---------------------------------------------------------------- queries

    (double X, double Z) Warp(double x, double z) =>
        (x + _warpX.Noise(x * 0.0017, z * 0.0017) * WarpWide + _fineX.Noise(x * 0.006 + 9.4, z * 0.006) * WarpMiddle + _fineX.Noise(x * 0.024, z * 0.024) * WarpFine,
         z + _warpZ.Noise(x * 0.0017, z * 0.0017) * WarpWide + _fineZ.Noise(x * 0.006 + 9.4, z * 0.006) * WarpMiddle + _fineZ.Noise(x * 0.024, z * 0.024) * WarpFine);

    int Nearest(Table a, double x, double z, int cell)
    {
        int best = cell;
        double bd = double.MaxValue;
        for (int q = -1; q <= 1; q++)
            for (int p = -1; p <= 1; p++)
            {
                int c = cell + q * Side + p;
                double dx = a.X[c] - x, dz = a.Z[c] - z, dist = dx * dx + dz * dz;
                if (dist < bd) (bd, best) = (dist, c);
            }
        return best;
    }

    /// <summary>The biome at a point.</summary>
    public Biome At(double x, double z)
    {
        var a = _table.Value;
        byte u = a.Uniform[Cell(x, z)];
        if (u != 255) return (Biome)u;
        (x, z) = Warp(x, z);
        return a.Biome[Nearest(a, x, z, Cell(x, z))];
    }

    /// <summary>
    /// Shares of the biomes at a point (sum 1; <paramref name="w"/> has <see cref="BiomeRules.Count"/> entries): one biome
    /// everywhere but within <see cref="Edge"/> metres of a border. Returns the biome of <see cref="At"/>.
    /// </summary>
    public Biome Weights(double x, double z, Span<float> w)
    {
        w.Clear();
        var a = _table.Value;
        byte u = a.Uniform[Cell(x, z)];
        if (u != 255)
        {
            w[u] = 1f;
            return (Biome)u;
        }
        (x, z) = Warp(x, z);
        int cell = Cell(x, z);
        Span<double> dist = stackalloc double[9];
        int near = 0;
        for (int k = 0; k < 9; k++)
        {
            int c = cell + (k / 3 - 1) * Side + k % 3 - 1;
            double dx = a.X[c] - x, dz = a.Z[c] - z;
            dist[k] = dx * dx + dz * dz;
            if (dist[k] < dist[near]) near = k;
        }
        float sum = 0f;
        for (int k = 0; k < 9; k++)
        {
            double border = (dist[k] - dist[near]) / (2 * Region); // about the distance (m) to the border with that region
            if (border >= Edge) continue;
            float s = 1f - (float)WorldGenerator.SmoothStep(0, Edge, border);
            w[(int)a.Biome[cell + (k / 3 - 1) * Side + k % 3 - 1]] += s;
            sum += s;
        }
        for (int i = 0; i < w.Length; i++) w[i] /= sum;
        return a.Biome[cell + (near / 3 - 1) * Side + near % 3 - 1];
    }

    /// <summary>0.49: about how far (m) a point lies outside the regions of a biome: 0 inside, infinite far away.</summary>
    public double Outside(Biome b, double x, double z)
    {
        var a = _table.Value;
        byte u = a.Uniform[Cell(x, z)];
        if (u != 255) return u == (byte)b ? 0 : double.PositiveInfinity;
        (x, z) = Warp(x, z);
        int cell = Cell(x, z);
        double near = double.MaxValue, own = double.PositiveInfinity;
        for (int k = 0; k < 9; k++)
        {
            int c = cell + (k / 3 - 1) * Side + k % 3 - 1;
            double dx = a.X[c] - x, dz = a.Z[c] - z, d = dx * dx + dz * dz;
            if (d < near) near = d;
            if (a.Biome[c] == b && d < own) own = d;
        }
        return (own - near) / (2 * Region);
    }

    /// <summary>Bit set of the biomes that can occur near a point (a table look-up).</summary>
    public int MaskNear(double x, double z) => _table.Value.Mask[Cell(x, z)];
    public bool MayBe(Biome b, double x, double z) => (MaskNear(x, z) & 1 << (int)b) != 0;

    // ---------------------------------------------------------------- trails

    /// <summary>
    /// Distance (m) from a point to the trail network with meshes of <paramref name="mesh"/> metres: winding trails between
    /// jittered crossings, each joined to its four neighbours, so the whole network is connected; every fourth crossing is
    /// a clearing. No plant stands on it (<see cref="Vegetation"/>): dense woods always stay passable.
    /// </summary>
    public double TrailDistance(double x, double z, double mesh)
    {
        double wx = x + _trail.Noise(x * 0.03, z * 0.03) * 5.0, wz = z + _trail.Noise(x * 0.03 + 57.3, z * 0.03 - 21.7) * 5.0;
        int ci = (int)Math.Floor(wx / mesh), cj = (int)Math.Floor(wz / mesh);
        Span<double> nx = stackalloc double[9], nz = stackalloc double[9];
        double best = double.MaxValue;
        for (int k = 0; k < 9; k++)
        {
            int i = ci + k % 3 - 1, j = cj + k / 3 - 1;
            ulong r = SplitMix64.Hash(_seed, i, j, 7100 + (long)mesh);
            nx[k] = (i + 0.5 + (SplitMix64.Unit(r, 0) - 0.5) * 0.62) * mesh - wx;
            nz[k] = (j + 0.5 + (SplitMix64.Unit(r, 1) - 0.5) * 0.62) * mesh - wz;
            if (SplitMix64.Unit(r, 2) < 0.25) best = Math.Min(best, Math.Sqrt(nx[k] * nx[k] + nz[k] * nz[k]) - (3.5 + 3.5 * SplitMix64.Unit(r, 3)));
        }
        for (int k = 0; k < 9; k++)
        {
            if (k % 3 < 2) best = Math.Min(best, ToSegment(nx[k], nz[k], nx[k + 1], nz[k + 1]));
            if (k < 6) best = Math.Min(best, ToSegment(nx[k], nz[k], nx[k + 3], nz[k + 3]));
        }
        return Math.Max(best, 0);
    }

    static double ToSegment(double ax, double az, double bx, double bz)
    {
        double dx = bx - ax, dz = bz - az;
        double t = Math.Clamp(-(ax * dx + az * dz) / (dx * dx + dz * dz), 0, 1);
        double px = ax + dx * t, pz = az + dz * t;
        return Math.Sqrt(px * px + pz * pz);
    }
}
