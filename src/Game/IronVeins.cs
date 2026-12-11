using System;

namespace ModularSandbox.Game;

// 0.34 (agent E): ore veins in the ground: iron ore OR coal (never both at one place), deterministic from world seed +
// position. A mine (buildings.json "mine": "veins": true) brings the vein's share of its loads as iron ore or coal
// instead of its normal yield; the ore loads are spread evenly over the mine's loads (IsVeinLoad: at 20 % exactly every
// fifth load). The build menu shows "Eisen: 31 %" / "Kohle: 24 %" / "Kein Erz" while a mine is being placed, the map has
// the layer "Erz" (rust red iron, near-black coal), the mine's window repeats it. Iron ore is smelted in the furnace into
// iron bars (recipe.iron_bar, Industrie research and level-3 upgrades need them); coal is a long-burning furnace fuel.
// 0.36 (playtest: "wie eine Noise-Funktion, nicht kleine runde Punkte im Grid"): the deposits are smooth, irregular
// patches of seed noise instead of one round dot per 16 m cell. Domain-warped gradient noise gives a richness field
// (patches of ~20–60 m, 0–35 %) and a slow kind field (iron where it is positive, coal where it is negative; the
// richness dips where the kind changes, so iron and coal patches never touch). The 50 m promise stays exact: the
// world is cut into blocks of 16 m; a block counts as served when sample points (every 8 m) within 50 m of all of it
// carry iron and coal of 10 % or more. Groups of 2 × 2 blocks with a block not served get one small extra patch per
// missing kind between the sample points (about 2 % of the groups; it never changes another block's check). Cached.
// A mine keeps the vein it was placed on (Building.Ore / OreShare); mines of saves before 0.36 keep the share of the
// 0.34 dots (Legacy034, stored when the world is loaded: GameAuthority.KeepOldMineVeins). Pure rules (Godot-free, CoreTests).
// Stable API: VeinRules.At(seed, x, z) -> (VeinKind Kind, double Share); IronRules.Share(seed, x, z) = the iron share there.

/// <summary>What lies in the ground at a place.</summary>
public enum VeinKind
{
    None = 0,
    Iron = 1,
    Coal = 2,
}

/// <summary>Ore veins (iron or coal): kind and share by world seed and position, texts, the mine's ore loads.</summary>
public static class VeinRules
{
    public const string Coal = "item.coal";
    /// <summary>Highest share of a mine's loads that are ore (the richest deposits).</summary>
    public const double MaxShare = 0.35;
    /// <summary>The share promised within 50 m of every place for both kinds (and the lowest peak of a repair patch).</summary>
    public const double MinShare = 0.10;
    /// <summary>0.36: size of a check block (m): iron and coal of <see cref="MinShare"/> or more lie within 50 m of all of it.</summary>
    public const double Block = 16;
    /// <summary>0.36: a group of 2 × 2 blocks shares its repairs (one patch per kind at most).</summary>
    public const double Group = 2 * Block;
    /// <summary>0.36: distance of the sample points (m; 2 × 2 per block).</summary>
    const double Sample = 8;
    /// <summary>0.36: radius of a repair patch (m) before its ragged edge (×0.8..1.2): below 5.66 m, the distance to the nearest sample point.</summary>
    const double RepairRadius = 4.5;
    const double RepairReach = 5.5;
    /// <summary>0.36 noise: wavelengths (m) of the richness and kind fields, warp strength (m) and the patch threshold.</summary>
    const double PatchScale = 34, KindScale = 45, WarpScale = 50, WarpAmp = 16, Threshold = -0.02, Ramp = 0.24, KindGap = 0.08;

    /// <summary>
    /// The vein at (x, z) in a world of <paramref name="seed"/>: kind and share (0..MaxShare, whole percent);
    /// (None, 0) where nothing lies. Deterministic on every machine (integer hashing). Thread-safe.
    /// </summary>
    public static (VeinKind Kind, double Share) At(int seed, double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) return (VeinKind.None, 0);
        var v = Noise(seed, x, z);
        long bx = (long)Math.Floor(x / Group), bz = (long)Math.Floor(z / Group);
        double fx = x - bx * Group, fz = z - bz * Group;
        int i0 = fx < RepairReach ? -1 : 0, i1 = fx > Group - RepairReach ? 1 : 0;
        int j0 = fz < RepairReach ? -1 : 0, j1 = fz > Group - RepairReach ? 1 : 0;
        double best = 0;
        for (int j = j0; j <= j1; j++)
        for (int i = i0; i <= i1; i++)
            foreach (var p in Repairs(seed, bx + i, bz + j))
            {
                double dx = x - p.X, dz = z - p.Z, d = Math.Sqrt(dx * dx + dz * dz);
                double r = RepairRadius * (1 + 0.2 * Math.Clamp(Perlin(seed, 0xE1, x / 4.0, z / 4.0) * 1.6, -1, 1));
                if (d >= r) continue;
                double t = 1 - d / r; // 1 in the middle
                double s = Round(p.Peak * Smooth(0, 0.55, t));
                if (s <= 0 || t <= best) continue; // its frayed rim leaves the noise as it is
                best = t;
                v = (p.Kind, v.Kind == p.Kind ? Math.Max(s, v.Share) : s);
            }
        return v;
    }

    /// <summary>0.36: the noise patches alone (no repairs): kind and share at (x, z).</summary>
    static (VeinKind Kind, double Share) Noise(int seed, double x, double z)
    {
        // Domain warp: the patches bend and fray instead of forming blobs on a lattice.
        double wx = x + WarpAmp * Fbm(seed, 0xA1, x / WarpScale, z / WarpScale, 2);
        double wz = z + WarpAmp * Fbm(seed, 0xA2, x / WarpScale, z / WarpScale, 2);
        double kind = Fbm(seed, 0xB3, wx / KindScale, wz / KindScale, 2);
        double rich = Fbm(seed, 0xC5, wx / PatchScale, wz / PatchScale, 3);
        rich -= 0.25 * (1 - Smooth(0, KindGap, Math.Abs(kind)));
        // A seam of bare rock (about 2 m) where iron turns into coal: the share is 0 where the kind field is near 0.
        double share = Round(MaxShare * Smooth(Threshold, Threshold + Ramp, rich) * Smooth(0.03, 0.05, Math.Abs(kind)));
        if (share <= 0) return (VeinKind.None, 0);
        return (kind >= 0 ? VeinKind.Iron : VeinKind.Coal, share);
    }

    readonly record struct Patch(double X, double Z, VeinKind Kind, double Peak);

    static readonly Patch[] NoPatch = Array.Empty<Patch>();
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, long, long), Patch[]> _repairs = new();

    /// <summary>Sample lattice offsets (in samples, from a block's first sample) whose points lie close enough, nearest first.</summary>
    static readonly (int I, int J)[] Around = BuildAround();

    static (int I, int J)[] BuildAround()
    {
        // A sample s counts for block B when every point of B lies within 50 m of s (its farthest corner).
        const double reach = 50;
        var list = new System.Collections.Generic.List<(int, int, double)>();
        int r = (int)Math.Ceiling(reach / Sample) + 2;
        for (int j = -r; j <= r; j++)
        for (int i = -r; i <= r; i++)
        {
            double sx = Sample * 0.5 + i * Sample, sz = Sample * 0.5 + j * Sample; // relative to the block's corner
            double fx = Math.Max(Math.Abs(sx), Math.Abs(sx - Block)), fz = Math.Max(Math.Abs(sz), Math.Abs(sz - Block));
            double far = Math.Sqrt(fx * fx + fz * fz);
            if (far <= reach) list.Add((i, j, (sx - Block / 2) * (sx - Block / 2) + (sz - Block / 2) * (sz - Block / 2)));
        }
        list.Sort((a, b) => a.Item3.CompareTo(b.Item3));
        return list.ConvertAll(t => (t.Item1, t.Item2)).ToArray();
    }

    /// <summary>0.36 (tests): how many repair patches the 2 × 2 blocks of group (gx, gz) got (0 = their noise is enough).</summary>
    public static int RepairCount(int seed, long gx, long gz) => Repairs(seed, gx, gz).Length;

    /// <summary>0.36: which kinds block (bx, bz) misses: no sample close enough for all of it (50 m) carries it with MinShare or more.</summary>
    static (bool Iron, bool Coal) Missing(int seed, long bx, long bz)
    {
        const int n = (int)(Block / Sample);
        long si = bx * n, sj = bz * n; // the block's first sample on the global lattice
        bool iron = false, coal = false;
        foreach (var (i, j) in Around)
        {
            var (k, s) = Noise(seed, SampleX(si + i), SampleX(sj + j));
            if (s < MinShare) continue;
            iron |= k == VeinKind.Iron;
            coal |= k == VeinKind.Coal;
            if (iron && coal) break;
        }
        return (!iron, !coal);
    }

    /// <summary>
    /// 0.36: the repair patches of group (gx, gz) (2 × 2 blocks, <see cref="Group"/> m): one small patch per kind that one of
    /// its blocks misses (<see cref="Missing"/>), iron in the group's middle, coal there or in the middle of its west edge.
    /// Both points lie between the sample points (5.7 m from the nearest), so a repair never changes another block's check,
    /// and at most 36 m from every point of the group.
    /// </summary>
    static Patch[] Repairs(int seed, long gx, long gz)
    {
        var key = (seed, gx, gz);
        if (_repairs.TryGetValue(key, out var hit)) return hit;
        bool iron = false, coal = false;
        for (int j = 0; j < 2; j++)
        for (int i = 0; i < 2; i++)
        {
            var m = Missing(seed, gx * 2 + i, gz * 2 + j);
            iron |= m.Iron;
            coal |= m.Coal;
        }
        Patch[] result = NoPatch;
        if (iron || coal)
        {
            var list = new System.Collections.Generic.List<Patch>(2);
            double cx = gx * Group + Group / 2, cz = gz * Group + Group / 2;
            if (iron) list.Add(new Patch(cx, cz, VeinKind.Iron, Round(MinShare + 0.02 + 0.10 * Unit(Hash(seed, gx, gz, 0x6E)))));
            if (coal) list.Add(new Patch(iron ? gx * Group : cx, cz, VeinKind.Coal, Round(MinShare + 0.02 + 0.10 * Unit(Hash(seed, gx, gz, 0x6F)))));
            result = list.ToArray();
        }
        if (_repairs.Count > 200_000) _repairs.Clear(); // bounded: the map of a big world touches many blocks
        _repairs[key] = result;
        return result;
    }

    /// <summary>World coordinate of sample number <paramref name="i"/> of the global lattice.</summary>
    static double SampleX(long i) => Sample * 0.5 + i * Sample;

    static double Round(double share) => Math.Round(share * 100) / 100;

    static double Smooth(double a, double b, double v)
    {
        double t = Math.Clamp((v - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // ---------------------------------------------------------------- gradient noise

    static readonly double[] GradX = new double[16], GradZ = new double[16];

    static VeinRules()
    {
        for (int i = 0; i < 16; i++)
        {
            double a = (i + 0.5) * Math.PI * 2 / 16;
            GradX[i] = Math.Cos(a);
            GradZ[i] = Math.Sin(a);
        }
    }

    /// <summary>2D gradient noise (about −0.7..0.7), smooth, integer-hashed lattice.</summary>
    static double Perlin(int seed, ulong salt, double x, double z)
    {
        double fx0 = Math.Floor(x), fz0 = Math.Floor(z);
        long ix = (long)fx0, iz = (long)fz0;
        double fx = x - fx0, fz = z - fz0;
        double u = fx * fx * fx * (fx * (fx * 6 - 15) + 10), v = fz * fz * fz * (fz * (fz * 6 - 15) + 10);
        double G(long gx, long gz, double dx, double dz)
        {
            int g = (int)(Hash(seed, gx, gz, salt) & 15);
            return GradX[g] * dx + GradZ[g] * dz;
        }
        double a = G(ix, iz, fx, fz), b = G(ix + 1, iz, fx - 1, fz);
        double c = G(ix, iz + 1, fx, fz - 1), d = G(ix + 1, iz + 1, fx - 1, fz - 1);
        double ab = a + (b - a) * u, cd = c + (d - c) * u;
        return ab + (cd - ab) * v;
    }

    /// <summary>Octaves of <see cref="Perlin"/>, normalised to about −0.7..0.7.</summary>
    static double Fbm(int seed, ulong salt, double x, double z, int octaves)
    {
        double sum = 0, amp = 1, norm = 0;
        for (int o = 0; o < octaves; o++)
        {
            sum += Perlin(seed, salt + (ulong)o * 0x101, x, z) * amp;
            norm += amp;
            amp *= 0.5;
            x = x * 2.03 + 17.1;
            z = z * 2.03 - 9.7;
        }
        return sum / norm;
    }

    // ---------------------------------------------------------------- 0.34 dots (old mines)

    /// <summary>
    /// The 0.34/0.35 vein rule (one round deposit per 16 m cell; 2×2 cells hold iron and coal): only for mines of saves
    /// from before 0.36, so they keep the share they were built on.
    /// </summary>
    public static (VeinKind Kind, double Share) Legacy034(int seed, double x, double z)
    {
        const double CellSize = 16, VeinRadius = 6, Plateau = 2.5;
        if (!double.IsFinite(x) || !double.IsFinite(z)) return (VeinKind.None, 0);
        long cx = (long)Math.Floor(x / CellSize), cz = (long)Math.Floor(z / CellSize);
        var (kind, peak, ox, oz) = LegacyCell(seed, cx, cz);
        if (kind == VeinKind.None) return (VeinKind.None, 0);
        double dx = x - ((cx + 0.5) * CellSize + ox), dz = z - ((cz + 0.5) * CellSize + oz);
        double d = Math.Sqrt(dx * dx + dz * dz);
        if (d >= VeinRadius) return (VeinKind.None, 0);
        double t = d <= Plateau ? 1 : 1 - (d - Plateau) / (VeinRadius - Plateau);
        t = t * t * (3 - 2 * t);
        double share = Math.Round(peak * t * 100) / 100;
        return share <= 0 ? (VeinKind.None, 0) : (kind, share);
    }

    static (VeinKind Kind, double Peak, double OX, double OZ) LegacyCell(int seed, long cx, long cz)
    {
        const double Jitter = 2;
        long bx = FloorDiv(cx, 2), bz = FloorDiv(cz, 2);
        int index = (int)((cx - bx * 2) + (cz - bz * 2) * 2); // 0..3 inside the 2×2 block
        ulong hb = Hash(seed, bx, bz, 0x51);
        int iron = (int)(hb % 4), coal = (iron + 1 + (int)(hb / 4 % 3)) % 4; // two different cells of the block
        ulong hc = Hash(seed, cx, cz, 0x7A);
        VeinKind kind = index == iron ? VeinKind.Iron : index == coal ? VeinKind.Coal
            : (hc % 10) switch { < 4 => VeinKind.None, < 7 => VeinKind.Iron, _ => VeinKind.Coal };
        double u = Unit(Hash(seed, cx, cz, 0x33));
        double peak = Math.Round((MinShare + (MaxShare - MinShare) * u * u) * 100) / 100; // most deposits modest, a few rich
        double ox = (Unit(Hash(seed, cx, cz, 0x91)) * 2 - 1) * Jitter, oz = (Unit(Hash(seed, cx, cz, 0xC4)) * 2 - 1) * Jitter;
        return (kind, peak, ox, oz);
    }

    /// <summary>Stockpile item a mine brings for this kind (null = none).</summary>
    public static string ItemOf(VeinKind kind) => kind switch
    {
        VeinKind.Iron => IronRules.Ore,
        VeinKind.Coal => Coal,
        _ => null,
    };

    /// <summary>German name of the kind ("Eisen", "Kohle").</summary>
    public static string NameOf(VeinKind kind) => kind switch
    {
        VeinKind.Iron => "Eisen",
        VeinKind.Coal => "Kohle",
        _ => "Erz",
    };

    /// <summary>The share as whole percent (18).</summary>
    public static int Percent(double share) => (int)Math.Round(Math.Clamp(share, 0, 1) * 100);

    /// <summary>"Eisen: 31 %", "Kohle: 24 %" or "Kein Erz" (the build menu).</summary>
    public static string Text(VeinKind kind, double share) =>
        kind == VeinKind.None || Percent(share) <= 0 ? "Kein Erz" : $"{NameOf(kind)}: {Percent(share)} %";

    public static string Text((VeinKind Kind, double Share) vein) => Text(vein.Kind, vein.Share);

    /// <summary>The line in the mine's window.</summary>
    public static string MineText(VeinKind kind, double share) =>
        kind == VeinKind.None || Percent(share) <= 0
            ? "Kein Erz hier – die Mine fördert nur Stein"
            : $"{Text(kind, share)} der Ladungen sind {(kind == VeinKind.Iron ? "Eisenerz" : "Kohle")}, der Rest Stein";

    public static string MineText((VeinKind Kind, double Share) vein) => MineText(vein.Kind, vein.Share);

    /// <summary>
    /// True if load number <paramref name="load"/> (0, 1, 2 … counted per mine) is ore at this share: the ore loads are
    /// spread evenly, so after n loads exactly floor(n × share) were ore.
    /// </summary>
    public static bool IsVeinLoad(double share, long load)
    {
        if (!(share > 0) || load < 0) return false;
        share = Math.Min(1, share);
        return Math.Floor((load + 1) * share + 1e-9) > Math.Floor(load * share + 1e-9);
    }

    /// <summary>Map colour strength 0..1 of a share (the layer "Erz"; 0.36: patches fade out towards their rims).</summary>
    public static float MapStrength(double share) => (float)Math.Clamp(share / MaxShare, 0, 1);

    // ---------------------------------------------------------------- hashing

    static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    static double Unit(ulong h) => (h >> 11) / (double)(1UL << 53);

    static ulong Hash(int seed, long x, long z, ulong salt)
    {
        ulong h = (ulong)x * 0x9E3779B97F4A7C15UL ^ (ulong)z * 0xC2B2AE3D27D4EB4FUL ^ (ulong)(uint)seed * 0x165667B19E3779F9UL ^ salt * 0xD6E8FEB86659FD93UL;
        h ^= h >> 33;
        h *= 0xFF51AFD7ED558CCDUL;
        h ^= h >> 33;
        h *= 0xC4CEB9FE1A85EC53UL;
        h ^= h >> 33;
        return h;
    }
}

/// <summary>Iron: item ids and the iron share of a place (a thin wrapper of <see cref="VeinRules"/>).</summary>
public static class IronRules
{
    public const string Ore = "item.iron_ore";
    public const string Bar = "item.iron_bar";
    /// <summary>Highest share of a mine's loads that are ore.</summary>
    public const double MaxShare = VeinRules.MaxShare;

    /// <summary>The iron share (0..MaxShare, whole percent) at (x, z); 0 on coal or where nothing lies.</summary>
    public static double Share(int seed, double x, double z)
    {
        var (kind, share) = VeinRules.At(seed, x, z);
        return kind == VeinKind.Iron ? share : 0;
    }

    public static int Percent(double share) => VeinRules.Percent(share);

    /// <summary>"Eisen: 18 %".</summary>
    public static string ShareText(double share) => VeinRules.Text(VeinKind.Iron, share);

    public static bool IsVeinLoad(double share, long load) => VeinRules.IsVeinLoad(share, load);
}
