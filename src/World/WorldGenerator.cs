using System;

namespace Gnomeworks.World;

/// <summary>
/// Deterministic terrain generator (pure C#, no engine types, thread-safe after construction).
/// Coordinates are world cells (1 cell = 1 m), centred on 0: X in [-W/2, W/2), Z in [-H/2, H/2).
/// Generation: continents from domain-warped fBm, an ocean ring at the world edge (K48),
/// gentle hills and ridged mountain ranges give a smooth elevation; 0.35 cuts ALL land above the
/// beach into levels: nearly flat plateaus (7 m apart in the lowland, 11–15 m in the mountains) with
/// short, steep rock cliffs between them (not walkable) and hollow-way passages where the cliffs open
/// into walkable ramps (see <see cref="TerrainHeight"/>). Then temperature/moisture for biomes and
/// ground materials. The 0.13–0.34 heights stay available as <see cref="LegacyBaseHeight"/> (the NPC
/// settlements, the spawn and the old cave places are searched on them, so they do not move).
/// 0.40: this describes the map type "Kontinent"; the other types replace the land field (WorldGeneratorMaps.cs).
/// </summary>
public sealed partial class WorldGenerator
{
    /// <summary>Stored in every save; bump when the output for a seed changes.</summary>
    public const int Version = 3; // 2 = 0.13 terraced mountains, flatter lowlands; 3 = 0.35 levels everywhere (TerrainHeight)
    /// <summary>0.35: generator version of the 0.13–0.34 heights (<see cref="LegacyBaseHeight"/>); saves below <see cref="Version"/> are converted once.</summary>
    public const int LegacyVersion = 2;

    // Ground material layers (order = texture array layer = shader weight slot).
    public const int Grass = 0, Forest = 1, DryGrass = 2, Sand = 3, Rock = 4, Snow = 5, Dirt = 6, Jungle = 7;
    public const int MaterialCount = 8;

    public readonly int Seed;
    public readonly int Width;
    public readonly int Depth;
    public readonly double MinX, MaxX, MinZ, MaxZ;

    readonly double _edgeWidth;
    readonly double _halfMin;
    readonly Perlin2D _continent, _warpX, _warpZ, _coast, _hills, _mountMask, _ridge, _detail, _patch, _grove, _terrace, _ramp;
    // 0.35: drawn after all older fields so those keep their values for a seed.
    readonly Perlin2D _pass, _jag;

    /// <param name="map">0.40: the world's map type (WorldConfig.MapType); the continent is unchanged.</param>
    public WorldGenerator(int seed, int width, int depth, Gnomeworks.Game.MapType map = Gnomeworks.Game.MapType.Continent)
    {
        Seed = seed;
        Map = map;
        Width = Math.Max(width, 1024);
        Depth = Math.Max(depth, 1024);
        MinX = -Math.Floor(Width / 2.0);
        MaxX = MinX + Width;
        MinZ = -Math.Floor(Depth / 2.0);
        MaxZ = MinZ + Depth;
        _halfMin = Math.Min(Width, Depth) * 0.5;
        _edgeWidth = Math.Clamp(Math.Min(Width, Depth) * 0.16, 900.0, 4000.0);

        var rng = new SplitMix64(unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL + 0x5EEDUL));
        _continent = new Perlin2D(rng.Next());
        _warpX = new Perlin2D(rng.Next());
        _warpZ = new Perlin2D(rng.Next());
        _coast = new Perlin2D(rng.Next());
        _hills = new Perlin2D(rng.Next());
        _mountMask = new Perlin2D(rng.Next());
        _ridge = new Perlin2D(rng.Next());
        _detail = new Perlin2D(rng.Next());
        rng.Next(); // the order of the fields is part of a seed's terrain; the climate has its own (BiomeMap)
        rng.Next();
        _patch = new Perlin2D(rng.Next());
        _grove = new Perlin2D(rng.Next());
        // 0.13: drawn after all older fields so those keep their values for a seed.
        _terrace = new Perlin2D(rng.Next());
        _ramp = new Perlin2D(rng.Next());
        _pass = new Perlin2D(rng.Next());
        _jag = new Perlin2D(rng.Next());
        Biomes = new Gnomeworks.Game.BiomeMap(seed, MinX, MaxX, MinZ, MaxZ, FindSpawn);
        if (Map != Gnomeworks.Game.MapType.Continent) // 0.40: own land field; spawn, caves and settlements are searched on the real heights
        {
            InitMap();
            Caves = new Gnomeworks.Game.CaveWorld(seed, MinX, MaxX, MinZ, MaxZ, _halfMin, _ring, TerrainHeight, spawn: FindSpawn, home: OnHomeLand);
            Factions = new Gnomeworks.Game.FactionWorld(Seed, MinX + _ring, MaxX - _ring, MinZ + _ring, MaxZ - _ring, TerrainHeight, FindSpawn, home: OnHomeLand);
            Caves.Blocked = (x, z) => Factions.SiteAt(x, z, 30) != null;
            return;
        }
        // 0.16: cave instances in the ocean corners and their entrances (src/Game/CaveWorld.cs).
        // 0.35: the mouths sit in the cliffs of the levels (TerrainHeight); the 0.16 places and the spawn come from the old heights.
        Caves = new Gnomeworks.Game.CaveWorld(seed, MinX, MaxX, MinZ, MaxZ, _halfMin, _edgeWidth, TerrainHeight, legacyHeight: LegacyBaseHeight);
        Factions = NewFactions(); // 0.17: NPC settlements (src/Game/FactionWorld.cs; the search runs on first use)
        Caves.Blocked = (x, z) => Factions.SiteAt(x, z, 30) != null; // 0.31: no cave mouth in an NPC settlement
    }

    /// <summary>Which biome lies where (src/Game/BiomeMap.cs).</summary>
    public Gnomeworks.Game.BiomeMap Biomes { get; }

    /// <summary>0.16: the caves of this world (instances and entrances, deterministic from the seed).</summary>
    public Gnomeworks.Game.CaveWorld Caves { get; }

    /// <summary>0.17: the NPC settlements of this world (deterministic from the seed; searched on first use).</summary>
    public Gnomeworks.Game.FactionWorld Factions { get; }

    // 0.35: searched on the old heights (LegacyBaseHeight), so the settlements of every world stay where they were;
    // the levels are flattened under them (Flats).
    Gnomeworks.Game.FactionWorld NewFactions() => new(Seed,
        Math.Max(MinX, -(_halfMin - _edgeWidth)), Math.Min(MaxX, _halfMin - _edgeWidth), Math.Max(MinZ, -(_halfMin - _edgeWidth)), Math.Min(MaxZ, _halfMin - _edgeWidth),
        LegacyBaseHeight, FindSpawn,
        () => Caves.LegacyEntrances); // 0.31: the 0.16 entrance places, so the settlements of older worlds stay put

    /// <summary>0.17: true inside an NPC settlement (no trees or rocks there).</summary>
    public bool InSettlement(double x, double z) => Factions.SiteAt(x, z, 3) != null;

    /// <summary>0.16: true inside a cave instance region (no trees, rocks or grass there).</summary>
    public bool InCave(double x, double z) => Caves?.InCave(x, z) == true;

    /// <summary>0.31: true on the pad, path and rock face of a cave mouth (no trees or rocks there).</summary>
    public bool AtCaveMouth(double x, double z) => Caves?.ClearAt(x, z) == true;

    /// <summary>0.16: terrain height without the cave instances (the map).</summary>
    public float HeightWithoutCaves(double x, double z)
    {
        float h = BaseHeight(x, z);
        if (Caves != null) h = Caves.ShapeHeight(x, z, h); // 0.31: cave mouths set into the rock
        var edits = Edits;
        return Frozen(x, z, edits == null ? h : edits.Apply(x, z, h));
    }

    public bool InBounds(double x, double z) => x >= MinX && x < MaxX && z >= MinZ && z < MaxZ;

    /// <summary>"Land-ness" in roughly [-1, 1.3]: below 0 is sea.</summary>
    double Landness(double x, double z)
    {
        if (Map != Gnomeworks.Game.MapType.Continent) return MapLandD(x, z).V; // 0.40
        double wx = x + _warpX.Fbm(x * 0.00055, z * 0.00055, 3) * 450.0;
        double wz = z + _warpZ.Fbm(x * 0.00055, z * 0.00055, 3) * 450.0;
        double c = _continent.Fbm(wx * 0.00016, wz * 0.00016, 5) * 1.7 + 0.12;

        // Gentle boost towards the world centre so small worlds always get a landmass.
        double dc = Math.Sqrt(x * x + z * z) / _halfMin;
        c += 0.28 * (1.0 - SmoothStep(0.0, 1.0, dc));

        // Ocean ring at the world edge (K48). Rounded corners plus large-scale coast noise
        // keep the landmass from looking like a square.
        double ex = Math.Max(0.0, _edgeWidth * 1.6 - Math.Min(x - MinX, MaxX - x));
        double ez = Math.Max(0.0, _edgeWidth * 1.6 - Math.Min(z - MinZ, MaxZ - z));
        double edgeDist = _edgeWidth * 1.6 - Math.Sqrt(ex * ex + ez * ez);
        edgeDist += _coast.Fbm(x * 0.00045, z * 0.00045, 4) * _edgeWidth * 0.8;
        double e = SmoothStep(_edgeWidth * 0.1, _edgeWidth, edgeDist);
        return c * e - (1.0 - e) * 0.85;
    }

    /// <summary>
    /// 0.14: the world's terrain edits (ramps dug by the player, src/Game/TerrainEdits.cs), set by the owner of
    /// the world (authority store on a host, the mirror's on a client); null = none. Finished edits change
    /// <see cref="Height"/> for everything that samples it; reading is thread-safe.
    /// </summary>
    public Gnomeworks.Game.TerrainEditStore Edits { get; set; }

    /// <summary>
    /// Terrain height in metres; sea level is 0. Includes the finished <see cref="Edits"/> and the ice on frozen water
    /// (<see cref="Gnomeworks.Game.BiomeRules.IceLevel"/>): paths, boats, fishing and placement see solid, flat ground there.
    /// </summary>
    public float Height(double x, double z)
    {
        if (Caves != null && Caves.TryHeight(x, z, out float cave)) return cave; // 0.16: cave floor and walls
        float h = BaseHeight(x, z);
        if (Caves != null) h = Caves.ShapeHeight(x, z, h); // 0.31: cave mouths set into the rock (CaveWorld.ShapeHeight)
        var edits = Edits;
        return Frozen(x, z, edits == null ? h : edits.Apply(x, z, h));
    }

    /// <summary>
    /// Generated terrain height in metres without player edits (0.14): the levels (<see cref="TerrainHeight"/>),
    /// 0.35 flattened around the spawn and under the NPC settlements.
    /// </summary>
    public float BaseHeight(double x, double z)
    {
        float h = TerrainHeight(x, z);
        return ApplyFlats(x, z, h > DuneFrom && Biomes.MayBe(Gnomeworks.Game.Biome.Desert, x, z) ? h + Dunes(x, z, h) : h);
    }

    /// <summary>Water in the snow land is ice; the deep ocean stays open.</summary>
    internal float Frozen(double x, double z, float h) =>
        h < Gnomeworks.Game.BiomeRules.IceLevel && h > -Gnomeworks.Game.BiomeRules.IceMaxDepth
        && Biomes.MayBe(Gnomeworks.Game.Biome.Snow, x, z) && Biomes.At(x, z) == Gnomeworks.Game.Biome.Snow ? Gnomeworks.Game.BiomeRules.IceLevel : h;

    /// <summary>True for the height of <see cref="Height"/> on frozen water.</summary>
    public static bool IsIce(float height) => Math.Abs(height - Gnomeworks.Game.BiomeRules.IceLevel) < 1e-4f;

    const float DuneFrom = 3.2f;
    const double DuneHeight = 4.2, DuneLength = 58;

    /// <summary>
    /// Dunes of the desert (m above the ground): long, winding crests with a gentle windward and a steeper lee side, in
    /// fields with flat sand between them where one can build.
    /// </summary>
    float Dunes(double x, double z, float h)
    {
        Span<float> w = stackalloc float[Gnomeworks.Game.BiomeRules.Count];
        Biomes.Weights(x, z, w);
        double amount = w[(int)Gnomeworks.Game.Biome.Desert] * SmoothStep(DuneFrom, 5.5, h);
        if (amount <= 0) return 0f;
        amount *= SmoothStep(-0.10, 0.22, _patch.Fbm(x * 0.0021, z * 0.0021, 2));
        if (amount <= 0) return 0f;
        double p = (x * 0.91 + z * 0.41) / DuneLength + _grove.Fbm(x * 0.006, z * 0.006, 2) * 1.6;
        double f = p - Math.Floor(p);
        double crest = f < 0.68 ? SmoothStep(0, 0.68, f) : 1 - SmoothStep(0.68, 1, f);
        double size = 0.72 + 0.28 * _grove.Noise(x * 0.013 + 41, z * 0.013);
        return (float)(amount * crest * size * DuneHeight);
    }

    /// <summary>The 0.13–0.34 terrain height (generator version 2): only used to find places that must not move.</summary>
    public float LegacyBaseHeight(double x, double z)
    {
        if (Map != Gnomeworks.Game.MapType.Continent) return TerrainHeight(x, z); // 0.40: no such world is older than the levels
        double land = Landness(x, z);
        if (land <= 0.0) return (float)Math.Max(land * 75.0, -90.0);

        double coast = SmoothStep(0.0, 0.10, land);
        double h = land * 42.0;
        // 0.13: wider, lower hills and less fine detail, so most of the lowland stays buildable.
        h += _hills.Fbm(x * HillFreq, z * HillFreq, 4) * HillAmp * coast;
        double mask = SmoothStep(0.28, 0.75, land + _mountMask.Fbm(x * 0.00025, z * 0.00025, 3) * 0.6);
        if (mask > 0.0) h += Terrace(mask * Math.Pow(_ridge.Ridged(x * 0.0011, z * 0.0011, 5), 1.6) * 170.0, x, z);
        h += _detail.Fbm(x * 0.017, z * 0.017, 3) * DetailAmp * coast;
        return (float)h;
    }

    const double HillFreq = 0.0021, HillAmp = 9.0, DetailAmp = 0.7;
    /// <summary>Share of a terrace step (horizontally) that is plateau; the rest is the cliff band.</summary>
    const double PlateauShare = 0.8;
    /// <summary>Share of the unterraced mountain height kept on plateaus (so they are not perfectly flat).</summary>
    const double TerraceBlend = 0.08;

    /// <summary>
    /// Cuts the mountain height <paramref name="m"/> into terraces (0.13): steps of 8–20 m (varying with
    /// noise), each a nearly flat plateau followed by a steep cliff band. In passage zones (ramp noise)
    /// the step blends back to the plain slope, so the cliffs dip into walkable ramps there.
    /// </summary>
    double Terrace(double m, double x, double z)
    {
        if (m <= 0.0) return 0.0;
        double step = Math.Clamp(13.0 + _terrace.Fbm(x * 0.0007, z * 0.0007, 2) * 10.0, 8.0, 20.0);
        // Wiggle of the cliff lines (shifts where a step starts, keeps the plateaus flat) and a
        // varying cliff width, so the terraces do not look like contour lines.
        // Faded in over the first step so the mountain still starts at 0 at the edge of its mask.
        double wiggle = Math.Clamp(_terrace.Fbm(x * 0.0045 + 31.7, z * 0.0045 - 12.3, 3), -1.0, 1.0) * 0.45;
        double t = m / step + wiggle * SmoothStep(0.0, step, m);
        double k = Math.Floor(t);
        double f = t - k;
        double share = PlateauShare + _ramp.Fbm(x * 0.0016 - 7.1, z * 0.0016 + 19.4, 2) * 0.12;
        double cliff = SmoothStep(Math.Clamp(share, 0.62, 0.9), 1.0, f);
        double ramp = SmoothStep(0.18, 0.42, _ramp.Fbm(x * 0.0055, z * 0.0055, 2));
        double s = cliff + (f - cliff) * ramp;
        return Math.Max(0.0, (k + s) * step * (1.0 - TerraceBlend) + m * TerraceBlend);
    }

    // ---------------------------------------------------------------- 0.35 levels

    /// <summary>A value with its partial derivatives d/dx and d/dz (forward-mode differentiation of the elevation).</summary>
    readonly struct D
    {
        public readonly double V, X, Z;
        public D(double v, double x, double z)
        {
            V = v;
            X = x;
            Z = z;
        }
        public static D operator +(D a, D b) => new(a.V + b.V, a.X + b.X, a.Z + b.Z);
        public static D operator +(D a, double b) => new(a.V + b, a.X, a.Z);
        public static D operator -(D a, D b) => new(a.V - b.V, a.X - b.X, a.Z - b.Z);
        public static D operator -(double a, D b) => new(a - b.V, -b.X, -b.Z);
        public static D operator *(D a, D b) => new(a.V * b.V, a.X * b.V + a.V * b.X, a.Z * b.V + a.V * b.Z);
        public static D operator *(D a, double b) => new(a.V * b, a.X * b, a.Z * b);
        public static D Sqrt(D a)
        {
            double r = Math.Sqrt(Math.Max(a.V, 0.0)), k = r > 1e-12 ? 0.5 / r : 0.0;
            return new D(r, a.X * k, a.Z * k);
        }
        public static D Max0(D a) => a.V > 0 ? a : default;
        public static D Min(D a, D b) => a.V <= b.V ? a : b;
        public static D Smooth(double e0, double e1, D x)
        {
            double t = (x.V - e0) / (e1 - e0);
            if (t <= 0) return default;
            if (t >= 1) return new D(1, 0, 0);
            double k = 6 * t * (1 - t) / (e1 - e0);
            return new D(t * t * (3 - 2 * t), x.X * k, x.Z * k);
        }
        public static D Pow(D a, double p)
        {
            if (a.V <= 0) return default;
            double v = Math.Pow(a.V, p), k = p * v / a.V;
            return new D(v, a.X * k, a.Z * k);
        }
    }

    static D Fbm(Perlin2D n, double x, double z, double freq, int octaves, double ox = 0, double oz = 0)
    {
        double v = n.FbmD(x * freq + ox, z * freq + oz, octaves, out double dx, out double dz);
        return new D(v, dx * freq, dz * freq);
    }

    /// <summary><see cref="Landness"/> with its gradient (the same field, so coasts stay where they were).</summary>
    D LandnessD(double x, double z)
    {
        if (Map != Gnomeworks.Game.MapType.Continent) return MapLandD(x, z); // 0.40
        const double ws = 0.00055, cs = 0.00016;
        var fx = Fbm(_warpX, x, z, ws, 3);
        var fz = Fbm(_warpZ, x, z, ws, 3);
        var wx = new D(x + fx.V * 450.0, 1 + fx.X * 450.0, fx.Z * 450.0);
        var wz = new D(z + fz.V * 450.0, fz.X * 450.0, 1 + fz.Z * 450.0);
        double cv = _continent.FbmD(wx.V * cs, wz.V * cs, 5, out double cu, out double cw);
        var c = new D(cv * 1.7 + 0.12, 1.7 * cs * (cu * wx.X + cw * wz.X), 1.7 * cs * (cu * wx.Z + cw * wz.Z));
        var dc = D.Sqrt(new D(x * x + z * z, 2 * x, 2 * z)) * (1.0 / _halfMin);
        c = c + (1.0 - D.Smooth(0.0, 1.0, dc)) * 0.28;
        double e16 = _edgeWidth * 1.6;
        var ex = D.Max0(e16 - D.Min(new D(x - MinX, 1, 0), new D(MaxX - x, -1, 0)));
        var ez = D.Max0(e16 - D.Min(new D(z - MinZ, 0, 1), new D(MaxZ - z, 0, -1)));
        var edgeDist = (e16 - D.Sqrt(ex * ex + ez * ez)) + Fbm(_coast, x, z, 0.00045, 4) * (_edgeWidth * 0.8);
        var e = D.Smooth(_edgeWidth * 0.1, _edgeWidth, edgeDist);
        return c * e - (1.0 - e) * 0.85;
    }

    /// <summary>Lowest plateau (m) and the level steps: 7 m up to 45 m, 11 m up to 111 m, 15 m above.</summary>
    const double LevelBase = 3.0, LevelMid = 45.0, LevelHigh = 111.0, StepLow = 7.0, StepMid = 11.0, StepHigh = 15.0;
    const int LevelsLow = 6, LevelsMid = 12; // (LevelMid - LevelBase) / StepLow, + (LevelHigh - LevelMid) / StepMid
    /// <summary>Share of the smooth elevation kept on the plateaus (a hint of relief; 2 % of a 6 % hillside = 0.1 %).</summary>
    const double LevelRelief = 0.03;
    const double LevelDetailAmp = 0.18;

    /// <summary>Level coordinate of an elevation (integer = a level's height) and its derivative.</summary>
    static double LevelOf(double e, out double slope)
    {
        if (e <= LevelMid)
        {
            slope = 1.0 / StepLow;
            return (e - LevelBase) / StepLow;
        }
        if (e <= LevelHigh)
        {
            slope = 1.0 / StepMid;
            return LevelsLow + (e - LevelMid) / StepMid;
        }
        slope = 1.0 / StepHigh;
        return LevelsMid + (e - LevelHigh) / StepHigh;
    }

    /// <summary>0.35: height of plateau <paramref name="k"/> (0 = the coastal plain at 3 m).</summary>
    public static double LevelHeight(int k) =>
        k <= LevelsLow ? LevelBase + k * StepLow : k <= LevelsMid ? LevelMid + (k - LevelsLow) * StepMid : LevelHigh + (k - LevelsMid) * StepHigh;

    /// <summary>
    /// 0.35: the smooth elevation (continents, hills, untouched mountains) with its gradient; sea (≤ 0) as before.
    /// </summary>
    D Elevation(double x, double z, out double land)
    {
        var l = LandnessD(x, z);
        land = l.V;
        if (l.V <= 0.0) return new D(Math.Max(l.V * 75.0, -90.0), 0, 0);
        var coast = D.Smooth(0.0, 0.10, l);
        var h = l * 42.0 + Fbm(_hills, x, z, HillFreq, 4) * coast * HillAmp;
        var mask = D.Smooth(0.28, 0.75, l + Fbm(_mountMask, x, z, 0.00025, 3) * 0.6);
        if (mask.V > 0.0)
        {
            double r = _ridge.RidgedD(x * 0.0011, z * 0.0011, 5, out double rx, out double rz);
            h = h + mask * D.Pow(new D(r, rx * 0.0011, rz * 0.0011), 1.6) * 170.0;
        }
        return h;
    }

    /// <summary>
    /// 0.35 terrain height in metres (without player edits, spawn and settlement flats): the smooth
    /// <see cref="Elevation"/> cut into levels. A level coordinate t (elevation per step plus a slow wiggle,
    /// so the cliff lines do not follow the contours) is measured at its nearest whole value: the signed
    /// distance s to that contour (in metres, from t's gradient) gives a profile from the plateau below to
    /// the one above that is only about 4 m wide (a rock cliff, ~60–70°, not walkable) or, in passage zones
    /// (zero lines of a noise field, every 100–250 m along a cliff), 3 steps wide (a hollow way of ≤ 27°
    /// cut into the upper and filled into the lower level). Where two contours come closer than the profile,
    /// it narrows to the plateau (steep mountainsides keep their slope). The beach (below 3 m) stays smooth.
    /// </summary>
    public float TerrainHeight(double x, double z)
    {
        var e = Elevation(x, z, out double land);
        if (land <= 0.0) return (float)e.V;
        double coastV = SmoothStep(0.0, 0.10, land);
        double detail = _detail.Fbm(x * 0.021, z * 0.021, 2) * LevelDetailAmp * coastV;
        if (e.V <= LevelBase) return (float)(e.V + detail);
        // Level coordinate with a slow wiggle (faded in over the first step, so t = 0 is the 3 m contour).
        double lv = LevelOf(e.V, out double lk);
        var wig = Fbm(_terrace, x, z, 0.0045, 2, 31.7, -12.3) * D.Smooth(LevelBase, LevelBase + StepLow, e) * 0.4;
        double t = lv + wig.V, tx = e.X * lk + wig.X, tz = e.Z * lk + wig.Z;
        if (t < 0) return (float)(e.V + detail);
        double gm = Math.Max(Math.Sqrt(tx * tx + tz * tz), 1e-7);
        int k = (int)Math.Floor(t);
        double f = t - k;
        int c = f >= 0.5 ? k + 1 : k;               // nearest contour (between plateau c−1 and c)
        double s = f >= 0.5 ? -(1 - f) / gm : f / gm; // signed distance to it (m), + = on the upper plateau
        double terr;
        if (c <= 0) terr = LevelHeight(0); // the beach runs smoothly onto the first plateau
        else
        {
            double lo = LevelHeight(c - 1), hi = LevelHeight(c), step = hi - lo;
            double plate = 0.5 / gm; // half the plateau width: the profile never reaches past it
            const double jagAmp = 0.7;
            double wideHalf = Math.Min(step * PassWidth * 0.5, plate);
            if (s >= wideHalf + jagAmp) terr = hi;
            else if (s <= -wideHalf - jagAmp) terr = lo;
            else
            {
                double n = _pass.Fbm(x * 0.0042, z * 0.0042, 2);
                double pass = 1.0 - SmoothStep(0.045, 0.10, Math.Abs(n));
                // At least ~3.8 m, so the 1 m terrain mesh resolves the face without saw teeth (peak ~70°).
                double width = Math.Clamp(step * 0.55, 3.8, 7.0);
                width += (step * PassWidth - width) * pass;
                double half = Math.Min(width * 0.5, plate);
                // Jagged cliff lines (not in the passages; fading out towards the plateau's middle).
                double jag = _jag.Noise(x * 0.06, z * 0.06) * jagAmp * (1 - pass) * Math.Max(0, 1 - Math.Abs(s) / plate);
                terr = lo + step * SmoothStep(-half, half, s + jag);
            }
        }
        return (float)(terr * (1 - LevelRelief) + e.V * LevelRelief + detail);
    }

    /// <summary>Profile width of a passage in level steps (7 m step: 21 m, peak grade ≈ 0.5).</summary>
    const double PassWidth = 3.0;

    // ---------------------------------------------------------------- 0.35 flats: spawn and NPC settlements

    /// <summary>Radius (m) of the flat around the world spawn and the blend beyond it (also beyond a settlement's radius).</summary>
    public const double SpawnFlatRadius = 36, FlatBlend = 22, SettlementFlatMargin = 4;

    sealed record Flat(double X, double Z, double R, double H);
    volatile Flat[] _flats;
    readonly object _flatLock = new();

    Flat[] Flats()
    {
        var f = _flats;
        if (f != null) return f;
        if (Factions == null) return Array.Empty<Flat>(); // during construction (the caves' sea test)
        lock (_flatLock)
        {
            if (_flats != null) return _flats;
            var list = new System.Collections.Generic.List<Flat>();
            var (sx, sz) = FindSpawn();
            list.Add(new Flat(sx, sz, SpawnFlatRadius, TerrainHeight(sx, sz)));
            foreach (var site in Factions.Sites)
                list.Add(new Flat(site.X, site.Z, site.Radius + SettlementFlatMargin, TerrainHeight(site.X, site.Z)));
            return _flats = list.ToArray();
        }
    }

    /// <summary>The height <paramref name="h"/> blended to the flat around the spawn and under the NPC settlements.</summary>
    float ApplyFlats(double x, double z, float h)
    {
        foreach (var f in Flats())
        {
            double dx = x - f.X, dz = z - f.Z, r = f.R + FlatBlend;
            if (dx > r || dx < -r || dz > r || dz < -r) continue;
            double d = Math.Sqrt(dx * dx + dz * dz);
            if (d >= r) continue;
            double w = 1.0 - SmoothStep(f.R, r, d);
            h = (float)(h + (f.H - h) * w);
        }
        return h;
    }

    /// <summary>Ground material weights (sum 1) for a point. <paramref name="slope"/> = 1 - normal.y.</summary>
    public void Materials(double x, double z, float h, float slope, Span<float> w)
    {
        Span<float> biomes = stackalloc float[Gnomeworks.Game.BiomeRules.Count];
        Biomes.Weights(x, z, biomes);
        Materials(x, z, h, slope, biomes, w);
    }

    /// <summary>The same with known biome shares (<see cref="Gnomeworks.Game.BiomeMap.Weights"/>); <paramref name="trails"/>: show the trails of jungle and forest.</summary>
    public void Materials(double x, double z, float h, float slope, ReadOnlySpan<float> biomes, Span<float> w, bool trails = false)
    {
        w.Clear();
        if (Caves != null && Caves.SiteAt(x, z) is { } cave) // 0.16: rock walls, a floor of earth and rock
        {
            bool floor = cave.FloorAt(x, z) && h < cave.WallTop - 0.5f;
            w[floor ? Dirt : Rock] = floor ? 0.65f : 1f;
            if (floor) w[Rock] = 0.35f;
            return;
        }
        float forest = biomes[(int)Gnomeworks.Game.Biome.Forest], jungle = biomes[(int)Gnomeworks.Game.Biome.Jungle],
            savanna = biomes[(int)Gnomeworks.Game.Biome.Savanna], desert = biomes[(int)Gnomeworks.Game.Biome.Desert], snow = biomes[(int)Gnomeworks.Game.Biome.Snow];
        w[Grass] = biomes[(int)Gnomeworks.Game.Biome.Grassland] + forest * 0.08f;
        w[Forest] = forest * 0.92f;
        w[Jungle] = jungle;
        w[DryGrass] = savanna;
        w[Sand] = desert;
        w[Snow] = snow;
        // Patches of bare earth, and earth on hollow ways and cliff lips (slope 0.03–0.09, ~14–25°); none in sand and snow.
        double soil = 1 - desert * 0.85 - snow;
        if (soil > 0.01)
        {
            double patch = _patch.Fbm(x * 0.0045, z * 0.0045, 4);
            double patchy = 0.8 - forest * 0.35 - jungle * 0.5 - savanna * 0.15;
            Blend(w, Dirt, soil * Math.Min(1.0, SmoothStep(0.30, 0.48, patch) * patchy + SmoothStep(0.03, 0.09, slope) * 0.55));
        }
        if (trails && jungle + forest > 0.1f)
        {
            double d = jungle > forest ? Biomes.TrailDistance(x, z, Gnomeworks.Game.Vegetation.JungleMesh) : Biomes.TrailDistance(x, z, Gnomeworks.Game.Vegetation.ForestMesh);
            Blend(w, Dirt, (1.0 - SmoothStep(0.6, 2.6, d)) * (jungle * 0.62 + forest * 0.4));
        }
        Blend(w, Sand, (1.0 - SmoothStep(1.6, 3.4, h)) * (1.0 - snow));
        Blend(w, Snow, SmoothStep(115.0, 140.0, h) * (1.0 - SmoothStep(SnowOffSlope, RockSlope, slope)) * (1 - desert));
        // 0.35: everything steeper than the walking limit (40°, slope 0.234) is bare rock, so what looks like
        // a stone face is one. Desert cliffs keep some sand (sandstone), jungle cliffs some green.
        Blend(w, Rock, Math.Max(SmoothStep(RockStartSlope, RockSlope, slope) * (1 - desert * 0.15 - savanna * 0.1 - jungle * 0.25), SmoothStep(95.0, 125.0, h) * 0.7 * (1 - snow)));
    }

    /// <summary>0.35: rock starts at ~34° and covers the ground fully from 40° (= the walking limit, slope = 1 − cos).</summary>
    public const double RockStartSlope = 0.17, RockSlope = 0.235, SnowOffSlope = 0.14;

    static void Blend(Span<float> w, int index, double amount)
    {
        float a = (float)Math.Clamp(amount, 0.0, 1.0);
        if (a <= 0f) return;
        for (int i = 0; i < w.Length; i++) w[i] *= 1f - a;
        w[index] += a;
    }

    /// <summary>Noise of groves and glades (about -1..1), see <see cref="Gnomeworks.Game.Vegetation"/>.</summary>
    internal double GroveNoise(double x, double z) => _grove.Fbm(x * 0.0065, z * 0.0065, 3);

    /// <summary>Slope (1 - normal.y) from central differences over <paramref name="step"/> metres.</summary>
    public float SlopeAt(double x, double z, double step = 2.0)
    {
        float hl = Height(x - step, z), hr = Height(x + step, z);
        float hd = Height(x, z - step), hu = Height(x, z + step);
        double nx = hl - hr, ny = 2.0 * step, nz = hd - hu;
        return (float)(1.0 - ny / Math.Sqrt(nx * nx + ny * ny + nz * nz));
    }

    /// <summary>German name of a place: water, ice, beach and mountains, else the biome.</summary>
    public string BiomeName(double x, double z)
    {
        float h = Height(x, z);
        if (IsIce(h)) return "Eis";
        if (h < -0.4f) return h < -12f ? "Tiefer Ozean" : "Küstengewässer";
        var biome = Biomes.At(x, z);
        if (h < 2.5f && biome != Gnomeworks.Game.Biome.Snow) return "Strand";
        if (h > 110f || SlopeAt(x, z) > RockSlope) return "Gebirge";
        return Gnomeworks.Game.BiomeRules.Name(biome);
    }

    (double X, double Z)? _spawn;

    /// <summary>
    /// Spiral search from the centre for flat land a little above sea level. 0.35: on the old heights
    /// (<see cref="LegacyBaseHeight"/>, the same spot as before for every world; cached); the levels are
    /// flattened around it (<see cref="SpawnFlatRadius"/>).
    /// </summary>
    public (double X, double Z) FindSpawn() => _mapSpawn != null ? _mapSpawn.Value // 0.40
        : _spawn ??= Gnomeworks.Game.FactionWorld.SpawnOf(Seed, _halfMin, _edgeWidth, LegacyBaseHeight);

    public static double SmoothStep(double edge0, double edge1, double x)
    {
        double t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}
