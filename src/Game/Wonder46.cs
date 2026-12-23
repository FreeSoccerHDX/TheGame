using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.46 (package G) the wonder "Weltenuhr" (building.wonder, age.gnometech, one per clan): the goal of a long game.
// It is built in sections (data/buildings.json "wonder"): section 1 is the ordinary construction site, every further one
// the building's "Ausbau" (Upgrades.cs: material reserved in the stockpile, carriers, builders), so saving, the job board
// and the network need nothing new. Building.Tier = finished sections - 1, Building.Wonder = what only the wonder has.
// When enemies beat it down it stays and loses one section (or the one being built), the next one only after a repair.
// Authority: GameAuthority.Wonder46.cs, window: UI/WonderSection46.cs, models: World/WonderModels46.cs. Godot-free.

/// <summary>One section of a wonder (data/buildings.json "wonder.sections").</summary>
public sealed class WonderSectionDef
{
    public string Name { get; set; }
    /// <summary>Materials from the stockpile; section 1 uses the building's "cost".</summary>
    public List<BuildCost> Cost { get; set; } = new();
    /// <summary>Seconds of work; section 1 uses "buildSeconds".</summary>
    public float Seconds { get; set; }
}

/// <summary>"wonder" of a building type.</summary>
public sealed class WonderDef
{
    public List<WonderSectionDef> Sections { get; set; } = new();
    /// <summary>Bonus of the clan while its finished wonder stands (TechRules modifier keys).</summary>
    public List<TechEffect> Effects { get; set; } = new();
}

/// <summary>The village on the day its wonder was finished (closing window).</summary>
public sealed class WonderRecord
{
    public int Day { get; set; }
    public int Population { get; set; }
    public int Buildings { get; set; }
    public int Raids { get; set; }
    public long Goods { get; set; }

    public WonderRecord Clone() => (WonderRecord)MemberwiseClone();
}

/// <summary>Building.Wonder: state only a wonder has.</summary>
public sealed class WonderState
{
    /// <summary>Beaten down: it already lost its section and loses no other until it is half repaired.</summary>
    public bool Fallen { get; set; }
    /// <summary>Set when it was finished the first time, stays for good.</summary>
    public WonderRecord Record { get; set; }

    /// <summary>0.49: the section whose big raid was announced last, and the highest one whose raid came (WonderRules49).</summary>
    public int RaidCalled { get; set; }
    public int RaidCame { get; set; }

    public WonderState Clone()
    {
        var c = (WonderState)MemberwiseClone();
        c.Record = Record?.Clone();
        return c;
    }
}

/// <summary>What a clan did since its beginning (VillageTeamData.Tally): the numbers of the closing window.</summary>
public sealed class ClanTally
{
    /// <summary>Finished buildings without walls, ways and decoration.</summary>
    public int Buildings { get; set; }
    /// <summary>Raids that ended with attackers slain.</summary>
    public int Raids { get; set; }
    /// <summary>Goods brought into the stockpile.</summary>
    public long Goods { get; set; }
    /// <summary>The other clans heard that this one builds a wonder (once).</summary>
    public bool WonderTold { get; set; }

    public ClanTally Clone() => (ClanTally)MemberwiseClone();
}

/// <summary>Rules and texts of the wonder.</summary>
public static partial class WonderRules
{
    public const string Wonder = "building.wonder";
    /// <summary>Workers that may build at one section at once.</summary>
    public const int Builders = 12;
    /// <summary>Share of its health from which a beaten-down wonder can lose a section again.</summary>
    public const float StandsAgain = 0.5f;

    public static bool Is(string defId) => defId == Wonder;
    public static bool Is(BuildingDef def) => Is(def?.Id) && Count(def) > 1;

    public static int Count(BuildingDef def) => def?.Wonder?.Sections?.Count ?? 0;

    /// <summary>Finished sections (0 = the first one is still being built).</summary>
    public static int Done(Building b) => b == null || b.Construction != null ? 0 : UpgradeRules.Level(b);

    public static bool Complete(Building b) => Is(b?.Def) && Done(b) is > 0 and var n && n >= Count(BuildingDatabase.Get(b.Def));

    /// <summary>The finished wonder gives its bonus (not while it is below 20 % health).</summary>
    public static bool Works(Building b) => Complete(b) && !DefenseRules.Wrecked(b);

    /// <summary>Section 1..Count, or null.</summary>
    public static WonderSectionDef Section(BuildingDef def, int number) => number >= 1 && number <= Count(def) ? def.Wonder.Sections[number - 1] : null;

    public static string NameOf(BuildingDef def, int number) => Section(def, number)?.Name ?? "";

    public static List<BuildCost> Cost(BuildingDef def, int number) =>
        (number <= 1 ? def?.Cost : Section(def, number)?.Cost ?? new List<BuildCost>())?.Select(c => new BuildCost { Item = c.Item, Amount = c.Amount }).ToList() ?? new List<BuildCost>();

    public static float Seconds(BuildingDef def, int number) => number <= 1 ? VillageRules.BuildSeconds(def) : Math.Max(1f, Section(def, number)?.Seconds ?? 1f);

    /// <summary>The bonus for one modifier key in percent.</summary>
    public static double Bonus(BuildingDef def, string key) => def?.Wonder?.Effects?.Where(e => e?.Modifier == key).Sum(e => e.Value) ?? 0;

    /// <summary>"+5 % Arbeitstempo von Mühle, Säge und Ofen".</summary>
    public static string BonusText(BuildingDef def) => string.Join(", ", (def?.Wonder?.Effects ?? new List<TechEffect>()).Where(e => e != null).Select(TechRules.EffectText));

    /// <summary>"Abschnitt 2 von 5 „Räderwerk“".</summary>
    public static string SectionText(BuildingDef def, int number) => $"Abschnitt {number} von {Count(def)} „{NameOf(def, number)}“";

    /// <summary>Clears broken entries after loading the data (BuildingDatabase); false = no wonder.</summary>
    public static bool Normalize(BuildingDef def, List<string> warnings)
    {
        if (def.Wonder == null) return false;
        def.Wonder.Sections = (def.Wonder.Sections ?? new()).Where(s => s != null).ToList();
        def.Wonder.Effects = (def.Wonder.Effects ?? new()).Where(e => !string.IsNullOrWhiteSpace(e?.Modifier)).ToList();
        foreach (var s in def.Wonder.Sections)
        {
            int before = s.Cost?.Count ?? 0;
            s.Cost = (s.Cost ?? new()).Where(c => c != null && c.Amount > 0 && (ItemDatabase.All.Count == 0 || ItemDatabase.Get(c.Item) != null)).ToList();
            if (s.Cost.Count != before) warnings.Add($"{def.Id}.wonder: cost entry of \"{s.Name}\" skipped");
        }
        return true;
    }

    // ---------------------------------------------------------------- progress

    /// <summary>Seconds until the running section is done with <paramref name="builders"/> at work (null = nobody builds, or material is missing).</summary>
    public static double? SecondsLeft(Building b, BuildingDef def, int builders, double buildPercent)
    {
        if (b?.Upgrade is not float done || builders <= 0 || UpgradeSupplyRules.AnyMissing(b)) return null;
        double left = Math.Max(0, Seconds(def, Done(b) + 1) - done);
        return left / (builders * UnitRules.BuildWorkPerSecond * TechRules.Factor(buildPercent));
    }

    /// <summary>"noch etwa 3 Min." / "gleich fertig".</summary>
    public static string TimeText(double seconds) => seconds < 60 ? "gleich fertig" : $"noch etwa {Math.Ceiling(seconds / 60):0} Min.";

    // ---------------------------------------------------------------- losing a section

    /// <summary>
    /// The wonder was beaten down: takes away the section being built, else the last finished one (never the first).
    /// Returns its number (0 = nothing lost: it lost one already, or only the first stands).
    /// </summary>
    public static int Lose(Building b)
    {
        if (b == null || b.Construction != null || b.Wonder?.Fallen == true) return 0;
        (b.Wonder ??= new WonderState()).Fallen = true;
        if (b.Upgrade != null) return Done(b) + 1; // the authority ends the upgrade
        if (b.Tier <= 0) return 0;
        return 1 + b.Tier--;
    }

    /// <summary>Before damage is dealt: a wonder that was repaired enough can lose a section again.</summary>
    public static void BeforeHit(Building b, float maxHealth)
    {
        if (b?.Wonder?.Fallen == true && b.Damage <= maxHealth * (1 - StandsAgain)) b.Wonder.Fallen = false;
    }

    /// <summary>Counts for the closing window: no walls, ways and decoration.</summary>
    public static bool Counts(BuildingDef def) => def != null && !DefenseRules.IsWall(def) && !WayRules.IsStrip(def) && def.Category is not ("Deko" or "Wege");

    // ---------------------------------------------------------------- texts

    public const string TextLost = "{0} wurde niedergekämpft: {1} ist verloren – erst reparieren, dann neu bauen";
    public const string TextBeaten = "{0} wurde niedergekämpft – reparieren, damit der Bau weitergehen kann";

    public static string TextBegun(BuildingDef def) => $"{def.Name}: Der Bau beginnt mit {SectionText(def, 1)}";
    public static string TextBegunOther(string clan, BuildingDef def) => $"{clan} beginnt den Bau eines Wunders: {def.Name}";
    public static string TextDone(BuildingDef def, int number) => $"{def.Name}: {SectionText(def, number)} ist fertig";
    public static string TextComplete(BuildingDef def) => $"{def.Name} ist vollendet!";
    public static string TextCompleteOther(string clan, BuildingDef def) => $"{clan} hat ein Wunder vollendet: {def.Name}";

    /// <summary>Rows of the closing window.</summary>
    public static List<TableRow> Rows(WonderRecord r)
    {
        static string N(long n) => n.ToString("N0", GermanFormat.Culture);
        return r == null ? new List<TableRow>() : new List<TableRow>
        {
            new("Vollendet am", $"Tag {N(r.Day)}"),
            new("Bevölkerung", N(r.Population)),
            new("Gebaute Gebäude", N(r.Buildings)),
            new("Abgewehrte Überfälle", N(r.Raids)),
            new("Eingelagerte Waren", N(r.Goods)),
        };
    }
}
