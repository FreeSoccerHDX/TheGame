using System;

namespace ModularSandbox.World;

/// <summary>
/// Deterministic terrain generator (pure C#, no engine types, thread-safe after construction).
/// Coordinates are world cells (1 cell = 1 m), centred on 0: X in [-W/2, W/2), Z in [-H/2, H/2).
/// Generation: continents from domain-warped fBm, an ocean ring at the world edge (K48),
/// gentle hills, ridged mountain ranges cut into terraces (0.13: flat plateaus at several levels
/// with steep cliff bands between them and walkable passages where the cliffs dip), then
/// temperature/moisture for biomes and ground materials.
/// </summary>
public sealed class WorldGenerator
{
    /// <summary>Stored in every save; bump when the output for a seed changes.</summary>
    public const int Version = 2; // 2 = 0.13 terraced mountains, flatter lowlands

    // Ground material layers (order = texture array layer = shader weight slot).
    public const int Grass = 0, Forest = 1, DryGrass = 2, Sand = 3, Rock = 4, Snow = 5, Dirt = 6, Tundra = 7;
    public const int MaterialCount = 8;

    public readonly int Seed;
    public readonly int Width;
    public readonly int Depth;
    public readonly double MinX, MaxX, MinZ, MaxZ;

    readonly double _edgeWidth;
    readonly double _halfMin;
    readonly Perlin2D _continent, _warpX, _warpZ, _coast, _hills, _mountMask, _ridge, _detail, _temp, _moist, _patch, _grove, _terrace, _ramp;

    public WorldGenerator(int seed, int width, int depth)
    {
        Seed = seed;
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
        _temp = new Perlin2D(rng.Next());
        _moist = new Perlin2D(rng.Next());
        _patch = new Perlin2D(rng.Next());
        _grove = new Perlin2D(rng.Next());
        // 0.13: drawn after all older fields so those keep their values for a seed.
        _terrace = new Perlin2D(rng.Next());
        _ramp = new Perlin2D(rng.Next());
        // 0.16: cave instances in the ocean corners and their entrances (src/Game/CaveWorld.cs).
        Caves = new ModularSandbox.Game.CaveWorld(seed, MinX, MaxX, MinZ, MaxZ, _halfMin, _edgeWidth, BaseHeight);
        Factions = NewFactions(); // 0.17: NPC settlements (src/Game/FactionWorld.cs; the search runs on first use)
        Caves.Blocked = (x, z) => Factions.SiteAt(x, z, 30) != null; // 0.31: no cave mouth in an NPC settlement
    }

    /// <summary>0.16: the caves of this world (instances and entrances, deterministic from the seed).</summary>
    public ModularSandbox.Game.CaveWorld Caves { get; }

    /// <summary>0.17: the NPC settlements of this world (deterministic from the seed; searched on first use).</summary>
    public ModularSandbox.Game.FactionWorld Factions { get; }

    ModularSandbox.Game.FactionWorld NewFactions() => new(Seed,
        Math.Max(MinX, -(_halfMin - _edgeWidth)), Math.Min(MaxX, _halfMin - _edgeWidth), Math.Max(MinZ, -(_halfMin - _edgeWidth)), Math.Min(MaxZ, _halfMin - _edgeWidth),
        BaseHeight, () => ModularSandbox.Game.FactionWorld.SpawnOf(Seed, _halfMin, _edgeWidth, BaseHeight),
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
        return edits == null ? h : edits.Apply(x, z, h);
    }

    public bool InBounds(double x, double z) => x >= MinX && x < MaxX && z >= MinZ && z < MaxZ;

    /// <summary>"Land-ness" in roughly [-1, 1.3]: below 0 is sea.</summary>
    double Landness(double x, double z)
    {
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
    public ModularSandbox.Game.TerrainEditStore Edits { get; set; }

    /// <summary>Terrain height in metres; sea level is 0. Includes the finished <see cref="Edits"/>.</summary>
    public float Height(double x, double z)
    {
        if (Caves != null && Caves.TryHeight(x, z, out float cave)) return cave; // 0.16: cave floor and walls
        float h = BaseHeight(x, z);
        if (Caves != null) h = Caves.ShapeHeight(x, z, h); // 0.31: cave mouths set into the rock (CaveWorld.ShapeHeight)
        var edits = Edits;
        return edits == null ? h : edits.Apply(x, z, h);
    }

    /// <summary>Generated terrain height in metres without player edits (0.14).</summary>
    public float BaseHeight(double x, double z)
    {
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

    /// <summary>Temperature and moisture in [0, 1]. North (negative Z) is colder; height cools.</summary>
    public void Climate(double x, double z, float height, out float temperature, out float moisture)
    {
        double lat = (z - MinZ) / Depth;
        double t = 0.25 + lat * 0.55 + _temp.Fbm(x * 0.00012, z * 0.00012, 3) * 0.45 - Math.Max(height, 0f) / 240.0;
        double m = 0.5 + _moist.Fbm(x * 0.00021, z * 0.00021, 4) * 0.9;
        temperature = (float)Math.Clamp(t, 0.0, 1.0);
        moisture = (float)Math.Clamp(m, 0.0, 1.0);
    }

    /// <summary>Ground material weights (sum 1) for a point. <paramref name="slope"/> = 1 - normal.y.</summary>
    public void Materials(double x, double z, float h, float slope, float t, float m, Span<float> w)
    {
        w.Clear();
        if (Caves != null && Caves.SiteAt(x, z) is { } cave) // 0.16: rock walls, a floor of earth and rock
        {
            bool floor = cave.FloorAt(x, z) && h < cave.WallTop - 0.5f;
            w[floor ? Dirt : Rock] = floor ? 0.65f : 1f;
            if (floor) w[Rock] = 0.35f;
            return;
        }
        w[Grass] = 1f;
        Blend(w, Forest, SmoothStep(0.52, 0.72, m) * SmoothStep(0.18, 0.32, t) * (1.0 - SmoothStep(0.75, 0.9, t)) * 0.95);
        Blend(w, DryGrass, SmoothStep(0.55, 0.72, t) * (1.0 - SmoothStep(0.35, 0.55, m)));
        Blend(w, Tundra, 1.0 - SmoothStep(0.18, 0.32, t));
        double patch = _patch.Fbm(x * 0.0045, z * 0.0045, 4);
        Blend(w, Dirt, Math.Min(1.0, SmoothStep(0.30, 0.48, patch) * 0.8 + SmoothStep(0.10, 0.20, slope) * 0.6));
        Blend(w, Sand, SmoothStep(0.76, 0.88, t) * (1.0 - SmoothStep(0.25, 0.40, m)));
        Blend(w, Sand, 1.0 - SmoothStep(1.6, 3.4, h));
        Blend(w, Snow, Math.Max(1.0 - SmoothStep(0.06, 0.16, t), SmoothStep(115.0, 140.0, h)) * (1.0 - SmoothStep(0.35, 0.55, slope)));
        Blend(w, Rock, Math.Max(SmoothStep(0.20, 0.35, slope), SmoothStep(95.0, 125.0, h) * 0.7));
    }

    static void Blend(Span<float> w, int index, double amount)
    {
        float a = (float)Math.Clamp(amount, 0.0, 1.0);
        if (a <= 0f) return;
        for (int i = 0; i < w.Length; i++) w[i] *= 1f - a;
        w[index] += a;
    }

    /// <summary>Trees per 4 m grid cell (0..1). Outside forests trees gather in groves.</summary>
    public float TreeDensity(double x, double z, ReadOnlySpan<float> w, float h, float slope)
    {
        if (h < 1.8f) return 0f;
        float grove = (float)SmoothStep(0.0, 0.32, _grove.Fbm(x * 0.0065, z * 0.0065, 3));
        float open = w[Grass] * 0.2f + w[DryGrass] * 0.06f + w[Tundra] * 0.1f + w[Dirt] * 0.04f;
        float d = w[Forest] * (0.6f + 0.3f * grove) + open * grove;
        d *= 1f - (float)SmoothStep(0.15, 0.30, slope);
        return d * (1f - w[Snow]) * (1f - w[Rock]) * (1f - w[Sand]);
    }

    /// <summary>
    /// Rocks per 8 m grid cell (0..1). <paramref name="slope"/> (1 - normal.y, 0.13): none on cliff
    /// faces too steep to walk, where nobody could mine them.
    /// </summary>
    public static float RockDensity(ReadOnlySpan<float> w, float h, float slope = 0f)
    {
        if (h < -0.5f) return 0f;
        float d = 0.012f + w[Rock] * 0.3f + w[Dirt] * 0.03f + w[Tundra] * 0.04f + w[Snow] * 0.02f;
        return d * (1f - (float)SmoothStep(0.30, 0.42, slope));
    }

    /// <summary>Slope (1 - normal.y) from central differences over <paramref name="step"/> metres.</summary>
    public float SlopeAt(double x, double z, double step = 2.0)
    {
        float hl = Height(x - step, z), hr = Height(x + step, z);
        float hd = Height(x, z - step), hu = Height(x, z + step);
        double nx = hl - hr, ny = 2.0 * step, nz = hd - hu;
        return (float)(1.0 - ny / Math.Sqrt(nx * nx + ny * ny + nz * nz));
    }

    public string BiomeName(double x, double z)
    {
        float h = Height(x, z);
        if (h < -0.4f) return h < -12f ? "Tiefer Ozean" : "Küstengewässer";
        float slope = SlopeAt(x, z);
        Climate(x, z, h, out float t, out float m);
        Span<float> w = stackalloc float[MaterialCount];
        Materials(x, z, h, slope, t, m, w);
        int best = 0;
        for (int i = 1; i < MaterialCount; i++) if (w[i] > w[best]) best = i;
        return best switch
        {
            Forest => "Wald",
            DryGrass => "Steppe",
            Sand => h < 4f ? "Strand" : "Wüste",
            Rock => "Gebirge",
            Snow => "Schneefeld",
            Dirt => "Offener Boden",
            Tundra => "Tundra",
            _ => "Grasland",
        };
    }

    /// <summary>Spiral search from the centre for flat land a little above sea level.</summary>
    public (double X, double Z) FindSpawn()
    {
        double limit = _halfMin - _edgeWidth;
        for (double r = 0; r < limit; r += 48.0)
        {
            int samples = Math.Max(1, (int)(Math.PI * 2.0 * r / 48.0));
            double phase = (Seed & 0xFFFF) / 65535.0 * Math.PI * 2.0;
            for (int i = 0; i < samples; i++)
            {
                double a = phase + i * Math.PI * 2.0 / samples;
                double x = Math.Round(Math.Cos(a) * r), z = Math.Round(Math.Sin(a) * r);
                float h = Height(x, z);
                if (h < 4f || h > 32f) continue;
                if (SlopeAt(x, z, 4.0) > 0.06f) continue;
                return (x, z);
            }
        }
        return (0, 0);
    }

    public static double SmoothStep(double edge0, double edge1, double x)
    {
        double t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}
