using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

/// <summary>
/// 0.37: the Kriegsakademie ("building.war_academy", 3×3, build menu "Verteidigung", age Dorf like the Kaserne).
/// Every military research (troop unlocks, weapons and armour of the troops, Belagerungsbau, Reiterei, tower,
/// wall and hero techs) is researched only here; Kaserne, Schießstand and Stall keep only the training.
/// Techs that still name one of the troop buildings (old mods) are moved here when loading (<see cref="Redirect"/>).
/// Old saves: researched techs stay; a military job that still runs in a troop building moves to an academy of the
/// team when there is one, else it keeps running where it is until done (<see cref="LegacyHost"/>; GameAuthority.TickTech).
/// The research window shows the academy as a tree: one row per branch (<see cref="BranchOf"/>), one column per age.
/// </summary>
public static class WarAcademyRules
{
    public const string WarAcademy = "building.war_academy";

    /// <summary>The troop buildings that researched the military techs before 0.37.</summary>
    public static readonly string[] FormerHosts = { MilitaryRules.Barracks, MilitaryRules.ArcheryRange, MilitaryRules.Stable };

    /// <summary>Tree rows of the academy's research window, top to bottom.</summary>
    public static readonly string[] Branches =
    {
        "Truppenarten", "Waffen der Truppen", "Rüstung", "Fernkampf", "Wachtürme", "Mauern", "Held",
    };

    /// <summary>One-line explanation of a branch (tooltip of its row label).</summary>
    public static string BranchInfo(string branch) => branch switch
    {
        "Truppenarten" => "Schaltet neue Truppenarten frei.\nAusgebildet werden sie in Kaserne, Schießstand und Stall.",
        "Waffen der Truppen" => "Mehr Schaden für alle Soldaten.",
        "Rüstung" => "Weniger Schaden durch Treffer auf die Truppen.",
        "Fernkampf" => "Größere Reichweite der Bogenschützen.",
        "Wachtürme" => "Reichweite und Schaden der Wachtürme.",
        "Mauern" => "Palisaden, Tore und Türme halten mehr aus.",
        "Held" => "Waffen und Kampfkunst des Helden.",
        _ => "Weitere Kriegsforschung.",
    };

    /// <summary>Building id a tech names after loading: the former troop research buildings become the academy.</summary>
    public static string Redirect(string building) => building != null && FormerHosts.Contains(building) ? WarAcademy : building;

    /// <summary>True for a tech researched in the Kriegsakademie.</summary>
    public static bool IsWarTech(string techId) => TechRules.BuildingOf(techId) == WarAcademy && TechDatabase.Get(techId) != null;

    /// <summary>All techs of the academy (file order).</summary>
    public static List<TechDef> Techs() => TechRules.TechsOf(WarAcademy);

    /// <summary>
    /// The tree row of a tech: a tech with a prerequisite of the academy sits in its prerequisite's row; otherwise by what
    /// it does (troop unlock, troop damage/armour/range, tower, wall, hero). Unknown kinds go to the last row "Weitere".
    /// </summary>
    public static string BranchOf(TechDef tech) => BranchOf(tech, 0);

    static string BranchOf(TechDef tech, int depth)
    {
        if (tech == null) return "Weitere";
        if (depth < 8)
            foreach (var r in tech.Requires ?? new List<string>())
                if (TechDatabase.Get(r) is { } req && TechRules.BuildingOf(req.Id) == TechRules.BuildingOf(tech.Id))
                    return BranchOf(req, depth + 1);
        if (tech.Unlocks?.Any(u => MilitaryRules.Get(u) != null) == true) return "Truppenarten";
        var keys = (tech.Effects ?? new List<TechEffect>()).Select(e => e.Modifier).ToList();
        if (keys.Contains(MilitaryRules.KeyDamage) || keys.Contains(MilitaryRules.KeyHealth)) return "Waffen der Truppen";
        if (keys.Contains(MilitaryRules.KeyArmour)) return "Rüstung";
        if (keys.Contains(MilitaryRules.KeyRange)) return "Fernkampf";
        if (keys.Any(k => k != null && k.StartsWith("tower.", StringComparison.Ordinal))) return "Wachtürme";
        if (keys.Contains(TechRules.KeyWallHealth)) return "Mauern";
        if (keys.Contains(TechRules.KeyHeroDamage) || tech.Unlocks?.Count > 0) return "Held";
        return "Weitere";
    }

    /// <summary>The rows the academy's techs fill (branch order, "Weitere" last when used).</summary>
    public static List<string> UsedBranches()
    {
        var used = Techs().Select(t => BranchOf(t)).Distinct().ToList();
        var list = Branches.Where(used.Contains).ToList();
        if (used.Contains("Weitere")) list.Add("Weitere");
        return list;
    }

    /// <summary>
    /// 0.37 (old saves): may a military job keep running in <paramref name="hostDef"/> although the academy is its building
    /// now? Only when it is one of the former troop research buildings and the team has no finished academy to move to.
    /// </summary>
    public static bool LegacyHost(string techId, string hostDef, bool teamHasAcademy) =>
        !teamHasAcademy && hostDef != null && FormerHosts.Contains(hostDef) && TechRules.BuildingOf(techId) == WarAcademy;
}
