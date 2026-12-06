using System;

namespace ModularSandbox.Game;

// 0.34 (agent E): ore veins in the ground: iron ore OR coal (never both at one place), deterministic from world seed +
// position. The world is cut into square cells of CellSize m; each cell holds at most one vein (a round deposit around a
// slightly shifted centre: full share on a small plateau, falling to 0 at VeinRadius) of one kind with a peak share of
// MinShare..MaxShare. Every 2×2 block of cells holds at least one iron and one coal deposit, so from ANY point both kinds
// lie within 50 m (the block's cells are at most ~45 m away). A mine (buildings.json "mine": "veins": true) brings the
// vein's share of its loads as iron ore or coal instead of its normal yield; the ore loads are spread evenly over the
// mine's loads (IsVeinLoad: at 20 % exactly every fifth load). The build menu shows "Eisen: 31 %" / "Kohle: 24 %" /
// "Kein Erz" while a mine is being placed, the map has the layer "Erz" (rust red iron, near-black coal), the mine's
// window repeats it. Iron ore is smelted in the furnace into iron bars (recipe.iron_bar, Industrie research and level-3
// upgrades need them); coal is a long-burning furnace fuel. Pure rules (Godot-free, CoreTests).
// Stable API (0.35, agent Z calls it at cliff points): VeinRules.At(seed, x, z) -> (VeinKind Kind, double Share);
// IronRules.Share(seed, x, z) = the iron share there (0 on coal or nothing).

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
    /// <summary>Lowest peak share of a deposit (its centre); its edge falls to 0.</summary>
    public const double MinShare = 0.10;
    /// <summary>Size of a cell (m): one deposit at most per cell; 2×2 cells hold iron and coal.</summary>
    public const double CellSize = 16;
    /// <summary>Radius of a deposit (m): full share within <see cref="Plateau"/>, 0 from here on.</summary>
    public const double VeinRadius = 6;
    public const double Plateau = 2.5;
    /// <summary>How far the deposit's centre may lie off the cell's centre (m, each axis).</summary>
    public const double Jitter = 2;

    /// <summary>
    /// The vein at (x, z) in a world of <paramref name="seed"/>: kind and share (0..MaxShare, whole percent);
    /// (None, 0) where nothing lies. Deterministic on every machine (integer hashing).
    /// </summary>
    public static (VeinKind Kind, double Share) At(int seed, double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) return (VeinKind.None, 0);
        long cx = (long)Math.Floor(x / CellSize), cz = (long)Math.Floor(z / CellSize);
        var (kind, peak, ox, oz) = Cell(seed, cx, cz);
        if (kind == VeinKind.None) return (VeinKind.None, 0);
        double dx = x - ((cx + 0.5) * CellSize + ox), dz = z - ((cz + 0.5) * CellSize + oz);
        double d = Math.Sqrt(dx * dx + dz * dz);
        if (d >= VeinRadius) return (VeinKind.None, 0);
        double t = d <= Plateau ? 1 : 1 - (d - Plateau) / (VeinRadius - Plateau);
        t = t * t * (3 - 2 * t);
        double share = Math.Round(peak * t * 100) / 100;
        return share <= 0 ? (VeinKind.None, 0) : (kind, share);
    }

    /// <summary>The deposit of one cell: kind, peak share, centre offset from the cell centre.</summary>
    static (VeinKind Kind, double Peak, double OX, double OZ) Cell(int seed, long cx, long cz)
    {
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

    /// <summary>Map colour strength 0..1 of a share (the layer "Erz").</summary>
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
