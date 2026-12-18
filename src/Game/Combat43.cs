using System;
using System.Linq;

namespace Gnomeworks.Game;

// 0.43 combat fixes (player decisions in plan43): soldiers may fight foreign heroes in a war but hurt them less, a ruin
// loses only one upgrade step, and the "Bedrohung" line (rough threat level and its main reason). Godot-free: compiled
// into tools/CoreTests. The authority side is in GameAuthority.Combat43.cs.
public static class Combat43Rules
{
    /// <summary>Share of a soldier's blow a foreign hero takes (war with PvP on).</summary>
    public const float HeroDamageFactor = 0.5f;

    /// <summary>What a soldier's blow does to a hero.</summary>
    public static float HeroBlow(float blow) => Math.Max(0f, blow) * HeroDamageFactor;

    /// <summary>One upgrade step less (never below 0): what a ruin keeps of a level.</summary>
    public static int StepDown(int level) => Math.Max(0, level - 1);

    /// <summary>The rough threat level of a budget (points).</summary>
    public static string Level(double budget) =>
        budget <= 0 ? "keine" : budget < 2 ? "gering" : budget < 6 ? "mittel" : budget < 15 ? "hoch" : "sehr hoch";

    /// <summary>What attracts the raids most: "Bewohner", "Gebäude" or "Zeitalter", plus ", Verteidigung" when it adds to them.</summary>
    public static string Reason(ColonyFacts c, RaidRules r = null)
    {
        r ??= ThreatRules.Rules;
        var parts = new (string Name, double Points)[]
        {
            ("Bewohner", Math.Max(0, c.Workers) * r.WorkerPoints),
            ("Gebäude", Math.Max(0, c.Buildings) * r.BuildingPoints),
            ("Zeitalter", AgeRules.Threat(c.Age)), // 0.44: ages.json
        };
        string top = parts.OrderByDescending(p => p.Points).First().Name;
        double eco = ThreatRules.EconomyWorth(c, r);
        double fromDefence = Math.Min(eco * (1 - Math.Clamp(r.UndefendedShare, 0, 1)), ThreatRules.DefenceWorth(c, r) * Math.Clamp(r.DefenceShare, 0, 0.9));
        return fromDefence > 0.01 ? top + ", Verteidigung" : top;
    }

    /// <summary>"Bedrohung: mittel (Bewohner)".</summary>
    public static string Text(ColonyFacts c, EnemyMode mode, RaidRules r = null) =>
        $"Bedrohung: {Level(ThreatRules.Budget(c, mode, r))} ({Reason(c, r)})";
}
