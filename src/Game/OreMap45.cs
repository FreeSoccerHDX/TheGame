using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.45 (plan43, package Q) ore map: "Kohle und Eisen von Anfang an sichtbar, alles andere erst nach Erkundung."
// Iron and coal (VeinRules) stay on the map layer "Erze" from the start; every client works them out from the seed.
// Rarer ores (for now gold: item.gold_nugget) lie as single deposits, at most one per chunk of ChunkSize m, seeded.
// Only the authority computes them: it keeps per clan the chunks its hero(es) and workers have seen (OreExplored,
// SeeRadius around each) and sends a clan's members only the deposits in that clan's explored chunks (OreMapEvent,
// GameAuthority.OreMap45.cs). Clients never compute rare deposits themselves. Pure rules (Godot-free, CoreTests).

/// <summary>One rare ore deposit: stockpile item (e.g. item.gold_nugget) and world position (metres).</summary>
public sealed record OreSpot(string Item, double X, double Z);

/// <summary>Rules of the ore map: which ores are always shown, where rare deposits lie, chunk keys.</summary>
public static class OreMapRules
{
    /// <summary>Edge length of an exploration chunk (m).</summary>
    public const double ChunkSize = 64;
    /// <summary>How far a hero or worker "sees" for the ore map (m; chunks touching that square count as explored).</summary>
    public const double SeeRadius = 40;
    /// <summary>Game seconds between two exploration scans of the authority.</summary>
    public const double ScanSeconds = 1;
    /// <summary>Gold: the only rare ore so far (caves and traders already have gold nuggets).</summary>
    public const string Gold = "item.gold_nugget";
    /// <summary>Chance (per mille) that a chunk holds a gold deposit.</summary>
    public const int GoldPerMille = 120;

    /// <summary>German map label of the layer.</summary>
    public const string LayerLabel = "Erze";

    /// <summary>True for the ores shown from the start (iron and coal, VeinRules); all others need exploring.</summary>
    public static bool AlwaysVisible(string item) => item == IronRules.Ore || item == VeinRules.Coal;

    /// <summary>German name of an ore item for the map ("Gold", "Eisen", "Kohle").</summary>
    public static string NameOf(string item) => item switch
    {
        Gold => "Gold",
        IronRules.Ore => "Eisen",
        VeinRules.Coal => "Kohle",
        _ => "Erz",
    };

    public static (long Cx, long Cz) ChunkOf(double x, double z) => ((long)Math.Floor(x / ChunkSize), (long)Math.Floor(z / ChunkSize));

    public static long Key(long cx, long cz) => unchecked((cx << 32) ^ (cz & 0xFFFFFFFFL));

    public static (long Cx, long Cz) FromKey(long key) => (key >> 32, (int)(key & 0xFFFFFFFFL));

    /// <summary>The chunks seen from (x, z): all touching the square of <see cref="SeeRadius"/> around it.</summary>
    public static IEnumerable<long> SeenFrom(double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) yield break;
        var (x0, z0) = ChunkOf(x - SeeRadius, z - SeeRadius);
        var (x1, z1) = ChunkOf(x + SeeRadius, z + SeeRadius);
        for (long cx = x0; cx <= x1; cx++)
            for (long cz = z0; cz <= z1; cz++)
                yield return Key(cx, cz);
    }

    /// <summary>The rare deposit of a chunk in a world of <paramref name="seed"/> (null = none). Deterministic.</summary>
    public static OreSpot DepositIn(int seed, long cx, long cz)
    {
        ulong h = Mix(unchecked((ulong)seed * 0x9E3779B97F4A7C15UL ^ (ulong)cx * 0xC2B2AE3D27D4EB4FUL ^ (ulong)cz * 0x165667B19E3779F9UL ^ 0x45));
        if ((int)(h % 1000) >= GoldPerMille) return null;
        double margin = 8, span = ChunkSize - 2 * margin;
        double fx = ((h >> 16) & 0xFFFF) / 65535.0, fz = ((h >> 32) & 0xFFFF) / 65535.0;
        return new OreSpot(Gold, Math.Round(cx * ChunkSize + margin + fx * span, 1), Math.Round(cz * ChunkSize + margin + fz * span, 1));
    }

    /// <summary>The deposits in a set of chunks (sorted by chunk key).</summary>
    public static List<OreSpot> DepositsIn(int seed, IEnumerable<long> chunks) => chunks.OrderBy(k => k)
        .Select(k => FromKey(k)).Select(c => DepositIn(seed, c.Cx, c.Cz)).Where(s => s != null).ToList();

    /// <summary>The nearest chunk with a deposit, searched outwards from (x, z) in rings (tests and tours; null = none in reach).</summary>
    public static OreSpot NearestDeposit(int seed, double x, double z, int maxRings = 12)
    {
        var (ox, oz) = ChunkOf(x, z);
        for (int r = 0; r <= maxRings; r++)
        {
            OreSpot best = null;
            double bestD = double.MaxValue;
            for (long cx = ox - r; cx <= ox + r; cx++)
                for (long cz = oz - r; cz <= oz + r; cz++)
                {
                    if (Math.Max(Math.Abs(cx - ox), Math.Abs(cz - oz)) != r) continue;
                    var s = DepositIn(seed, cx, cz);
                    if (s == null) continue;
                    double d = (s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z);
                    if (d < bestD) (best, bestD) = (s, d);
                }
            if (best != null) return best;
        }
        return null;
    }

    static ulong Mix(ulong z)
    {
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return z ^ (z >> 31);
    }
}

/// <summary>The explored chunks of every clan (kept by the authority only).</summary>
public sealed class OreExplored
{
    readonly Dictionary<int, HashSet<long>> _byTeam = new();
    readonly Dictionary<int, int> _version = new();

    /// <summary>Marks the chunks seen from (x, z) as explored by <paramref name="team"/>; returns how many were new.</summary>
    public int Reveal(int team, double x, double z)
    {
        if (!_byTeam.TryGetValue(team, out var set)) _byTeam[team] = set = new HashSet<long>();
        int added = 0;
        foreach (long k in OreMapRules.SeenFrom(x, z))
            if (set.Add(k)) added++;
        if (added > 0) _version[team] = _version.GetValueOrDefault(team) + 1;
        return added;
    }

    public bool IsExplored(int team, double x, double z)
    {
        var (cx, cz) = OreMapRules.ChunkOf(x, z);
        return _byTeam.TryGetValue(team, out var set) && set.Contains(OreMapRules.Key(cx, cz));
    }

    public int Count(int team) => _byTeam.TryGetValue(team, out var set) ? set.Count : 0;

    /// <summary>Grows each time the team's explored area grows (0 = nothing yet).</summary>
    public int Version(int team) => _version.GetValueOrDefault(team);

    public IEnumerable<long> Chunks(int team) => _byTeam.TryGetValue(team, out var set) ? set : Enumerable.Empty<long>();

    /// <summary>What the clan may see: the rare deposits in its explored chunks.</summary>
    public List<OreSpot> Visible(int seed, int team) => OreMapRules.DepositsIn(seed, Chunks(team));
}
