using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.33 (roadmap stage 54, "Phase 11 – Militär"): organised enemy troops. Godot-free rules shared by the authority
// (GameAuthority.Warbands.cs, .Factions.cs), the tests and the docs.
//
// A Kriegstrupp (warband) is a group of hostile units of the bandit kinds "bandit_warrior" (melee), "bandit_archer"
// (shoots from afar) and "bandit_ram" (breaks walls, gates and towers; attacks no units). Bandit camps send one when
// their raid starts, hostile NPC factions raid with one instead of loose bandits. Its size grows with the raided
// colony: its age and its population (workers and soldiers); a ram comes only against walled villages from the
// "Dorf" age on. The members carry Unit.Want = WarbandRules.Want (saved with the unit): they raid at once for
// RaidSeconds, then walk back to where they came from and vanish there.

/// <summary>Size of a warband: warriors, archers, rams.</summary>
public readonly record struct WarbandPlan(int Warriors, int Archers, int Rams)
{
    public int Total => Warriors + Archers + Rams;

    /// <summary>Enemy kinds in spawn order (rams last: they walk behind).</summary>
    public List<string> Kinds()
    {
        var list = new List<string>();
        for (int i = 0; i < Warriors; i++) list.Add(WarbandRules.BanditWarrior);
        for (int i = 0; i < Archers; i++) list.Add(WarbandRules.BanditArcher);
        for (int i = 0; i < Rams; i++) list.Add(WarbandRules.BanditRam);
        return list;
    }
}

/// <summary>Rules and texts of the organised enemy troops (0.33).</summary>
public static class WarbandRules
{
    public const string BanditWarrior = "bandit_warrior", BanditArcher = "bandit_archer", BanditRam = "bandit_ram";
    /// <summary>0.36 (playtest): a lone scout of an early faction raid: looks at the village, fights weakly, goes home soon.</summary>
    public const string BanditScout = "bandit_scout";
    /// <summary>0.36: raids of a faction on a colony still in the first age and younger than this many days send one scout.</summary>
    public const int ScoutUntilDay = 5;
    /// <summary>0.36: seconds a scout stays at the village before it runs home (a full raid: GameAuthority.RaidSeconds).</summary>
    public const double ScoutSeconds = 45;

    /// <summary>
    /// 0.36 (playtest "the first attack is too hard"): a faction raid on a colony in the first age (index 0) before day
    /// <see cref="ScoutUntilDay"/> is a single scout; warriors come from the 2nd age or after those days.
    /// </summary>
    public static bool ScoutRaid(int ageIndex, int day) => ageIndex <= 0 && day < ScoutUntilDay;

    /// <summary>0.36: notice of a scout raid.</summary>
    public static string TextScout(string faction, string place) =>
        $"Ein Späher des {faction} aus {place} schleicht um dein Dorf. Er erkundet es und zieht bald wieder ab – ein echter Überfall kommt später.";
    /// <summary>Unit.Want of a warband member (saved): it raids, then goes home and vanishes.</summary>
    public const string Want = "warband";
    /// <summary>Seconds a warband raids before it turns back (it starts close to the village).</summary>
    public const double RaidSeconds = 240;
    /// <summary>A warband appears this far from the raided town centre, on the side of its camp or settlement.</summary>
    public const double SpawnDistance = 80;
    /// <summary>Most units in one warband.</summary>
    public const int MaxSize = 14;
    /// <summary>Bandit camps send warbands only to colonies from this age index on ("Dorf") or with this population.</summary>
    public const int MinAge = 1, MinPopulation = 12;

    /// <summary>
    /// The warband against a colony of age <paramref name="ageIndex"/> (0 = Siedlung) and <paramref name="population"/>
    /// (workers and soldiers): warriors 2 + strength/2 (≤ 8), archers from the "Dorf" age 1 + strength/3 (≤ 5), a ram
    /// against walled villages from "Dorf" on (two from the 4th age); strength = 2 × age + population / 10. "Stark":
    /// one warrior and one archer more. <paramref name="atLeast"/> (a faction's raid size) is filled up with warriors.
    /// </summary>
    public static WarbandPlan Plan(int ageIndex, int population, EnemyMode mode, bool walled, int atLeast = 0)
    {
        ageIndex = Math.Max(0, ageIndex);
        population = Math.Max(0, population);
        int strength = ageIndex * 2 + population / 10;
        int warriors = Math.Clamp(2 + strength / 2, 2, 8);
        int archers = ageIndex >= MinAge ? Math.Clamp(1 + strength / 3, 1, 5) : 0;
        int rams = walled && ageIndex >= MinAge ? (ageIndex >= 3 ? 2 : 1) : 0;
        if (mode == EnemyMode.Strong)
        {
            warriors++;
            if (archers > 0) archers++;
        }
        int total = warriors + archers + rams;
        if (atLeast > total) warriors += atLeast - total;
        while (warriors + archers + rams > MaxSize)
        {
            if (warriors > archers && warriors > 1) warriors--;
            else if (archers > 0) archers--;
            else break;
        }
        return new WarbandPlan(warriors, archers, rams);
    }

    /// <summary>Does a bandit camp send a warband against this colony (else only its own bandits raid, as before 0.33)?</summary>
    public static bool CampSends(int ageIndex, int population) => ageIndex >= MinAge || population >= MinPopulation;

    /// <summary>"4 Banditenkrieger, 2 Banditenschützen und 1 Rammbock".</summary>
    public static string Text(WarbandPlan p)
    {
        var parts = new List<string>();
        if (p.Warriors > 0) parts.Add($"{p.Warriors} {NameOf(BanditWarrior, p.Warriors)}");
        if (p.Archers > 0) parts.Add($"{p.Archers} {NameOf(BanditArcher, p.Archers)}");
        if (p.Rams > 0) parts.Add($"{p.Rams} {NameOf(BanditRam, p.Rams)}");
        return parts.Count <= 1 ? string.Join("", parts) : string.Join(", ", parts.Take(parts.Count - 1)) + " und " + parts[^1];
    }

    static string NameOf(string kind, int n)
    {
        var k = EnemyDatabase.Get(kind);
        if (k == null) return kind;
        return n == 1 || string.IsNullOrEmpty(k.Plural) ? k.Name : k.Plural;
    }

    /// <summary>Notice of a bandit camp's warband.</summary>
    public static string TextCampWarband(WarbandPlan p, bool sea = false) => // 0.40: from another island
        $"{(sea ? "Ein Kriegstrupp der Banditen landet mit Booten" : "Ein Kriegstrupp der Banditen greift an")}: {Text(p)}!";

    /// <summary>True for a warband member (raids, then goes home and vanishes).</summary>
    public static bool IsMember(Unit u) => u != null && u.Want == Want && CombatRules.IsBanditKind(u.Kind);

    // ---------------------------------------------------------------- 0.33 unlocks: old saves

    /// <summary>
    /// Techs a team of a save from before 0.33 gets for free, so it keeps what it could train: Speerträger when it owns a
    /// Kaserne, Bogenschützen when it owns a Schießstand (or soldiers of that kind). Reiter and Rammbock are new and always
    /// need their research.
    /// </summary>
    public static List<string> OldSaveGrants(bool hasBarracks, bool hasRange, IEnumerable<string> soldierKinds)
    {
        var kinds = new HashSet<string>(soldierKinds ?? Enumerable.Empty<string>());
        var list = new List<string>();
        if (hasBarracks || kinds.Contains(MilitaryRules.Spearman)) list.Add(MilitaryRules.TechSpearman);
        if (hasRange || kinds.Contains(MilitaryRules.Archer)) list.Add(MilitaryRules.TechArcher);
        return list;
    }

    /// <summary>"troopRules" in tech.json once a world follows the 0.33 unlock rules (TechStore.OldTroopRules).</summary>
    public const int TroopRulesVersion = 1;
}
