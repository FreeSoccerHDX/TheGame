using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Gnomeworks.Game;

// 0.49 raids (rules without Godot):
// - The cap of one raid grows with a large colony (LargeWorkers…) and with the mode ("Stark"); small colonies stay below
//   the cap anyway, so nothing changes for them.
// - From the age "raidSides" of ages.json on a big raid comes from several directions.
// - The texts of the raid banner (RaidHud) and the size of the wolf pack of the event "Wolfsspuren".

/// <summary>What the raid banner shows of one attack on the clan (RaidWarningEvent).</summary>
/// <param name="Seconds">World seconds until it arrives (0 = under way).</param>
/// <param name="Left">Attackers left of <paramref name="Total"/> (under way).</param>
/// <param name="Leaving">The attackers go home.</param>
/// <param name="Village">Name of the attacking village, or empty (bandits).</param>
public readonly record struct RaidBanner(double Seconds, int Left, int Total, bool Leaving, string Wind, string Size, string Village = "")
{
    public bool Announced => Seconds > 0;
    public bool Running => Seconds <= 0 && Total > 0 && Left > 0;
    public bool Active => Announced || Running;

    /// <summary>"Überfall aus Osten in 0:48", "Überfall: noch 3 von 5 Angreifern".</summary>
    public string Title()
    {
        int s = (int)Math.Ceiling(Math.Max(0, Seconds));
        string time = string.Create(CultureInfo.InvariantCulture, $"{s / 60}:{s % 60:00}");
        bool village = !string.IsNullOrEmpty(Village);
        if (Announced)
            return village ? $"„{Village}“ greift an in {time}" : $"Überfall aus {(string.IsNullOrEmpty(Wind) ? "der Nähe" : Wind)} in {time}";
        if (!Running) return "";
        if (Leaving) return Left == 1 ? "Der letzte Angreifer zieht ab" : $"Die Angreifer ziehen ab: noch {Left}";
        if (village) return Total == 1 ? $"„{Village}“ greift an: 1 Krieger" : $"„{Village}“ greift an: noch {Left} von {Total} Kriegern";
        return Total == 1 ? "Überfall: 1 Angreifer" : $"Überfall: noch {Left} von {Total} Angreifern";
    }

    /// <summary>The line below the title.</summary>
    public string Info()
    {
        if (Announced) return Upper(Size);
        return string.IsNullOrEmpty(Wind) || Leaving ? "" : $"Sie kamen aus {Wind}";
    }

    /// <summary>The line of the warning column when it is announced.</summary>
    public string Announcement() => string.IsNullOrEmpty(Village) ? WarningRules.TextRaid(Wind, Size) : $"„{Village}“ plant einen Angriff" + (string.IsNullOrEmpty(Size) ? "" : $" – {Size}");

    static string Upper(string t) => string.IsNullOrEmpty(t) ? "" : char.ToUpperInvariant(t[0]) + t[1..];
}

/// <summary>A further place where a part of a raid appears (TeamRaid.Sides).</summary>
public sealed class RaidSide
{
    public double X { get; set; }
    public double Z { get; set; }
    public bool Sea { get; set; }
}

public static partial class ThreatRules
{
    /// <summary>How much bigger a raid on a large colony may get (1 up to LargeWorkers residents, then slowly up to 1 + LargeShare).</summary>
    public static double SizeFactor(ColonyFacts c, RaidRules r = null)
    {
        r ??= Rules;
        return 1 + Math.Max(0, r.LargeShare) * Math.Clamp((c.Workers - r.LargeWorkers) / Math.Max(1.0, r.LargeSpan), 0, 1);
    }

    /// <summary>Most points of one raid on this colony: the age's cap, more for a large colony and in "Stark".</summary>
    public static double MaxPoints(ColonyFacts c, EnemyMode mode, RaidRules r = null)
    {
        r ??= Rules;
        return AgeRules.RaidMaxPoints(c.Age, r) * SizeFactor(c, r) * Math.Max(1, EnemyDatabase.Mode(mode).RaidFactor);
    }

    /// <summary>Most attackers of one raid on this colony; at most half of the enemies the world may hold (three quarters for the wonder's).</summary>
    public static int MaxUnits(ColonyFacts c, EnemyMode mode, RaidRules r = null, double factor = 1)
    {
        r ??= Rules;
        var m = EnemyDatabase.Mode(mode);
        int most = (int)Math.Round(AgeRules.RaidMaxUnits(c.Age, r) * SizeFactor(c, r) * Math.Max(1, m.RaidFactor) * factor);
        return Math.Clamp(most, 1, Math.Max(1, factor > 1 ? m.MaxEnemies * 3 / 4 : m.MaxEnemies / 2));
    }

    /// <summary>From how many directions this raid comes: only big raids in the late ages split up.</summary>
    public static int Sides(RaidPlan p, int age, RaidRules r = null)
    {
        r ??= Rules;
        int most = Math.Max(1, AgeRules.RaidSides(age));
        return p == null || p.Total < r.SideUnits * 2 ? 1 : Math.Clamp(p.Total / Math.Max(1, r.SideUnits), 1, most);
    }

    /// <summary>"Osten", "Osten und Süden", "Osten, Süden und Westen" (each once).</summary>
    public static string Winds(IEnumerable<string> winds)
    {
        var list = winds.Where(w => !string.IsNullOrEmpty(w)).Distinct().ToList();
        return list.Count <= 1 ? string.Join("", list) : string.Join(", ", list.Take(list.Count - 1)) + " und " + list[^1];
    }

    // ---------------------------------------------------------------- wolves of the events

    /// <summary>Most wolves of the event pack.</summary>
    public const int PackMin = 2, PackMax = 4;

    /// <summary>
    /// Wolves of the event pack a colony can take: grows with its economy, its soldiers and heroes with a real weapon.
    /// <paramref name="share"/> 1 = the whole pack, less = what gets through the fences (at least one wolf).
    /// </summary>
    public static int Pack(ColonyFacts c, int armedHeroes, double share = 1)
    {
        double worth = EconomyWorth(c) + DefenceWorth(c) * 0.35 + Math.Min(2, Math.Max(0, armedHeroes));
        int pack = Math.Clamp((int)Math.Floor(worth), PackMin, PackMax);
        return Math.Clamp((int)Math.Round(pack * Math.Clamp(share, 0, 1), MidpointRounding.AwayFromZero), 1, pack);
    }

    /// <summary>"ein Wolf", "3 Wölfe": some enemies of a kind in a sentence.</summary>
    public static string CountText(string kind, int n)
    {
        var k = EnemyDatabase.Get(kind);
        if (k == null) return $"{n}";
        return n == 1 ? k.One.Length > 0 ? char.ToLowerInvariant(k.One[0]) + k.One[1..] : $"1 {k.Name}" : $"{n} {(k.Plural.Length > 0 ? k.Plural : k.Name)}";
    }

    /// <summary>"Ein Höhlentroll greift an!" / "Wölfe greifen an!".</summary>
    public static string AttackText(EnemyKindDef kind, int count) =>
        count > 1 && kind.Plural.Length > 0 ? $"{kind.Plural} greifen an!" : $"{(kind.One.Length > 0 ? kind.One : "Ein " + kind.Name)} greift an!";
}
