using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.44 (plan43, package A): the numbers that change with the age come from data/ages.json instead of the code, so later
// versions add ages by data only. Fields of an age (all optional; an age without one keeps the value of the age before it,
// the first age the default):
//   threat         raid points the age adds to a colony's economic worth (ThreatRules.EconomyWorth; default 0)
//   raidArchers    raids on a colony in this age bring archers (ThreatRules.Plan; default false)
//   storeSeconds   seconds per item a worker needs at the town centre (StoreRules.SecondsPerItem; default 0.5)
//   upgradeLevel2 / upgradeLevel3  materials of a building upgrade to level 2 / 3 for building types of this age
//                  (UpgradeRules.Cost; the iron bars of level 3 are part of the list; default none)
// An age index past the last age uses the last age. Godot-free (also compiled into tools/CoreTests).

public sealed partial class AgeDef
{
    /// <summary>0.44: raid points this age adds to a colony's economic worth (null = as the age before).</summary>
    public double? Threat { get; set; }
    /// <summary>0.44: raids on a colony in this age bring archers (null = as the age before).</summary>
    public bool? RaidArchers { get; set; }
    /// <summary>0.45: some of these archers carry crossbows (null = as the age before).</summary>
    public bool? RaidCrossbows { get; set; }
    /// <summary>0.46: most Panzerbanditen and drones in one raid on a colony in this age (null = as the age before).</summary>
    public int? RaidIronclads { get; set; }
    public int? RaidDrones { get; set; }
    /// <summary>0.46: most points and attackers of one raid in this age (null = as the age before; none = "raids" of enemies.json).</summary>
    public double? RaidMaxPoints { get; set; }
    public int? RaidMaxUnits { get; set; }
    /// <summary>0.49: most directions a big raid comes from (null = as the age before; none = 1).</summary>
    public int? RaidSides { get; set; }
    /// <summary>0.44: seconds per item a worker needs at the town centre (null = as the age before).</summary>
    public double? StoreSeconds { get; set; }
    /// <summary>0.44: materials of a building upgrade to level 2 of building types of this age (null = as the age before).</summary>
    public List<BuildCost> UpgradeLevel2 { get; set; }
    /// <summary>0.44: materials of a building upgrade to level 3 (iron bars included; null = as the age before).</summary>
    public List<BuildCost> UpgradeLevel3 { get; set; }
}

/// <summary>The values of an age from data/ages.json (inherited from the age before when an age leaves them out).</summary>
public static partial class AgeRules
{
    public const double DefaultStoreSeconds = 0.5;

    /// <summary>The age at <paramref name="age"/> or the nearest one before it that sets the value; null = none does.</summary>
    static AgeDef Find(int age, Func<AgeDef, bool> sets)
    {
        var ages = TechDatabase.Ages;
        for (int i = Math.Min(Math.Max(0, age), ages.Count - 1); i >= 0; i--)
            if (sets(ages[i])) return ages[i];
        return null;
    }

    /// <summary>Raid points the age adds to a colony's economic worth.</summary>
    public static double Threat(int age) => Find(age, a => a.Threat != null)?.Threat ?? 0;

    /// <summary>Do raids on a colony in this age bring archers?</summary>
    public static bool RaidArchers(int age) => Find(age, a => a.RaidArchers != null)?.RaidArchers ?? false;

    /// <summary>0.45: do raids on a colony in this age bring crossbowmen?</summary>
    public static bool RaidCrossbows(int age) => Find(age, a => a.RaidCrossbows != null)?.RaidCrossbows ?? false;

    /// <summary>0.46: most Panzerbanditen and drones in one raid on a colony in this age.</summary>
    public static int RaidIronclads(int age) => Math.Max(0, Find(age, a => a.RaidIronclads != null)?.RaidIronclads ?? 0);
    public static int RaidDrones(int age) => Math.Max(0, Find(age, a => a.RaidDrones != null)?.RaidDrones ?? 0);

    /// <summary>0.46: most points and attackers of one raid in this age.</summary>
    public static double RaidMaxPoints(int age, RaidRules r) => Find(age, a => a.RaidMaxPoints != null)?.RaidMaxPoints ?? r.MaxPoints;
    public static int RaidMaxUnits(int age, RaidRules r) => Find(age, a => a.RaidMaxUnits != null)?.RaidMaxUnits ?? r.MaxUnits;
    /// <summary>0.49: most directions a big raid on a colony in this age comes from.</summary>
    public static int RaidSides(int age) => Math.Max(1, Find(age, a => a.RaidSides != null)?.RaidSides ?? 1);

    /// <summary>Seconds per item a worker needs at the town centre in this age.</summary>
    public static double StoreSeconds(int age) => Find(age, a => a.StoreSeconds != null)?.StoreSeconds ?? DefaultStoreSeconds;

    /// <summary>Materials of a building upgrade to <paramref name="toLevel"/> (2, else 3) of a building type of this age (a fresh list).</summary>
    public static List<BuildCost> UpgradeCost(int age, int toLevel)
    {
        Func<AgeDef, List<BuildCost>> pick = toLevel <= 2 ? a => a.UpgradeLevel2 : a => a.UpgradeLevel3;
        var list = Find(age, a => pick(a) != null) is { } def ? pick(def) : null;
        return (list ?? new List<BuildCost>()).Where(c => c.Amount > 0).Select(c => new BuildCost { Item = c.Item, Amount = c.Amount }).ToList();
    }

    /// <summary>Age index of a building type (its "age" in buildings.json; none or unknown = the first age).</summary>
    public static int BuildingAge(BuildingDef def) => Math.Max(0, TechDatabase.AgeIndex(def?.Age));

    /// <summary>Called by the age loader: drops invalid values (reported), so a broken field falls back to the age before.</summary>
    public static void Normalize(AgeDef a, List<string> warnings)
    {
        if (a.Threat is { } t && !(t >= 0 && double.IsFinite(t)))
        {
            warnings.Add($"{a.Id}: threat {t} invalid, using the age before");
            a.Threat = null;
        }
        if (a.StoreSeconds is { } s && !(s > 0 && double.IsFinite(s)))
        {
            warnings.Add($"{a.Id}: storeSeconds {s} invalid, using the age before");
            a.StoreSeconds = null;
        }
        a.UpgradeLevel2 = CleanCost(a.Id, "upgradeLevel2", a.UpgradeLevel2, warnings);
        a.UpgradeLevel3 = CleanCost(a.Id, "upgradeLevel3", a.UpgradeLevel3, warnings);
        NormalizePopulation45(a, warnings); // 0.45 (Population45.cs)
    }

    static List<BuildCost> CleanCost(string id, string field, List<BuildCost> list, List<string> warnings)
    {
        if (list == null) return null;
        var clean = new List<BuildCost>();
        foreach (var c in list)
        {
            if (c == null || string.IsNullOrWhiteSpace(c.Item) || c.Amount <= 0)
            {
                warnings.Add($"{id}: {field} entry without item or amount skipped");
                continue;
            }
            clean.Add(new BuildCost { Item = c.Item.Trim(), Amount = c.Amount });
        }
        return clean;
    }
}

/// <summary>
/// 0.44: the lasting threat line of the town centre window ("Bedrohung: mittel (Bewohner)", like the raid warning of 0.43),
/// computed by the authority and sent to the clan (ThreatEvent, GameAuthority.Threat44.cs).
/// </summary>
public static class ThreatStatusRules
{
    public const string TextPeaceful = "Bedrohung: keine (friedliche Welt)";
    public const string TextNone = "Bedrohung: keine";
    public const string TextSmall = "noch zu klein für Überfälle";

    /// <summary>The line for a colony: level and main reason; a note while the colony is still too small to be raided.</summary>
    public static string Text(ColonyFacts c, EnemyMode mode)
    {
        if (!CombatRules.Aggressive(mode)) return TextPeaceful;
        if (ThreatRules.Budget(c, mode) <= 0) return TextNone;
        string text = Combat43Rules.Text(c, mode);
        return ThreatRules.Established(c, mode) ? text : $"{text} · {TextSmall}";
    }
}
