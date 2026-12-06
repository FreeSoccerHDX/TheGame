using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

// Mine (0.13): a tunnel in a rock face. Workers employed there (job board, "workerSlots", job category
// "stone") walk to the portal and go inside: hidden (UnitActivity.Inside, not drawn, not selectable,
// no path, no separation, no sync), they slowly mine the items of the "mine" table of buildings.json.
// When a worker's load is full (carry capacity incl. research) he comes out, carries it to the nearest
// drop-off (town centre, storehouse), deposits (rests when the store is full, 0.12 rules), walks back
// and goes in again. Godot-free (also compiled into CoreTests); the authority side lives in
// src/Net/GameAuthority.Mine.cs, the counter above the mine in src/World/MineView.cs.

/// <summary>One product of a mine: item and how many one worker mines per game minute.</summary>
public sealed class MineYield
{
    public string Item { get; set; }
    public double PerMinute { get; set; }
}

/// <summary>The "mine" block of a building definition (buildings.json).</summary>
public sealed class MineDef
{
    /// <summary>What the workers mine; one item per trip, picked by the weights (PerMinute) of the table.</summary>
    public List<MineYield> Produces { get; set; }
    /// <summary>Placement: at least <see cref="MinRocks"/> rock nodes within this distance of the footprint …</summary>
    public double RockRange { get; set; } = 12;
    public int MinRocks { get; set; } = 1;
    /// <summary>… or ground rising by at least <see cref="MinRise"/> m within this distance (a slope or cliff).</summary>
    public double SlopeRange { get; set; } = 10;
    public double MinRise { get; set; } = 3;
    /// <summary>0.34: the mine taps the ore vein under it (VeinRules.At at the mine: iron ore or coal); that share of the loads is ore.</summary>
    public bool Veins { get; set; }
}

/// <summary>Ids, numbers and texts of the mine.</summary>
public static class MineRules
{
    public const string Mine = "building.mine";
    public const string Stone = "item.stone";
    public const string TextNeedsRock = "Die Mine muss an Felsen oder an einem Berghang stehen";
    /// <summary>The portal: workers stand this far in front of the footprint when they go in or come out.</summary>
    public const double PortalGap = 0.45;

    public static bool IsMine(BuildingDef def) => def?.Mine != null;

    /// <summary>"3 Arbeiter drinnen" (null for none).</summary>
    public static string InsideText(int n) => n <= 0 ? null : $"{n} Arbeiter drinnen";

    /// <summary>Direction of the front (the portal) of a building turned by <paramref name="rotation"/> quarter turns (model front = −Z).</summary>
    public static (double X, double Z) Front(int rotation) => (((rotation % 4) + 4) % 4) switch
    {
        1 => (1, 0),
        2 => (0, 1),
        3 => (-1, 0),
        _ => (0, -1),
    };

    /// <summary>Where workers enter and leave the mine: in front of the portal.</summary>
    public static (double X, double Z) Portal(Building b, BuildingDef def)
    {
        var f = b.GetFootprint(def);
        var (dx, dz) = Front(b.Rotation);
        double half = dx != 0 ? f.W * 0.5 : f.D * 0.5;
        return (f.CenterX + dx * (half + PortalGap), f.CenterZ + dz * (half + PortalGap));
    }

    /// <summary>
    /// The item a worker mines on trip <paramref name="trip"/> (weighted by PerMinute, deterministic per
    /// worker and trip) and its rate per second; (null, 0) for an empty table.
    /// </summary>
    public static (string Item, double PerSecond) Pick(MineDef mine, long unitId, int trip)
    {
        var list = mine?.Produces;
        if (list == null || list.Count == 0) return (null, 0);
        double sum = 0;
        foreach (var y in list)
            if (y != null && !string.IsNullOrEmpty(y.Item) && y.PerMinute > 0) sum += y.PerMinute;
        if (sum <= 0) return (null, 0);
        ulong h = (ulong)unitId * 0x9E3779B97F4A7C15UL ^ (ulong)(trip + 1) * 0xBF58476D1CE4E5B9UL;
        h ^= h >> 29;
        double r = (h >> 11) / (double)(1UL << 53) * sum;
        foreach (var y in list)
        {
            if (y == null || string.IsNullOrEmpty(y.Item) || y.PerMinute <= 0) continue;
            if (r < y.PerMinute) return (y.Item, y.PerMinute / 60.0);
            r -= y.PerMinute;
        }
        var last = list.FindLast(y => y != null && !string.IsNullOrEmpty(y.Item) && y.PerMinute > 0);
        return (last.Item, last.PerMinute / 60.0);
    }

    /// <summary>0.34: the vein (kind, share 0..VeinRules.MaxShare) of a mine def placed with this footprint in a world of <paramref name="seed"/>; (None, 0) for mines without veins.</summary>
    public static (VeinKind Kind, double Share) Vein(MineDef mine, int seed, Footprint f) =>
        mine?.Veins == true ? VeinRules.At(seed, f.CenterX, f.CenterZ) : (VeinKind.None, 0);

    /// <summary>
    /// 0.34: the item of a mine's load number <paramref name="load"/>: the vein's ore (iron ore or coal) for the evenly
    /// spread share of loads (<see cref="VeinRules.IsVeinLoad"/>), else <paramref name="picked"/> (the table's pick).
    /// </summary>
    public static string WithVein(MineDef mine, (VeinKind Kind, double Share) vein, long load, string picked) =>
        picked != null && mine?.Veins == true && VeinRules.ItemOf(vein.Kind) is { } ore && VeinRules.IsVeinLoad(vein.Share, load) ? ore : picked;

    /// <summary>
    /// The placement rule (data-driven, "mine" block): enough present rock nodes near the footprint, or the
    /// ground rises by MinRise within SlopeRange (mountain side, cliff). <paramref name="rocks"/> = positions of
    /// present rocks around (null = unknown, only the slope counts); <paramref name="groundAt"/> null = no
    /// terrain (tests): then only the rocks count, and without both nothing is checked.
    /// </summary>
    public static string PlacementProblem(BuildingDef def, Footprint f, Func<double, double, float> groundAt, IEnumerable<(double X, double Z)> rocks)
    {
        var m = def?.Mine;
        if (m == null || (groundAt == null && rocks == null)) return null;
        if (rocks != null)
        {
            int n = 0;
            foreach (var (x, z) in rocks)
                if (f.DistanceTo(x, z) <= m.RockRange && ++n >= Math.Max(1, m.MinRocks)) return null;
        }
        if (groundAt != null && Rise(f, groundAt, m.SlopeRange) >= m.MinRise) return null;
        return TextNeedsRock;
    }

    /// <summary>How far the ground rises above the footprint centre within <paramref name="range"/> m of the footprint (rings of 2 m).</summary>
    public static double Rise(Footprint f, Func<double, double, float> groundAt, double range)
    {
        float baseH = groundAt(f.CenterX, f.CenterZ);
        if (!float.IsFinite(baseH)) return 0;
        double best = 0;
        for (double r = 1; r <= range + 1e-9; r += 2)
        {
            int steps = Math.Max(12, (int)(r * 4));
            for (int i = 0; i < steps; i++)
            {
                double a = i * Math.PI * 2 / steps;
                double x = f.CenterX + Math.Sin(a) * (f.W * 0.5 + r), z = f.CenterZ - Math.Cos(a) * (f.D * 0.5 + r);
                float h = groundAt(x, z);
                if (float.IsFinite(h)) best = Math.Max(best, h - baseH);
            }
        }
        return best;
    }
}
