using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>A ready-made set of worker rules with one switch in the window "Arbeiterregeln".</summary>
public sealed record RulePreset(string Key, string Name, string Info, WorkerRule[] Rules);

/// <summary>
/// 0.54: ready-made worker rules. They are ordinary rules in the team's list (saved and synced like the player's own): a preset
/// is on while all its rules are in the list. They stand in front of the player's own rules, so those win (a later rule wins).
/// Godot-free (CoreTests).
/// </summary>
public static class RulePresets
{
    public const string Balance = "balance", Spare = "spare", WinterStock = "winter", AlarmKey = "alarm";

    static WorkerRule Priority(string subject, int below, bool percent, string category) => new()
    {
        Subject = subject, Below = true, Amount = below, Percent = percent,
        Action = IntelligenceRules.ActionPriority, Category = category, Value = JobRules.VeryHigh,
    };

    static WorkerRule Autumn(string category) => new()
    {
        Subject = IntelligenceRules.Season, Param = SeasonRules.Autumn.ToString(), Below = false, Amount = 0,
        Action = IntelligenceRules.ActionPriority, Category = category, Value = JobRules.VeryHigh,
    };

    static WorkerRule Pause(string item, string building) => new()
    {
        Subject = item, Below = true, Percent = true, Amount = 10, Action = IntelligenceRules.ActionPause, Building = building,
    };

    public static readonly RulePreset[] All =
    {
        new(Balance, "Vorräte ausgleichen", "Holz oder Stein unter 25 %, Nahrung unter 100: sehr hohe Priorität", new[]
        {
            Priority(SmeltRules.Wood, 25, true, "wood"), Priority(Stone, 25, true, "stone"), Priority(VillageRules.Food, 100, false, "food"),
        }),
        new(Spare, "Rohstoffe schonen", "Unter 10 % Holz pausieren Sägewerk und Köhlerei, unter 10 % Stein die Ziegelei", new[]
        {
            Pause(SmeltRules.Wood, Sawmill), Pause(SmeltRules.Wood, SmeltRules.Kiln), Pause(Stone, Brickworks),
        }),
        new(WinterStock, "Wintervorrat", "Im Herbst sehr hohe Priorität für Nahrung und Holz", new[] { Autumn("food"), Autumn("wood") }),
        new(AlarmKey, "Alarm bei Feinden", "Feinde im Dorf: Arbeiter gehen in Deckung, nach 10 s Ruhe wieder an die Arbeit", new[]
        {
            new WorkerRule { Subject = IntelligenceRules.Enemies, Below = false, Amount = 0, Action = IntelligenceRules.ActionAlarm },
        }),
    };

    const string Stone = "item.stone", Sawmill = "building.sawmill", Brickworks = "building.brickworks";

    /// <summary>The rules as the authority stores them (cleaned; a building a mod removed is left out).</summary>
    static List<WorkerRule> RulesOf(RulePreset p) => p.Rules.Select(IntelligenceRules.Clean).Where(r => r != null).ToList();

    public static RulePreset Get(string key) => All.FirstOrDefault(p => p.Key == key);

    public static bool IsOn(RulePreset p, IReadOnlyList<WorkerRule> rules)
    {
        var own = RulesOf(p);
        return rules != null && own.Count > 0 && own.All(r => rules.Any(r.SameAs));
    }

    /// <summary>Per rule of the list: it belongs to a preset that is on (the window shows the switch instead of a row).</summary>
    public static bool[] Hidden(IReadOnlyList<WorkerRule> rules)
    {
        var hidden = new bool[rules.Count];
        foreach (var p in All)
            if (IsOn(p, rules))
                foreach (var r in RulesOf(p))
                    for (int i = 0; i < rules.Count; i++)
                        if (!hidden[i] && r.SameAs(rules[i]))
                        {
                            hidden[i] = true;
                            break;
                        }
        return hidden;
    }

    /// <summary>A preset that is on has a rule that holds right now.</summary>
    public static bool IsActive(RulePreset p, WorkerRulesData d)
    {
        var own = RulesOf(p);
        for (int i = 0; i < d.Rules.Count; i++)
            if (d.IsActive(i) && own.Any(r => r.SameAs(d.Rules[i]))) return true;
        return false;
    }

    /// <summary>The new list after switching a preset; the player's own rules stay as they are.</summary>
    public static List<WorkerRule> Switch(RulePreset p, IReadOnlyList<WorkerRule> rules, bool on)
    {
        var list = rules.Select(r => r.Clone()).ToList();
        foreach (var r in RulesOf(p))
        {
            int at = list.FindIndex(r.SameAs);
            if (at >= 0) list.RemoveAt(at);
        }
        if (on) list.InsertRange(0, RulesOf(p));
        return list;
    }

    /// <summary>Rules the player made himself.</summary>
    public static int OwnCount(IReadOnlyList<WorkerRule> rules) => Hidden(rules).Count(h => !h);
}
