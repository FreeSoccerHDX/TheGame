using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// The map types (src/Game/MapTypes.cs): their land fields (Landness: below 0 is sea) and the choice of their start.
// Hills, mountains, levels, cliffs, climate and materials follow from the land field in the same way for every type;
// "Flussland" adds rivers (WorldGeneratorRivers.cs), "Gebirgstäler" its own mountains (WorldGeneratorRidges.cs).
//
// The world edge is the same for every type: a ring of ocean. Behind it the world ends and in its corners lie the cave
// instances (CaveWorld). The continent has a wide, irregular ring, the others a narrower one with widely rounded
// corners, so the land goes nearly up to the edge while the corners stay deep sea.
public sealed partial class WorldGenerator
{
    /// <summary>The world's map type.</summary>
    public MapType Map { get; }
    /// <summary>The continents are joined by land bridges (only types with MapTypes.HasLandBridges).</summary>
    public bool LandBridges { get; }

    /// <summary>Width of the ocean ring (m) and radius of its rounded corners.</summary>
    double _ring, _corner;
    /// <summary>"Mittelmeer": half axes of the inner sea (m).</summary>
    double _seaX, _seaZ;
    /// <summary>Island types: radius of the start island (m); "Große Inseln": distance between islands (m).</summary>
    double _homeRadius, _islandStep;
    /// <summary>Continents: half width (m) of the sea between them, and whether the seas run diagonally (four) or from west to east (two).</summary>
    double _strait;
    bool _turned;
    /// <summary>Height (m) of the rolling hills.</summary>
    double _hillAmp = HillAmp;
    /// <summary>Land bridges: A = half width; null = none.</summary>
    LineField _bridges;

    /// <summary>The start, searched on first use (several threads may ask).</summary>
    Lazy<(double X, double Z)> _mapSpawn;

    void InitMap()
    {
        _mapSpawn = new Lazy<(double X, double Z)>(MapSpawn);
        double min = Math.Min(Width, Depth);
        _ring = Math.Clamp(min * 0.08, 300.0, 2500.0);
        _corner = Math.Clamp(min * 0.25, 600.0, 9000.0);
        switch (Map)
        {
            case MapType.Continent:
                _ring = _edgeWidth;
                break;
            case MapType.InlandSea:
                _ring = Math.Clamp(min * 0.06, 260.0, 2400.0);
                _corner = Math.Clamp(min * 0.30, 600.0, 14000.0);
                // Long like the real one: east–west or north–south by seed.
                bool wide = (SplitMix64.Hash(Seed, 1, 2, 4001) & 1) == 0;
                _seaX = Width * 0.5 * (wide ? 0.60 : 0.48);
                _seaZ = Depth * 0.5 * (wide ? 0.48 : 0.60);
                break;
            case MapType.BigIslands:
                _islandStep = Math.Clamp(min * 0.27, 1650.0, 2700.0) + Math.Clamp((min - 10000.0) * 0.05, 0.0, 900.0);
                _homeRadius = _islandStep * 0.38;
                break;
            case MapType.SmallIslands:
                _homeRadius = Math.Clamp(min * 0.16, 520.0, 700.0);
                break;
            case MapType.Rivers:
                _hillAmp = 7.0;
                BuildRivers(PlanRivers());
                break;
            case MapType.MountainValleys:
                _hillAmp = 5.0;
                BuildValleys();
                break;
            case MapType.TwoContinents:
            case MapType.FourContinents:
                _turned = (SplitMix64.Hash(Seed, 1, 2, 4003) & 1) == 0;
                _strait = Map == MapType.TwoContinents ? (_turned ? Depth : Width) * 0.10 : min * 0.085;
                if (LandBridges) BuildBridges();
                break;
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

    static D Abs(D a) => a.V < 0 ? a * -1.0 : a;

    /// <summary>Land field of the map types other than the continent, with its gradient.</summary>
    D MapLandD(double x, double z)
    {
        // Distance to the world edge with rounded corners and a wavy line (as on the continent).
        var ex = D.Max0(_corner - D.Min(new D(x - MinX, 1, 0), new D(MaxX - x, -1, 0)));
        var ez = D.Max0(_corner - D.Min(new D(z - MinZ, 0, 1), new D(MaxZ - z, 0, -1)));
        var edge = (_corner - D.Sqrt(ex * ex + ez * ez)) + Fbm(_coast, x, z, 0.00045, 4) * (_ring * 0.9);
        if (edge.V <= _ring * 0.35) return new D(-0.85, 0, 0); // open ocean
        var inland = D.Smooth(_ring * 0.35, _ring * 1.35, edge);

        // The ridges bring their own bends (Bent): the ground below them is a calm field.
        if (Map == MapType.MountainValleys) return (Fbm(_continent, x, z, 0.00028, 3) * 0.22 + 0.20) * inland - (1.0 - inland) * 0.85;
        var wx = new D(x, 1, 0) + Fbm(_warpX, x, z, 0.00075, 3) * 330.0;
        var wz = new D(z, 0, 1) + Fbm(_warpZ, x, z, 0.00075, 3) * 330.0;
        var land = Map switch
        {
            // Nowhere does the sea break through to the ocean: a strip of land along the coast always stays.
            MapType.InlandSea => Max(InlandSea(wx, wz), 0.24 - D.Smooth(_ring * 1.9, _ring * 3.2, edge) * 3.0, 0.1),
            MapType.BigIslands => BigIslands(wx, wz),
            MapType.SmallIslands => SmallIslands(wx, wz),
            MapType.Rivers => Banks(FbmAt(_continent, wx, wz, 0.00028, 4) * 0.55 + 0.22),
            _ => Continents(wx, wz),
        };
        land = land * inland - (1.0 - inland) * 0.85;
        return _bridges == null ? land : Max(land, BridgeLand(x, z), 0.05);
    }

    /// <summary>Raises land quickly above the beach, so lakes have shores and not wide plains of sand.</summary>
    static D Banks(D land) => land + D.Smooth(-0.01, 0.05, land) * 0.07;

    /// <summary>
    /// One open sea: its shore lies at a distance from the middle that only depends on the direction, so no island can
    /// lie in it; gulfs and peninsulas come from bending the whole picture.
    /// </summary>
    D InlandSea(D wx, D wz)
    {
        double size = Math.Min(_seaX, _seaZ);
        var bx = wx + FbmAt(_warpX, wx, wz, 0.55 / size, 2, 4.7, 8.1) * (size * 0.42) + FbmAt(_warpX, wx, wz, 0.00042, 3, 14.7, 3.1) * 620.0;
        var bz = wz + FbmAt(_warpZ, wx, wz, 0.55 / size, 2, 4.7, 8.1) * (size * 0.42) + FbmAt(_warpZ, wx, wz, 0.00042, 3, 14.7, 3.1) * 620.0;
        var u = bx * (1.0 / _seaX);
        var v = bz * (1.0 / _seaZ);
        var r = D.Sqrt(u * u + v * v + 1e-6);
        var inv = D.Pow(r, -1.0);
        var shore = FbmAt(_continent, u * inv, v * inv, 1.3, 3) * 0.42 * D.Smooth(0.0, 0.35, r) + 0.97;
        var ring = (r - shore) * 1.9;
        ring = ring - D.Max0(ring + (-0.30)) * 0.85; // inland the ground rises only slowly (mountains are a field of their own)
        // Some lakes and hills on the land, nothing in the sea.
        return ring + FbmAt(_continent, wx, wz, 0.00032, 4, 9.3, -4.1) * 0.5 * D.Smooth(0.05, 0.35, ring);
    }

    /// <summary>One big island in (nearly) every cell of a wide grid, the first one in the middle of the world.</summary>
    D BigIslands(D wx, D wz)
    {
        int ci = (int)Math.Round(wx.V / _islandStep), cj = (int)Math.Round(wz.V / _islandStep);
        D best = new(-0.8, 0, 0), next = best;
        for (int j = cj - 1; j <= cj + 1; j++)
            for (int i = ci - 1; i <= ci + 1; i++)
            {
                ulong h = SplitMix64.Hash(Seed, i, j, 4004);
                bool home = i == 0 && j == 0;
                double r = _homeRadius * (home ? 1.05 : 0.66 + 0.46 * SplitMix64.Unit(h, 2));
                double cx = home ? 0 : (i + (j % 2 == 0 ? 0.0 : 0.42) + (SplitMix64.Unit(h, 0) - 0.5) * 0.46) * _islandStep, cz = home ? 0 : (j + (SplitMix64.Unit(h, 1) - 0.5) * 0.46) * _islandStep;
                if (!home && (Math.Abs(cx) > Width * 0.5 - _ring - r * 0.8 || Math.Abs(cz) > Depth * 0.5 - _ring - r * 0.8)) continue; // not cut by the edge
                // Longer than wide, in any direction.
                double a = SplitMix64.Unit(h, 3) * Math.PI, c = Math.Cos(a), s = Math.Sin(a);
                var dx = wx + (-cx);
                var dz = wz + (-cz);
                var u = (dx * c + dz * s) * (1.0 / (r * 1.2));
                var v = (dz * c - dx * s) * (1.0 / (r * 0.84));
                var isle = (1.0 - D.Sqrt(u * u + v * v + 1e-6)) * 0.95;
                if (isle.V > best.V) (next, best) = (best, isle);
                else if (isle.V > next.V) next = isle;
            }
        best = best - D.Max0(best + (-0.16)) * 0.75; // broad flat ground inland
        best = best + FbmAt(_continent, wx, wz, 0.00085, 4, 3.7, 1.9) * 0.6 * D.Smooth(-0.6, -0.1, best);
        // Half way to the next island there is always sea.
        var own = D.Smooth(0.10, 0.32, best - next);
        return best * own - (1.0 - own) * 0.5;
    }

    D SmallIslands(D wx, D wz)
    {
        var isles = Max(FbmAt(_continent, wx, wz, 0.00080, 4, 3.7, 1.9) * 1.9 + (-0.46), FbmAt(_coast, wx, wz, 0.00170, 3, -8.7, 23.1) * 1.8 + (-0.54), 0.1);
        isles = isles + FbmAt(_patch, wx, wz, 0.00016, 2, 2.1, 6.3) * 0.35; // archipelagos and open sea
        // The start island in the middle of the world: always there and always large enough for a village.
        var d = D.Sqrt(wx * wx + wz * wz + 1e-6) * (1.0 / _homeRadius);
        if (d.V >= 2.2) return isles;
        var home = (1.0 - d) * 0.95;
        home = home - D.Max0(home + (-0.16)) * 0.7 + FbmAt(_hills, wx, wz, 0.0011, 3, 5.1, 7.7) * 0.42;
        return Max(isles, home, 0.12);
    }

    // ---------------------------------------------------------------- two and four continents

    /// <summary>
    /// Signed position across the seas: two continents have one sea (the second value is far away), four have two that
    /// cross in the middle of the world: upright (continents in the corners) or diagonal (top, left, right, bottom).
    /// </summary>
    (D A, D B) Seas(D wx, D wz)
    {
        if (Map == MapType.TwoContinents) return (_turned ? wz : wx, new D(1e9, 0, 0));
        if (!_turned) return (wx, wz);
        // On a world that is not square the diagonals go through its corners.
        double len = Math.Sqrt((double)Width * Width + (double)Depth * Depth), c = Depth / len, s = Width / len;
        return (wx * c + wz * s, wx * c - wz * s);
    }

    D Continents(D wx, D wz)
    {
        // Bays and capes on both sides of the seas.
        double size = Math.Min(Width, Depth);
        var (a, b) = Seas(wx + FbmAt(_warpX, wx, wz, 1.5 / size, 3, 4.7, 8.1) * (size * 0.20), wz + FbmAt(_warpZ, wx, wz, 1.5 / size, 3, 4.7, 8.1) * (size * 0.20));
        var off = Max(Abs(a) * -1.0, Abs(b) * -1.0, size * 0.10) * -1.0; // blunt points where two seas meet
        var inner = D.Smooth(_strait * 0.75, _strait * 1.6, off);
        var land = FbmAt(_continent, wx, wz, 0.00026, 4) * 0.6 + 0.26;
        return Banks(land) * inner - (1.0 - inner) * 0.85;
    }

    /// <summary>Two narrow bridges between two continents, one between each two neighbours of four.</summary>
    void BuildBridges()
    {
        var lines = new List<List<LineField.Point>>();
        double min = Math.Min(Width, Depth);
        var axes = new List<(double X, double Z, double UX, double UZ)>(); // a place on a sea's middle line and the direction across
        double Jitter(int k) => SplitMix64.Unit(SplitMix64.Hash(Seed, k, 0, 4005), 0) - 0.5;
        if (Map == MapType.TwoContinents)
            for (int side = -1; side <= 1; side += 2)
            {
                double along = (side * 0.21 + Jitter(side + 1) * 0.12) * (_turned ? Width : Depth);
                axes.Add(_turned ? (along, 0, 0, 1) : (0, along, 1, 0));
            }
        else
            for (int k = 0; k < 4; k++)
            {
                double far = (_turned ? 0.19 : 0.25) + Jitter(k) * 0.06, sx = k is 0 or 1 ? 1 : -1, sz = k is 0 or 2 ? 1 : -1;
                if (!_turned) axes.Add(k < 2 ? ((k == 0 ? 1 : -1) * far * Width, 0, 0, 1) : (0, (k == 2 ? 1 : -1) * far * Depth, 1, 0));
                else
                {
                    // Across a diagonal sea: at right angles to its line.
                    double len = Math.Sqrt((double)Width * Width + (double)Depth * Depth);
                    axes.Add((sx * far * Width, sz * far * Depth, -sz * Depth / len, sx * Width / len));
                }
            }
        foreach (var (cx, cz, ux, uz) in axes)
        {
            // From firm land on one side to firm land on the other, in soft bends.
            double End(int sign)
            {
                double best = 0, high = -1;
                for (double d = 0; d < min * 0.3; d += 40)
                {
                    double land = Landness(cx + ux * sign * d, cz + uz * sign * d);
                    if (land > 0.18) return sign * (d + 120);
                    if (land > high) (high, best) = (land, d);
                }
                return sign * best;
            }
            double from = End(-1), to = End(1);
            int steps = Math.Max(8, (int)((to - from) / 60));
            var line = new List<LineField.Point>();
            for (int i = 0; i <= steps; i++)
            {
                double t = (double)i / steps, d = from + (to - from) * t, x = cx + ux * d, z = cz + uz * d;
                double bend = _patch.Noise(t * 2.3 + cx, cz * 0.01) * Math.Sin(Math.PI * t) * (to - from) * 0.32;
                line.Add(new LineField.Point(x - uz * bend, z + ux * bend, 34 + 22 * _patch.Noise(x * 0.004 + 7, z * 0.004)));
            }
            lines.Add(line);
        }
        _bridges = LineField.Build(lines, p => p.A + BridgeShore, MinX, MinZ, Width, Depth);
    }

    const double BridgeShore = 170.0;

    D BridgeLand(double x, double z)
    {
        var best = new D(-0.9, 0, 0);
        foreach (ref readonly var s in _bridges.At(x, z))
        {
            double d = s.Distance(x, z, out double rx, out double rz, out double t), k = d > 1e-6 ? 1.0 / d : 0.0;
            double half = s.A0 + (s.A1 - s.A0) * t;
            var v = 0.24 - D.Smooth(half * 0.5, half + BridgeShore, new D(d, rx * k, rz * k)) * 1.14;
            if (v.V > best.V) best = v;
        }
        return best;
    }

    /// <summary>1 along the middle of a land bridge: its steps are always walkable.</summary>
    double BridgePass(double x, double z)
    {
        double best = 0;
        foreach (ref readonly var s in _bridges.At(x, z)) best = Math.Max(best, 1.0 - SmoothStep(14, 26, s.Distance(x, z, out _, out _, out _)));
        return best;
    }

    /// <summary>Temperature from north to south (0..1) before noise and height: milder than on the continent, less snow.</summary>
    double MapWarmth(double lat) => Map switch
    {
        MapType.InlandSea => 0.41 + lat * 0.36,
        MapType.BigIslands or MapType.SmallIslands => 0.36 + lat * 0.38,
        _ => 0.28 + lat * 0.50,
    };

    // ---------------------------------------------------------------- start

    LandReach _homeLand;
    readonly object _homeLandLock = new();

    /// <summary>True when (x, z) can be reached on foot from the world spawn (on the generated ground without flats).</summary>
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
    /// Looks around a possible start: share of connected land, share of flat ground within 110 m, distances to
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
    /// The start: from the places the map type suggests (the middle of the world or of the start island, the coast of the
    /// inner sea, the middle of one continent) a spiral of 64 m steps looks for flat ground with forest, a cliff for a
    /// mine and a shore near (<see cref="StartLook.Good"/>); the best one seen wins when none has everything.
    /// </summary>
    (double X, double Z) MapSpawn()
    {
        double phase = (SplitMix64.Hash(Seed, 3, 4, 4002) & 0xFFFF) / 65535.0 * Math.PI * 2.0;
        (double X, double Z) best = (0, 0);
        double bestScore = -1;
        var places = StartPlaces(phase);
        double min = Math.Min(Width, Depth);
        double reach = Map switch
        {
            MapType.InlandSea => 900,
            MapType.BigIslands or MapType.SmallIslands => _homeRadius * 1.3,
            MapType.TwoContinents or MapType.FourContinents => min * 0.16,
            _ => Math.Min(_halfMin - _ring, 3000),
        };
        int perPlace = Map == MapType.InlandSea ? 24 : places.Count > 1 ? 60 : 120, looks = 0;
        for (int k = 0; k < places.Count; k++)
        {
            var (cx, cz) = places[k];
            int max = looks + perPlace;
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
                    if (!WaterNear(x, z)) continue;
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

    /// <summary>A quick look for water in the distance <see cref="StartLook.Good"/> asks for.</summary>
    bool WaterNear(double x, double z)
    {
        for (int k = 0; k < 32; k++)
        {
            double a = k * 2.399963, r = 100 + k * 7;
            if (TerrainHeight(x + Math.Cos(a) * r, z + Math.Sin(a) * r) < -0.5f) return true;
        }
        return false;
    }

    /// <summary>Where the search for the start begins, the first choice first.</summary>
    List<(double X, double Z)> StartPlaces(double phase)
    {
        var list = new List<(double X, double Z)>();
        if (Map == MapType.InlandSea)
        {
            for (int k = 0; k < 8; k++)
                if (Coast(phase + k * 2.399963) is { } c) list.Add(c);
        }
        else if (MapTypes.HasLandBridges(Map))
        {
            int count = Map == MapType.TwoContinents ? 2 : 4, first = (int)(phase / (Math.PI * 2.0) * count) % count;
            for (int k = 0; k < count; k++)
            {
                int n = (first + k) % count, sx = n % 2 == 0 ? 1 : -1, sz = n / 2 == 0 ? 1 : -1;
                list.Add(Map == MapType.TwoContinents ? (_turned ? (0, sx * Depth * 0.24) : (sx * Width * 0.24, 0))
                    : !_turned ? (sx * Width * 0.24, sz * Depth * 0.24) : n < 2 ? (sx * Width * 0.28, 0) : (0, sx * Depth * 0.28));
            }
        }
        else list.Add((0, 0));
        return list;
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
