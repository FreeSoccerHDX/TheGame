using System;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.40 map types (src/Game/MapTypes.cs): the land fields of "Mittelmeer" and "Inselwelt" and the choice of their start.
// A map type only replaces the land field (Landness: below 0 is sea); hills, mountains, levels, cliffs, climate and
// materials follow from it as on the continent, which does not run through any of this code.
//
// The world edge is the same for every type: a ring of ocean (K48). Behind it the world ends and in its corners lie the
// cave instances (CaveWorld), so no other rule about the edge had to change. "Mittelmeer" has a narrower ring (6 % of the
// world instead of 16 %) with widely rounded corners: the land goes nearly up to the edge, while the corners stay deep sea
// and at least as far from the next shore as on the continent.
public sealed partial class WorldGenerator
{
    /// <summary>0.40: the world's map type.</summary>
    public MapType Map { get; }

    /// <summary>Width of the ocean ring (m) and radius of its rounded corners for the 0.40 map types.</summary>
    double _ring, _corner;
    /// <summary>"Mittelmeer": half axes of the inner sea (m).</summary>
    double _seaX, _seaZ;
    /// <summary>"Inselwelt": radius of the start island (m).</summary>
    double _homeRadius;

    /// <summary>The start of a 0.40 map type, searched on first use (several threads may ask); null on the continent.</summary>
    Lazy<(double X, double Z)> _mapSpawn;

    void InitMap()
    {
        _mapSpawn = new Lazy<(double X, double Z)>(MapSpawn);
        double min = Math.Min(Width, Depth);
        if (Map == MapType.InlandSea)
        {
            _ring = Math.Clamp(min * 0.06, 260.0, 2400.0);
            _corner = Math.Clamp(min * 0.30, 600.0, 14000.0);
            // Long like the real one: east–west or north–south by seed.
            bool wide = (SplitMix64.Hash(Seed, 1, 2, 4001) & 1) == 0;
            _seaX = Width * 0.5 * (wide ? 0.60 : 0.50);
            _seaZ = Depth * 0.5 * (wide ? 0.50 : 0.60);
        }
        else
        {
            _ring = Math.Clamp(min * 0.08, 300.0, 2500.0);
            _corner = Math.Clamp(min * 0.25, 600.0, 9000.0);
            _homeRadius = Math.Clamp(min * 0.16, 420.0, 1000.0);
        }
    }

    /// <summary>Fractal noise at a moved (warped) position with its gradient in world metres.</summary>
    static D FbmAt(Perlin2D n, D wx, D wz, double freq, int octaves, double ox = 0, double oz = 0)
    {
        double v = n.FbmD(wx.V * freq + ox, wz.V * freq + oz, octaves, out double u, out double w);
        return new D(v, freq * (u * wx.X + w * wz.X), freq * (u * wx.Z + w * wz.Z));
    }

    /// <summary>Smooth maximum (the shapes flow into each other within <paramref name="k"/>).</summary>
    static D Max(D a, D b, double k)
    {
        double h = Math.Clamp(0.5 + 0.5 * (a.V - b.V) / k, 0.0, 1.0);
        return new D(b.V + (a.V - b.V) * h + k * h * (1 - h), b.X + (a.X - b.X) * h, b.Z + (a.Z - b.Z) * h);
    }

    /// <summary>0.40: land field of the map types other than the continent, with its gradient.</summary>
    D MapLandD(double x, double z)
    {
        // Distance to the world edge with rounded corners and a wavy line (as on the continent).
        var ex = D.Max0(_corner - D.Min(new D(x - MinX, 1, 0), new D(MaxX - x, -1, 0)));
        var ez = D.Max0(_corner - D.Min(new D(z - MinZ, 0, 1), new D(MaxZ - z, 0, -1)));
        var edge = (_corner - D.Sqrt(ex * ex + ez * ez)) + Fbm(_coast, x, z, 0.00045, 4) * (_ring * 0.9);
        if (edge.V <= _ring * 0.35) return new D(-0.85, 0, 0); // open ocean
        var inland = D.Smooth(_ring * 0.35, _ring * 1.35, edge);

        var wx = new D(x, 1, 0) + Fbm(_warpX, x, z, 0.00075, 3) * 330.0;
        var wz = new D(z, 0, 1) + Fbm(_warpZ, x, z, 0.00075, 3) * 330.0;
        var land = Map == MapType.InlandSea ? InlandSea(wx, wz) : Islands(wx, wz);
        return land * inland - (1.0 - inland) * 0.85;
    }

    D InlandSea(D wx, D wz)
    {
        var u = wx * (1.0 / _seaX);
        var v = wz * (1.0 / _seaZ);
        var r = D.Sqrt(u * u + v * v);
        // Gulfs and peninsulas: noise on the scale of the sea, then on the scale of a walk.
        double big = 1.0 / Math.Min(_seaX, _seaZ);
        var shape = FbmAt(_continent, wx, wz, big * 1.25, 3) * 1.15 + FbmAt(_continent, wx, wz, 0.00032, 4, 9.3, -4.1) * 0.6;
        var ring = (r + (-1.0)) * 1.9 + shape;
        ring = ring - D.Max0(ring + (-0.45)) * 0.75; // inland the ground rises only slowly (mountains come from their own mask)
        // Islands: a few large ones and scattered small ones, in groups with open water between them.
        var isles = Max(FbmAt(_coast, wx, wz, 0.00036, 4, 17.9, 5.3) * 2.3 + (-0.34), FbmAt(_coast, wx, wz, 0.00115, 3, -8.7, 23.1) * 1.8 + (-0.50), 0.1);
        isles = isles + FbmAt(_patch, wx, wz, big * 1.9, 2, 2.1, 6.3) * 0.5;
        return Max(ring, isles, 0.16);
    }

    D Islands(D wx, D wz)
    {
        var big = FbmAt(_continent, wx, wz, 0.00030, 4, 3.7, 1.9) * 2.1 + (-0.33);
        var small = FbmAt(_coast, wx, wz, 0.00095, 3, -8.7, 23.1) * 1.8 + (-0.50);
        var isles = Max(big, small, 0.12) + FbmAt(_patch, wx, wz, 0.00009, 2, 2.1, 6.3) * 0.45; // archipelagos and open sea
        // The start island in the middle of the world: always there and always large enough for a village.
        var d = D.Sqrt(wx * wx + wz * wz) * (1.0 / _homeRadius);
        if (d.V >= 2.2) return isles;
        var home = (1.0 - d) * 0.95 + FbmAt(_hills, wx, wz, 0.0011, 3, 5.1, 7.7) * 0.45;
        return Max(isles, home, 0.12);
    }

    /// <summary>0.40: temperature from north to south (0..1) before noise and height: milder than on the continent, less snow.</summary>
    double MapWarmth(double lat) => Map == MapType.InlandSea ? 0.41 + lat * 0.36 : 0.36 + lat * 0.38;

    // ---------------------------------------------------------------- start

    LandReach _homeLand;
    readonly object _homeLandLock = new();

    /// <summary>0.40: true when (x, z) can be reached on foot from the world spawn (map types with much water; the generated ground without flats).</summary>
    bool OnHomeLand(double x, double z)
    {
        var (sx, sz) = FindSpawn();
        lock (_homeLandLock) return (_homeLand ??= new LandReach(TerrainHeight)).Connected(sx, sz, x, z);
    }

    /// <summary>What the surroundings of a possible start offer (<see cref="Look"/>).</summary>
    public readonly record struct StartLook(double Land, double Flat, double Shore, double Cliff, double Trees, bool Clear)
    {
        /// <summary>Everything a village needs is near.</summary>
        public bool Good => Clear && Land >= 0.5 && Flat >= 0.7 && Shore is >= 70 and <= 330 && Cliff is >= 50 and <= 260 && Trees >= 150;

        /// <summary>For choosing the best place when none is <see cref="Good"/>.</summary>
        public double Score => (Clear ? 2 : 0) + Math.Min(Land / 0.5, 1) * 2 + Math.Min(Flat / 0.7, 1) * 2
            + Closeness(Shore, 70, 330) + Closeness(Cliff, 50, 260) + Math.Min(Trees / 150, 1) * 1.5;

        static double Closeness(double d, double lo, double hi) => d < lo ? d / lo * 0.8 : d <= hi ? 1 : Math.Max(0, 1 - (d - hi) / 200);
    }

    const double LookStep = 24;
    const int LookCells = 16; // 33 × 33 samples: 384 m in every direction

    /// <summary>
    /// 0.40: looks around a possible start: share of connected land, share of flat ground within 110 m, distances to
    /// the nearest shore and cliff of the same land, trees within 200 m. About 1100 height samples.
    /// </summary>
    public StartLook Look(double x, double z)
    {
        const int n = 2 * LookCells + 1;
        var h = new float[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                h[j * n + i] = TerrainHeight(x + (i - LookCells) * LookStep, z + (j - LookCells) * LookStep);
        int mid = LookCells * n + LookCells;
        if (h[mid] < 1f) return default;
        // The land around the middle (4-neighbours; everything above wading depth).
        var seen = new bool[n * n];
        var queue = new int[n * n];
        int head = 0, tail = 0, land = 0;
        seen[mid] = true;
        queue[tail++] = mid;
        double shore = double.MaxValue, cliff = double.MaxValue, trees = 0;
        int near = 0, flat = 0;
        Span<float> w = stackalloc float[MaterialCount];
        while (head < tail)
        {
            int c = queue[head++], ci = c % n, cj = c / n;
            land++;
            double d = Math.Sqrt((ci - LookCells) * (ci - LookCells) + (cj - LookCells) * (cj - LookCells)) * LookStep;
            float worst = 0f;
            for (int k = 0; k < 4; k++)
            {
                int ni = ci + (k == 0 ? 1 : k == 1 ? -1 : 0), nj = cj + (k == 2 ? 1 : k == 3 ? -1 : 0);
                if (ni < 0 || nj < 0 || ni >= n || nj >= n) continue;
                int q = nj * n + ni;
                worst = Math.Max(worst, Math.Abs(h[q] - h[c]));
                if (h[q] < -0.5f) shore = Math.Min(shore, d);
                if (Math.Abs(h[q] - h[c]) >= 5.5f && h[c] > 2f && h[q] > 2f) cliff = Math.Min(cliff, d);
                if (seen[q] || h[q] <= LandReach.WadeHeight) continue;
                seen[q] = true;
                queue[tail++] = q;
            }
            if (d <= 110)
            {
                near++;
                if (h[c] > 2f && worst < 1.2f) flat++;
            }
            if (d <= 200 && h[c] > 2f)
            {
                double px = x + (ci - LookCells) * LookStep, pz = z + (cj - LookCells) * LookStep;
                float slope = (float)(1.0 - LookStep / Math.Sqrt(worst * worst + LookStep * LookStep));
                Climate(px, pz, h[c], out float t, out float m);
                Materials(px, pz, h[c], slope, t, m, w);
                trees += TreeDensity(px, pz, w, h[c], slope) * (LookStep * LookStep / 16.0);
            }
        }
        // The spawn flat (36 m) must not swallow a cliff or reach into the water.
        bool clear = true;
        for (int k = 0; k < 16 && clear; k++)
        {
            double a = k * Math.PI / 8, r = k % 2 == 0 ? 30 : 48;
            clear = Math.Abs(TerrainHeight(x + Math.Cos(a) * r, z + Math.Sin(a) * r) - h[mid]) < 2.5f;
        }
        return new StartLook((double)land / (n * n), near == 0 ? 0 : (double)flat / near, shore, cliff, trees, clear);
    }

    /// <summary>
    /// 0.40: the start on a map with much water. "Inselwelt": on the island in the middle of the world. "Mittelmeer": on the
    /// mainland at the coast of the inner sea (the direction comes from the seed). From there a spiral of 64 m steps
    /// looks for a place with flat ground, forest, a cliff for a mine and a shore (<see cref="StartLook.Good"/>); the
    /// best one seen wins when none has everything.
    /// </summary>
    (double X, double Z) MapSpawn()
    {
        double phase = (SplitMix64.Hash(Seed, 3, 4, 4002) & 0xFFFF) / 65535.0 * Math.PI * 2.0;
        (double X, double Z) best = (0, 0);
        double bestScore = -1;
        int looks = 0;
        int places = Map == MapType.InlandSea ? 8 : 1;
        for (int k = 0; k < places; k++)
        {
            var (cx, cz) = (0.0, 0.0);
            if (Map == MapType.InlandSea)
            {
                if (Coast(phase + k * 2.399963) is not { } c) continue;
                (cx, cz) = c;
            }
            int max = looks + (places > 1 ? 24 : 120);
            double reach = Map == MapType.InlandSea ? 900 : _homeRadius * 1.3;
            for (double r = 0; r <= reach && looks < max; r += 64.0)
            {
                int samples = Math.Max(1, (int)(Math.PI * 2.0 * r / 64.0));
                for (int i = 0; i < samples && looks < max; i++)
                {
                    double a = phase + i * Math.PI * 2.0 / samples;
                    double x = Math.Round(cx + Math.Cos(a) * r), z = Math.Round(cz + Math.Sin(a) * r);
                    float h = TerrainHeight(x, z);
                    if (h < 2.6f || h > 32f) continue;
                    if (Math.Abs(TerrainHeight(x + 24, z) - h) > 2f || Math.Abs(TerrainHeight(x - 24, z) - h) > 2f
                        || Math.Abs(TerrainHeight(x, z + 24) - h) > 2f || Math.Abs(TerrainHeight(x, z - 24) - h) > 2f) continue;
                    var look = Look(x, z);
                    looks++;
                    if (look.Good) return (x, z);
                    if (look.Score <= bestScore) continue;
                    (bestScore, best) = (look.Score, (x, z));
                }
            }
        }
        return bestScore >= 0 ? best : FactionWorld.SpawnOf(Seed, _halfMin, _ring, TerrainHeight);
    }

    /// <summary>A place about 200 m inland of the mainland coast of the inner sea in direction <paramref name="angle"/>, or null.</summary>
    (double X, double Z)? Coast(double angle)
    {
        double ux = Math.Cos(angle), uz = Math.Sin(angle);
        // From the outer shore inwards: the first water that stays water for a while is the inner sea.
        double far = Math.Min(Width * 0.5 / Math.Max(Math.Abs(ux), 1e-9), Depth * 0.5 / Math.Max(Math.Abs(uz), 1e-9));
        double step = Math.Max(40.0, far / 160.0), shore = -1;
        int wet = 0, dry = 0;
        for (double d = far; d > 0; d -= step)
        {
            bool land = Landness(ux * d, uz * d) > 0;
            if (land)
            {
                dry++;
                wet = 0;
                continue;
            }
            if (dry * step < 500) // the ocean outside or a small outer island
            {
                dry = 0;
                continue;
            }
            if (wet++ == 0) shore = d;
            if (wet * step >= 280) return (ux * (shore + 200), uz * (shore + 200));
        }
        return null;
    }
}
