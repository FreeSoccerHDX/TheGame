using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

// 0.38 real caves: the 3D shape of a cave around its room layout (CaveGenerator.cs). Deterministic from the layout and
// the cave's seed (CaveSite.Seed), the same in every process and after every load; nothing of it is saved or sent.
//
// - A signed distance field S over the instance region (metres; positive on the floor cells = distance to the rock,
//   negative in the rock = distance to the floor), slightly blurred so corners are round.
// - The rock as a density field (Density: > 0 open air, < 0 rock): the walls stand at S = -off, where off is 3D noise.
//   Up to BodyTop (3 m above the floor) the walls always stay in the rock (off 0.15..0.55 m behind the cell edge), so
//   nobody walking on the floor cells can touch or clip into them; above that they lean in and out (overhangs up to
//   0.5 m over the floor). The ceiling height follows S: low in the corridors (about 4 m), domed halls in the big
//   rooms (up to 7.5 m), with noise; it never comes below BodyTop + 0.6 m over the floor cells (jumps fit).
//   An open shaft above the exit (the daylight and the rope ladder of the exit).
// - The floor stays the terrain (CaveWorld.TryHeight): flat with gentle bumps (Bump, +-0.14 m, grade below 0.2) and
//   flat up to GroundFlat m into the rock, so the rendered floor runs under the uneven walls without a seam.
// - Collision: the rock cells (CaveWorld.WallAt / PushOut: units and the hero slide along them) and the big
//   stalagmites (Pillars). The visible walls lie 0.15..0.55 m behind the cell edges at body height.
// - The walking line: the shortest cell paths from the exit to every room centre and the chest (Path); decoration and
//   pillars keep away from it (CaveDecor.cs).
// The mesh of the walls and ceiling is CaveMesher.cs; the decoration CaveDecor.cs.

/// <summary>0.38: the 3D shape of one cave (see the file header). Immutable after construction; thread-safe to read.</summary>
public sealed class CaveShape
{
    /// <summary>Grid spacing of the distance field and the mesh (m).</summary>
    public const float Res = 0.5f;
    /// <summary>Nothing of the rock comes lower than this over the floor cells (m above the floor: head of a jumping hero).</summary>
    public const float BodyTop = 3.0f;
    /// <summary>Ceiling height range (m above the floor): corridors near the minimum, big rooms up to the maximum.</summary>
    public const float MinCeiling = 4.0f, MaxCeiling = 7.4f;
    /// <summary>Vertical range of the mesh (m relative to the floor); the walls reach below the floor (hidden by it).</summary>
    public const float Bottom = -1.0f, Top = 10.5f;
    /// <summary>Radius of the daylight shaft above the exit (m).</summary>
    public const float ShaftRadius = 1.7f;
    /// <summary>The ground (CaveWorld.TryHeight) stays at floor height up to GroundFlat m into the rock and reaches the wall top at GroundRock m.</summary>
    public const double GroundFlat = 1.0, GroundRock = 2.0;
    /// <summary>Largest floor bump (m, either way).</summary>
    public const float BumpHeight = 0.14f;
    /// <summary>Distance field cap (m).</summary>
    const float Cap = 6f;

    public CaveSite Site { get; }
    public int Seed { get; }
    /// <summary>Nodes of the distance field (local coordinates: x - OriginX, z - OriginZ; node i at i * Res).</summary>
    public int Nx { get; }
    public int Nz { get; }
    readonly float[] _s;
    /// <summary>Local position of the exit (shaft centre).</summary>
    public float ExitX { get; }
    public float ExitZ { get; }
    /// <summary>The walking line: segments between cell centres (local metres) from the exit to every room and the chest.</summary>
    public IReadOnlyList<(float X0, float Z0, float X1, float Z1)> Path => _path;
    readonly List<(float X0, float Z0, float X1, float Z1)> _path = new();
    readonly Dictionary<int, List<int>> _pathByCell = new();
    /// <summary>Big stalagmites that block (local x, z, radius); units and the hero go round them.</summary>
    public IReadOnlyList<(double X, double Z, double R)> Pillars => _pillars;
    readonly List<(double X, double Z, double R)> _pillars = new();
    readonly List<CaveDeco> _pillarDeco = new();

    public CaveShape(CaveSite site)
    {
        Site = site;
        Seed = site.Seed;
        Nx = (int)Math.Round(site.SizeX / Res) + 1;
        Nz = (int)Math.Round(site.SizeZ / Res) + 1;
        _s = BuildDistance();
        var (ex, ez) = site.ExitPos;
        ExitX = (float)(ex - site.OriginX);
        ExitZ = (float)(ez - site.OriginZ);
        BuildPath();
        BuildPillars();
    }

    // ---------------------------------------------------------------- distance field

    float[] BuildDistance()
    {
        var lay = Site.Layout;
        int cell = Site.Cell, margin = Site.Margin;
        var raw = new float[Nx * Nz];
        int r = (int)Math.Ceiling(Cap / cell) + 1;
        for (int k = 0; k < Nz; k++)
        for (int i = 0; i < Nx; i++)
        {
            double x = i * Res, z = k * Res;
            // The cell of the node (nodes on a cell edge belong to the cell above; the sign then comes from the box distance).
            int cx = (int)Math.Floor(x / cell) - margin, cz = (int)Math.Floor(z / cell) - margin;
            bool floor = lay.IsFloor(cx, cz);
            double best = Cap;
            for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
            {
                int ox = cx + dx, oz = cz + dz;
                if (lay.IsFloor(ox, oz) == floor) continue;
                double x0 = (ox + margin) * cell, z0 = (oz + margin) * cell;
                double qx = Math.Max(Math.Max(x0 - x, 0), x - (x0 + cell)), qz = Math.Max(Math.Max(z0 - z, 0), z - (z0 + cell));
                double d = Math.Sqrt(qx * qx + qz * qz);
                if (d < best) best = d;
            }
            raw[k * Nx + i] = (float)(floor ? best : -best);
        }
        // A light blur rounds the corners of the rock (the cell grid must not show).
        var s = new float[Nx * Nz];
        for (int k = 0; k < Nz; k++)
        for (int i = 0; i < Nx; i++)
        {
            float sum = 0f, w = 0f;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int a = Math.Clamp(i + dx, 0, Nx - 1), b = Math.Clamp(k + dz, 0, Nz - 1);
                float wt = dx == 0 && dz == 0 ? 4f : dx == 0 || dz == 0 ? 2f : 1f;
                sum += raw[b * Nx + a] * wt;
                w += wt;
            }
            s[k * Nx + i] = sum / w;
        }
        return s;
    }

    /// <summary>Signed distance to the rock at a local position (bilinear; positive on the floor cells).</summary>
    public float S(float lx, float lz)
    {
        float fx = lx / Res, fz = lz / Res;
        int i = (int)MathF.Floor(fx), k = (int)MathF.Floor(fz);
        if (i < 0 || k < 0 || i >= Nx - 1 || k >= Nz - 1) return -Cap;
        float tx = fx - i, tz = fz - k;
        int o = k * Nx + i;
        float a = _s[o] + (_s[o + 1] - _s[o]) * tx;
        float b = _s[o + Nx] + (_s[o + Nx + 1] - _s[o + Nx]) * tx;
        return a + (b - a) * tz;
    }

    // ---------------------------------------------------------------- the rock

    /// <summary>Ceiling height above the floor at a local position (before the 3D roughness).</summary>
    public float CeilingHeight(float lx, float lz)
    {
        float s = S(lx, lz);
        float h = MinCeiling + (MaxCeiling - MinCeiling) * Smooth(1.2f, 5.5f, s)
                  + 0.5f * CaveNoise.Noise2(lx * 0.13f, lz * 0.13f, Seed + 11) + 0.2f * CaveNoise.Noise2(lx * 0.41f, lz * 0.41f, Seed + 12);
        return MathF.Max(h, BodyTop + 0.6f);
    }

    /// <summary>
    /// The rock at a local position, <paramref name="y"/> m above the floor level (Site.Floor): above 0 open air, below 0
    /// rock. Continuous; the mesh is its zero surface.
    /// </summary>
    public float Density(float lx, float y, float lz)
    {
        float s = S(lx, lz);
        float shaft = -10f;
        if (y > 2.4f)
        {
            float dx = lx - ExitX, dz = lz - ExitZ;
            float r2 = dx * dx + dz * dz;
            if (r2 < 9f) shaft = ShaftRadius - MathF.Sqrt(r2);
        }
        if (s < -3f && shaft < -1f) return s + 1.5f; // deep rock
        float r1 = CaveNoise.Noise3(lx * 0.33f, y * 0.42f, lz * 0.33f, Seed);
        float r2n = CaveNoise.Noise3(lx * 0.95f + 31f, y * 1.1f, lz * 0.95f - 17f, Seed + 1);
        float rough = 0.72f * r1 + 0.28f * r2n;
        float u = Math.Clamp(rough * 0.5f + 0.5f, 0f, 1f);
        float low = 0.15f + 0.4f * u;     // body height: 0.15..0.55 m into the rock
        float high = -0.5f + 1.35f * u;   // above: overhangs up to 0.5 m over the floor, niches up to 0.85 m deep
        float t = Smooth(BodyTop, BodyTop + 1.0f, y);
        float wall = s + low + (high - low) * t;
        float ceil = CeilingHeight(lx, lz) - y + 0.4f * rough * Smooth(BodyTop + 0.2f, BodyTop + 0.9f, y);
        float f = SMin(wall, ceil, 0.7f);
        if (shaft > -1f) f = SMax(f, shaft + 0.12f * rough, 0.5f);
        return f;
    }

    /// <summary>Gradient direction of the density (points into the open air; normalised).</summary>
    public (float X, float Y, float Z) Normal(float lx, float y, float lz)
    {
        const float e = 0.12f;
        float gx = Density(lx + e, y, lz) - Density(lx - e, y, lz);
        float gy = Density(lx, y + e, lz) - Density(lx, y - e, lz);
        float gz = Density(lx, y, lz + e) - Density(lx, y, lz - e);
        float len = MathF.Sqrt(gx * gx + gy * gy + gz * gz);
        return len < 1e-6f ? (0f, 1f, 0f) : (gx / len, gy / len, gz / len);
    }

    /// <summary>Height of the rock above a local floor point (m above the floor level; the ceiling seen from below), or Top if open.</summary>
    public float CeilingAt(float lx, float lz)
    {
        float y = 0.5f, prev = 0.5f;
        if (Density(lx, y, lz) <= 0f) return y;
        while (y < Top)
        {
            prev = y;
            y += 0.2f;
            if (Density(lx, y, lz) <= 0f)
            {
                float a = prev, b = y;
                for (int i = 0; i < 8; i++)
                {
                    float m = (a + b) * 0.5f;
                    if (Density(lx, m, lz) > 0f) a = m;
                    else b = m;
                }
                return (a + b) * 0.5f;
            }
        }
        return Top;
    }

    /// <summary>Floor bump (m) at a local position: gentle (grade below 0.2), the same for the ground and the decoration.</summary>
    public static float Bump(int seed, float lx, float lz) =>
        BumpHeight * (0.72f * CaveNoise.Noise2(lx * 0.22f, lz * 0.22f, seed + 21) + 0.28f * CaveNoise.Noise2(lx * 0.55f, lz * 0.55f, seed + 22));

    public float Bump(float lx, float lz) => Bump(Seed, lx, lz);

    // ---------------------------------------------------------------- walking line

    void BuildPath()
    {
        var lay = Site.Layout;
        int w = lay.Width, d = lay.Depth;
        int sx = (int)Math.Floor(lay.Exit.X), sz = (int)Math.Floor(lay.Exit.Z);
        if (!lay.IsFloor(sx, sz)) return;
        var parent = new int[w * d];
        Array.Fill(parent, -2);
        var q = new Queue<int>();
        parent[sz * w + sx] = -1;
        q.Enqueue(sz * w + sx);
        while (q.Count > 0)
        {
            int c = q.Dequeue(), cx = c % w, cz = c / w;
            foreach (var (dx, dz) in Steps)
            {
                int nx = cx + dx, nz = cz + dz;
                if (!lay.IsFloor(nx, nz) || parent[nz * w + nx] != -2) continue;
                parent[nz * w + nx] = c;
                q.Enqueue(nz * w + nx);
            }
        }
        var targets = new List<(double X, double Z)>();
        foreach (var r in lay.Rooms) targets.Add((r.CenterX, r.CenterZ));
        targets.Add(lay.Chest);
        var seen = new HashSet<long>();
        foreach (var (tx, tz) in targets)
        {
            int c = (int)Math.Floor(tz) * w + (int)Math.Floor(tx);
            if (c < 0 || c >= parent.Length || parent[c] == -2) continue;
            while (parent[c] >= 0)
            {
                int p = parent[c];
                long key = (long)Math.Min(c, p) * w * d + Math.Max(c, p);
                if (!seen.Add(key)) break; // the rest of the way back is known already
                AddSegment(c, p, w);
                c = p;
            }
        }
        // The exit itself (its cell is the root).
        AddSegment(sz * w + sx, sz * w + sx, w);
    }

    static readonly (int X, int Z)[] Steps = { (0, -1), (1, 0), (-1, 0), (0, 1) };

    void AddSegment(int a, int b, int w)
    {
        int cell = Site.Cell, m = Site.Margin;
        float ax = ((a % w) + m + 0.5f) * cell, az = ((a / w) + m + 0.5f) * cell;
        float bx = ((b % w) + m + 0.5f) * cell, bz = ((b / w) + m + 0.5f) * cell;
        int index = _path.Count;
        _path.Add((ax, az, bx, bz));
        foreach (int c in new[] { a, b })
        {
            if (!_pathByCell.TryGetValue(c, out var list)) _pathByCell[c] = list = new List<int>();
            if (!list.Contains(index)) list.Add(index);
        }
    }

    /// <summary>Distance (m) from a local position to the walking line (capped at 8 m).</summary>
    public float PathDistance(float lx, float lz)
    {
        var lay = Site.Layout;
        int cx = (int)MathF.Floor(lx / Site.Cell) - Site.Margin, cz = (int)MathF.Floor(lz / Site.Cell) - Site.Margin;
        int r = (int)Math.Ceiling(8.0 / Site.Cell);
        float best = 8f;
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            int ox = cx + dx, oz = cz + dz;
            if (ox < 0 || oz < 0 || ox >= lay.Width || oz >= lay.Depth) continue;
            if (!_pathByCell.TryGetValue(oz * lay.Width + ox, out var list)) continue;
            foreach (int i in list)
            {
                var (x0, z0, x1, z1) = _path[i];
                float d = SegmentDistance(lx, lz, x0, z0, x1, z1);
                if (d < best) best = d;
            }
        }
        return best;
    }

    static float SegmentDistance(float px, float pz, float x0, float z0, float x1, float z1)
    {
        float vx = x1 - x0, vz = z1 - z0, len2 = vx * vx + vz * vz;
        float t = len2 < 1e-9f ? 0f : Math.Clamp(((px - x0) * vx + (pz - z0) * vz) / len2, 0f, 1f);
        float dx = px - (x0 + vx * t), dz = pz - (z0 + vz * t);
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    // ---------------------------------------------------------------- pillars

    /// <summary>Things the pillars keep away from (local metres): spawns, torches, chest, exit.</summary>
    public List<(float X, float Z)> KeepFree()
    {
        var lay = Site.Layout;
        var list = new List<(float, float)>();
        void Add(double cx, double cz)
        {
            var (x, z) = Site.World(cx, cz);
            list.Add(((float)(x - Site.OriginX), (float)(z - Site.OriginZ)));
        }
        foreach (var s in lay.Spawns) Add(s.X, s.Z);
        foreach (var (x, z) in lay.Torches) Add(x, z);
        Add(lay.Chest.X, lay.Chest.Z);
        Add(lay.Exit.X, lay.Exit.Z);
        return list;
    }

    void BuildPillars()
    {
        var lay = Site.Layout;
        var free = KeepFree();
        var rng = new Random(unchecked(Seed * 13 + 77));
        for (int ri = 0; ri < lay.Rooms.Count; ri++)
        {
            var room = lay.Rooms[ri];
            if (room.W < 5 || room.D < 5) continue;
            int want = rng.Next(0, ri == lay.BossRoom ? 4 : 3);
            int placed = 0;
            for (int attempt = 0; attempt < 30 && placed < want; attempt++)
            {
                var (wx, wz) = Site.World(room.X + rng.NextDouble() * room.W, room.Z + rng.NextDouble() * room.D);
                float lx = (float)(wx - Site.OriginX), lz = (float)(wz - Site.OriginZ);
                double r = 0.32 + rng.NextDouble() * 0.2;
                float s = S(lx, lz);
                if (s < 1.0f + r || s > 3.2f) continue;
                if (PathDistance(lx, lz) < 2.4f + r) continue;
                bool ok = true;
                foreach (var (fx, fz) in free)
                    if ((fx - lx) * (fx - lx) + (fz - lz) * (fz - lz) < 2.2f * 2.2f) ok = false;
                foreach (var (px, pz, pr) in _pillars)
                    if ((px - lx) * (px - lx) + (pz - lz) * (pz - lz) < 9.0) ok = false;
                if (!ok) continue;
                _pillars.Add((lx, lz, r));
                float height = 1.4f + (float)rng.NextDouble() * 1.4f;
                _pillarDeco.Add(new CaveDeco(CaveDecoKind.Pillar, lx, Bump(lx, lz) - 0.05f, lz, (float)r * 1.15f, (float)(rng.NextDouble() * Math.PI * 2), 0f, height, (byte)rng.Next(4)));
                placed++;
            }
        }
    }

    /// <summary>The pillars as decoration (CaveDecor adds them to its list).</summary>
    internal IReadOnlyList<CaveDeco> PillarDeco => _pillarDeco;

    CaveDecor _decor;
    readonly object _decorLock = new();

    /// <summary>The decoration (built on first use; CaveDecor.cs).</summary>
    public CaveDecor Decor
    {
        get
        {
            if (_decor != null) return _decor;
            lock (_decorLock) return _decor ??= new CaveDecor(this);
        }
    }

    // ---------------------------------------------------------------- helpers

    public static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>Smooth minimum (polynomial, blend width k).</summary>
    public static float SMin(float a, float b, float k)
    {
        float h = MathF.Max(k - MathF.Abs(a - b), 0f) / k;
        return MathF.Min(a, b) - h * h * k * 0.25f;
    }

    public static float SMax(float a, float b, float k) => -SMin(-a, -b, k);
}

/// <summary>0.38: deterministic value noise for the caves (no Godot; the same in every process).</summary>
public static class CaveNoise
{
    static uint Hash(int x, int y, int z, int seed)
    {
        uint h = unchecked((uint)seed * 0x9E3779B1u ^ (uint)x * 0x85EBCA77u ^ (uint)y * 0xC2B2AE3Du ^ (uint)z * 0x27D4EB2Fu);
        h ^= h >> 15;
        h = unchecked(h * 0x2C1B3C6Du);
        h ^= h >> 12;
        h = unchecked(h * 0x297A2D39u);
        h ^= h >> 15;
        return h;
    }

    static float Rand(int x, int y, int z, int seed) => Hash(x, y, z, seed) * (2f / 4294967295f) - 1f;

    static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

    /// <summary>3D value noise in [-1, 1].</summary>
    public static float Noise3(float x, float y, float z, int seed)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y), z0 = (int)MathF.Floor(z);
        float tx = Fade(x - x0), ty = Fade(y - y0), tz = Fade(z - z0);
        float c000 = Rand(x0, y0, z0, seed), c100 = Rand(x0 + 1, y0, z0, seed);
        float c010 = Rand(x0, y0 + 1, z0, seed), c110 = Rand(x0 + 1, y0 + 1, z0, seed);
        float c001 = Rand(x0, y0, z0 + 1, seed), c101 = Rand(x0 + 1, y0, z0 + 1, seed);
        float c011 = Rand(x0, y0 + 1, z0 + 1, seed), c111 = Rand(x0 + 1, y0 + 1, z0 + 1, seed);
        float a = c000 + (c100 - c000) * tx, b = c010 + (c110 - c010) * tx;
        float c = c001 + (c101 - c001) * tx, d = c011 + (c111 - c011) * tx;
        float e = a + (b - a) * ty, f = c + (d - c) * ty;
        return e + (f - e) * tz;
    }

    /// <summary>2D value noise in [-1, 1].</summary>
    public static float Noise2(float x, float z, int seed)
    {
        int x0 = (int)MathF.Floor(x), z0 = (int)MathF.Floor(z);
        float tx = Fade(x - x0), tz = Fade(z - z0);
        float a = Rand(x0, 0, z0, seed), b = Rand(x0 + 1, 0, z0, seed);
        float c = Rand(x0, 0, z0 + 1, seed), d = Rand(x0 + 1, 0, z0 + 1, seed);
        float e = a + (b - a) * tx, f = c + (d - c) * tx;
        return e + (f - e) * tz;
    }

    /// <summary>A deterministic random value in [0, 1) for integer coordinates.</summary>
    public static float Unit(int x, int z, int seed) => Hash(x, 7, z, seed) / 4294967296f;
}
