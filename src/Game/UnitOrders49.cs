using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49 order queue: one order a unit carries out after its current one (Unit.Queue; Shift + right click). The spot, node
/// and target are worked out for the unit when the order is given. Never changed in place.
/// </summary>
public sealed record QueuedOrder
{
    [JsonPropertyName("o")] public UnitOrder Order { get; init; }
    [JsonPropertyName("x")] public double X { get; init; }
    [JsonPropertyName("z")] public double Z { get; init; }
    /// <summary>Gather: the tree or rock.</summary>
    [JsonPropertyName("n"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ResourceId? Node { get; init; }
    /// <summary>Build: building; Haul: pile; Attack: unit.</summary>
    [JsonPropertyName("t"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Target { get; init; }
    /// <summary>Build: a workplace to work at or a tower to climb (nothing comes after it), not a site to build.</summary>
    [JsonPropertyName("w"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Stays { get; init; }
}

/// <summary>0.49: numbers and texts of the order queue and of "Stopp".</summary>
public static class QueueRules
{
    /// <summary>Most orders that wait behind the current one.</summary>
    public const int Max = 8;

    public static readonly string TextFull = $"Mehr als {Max} weitere Ziele kann sich niemand merken";
    public const string TextStays = "Danach kommt nichts mehr – das letzte Ziel ist ein Arbeitsplatz";
    public const string TextTooMany = "So viele Einheiten auf einmal hören nicht auf einen Befehl";

    public static int Count(Unit u) => u?.Queue?.Length ?? 0;

    /// <summary>What the panel says about the waiting orders of a unit (null = none).</summary>
    public static string Text(Unit u) => Count(u) switch
    {
        0 => null,
        1 => "danach 1 weiteres Ziel",
        var n => $"danach {n} weitere Ziele",
    };

    /// <summary>Where the unit will be when everything it was told is done (its current goal, or the last waiting order).</summary>
    public static (double X, double Z) LastSpot(Unit u) =>
        u.Queue is { Length: > 0 } q ? (q[^1].X, q[^1].Z) : u.Order == UnitOrder.Move ? (u.GoalX, u.GoalZ) : (u.X, u.Z);
}

/// <summary>
/// 0.49 formation of a move order: a block of rows that faces the walking direction, swordsmen in front, then archers, then
/// workers, siege engines last. Every unit gets the place that lies on its side of the group, so the ways do not cross.
/// </summary>
public static class Formation
{
    /// <summary>Metres between two units.</summary>
    public const double Gap = 1.1;
    /// <summary>Shorter ways do not turn the block (the last direction would jump about).</summary>
    public const double MinTurn = 3;

    /// <summary>Row a unit prefers: 0 = front.</summary>
    public static int Rank(Unit u) => MilitaryRules.IsSiege(u) || FlightRules.Flies(u) ? 3 : !MilitaryRules.IsSoldier(u) ? 2 : MilitaryRules.Get(u.Kind)?.Ranged == true ? 1 : 0;

    /// <summary>The place of every unit around (x, z), in the order of <paramref name="units"/>; <paramref name="from"/> = where each comes from.</summary>
    public static (double X, double Z)[] Places(IReadOnlyList<Unit> units, Func<Unit, (double X, double Z)> from, double x, double z)
    {
        int n = units.Count;
        var places = new (double, double)[n];
        if (n == 0) return places;
        if (n == 1)
        {
            places[0] = (x, z);
            return places;
        }
        var at = units.Select(from).ToArray();
        double fx = x - at.Average(p => p.X), fz = z - at.Average(p => p.Z), len = Math.Sqrt(fx * fx + fz * fz);
        (fx, fz) = len < MinTurn ? (0, -1) : (fx / len, fz / len);
        double sx = -fz, sz = fx; // to the right of the walking direction
        int side = (int)Math.Ceiling(Math.Sqrt(n)), rows = (n + side - 1) / side;
        var order = Enumerable.Range(0, n).OrderBy(i => Rank(units[i])).ThenByDescending(i => at[i].X * fx + at[i].Z * fz).ThenBy(i => units[i].Id).ToArray();
        for (int r = 0; r < rows; r++)
        {
            var row = order.Skip(r * side).Take(side).OrderBy(i => at[i].X * sx + at[i].Z * sz).ThenBy(i => units[i].Id).ToArray();
            double ahead = ((rows - 1) * 0.5 - r) * Gap;
            for (int c = 0; c < row.Length; c++)
            {
                double aside = (c - (row.Length - 1) * 0.5) * Gap;
                places[row[c]] = (x + fx * ahead + sx * aside, z + fz * ahead + sz * aside);
            }
        }
        return places;
    }
}
